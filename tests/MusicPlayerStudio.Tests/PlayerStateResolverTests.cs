using MacroDeck.Plugin.Testing;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget;
using NUnit.Framework;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class PlayerStateResolverTests
{
	private ManualTimeProvider _time = null!;

	[SetUp]
	public void SetUp()
	{
		_time = new ManualTimeProvider(Sessions.Now);
	}

	[Test]
	public void Automatic_follows_the_app_that_is_playing()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);

		var state = Resolve(resolver, Sessions.Browser(), Sessions.Spotify());

		Assert.That(state.Phase, Is.EqualTo(PlayerPhase.Ready));
		Assert.That(state.AppName, Is.EqualTo("Spotify"));
		Assert.That(state.Title, Is.EqualTo("Spooky"));
		Assert.That(state.Artist, Is.EqualTo("Chanceko, Sadandsolo et thaHomey"));
		Assert.That(state.IsPlaying, Is.True);
	}

	[Test]
	public void Automatic_does_not_flicker_between_two_apps_that_both_play()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);
		var first = Resolve(resolver, Sessions.Spotify(current: false),
			Sessions.Browser(status: MediaPlaybackStatus.Playing, current: true));

		var second = Resolve(resolver, Sessions.Spotify(current: true),
			Sessions.Browser(status: MediaPlaybackStatus.Playing, current: false), previous: first);

		Assert.That(first.AppName, Is.EqualTo("Microsoft Edge"), "the current session wins among playing ones");
		Assert.That(second.AppName, Is.EqualTo("Microsoft Edge"), "the shown session stays while it plays");
	}

	[Test]
	public void Automatic_moves_to_the_app_that_starts_playing()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);
		var first = Resolve(resolver, Sessions.Spotify(status: MediaPlaybackStatus.Paused), Sessions.Browser());

		var second = Resolve(resolver, Sessions.Spotify(status: MediaPlaybackStatus.Paused),
			Sessions.Browser(status: MediaPlaybackStatus.Playing), previous: first);

		Assert.That(second.AppName, Is.EqualTo("Microsoft Edge"));
	}

	[Test]
	public void A_chosen_app_is_shown_even_while_another_one_plays()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "Spotify.exe" }, _time);

		var state = Resolve(resolver, Sessions.Browser(status: MediaPlaybackStatus.Playing),
			Sessions.Spotify(status: MediaPlaybackStatus.Paused));

		Assert.That(state.AppName, Is.EqualTo("Spotify"));
		Assert.That(state.IsPlaying, Is.False);
	}

	[Test]
	public void A_chosen_app_that_is_not_open_says_so()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "Spotify.exe" }, _time);

		var state = Resolve(resolver, Sessions.Browser(status: MediaPlaybackStatus.Playing));

		Assert.That(state.Phase, Is.EqualTo(PlayerPhase.AppNotRunning));
		Assert.That(state.MissingAppName, Is.EqualTo("Spotify"));
		Assert.That(state.HasSession, Is.False, "no buttons may control another app");
	}

	[Test]
	public void A_chosen_app_that_is_not_open_can_fall_back_to_what_plays()
	{
		var resolver = new PlayerStateResolver(
			WidgetOptions.Default with { App = "Spotify.exe", FallbackToPlaying = true }, _time);

		var state = Resolve(resolver, Sessions.Browser(status: MediaPlaybackStatus.Playing));

		Assert.That(state.AppName, Is.EqualTo("Microsoft Edge"));
	}

	[Test]
	public void The_app_id_is_matched_without_regard_to_case()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "spotify.EXE" }, _time);

		Assert.That(Resolve(resolver, Sessions.Spotify()).AppName, Is.EqualTo("Spotify"));
	}

	[Test]
	public void Nothing_open_reads_as_nothing_playing()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);

		Assert.That(Resolve(resolver).Phase, Is.EqualTo(PlayerPhase.NothingPlaying));
	}

	[TestCase(MediaSourceStatus.Starting, PlayerPhase.Starting)]
	[TestCase(MediaSourceStatus.Failed, PlayerPhase.Failed)]
	[TestCase(MediaSourceStatus.Unsupported, PlayerPhase.Unsupported)]
	public void The_source_status_shows_until_there_are_sessions(MediaSourceStatus status, PlayerPhase phase)
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);

		var state = resolver.Resolve(status, [], _ => null, PlayerViewState.Initial);

		Assert.That(state.Phase, Is.EqualTo(phase));
	}

	[Test]
	public void A_playing_track_advances_and_a_paused_one_is_halted()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);

		var playing = Resolve(resolver, Sessions.Spotify());
		var paused = Resolve(resolver, Sessions.Spotify(status: MediaPlaybackStatus.Paused), previous: playing);

		Assert.That(playing.Progress, Is.Not.Null);
		Assert.That(playing.Progress!.DurationMs, Is.EqualTo(221_000));
		Assert.That(PlayerStateResolver.Predict(playing.Progress, Sessions.Now.AddSeconds(10)),
			Is.EqualTo(41_000).Within(1));
		Assert.That(PlayerStateResolver.Predict(paused.Progress!, Sessions.Now.AddSeconds(10)),
			Is.EqualTo(31_000).Within(1));
	}

	[Test]
	public void A_new_position_on_the_same_course_keeps_the_previous_timeline()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);
		var first = Resolve(resolver, Sessions.Spotify());

		_time.Advance(TimeSpan.FromSeconds(5));
		var drifted = Sessions.Spotify() with
		{
			Position = TimeSpan.FromSeconds(36.4), PositionUpdatedAt = _time.GetUtcNow()
		};
		var second = Resolve(resolver, drifted, previous: first);

		Assert.That(second.Progress, Is.SameAs(first.Progress), "an unchanged timeline sends no patch");
	}

	[Test]
	public void A_seek_replaces_the_timeline()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);
		var first = Resolve(resolver, Sessions.Spotify());

		var seeked = Resolve(resolver, Sessions.Spotify() with { Position = TimeSpan.FromSeconds(120) }, previous: first);

		Assert.That(seeked.Progress, Is.Not.SameAs(first.Progress));
	}

	[Test]
	public void An_app_without_a_timeline_shows_no_progress()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);

		var state = Resolve(resolver, Sessions.Spotify() with { Duration = null, Position = null });

		Assert.That(state.Progress, Is.Null);
	}

	[Test]
	public void The_cover_colour_comes_from_the_artwork()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);

		var state = Resolve(resolver, Sessions.Spotify() with { Artwork = Sessions.Cover(color: "#123456") });

		Assert.That(state.CoverColor, Is.EqualTo("#123456"));
	}

	private static PlayerViewState Resolve(
		PlayerStateResolver resolver,
		params MediaSessionSnapshot[] sessions)
	{
		return resolver.Resolve(MediaSourceStatus.Ready, sessions, _ => null, PlayerViewState.Initial);
	}

	private static PlayerViewState Resolve(
		PlayerStateResolver resolver,
		MediaSessionSnapshot first,
		MediaSessionSnapshot? second = null,
		PlayerViewState? previous = null)
	{
		MediaSessionSnapshot[] sessions = second is null ? [first] : [first, second];
		return resolver.Resolve(MediaSourceStatus.Ready, sessions, _ => null, previous ?? PlayerViewState.Initial);
	}
}

