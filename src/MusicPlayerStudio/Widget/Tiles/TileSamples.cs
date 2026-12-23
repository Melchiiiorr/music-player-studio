using MacroDeck.Ui.Components;
using MusicPlayerStudio.Widget.Volume;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>What the widget picker shows for the small widgets.</summary>
public static class TileSamples
{
	public static TileState Output { get; } = new()
	{
		Icon = UiIcons.DeviceHeadphones,
		Accent = TileColors.Spotify,
		Title = TileText.Literal("Casque"),
		Subtitle = TileText.Literal("Spotify")
	};

	public static VolumeState Volume { get; } = new()
	{
		Title = TileText.Literal("Spotify"),
		Accent = TileColors.Spotify,
		Level = 0.64,
		Source = Accounts.VolumeSource.App
	};

	public static TileState Playlist { get; } = new()
	{
		Icon = UiIcons.Plus,
		Accent = TileColors.YouTubeMusic,
		Title = new TileText("playlist.add"),
		Subtitle = TileText.Literal("Midnight City")
	};
}
