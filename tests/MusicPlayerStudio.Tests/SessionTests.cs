using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Testing;
using Microsoft.Extensions.DependencyInjection;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class PlayerWidgetSessionTests
{
	private FakeMediaSessionSource _source = null!;
	private ManualTimeProvider _time = null!;
	private FakeUiResourceRegistry _resources = null!;
	private ArtworkPublisher _artwork = null!;

	[SetUp]
	public void SetUp()
	{
		_source = new FakeMediaSessionSource();
		_time = new ManualTimeProvider(Sessions.Now);
		_resources = new FakeUiResourceRegistry();
		_artwork = new ArtworkPublisher(Log.Logger, _time, _source);
		_artwork.Attach(_resources);
	}

	[Test]
	public async Task The_widget_follows_the_media_apps_live()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { layout = PlayerLayouts.TextOnly });
		var host = UiTestHost.Render(session.View);

		Assert.That(host.ByText("Spooky"), Has.Count.EqualTo(1));

		_source.Set(Sessions.Spotify(title: "Another one", status: MediaPlaybackStatus.Paused));

		Assert.That(host.ByText("Another one"), Has.Count.EqualTo(1));
		Assert.That(host.ByText("Spooky"), Is.Empty);
	}

	[Test]
	public async Task The_buttons_control_the_app_that_is_shown()
	{
		_source.Set(Sessions.Browser(), Sessions.Spotify());
		await using var session = Open(new { layout = PlayerLayouts.TextOnly });
		var host = UiTestHost.Render(session.View);

		host.ById("layout.textOnly.column.controls.playPause").Raise(UiComponentEvents.Press);
		host.ById("layout.textOnly.column.controls.next").Raise(UiComponentEvents.Press);
		host.ById("layout.textOnly.column.controls.previous").Raise(UiComponentEvents.Press);

		Assert.That(_source.Commands, Is.EqualTo(new[]
		{
			("toggle", "Spotify.exe"), ("next", "Spotify.exe"), ("previous", "Spotify.exe")
		}));
	}

	[Test]
	public async Task A_widget_set_to_one_app_ignores_the_others()
	{
		_source.Set(Sessions.Browser(status: MediaPlaybackStatus.Playing));
		await using var session = Open(new { layout = PlayerLayouts.TextOnly, app = "Spotify.exe" });
		var host = UiTestHost.Render(session.View);

		Assert.That(host.ByText("Lo-fi beats"), Is.Empty);
		Assert.That(host.ByType("ui.button"), Is.Empty);

		_source.Set(Sessions.Browser(status: MediaPlaybackStatus.Playing), Sessions.Spotify());

		Assert.That(host.ByText("Spooky"), Has.Count.EqualTo(1));
	}

	[Test]
	public async Task The_cover_is_uploaded_once_and_shown()
	{
		_source.Set(Sessions.Spotify() with { Artwork = Sessions.Cover() });
		await using var session = Open(new { layout = PlayerLayouts.CoverLeft });
		var host = UiTestHost.Render(session.View);
		host.SetBox(4, 2);

		await Wait.UntilAsync(() => host.ByType("ui.button").Any(node => node.Id.EndsWith(".artwork", StringComparison.Ordinal)),
			TimeSpan.FromSeconds(5));

		var name = ArtworkPublisher.ResourceName("Spotify.exe");
		Assert.That(_resources.Resources.Keys, Does.Contain(name));
		var artwork = host.ByType("ui.button").Single(node => node.Id.EndsWith(".artwork", StringComparison.Ordinal));
		Assert.That(artwork.Property("source")?.GetProperty("resourceId").GetString(), Is.Not.Empty);
	}

	[Test]
	public async Task Closing_the_widget_stops_following_the_apps()
	{
		var before = _source.Subscribers;
		var session = Open(new { });
		Assert.That(_source.Subscribers, Is.EqualTo(before + 1));

		await session.DisposeAsync();
		await session.DisposeAsync();

		Assert.That(_source.Subscribers, Is.EqualTo(before));
		Assert.DoesNotThrow(() => _source.Set(Sessions.Spotify()), "a change after closing is ignored");
	}

	[Test]
	public async Task Skipping_in_an_app_that_replaces_its_session_shows_the_next_track_without_a_flash()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { layout = PlayerLayouts.TextOnly, app = "Spotify.exe" });
		var host = UiTestHost.Render(session.View);

		_source.Set();
		Assert.That(host.ByText("Spooky"), Has.Count.EqualTo(1), "the track stays while the app swaps sessions");

		_source.Set(Sessions.Spotify(title: "Next track"));
		Assert.That(host.ByText("Next track"), Has.Count.EqualTo(1));
	}

	[Test]
	public async Task A_closed_app_shows_as_closed_after_the_grace_even_with_no_further_change()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { layout = PlayerLayouts.TextOnly, app = "Spotify.exe" });
		var host = UiTestHost.Render(session.View);

		_source.Set();
		_time.Advance(PlayerStateResolver.LossGrace + TimeSpan.FromSeconds(1));

		await Wait.UntilAsync(() => host.ByText("Spooky").Count == 0, TimeSpan.FromSeconds(5));
		Assert.That(host.ByType("ui.button"), Is.Empty);
	}

	[Test]
	public async Task The_elapsed_time_moves_while_music_plays()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { layout = PlayerLayouts.TextOnly });
		var host = UiTestHost.Render(session.View);
		Assert.That(host.ByText("0:31"), Has.Count.EqualTo(1));

		_time.Advance(TimeSpan.FromSeconds(10));

		await Wait.UntilAsync(() => host.ByText("0:41").Count == 1, TimeSpan.FromSeconds(5));
	}

	private PlayerWidgetSession Open(object data)
	{
		var surface = Surfaces.Widget(data);
		return new PlayerWidgetSession(surface, WidgetOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
			_source, _artwork, _time, Log.Logger);
	}
}

