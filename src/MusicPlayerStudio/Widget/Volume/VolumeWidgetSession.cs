using System.Globalization;
using MacroDeck.Localization;
using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget.Tiles;
using Serilog;

namespace MusicPlayerStudio.Widget.Volume;

/// <summary>What the last read of a volume found.</summary>
/// <param name="Key">Which app and which control it was read for.</param>
/// <param name="Volume">The percentage, or <c>null</c> when there was nothing to read.</param>
/// <param name="Failure">Why an app volume could not be read.</param>
public sealed record VolumeReading(string Key, int? Volume, ServiceFailure Failure)
{
	public static readonly VolumeReading None = new(string.Empty, null, ServiceFailure.None);
}

/// <summary>
/// A slider for the followed app's volume, either its slider in Windows' volume mixer or the volume inside
/// Spotify / YouTube Music, as the user chose per platform. Never the PC's volume. Dragging sends the value a few
/// times a second and once more on release; while the user drags or just let go, readings do not move the slider
/// back.
/// </summary>
public sealed class VolumeWidgetSession : LiveSession
{
	internal static readonly TimeSpan PollPeriod = TimeSpan.FromSeconds(2);
	internal static readonly TimeSpan PushSpacing = TimeSpan.FromMilliseconds(200);
	internal static readonly TimeSpan MixerPushSpacing = TimeSpan.FromMilliseconds(40);
	internal static readonly TimeSpan QuietAfterPush = TimeSpan.FromSeconds(2.5);

	private const string TitleKey = "volume.title";
	private const string UnavailableKey = "volume.unavailable";
	private const string ConnectKey = "volume.connect";
	private const string FailureKey = "volume.failure";
	private const string ReadingKey = "volume.reading";
	private const string SilentKey = "volume.silent";

	private readonly VolumeOptions _options;
	private readonly IMediaSessionSource _source;
	private readonly AppVolumes _volumes;
	private readonly TimeProvider _time;
	private readonly FollowedApp _app;
	private readonly UiState<VolumeState> _state;

	private VolumeReading _reading = VolumeReading.None;
	private int? _wanted;
	private bool _pushing;
	private DateTimeOffset _quietUntil;
	private IUiEventOrigin? _pushOrigin;

	public VolumeWidgetSession(
		UiSurface surface,
		VolumeOptions options,
		IMediaSessionSource source,
		AppVolumes volumes,
		TimeProvider time,
		ILogger logger,
		ArtworkPublisher? artwork = null)
		: base(logger.ForContext<VolumeWidgetSession>())
	{
		ArgumentNullException.ThrowIfNull(surface);
		ArgumentNullException.ThrowIfNull(options);

		_options = options;
		_source = source;
		_volumes = volumes;
		_time = time;
		_app = new FollowedApp(options.Tile.Filter, source, time);
		_app.Refresh();
		_state = new UiState<VolumeState>(Compute());

		IReadOnlyList<UiEventHandler> events =
		[
			UiEventHandler.On(MacroDeck.Ui.Components.UiComponentEvents.Adjust, (UiEventData data) => OnSlide(data)),
			UiEventHandler.On(MacroDeck.Ui.Components.UiComponentEvents.Change, (UiEventData data) => OnSlide(data))
		];
		Attach(new UiView(surface, VolumeView.Build(_state, options, Localize, events, UiWidgetSafeArea.RadiusOf(surface), CustomIcon)));
		LoadCustomIcon(options.Tile.IconFile, artwork);

		_source.Changed += OnChanged;
		_volumes.Services.Changed += OnServicesChanged;
		_source.EnsureStarted();
		Run(PollAsync, "Reading the app's volume");
		Every(PollPeriod, time, async token =>
		{
			OnChanged(this, EventArgs.Empty);
			await PollAsync(token).ConfigureAwait(false);
		}, "Refreshing the app's volume");
	}

	internal VolumeState State => _state.Peek();

