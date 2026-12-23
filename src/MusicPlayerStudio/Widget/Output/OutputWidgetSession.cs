using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Widget.Tiles;
using Serilog;

namespace MusicPlayerStudio.Widget.Output;

/// <summary>
/// Shows which output the followed app plays on and moves it to another one on a press, like picking a device
/// for an app in Windows' volume mixer. Only that app moves: the rest of the PC keeps its output.
/// </summary>
public sealed class OutputWidgetSession : LiveSession
{
	internal static readonly TimeSpan RefreshPeriod = TimeSpan.FromSeconds(4);

	private const string DefaultOutput = "output.default";
	private const string DefaultOutputNamed = "output.defaultNamed";
	private const string DefaultApp = "output.defaultApp";
	private const string DefaultShort = "output.defaultShort";
	private const string Unsupported = "output.unsupported";
	private const string UnsupportedDetail = "output.unsupportedDetail";
	private const string Silent = "output.silent";
	private const string Moving = "output.moving";
	private const string PickerTitle = "output.pickerTitle";
	private const string PickerDefault = "output.pickerDefault";
	private const string PickerLoading = "output.pickerLoading";
	private const string PickerEmpty = "output.pickerEmpty";
	private const string PickerSilent = "output.pickerSilent";

	private readonly OutputOptions _options;
	private readonly IMediaSessionSource _source;
	private readonly IAudioRouting _routing;
	private readonly FollowedApp _app;
	private readonly UiState<TileState> _state;
	private readonly SemaphoreSlim _routeGate = new(1, 1);

	private readonly PickerControl _picker;

	private RouteReading _route = RouteReading.Unknown;
	private bool _moving;

	// The pictures the user chose per output (by output id), and the output the face shows.
	private readonly UiState<IReadOnlyDictionary<string, MacroDeck.Ui.Model.Resources.UiResource>> _pictures =
		new(new Dictionary<string, MacroDeck.Ui.Model.Resources.UiResource>());
	private readonly UiState<string?> _shown = new(null);
	private ArtworkPublisher? _picturePublisher;
	private EventHandler? _pictureReset;

	public OutputWidgetSession(
		UiSurface surface,
		OutputOptions options,
		IMediaSessionSource source,
		IAudioRouting routing,
		TimeProvider time,
		ILogger logger,
		ArtworkPublisher? artwork = null)
		: base(logger.ForContext<OutputWidgetSession>())
	{
		ArgumentNullException.ThrowIfNull(surface);
		ArgumentNullException.ThrowIfNull(options);

		_options = options;
		_source = source;
		_routing = routing;
		_app = new FollowedApp(options.Tile.Filter, source, time);
		_app.Refresh();
		_state = new UiState<TileState>(Compute());
		_picker = PickerControl.For(options.Tile, time, Update);
		Attach(new UiView(surface,
			TileView.Build(_state, options.Tile, Localize, Press, UiWidgetSafeArea.RadiusOf(surface),
				PickerBinding.For(_picker, Pick, _picker.Close), CustomIcon, FacePicture)));
		LoadCustomIcon(options.Tile.IconFile, artwork);
		LoadPictures(artwork);

		_source.Changed += OnSourceChanged;
		_source.EnsureStarted();
		Run(ReadRouteAsync, "Reading the app's output");
		Every(RefreshPeriod, time, async token =>
		{
			OnSourceChanged(this, EventArgs.Empty);
			await ReadRouteAsync(token).ConfigureAwait(false);
		}, "Refreshing the app's output");
	}

	internal TileState State => _state.Peek();

	internal PickerState Picker => _picker.State.Peek();

	internal static UiText Localize(TileText text)
	{
		return TileTexts.Common(text) ?? text.Key switch
		{
			DefaultOutput => Strings.Output.Default(),
			DefaultOutputNamed => Strings.Output.DefaultNamed(text.Argument),
			DefaultApp => Strings.Output.DefaultApp(text.Argument),
			DefaultShort => Strings.Output.DefaultShort(),
			Unsupported => Strings.Output.Unsupported(),
			UnsupportedDetail => Strings.Output.UnsupportedDetail(),
			Silent => Strings.Output.Silent(text.Argument),
			Moving => Strings.Output.Moving(),
			PickerTitle => Strings.Output.Picker.Title(text.Argument),
			PickerDefault => Strings.Output.Picker.DefaultRow(),
			PickerLoading => Strings.Output.Picker.Loading(),
			PickerEmpty => Strings.Output.Picker.Empty(),
			PickerSilent => Strings.Output.Picker.Silent(text.Argument),
			_ => UiText.Of(text.Argument)
		};
	}

