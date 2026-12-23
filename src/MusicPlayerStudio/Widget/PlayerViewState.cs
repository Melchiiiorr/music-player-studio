using MacroDeck.Ui.Model.References;
using MacroDeck.Ui.Model.Resources;
using MusicPlayerStudio.Media;

namespace MusicPlayerStudio.Widget;

public enum PlayerPhase
{
	Starting,
	Unsupported,
	Failed,
	NothingPlaying,
	AppNotRunning,
	Ready
}

/// <summary>Everything a widget draws, derived from one media snapshot. Equal states produce no patch.</summary>
public sealed record PlayerViewState
{
	public PlayerPhase Phase { get; init; }

	/// <summary>The session the transport buttons control.</summary>
	public string? SessionKey { get; init; }

	public string AppName { get; init; } = string.Empty;

	/// <summary>The id of the app shown, as its media session reports it.</summary>
	public string AppId { get; init; } = string.Empty;

	/// <summary>For <see cref="PlayerPhase.AppNotRunning" />: the followed app that is not open, or the followed apps' names joined for a sentence
	/// ("Spotify or YouTube Music") when several are expected.</summary>
	public string MissingAppName { get; init; } = string.Empty;

	/// <summary>How many followed apps are expected; above one the widget says none of them is open.</summary>
	public int MissingAppCount { get; init; } = 1;

	public string Title { get; init; } = string.Empty;

	public string Artist { get; init; } = string.Empty;

	public string Album { get; init; } = string.Empty;

	public bool IsPlaying { get; init; }

	public UiProgressReference? Progress { get; init; }

	public UiResource? Artwork { get; init; }

	/// <summary>The cover's average colour, <c>#rrggbb</c>.</summary>
	public string? CoverColor { get; init; }

	public bool CanTogglePlayPause { get; init; }

	public bool CanSkipNext { get; init; }

	public bool CanSkipPrevious { get; init; }

	public bool HasTrack => Phase == PlayerPhase.Ready && (Title.Length > 0 || Artist.Length > 0);

	public bool IsPaused => HasTrack && !IsPlaying;

	public bool HasSession => Phase == PlayerPhase.Ready && SessionKey is not null;

	public static PlayerViewState Initial { get; } = new() { Phase = PlayerPhase.Starting };
}

/// <summary>
/// Picks the session a widget follows and turns it into a <see cref="PlayerViewState" />. One per widget
/// session: it remembers which session it showed last, so two apps playing at once do not make the widget
/// flicker between them, and it keeps the previous timeline reference while the new one predicts the same
/// second.
/// </summary>
public sealed class PlayerStateResolver
{
	private static readonly TimeSpan _driftTolerance = TimeSpan.FromMilliseconds(1500);

	/// <summary>
	/// How long the track stays on screen after its app's media session vanished. Many apps (YouTube Music,
	/// browsers, other Electron and Chromium based players) close their session and open a new one when the track
	/// changes, so a skip would otherwise flash "not open" or "nothing playing" for a moment.
	/// </summary>
	public static readonly TimeSpan LossGrace = TimeSpan.FromSeconds(6);

	private readonly AppFilter _filter;
	private readonly TimeProvider _time;
	private string? _lastKey;
	private DateTimeOffset? _lostAt;

	public PlayerStateResolver(WidgetOptions options, TimeProvider time)
		: this(options.Filter, time)
	{
	}

	public PlayerStateResolver(AppFilter filter, TimeProvider time)
	{
		ArgumentNullException.ThrowIfNull(filter);

		_filter = filter;
		_time = time;
	}

	/// <summary>When the track shown is being held after its session vanished, the instant to resolve again
	/// at, so a real close still shows once the grace is over; otherwise <c>null</c>.</summary>
	public DateTimeOffset? HoldUntil => _lostAt + LossGrace;

	public MediaSessionSnapshot? Select(IReadOnlyList<MediaSessionSnapshot> sessions, out bool appMissing)
	{
		appMissing = false;

		if (!_filter.FollowsPlayingApp)
		{
			var mine = sessions.Where(_filter.MatchesById).ToList();
			if (mine.Count == 0)
			{
				// Some apps register under more than one id (the exe's name, a packaged or Electron id) and may
				// come back under the other one after a track change: the same app by name is still the app.
				mine = sessions.Where(_filter.MatchesByName).ToList();
			}

			if (mine.Count > 0)
			{
				return Remember(Pick(mine));
			}

			if (!_filter.FallbackToPlaying)
			{
				appMissing = true;
				_lastKey = null;
				return null;
			}
		}

		var withTrack = sessions.Where(session => session.HasTrack).ToList();
		var candidates = withTrack.Count > 0 ? withTrack : sessions.ToList();
		return candidates.Count == 0 ? Remember(null) : Remember(Pick(candidates));
	}

