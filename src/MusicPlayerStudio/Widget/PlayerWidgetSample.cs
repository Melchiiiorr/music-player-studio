using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.References;
using MacroDeck.Ui.Previews;
using MacroDeck.Ui.Runtime;

namespace MusicPlayerStudio.Widget;

/// <summary>A representative state for the widget picker and the developer previews. Reads nothing live.</summary>
public static class PlayerWidgetSample
{
	public static DateTimeOffset Clock => DateTimeOffset.UnixEpoch;

	public static PlayerViewState State => new()
	{
		Phase = PlayerPhase.Ready,
		SessionKey = "sample",
		AppName = "Spotify",
		Title = "Midnight Drive",
		Artist = "The Night Owls",
		Album = "City Lights",
		IsPlaying = true,
		CoverColor = SampleCover.Current is null ? "#a33b2c" : SampleCover.AverageColor,
		Artwork = SampleCover.Current,
		Progress = UiProgressReference.Halted(83_000, DateTimeOffset.UnixEpoch, 221_000),
		CanTogglePlayPause = true,
		CanSkipNext = true,
		CanSkipPrevious = true
	};
}

/// <summary>Scenarios for <c>macrodeck-plugin preview render</c> and Developer Tools.</summary>
internal static class PlayerWidgetViewPreviews
{
	[UiPreview("Automatic", Profile = UiPreviewProfiles.Widget)]
	public static UiElement Automatic()
	{
		return Build(WidgetOptions.Default, PlayerWidgetSample.State);
	}

	[UiPreview("Cover on the left", Profile = UiPreviewProfiles.Widget)]
	public static UiElement CoverLeft()
	{
		return Build(WidgetOptions.Default with { Layout = PlayerLayouts.CoverLeft }, PlayerWidgetSample.State);
	}

	[UiPreview("Cover on top", Profile = UiPreviewProfiles.Widget)]
	public static UiElement CoverTop()
	{
		return Build(WidgetOptions.Default with { Layout = PlayerLayouts.CoverTop }, PlayerWidgetSample.State);
	}

	[UiPreview("Cover as background", Profile = UiPreviewProfiles.Widget)]
	public static UiElement CoverBackground()
	{
		return Build(WidgetOptions.Default with { Layout = PlayerLayouts.CoverBackground }, PlayerWidgetSample.State);
	}

	[UiPreview("Text only", Profile = UiPreviewProfiles.Widget)]
	public static UiElement TextOnly()
	{
		return Build(WidgetOptions.Default with { Layout = PlayerLayouts.TextOnly }, PlayerWidgetSample.State);
	}

	[UiPreview("Big title", Profile = UiPreviewProfiles.Widget)]
	public static UiElement BigTitle()
	{
		return Build(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.CoverLeft, TitleSize = 170, ArtistSize = 140, TitleLines = 2, ShowAlbum = true
		}, PlayerWidgetSample.State);
	}

	[UiPreview("Paused", Profile = UiPreviewProfiles.Widget)]
	public static UiElement Paused()
	{
		return Build(WidgetOptions.Default, PlayerWidgetSample.State with { IsPlaying = false });
	}

	[UiPreview("Long title", Profile = UiPreviewProfiles.Widget)]
	public static UiElement LongTitle()
	{
		return Build(WidgetOptions.Default with { Layout = PlayerLayouts.CoverLeft, TitleLines = 2 },
			PlayerWidgetSample.State with
			{
				Title = "A very long song title that does not fit on one line (Extended Remix)",
				Artist = "Chanceko, Sadandsolo et thaHomey"
			});
	}

	[UiPreview("No cover", Profile = UiPreviewProfiles.Widget)]
	public static UiElement NoCover()
	{
		return Build(WidgetOptions.Default, PlayerWidgetSample.State with { Artwork = null, CoverColor = null });
	}

	[UiPreview("Light background", Profile = UiPreviewProfiles.Widget)]
	public static UiElement LightBackground()
	{
		return Build(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.CoverLeft, BackgroundColor = "#f4f1ea", AccentColor = "#d1492e"
		}, PlayerWidgetSample.State);
	}

	[UiPreview("Custom colors and fonts", Profile = UiPreviewProfiles.Widget)]
	public static UiElement CustomColors()
	{
		return Build(WidgetOptions.Default with
		{
			Layout = PlayerLayouts.TextOnly, BackgroundColor = "#0f172a", TitleColor = "#fde68a",
			TextColor = "#93c5fd", AccentColor = "#f472b6", TitleSize = 140, ShowAlbum = true
		}, PlayerWidgetSample.State);
	}

	[UiPreview("Nothing playing", Profile = UiPreviewProfiles.Widget)]
	public static UiElement NothingPlaying()
	{
		return Build(WidgetOptions.Default with { Layout = PlayerLayouts.CoverLeft },
			new PlayerViewState { Phase = PlayerPhase.NothingPlaying });
	}

	[UiPreview("App not open", Profile = UiPreviewProfiles.Widget)]
	public static UiElement AppNotOpen()
	{
		return Build(WidgetOptions.Default with { App = "Spotify.exe" },
			new PlayerViewState { Phase = PlayerPhase.AppNotRunning, MissingAppName = "Spotify" });
	}

	private static UiElement Build(WidgetOptions options, PlayerViewState state)
	{
		return PlayerWidgetView.Build(new UiState<PlayerViewState>(state),
			new UiState<DateTimeOffset>(PlayerWidgetSample.Clock), options, null);
	}
}