	/// <summary>The tile for an app, its route and the outputs there are.</summary>
	internal static TileState Describe(OutputOptions options, PlayerViewState player, RouteReading route,
		AudioRoutingStatus status, bool moving)
	{
		if (status == AudioRoutingStatus.Unsupported)
		{
			return new TileState
			{
				Icon = UiIcons.DeviceSpeaker, Inactive = true, Title = new TileText(Unsupported),
				Subtitle = new TileText(UnsupportedDetail)
			};
		}

		if (TileTexts.NotReady(player, UiIcons.DeviceSpeaker) is { } waiting)
		{
			return waiting;
		}

		var accent = TileTexts.AccentOf(Accounts.MusicPlatforms.Of(player.AppId, player.AppName));
		var appLine = TileTexts.AppLine(options.Tile, player);
		if (moving)
		{
			return new TileState
			{
				Icon = UiIcons.DeviceSpeaker, Accent = accent, Busy = true, Title = new TileText(Moving), Subtitle = appLine
			};
		}

		if (route.AppKey != Key(player))
		{
			// Not read for this app yet: say nothing wrong, the read is a moment away.
			return new TileState { Icon = UiIcons.DeviceSpeaker, Accent = accent, Title = TileText.Literal("…"), Subtitle = appLine };
		}

		var output = route.Route.OutputId is { } id ? route.Outputs.FirstOrDefault(candidate => candidate.Id == id) : null;
		var fallback = route.Outputs.FirstOrDefault(candidate => candidate.IsDefault);
		var shown = output ?? fallback;
		var title = shown is not null ? TileText.Literal(ShortName(shown, route.Outputs)) : new TileText(DefaultOutput);

		// Following the system default is said on the second line, so the first stays short enough for a 1x1 tile.
		TileText subtitle;
		if (!route.Route.HasProcess)
		{
			subtitle = new TileText(Silent, player.AppName);
		}
		else if (output is null && shown is not null)
		{
			subtitle = appLine.IsEmpty ? new TileText(DefaultShort) : new TileText(DefaultApp, player.AppName);
		}
		else
		{
			subtitle = appLine;
		}

		return new TileState
		{
			Icon = shown is null ? UiIcons.DeviceSpeaker : IconOf(options, shown),
			Accent = accent,
			Title = title,
			Subtitle = subtitle
		};
	}

	/// <summary>
	/// An output's name without the adapter Windows adds in parentheses ("Casque" for "Casque (Arctis 7)"), unless
	/// another output would then read the same.
	/// </summary>
	internal static string ShortName(AudioOutput output, IReadOnlyList<AudioOutput> all)
	{
		var cut = output.Name.IndexOf(" (", StringComparison.Ordinal);
		if (cut <= 0)
		{
			return output.Name;
		}

		var name = output.Name[..cut];
		var clash = all.Any(other => other.Id != output.Id
			&& string.Equals(other.Name.Split(" (")[0], name, StringComparison.OrdinalIgnoreCase));
		return clash ? output.Name : name;
	}

	/// <summary>The output a cycling press moves to: the one after the current one among those chosen.</summary>
	internal static string? NextInCycle(IReadOnlyList<AudioOutput> outputs, IReadOnlyList<string> chosen, string? current)
	{
		var ring = chosen.Count > 0
			? chosen.Where(id => outputs.Any(output => output.Id == id)).ToList()
			: outputs.Select(output => output.Id).ToList();
		if (ring.Count == 0)
		{
			return null;
		}

		// An app on the default plays on the default output, so the cycle continues from there.
		var effective = current ?? outputs.FirstOrDefault(output => output.IsDefault)?.Id;
		var index = effective is null ? -1 : ring.IndexOf(effective);
		return ring[(index + 1) % ring.Count];
	}

	internal static bool IsHeadset(string name)
	{
		string[] hints = ["casque", "headphone", "headset", "écouteur", "ecouteur", "earbud", "airpods", "buds", "arctis", "hyperx", "kraken"];
		return hints.Any(hint => name.Contains(hint, StringComparison.OrdinalIgnoreCase));
	}

	protected override void OnDisposing()
	{
		_source.Changed -= OnSourceChanged;
		if (_picturePublisher is not null && _pictureReset is not null)
		{
			_picturePublisher.Reset -= _pictureReset;
		}

		lock (Sync)
		{
			_picker.Dispose();
		}
	}

	private static string Key(PlayerViewState player)
	{
		return player.AppId + "\n" + player.AppName;
	}

	private MacroDeck.Ui.Model.Resources.UiResource? FacePicture()
	{
		var state = _state.Value;
		if (state.Busy || state.Inactive || state.Icon == UiIcons.Check)
		{
			return CustomIcon.Value;
		}

		return _shown.Value is { } id && _pictures.Value.TryGetValue(id, out var picture) ? picture : CustomIcon.Value;
	}

