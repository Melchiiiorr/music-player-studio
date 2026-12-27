using MusicPlayerStudio.Accounts;
using Serilog;

namespace MusicPlayerStudio.Media;

/// <summary>
/// The media sessions, with Jellyfin Desktop's playback position added, and its series' or film's poster. That app tells Windows its track but not where
/// it is in it; its server knows, and is asked while a widget is shown. Between two answers the position is worked out
/// from the last one, so pausing and resuming show at once.
/// </summary>
public sealed class JellyfinTimeline : IMediaSessionSource, IDisposable
{
	internal static readonly TimeSpan PlayingInterval = TimeSpan.FromSeconds(3);
	internal static readonly TimeSpan PausedInterval = TimeSpan.FromSeconds(15);

	/// <summary>The server hears of a new track or a pause a moment after Windows: it is asked quickly until it has.</summary>
	internal static readonly TimeSpan QuickInterval = TimeSpan.FromMilliseconds(300);
	private const int QuickAttempts = 10;

	/// <summary>The server's position moves by whole seconds; closer than this, the running one is kept.</summary>
	private static readonly TimeSpan _tolerance = TimeSpan.FromSeconds(1.5);

	/// <summary>An app closes its session for a moment between two episodes; the poster outlives that.</summary>
	private static readonly TimeSpan _keepPoster = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan _retryPoster = TimeSpan.FromMinutes(1);

	private readonly IMediaSessionSource _inner;
	private readonly MusicServices _services;
	private readonly TimeProvider _time;
	private readonly ILogger _logger;
	private readonly Lock _gate = new();
	private readonly CancellationTokenSource _closing = new();
	private readonly ITimer _timer;

	private IReadOnlyList<MediaSessionSnapshot> _sessions;
	private Track? _track;
	private Timeline? _timeline;
	private ArtworkData? _poster;
	private string? _posterPath;
	private DateTimeOffset _posterRetry;
	private DateTimeOffset _goneAt;
	private int _quick;
	private bool _asking;
	private bool _disposed;
	private EventHandler? _changed;

	public JellyfinTimeline(IMediaSessionSource inner, MusicServices services, TimeProvider time, ILogger logger)
	{
		ArgumentNullException.ThrowIfNull(inner);
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(logger);

		_inner = inner;
		_services = services;
		_time = time;
		_logger = logger.ForContext<JellyfinTimeline>();
		_timer = time.CreateTimer(_ => Ask(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		_sessions = inner.Sessions;
		inner.Changed += OnInnerChanged;
		services.Changed += OnServicesChanged;
	}

	public event EventHandler? Changed
	{
		add
		{
			lock (_gate)
			{
				_changed += value;
				Follow();
				Schedule(TimeSpan.Zero);
			}
		}
		remove
		{
			lock (_gate)
			{
				_changed -= value;
			}
		}
	}

	public MediaSourceStatus Status => _inner.Status;

	public IReadOnlyList<MediaSessionSnapshot> Sessions
	{
		get
		{
			lock (_gate)
			{
				return _sessions;
			}
		}
	}

	public void EnsureStarted()
	{
		_inner.EnsureStarted();
	}

	public Task<bool> TogglePlayPauseAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return _inner.TogglePlayPauseAsync(sessionKey, cancellationToken);
	}

	public Task<bool> SkipNextAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return _inner.SkipNextAsync(sessionKey, cancellationToken);
	}

