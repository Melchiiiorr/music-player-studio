using System.Text.Json;
using System.Text.Json.Nodes;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Config.Options;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Widget.Tiles;

namespace MusicPlayerStudio.Widget.Volume;

public static class VolumeOrientations
{
	public const string Auto = "auto";
	public const string Horizontal = "horizontal";
	public const string Vertical = "vertical";

	public static readonly IReadOnlyList<string> All = [Auto, Horizontal, Vertical];
}

public sealed record VolumeOptions
{
	public TileOptions Tile { get; init; } = TileOptions.Default;

	public string Orientation { get; init; } = VolumeOrientations.Auto;

	public bool ShowPercent { get; init; } = true;

	/// <summary>The slider's granularity, in percent.</summary>
	public int Step { get; init; } = 2;

	/// <summary>Where Spotify's volume goes: <see cref="VolumeModes" />.</summary>
	public string SpotifyMode { get; init; } = VolumeModes.Auto;

	/// <summary>Where YouTube Music's volume goes: <see cref="VolumeModes" />.</summary>
	public string YouTubeMode { get; init; } = VolumeModes.Auto;

	/// <summary>Where Jellyfin's volume goes: <see cref="VolumeModes" />.</summary>
	public string JellyfinMode { get; init; } = VolumeModes.Auto;

	/// <summary>The slider's colour while Spotify plays; <c>null</c> follows the accent.</summary>
	public string? SpotifyColor { get; init; }

	/// <summary>The slider's colour while YouTube Music plays; <c>null</c> follows the accent.</summary>
	public string? YouTubeColor { get; init; }

	/// <summary>The slider's colour while Jellyfin plays; <c>null</c> follows the accent.</summary>
	public string? JellyfinColor { get; init; }

	/// <summary>The slider's colour for an app: its platform's colour if chosen, else the accent if chosen, else
	/// the platform's own colour.</summary>
	public string SliderColor(MusicPlatform platform)
	{
		var chosen = platform switch
		{
			MusicPlatform.Spotify => SpotifyColor,
			MusicPlatform.YouTubeMusic => YouTubeColor,
			MusicPlatform.Jellyfin => JellyfinColor,
			_ => null
		};
		return ColorMath.Opaque(chosen ?? Tile.AccentColor ?? Tiles.TileTexts.AccentOf(platform));
	}

	/// <summary>The mode for an app's platform; every other app only has the mixer.</summary>
	public string ModeFor(MusicPlatform platform)
	{
		return platform switch
		{
			MusicPlatform.Spotify => SpotifyMode,
			MusicPlatform.YouTubeMusic => YouTubeMode,
			MusicPlatform.Jellyfin => JellyfinMode,
			_ => VolumeModes.Mixer
		};
	}

	public static VolumeOptions Parse(JsonElement data)
	{
		return new VolumeOptions
		{
			Tile = TileOptions.Parse(data),
			Orientation = WidgetOptions.OneOf(WidgetOptions.ReadString(data, TileKeys.Orientation),
				VolumeOrientations.All, VolumeOrientations.Auto),
			ShowPercent = WidgetOptions.ReadBool(data, TileKeys.ShowPercent) ?? true,
			Step = (int)Math.Round(Math.Clamp(WidgetOptions.ReadNumber(data, TileKeys.Step) ?? 2, 1, 25)),
			SpotifyMode = WidgetOptions.OneOf(WidgetOptions.ReadString(data, TileKeys.SpotifyVolume), VolumeModes.All, VolumeModes.Auto),
			SpotifyColor = ColorMath.Normalize(WidgetOptions.ReadString(data, TileKeys.SpotifyColor)),
			YouTubeColor = ColorMath.Normalize(WidgetOptions.ReadString(data, TileKeys.YouTubeColor)),
			YouTubeMode = WidgetOptions.OneOf(WidgetOptions.ReadString(data, TileKeys.YouTubeVolume), VolumeModes.All, VolumeModes.Auto),
			JellyfinMode = WidgetOptions.OneOf(WidgetOptions.ReadString(data, TileKeys.JellyfinVolume), VolumeModes.All, VolumeModes.Auto),
			JellyfinColor = ColorMath.Normalize(WidgetOptions.ReadString(data, TileKeys.JellyfinColor))
		};
	}
}

public static class VolumeWidgetType
{
	public const string LocalId = "app-volume";

	public const string QualifiedId = PlayerWidgetType.PluginId + "::" + LocalId;

