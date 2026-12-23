using System.Globalization;
using System.Text.Json;
using MacroDeck.Ui.Config;

namespace MusicPlayerStudio.Widget;

public static class PlayerLayouts
{
	/// <summary>Picks the layout from the tile's shape: a cover on the left on wide tiles, on top on tall
	/// ones, and behind the text on square ones.</summary>
	public const string Auto = "auto";

	public const string CoverLeft = "cover-left";
	public const string CoverTop = "cover-top";
	public const string CoverBackground = "cover-background";
	public const string TextOnly = "text-only";

	public static readonly IReadOnlyList<string> All = [Auto, CoverLeft, CoverTop, CoverBackground, TextOnly];

	/// <summary>Width over height from which a cover on the left takes its row's full height.</summary>
	public const double WideAspect = 1.75;

	/// <summary>Width over height from which a cover on the left leaves room for the buttons beside it.</summary>
	public const double MediumAspect = 1.45;

	/// <summary>Width over height below which a tile is tall enough for a cover on top.</summary>
	public const double TallAspect = 0.75;
}

public static class TextAlignments
{
	public const string Auto = "auto";
	public const string Start = "start";
	public const string Center = "center";
	public const string End = "end";

	public static readonly IReadOnlyList<string> All = [Auto, Start, Center, End];
}

public static class TitleWeights
{
	public const string Regular = "regular";
	public const string Medium = "medium";
	public const string SemiBold = "semibold";
	public const string Bold = "bold";

	public static readonly IReadOnlyList<string> All = [Regular, Medium, SemiBold, Bold];
}

/// <summary>The widget's stored data keys. They are persisted in users' decks, so never rename one.</summary>
public static class WidgetKeys
{
	/// <summary>One app id, or <c>auto</c>: how widgets saved before <see cref="Apps" /> stored their app.</summary>
	public const string App = "app";

	/// <summary>The followed apps' ids, a list; empty or missing means automatic.</summary>
	public const string Apps = "apps";

	public const string AutoApp = "auto";
	public const string FallbackToPlaying = "fallbackToPlaying";
	public const string Layout = "layout";
	public const string Align = "align";
	public const string CoverSize = "coverSize";
	public const string CoverRadius = "coverRadius";
	public const string TitleSize = "titleSize";
	public const string ArtistSize = "artistSize";
	public const string AlbumSize = "albumSize";
	public const string AppNameSize = "appNameSize";
	public const string TimeSize = "timeSize";
	public const string ControlsSize = "controlsSize";
	public const string TitleLines = "titleLines";
	public const string ArtistLines = "artistLines";
	public const string TitleWeight = "titleWeight";
	public const string TitleFont = "titleFont";
	public const string TextFont = "textFont";
	public const string AutoShrink = "autoShrink";
	public const string ShowTitle = "showTitle";
	public const string ShowArtist = "showArtist";
	public const string ShowAlbum = "showAlbum";
	public const string ShowAppName = "showAppName";
	public const string ShowTimeline = "showTimeline";
	public const string ShowTimes = "showTimes";
	public const string ShowControls = "showControls";
	public const string TitleColor = "titleColor";
	public const string TextColor = "textColor";
	public const string AccentColor = "accentColorOverride";
	public const string ControlsColor = "controlsColor";
	public const string BackgroundFromCover = "backgroundFromCover";
	public const string DimWhenPaused = "dimWhenPaused";
	public const string Flows = "flows";
}

/// <summary>A widget's configuration, read leniently: a missing or malformed value takes its default and a
/// number outside its range is clamped, so a hand-edited or older configuration always draws.</summary>
public sealed record WidgetOptions
{
	public const double MinPercent = 40;
	public const double MaxPercent = 300;

	/// <summary>Which apps the widget follows.</summary>
	public AppFilter Filter { get; init; } = AppFilter.Automatic;