[TestFixture]
public sealed class PlayerConfigSessionTests
{
	[Test]
	public async Task The_app_list_offers_every_open_app_and_follows_new_ones()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		await using var session = new PlayerConfigSession(Surfaces.Configuration(), source);
		var host = UiTestHost.Render(session.View);

		var options = AppOptions(host);
		Assert.That(options, Is.EqualTo(new[] { "Spotify.exe" }));

		source.Set(Sessions.Spotify(), Sessions.Browser());

		Assert.That(AppOptions(host), Is.EqualTo(new[] { "Spotify.exe", "MSEdge" }));
	}

	[Test]
	public async Task A_chosen_app_that_is_closed_stays_in_the_list()
	{
		var source = new FakeMediaSessionSource();
		await using var session = new PlayerConfigSession(Surfaces.Configuration(new { app = "Deezer.exe" }), source);
		var host = UiTestHost.Render(session.View);

		Assert.That(AppOptions(host), Is.EqualTo(new[] { "Deezer.exe" }));
	}

	[Test]
	public async Task Every_setting_is_offered()
	{
		var source = new FakeMediaSessionSource();
		await using var session = new PlayerConfigSession(Surfaces.Configuration(), source);
		var host = UiTestHost.Render(session.View);

		foreach (var key in new[]
		{
			WidgetKeys.Apps, WidgetKeys.FallbackToPlaying, WidgetKeys.Layout, WidgetKeys.Align, WidgetKeys.CoverSize,
			WidgetKeys.CoverRadius, WidgetKeys.TitleSize, WidgetKeys.ArtistSize, WidgetKeys.AlbumSize,
			WidgetKeys.AppNameSize, WidgetKeys.TimeSize, WidgetKeys.ControlsSize, WidgetKeys.TitleLines,
			WidgetKeys.ArtistLines, WidgetKeys.TitleWeight, WidgetKeys.TitleFont, WidgetKeys.TextFont,
			WidgetKeys.AutoShrink, WidgetKeys.ShowTitle, WidgetKeys.ShowArtist, WidgetKeys.ShowAlbum,
			WidgetKeys.ShowAppName, WidgetKeys.ShowTimeline, WidgetKeys.ShowTimes, WidgetKeys.ShowControls,
			WidgetKeys.TitleColor, WidgetKeys.TextColor, WidgetKeys.AccentColor, WidgetKeys.ControlsColor,
			WidgetKeys.BackgroundFromCover, WidgetKeys.DimWhenPaused, WidgetKeys.Flows
		})
		{
			Assert.That(host.FindById(key), Is.Not.Null, $"the editor has an input for '{key}'");
		}
	}

	private static string[] AppOptions(UiTestHost host)
	{
		var input = host.ById(WidgetKeys.Apps);
		return [.. input.Property("options")!.Value.EnumerateArray().Select(option => option.GetProperty("value").GetString()!)];
	}
}

