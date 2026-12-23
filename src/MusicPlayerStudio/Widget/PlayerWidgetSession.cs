using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Patches;
using MacroDeck.Ui.Model.Resources;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Media;
using Serilog;

namespace MusicPlayerStudio.Widget;

/// <summary>
/// One live widget as one viewer sees it. Follows the shared <see cref="IMediaSessionSource" />, turns each
/// change into a <see cref="PlayerViewState" />, uploads the cover when it changes and sends the transport
/// buttons' presses to the app that is shown.
/// </summary>
public sealed class PlayerWidgetSession : IUiSession, IPlayerCommands
{
	private readonly IMediaSessionSource _source;
	private readonly ArtworkPublisher _artwork;
	private readonly ILogger _logger;
	private readonly PlayerStateResolver _resolver;
	private readonly UiState<PlayerViewState> _state;
	private readonly UiState<DateTimeOffset> _clock;
	private readonly TimeProvider _time;
	private readonly UiView _view;
	private readonly Lock _sync = new();
	private readonly CancellationTokenSource _closing = new();

	private IUiEventOrigin? _origin;
	private ITimer? _holdTimer;
	private DateTimeOffset? _holdTimerFor;
	private bool _disposed;
	private volatile bool _ready;

	public PlayerWidgetSession(
		UiSurface surface,
		WidgetOptions options,
		IMediaSessionSource source,
		ArtworkPublisher artwork,
		TimeProvider time,
		ILogger logger)
	{
		ArgumentNullException.ThrowIfNull(surface);
		ArgumentNullException.ThrowIfNull(options);

		_source = source;
		_artwork = artwork;
		_logger = logger.ForContext<PlayerWidgetSession>();
		_time = time;
		_resolver = new PlayerStateResolver(options, time);
		_state = new UiState<PlayerViewState>(Resolve(PlayerViewState.Initial));
		_clock = new UiState<DateTimeOffset>(time.GetUtcNow());
		_view = new UiView(surface,
			PlayerWidgetView.Build(_state, _clock, options, this, UiWidgetSafeArea.RadiusOf(surface)));
		_view.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
		_view.HandlerFaulted += (_, fault)
			=> Faulted?.Invoke(this, new UiSessionFaultedEventArgs(fault.Exception.Message, fault.Exception));

		_ready = true;
		_source.Changed += OnSourceChanged;
		_artwork.Reset += OnSourceChanged;
		_source.EnsureStarted();

		// The source may have changed between the first read and the subscription.
		OnSourceChanged(this, EventArgs.Empty);

		if (options is { ShowTimeline: true, ShowTimes: true })
		{
			_ = TickAsync(_closing.Token);
		}
	}

	/// <summary>The session's view, for tests that render it headlessly.</summary>
	internal UiView View => _view;

	public event EventHandler? Changed;

	public event EventHandler<UiSessionFaultedEventArgs>? Faulted;

	public UiTree BuildTree()
	{
		return _view.Tree;
	}

	public IReadOnlyList<UiPatch> DrainPatches()
	{
		return _view.DrainPatches();
	}

	public void Dispatch(UiEvent uiEvent)
	{
		lock (_sync)
		{
			_view.Dispatch(uiEvent);
		}
	}

	public void Dispatch(UiEvent uiEvent, IUiEventOrigin origin)
	{
		lock (_sync)
		{
			_origin = origin;
			_view.Dispatch(uiEvent);
		}
	}

	public void SkipToPrevious()
	{
		RunCommand(_source.SkipPreviousAsync);
	}

	public void TogglePlayPause()
	{
		RunCommand(_source.TogglePlayPauseAsync);
	}

	public void SkipToNext()
	{
		RunCommand(_source.SkipNextAsync);
	}

	public async ValueTask DisposeAsync()
	{
		_source.Changed -= OnSourceChanged;
		_artwork.Reset -= OnSourceChanged;

		lock (_sync)
		{
			if (_disposed)
			{
				return;
			}

			_disposed = true;
			_holdTimer?.Dispose();
			_holdTimer = null;
		}

		await _closing.CancelAsync().ConfigureAwait(false);
		_view.Dispose();
		_closing.Dispose();
	}

