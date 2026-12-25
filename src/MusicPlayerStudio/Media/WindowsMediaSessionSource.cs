using System.Runtime.Versioning;
using System.Threading.Channels;
using Serilog;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Media.Control;
using WinSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using WinStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace MusicPlayerStudio.Media;

/// <summary>
/// Reads the media sessions every app publishes to Windows (System Media Transport Controls): Spotify, Deezer,
/// Apple Music, TIDAL, browsers, VLC and so on.
///
/// <para>
/// Windows raises change events, but not every app raises them reliably, so they only wake a poll loop that
/// also runs on a timer. Every read builds an immutable list of snapshots; <see cref="Changed" /> is raised only
/// when that list differs from the previous one. Nothing slow is waited for: covers load in the background
/// (<see cref="ArtworkLoader" />), and an app slow to answer keeps its last track meanwhile
/// (<see cref="PatientReader{T}" />).
/// </para>
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class WindowsMediaSessionSource : IMediaSessionSource, IAsyncDisposable
{
	private static readonly TimeSpan _activeInterval = TimeSpan.FromMilliseconds(400);
	private static readonly TimeSpan _idleInterval = TimeSpan.FromMilliseconds(1000);

	/// <summary>Just after a button press or a track change, when more is about to change.</summary>
	private static readonly TimeSpan _busyInterval = TimeSpan.FromMilliseconds(100);
	private static readonly TimeSpan _busyAfterCommand = TimeSpan.FromSeconds(3);
	private static readonly TimeSpan _busyAfterTrack = TimeSpan.FromSeconds(1);
	private static readonly TimeSpan _retryInterval = TimeSpan.FromSeconds(5);
	private static readonly TimeSpan _wakeDebounce = TimeSpan.FromMilliseconds(20);
	private static readonly TimeSpan _callTimeout = TimeSpan.FromSeconds(3);
	private static readonly TimeSpan _patience = TimeSpan.FromMilliseconds(150);

	private readonly ILogger _logger;
	private readonly TimeProvider _time;
	private readonly Lock _gate = new();
	private readonly CancellationTokenSource _stopping = new();
	private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
	{
		FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true
	});

	private readonly ArtworkLoader _artwork;
	private readonly PatientReader<GlobalSystemMediaTransportControlsSessionMediaProperties> _properties;
	private readonly Dictionary<string, string> _appNames = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<WinSession, SessionSubscription> _subscriptions = [];

	private Task? _loop;
	private GlobalSystemMediaTransportControlsSessionManager? _manager;
	private Dictionary<string, WinSession> _sessionsByKey = new(StringComparer.Ordinal);
	private IReadOnlyList<MediaSessionSnapshot> _sessions = [];
	private MediaSourceStatus _status = MediaSourceStatus.Starting;
	private bool _disposed;
	private DateTimeOffset _busyUntil;

	public WindowsMediaSessionSource(ILogger logger, TimeProvider time)
	{
		_logger = logger.ForContext<WindowsMediaSessionSource>();
		_time = time;
		_artwork = new ArtworkLoader(time, Wake, _logger, _stopping.Token);
		_properties = new PatientReader<GlobalSystemMediaTransportControlsSessionMediaProperties>(time, _patience, _callTimeout, Wake);
	}

	public event EventHandler? Changed;

	public MediaSourceStatus Status
	{
		get
		{
			lock (_gate)
			{
				return _status;
			}
		}
	}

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
		lock (_gate)
		{
			if (_loop is not null || _disposed)
			{
				return;
			}

			_loop = Task.Run(() => RunAsync(_stopping.Token));
		}
	}

	public Task<bool> TogglePlayPauseAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return CommandAsync(sessionKey, session =>
		{
			var playback = session.GetPlaybackInfo();
			var controls = playback?.Controls;

			if (controls is null || controls.IsPlayPauseToggleEnabled)
			{
				return session.TryTogglePlayPauseAsync();
			}

			return playback!.PlaybackStatus == WinStatus.Playing
				? session.TryPauseAsync()
				: session.TryPlayAsync();
		}, cancellationToken);
	}

	public Task<bool> SkipNextAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return CommandAsync(sessionKey, session => session.TrySkipNextAsync(), cancellationToken);
	}

	public Task<bool> SkipPreviousAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return CommandAsync(sessionKey, session => session.TrySkipPreviousAsync(), cancellationToken);
	}

	public async ValueTask DisposeAsync()
	{
		Task? loop;
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			loop = _loop;
		}

		await _stopping.CancelAsync().ConfigureAwait(false);

		if (loop is not null)
		{
			try
			{
				await loop.ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
			}
		}

		DetachManager();
		_stopping.Dispose();
	}

	private async Task<bool> CommandAsync(
		string sessionKey,
		Func<WinSession, IAsyncOperation<bool>> command,
		CancellationToken cancellationToken)
	{
		WinSession? session;
		lock (_gate)
		{
			_sessionsByKey.TryGetValue(sessionKey, out session);
		}

		if (session is null)
		{
			return false;
		}

		try
		{
			var accepted = await command(session)
				.AsTask(cancellationToken)
				.WaitAsync(_callTimeout, cancellationToken)
				.ConfigureAwait(false);
			return accepted;
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			_logger.Warning(exception, "A media command for session {SessionKey} failed", sessionKey);
			return false;
		}
		finally
		{
			StayBusy(_busyAfterCommand);
			Wake();
		}
	}

	private void StayBusy(TimeSpan duration)
	{
		lock (_gate)
		{
			var until = _time.GetUtcNow() + duration;
			_busyUntil = until > _busyUntil ? until : _busyUntil;
		}
	}

	private bool IsBusy()
	{
		lock (_gate)
		{
			return _time.GetUtcNow() < _busyUntil;
		}
	}

	private async Task RunAsync(CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			if (_manager is null && !await TryAttachManagerAsync(cancellationToken).ConfigureAwait(false))
			{
				await DelayOrWakeAsync(_retryInterval, cancellationToken).ConfigureAwait(false);
				continue;
			}

			bool anyPlaying;
			try
			{
				anyPlaying = await RefreshAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				// The session manager can die with the shell (explorer restart). Start over with a new one.
				_logger.Warning(exception, "Reading the Windows media sessions failed; reconnecting");
				DetachManager();
				SetState(MediaSourceStatus.Failed, []);
				await DelayOrWakeAsync(_retryInterval, cancellationToken).ConfigureAwait(false);
				continue;
			}

			await DelayOrWakeAsync(IsBusy() ? _busyInterval : anyPlaying ? _activeInterval : _idleInterval, cancellationToken).ConfigureAwait(false);
		}
	}

	private async Task<bool> TryAttachManagerAsync(CancellationToken cancellationToken)
	{
		try
		{
			var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()
				.AsTask(cancellationToken)
				.WaitAsync(_callTimeout, cancellationToken)
				.ConfigureAwait(false);

			manager.SessionsChanged += OnManagerChanged;
			manager.CurrentSessionChanged += OnManagerChanged;
			_manager = manager;
			_logger.Information("Connected to the Windows media sessions");
			return true;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception exception)
		{
			if (Status != MediaSourceStatus.Failed)
			{
				_logger.Warning(exception, "The Windows media session manager is not available");
			}

			SetState(MediaSourceStatus.Failed, []);
			return false;
		}
	}

	private void DetachManager()
	{
		var manager = _manager;
		_manager = null;

		if (manager is not null)
		{
			try
			{
				manager.SessionsChanged -= OnManagerChanged;
				manager.CurrentSessionChanged -= OnManagerChanged;
			}
			catch (Exception exception)
			{
				_logger.Debug(exception, "Unsubscribing from the media session manager failed");
			}
		}

		foreach (var (session, subscription) in _subscriptions)
		{
			subscription.Detach(session);
		}

		_subscriptions.Clear();
		lock (_gate)
		{
			_sessionsByKey = new Dictionary<string, WinSession>(StringComparer.Ordinal);
		}
	}

	/// <returns>Whether any session is playing, which decides how soon to read again.</returns>
	private async Task<bool> RefreshAsync(CancellationToken cancellationToken)
	{
		var manager = _manager!;
		var sessions = manager.GetSessions();
		var (current, currentAppId) = ReadCurrent(manager);

		var snapshots = new List<MediaSessionSnapshot>(sessions.Count);
		var byKey = new Dictionary<string, WinSession>(StringComparer.Ordinal);
		var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		var seen = new HashSet<WinSession>();

		foreach (var session in sessions)
		{
			cancellationToken.ThrowIfCancellationRequested();

			// One app closing while it is read must not take the others with it: its session is skipped this
			// time and is gone at the next read.
			try
			{
				var appId = session.SourceAppUserModelId;
				if (string.IsNullOrWhiteSpace(appId))
				{
					continue;
				}

				occurrences.TryGetValue(appId, out var occurrence);
				var key = occurrence == 0 ? appId : $"{appId}#{occurrence + 1}";

				// Before the reading, so that a change during it is not missed.
				Subscribe(session, key);
				seen.Add(session);
				var snapshot = await ReadSessionAsync(session, key, appId, cancellationToken).ConfigureAwait(false);

				occurrences[appId] = occurrence + 1;
				snapshots.Add(snapshot with
				{
					IsCurrent = current is not null
						&& (ReferenceEquals(session, current) || session.Equals(current)
							|| (occurrence == 0 && string.Equals(appId, currentAppId, StringComparison.OrdinalIgnoreCase)))
				});
				byKey[key] = session;
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception exception)
			{
				_logger.Debug(exception, "A media session could not be read and is skipped");
			}
		}

		foreach (var stale in _subscriptions.Keys.Where(session => !seen.Contains(session)).ToList())
		{
			_subscriptions[stale].Detach(stale);
			_subscriptions.Remove(stale);
		}

		var liveKeys = byKey.Keys.ToHashSet(StringComparer.Ordinal);
		_artwork.Keep(liveKeys);
		_properties.Keep(liveKeys);

		lock (_gate)
		{
			_sessionsByKey = byKey;
		}

		SetState(MediaSourceStatus.Ready, snapshots);
		return snapshots.Any(snapshot => snapshot.IsPlaying);
	}

	/// <summary>The session media keys control, or none when it is closing as it is read.</summary>
	private (WinSession? Session, string? AppId) ReadCurrent(GlobalSystemMediaTransportControlsSessionManager manager)
	{
		try
		{
			var current = manager.GetCurrentSession();
			return (current, current?.SourceAppUserModelId);
		}
		catch (Exception exception)
		{
			_logger.Debug(exception, "The current media session could not be read");
			return (null, null);
		}
	}

	private async Task<MediaSessionSnapshot> ReadSessionAsync(
		WinSession session,
		string key,
		string appId,
		CancellationToken cancellationToken)
	{
		var playback = session.GetPlaybackInfo();
		var timeline = session.GetTimelineProperties();
		var controls = playback?.Controls;

		GlobalSystemMediaTransportControlsSessionMediaProperties? properties = null;
		try
		{
			properties = await _properties.ReadAsync(key,
					async () => await session.TryGetMediaPropertiesAsync().AsTask(_stopping.Token).ConfigureAwait(false),
					cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			_logger.Debug(exception, "Reading the media properties of {AppId} failed", appId);
			properties = _properties.Last(key);
		}

		var title = Clean(properties?.Title);
		var artist = Clean(properties?.Artist);
		if (artist.Length == 0)
		{
			artist = Clean(properties?.AlbumArtist);
		}

		var album = Clean(properties?.AlbumTitle);
		var status = MapStatus(playback?.PlaybackStatus);
		var (position, duration, updatedAt) = ReadTimeline(timeline);

		// Without the album, which some apps add a moment after the title: it is still the same track.
		var thumbnail = properties?.Thumbnail;
		var artwork = properties is null
			? _artwork.Current(key)
			: _artwork.Get(key, title + '\u001f' + artist,
				thumbnail is null ? null : token => WindowsArtworkReader.ReadAsync(thumbnail, token));

		return new MediaSessionSnapshot
		{
			Key = key,
			AppId = appId,
			AppName = AppName(appId),
			Title = title,
			Artist = artist,
			Album = album,
			Status = status,
			Position = position,
			Duration = duration,
			PositionUpdatedAt = updatedAt,
			CanTogglePlayPause = controls is null
				|| controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled,
			CanSkipNext = controls?.IsNextEnabled ?? false,
			CanSkipPrevious = controls?.IsPreviousEnabled ?? false,
			Artwork = artwork
		};
	}

	private (TimeSpan? Position, TimeSpan? Duration, DateTimeOffset UpdatedAt) ReadTimeline(
		GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline)
	{
		var now = _time.GetUtcNow();
		if (timeline is null)
		{
			return (null, null, now);
		}

		var length = timeline.EndTime - timeline.StartTime;
		if (length <= TimeSpan.Zero || length > TimeSpan.FromDays(1))
		{
			return (null, null, now);
		}

		var position = timeline.Position - timeline.StartTime;
		if (position < TimeSpan.Zero)
		{
			position = TimeSpan.Zero;
		}

		if (position > length)
		{
			position = length;
		}

		// Apps that never stamp their timeline report year 1601 or a time in the future; anchor those to now so
		// the bar does not leap.
		var updatedAt = timeline.LastUpdatedTime;
		if (updatedAt.Year < 2000 || updatedAt > now + TimeSpan.FromSeconds(2))
		{
			updatedAt = now;
		}

		return (position, length, updatedAt);
	}

	private string AppName(string appId)
	{
		if (_appNames.TryGetValue(appId, out var cached))
		{
			return cached;
		}

		var name = AppNames.FromAppId(appId);
		try
		{
			var info = AppInfo.GetFromAppUserModelId(appId);
			name = AppNames.Resolve(appId, info?.DisplayInfo?.DisplayName);
		}
		catch (Exception exception)
		{
			// Desktop apps such as Spotify.exe are not packaged, so Windows cannot name them. The fallback
			// table covers the common ones.
			_logger.Debug(exception, "Windows has no display name for {AppId}", appId);
		}

		_appNames[appId] = name;
		return name;
	}

	private void Subscribe(WinSession session, string key)
	{
		if (_subscriptions.TryGetValue(session, out var existing))
		{
			existing.Key = key;
			return;
		}

		var subscription = new SessionSubscription(key, Wake, changed =>
		{
			_artwork.Notice(changed);
			Wake();
		});
		subscription.Attach(session);
		_subscriptions[session] = subscription;
	}

	private void SetState(MediaSourceStatus status, IReadOnlyList<MediaSessionSnapshot> sessions)
	{
		bool changed;
		bool trackChanged;
		lock (_gate)
		{
			changed = status != _status || !sessions.SequenceEqual(_sessions);
			trackChanged = changed && sessions.Any(session => !_sessions.Any(known => known.Key == session.Key
				&& known.Title == session.Title && known.Artist == session.Artist));
			_status = status;
			_sessions = sessions;
		}

		if (!changed)
		{
			return;
		}

		if (trackChanged)
		{
			StayBusy(_busyAfterTrack);
		}

		try
		{
			Changed?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception exception)
		{
			_logger.Error(exception, "A media session change handler failed");
		}
	}

	private void OnManagerChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
	{
		Wake();
	}

	private void Wake()
	{
		_wake.Writer.TryWrite(true);
	}

	private async Task DelayOrWakeAsync(TimeSpan interval, CancellationToken cancellationToken)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(interval);

		try
		{
			await _wake.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return;
		}

		while (_wake.Reader.TryRead(out _))
		{
		}

		// Several events usually arrive together (title, then cover, then timeline); read once after them.
		await Task.Delay(_wakeDebounce, _time, cancellationToken).ConfigureAwait(false);
		while (_wake.Reader.TryRead(out _))
		{
		}
	}

	private static MediaPlaybackStatus MapStatus(WinStatus? status)
	{
		return status switch
		{
			WinStatus.Playing => MediaPlaybackStatus.Playing,
			WinStatus.Paused => MediaPlaybackStatus.Paused,
			WinStatus.Changing => MediaPlaybackStatus.Changing,
			_ => MediaPlaybackStatus.Stopped
		};
	}

	private static string Clean(string? value)
	{
		return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
	}

	private sealed class SessionSubscription
	{
		private readonly TypedEventHandler<WinSession, MediaPropertiesChangedEventArgs> _media;
		private readonly TypedEventHandler<WinSession, PlaybackInfoChangedEventArgs> _playback;
		private readonly TypedEventHandler<WinSession, TimelinePropertiesChangedEventArgs> _timeline;

		public SessionSubscription(string key, Action wake, Action<string> mediaChanged)
		{
			Key = key;
			_media = (_, _) => mediaChanged(Key);
			_playback = (_, _) => wake();
			_timeline = (_, _) => wake();
		}

		/// <summary>The session's key at the last read.</summary>
		public string Key { get; set; }

		public void Attach(WinSession session)
		{
			try
			{
				session.MediaPropertiesChanged += _media;
				session.PlaybackInfoChanged += _playback;
				session.TimelinePropertiesChanged += _timeline;
			}
			catch (Exception)
			{
				// Events only make updates quicker; the poll loop still reads the session.
			}
		}

		public void Detach(WinSession session)
		{
			try
			{
				session.MediaPropertiesChanged -= _media;
				session.PlaybackInfoChanged -= _playback;
				session.TimelinePropertiesChanged -= _timeline;
			}
			catch (Exception)
			{
				// A session whose app already exited can refuse the call; nothing is left to release then.
			}
		}
	}
}