	/// <summary>The output the face shows for this app, once its route is read.</summary>
	internal static string? ShownId(PlayerViewState player, RouteReading route, AudioRoutingStatus status)
	{
		if (status == AudioRoutingStatus.Unsupported || route.AppKey != Key(player))
		{
			return null;
		}

		var output = route.Route.OutputId is { } id ? route.Outputs.FirstOrDefault(candidate => candidate.Id == id) : null;
		return (output ?? route.Outputs.FirstOrDefault(candidate => candidate.IsDefault))?.Id;
	}

	private void LoadPictures(ArtworkPublisher? publisher)
	{
		if (publisher is null || _options.OutputPictures.Count == 0)
		{
			return;
		}

		_picturePublisher = publisher;
		_pictureReset = (_, _) => Run(token => UploadPicturesAsync(publisher, token), "Uploading the output pictures");
		publisher.Reset += _pictureReset;
		Run(token => UploadPicturesAsync(publisher, token), "Uploading the output pictures");
	}

	private async Task UploadPicturesAsync(ArtworkPublisher publisher, CancellationToken token)
	{
		var outputs = _routing.Status == AudioRoutingStatus.Unsupported ? [] : _routing.GetOutputs();
		var uploaded = new Dictionary<string, MacroDeck.Ui.Model.Resources.UiResource>(StringComparer.Ordinal);
		foreach (var output in outputs)
		{
			if (_options.PictureFor(output.Id) is { } path
				&& await publisher.PublishIconAsync(path, token).ConfigureAwait(false) is { } picture)
			{
				uploaded[output.Id] = picture;
			}
		}

		Update(() => _pictures.Set(uploaded));
	}

	private IReadOnlyList<PickItem> WithPictures(IReadOnlyList<PickItem> items)
	{
		var pictures = _pictures.Peek();
		return pictures.Count == 0
			? items
			: [.. items.Select(item => pictures.TryGetValue(item.Id, out var picture) ? item with { Picture = picture } : item)];
	}

	private TileState Compute()
	{
		_shown.Set(ShownId(_app.Current, _route, _routing.Status));
		var state = Describe(_options, _app.Current, _route, _routing.Status, _moving);
		return CustomTexts.Apply(state, _options.Tile, _app.Current, state.Title.Key.Length == 0 ? state.Title.Argument : string.Empty);
	}

	private void OnSourceChanged(object? sender, EventArgs args)
	{
		var appChanged = false;
		Update(() =>
		{
			appChanged = _app.Refresh() && _route.AppKey != Key(_app.Current);
			_state.Set(Compute());
		});

		if (appChanged)
		{
			Run(ReadRouteAsync, "Reading the app's output");
		}
	}

