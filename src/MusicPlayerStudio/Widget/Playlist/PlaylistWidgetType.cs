using System.Text.Json;
using System.Text.Json.Nodes;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Widget.Tiles;

namespace MusicPlayerStudio.Widget.Playlist;

public sealed record PlaylistOptions
{
	public TileOptions Tile { get; init; } = TileOptions.Default;

	/// <summary>The track playing as the second line, instead of the app's name.</summary>
	public bool ShowTrack { get; init; } = true;

	public static PlaylistOptions Parse(JsonElement data)
	{
		return new PlaylistOptions
		{
			Tile = TileOptions.Parse(data),
			ShowTrack = WidgetOptions.ReadBool(data, TileKeys.ShowTrack) ?? true
		};
	}
}

public static class PlaylistWidgetType
{
	public const string LocalId = "add-to-playlist";

	public const string QualifiedId = PlayerWidgetType.PluginId + "::" + LocalId;

	public const string PickerViewId = "playlist-picker";

	internal const string PlatformKey = "platform";

	public static WidgetTypeDescriptor Descriptor { get; } = new(
		LocalId,
		Strings.Playlist.Name(),
		Strings.Playlist.Description(),
		DefaultData: BuildDefaultData(),
		DataSchema: TileOptions.Schema([], [], [TileKeys.ShowTrack], []),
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
		var data = new JsonObject();
		TileOptions.AddDefaults(data);
		data[TileKeys.ShowTrack] = true;
		return data.ToJsonString();
	}

	internal static IReadOnlyList<UiElement> ConfigSection(JsonElement data)
	{
		var options = PlaylistOptions.Parse(data);
		return
		[
			new UiHeading { Key = "playlistHeading", Text = Strings.Playlist.Config.Heading() },
			new UiProse { Key = "playlistHint", Text = Strings.Playlist.Config.Hint() },
			PlayerConfigSession.Toggle(TileKeys.ShowTrack, Strings.Playlist.Config.ShowTrack(), options.ShowTrack),
			.. PickerSettings.Inputs(options.Tile)
		];
	}
}