/// <summary>Skipping a track in apps such as YouTube Music closes their media session and opens a new one,
/// sometimes under another id. The widget must ride that out instead of saying the app is closed.</summary>
[TestFixture]
public sealed class SessionReplacementTests
{
	private ManualTimeProvider _time = null!;

	[SetUp]
	public void SetUp()
	{
		_time = new ManualTimeProvider(Sessions.Now);
	}

	[Test]
	public void A_session_that_vanishes_for_a_moment_keeps_its_track_on_screen()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "Spotify.exe" }, _time);
		var shown = Resolve(resolver, PlayerViewState.Initial, Sessions.Spotify());

		var during = Resolve(resolver, shown);
		_time.Advance(TimeSpan.FromSeconds(1));
		var after = Resolve(resolver, during, Sessions.Spotify(title: "Next track"));

		Assert.That(during, Is.SameAs(shown), "no 'not open' flash, and no patch at all");
		Assert.That(after.Title, Is.EqualTo("Next track"));
		Assert.That(resolver.HoldUntil, Is.Null);
	}

	[Test]
	public void An_app_that_really_closed_says_so_once_the_grace_is_over()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "Spotify.exe" }, _time);
		var shown = Resolve(resolver, PlayerViewState.Initial, Sessions.Spotify());

		var held = Resolve(resolver, shown);
		Assert.That(resolver.HoldUntil, Is.EqualTo(Sessions.Now + PlayerStateResolver.LossGrace));

		_time.Advance(PlayerStateResolver.LossGrace);
		var closed = Resolve(resolver, held);

		Assert.That(closed.Phase, Is.EqualTo(PlayerPhase.AppNotRunning));
		Assert.That(resolver.HoldUntil, Is.Null);
	}

	[Test]
	public void Automatic_mode_does_not_flash_nothing_playing_either()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default, _time);
		var shown = Resolve(resolver, PlayerViewState.Initial, Sessions.Spotify());

		Assert.That(Resolve(resolver, shown), Is.SameAs(shown));
	}

	[Test]
	public void A_session_emptied_while_the_next_track_loads_keeps_the_last_track()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "Spotify.exe" }, _time);
		var shown = Resolve(resolver, PlayerViewState.Initial, Sessions.Spotify());

		var loading = Resolve(resolver, shown, Sessions.Spotify(title: "", artist: ""));

		Assert.That(loading, Is.SameAs(shown));
	}

	[Test]
	public void The_chosen_app_is_recognized_when_it_comes_back_under_another_id()
	{
		var resolver = new PlayerStateResolver(
			WidgetOptions.Default with { App = "com.github.th-ch.youtube-music" }, _time);
		var exeSession = Sessions.Spotify(title: "Spooky") with
		{
			Key = "YouTube Music.exe", AppId = "YouTube Music.exe", AppName = "YouTube Music"
		};

		var state = Resolve(resolver, PlayerViewState.Initial, Sessions.Browser(status: MediaPlaybackStatus.Playing), exeSession);

		Assert.That(state.Phase, Is.EqualTo(PlayerPhase.Ready));
		Assert.That(state.SessionKey, Is.EqualTo("YouTube Music.exe"));
	}

	[Test]
	public void Another_app_is_never_taken_for_the_chosen_one()
	{
		var resolver = new PlayerStateResolver(WidgetOptions.Default with { App = "YouTube Music.exe" }, _time);

		var state = Resolve(resolver, PlayerViewState.Initial, Sessions.Spotify(), Sessions.Browser());

		Assert.That(state.Phase, Is.EqualTo(PlayerPhase.AppNotRunning));
	}

	private static PlayerViewState Resolve(PlayerStateResolver resolver, PlayerViewState previous,
		params MediaSessionSnapshot[] sessions)
	{
		return resolver.Resolve(MediaSourceStatus.Ready, sessions, _ => null, previous);
	}
}

