using System.Text.Json;
using System.Text.Json.Nodes;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Config;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Widgets;

namespace MusicPlayerStudio.Widget;

public static class PlayerWidgetType
{
	/// <summary>The <c>id</c> in <c>manifest.json</c>.</summary>
	public const string PluginId = "com.musicplayerstudio.music-player-studio";

	/// <summary>Stored in every widget of this type: never change it.</summary>
	public const string LocalId = "player";

	public const string QualifiedId = PluginId + "::" + LocalId;

	public static WidgetTypeDescriptor Descriptor { get; } = new(
		LocalId,
		Strings.Widget.Name(),
		Strings.Widget.Description(),
		DefaultData: BuildDefaultData(),
		DataSchema: BuildSchema(),
		HasConfiguration: true)
	{
		SupportsFlows = true,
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
		var defaults = WidgetOptions.Default;
		var data = new JsonObject
		{
			[WidgetKeys.Apps] = new JsonArray(),
			[WidgetKeys.FallbackToPlaying] = defaults.FallbackToPlaying,
			[WidgetKeys.Layout] = defaults.Layout,
			[WidgetKeys.Align] = defaults.Align,
			[WidgetKeys.CoverSize] = defaults.CoverSize,
			[WidgetKeys.CoverRadius] = defaults.CoverRadius,
			[WidgetKeys.TitleSize] = defaults.TitleSize,
			[WidgetKeys.ArtistSize] = defaults.ArtistSize,
			[WidgetKeys.AlbumSize] = defaults.AlbumSize,
			[WidgetKeys.AppNameSize] = defaults.AppNameSize,
			[WidgetKeys.TimeSize] = defaults.TimeSize,
			[WidgetKeys.ControlsSize] = defaults.ControlsSize,
			[WidgetKeys.TitleLines] = defaults.TitleLines,
			[WidgetKeys.ArtistLines] = defaults.ArtistLines,
			[WidgetKeys.TitleWeight] = defaults.TitleWeight,
			[WidgetKeys.AutoShrink] = defaults.AutoShrink,
			[WidgetKeys.ShowTitle] = defaults.ShowTitle,
			[WidgetKeys.ShowArtist] = defaults.ShowArtist,
			[WidgetKeys.ShowAlbum] = defaults.ShowAlbum,
			[WidgetKeys.ShowAppName] = defaults.ShowAppName,
			[WidgetKeys.ShowTimeline] = defaults.ShowTimeline,
			[WidgetKeys.ShowTimes] = defaults.ShowTimes,
			[WidgetKeys.ShowControls] = defaults.ShowControls,
			[WidgetKeys.BackgroundFromCover] = defaults.BackgroundFromCover,
			[WidgetKeys.DimWhenPaused] = defaults.DimWhenPaused
		};

		return data.ToJsonString();
	}

	/// <summary>
	/// What Macro Deck validates every save against. Deliberately permissive: the widget reads every value
	/// leniently (clamping numbers, falling back on unknown choices), and the standard appearance keys must
	/// accept the sample values Macro Deck probes them with.
	/// </summary>
	internal static string BuildSchema()
	{
		string[] strings =
		[
			WidgetKeys.App, WidgetKeys.Layout, WidgetKeys.Align, WidgetKeys.TitleWeight, WidgetKeys.TitleFont,
			WidgetKeys.TextFont, WidgetKeys.TitleColor, WidgetKeys.TextColor, WidgetKeys.AccentColor,
			WidgetKeys.ControlsColor, UiWidgetAppearanceKeys.BackgroundColor
		];
		string[] numbers =
		[
			WidgetKeys.CoverSize, WidgetKeys.CoverRadius, WidgetKeys.TitleSize, WidgetKeys.ArtistSize,
			WidgetKeys.AlbumSize, WidgetKeys.AppNameSize, WidgetKeys.TimeSize, WidgetKeys.ControlsSize,
			WidgetKeys.TitleLines, WidgetKeys.ArtistLines
		];
		string[] booleans =
		[
			WidgetKeys.FallbackToPlaying, WidgetKeys.AutoShrink, WidgetKeys.ShowTitle, WidgetKeys.ShowArtist,
			WidgetKeys.ShowAlbum, WidgetKeys.ShowAppName, WidgetKeys.ShowTimeline, WidgetKeys.ShowTimes,
			WidgetKeys.ShowControls, WidgetKeys.BackgroundFromCover, WidgetKeys.DimWhenPaused
		];

		var properties = new JsonObject();
		foreach (var key in strings)
		{
			properties[key] = new JsonObject { ["type"] = new JsonArray("string", "null") };
		}

		foreach (var key in numbers)
		{
			properties[key] = new JsonObject { ["type"] = new JsonArray("number", "null") };
		}

		foreach (var key in booleans)
		{
			properties[key] = new JsonObject { ["type"] = new JsonArray("boolean", "null") };
		}

		properties[UiWidgetAppearanceKeys.Border] = new JsonObject { ["type"] = "object" };
		properties[WidgetKeys.Flows] = new JsonObject { ["type"] = "array" };
		properties[WidgetKeys.Apps] = new JsonObject
		{
			["type"] = new JsonArray("array", "null"), ["items"] = new JsonObject { ["type"] = "string" }
		};

		var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
		return schema.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
	}
}