	private void RunCommand(Func<string, CancellationToken, Task<bool>> command)
	{
		// Called from inside Dispatch, which holds the lock, so the state and origin read here are this press's.
		var shown = _state.Peek();
		var origin = _origin;
		if (shown.SessionKey is not { } sessionKey)
		{
			return;
		}

		_ = RunCommandAsync(command, sessionKey, shown.AppName, origin);
	}

	private async Task RunCommandAsync(
		Func<string, CancellationToken, Task<bool>> command,
		string sessionKey,
		string appName,
		IUiEventOrigin? origin)
	{
		try
		{
			var token = _closing.Token;
			if (await command(sessionKey, token).ConfigureAwait(false) || origin is null)
			{
				return;
			}

			await origin.ReportFailureAsync(Strings.Widget.Command.Failed(appName), token).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}
		catch (ObjectDisposedException)
		{
		}
		catch (Exception exception)
		{
			_logger.Warning(exception, "A transport command for {SessionKey} failed", sessionKey);
		}
	}

	/// <summary>While a vanished session's track is held, resolves again when the grace ends: the source may
	/// report nothing new by then, and a real close must still show. Called under <see cref="_sync" />.</summary>
	private void ScheduleHoldEnd()
	{
		var until = _resolver.HoldUntil;
		if (until == _holdTimerFor)
		{
			return;
		}

		_holdTimer?.Dispose();
		_holdTimer = null;
		_holdTimerFor = until;
		if (until is not { } due)
		{
			return;
		}

		var delay = due - _time.GetUtcNow() + TimeSpan.FromMilliseconds(50);
		_holdTimer = _time.CreateTimer(_ => OnSourceChanged(this, EventArgs.Empty), null,
			delay > TimeSpan.Zero ? delay : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
	}

	private void OnSourceChanged(object? sender, EventArgs args)
	{
		lock (_sync)
		{
			if (_disposed || !_ready)
			{
				return;
			}

			var next = Resolve(_state.Peek());
			ScheduleHoldEnd();
			if (next == _state.Peek())
			{
				return;
			}

			using (_view.Batch())
			{
				_state.Set(next);
				_clock.Set(_time.GetUtcNow());
			}
		}
	}

	/// <summary>Moves the elapsed time once a second while music plays. Paused, nothing changes and nothing
	/// is sent.</summary>
	private async Task TickAsync(CancellationToken cancellationToken)
	{
		try
		{
			using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
			while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
			{
				lock (_sync)
				{
					if (_disposed)
					{
						return;
					}

					var shown = _state.Peek();
					if (!shown.IsPlaying || shown.Progress is null)
					{
						continue;
					}

					using (_view.Batch())
					{
						_clock.Set(_time.GetUtcNow());
					}
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (ObjectDisposedException)
		{
		}
		catch (Exception exception)
		{
			_logger.Warning(exception, "The elapsed time stopped updating");
		}
	}

	private PlayerViewState Resolve(PlayerViewState previous)
	{
		return _resolver.Resolve(_source.Status, _source.Sessions, ArtworkFor, previous);
	}

	private UiResource? ArtworkFor(MediaSessionSnapshot session)
	{
		if (session.Artwork is not { } artwork)
		{
			return null;
		}

		var published = _artwork.TryGet(session.Key, artwork);
		if (published is null)
		{
			_ = PublishThenRefreshAsync(session.Key, artwork);
		}

		return published;
	}

	private async Task PublishThenRefreshAsync(string sessionKey, ArtworkData artwork)
	{
		try
		{
			var published = await _artwork.PublishAsync(sessionKey, artwork, _closing.Token).ConfigureAwait(false);
			if (published is not null)
			{
				OnSourceChanged(this, EventArgs.Empty);
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (ObjectDisposedException)
		{
		}
		catch (Exception exception)
		{
			_logger.Warning(exception, "Showing the cover of {SessionKey} failed", sessionKey);
		}
	}
}