	internal static UiText Localize(TileText text)
	{
		return TileTexts.Common(text) ?? text.Key switch
		{
			TitleKey => Strings.Volume.Title(),
			UnavailableKey => Strings.Volume.Unavailable(),
			ReadingKey => Strings.Volume.Reading(),
			SilentKey => Strings.Volume.Silent(text.Argument),
			ConnectKey => ServiceMessages.Connect(Platform(text.Argument), ServicePurpose.Volume),
			FailureKey => Failure(text.Argument),
			_ => UiText.Of(text.Argument)
		};
	}

	/// <summary>Which app and which control a reading belongs to: a reading for another one is not shown.</summary>
	internal static string KeyOf(PlayerViewState player, VolumeSource source)
	{
		return source + "\n" + player.AppId + "\n" + player.AppName;
	}

	internal static VolumeState Describe(VolumeOptions options, PlayerViewState player, MusicPlatform platform,
		VolumeSource source, bool canControlApp, VolumeReading reading)
	{
		if (TileTexts.NotReady(player, string.Empty) is { } waiting)
		{
			return new VolumeState { Title = waiting.Title, Message = waiting.Subtitle, Inactive = true, Source = source };
		}

		var title = options.Tile.ShowAppName && player.AppName.Length > 0
			? TileText.Literal(player.AppName)
			: new TileText(TitleKey);
		var state = new VolumeState { Title = title, Accent = options.SliderColor(platform), Source = source };

		if (source == VolumeSource.None)
		{
			return state with { Inactive = true, Message = new TileText(UnavailableKey) };
		}

		if (source == VolumeSource.App && !canControlApp)
		{
			return state with { Inactive = true, Message = new TileText(ConnectKey, Code(platform)) };
		}

		if (reading.Key != KeyOf(player, source))
		{
			return state with { Message = new TileText(ReadingKey) };
		}

		if (reading.Volume is { } percent)
		{
			return state with { Level = percent / 100.0 };
		}

		if (source == VolumeSource.Mixer)
		{
			return state with { Inactive = true, Message = new TileText(SilentKey, player.AppName) };
		}

		var failure = reading.Failure == ServiceFailure.None ? ServiceFailure.NoActiveDevice : reading.Failure;
		return state with
		{
			Inactive = true,
			Message = new TileText(FailureKey, Code(platform) + ":" + ((int)failure).ToString(CultureInfo.InvariantCulture))
		};
	}

	/// <summary>Rounds a slider position to the widget's step, as a whole percentage.</summary>
	internal static int ToPercent(double level, int step)
	{
		var percent = Math.Clamp(level, 0, 1) * 100;
		var snapped = Math.Round(percent / step, MidpointRounding.AwayFromZero) * step;
		return (int)Math.Clamp(snapped, 0, 100);
	}

	protected override void OnDisposing()
	{
		_source.Changed -= OnChanged;
		_volumes.Services.Changed -= OnServicesChanged;
	}

	private static string Code(MusicPlatform platform)
	{
		return ((int)platform).ToString(CultureInfo.InvariantCulture);
	}

	private static MusicPlatform Platform(string code)
	{
		return int.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
			&& Enum.IsDefined(typeof(MusicPlatform), value)
				? (MusicPlatform)value
				: MusicPlatform.None;
	}

	private static UiText Failure(string argument)
	{
		var parts = argument.Split(':');
		var failure = parts.Length == 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
			? (ServiceFailure)code
			: ServiceFailure.Rejected;
		return ServiceMessages.For(failure, Platform(parts[0]), ServicePurpose.Volume);
	}

	private VolumeSource CurrentSource()
	{
		var platform = _app.Platform;
		return _volumes.SourceFor(platform, _options.ModeFor(platform));
	}

	private VolumeState Compute()
	{
		var platform = _app.Platform;
		var state = Describe(_options, _app.Current, platform, CurrentSource(), _volumes.Services.CanControlVolume(platform), _reading);
		return state.HasSlider && _options.Tile.CustomTitle is { } custom
			? state with { Title = TileText.Literal(CustomTexts.Fill(custom, _app.Current)) }
			: state;
	}

	private void OnChanged(object? sender, EventArgs args)
	{
		var stale = false;
		Update(() =>
		{
			_app.Refresh();
			stale = _reading.Key != KeyOf(_app.Current, CurrentSource());
			_state.Set(Compute());
		});

		if (stale)
		{
			Run(PollAsync, "Reading the app's volume");
		}
	}