[TestFixture]
public sealed class ArtworkPublisherTests
{
	[Test]
	public async Task A_cover_is_uploaded_once_and_a_new_one_replaces_it_under_the_same_name()
	{
		var (publisher, registry, _) = Create();
		var first = Sessions.Cover("11111111111111111111111111111111");

		var handle = await publisher.PublishAsync("Spotify.exe", first);
		var again = await publisher.PublishAsync("Spotify.exe", first);
		var replaced = await publisher.PublishAsync("Spotify.exe", Sessions.Cover("22222222222222222222222222222222"));

		Assert.That(handle, Is.Not.Null);
		Assert.That(again, Is.SameAs(handle));
		Assert.That(publisher.TryGet("Spotify.exe", first), Is.Null, "the old cover is no longer the current one");
		Assert.That(replaced!.ResourceId, Is.EqualTo(handle!.ResourceId));
		Assert.That(registry.Resources, Has.Count.EqualTo(1));
	}

	[Test]
	public async Task The_covers_of_closed_apps_are_freed()
	{
		var (publisher, registry, source) = Create();
		await publisher.PublishAsync("Spotify.exe", Sessions.Cover("11111111111111111111111111111111"));
		await publisher.PublishAsync("MSEdge", Sessions.Cover("22222222222222222222222222222222"));
		Assert.That(registry.Resources, Has.Count.EqualTo(2));

		source.Set(Sessions.Spotify());

		await Wait.UntilAsync(() => registry.Resources.Count == 1, TimeSpan.FromSeconds(5));
		Assert.That(registry.Resources.Keys.Single(), Is.EqualTo(ArtworkPublisher.ResourceName("Spotify.exe")));
	}

	[Test]
	public async Task Nothing_is_uploaded_before_Macro_Deck_offers_a_registry()
	{
		var source = new FakeMediaSessionSource();
		var publisher = new ArtworkPublisher(Log.Logger, new ManualTimeProvider(), source);

		Assert.That(await publisher.PublishAsync("Spotify.exe", Sessions.Cover()), Is.Null);
	}

	[Test]
	public void Resource_names_are_valid_and_stable()
	{
		var name = ArtworkPublisher.ResourceName("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify#2");

		Assert.That(name, Does.Match("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$"));
		Assert.That(ArtworkPublisher.ResourceName("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify#2"), Is.EqualTo(name));
	}

	private static (ArtworkPublisher, FakeUiResourceRegistry, FakeMediaSessionSource) Create()
	{
		var source = new FakeMediaSessionSource();
		var registry = new FakeUiResourceRegistry();
		var publisher = new ArtworkPublisher(Log.Logger, new ManualTimeProvider(), source);
		publisher.Attach(registry);
		return (publisher, registry, source);
	}
}