	public PlayerViewState Resolve(
		MediaSourceStatus status,
		IReadOnlyList<MediaSessionSnapshot> sessions,
		Func<MediaSessionSnapshot, UiResource?> artwork,
		PlayerViewState previous)
	{
		ArgumentNullException.ThrowIfNull(sessions);
		ArgumentNullException.ThrowIfNull(artwork);
		ArgumentNullException.ThrowIfNull(previous);

		var fresh = ResolveFresh(status, sessions, artwork, previous);

		// The shown track's session is gone, or its app emptied it while loading the next track: keep showing
		// the track for a short grace, in case the app is only replacing its session.
		var lost = fresh.Phase is PlayerPhase.AppNotRunning or PlayerPhase.NothingPlaying or PlayerPhase.Failed
			|| (fresh.Phase == PlayerPhase.Ready && IsBlank(fresh) && fresh.AppName == previous.AppName);
		if (!lost || status == MediaSourceStatus.Unsupported)
		{
			_lostAt = null;
			return fresh;
		}

		if (previous.Phase == PlayerPhase.Ready && !IsBlank(previous))
		{
			var now = _time.GetUtcNow();
			_lostAt ??= now;
			if (now < _lostAt.Value + LossGrace)
			{
				return previous;
			}
		}

		_lostAt = null;
		return fresh;
	}

	private PlayerViewState ResolveFresh(
		MediaSourceStatus status,
		IReadOnlyList<MediaSessionSnapshot> sessions,
		Func<MediaSessionSnapshot, UiResource?> artwork,
		PlayerViewState previous)
	{
		if (status == MediaSourceStatus.Unsupported)
		{
			return new PlayerViewState { Phase = PlayerPhase.Unsupported };
		}

		if (sessions.Count == 0 && status is MediaSourceStatus.Starting or MediaSourceStatus.Failed)
		{
			return new PlayerViewState
			{
				Phase = status == MediaSourceStatus.Starting ? PlayerPhase.Starting : PlayerPhase.Failed
			};
		}

		var session = Select(sessions, out var appMissing);
		if (appMissing)
		{
			return new PlayerViewState
			{
				Phase = PlayerPhase.AppNotRunning,
				MissingAppName = _filter.Names.Count > 1 ? string.Join(" / ", _filter.Names) : AppNames.FromAppId(_filter.Apps[0]),
				MissingAppCount = _filter.Apps.Count
			};
		}

		if (session is null)
		{
			return new PlayerViewState { Phase = PlayerPhase.NothingPlaying };
		}

		var sameSession = previous.SessionKey == session.Key;
		return new PlayerViewState
		{
			Phase = PlayerPhase.Ready,
			SessionKey = session.Key,
			AppId = session.AppId,
			AppName = session.AppName,
			Title = session.Title,
			Artist = session.Artist,
			Album = session.Album,
			IsPlaying = session.IsPlaying,
			Progress = ResolveProgress(session, sameSession ? previous.Progress : null),
			Artwork = artwork(session) ?? (sameSession && session.Artwork is not null ? previous.Artwork : null),
			CoverColor = ColorMath.Normalize(session.Artwork?.AverageColor),
			CanTogglePlayPause = session.CanTogglePlayPause,
			CanSkipNext = session.CanSkipNext,
			CanSkipPrevious = session.CanSkipPrevious
		};
	}

	private static bool IsBlank(PlayerViewState state)
	{
		return string.IsNullOrWhiteSpace(state.Title) && string.IsNullOrWhiteSpace(state.Artist);
	}

	private MediaSessionSnapshot Pick(List<MediaSessionSnapshot> candidates)
	{
		var anyPlaying = candidates.Any(candidate => candidate.IsPlaying);

		var last = _lastKey is null ? null : candidates.FirstOrDefault(candidate => candidate.Key == _lastKey);
		if (last is not null && (last.IsPlaying || !anyPlaying))
		{
			return last;
		}

		var pool = anyPlaying ? candidates.Where(candidate => candidate.IsPlaying).ToList() : candidates;
		return pool.FirstOrDefault(candidate => candidate.IsCurrent) ?? pool[0];
	}

	private MediaSessionSnapshot? Remember(MediaSessionSnapshot? session)
	{
		_lastKey = session?.Key;
		return session;
	}

	private UiProgressReference? ResolveProgress(MediaSessionSnapshot session, UiProgressReference? previous)
	{
		if (session.Duration is not { } duration || duration <= TimeSpan.Zero || session.Position is not { } position)
		{
			return null;
		}

		var now = _time.GetUtcNow();
		var durationMs = (long)duration.TotalMilliseconds;
		var advancing = session.IsPlaying;

		UiProgressReference next;
		if (advancing)
		{
			next = UiProgressReference.Advancing((long)position.TotalMilliseconds, session.PositionUpdatedAt, durationMs);
		}
		else
		{
			next = UiProgressReference.Halted((long)position.TotalMilliseconds, now, durationMs);
		}

		if (previous is not null
			&& previous.DurationMs == next.DurationMs
			&& IsAdvancing(previous) == advancing
			&& Math.Abs(Predict(previous, now) - Predict(next, now)) < _driftTolerance.TotalMilliseconds)
		{
			return previous;
		}

		return next;
	}

	private static bool IsAdvancing(UiProgressReference reference)
	{
		return reference.Rate is null or > 0;
	}

	internal static double Predict(UiProgressReference reference, DateTimeOffset now)
	{
		var rate = reference.Rate ?? 1;
		var position = reference.PositionMs + (now - reference.Anchor).TotalMilliseconds * rate;
		position = Math.Max(0, position);
		return reference.DurationMs is { } duration ? Math.Min(position, duration) : position;
	}
}