	/// <summary>The first followed app, or <c>auto</c>; setting it follows that one app alone.</summary>
	public string App
	{
		get => Filter.Apps.Count == 0 ? WidgetKeys.AutoApp : Filter.Apps[0];
		init => Filter = Filter.WithApps([value]);
	}

	public IReadOnlyList<string> Apps
	{
		get => Filter.Apps;
		init => Filter = Filter.WithApps(value);
	}

	public bool FallbackToPlaying
	{
		get => Filter.FallbackToPlaying;
		init => Filter = Filter.WithFallback(value);
	}

	public string Layout { get; init; } = PlayerLayouts.Auto;

	public string Align { get; init; } = TextAlignments.Auto;

	public double CoverSize { get; init; } = 100;

	public double CoverRadius { get; init; } = 12;

	public double TitleSize { get; init; } = 100;

	public double ArtistSize { get; init; } = 100;

	public double AlbumSize { get; init; } = 100;

	public double AppNameSize { get; init; } = 100;

	public double TimeSize { get; init; } = 100;

	public double ControlsSize { get; init; } = 100;

	public int TitleLines { get; init; } = 1;

	public int ArtistLines { get; init; } = 1;

	public string TitleWeight { get; init; } = TitleWeights.Bold;

	public string? TitleFont { get; init; }

	public string? TextFont { get; init; }

	public bool AutoShrink { get; init; } = true;

	public bool ShowTitle { get; init; } = true;

	public bool ShowArtist { get; init; } = true;

	public bool ShowAlbum { get; init; }

	public bool ShowAppName { get; init; } = true;

	public bool ShowTimeline { get; init; } = true;

	public bool ShowTimes { get; init; } = true;

	public bool ShowControls { get; init; } = true;

	public string? TitleColor { get; init; }

	public string? TextColor { get; init; }

	public string? AccentColor { get; init; }

	public string? ControlsColor { get; init; }

	public bool BackgroundFromCover { get; init; } = true;

	public bool DimWhenPaused { get; init; } = true;

	/// <summary>The standard background colour, <c>transparent</c>, or <c>null</c> for the tile's own.</summary>
	public string? BackgroundColor { get; init; }

	public bool FollowsPlayingApp => Filter.FollowsPlayingApp;

	public bool HasCover => Layout != PlayerLayouts.TextOnly;

	/// <summary>The alignment of the text beside or over a cover. A cover on top centres its own text when
	/// the alignment is <see cref="TextAlignments.Auto" />.</summary>
	public string EffectiveAlign => Align != TextAlignments.Auto ? Align : TextAlignments.Start;

	public static WidgetOptions Default { get; } = new();