/// <summary>The plugin as Macro Deck starts it, through the official test harness.</summary>
[TestFixture]
public sealed class PluginTests
{
	private static PluginTestHarness CreateHarness(FakeMediaSessionSource? source = null)
	{
		return PluginTestHarness.Create(builder =>
		{
			builder.UseMusicPlayerStudio();
			if (source is not null)
			{
				builder.ConfigureServices((_, services) => services.AddSingleton<IMediaSessionSource>(source));
			}
		});
	}

	[Test]
	public async Task The_plugin_starts_and_registers_its_widget_type()
	{
		await using var harness = CreateHarness();
		await harness.InitializeIntegrationsAsync();
		var integration = harness.Services.GetServices<MacroDeck.Sdk.IPluginIntegration>().OfType<PluginIntegration>().Single();

		await ((IWidgetTypeProvider)integration).InitializeAsync(harness.Context.WidgetTypes);

		var types = harness.Context.WidgetTypes.WidgetTypes.Values.ToList();
		Assert.That(types.Select(registered => registered.Id), Is.EquivalentTo(new[]
		{
			PlayerWidgetType.LocalId, MusicPlayerStudio.Widget.Output.OutputWidgetType.LocalId,
			MusicPlayerStudio.Widget.Volume.VolumeWidgetType.LocalId, MusicPlayerStudio.Widget.Playlist.PlaylistWidgetType.LocalId
		}));
		Assert.That(types.All(registered => registered.HasConfiguration), Is.True);
		var type = types.Single(registered => registered.Id == PlayerWidgetType.LocalId);
		Assert.That(type.HasConfiguration, Is.True);
		Assert.That(type.SupportsFlows, Is.True);
		Assert.That(harness.Context.UiResources.Resources.Keys, Does.Contain(SampleCover.ResourceName));
	}

	[Test]
	public async Task Off_Windows_the_widget_explains_that_it_needs_Windows()
	{
		await using var harness = CreateHarness();
		await harness.InitializeIntegrationsAsync();
		var source = harness.Services.GetRequiredService<IMediaSessionSource>();

		Assert.That(source.Status, Is.EqualTo(OperatingSystem.IsWindows() ? source.Status : MediaSourceStatus.Unsupported));
	}

	[Test]
	public async Task It_serves_the_widget_its_sample_and_its_settings_and_nothing_else()
	{
		var source = new FakeMediaSessionSource();
		await using var harness = CreateHarness(source);
		await harness.InitializeIntegrationsAsync();
		var integration = harness.Services.GetServices<MacroDeck.Sdk.IPluginIntegration>().OfType<PluginIntegration>().Single();

		await using var widget = await integration.CreateSessionAsync(Request(Surfaces.Widget()), CancellationToken.None);
		await using var sample = await integration.CreateSessionAsync(Request(Surfaces.Widget(sample: true)), CancellationToken.None);
		await using var settings = await integration.CreateSessionAsync(Request(Surfaces.Configuration()), CancellationToken.None);
		var other = await integration.CreateSessionAsync(Request(new MacroDeck.Ui.Model.Surfaces.UiSurface
		{
			Kind = MacroDeck.Ui.Model.Surfaces.UiSurfaceKinds.Widget,
			SessionMode = MacroDeck.Ui.Model.Surfaces.UiSessionModes.Shared
		}), CancellationToken.None);

		Assert.That(widget, Is.TypeOf<PlayerWidgetSession>());
		Assert.That(sample, Is.TypeOf<ViewSession>());
		Assert.That(settings, Is.TypeOf<PlayerConfigSession>());
		Assert.That(other, Is.Null);
		Assert.That(sample!.BuildTree(), Is.Not.Null);
	}

	private static MacroDeck.Sdk.Ui.UiSessionRequest Request(MacroDeck.Ui.Model.Surfaces.UiSurface surface)
	{
		return new MacroDeck.Sdk.Ui.UiSessionRequest { Surface = surface, UiModelVersion = 1 };
	}
}
