using System.Globalization;
using MacroDeck.Localization;
using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget.Tiles;
using Serilog;

namespace MusicPlayerStudio.Widget.Playlist;

/// <summary>
/// "Add to playlist" for the track the followed app plays. A press notes the track at once, opens the account's
/// playlists for that app's platform, and adds the noted track to the one picked, so a song that ends while the
/// list is open is not the one added. The playlists that already hold the track are ticked, and picking one of them
/// says so instead of adding it twice.
/// </summary>
public sealed class PlaylistWidgetSession : LiveSession
{
	internal static readonly TimeSpan ResultShown = TimeSpan.FromSeconds(3);
	internal static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(15);

	/// <summary>How long a pick waits to learn that the track is already there; past it, the track is added.</summary>
	internal static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(4);

	/// <summary>Each playlist is a request, and YouTube counts them: past this many, only the one picked is checked.</summary>
	private const int MaxChecked = 50;
	private const int ChecksAtOnce = 5;

	private const string PickerTitle = "playlist.pickerTitle";
	private const string PickerLoading = "playlist.pickerLoading";
	private const string PickerEmpty = "playlist.pickerEmpty";
	private const string FailureKey = "playlist.failure";

	private const string AddKey = "playlist.add";
	private const string AddingKey = "playlist.adding";
	private const string AddedKey = "playlist.added";
	private const string AlreadyKey = "playlist.already";
	private const string UnsupportedKey = "playlist.unsupported";
	private const string ConnectKey = "playlist.connect";

	private readonly PlaylistOptions _options;
	private readonly IMediaSessionSource _source;
	private readonly MusicServices _services;
	private readonly TimeProvider _time;
	private readonly FollowedApp _app;
	private readonly UiState<TileState> _state;

	private readonly PickerControl _picker;

	private bool _adding;
	private string? _addedTo;
	private bool _already;
	private HashSet<string> _holding = [];
	private ITimer? _resultTimer;
	private int _pickCount;
	private bool _prefetching;
	private DateTimeOffset _prefetchAfter;
	private (int Id, MusicPlatform Platform, Task<TrackRef> Capture)? _pick;
	private (MusicPlatform Platform, IReadOnlyList<PlaylistInfo> Playlists) _listed = (MusicPlatform.None, []);

	public PlaylistWidgetSession(
		UiSurface surface,
		PlaylistOptions options,
		IMediaSessionSource source,
		MusicServices services,
		TimeProvider time,
		ILogger logger,
		ArtworkPublisher? artwork = null)
		: base(logger.ForContext<PlaylistWidgetSession>())
	{
		ArgumentNullException.ThrowIfNull(surface);
		ArgumentNullException.ThrowIfNull(options);

		_options = options;
		_source = source;
		_services = services;
		_time = time;
		_app = new FollowedApp(options.Tile.Filter, source, time);
		_app.Refresh();
		_state = new UiState<TileState>(Compute());
		_picker = PickerControl.For(options.Tile, time, Update);
		Attach(new UiView(surface,
			TileView.Build(_state, options.Tile, Localize, Press, UiWidgetSafeArea.RadiusOf(surface),
				PickerBinding.For(_picker, Pick, ClosePicker), CustomIcon)));
		LoadCustomIcon(options.Tile.IconFile, artwork);

		_source.Changed += OnChanged;
		_services.Changed += OnChanged;
		_source.EnsureStarted();

		// Picks again after a vanished session's grace, which the source reports nothing for.
		Every(TimeSpan.FromSeconds(3), time, _ =>
		{
			OnChanged(this, EventArgs.Empty);
			return Task.CompletedTask;
		}, "Following the app");
	}

	internal TileState State => _state.Peek();

	internal PickerState Picker => _picker.State.Peek();

