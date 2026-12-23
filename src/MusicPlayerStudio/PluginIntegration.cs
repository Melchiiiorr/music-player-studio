using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.ConfigFlow;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Variables;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Variables;
using MusicPlayerStudio.Widget;
using MusicPlayerStudio.Widget.Output;
using MusicPlayerStudio.Widget.Playlist;
using MusicPlayerStudio.Widget.Tiles;
using MusicPlayerStudio.Widget.Volume;
using Serilog;

namespace MusicPlayerStudio;

/// <summary>
/// Offers the plugin's widget types (the player, the audio output, the app volume and "add to playlist"), serves
/// their tiles, previews, settings and dialogs, connects the music accounts through a config flow and exposes
/// the in-app volume as a writable variable. The media apps are read once for the whole plugin by
/// <see cref="IMediaSessionSource" />.
/// </summary>
public sealed class PluginIntegration
	: IPluginIntegration, IWidgetTypeProvider, IUiProvider, IConfigFlowProvider, IVariableProvider
{
	private readonly ILogger _logger;
	private readonly IMediaSessionSource _source;
	private readonly ArtworkPublisher _artwork;
	private readonly TimeProvider _time;
	private readonly IAudioRouting _routing;
	private readonly MusicServices _services;
	private readonly AppVolumes _volumes;
	private readonly VolumeVariable _volume;
	private readonly ISpicetifyBridge _spicetify;

	public PluginIntegration(
		ILogger logger,
		IMediaSessionSource source,
		ArtworkPublisher artwork,
		TimeProvider time,
		IAudioRouting routing,
		MusicServices services,
		AppVolumes volumes,
		ISpicetifyBridge spicetify)
	{
		_logger = logger.ForContext<PluginIntegration>();
		_source = source;
		_artwork = artwork;
		_time = time;
		_routing = routing;
		_services = services;
		_volumes = volumes;
		_volume = new VolumeVariable(source, volumes, logger);
		_spicetify = spicetify;
		_services.UseSpicetify(spicetify);
	}

	public static IReadOnlyList<WidgetTypeDescriptor> WidgetTypes { get; } =
	[
		PlayerWidgetType.Descriptor,
		OutputWidgetType.Descriptor,
		VolumeWidgetType.Descriptor,
		PlaylistWidgetType.Descriptor
	];

	public IReadOnlyList<IActionDefinition> Actions { get; } = [];

	public string ProviderName => "Music Player Studio";

	public IReadOnlyList<UiSurfaceDeclaration> Surfaces { get; } =
	[
		new() { Kind = UiSurfaceKinds.Widget, SessionMode = UiSessionModes.Shared },
		new() { Kind = UiSurfaceKinds.Preview, SessionMode = UiSessionModes.Shared },
		new() { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive }
	];

	/// <summary>Every setting has a default: the player runs without any account, and the flow stays on the
	/// integration's page for connecting Spotify, Google or a YouTube Music desktop app.</summary>
	public bool RequiresConfiguration => false;

	public bool AllowsMultipleConfigurations => true;

	public IReadOnlyList<VariableDefinition> Variables { get; } = [VolumeVariable.Definition];

	/// <summary>
	/// Runs again after a reconnect that did not resume the session, and after the accounts flow is saved;
	/// uploaded covers belong to the old session then, so the publisher starts over with the new registry.
	/// </summary>
	public async Task InitializeAsync(IIntegrationContext context)
	{
		ArgumentNullException.ThrowIfNull(context);

		_artwork.Attach(context.UiResources);
		_source.EnsureStarted();
		_services.UseHost(context.Http);

		// Listens once, on loopback, for the Spicetify extension inside the Spotify desktop app.
		(_spicetify as SpicetifyBridge)?.Start();

		// Bounded, so a slow host never holds the integration's start up for a cosmetic picture.
		using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
		{
			await SampleCover.RegisterAsync(context.UiResources, _logger, timeout.Token).ConfigureAwait(false);
		}

		using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
		{
			await _services.LoadAsync(context.Config, timeout.Token).ConfigureAwait(false);
		}

		_logger.Information("Initialized; media source is {Status}, audio routing is {Routing}",
			_source.Status, _routing.Status);
	}

	public Task ShutdownAsync()
	{
		return Task.CompletedTask;
	}

	public IConfigFlow CreateConfigFlow()
	{
		return new AccountsConfigFlow(_services, _time, _logger);
	}

	public ValueTask<VariableReading> ReadAsync(string localId, CancellationToken cancellationToken = default)
	{
		return localId == VolumeVariable.Id
			? _volume.ReadAsync(cancellationToken)
			: ValueTask.FromResult(VariableReading.Unavailable);
	}

	public ValueTask<VariableWriteResult> SetValueAsync(string localId, object? value,
		CancellationToken cancellationToken = default)
	{
		return localId == VolumeVariable.Id
			? _volume.WriteAsync(value, cancellationToken)
			: ValueTask.FromResult(VariableWriteResult.NotFound());
	}

	public async Task InitializeAsync(IWidgetTypeProviderContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);

		foreach (var type in WidgetTypes)
		{
			await context.RegisterWidgetTypeAsync(type, cancellationToken).ConfigureAwait(false);
		}
	}

	public IReadOnlyList<WidgetTypeDescriptor> GetWidgetTypes()
	{
		return WidgetTypes;
	}

	public Task<IUiSession?> CreateSessionAsync(UiSessionRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);

		return Task.FromResult(CreateSession(request.Surface));
	}

	private IUiSession? CreateSession(UiSurface surface)
	{
		if (PlayerWidgetType.IsConfiguration(surface))
		{
			return new PlayerConfigSession(surface, _source);
		}

		if (OutputWidgetType.IsConfiguration(surface))
		{
			return new TileConfigSession(surface, _source, data => OutputWidgetType.ConfigSection(data, _routing), _logger);
		}

		if (VolumeWidgetType.IsConfiguration(surface))
		{
			return new TileConfigSession(surface, _source, VolumeWidgetType.ConfigSection, _logger, TileConfigParts.Text | TileConfigParts.Icon);
		}

		if (PlaylistWidgetType.IsConfiguration(surface))
		{
			return new TileConfigSession(surface, _source, PlaylistWidgetType.ConfigSection, _logger);
		}

		var data = UiWidgetSurface.Data(surface);
		var sample = UiWidgetSurface.IsSampleRequested(surface);
		var radius = UiWidgetSafeArea.RadiusOf(surface);

		if (PlayerWidgetType.IsWidget(surface))
		{
			var options = WidgetOptions.Parse(data);
			if (sample)
			{
				var state = new UiState<PlayerViewState>(PlayerWidgetSample.State);
				var clock = new UiState<DateTimeOffset>(PlayerWidgetSample.Clock);
				return new ViewSession(new UiView(surface, PlayerWidgetView.Build(state, clock, options, null, radius)));
			}

			return new PlayerWidgetSession(surface, options, _source, _artwork, _time, _logger);
		}

		if (OutputWidgetType.IsWidget(surface))
		{
			var options = OutputOptions.Parse(data);
			return sample
				? new ViewSession(new UiView(surface,
					TileView.Build(new UiState<TileState>(TileSamples.Output), options.Tile, OutputWidgetSession.Localize, null, radius)))
				: new OutputWidgetSession(surface, options, _source, _routing, _time, _logger, _artwork);
		}

		if (VolumeWidgetType.IsWidget(surface))
		{
			var options = VolumeOptions.Parse(data);
			return sample
				? new ViewSession(new UiView(surface,
					VolumeView.Build(new UiState<VolumeState>(TileSamples.Volume), options, VolumeWidgetSession.Localize, [], radius)))
				: new VolumeWidgetSession(surface, options, _source, _volumes, _time, _logger, _artwork);
		}

		if (PlaylistWidgetType.IsWidget(surface))
		{
			var options = PlaylistOptions.Parse(data);
			return sample
				? new ViewSession(new UiView(surface,
					TileView.Build(new UiState<TileState>(TileSamples.Playlist), options.Tile, PlaylistWidgetSession.Localize, null, radius)))
				: new PlaylistWidgetSession(surface, options, _source, _services, _time, _logger, _artwork);
		}

		return null;
	}
}