	public static WidgetOptions Parse(JsonElement data)
	{
		var defaults = Default;
		var appearance = UiWidgetAppearance.Read(data);

		return new WidgetOptions
		{
			Filter = AppFilter.Read(data),
			Layout = OneOf(ReadString(data, WidgetKeys.Layout), PlayerLayouts.All, defaults.Layout),
			Align = OneOf(ReadString(data, WidgetKeys.Align), TextAlignments.All, defaults.Align),
			CoverSize = Percent(data, WidgetKeys.CoverSize, defaults.CoverSize, 20, 100),
			CoverRadius = Percent(data, WidgetKeys.CoverRadius, defaults.CoverRadius, 0, 50),
			TitleSize = Percent(data, WidgetKeys.TitleSize, defaults.TitleSize),
			ArtistSize = Percent(data, WidgetKeys.ArtistSize, defaults.ArtistSize),
			AlbumSize = Percent(data, WidgetKeys.AlbumSize, defaults.AlbumSize),
			AppNameSize = Percent(data, WidgetKeys.AppNameSize, defaults.AppNameSize),
			TimeSize = Percent(data, WidgetKeys.TimeSize, defaults.TimeSize),
			ControlsSize = Percent(data, WidgetKeys.ControlsSize, defaults.ControlsSize),
			TitleLines = Lines(data, WidgetKeys.TitleLines, defaults.TitleLines),
			ArtistLines = Lines(data, WidgetKeys.ArtistLines, defaults.ArtistLines),
			TitleWeight = OneOf(ReadString(data, WidgetKeys.TitleWeight), TitleWeights.All, defaults.TitleWeight),
			TitleFont = NonEmpty(ReadString(data, WidgetKeys.TitleFont)),
			TextFont = NonEmpty(ReadString(data, WidgetKeys.TextFont)),
			AutoShrink = ReadBool(data, WidgetKeys.AutoShrink) ?? defaults.AutoShrink,
			ShowTitle = ReadBool(data, WidgetKeys.ShowTitle) ?? defaults.ShowTitle,
			ShowArtist = ReadBool(data, WidgetKeys.ShowArtist) ?? defaults.ShowArtist,
			ShowAlbum = ReadBool(data, WidgetKeys.ShowAlbum) ?? defaults.ShowAlbum,
			ShowAppName = ReadBool(data, WidgetKeys.ShowAppName) ?? defaults.ShowAppName,
			ShowTimeline = ReadBool(data, WidgetKeys.ShowTimeline) ?? defaults.ShowTimeline,
			ShowTimes = ReadBool(data, WidgetKeys.ShowTimes) ?? defaults.ShowTimes,
			ShowControls = ReadBool(data, WidgetKeys.ShowControls) ?? defaults.ShowControls,
			TitleColor = ColorMath.Normalize(ReadString(data, WidgetKeys.TitleColor)),
			TextColor = ColorMath.Normalize(ReadString(data, WidgetKeys.TextColor)),
			AccentColor = ColorMath.Normalize(ReadString(data, WidgetKeys.AccentColor)),
			ControlsColor = ColorMath.Normalize(ReadString(data, WidgetKeys.ControlsColor)),
			BackgroundFromCover = ReadBool(data, WidgetKeys.BackgroundFromCover) ?? defaults.BackgroundFromCover,
			DimWhenPaused = ReadBool(data, WidgetKeys.DimWhenPaused) ?? defaults.DimWhenPaused,
			BackgroundColor = string.Equals(appearance.BackgroundColor, ColorMath.Transparent, StringComparison.OrdinalIgnoreCase)
				? ColorMath.Transparent
				: ColorMath.Normalize(appearance.BackgroundColor)
		};
	}

	internal static string? ReadString(JsonElement data, string key)
	{
		return data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(key, out var value)
			&& value.ValueKind == JsonValueKind.String
				? value.GetString()
				: null;
	}

	internal static bool? ReadBool(JsonElement data, string key)
	{
		return data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(key, out var value)
			&& value.ValueKind is JsonValueKind.True or JsonValueKind.False
				? value.GetBoolean()
				: null;
	}

	internal static double? ReadNumber(JsonElement data, string key)
	{
		if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(key, out var value))
		{
			return null;
		}

		return value.ValueKind switch
		{
			JsonValueKind.Number when value.TryGetDouble(out var number) && double.IsFinite(number) => number,
			JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture,
				out var parsed) && double.IsFinite(parsed) => parsed,
			_ => null
		};
	}

	internal static double Percent(JsonElement data, string key, double fallback, double min = MinPercent,
		double max = MaxPercent)
	{
		return ReadNumber(data, key) is { } value ? Math.Clamp(value, min, max) : fallback;
	}

	private static int Lines(JsonElement data, string key, int fallback)
	{
		return ReadNumber(data, key) is { } value ? (int)Math.Clamp(Math.Round(value), 1, 3) : fallback;
	}

	internal static string OneOf(string? value, IReadOnlyList<string> allowed, string fallback)
	{
		return value is not null && allowed.Contains(value, StringComparer.Ordinal) ? value : fallback;
	}

	private static string? NonEmpty(string? value)
	{
		return string.IsNullOrWhiteSpace(value) ? null : value;
	}
}