	public Task<bool> SkipPreviousAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return _inner.SkipPreviousAsync(sessionKey, cancellationToken);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
		}

		_inner.Changed -= OnInnerChanged;
		_services.Changed -= OnServicesChanged;
		_closing.Cancel();
		_timer.Dispose();
		_closing.Dispose();
	}

	private void OnInnerChanged(object? sender, EventArgs args)
	{
		lock (_gate)
		{
			if (Follow())
			{
				Schedule(TimeSpan.Zero);
			}
		}

		Raise();
	}

	private void OnServicesChanged(object? sender, EventArgs args)
	{
		lock (_gate)
		{
			if (!_services.HasJellyfin)
			{
				_timeline = null;
				ForgetPoster();
			}

			_quick = QuickAttempts;
			Merge();
			Schedule(TimeSpan.Zero);
		}

		Raise();
	}

	/// <summary>Takes in what Windows reports now. Returns whether the server should be asked at once.</summary>
	private bool Follow()
	{
		var session = _inner.Sessions.FirstOrDefault(NeedsTimeline);
		var track = session is null ? null : new Track(session.Title, session.Artist, session.IsPlaying);
		var before = _track;
		_track = track;
		var news = track is not null && track != before;
		if (track is null)
		{
			_timeline = null;
			if (before is not null)
			{
				_goneAt = _time.GetUtcNow();
			}
		}
		else if (news)
		{
			_quick = QuickAttempts;
			var now = _time.GetUtcNow();
			if (before is null)
			{
				_timeline = null;
				if (now - _goneAt > _keepPoster)
				{
					ForgetPoster();
				}
			}
			else if (before.Title != track.Title || before.Artist != track.Artist)
			{
				// The bar restarts now and gets its length from the server a moment later: hiding it meanwhile would make
				// the whole widget jump at each track.
				_timeline = _timeline is null ? null : _timeline with { Position = TimeSpan.Zero, At = now, Guessed = true };
			}
			else
			{
				_timeline = _timeline is null ? null : _timeline with { Position = _timeline.Predict(now, before.Playing), At = now };
			}
		}

		Merge();
		return news;
	}

	private static bool NeedsTimeline(MediaSessionSnapshot session)
	{
		return session.HasTrack && session.Duration is null
			&& MusicPlatforms.Of(session.AppId, session.AppName) == MusicPlatform.Jellyfin;
	}

	private void Merge()
	{
		var timeline = _timeline;
		var poster = _track is null ? null : _poster;
		_sessions = timeline is null && poster is null
			? _inner.Sessions
			:
			[
				.. _inner.Sessions.Select(session => NeedsTimeline(session)
					? session with
					{
						Position = timeline?.Position,
						Duration = timeline?.Duration,
						PositionUpdatedAt = timeline?.At ?? session.PositionUpdatedAt,
						Artwork = poster ?? session.Artwork
					}
					: session)
			];
	}

	private void Schedule(TimeSpan delay)
	{
		// Without a widget to show it, nobody needs the position.
		if (!_disposed && !_asking && _track is not null && _changed is not null && _services.HasJellyfin)
		{
			_timer.Change(delay, Timeout.InfiniteTimeSpan);
		}
	}

	private void Ask()
	{
		Track track;
		CancellationToken token;
		lock (_gate)
		{
			if (_disposed || _asking || _track is null || _changed is null || !_services.HasJellyfin)
			{
				return;
			}

			_asking = true;
			track = _track;
			token = _closing.Token;
		}

		_ = AskAsync(track, token);
	}

	private async Task AskAsync(Track asked, CancellationToken token)
	{
		JellyfinPlayback? playback = null;
		var failed = false;
		try
		{
			playback = await _services.GetJellyfinPlaybackAsync(asked.Title, token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			return;
		}
		catch (Exception exception)
		{
			_logger.Debug(exception, "Jellyfin's position could not be read");
			failed = true;
		}

		var changed = false;
		string? wanted = null;
		lock (_gate)
		{
			_asking = false;
			if (_disposed)
			{
				return;
			}

			if (_track != asked)
			{
				// The track or its state changed meanwhile: this answer is about the past.
				Schedule(TimeSpan.Zero);
				return;
			}

			var before = _timeline;
			var posterBefore = _poster;
			if (playback is not null)
			{
				wanted = WantPoster(playback.Poster);
			}
			else if (!failed && _quick == 0)
			{
				ForgetPoster();
			}

			var agrees = playback is not null && playback.Paused == !asked.Playing;
			if (failed)
			{
				_quick = 0;
				Schedule(PausedInterval);
			}
			else if (!agrees && _quick > 0)
			{
				_quick--;
				Schedule(QuickInterval);
			}
			else
			{
				_quick = 0;
				_timeline = Adopt(playback, asked.Playing);
				Schedule(asked.Playing ? PlayingInterval : PausedInterval);
			}

			if (_quick == 0 && _timeline is { Guessed: true })
			{
				_timeline = null;
			}

			if (_timeline != before || _poster != posterBefore)
			{
				Merge();
				changed = true;
			}
		}

		if (changed)
		{
			Raise();
		}

		if (wanted is not null)
		{
			await LoadPosterAsync(wanted, token).ConfigureAwait(false);
		}
	}

	private void ForgetPoster()
	{
		_poster = null;
		_posterPath = null;
	}

	/// <summary>Returns the poster to load, if it is not the one shown. The previous one stays until then.</summary>
	private string? WantPoster(string? path)
	{
		if (path is null)
		{
			ForgetPoster();
			return null;
		}

		if (path == _posterPath && (_poster is not null || _time.GetUtcNow() < _posterRetry))
		{
			return null;
		}

		_posterPath = path;
		_posterRetry = _time.GetUtcNow() + _retryPoster;
		return path;
	}

	private async Task LoadPosterAsync(string path, CancellationToken token)
	{
		ArtworkData? poster = null;
		try
		{
			poster = await PictureDecoder.DecodeAsync(await _services.GetJellyfinPictureAsync(path, token).ConfigureAwait(false), token)
				.ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			return;
		}
		catch (Exception exception)
		{
			_logger.Warning(exception, "The poster could not be loaded from Jellyfin");
		}

		lock (_gate)
		{
			if (_disposed || _posterPath != path || Equals(_poster, poster))
			{
				return;
			}

			_poster = poster;
			Merge();
		}

		Raise();
	}

	private Timeline? Adopt(JellyfinPlayback? playback, bool playing)
	{
		if (playback?.Duration is not { } duration || duration <= TimeSpan.Zero)
		{
			return null;
		}

		var now = _time.GetUtcNow();
		return _timeline is { Guessed: false } current && current.Duration == duration
			&& (current.Predict(now, playing) - playback.Position).Duration() < _tolerance
				? current
				: new Timeline(playback.Position > duration ? duration : playback.Position, duration, now, false);
	}

	private void Raise()
	{
		EventHandler? handlers;
		lock (_gate)
		{
			handlers = _changed;
		}

		handlers?.Invoke(this, EventArgs.Empty);
	}

	private sealed record Track(string Title, string Artist, bool Playing);

	/// <param name="Guessed">The track just changed: the length is still the previous one's.</param>
	private sealed record Timeline(TimeSpan Position, TimeSpan Duration, DateTimeOffset At, bool Guessed)
	{
		public TimeSpan Predict(DateTimeOffset now, bool playing)
		{
			var position = playing ? Position + (now - At) : Position;
			return position > Duration ? Duration : position;
		}
	}
}