	private void OnServicesChanged(object? sender, EventArgs args)
	{
		Update(() =>
		{
			_reading = VolumeReading.None;
			_state.Set(Compute());
		});
		Run(PollAsync, "Reading the app's volume");
	}

	private async Task PollAsync(CancellationToken token)
	{
		PlayerViewState player;
		MusicPlatform platform;
		VolumeSource source;
		lock (Sync)
		{
			player = _app.Current;
			platform = _app.Platform;
			source = CurrentSource();
			if (player.Phase != PlayerPhase.Ready || source == VolumeSource.None
				|| (source == VolumeSource.App && !_volumes.Services.CanControlVolume(platform))
				|| _pushing || _time.GetUtcNow() < _quietUntil)
			{
				return;
			}
		}

		int? volume = null;
		var failure = ServiceFailure.None;
		try
		{
			volume = await _volumes.GetAsync(source, platform, player.AppId, player.AppName, token).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			failure = ServiceMessages.FailureOf(exception);
			Logger.Debug(exception, "Reading the {Source} volume of {App} failed", source, player.AppName);
		}

		var reading = new VolumeReading(KeyOf(player, source), volume, failure);
		Update(() =>
		{
			if (reading.Key != KeyOf(_app.Current, CurrentSource()) || _pushing || _time.GetUtcNow() < _quietUntil)
			{
				return;
			}

			_reading = reading;
			_state.Set(Compute());
		});
	}

	private UiEventOutcome OnSlide(UiEventData data)
	{
		if (!data.TryGetDouble(out var level) || double.IsNaN(level))
		{
			return UiEventOutcome.Rejected("The slider sent no number.");
		}

		// Inside Dispatch, under the lock.
		if (!_state.Peek().HasSlider)
		{
			return UiEventOutcome.Rejected("The volume cannot be controlled right now.");
		}

		var player = _app.Current;
		var platform = _app.Platform;
		var source = CurrentSource();
		var percent = ToPercent(level, _options.Step);
		_reading = new VolumeReading(KeyOf(player, source), percent, ServiceFailure.None);
		_wanted = percent;
		_quietUntil = _time.GetUtcNow() + QuietAfterPush;
		_pushOrigin = Origin ?? _pushOrigin;
		using (View.Batch())
		{
			_state.Set(Compute());
		}

		if (!_pushing)
		{
			_pushing = true;
			Run(token => PushAsync(player, platform, source, token), "Setting the app's volume");
		}

		return UiEventOutcome.Accepted;
	}

	/// <summary>Sends the latest wanted value, then waits a moment and sends again if it moved meanwhile, so a
	/// drag costs a few requests a second at most and the last position always arrives.</summary>
	private async Task PushAsync(PlayerViewState player, MusicPlatform platform, VolumeSource source, CancellationToken token)
	{
		try
		{
			while (true)
			{
				int target;
				IUiEventOrigin? origin;
				lock (Sync)
				{
					if (_wanted is not { } wanted || Disposed)
					{
						return;
					}

					target = wanted;
					_wanted = null;
					origin = _pushOrigin;
				}

				LocalizedText? problem = null;
				try
				{
					if (!await _volumes.SetAsync(source, platform, player.AppId, player.AppName, target, token).ConfigureAwait(false))
					{
						problem = Strings.Volume.Silent(player.AppName);
					}
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					Logger.Information(exception, "Setting the volume of {App} to {Percent} failed", player.AppName, target);
					problem = ServiceMessages.For(ServiceMessages.FailureOf(exception), platform, ServicePurpose.Volume);
				}

				if (problem is { } message)
				{
					lock (Sync)
					{
						_wanted = null;
					}

					if (origin is not null)
					{
						await origin.ReportFailureAsync(message, token).ConfigureAwait(false);
					}

					return;
				}

				await Task.Delay(source == VolumeSource.Mixer ? MixerPushSpacing : PushSpacing, _time, token).ConfigureAwait(false);
			}
		}
		finally
		{
			lock (Sync)
			{
				_pushing = false;
				_quietUntil = _time.GetUtcNow() + QuietAfterPush;
			}
		}
	}
}
