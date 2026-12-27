using System.Text.Json;
using System.Text.Json.Nodes;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Widgets;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>Keys only the new widgets store. Persisted, so never rename one.</summary>
public static class TileKeys
{
	public const string SubtitleSize = "subtitleSize";
	public const string IconSize = "iconSize";
	public const string ShowIcon = "showIcon";
	public const string OutputMode = "outputMode";
	public const string CycleOutputs = "cycleOutputs";
	public const string Orientation = "orientation";
	public const string ShowPercent = "showPercent";
	public const string Step = "step";
	public const string ShowTrack = "showTrack";
	public const string SpotifyVolume = "spotifyVolume";
	public const string YouTubeVolume = "youtubeVolume";
	public const string JellyfinVolume = "jellyfinVolume";
	public const string Icon = "icon";
	public const string PickerSize = "pickerSize";
	public const string IconFile = "iconFile";
	public const string CustomTitle = "customTitle";
	public const string CustomSubtitle = "customSubtitle";
	public const string CustomPickerTitle = "customPickerTitle";
	public const string PickerTitle = "pickerTitle";
	public const string PickerArrows = "pickerArrows";
	public const string PickerClose = "pickerClose";
	public const string PickerTimeout = "pickerTimeout";
	public const string PickerAnimation = "pickerAnimation";
	public const string OutputIconPrefix = "outputIcon_";

	/// <summary>Prefix of the keys holding a picture file per output.</summary>
	public const string OutputPicturePrefix = "outputPicture_";
	public const string IconColor = "iconColor";
	public const string SpotifyColor = "spotifySliderColor";
	public const string YouTubeColor = "youtubeSliderColor";
	public const string JellyfinColor = "jellyfinSliderColor";
}

/// <summary>
/// What every small widget of the plugin (audio output, volume, add to playlist) shares: which apps it follows,
/// text sizes, the icon, and colours. Read leniently like <see cref="WidgetOptions" />.
/// </summary>
public sealed record TileOptions
{
	public AppFilter Filter { get; init; } = AppFilter.Automatic;

	public bool ShowAppName { get; init; } = true;

	public bool ShowIcon { get; init; } = true;

	public double TitleSize { get; init; } = 100;

	public double SubtitleSize { get; init; } = 100;

	public double IconSize { get; init; } = 100;

	public string? AccentColor { get; init; }

	public string? TextColor { get; init; }

	public string? BackgroundColor { get; init; }

	/// <summary>The icon chosen by the user, or <see cref="TileIcons.Auto" /> for the one the state picks.</summary>
	public string Icon { get; init; } = TileIcons.Auto;

	/// <summary>The icon's colour, and its badge's tint; <c>null</c> follows the accent.</summary>
	public string? IconColor { get; init; }

	/// <summary>A picture file on this PC drawn instead of the icon; <c>null</c> for the icon set's.</summary>
	public string? IconFile { get; init; }

	/// <summary>The main text, with {app}, {track}, {artist} and {output} filled in; <c>null</c> for the automatic one.</summary>
	public string? CustomTitle { get; init; }

	/// <summary>The second line, the same way.</summary>
	public string? CustomSubtitle { get; init; }

	/// <summary>The list's title, the same way.</summary>
	public string? CustomPickerTitle { get; init; }

	/// <summary>The size of the list a press opens in the tile, in percent.</summary>
	public double PickerSize { get; init; } = 100;

	/// <summary>The list's title ("Add to…", "Output · Spotify").</summary>
	public bool PickerTitle { get; init; } = true;

	/// <summary>The list's up and down arrows.</summary>
	public bool PickerArrows { get; init; } = true;

	/// <summary>The list's close cross; without it the list still closes by itself.</summary>
	public bool PickerClose { get; init; } = true;

	/// <summary>A short fade and zoom when the list opens and closes.</summary>
	public bool PickerAnimation { get; init; } = true;

	/// <summary>Seconds without a touch before the list closes by itself.</summary>
	public int PickerTimeout { get; init; } = 5;

	public static TileOptions Default { get; } = new();