	internal static UiText Localize(TileText text)
	{
		return TileTexts.Common(text) ?? text.Key switch
		{
			AddKey => Strings.Playlist.Add(),
			AddingKey => Strings.Playlist.Adding(),
			AddedKey => Strings.Playlist.Added(),
			AlreadyKey => Strings.Playlist.Already(),
			PickerTitle => Strings.Playlist.Picker.Title(),
			PickerLoading => Strings.Playlist.Picker.Loading(),
			PickerEmpty => Strings.Playlist.Picker.Empty(),
			FailureKey => Failure(text.Argument),
			UnsupportedKey => Strings.Playlist.Unsupported(text.Argument),
			ConnectKey => ServiceMessages.Connect(
				int.TryParse(text.Argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
					? (MusicPlatform)code
					: MusicPlatform.None,
				ServicePurpose.Playlist),
			_ => UiText.Of(text.Argument)
		};
	}

	private static UiText Failure(string argument)
	{
		var parts = argument.Split(':');
		var platform = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)
			? (MusicPlatform)p
			: MusicPlatform.None;
		var failure = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var f)
			? (ServiceFailure)f
			: ServiceFailure.Rejected;
		return ServiceMessages.For(failure, platform, ServicePurpose.Playlist);
	}

	internal static TileState Describe(PlaylistOptions options, PlayerViewState player, MusicPlatform platform,
		bool connected, bool adding, string? addedTo, bool already = false)
	{
		if (addedTo is not null)
		{
			return new TileState
			{
				Icon = UiIcons.Check, Accent = already ? TileColors.Warning : TileColors.Success,
				Title = new TileText(already ? AlreadyKey : AddedKey),
				Subtitle = TileText.Literal(addedTo)
			};
		}

		if (TileTexts.NotReady(player, UiIcons.ListPlay) is { } waiting)
		{
			return waiting;
		}

		var accent = TileTexts.AccentOf(platform);
		var track = player.Title.Length > 0 ? player.Title : player.Artist;
		var second = options.ShowTrack && track.Length > 0 ? TileText.Literal(track) : TileTexts.AppLine(options.Tile, player);

		if (platform == MusicPlatform.None)
		{
			return new TileState
			{
				Icon = UiIcons.ListPlay, Inactive = true, Title = new TileText(AddKey),
				Subtitle = new TileText(UnsupportedKey, player.AppName)
			};
		}

		if (!connected)
		{
			return new TileState
			{
				Icon = UiIcons.ListPlay, Accent = accent, Inactive = true, Title = new TileText(AddKey),
				Subtitle = new TileText(ConnectKey, ((int)platform).ToString(CultureInfo.InvariantCulture))
			};
		}

		return new TileState
		{
			Icon = UiIcons.Plus,
			Accent = accent,
			Busy = adding,
			Title = new TileText(adding ? AddingKey : AddKey),
			Subtitle = second
		};
	}

	protected override void OnDisposing()
	{
		_source.Changed -= OnChanged;
		_services.Changed -= OnChanged;
		lock (Sync)
		{
			_resultTimer?.Dispose();
			_resultTimer = null;
			_picker.Dispose();
		}
	}

	private TileState Compute()
	{
		var platform = _app.Platform;
		return CustomTexts.Apply(Describe(_options, _app.Current, platform, _services.CanAddToPlaylist(platform), _adding, _addedTo, _already),
			_options.Tile, _app.Current);
	}

	private void OnChanged(object? sender, EventArgs args)
	{
		var prefetch = MusicPlatform.None;
		Update(() =>
		{
			_app.Refresh();
			_state.Set(Compute());
			var platform = _app.Platform;
			if (_app.Current.Phase == PlayerPhase.Ready && _listed.Platform != platform && platform != MusicPlatform.None
				&& _services.CanAddToPlaylist(platform) && !_prefetching && _time.GetUtcNow() >= _prefetchAfter)
			{
				_prefetching = true;
				prefetch = platform;
			}
		});

		if (prefetch != MusicPlatform.None)
		{
			// Listed ahead, so the picker opens with the playlists already in it.
			Run(async token =>
			{
				try
				{
					var playlists = await _services.GetPlaylistsAsync(prefetch, token).ConfigureAwait(false);
					Update(() => _listed = (prefetch, playlists));
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					// Tried again in a minute, not on every refresh, so a silent service is not hammered.
					Logger.Debug(exception, "Listing the {Platform} playlists ahead failed", prefetch);
					lock (Sync)
					{
						_prefetchAfter = _time.GetUtcNow() + TimeSpan.FromMinutes(1);
					}
				}
				finally
				{
					lock (Sync)
					{
						_prefetching = false;
					}
				}
			}, "Listing the playlists ahead");
		}
	}

	private void Press()
	{
		// Inside Dispatch, under the lock: what is read here is what was on screen when the user pressed.
		var player = _app.Current;
		var platform = _app.Platform;
		var origin = Origin;
		if (_adding || player.Phase != PlayerPhase.Ready)
		{
			return;
		}

		if (platform == MusicPlatform.None)
		{
			Run(token => Report(origin, Strings.Playlist.Unsupported(player.AppName), token), "Explaining the press");
			return;
		}

		if (!_services.CanAddToPlaylist(platform))
		{
			Run(token => Report(origin, ServiceMessages.Connect(platform, ServicePurpose.Playlist), token), "Explaining the press");
			return;
		}

		// The track is noted now: naming it can take a request, and the song may end while the list is open.
		var capture = _services.CaptureTrackAsync(platform, player.Title, player.Artist, Closing.Token);
		_ = capture.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
		var pickId = ++_pickCount;
		_pick = (pickId, platform, capture);
		_holding = [];
		_picker.Open(new PickerState
		{
			Title = _options.Tile.CustomPickerTitle is { } custom
				? TileText.Literal(CustomTexts.Fill(custom, player))
				: new TileText(PickerTitle),
			Items = _listed.Platform == platform ? Choices(_listed.Playlists) : [],
			Message = _listed.Platform == platform ? Note(_listed.Playlists) : new TileText(PickerLoading)
		});
		Run(token => FillPickerAsync(pickId, platform, capture, token), "Listing the playlists");
	}

	/// <param name="holding">The ids of the playlists that already hold the track: they are ticked.</param>
	internal static IReadOnlyList<PickItem> Choices(IReadOnlyList<PlaylistInfo> playlists, IReadOnlySet<string>? holding = null)
	{
		return
		[
			.. playlists.Select(playlist => new PickItem(playlist.Id, TileText.Literal(playlist.Name), UiIcons.ListPlay,
				holding?.Contains(playlist.Id) == true))
		];
	}

	private static TileText Note(IReadOnlyList<PlaylistInfo> playlists)
	{
		return playlists.Count == 0 ? new TileText(PickerEmpty) : TileText.None;
	}

	/// <summary>Lists the playlists for the open picker, within a bounded time: a service that does not answer
	/// is said in the list instead of leaving it loading.</summary>
	private async Task FillPickerAsync(int pickId, MusicPlatform platform, Task<TrackRef> capture, CancellationToken token)
	{
		IReadOnlyList<PlaylistInfo> playlists;
		using (var deadline = new CancellationTokenSource(ListTimeout, _time))
		using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token))
		{
			try
			{
				playlists = await _services.GetPlaylistsAsync(platform, limit.Token).ConfigureAwait(false);
			}
			catch (Exception exception) when (!token.IsCancellationRequested)
			{
				Logger.Warning(exception, "Listing the {Platform} playlists failed", platform);
				var failure = exception is OperationCanceledException ? ServiceFailure.Unreachable : ServiceMessages.FailureOf(exception);
				Update(() =>
				{
					if (_pick?.Id == pickId && _listed.Platform != platform)
					{
						_picker.Show(state => state with
						{
							Message = new TileText(FailureKey, ((int)platform).ToString(CultureInfo.InvariantCulture) + ":"
								+ ((int)failure).ToString(CultureInfo.InvariantCulture))
						});
					}
				});
				return;
			}
		}

		Update(() =>
		{
			_listed = (platform, playlists);
			if (_pick?.Id == pickId)
			{
				_picker.Show(state => state with { Items = Choices(playlists, _holding), Message = Note(playlists) });
			}
		});

		await TickAsync(pickId, capture, playlists, token).ConfigureAwait(false);
	}

	/// <summary>Ticks the playlists that already hold the track, each as soon as it is known. A playlist that cannot be
	/// read is left unticked.</summary>
	private async Task TickAsync(int pickId, Task<TrackRef> capture, IReadOnlyList<PlaylistInfo> playlists, CancellationToken token)
	{
		TrackRef track;
		try
		{
			track = await capture.WaitAsync(token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			// Said when a playlist is picked.
			return;
		}

		var failed = false;
		var parallel = new ParallelOptions { MaxDegreeOfParallelism = ChecksAtOnce, CancellationToken = token };
		await Parallel.ForEachAsync(playlists.Where(playlist => playlist.ItemCount != 0).Take(MaxChecked), parallel, async (playlist, stop) =>
		{
			if (Volatile.Read(ref failed) || Volatile.Read(ref _pickCount) != pickId || !_picker.IsOpen)
			{
				return;
			}

			try
			{
				if (!await _services.ContainsAsync(track, playlist.Id, stop).ConfigureAwait(false))
				{
					return;
				}
			}
			catch (Exception exception) when (!stop.IsCancellationRequested)
			{
				Logger.Debug(exception, "The playlist {Playlist} could not be checked", playlist.Name);
				if (exception is ServiceException { Failure: ServiceFailure.QuotaExceeded or ServiceFailure.Unauthorized })
				{
					// The next ones would be refused too.
					Volatile.Write(ref failed, true);
				}

				return;
			}

			Update(() =>
			{
				if (_pick?.Id == pickId)
				{
					_holding.Add(playlist.Id);
					_picker.Show(state => state with { Items = Choices(_listed.Playlists, _holding) });
				}
			});
		}).ConfigureAwait(false);
	}

	/// <summary>Asked again at the pick: the ticks may still be on their way, or a few minutes old.</summary>
	private async Task<bool> IsAlreadyInAsync(TrackRef track, string playlistId, bool ticked, CancellationToken token)
	{
		using var deadline = new CancellationTokenSource(CheckTimeout, _time);
		using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
		try
		{
			return await _services.ContainsAsync(track, playlistId, limit.Token, fresh: true).ConfigureAwait(false);
		}
		catch (Exception exception) when (!token.IsCancellationRequested)
		{
			Logger.Debug(exception, "The picked playlist could not be checked");
			return ticked;
		}
	}

	private void Pick(string playlistId)
	{
		// Inside Dispatch, under the lock. A row tapped while the list fades out does nothing.
		if (!_picker.IsOpen)
		{
			return;
		}

		var origin = Origin;
		if (_pick is not { } pick)
		{
			return;
		}

		var name = _listed.Platform == pick.Platform
			? _listed.Playlists.FirstOrDefault(playlist => playlist.Id == playlistId)?.Name ?? string.Empty
			: string.Empty;
		var ticked = _holding.Contains(playlistId);
		_pick = null;
		_picker.Close();
		_adding = true;
		_state.Set(Compute());
		Run(token => AddAsync(pick.Platform, pick.Capture, playlistId, name, ticked, origin, token), "Adding the track to a playlist");
	}

	private void ClosePicker()
	{
		_pick = null;
		_picker.Close();
	}

	private async Task AddAsync(MusicPlatform platform, Task<TrackRef> capture, string playlistId, string name,
		bool ticked, IUiEventOrigin? origin, CancellationToken token)
	{
		try
		{
			var track = await capture.ConfigureAwait(false);
			if (await IsAlreadyInAsync(track, playlistId, ticked, token).ConfigureAwait(false))
			{
				ShowAdded(name, already: true);
				return;
			}

			await _services.AddAsync(track, playlistId, token).ConfigureAwait(false);
			Logger.Information("Added {Track} to the {Platform} playlist {Playlist}", track.Title, platform, name);
			ShowAdded(name, already: false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			Logger.Warning(exception, "Adding the track to a {Platform} playlist failed", platform);
			SetAdding(false);
			await Report(origin, ServiceMessages.For(ServiceMessages.FailureOf(exception), platform, ServicePurpose.Playlist), token)
				.ConfigureAwait(false);
		}
	}

	private void SetAdding(bool adding)
	{
		Update(() =>
		{
			_adding = adding;
			_state.Set(Compute());
		});
	}

	private void ShowAdded(string playlist, bool already)
	{
		Update(() =>
		{
			_adding = false;
			_addedTo = playlist;
			_already = already;
			_state.Set(Compute());
			_resultTimer?.Dispose();
			_resultTimer = _time.CreateTimer(_ => Update(() =>
			{
				_addedTo = null;
				_state.Set(Compute());
			}), null, ResultShown, Timeout.InfiniteTimeSpan);
		});
	}

	private static async Task Report(IUiEventOrigin? origin, LocalizedText message, CancellationToken token)
	{
		if (origin is not null)
		{
			await origin.ReportFailureAsync(message, token).ConfigureAwait(false);
		}
	}
}