	private async Task ReadRouteAsync(CancellationToken cancellationToken)
	{
		if (_routing.Status == AudioRoutingStatus.Unsupported)
		{
			return;
		}

		await _routeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			PlayerViewState player;
			lock (Sync)
			{
				player = _app.Current;
			}

			if (player.Phase != PlayerPhase.Ready)
			{
				return;
			}

			var outputs = _routing.GetOutputs();
			var route = _routing.GetRoute(player.AppId, player.AppName);
			var reading = new RouteReading(Key(player), route, outputs);
			Update(() =>
			{
				if (reading.AppKey == Key(_app.Current))
				{
					_route = reading;
					_state.Set(Compute());
				}
			});
		}
		finally
		{
			_routeGate.Release();
		}
	}

	private void Press()
	{
		// Inside Dispatch, under the lock: the app and origin read here are this press's.
		var player = _app.Current;
		var origin = Origin;
		if (player.Phase != PlayerPhase.Ready || _routing.Status == AudioRoutingStatus.Unsupported || _moving)
		{
			return;
		}

		// A physical deck button has no screen to show the list on, so it moves to the next output instead.
		if (_options.Mode == OutputModes.Cycle || origin?.ClientId is null)
		{
			var route = _route.AppKey == Key(player) ? _route : RouteReading.Unknown;
			Run(token => CycleAsync(player, route, origin, token), "Moving the app to the next output");
			return;
		}

		var known = _route.AppKey == Key(player) ? _route : null;
		_picker.Open(new PickerState
		{
			Title = _options.Tile.CustomPickerTitle is { } custom
				? TileText.Literal(CustomTexts.Fill(custom, player))
				: new TileText(PickerTitle, player.AppName),
			Items = known is null ? [] : WithPictures(Choices(known, _options)),
			Message = known is null ? new TileText(PickerLoading) : Note(known, player)
		});
		Run(token => FillPickerAsync(player, token), "Listing the outputs");
	}

	/// <summary>The picker's rows: the system default, then every output, the current one marked.</summary>
	/// <summary>An output's icon: the user's choice for it, else headphones or a speaker from its name.</summary>
	internal static string IconOf(OutputOptions options, AudioOutput output)
	{
		return options.IconFor(output.Id) ?? (IsHeadset(output.Name) ? UiIcons.DeviceHeadphones : UiIcons.DeviceSpeaker);
	}

	internal static IReadOnlyList<PickItem> Choices(RouteReading reading, OutputOptions? options = null)
	{
		options ??= new OutputOptions();
		var items = new List<PickItem>
		{
			new(OutputWidgetType.DefaultAnswer, new TileText(PickerDefault), UiIcons.Settings,
				reading.Route.HasProcess && reading.Route.OutputId is null)
		};
		items.AddRange(reading.Outputs.Select(output => new PickItem(output.Id, TileText.Literal(ShortName(output, reading.Outputs)),
			IconOf(options, output), reading.Route.OutputId == output.Id)));
		return items;
	}

	private static TileText Note(RouteReading reading, PlayerViewState player)
	{
		return reading.Outputs.Count == 0
			? new TileText(PickerEmpty)
			: reading.Route.HasProcess ? TileText.None : new TileText(PickerSilent, player.AppName);
	}

	private async Task FillPickerAsync(PlayerViewState player, CancellationToken token)
	{
		try
		{
			await ReadRouteAsync(token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			Logger.Warning(exception, "Listing the outputs failed");
			Update(() => _picker.Show(state => state with { Message = new TileText(PickerEmpty) }));
			return;
		}

		Update(() =>
		{
			if (_route.AppKey == Key(player))
			{
				_picker.Show(state => state with { Items = WithPictures(Choices(_route, _options)), Message = Note(_route, player) });
			}
		});
	}

	private void Pick(string id)
	{
		// Inside Dispatch, under the lock. A row tapped while the list fades out does nothing.
		if (!_picker.IsOpen)
		{
			return;
		}

		var player = _app.Current;
		var origin = Origin;
		_picker.Close();
		if (player.Phase != PlayerPhase.Ready)
		{
			return;
		}

		var target = id == OutputWidgetType.DefaultAnswer ? null : id;
		Run(token => MoveAsync(player, target, origin, token), "Moving the app to an output");
	}

	private async Task CycleAsync(PlayerViewState player, RouteReading known, IUiEventOrigin? origin, CancellationToken token)
	{
		var outputs = known.Outputs.Count > 0 ? known.Outputs : _routing.GetOutputs();
		var current = known.AppKey == Key(player) ? known.Route.OutputId : _routing.GetRoute(player.AppId, player.AppName).OutputId;
		if (NextInCycle(outputs, _options.CycleOutputs, current) is not { } next)
		{
			await Report(origin, Strings.Output.NoOutputs(), token).ConfigureAwait(false);
			return;
		}

		// The output the system uses anyway is the default: route there by following the default again.
		var target = outputs.FirstOrDefault(output => output.Id == next) is { IsDefault: true } ? null : next;
		await MoveAsync(player, target, origin, token).ConfigureAwait(false);
	}

	private async Task MoveAsync(PlayerViewState player, string? outputId, IUiEventOrigin? origin, CancellationToken token)
	{
		Update(() =>
		{
			_moving = true;
			_state.Set(Compute());
		});

		bool moved;
		try
		{
			moved = await Task.Run(() => _routing.SetRoute(player.AppId, player.AppName, outputId), token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			Logger.Warning(exception, "Moving {App} to output {Output} failed", player.AppName, outputId ?? "default");
			moved = false;
		}
		finally
		{
			Update(() =>
			{
				_moving = false;
				_state.Set(Compute());
			});
		}

		if (!moved)
		{
			await Report(origin, Strings.Output.MoveFailed(player.AppName), token).ConfigureAwait(false);
		}

		await ReadRouteAsync(token).ConfigureAwait(false);
	}

	private static async Task Report(IUiEventOrigin? origin, MacroDeck.Localization.LocalizedText message, CancellationToken token)
	{
		if (origin is not null)
		{
			await origin.ReportFailureAsync(message, token).ConfigureAwait(false);
		}
	}
}

/// <summary>An app's route as last read, with the outputs it was read against.</summary>
internal sealed record RouteReading(string AppKey, AppRoute Route, IReadOnlyList<AudioOutput> Outputs)
{
	public static readonly RouteReading Unknown = new(string.Empty, new AppRoute(null, false), []);

	public bool Equals(RouteReading? other)
	{
		return other is not null && AppKey == other.AppKey && Route == other.Route && Outputs.SequenceEqual(other.Outputs);
	}

	public override int GetHashCode()
	{
		return HashCode.Combine(AppKey, Route, Outputs.Count);
	}
}
