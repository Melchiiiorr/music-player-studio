using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Previews;
using MacroDeck.Ui.Runtime;
using MusicPlayerStudio.Widget.Output;
using MusicPlayerStudio.Widget.Playlist;
using MusicPlayerStudio.Widget.Volume;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>Scenarios of the small widgets for <c>macrodeck-plugin preview render</c> and Developer Tools.</summary>
internal static class TilePreviews
{
	[UiPreview("Output: headset", Profile = UiPreviewProfiles.Widget)]
	public static UiElement Output()
	{
		return TileView.Build(new UiState<TileState>(TileSamples.Output), TileOptions.Default, OutputWidgetSession.Localize, null);
	}

	[UiPreview("Output: default speakers", Profile = UiPreviewProfiles.Widget)]
	public static UiElement OutputDefault()
	{
		return TileView.Build(new UiState<TileState>(new TileState
		{
			Icon = UiIcons.DeviceSpeaker, Accent = TileColors.YouTubeMusic,
			Title = TileText.Literal("Haut-parleurs"), Subtitle = new TileText("output.defaultApp", "YouTube Music")
		}), TileOptions.Default, OutputWidgetSession.Localize, null);
	}

	[UiPreview("Output: app not open", Profile = UiPreviewProfiles.Widget)]
	public static UiElement OutputWaiting()
	{
		return TileView.Build(new UiState<TileState>(TileTexts.NotReady(new PlayerViewState
		{
			Phase = PlayerPhase.AppNotRunning, MissingAppName = "Spotify / YouTube Music", MissingAppCount = 2
		}, UiIcons.DeviceSpeaker)!), TileOptions.Default, OutputWidgetSession.Localize, null);
	}

	[UiPreview("Volume", Profile = UiPreviewProfiles.Widget)]
	public static UiElement Volume()
	{
		return VolumeView.Build(new UiState<VolumeState>(TileSamples.Volume), new VolumeOptions(), VolumeWidgetSession.Localize, []);
	}

	[UiPreview("Volume: mixer", Profile = UiPreviewProfiles.Widget)]
	public static UiElement VolumeMixer()
	{
		return VolumeView.Build(new UiState<VolumeState>(TileSamples.Volume with { Source = Accounts.VolumeSource.Mixer, Level = 0.8 }),
			new VolumeOptions(), VolumeWidgetSession.Localize, []);
	}

	[UiPreview("Volume: vertical", Profile = UiPreviewProfiles.Widget)]
	public static UiElement VolumeVertical()
	{
		return VolumeView.Build(new UiState<VolumeState>(TileSamples.Volume with { Accent = TileColors.YouTubeMusic, Level = 0.35 }),
			new VolumeOptions { Orientation = VolumeOrientations.Vertical }, VolumeWidgetSession.Localize, []);
	}

	[UiPreview("Volume: account missing", Profile = UiPreviewProfiles.Widget)]
	public static UiElement VolumeNotConnected()
	{
		return VolumeView.Build(new UiState<VolumeState>(VolumeWidgetSession.Describe(new VolumeOptions(),
				new PlayerViewState { Phase = PlayerPhase.Ready, AppId = "Spotify.exe", AppName = "Spotify", Title = "x" },
				Accounts.MusicPlatform.Spotify, Accounts.VolumeSource.App, canControlApp: false, VolumeReading.None)),
			new VolumeOptions(), VolumeWidgetSession.Localize, []);
	}

	[UiPreview("Output: custom icon", Profile = UiPreviewProfiles.Widget)]
	public static UiElement OutputCustomIcon()
	{
		return TileView.Build(new UiState<TileState>(TileSamples.Output),
			TileOptions.Default with { Icon = UiIcons.Zap, IconColor = "#ffb020" }, OutputWidgetSession.Localize, null);
	}

	[UiPreview("Volume: custom colours", Profile = UiPreviewProfiles.Widget)]
	public static UiElement VolumeCustom()
	{
		var options = new VolumeOptions { SpotifyColor = "#8a5cff", Tile = TileOptions.Default with { IconColor = "#ffffff" } };
		return VolumeView.Build(new UiState<VolumeState>(TileSamples.Volume with { Accent = options.SliderColor(Accounts.MusicPlatform.Spotify), Level = 1 }),
			options, VolumeWidgetSession.Localize, []);
	}

	[UiPreview("Playlist: picking", Profile = UiPreviewProfiles.Widget)]
	public static UiElement PlaylistPicking()
	{
		var picker = new UiState<PickerState>(new PickerState
		{
			Open = true,
			Title = new TileText("playlist.pickerTitle"),
			Items = PlaylistWidgetSession.Choices([new("1", "Chill", 12), new("2", "Running", 30), new("3", "Soirée", 8), new("4", "Road trip", 50)], new HashSet<string> { "2" })
		});
		return TileView.Build(new UiState<TileState>(TileSamples.Playlist), TileOptions.Default with { AccentColor = TileColors.Spotify },
			PlaylistWidgetSession.Localize, null, picker: new PickerBinding(picker, _ => { }, () => { }, null, _ => { }));
	}

	[UiPreview("Playlist: picking, no header", Profile = UiPreviewProfiles.Widget)]
	public static UiElement PlaylistPickingBare()
	{
		var picker = new UiState<PickerState>(new PickerState
		{
			Open = true,
			Items = PlaylistWidgetSession.Choices([new("1", "Chill", 12), new("2", "Running", 30), new("3", "Soirée", 8), new("4", "Road trip", 50)])
		});
		return TileView.Build(new UiState<TileState>(TileSamples.Playlist),
			TileOptions.Default with { AccentColor = TileColors.Spotify, PickerTitle = false, PickerArrows = false, PickerClose = false },
			PlaylistWidgetSession.Localize, null, picker: new PickerBinding(picker, _ => { }, () => { }, null, _ => { }));
	}

	[UiPreview("Output: picking", Profile = UiPreviewProfiles.Widget)]
	public static UiElement OutputPicking()
	{
		AudioOutputs();
		var picker = new UiState<PickerState>(new PickerState
		{
			Open = true,
			Title = new TileText("output.pickerTitle", "Spotify"),
			Items = OutputWidgetSession.Choices(new RouteReading("x", new Media.Audio.AppRoute("headset", true), AudioOutputs()))
		});
		return TileView.Build(new UiState<TileState>(TileSamples.Output), TileOptions.Default, OutputWidgetSession.Localize, null,
			picker: new PickerBinding(picker, _ => { }, () => { }, null, _ => { }));
	}

	private static IReadOnlyList<Media.Audio.AudioOutput> AudioOutputs()
	{
		return [new("speakers", "Haut-parleurs (Realtek)", true), new("headset", "Casque (Arctis 7)", false), new("tv", "LG TV (NVIDIA)", false)];
	}

	[UiPreview("Playlist", Profile = UiPreviewProfiles.Widget)]
	public static UiElement Playlist()
	{
		return TileView.Build(new UiState<TileState>(TileSamples.Playlist), TileOptions.Default, PlaylistWidgetSession.Localize, null);
	}

	[UiPreview("Playlist: added", Profile = UiPreviewProfiles.Widget)]
	public static UiElement PlaylistAdded()
	{
		return TileView.Build(new UiState<TileState>(PlaylistWidgetSession.Describe(new PlaylistOptions(), PlayerViewState.Initial,
			Accounts.MusicPlatform.Spotify, connected: true, adding: false, addedTo: "Chill")), TileOptions.Default,
			PlaylistWidgetSession.Localize, null);
	}
}
