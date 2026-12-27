using MacroDeck.Ui.Dsl;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>
/// The app a small widget acts on, picked exactly as the player widget picks the one it shows, so a player and
/// its output, volume or playlist widget set to the same apps always agree.
/// </summary>
public sealed class FollowedApp
{
	private readonly IMediaSessionSource _source;
	private readonly PlayerStateResolver _resolver;

	public FollowedApp(AppFilter filter, IMediaSessionSource source, TimeProvider time)
	{
		_source = source;
		_resolver = new PlayerStateResolver(filter, time);
		Current = PlayerViewState.Initial;
	}

	public PlayerViewState Current { get; private set; }

	public MusicPlatform Platform => MusicPlatforms.Of(Current.AppId, Current.AppName);

	/// <summary>Picks again from what the media source reports now; returns whether anything changed.</summary>
	public bool Refresh()
	{
		var next = _resolver.Resolve(_source.Status, _source.Sessions, _ => null, Current);
		if (next == Current)
		{
			return false;
		}

		Current = next;
		return true;
	}
}

/// <summary>What every tile says while there is no app to act on, and the colours of the platforms.</summary>
public static class TileTexts
{
	public const string Starting = "state.starting";
	public const string WindowsOnly = "state.windowsOnly";
	public const string Failed = "state.failed";
	public const string AppNotRunning = "state.appNotRunning";
	public const string AppsNotRunning = "state.appsNotRunning";
	public const string OpenOneOf = "state.openOneOf";
	public const string OpenApp = "state.openApp";
	public const string NothingPlaying = "state.nothingPlaying";
	public const string StartSomething = "state.startSomething";

	/// <summary>The tile for a followed app that is not ready, or <c>null</c> when it is.</summary>
	public static TileState? NotReady(PlayerViewState player, string icon)
	{
		return player.Phase switch
		{
			PlayerPhase.Ready => null,
			PlayerPhase.Starting => new TileState { Icon = icon, Inactive = true, Title = new TileText(Starting) },
			PlayerPhase.Unsupported => new TileState { Icon = icon, Inactive = true, Title = new TileText(WindowsOnly) },
			PlayerPhase.Failed => new TileState { Icon = icon, Inactive = true, Title = new TileText(Failed) },
			PlayerPhase.AppNotRunning when player.MissingAppCount > 1 => new TileState
			{
				Icon = icon, Inactive = true, Title = new TileText(AppsNotRunning),
				Subtitle = new TileText(OpenOneOf, player.MissingAppName)
			},
			PlayerPhase.AppNotRunning => new TileState
			{
				Icon = icon, Inactive = true, Title = new TileText(AppNotRunning, player.MissingAppName),
				Subtitle = new TileText(OpenApp)
			},
			_ => new TileState
			{
				Icon = icon, Inactive = true, Title = new TileText(NothingPlaying), Subtitle = new TileText(StartSomething)
			}
		};
	}

	/// <summary>The shared texts; <c>null</c> for a key the widget localizes itself.</summary>
	public static UiText? Common(TileText text)
	{
		ArgumentNullException.ThrowIfNull(text);
		return text.Key switch
		{
			"" => UiText.Of(text.Argument),
			Starting => Strings.Widget.State.Starting(),
			WindowsOnly => Strings.Widget.State.WindowsOnly(),
			Failed => Strings.Widget.State.Failed(),
			AppNotRunning => Strings.Widget.State.AppNotRunning(text.Argument),
			AppsNotRunning => Strings.Widget.State.AppsNotRunning(),
			OpenOneOf => Strings.Widget.State.OpenOneOf(text.Argument),
			OpenApp => Strings.Widget.State.OpenApp(),
			NothingPlaying => Strings.Widget.State.NothingPlaying(),
			StartSomething => Strings.Widget.State.StartSomething(),
			// Typed: a bare null would convert to an absent UiText through its string conversion.
			_ => (UiText?)null
		};
	}

	public static string AccentOf(MusicPlatform platform)
	{
		return platform switch
		{
			MusicPlatform.Spotify => TileColors.Spotify,
			MusicPlatform.YouTubeMusic => TileColors.YouTubeMusic,
			MusicPlatform.Jellyfin => TileColors.Jellyfin,
			_ => TileColors.Output
		};
	}

	/// <summary>The app's name as the tile's second line, when the user wants it.</summary>
	public static TileText AppLine(TileOptions options, PlayerViewState player)
	{
		return options.ShowAppName && player.AppName.Length > 0 ? TileText.Literal(player.AppName) : TileText.None;
	}
}
