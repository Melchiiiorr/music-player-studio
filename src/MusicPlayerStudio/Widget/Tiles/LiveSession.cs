using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Model.Nodes;
using MacroDeck.Ui.Model.Patches;
using MacroDeck.Ui.Model.Resources;
using MacroDeck.Ui.Runtime;
using Serilog;

namespace MusicPlayerStudio.Widget.Tiles;

/// <summary>
/// What every live session of the small widgets shares: one view, one lock taken before the view's own, the
/// origin of the event being dispatched, and background work that ends with the session.
/// </summary>
public abstract class LiveSession : IUiSession
{
	private UiView? _view;
	private ArtworkPublisher? _iconPublisher;
	private EventHandler? _iconReset;

	protected LiveSession(ILogger logger)
	{
		Logger = logger;
	}

	public event EventHandler? Changed;

	public event EventHandler<UiSessionFaultedEventArgs>? Faulted;

	protected ILogger Logger { get; }

	/// <summary>Held while the view is read or written.</summary>
	protected Lock Sync { get; } = new();

	protected CancellationTokenSource Closing { get; } = new();

	/// <summary>The client the event being dispatched came from. Read inside a handler only.</summary>
	protected IUiEventOrigin? Origin { get; private set; }

	protected bool Disposed { get; private set; }

	/// <summary>The user's own icon picture once uploaded, or <c>null</c>.</summary>
	protected UiState<UiResource?> CustomIcon { get; } = new(null);

	/// <summary>Uploads the picture file chosen as icon, and again whenever Macro Deck's resources start over.</summary>
	protected void LoadCustomIcon(string? path, ArtworkPublisher? publisher)
	{
		if (string.IsNullOrWhiteSpace(path) || publisher is null)
		{
			return;
		}

		_iconPublisher = publisher;
		_iconReset = (_, _) => Run(token => UploadIconAsync(path, publisher, token), "Uploading the icon picture");
		publisher.Reset += _iconReset;
		Run(token => UploadIconAsync(path, publisher, token), "Uploading the icon picture");
	}

	private async Task UploadIconAsync(string path, ArtworkPublisher publisher, CancellationToken token)
	{
		var picture = await publisher.PublishIconAsync(path, token).ConfigureAwait(false);
		Update(() => CustomIcon.Set(picture));
	}

	/// <summary>The session's view, for tests that render it headlessly.</summary>
	internal UiView View => _view ?? throw new InvalidOperationException("The view is not attached yet.");

	public UiTree BuildTree()
	{
		lock (Sync)
		{
			return View.Tree;
		}
	}

	public IReadOnlyList<UiPatch> DrainPatches()
	{
		lock (Sync)
		{
			return View.DrainPatches();
		}
	}

	public void Dispatch(UiEvent uiEvent)
	{
		lock (Sync)
		{
			Origin = null;
			View.Dispatch(uiEvent);
		}
	}

	public void Dispatch(UiEvent uiEvent, IUiEventOrigin origin)
	{
		lock (Sync)
		{
			Origin = origin;
			View.Dispatch(uiEvent);
		}
	}

	public async ValueTask DisposeAsync()
	{
		lock (Sync)
		{
			if (Disposed)
			{
				return;
			}

			Disposed = true;
		}

		OnDisposing();
		if (_iconPublisher is not null && _iconReset is not null)
		{
			_iconPublisher.Reset -= _iconReset;
		}

		await Closing.CancelAsync().ConfigureAwait(false);
		_view?.Dispose();
		Closing.Dispose();
		GC.SuppressFinalize(this);
	}

	protected void Attach(UiView view)
	{
		_view = view;
		view.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
		view.HandlerFaulted += (_, fault)
			=> Faulted?.Invoke(this, new UiSessionFaultedEventArgs(fault.Exception.Message, fault.Exception));
	}

	/// <summary>Unsubscribes from shared sources. Runs once, before the view is disposed.</summary>
	protected virtual void OnDisposing()
	{
	}

	/// <summary>Runs <paramref name="change" /> under the lock as one batch of patches, unless the session closed.</summary>
	protected void Update(Action change)
	{
		lock (Sync)
		{
			if (Disposed || _view is null)
			{
				return;
			}

			using (_view.Batch())
			{
				change();
			}
		}
	}

	/// <summary>Starts work that must not outlive the session and whose failure is only logged.</summary>
	protected void Run(Func<CancellationToken, Task> work, string what)
	{
		CancellationToken token;
		try
		{
			token = Closing.Token;
		}
		catch (ObjectDisposedException)
		{
			return;
		}

		_ = Task.Run(async () =>
		{
			try
			{
				await work(token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
			}
			catch (ObjectDisposedException)
			{
			}
			catch (Exception exception)
			{
				Logger.Warning(exception, "{Work} failed", what);
			}
		}, CancellationToken.None);
	}

	/// <summary>Repeats <paramref name="tick" /> every <paramref name="period" /> until the session closes.</summary>
	protected void Every(TimeSpan period, TimeProvider time, Func<CancellationToken, Task> tick, string what)
	{
		Run(async token =>
		{
			using var timer = new PeriodicTimer(period, time);
			while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
			{
				try
				{
					await tick(token).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
					throw;
				}
				catch (Exception exception)
				{
					Logger.Debug(exception, "{Work} failed once", what);
				}
			}
		}, what);
	}
}