	public static TileOptions Parse(JsonElement data)
	{
		var defaults = Default;
		var appearance = UiWidgetAppearance.Read(data);
		return new TileOptions
		{
			Filter = AppFilter.Read(data),
			ShowAppName = WidgetOptions.ReadBool(data, WidgetKeys.ShowAppName) ?? defaults.ShowAppName,
			ShowIcon = WidgetOptions.ReadBool(data, TileKeys.ShowIcon) ?? defaults.ShowIcon,
			TitleSize = WidgetOptions.Percent(data, WidgetKeys.TitleSize, defaults.TitleSize),
			SubtitleSize = WidgetOptions.Percent(data, TileKeys.SubtitleSize, defaults.SubtitleSize),
			IconSize = WidgetOptions.Percent(data, TileKeys.IconSize, defaults.IconSize),
			AccentColor = ColorMath.Normalize(WidgetOptions.ReadString(data, WidgetKeys.AccentColor)),
			TextColor = ColorMath.Normalize(WidgetOptions.ReadString(data, WidgetKeys.TextColor)),
			PickerSize = WidgetOptions.Percent(data, TileKeys.PickerSize, defaults.PickerSize),
			IconFile = Text(data, TileKeys.IconFile),
			CustomTitle = Text(data, TileKeys.CustomTitle),
			CustomSubtitle = Text(data, TileKeys.CustomSubtitle),
			CustomPickerTitle = Text(data, TileKeys.CustomPickerTitle),
			PickerTitle = WidgetOptions.ReadBool(data, TileKeys.PickerTitle) ?? defaults.PickerTitle,
			PickerArrows = WidgetOptions.ReadBool(data, TileKeys.PickerArrows) ?? defaults.PickerArrows,
			PickerClose = WidgetOptions.ReadBool(data, TileKeys.PickerClose) ?? defaults.PickerClose,
			PickerAnimation = WidgetOptions.ReadBool(data, TileKeys.PickerAnimation) ?? defaults.PickerAnimation,
			PickerTimeout = (int)Math.Round(Math.Clamp(WidgetOptions.ReadNumber(data, TileKeys.PickerTimeout) ?? defaults.PickerTimeout, 3, 300)),
			IconColor = ColorMath.Normalize(WidgetOptions.ReadString(data, TileKeys.IconColor)),
			Icon = WidgetOptions.OneOf(WidgetOptions.ReadString(data, TileKeys.Icon), TileIcons.Choices, TileIcons.Auto),
			BackgroundColor = appearance.BackgroundColor is { } background
				? string.Equals(background, ColorMath.Transparent, StringComparison.OrdinalIgnoreCase)
					? ColorMath.Transparent
					: ColorMath.Normalize(background)
				: null
		};
	}

	private static string? Text(JsonElement data, string key)
	{
		return WidgetOptions.ReadString(data, key) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
	}

	internal static void AddDefaults(JsonObject data)
	{
		var defaults = Default;
		data[WidgetKeys.Apps] = new JsonArray();
		data[WidgetKeys.FallbackToPlaying] = false;
		data[WidgetKeys.ShowAppName] = defaults.ShowAppName;
		data[TileKeys.ShowIcon] = defaults.ShowIcon;
		data[WidgetKeys.TitleSize] = defaults.TitleSize;
		data[TileKeys.SubtitleSize] = defaults.SubtitleSize;
		data[TileKeys.IconSize] = defaults.IconSize;
		data[TileKeys.Icon] = defaults.Icon;
		data[TileKeys.PickerSize] = defaults.PickerSize;
		data[TileKeys.PickerTitle] = defaults.PickerTitle;
		data[TileKeys.PickerArrows] = defaults.PickerArrows;
		data[TileKeys.PickerClose] = defaults.PickerClose;
		data[TileKeys.PickerAnimation] = defaults.PickerAnimation;
		data[TileKeys.PickerTimeout] = defaults.PickerTimeout;
	}

	/// <summary>A lenient schema: the shared keys typed, anything else allowed, as Macro Deck validates saves.</summary>
	internal static string Schema(IEnumerable<string> strings, IEnumerable<string> numbers, IEnumerable<string> booleans,
		IEnumerable<string> stringLists)
	{
		var properties = new JsonObject();
		foreach (var key in strings.Concat([WidgetKeys.AccentColor, WidgetKeys.TextColor, UiWidgetAppearanceKeys.BackgroundColor,
			TileKeys.Icon, TileKeys.IconColor, TileKeys.IconFile, TileKeys.CustomTitle, TileKeys.CustomSubtitle,
			TileKeys.CustomPickerTitle]))
		{
			properties[key] = new JsonObject { ["type"] = new JsonArray("string", "null") };
		}

		foreach (var key in numbers.Concat([WidgetKeys.TitleSize, TileKeys.SubtitleSize, TileKeys.IconSize, TileKeys.PickerSize, TileKeys.PickerTimeout]))
		{
			properties[key] = new JsonObject { ["type"] = new JsonArray("number", "null") };
		}

		foreach (var key in booleans.Concat([WidgetKeys.FallbackToPlaying, WidgetKeys.ShowAppName, TileKeys.ShowIcon,
			TileKeys.PickerTitle, TileKeys.PickerArrows, TileKeys.PickerClose, TileKeys.PickerAnimation]))
		{
			properties[key] = new JsonObject { ["type"] = new JsonArray("boolean", "null") };
		}

		foreach (var key in stringLists.Concat([WidgetKeys.Apps]))
		{
			properties[key] = new JsonObject
			{
				["type"] = new JsonArray("array", "null"), ["items"] = new JsonObject { ["type"] = "string" }
			};
		}

		properties[UiWidgetAppearanceKeys.Border] = new JsonObject { ["type"] = "object" };
		properties[WidgetKeys.Flows] = new JsonObject { ["type"] = "array" };
		return new JsonObject { ["type"] = "object", ["properties"] = properties }.ToJsonString();
	}
}