/// <summary>A widget tied to two or three platforms shows only them, whatever else makes sound.</summary>
[TestFixture]
public sealed class MultipleAppsTests
{
	private readonly ManualTimeProvider _time = new(Sessions.Now);

	private static readonly WidgetOptions _spotifyAndYouTubeMusic = WidgetOptions.Default with
	{
		Apps = ["Spotify.exe", "com.github.th-ch.youtube-music"]
	};

	private static MediaSessionSnapshot YouTubeMusic(MediaPlaybackStatus status = MediaPlaybackStatus.Playing)
	{
		return Sessions.Spotify(title: "Song on YT", status: status) with
		{
			Key = "com.github.th-ch.youtube-music", AppId = "com.github.th-ch.youtube-music", AppName = "YouTube Music"
		};
	}

	[Test]
	public void Only_the_chosen_platforms_are_shown_even_when_something_else_plays()
	{
		var resolver = new PlayerStateResolver(_spotifyAndYouTubeMusic, _time);

		var state = Resolve(resolver, Sessions.Browser(status: MediaPlaybackStatus.Playing, current: true),
			Sessions.Spotify(status: MediaPlaybackStatus.Paused));

		Assert.That(state.AppName, Is.EqualTo("Spotify"));
	}

	[Test]
	public void The_chosen_platform_that_plays_wins()
	{
		var resolver = new PlayerStateResolver(_spotifyAndYouTubeMusic, _time);

		var state = Resolve(resolver, Sessions.Spotify(status: MediaPlaybackStatus.Paused), YouTubeMusic());

		Assert.That(state.AppName, Is.EqualTo("YouTube Music"));
		Assert.That(state.Title, Is.EqualTo("Song on YT"));
	}

	[Test]
	public void None_of_the_chosen_platforms_open_names_them_all()
	{
		var resolver = new PlayerStateResolver(_spotifyAndYouTubeMusic, _time);

		var state = Resolve(resolver, Sessions.Browser(status: MediaPlaybackStatus.Playing));

		Assert.That(state.Phase, Is.EqualTo(PlayerPhase.AppNotRunning));
		Assert.That(state.MissingAppCount, Is.EqualTo(2));
		Assert.That(state.MissingAppName, Is.EqualTo("Spotify / YouTube Music"));
	}

	[Test]
	public void The_list_is_read_and_cleaned()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new Dictionary<string, object?>
		{
			["apps"] = new[] { "Spotify.exe", "", "auto", "spotify.EXE", "Deezer.exe" }
		}));

		Assert.That(options.Apps, Is.EqualTo(new[] { "Spotify.exe", "Deezer.exe" }));
		Assert.That(options.FollowsPlayingApp, Is.False);
	}

	[Test]
	public void An_older_widget_with_one_app_keeps_it()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new { app = "Spotify.exe" }));

		Assert.That(options.Apps, Is.EqualTo(new[] { "Spotify.exe" }));
	}

	[Test]
	public void Clearing_the_list_of_an_older_widget_means_automatic()
	{
		var options = WidgetOptions.Parse(Surfaces.Data(new Dictionary<string, object?>
		{
			["app"] = "Spotify.exe", ["apps"] = Array.Empty<string>()
		}));

		Assert.That(options.FollowsPlayingApp, Is.True);
	}

	[Test]
	public void Two_option_sets_with_the_same_apps_are_equal()
	{
		Assert.That(WidgetOptions.Default with { Apps = ["A.exe", "B.exe"] },
			Is.EqualTo(WidgetOptions.Default with { Apps = ["a.exe", "B.EXE"] }));
	}

	private static PlayerViewState Resolve(PlayerStateResolver resolver, params MediaSessionSnapshot[] sessions)
	{
		return resolver.Resolve(MediaSourceStatus.Ready, sessions, _ => null, PlayerViewState.Initial);
	}
}