	public static WidgetTypeDescriptor Descriptor { get; } = new(
		LocalId,
		Strings.Volume.Name(),
		Strings.Volume.Description(),
		DefaultData: BuildDefaultData(),
		DataSchema: TileOptions.Schema([TileKeys.Orientation, TileKeys.SpotifyVolume, TileKeys.YouTubeVolume, TileKeys.SpotifyColor,
			TileKeys.YouTubeColor, TileKeys.JellyfinVolume, TileKeys.JellyfinColor], [TileKeys.Step],
			[TileKeys.ShowPercent], []),
		HasConfiguration: true)
	{
		AppearanceProperties = [WidgetAppearanceProperty.BackgroundColor]
	};

	public static bool IsWidget(UiSurface surface)
	{
		return UiWidgetSurface.IsFor(surface, QualifiedId);
	}

	public static bool IsConfiguration(UiSurface surface)
	{
		return UiWidgetSurface.IsConfigurationFor(surface, QualifiedId);
	}

	internal static string BuildDefaultData()
	{
		var defaults = new VolumeOptions();
		var data = new JsonObject();
		TileOptions.AddDefaults(data);
		data[TileKeys.Orientation] = defaults.Orientation;
		data[TileKeys.ShowPercent] = defaults.ShowPercent;
		data[TileKeys.Step] = defaults.Step;
		data[TileKeys.SpotifyVolume] = defaults.SpotifyMode;
		data[TileKeys.YouTubeVolume] = defaults.YouTubeMode;
		data[TileKeys.JellyfinVolume] = defaults.JellyfinMode;
		return data.ToJsonString();
	}

	private static UiChoiceInput Mode(string key, MacroDeck.Localization.LocalizedString label, string value)
	{
		return new UiChoiceInput
		{
			Key = key,
			Label = label,
			Binding = Bind.To(new UiState<string>(value)),
			DefaultValue = VolumeModes.Auto,
			Segmented = true,
			Options = UiValue.Of<IReadOnlyList<UiOption>>([
				UiOption.Of(VolumeModes.Auto, Strings.Volume.Config.ModeAuto()),
				UiOption.Of(VolumeModes.Mixer, Strings.Volume.Config.ModeMixer()),
				UiOption.Of(VolumeModes.App, Strings.Volume.Config.ModeApp())
			])
		};
	}

	internal static IReadOnlyList<UiElement> ConfigSection(JsonElement data)
	{
		var options = VolumeOptions.Parse(data);
		return
		[
			new UiHeading { Key = "modeHeading", Text = Strings.Volume.Config.ModeHeading() },
			new UiProse { Key = "modeHint", Text = Strings.Volume.Config.ModeHint() },
			Mode(TileKeys.SpotifyVolume, Strings.Volume.Config.Spotify(), options.SpotifyMode),
			Mode(TileKeys.YouTubeVolume, Strings.Volume.Config.YouTube(), options.YouTubeMode),
			Mode(TileKeys.JellyfinVolume, Strings.Volume.Config.Jellyfin(), options.JellyfinMode),
			new UiHeading { Key = "sliderHeading", Text = Strings.Volume.Config.Heading() },
			new UiChoiceInput
			{
				Key = TileKeys.Orientation,
				Label = Strings.Volume.Config.Orientation(),
				Binding = Bind.To(new UiState<string>(options.Orientation)),
				DefaultValue = VolumeOrientations.Auto,
				Segmented = true,
				Options = UiValue.Of<IReadOnlyList<UiOption>>([
					UiOption.Of(VolumeOrientations.Auto, Strings.Volume.Config.Auto()),
					UiOption.Of(VolumeOrientations.Horizontal, Strings.Volume.Config.Horizontal()),
					UiOption.Of(VolumeOrientations.Vertical, Strings.Volume.Config.Vertical())
				])
			},
			PlayerConfigSession.Toggle(TileKeys.ShowPercent, Strings.Volume.Config.ShowPercent(), options.ShowPercent),
			new UiNumberInput
			{
				Key = TileKeys.Step,
				Label = Strings.Volume.Config.Step(),
				Binding = Bind.To(new UiState<double>(options.Step)),
				DefaultValue = 2,
				SupportsReset = true,
				Min = 1,
				Max = 25,
				Step = 1,
				ShowSlider = true
			},
			PlayerConfigSession.Color(TileKeys.SpotifyColor, Strings.Volume.Config.SpotifyColor(), options.SpotifyColor),
			PlayerConfigSession.Color(TileKeys.YouTubeColor, Strings.Volume.Config.YouTubeColor(), options.YouTubeColor),
			PlayerConfigSession.Color(TileKeys.JellyfinColor, Strings.Volume.Config.JellyfinColor(), options.JellyfinColor)
		];
	}
}