/// <summary>The icons a tile can be given instead of the one its state picks.</summary>
public static class TileIcons
{
	public const string Auto = "auto";

	public static readonly IReadOnlyList<string> Choices =
	[
		Auto,
		MacroDeck.Ui.Components.UiIcons.DeviceSpeaker,
		MacroDeck.Ui.Components.UiIcons.DeviceHeadphones,
		MacroDeck.Ui.Components.UiIcons.Sliders,
		MacroDeck.Ui.Components.UiIcons.MusicNote,
		MacroDeck.Ui.Components.UiIcons.Disc,
		MacroDeck.Ui.Components.UiIcons.ListPlay,
		MacroDeck.Ui.Components.UiIcons.Plus,
		MacroDeck.Ui.Components.UiIcons.Heart,
		MacroDeck.Ui.Components.UiIcons.Star,
		MacroDeck.Ui.Components.UiIcons.Play,
		MacroDeck.Ui.Components.UiIcons.DeviceDesktop,
		MacroDeck.Ui.Components.UiIcons.DevicePhone,
		MacroDeck.Ui.Components.UiIcons.Zap
	];

	/// <summary>The icon to draw: the user's, except while working or confirming, which keep their own.</summary>
	public static string Resolve(TileOptions options, string stateIcon, bool busy)
	{
		if (busy)
		{
			return MacroDeck.Ui.Components.UiIcons.Refresh;
		}

		return options.Icon == Auto || stateIcon == MacroDeck.Ui.Components.UiIcons.Check ? stateIcon : options.Icon;
	}

	public static MacroDeck.Localization.LocalizedString Label(string icon)
	{
		return icon switch
		{
			MacroDeck.Ui.Components.UiIcons.DeviceSpeaker => Strings.Icons.Speaker(),
			MacroDeck.Ui.Components.UiIcons.DeviceHeadphones => Strings.Icons.Headphones(),
			MacroDeck.Ui.Components.UiIcons.Sliders => Strings.Icons.Sliders(),
			MacroDeck.Ui.Components.UiIcons.MusicNote => Strings.Icons.Note(),
			MacroDeck.Ui.Components.UiIcons.Disc => Strings.Icons.Disc(),
			MacroDeck.Ui.Components.UiIcons.ListPlay => Strings.Icons.Playlist(),
			MacroDeck.Ui.Components.UiIcons.Plus => Strings.Icons.Plus(),
			MacroDeck.Ui.Components.UiIcons.Heart => Strings.Icons.Heart(),
			MacroDeck.Ui.Components.UiIcons.Star => Strings.Icons.Star(),
			MacroDeck.Ui.Components.UiIcons.Play => Strings.Icons.Play(),
			MacroDeck.Ui.Components.UiIcons.DeviceDesktop => Strings.Icons.Desktop(),
			MacroDeck.Ui.Components.UiIcons.DevicePhone => Strings.Icons.Phone(),
			MacroDeck.Ui.Components.UiIcons.Zap => Strings.Icons.Zap(),
			_ => Strings.Icons.Auto()
		};
	}
}


/// <summary>The user's own texts, with the playing track's details filled in.</summary>
public static class CustomTexts
{
	public static string Fill(string template, PlayerViewState player, string output = "")
	{
		ArgumentNullException.ThrowIfNull(template);
		ArgumentNullException.ThrowIfNull(player);
		return template
			.Replace("{app}", player.AppName, StringComparison.OrdinalIgnoreCase)
			.Replace("{track}", player.Title, StringComparison.OrdinalIgnoreCase)
			.Replace("{title}", player.Title, StringComparison.OrdinalIgnoreCase)
			.Replace("{artist}", player.Artist, StringComparison.OrdinalIgnoreCase)
			.Replace("{output}", output, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// The tile with the user's texts in place of the automatic ones, when it shows its normal face: messages
	/// (app closed, account missing), work in progress and a confirmation keep theirs.
	/// </summary>
	public static TileState Apply(TileState state, TileOptions options, PlayerViewState player, string output = "")
	{
		ArgumentNullException.ThrowIfNull(state);
		ArgumentNullException.ThrowIfNull(options);
		if (state.Inactive || state.Busy || state.Icon == MacroDeck.Ui.Components.UiIcons.Check || player.Phase != PlayerPhase.Ready)
		{
			return state;
		}

		return state with
		{
			Title = options.CustomTitle is { } title ? TileText.Literal(Fill(title, player, output)) : state.Title,
			Subtitle = options.CustomSubtitle is { } subtitle ? TileText.Literal(Fill(subtitle, player, output)) : state.Subtitle
		};
	}
}
