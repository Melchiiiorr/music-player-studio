using System.Text.Json;
using Json.Schema;
using MacroDeck.Plugin.Testing;
using MacroDeck.Sdk.ConfigFlow;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Variables;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Testing;
using Microsoft.Extensions.DependencyInjection;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Variables;
using MusicPlayerStudio.Widget;
using MusicPlayerStudio.Widget.Output;
using MusicPlayerStudio.Widget.Playlist;
using MusicPlayerStudio.Widget.Tiles;
using MusicPlayerStudio.Widget.Volume;
using NUnit.Framework;

namespace MusicPlayerStudio.Tests;

/// <summary>The new widgets as Macro Deck reaches them: through the integration, with their schemas and dialogs.</summary>
[TestFixture]
public sealed class PluginWidgetsTests
{
	private static readonly string[] _types = [OutputWidgetType.QualifiedId, VolumeWidgetType.QualifiedId, PlaylistWidgetType.QualifiedId];

	[Test]
	public async Task Every_widget_type_serves_its_widget_sample_and_settings()
	{
		var (harness, integration) = await StartAsync();
		await using var _ = harness;

		foreach (var type in _types)
		{
			await using var widget = await integration.CreateSessionAsync(Request(Tiles.Widget(type)), CancellationToken.None);
			await using var sample = await integration.CreateSessionAsync(Request(Tiles.Widget(type, sample: true)), CancellationToken.None);
			await using var settings = await integration.CreateSessionAsync(Request(Tiles.Configuration(type)), CancellationToken.None);

			Assert.That(widget, Is.InstanceOf<LiveSession>(), type);
			Assert.That(sample, Is.TypeOf<ViewSession>(), type);
			Assert.That(settings, Is.TypeOf<TileConfigSession>(), type);
			Assert.That(sample!.BuildTree(), Is.Not.Null);
			Assert.That(settings!.BuildTree(), Is.Not.Null);
		}
	}

	[Test]
	public async Task No_dialog_is_served_any_more()
	{
		var (harness, integration) = await StartAsync();
		await using var _ = harness;

		Assert.That(integration.Surfaces.Select(surface => surface.Kind), Does.Not.Contain(UiSurfaceKinds.Dialog));
		Assert.That(await integration.CreateSessionAsync(Request(Tiles.Dialog("output-picker")), CancellationToken.None), Is.Null);
	}

	[Test]
	public async Task The_integration_offers_the_volume_variable_and_an_optional_accounts_flow()
	{
		var (harness, integration) = await StartAsync();
		await using var _ = harness;

		var variables = ((IVariableProvider)integration).Variables;
		var flows = (IConfigFlowProvider)integration;

		Assert.That(variables.Single().ResolvedId, Is.EqualTo(VolumeVariable.Id));
		Assert.That(flows.RequiresConfiguration, Is.False);
		Assert.That(flows.CreateConfigFlow(), Is.Not.Null);
		Assert.That((await ((IVariableProvider)integration).ReadAsync("nope")).Value, Is.Null);
	}

	[Test]
	public void Every_default_configuration_passes_its_schema()
	{
		foreach (var descriptor in PluginIntegration.WidgetTypes)
		{
			var schema = JsonSchema.FromText(descriptor.DataSchema!);
			using var data = JsonDocument.Parse(descriptor.DefaultData!);
			Assert.That(schema.Evaluate(data.RootElement).IsValid, Is.True, descriptor.Id);
		}
	}

	[Test]
	public void A_customized_tile_configuration_passes_and_a_wrong_type_does_not()
	{
		var schema = JsonSchema.FromText(OutputWidgetType.Descriptor.DataSchema!);
		using var good = JsonDocument.Parse("""
			{"apps":["Spotify.exe"],"outputMode":"cycle","cycleOutputs":["a","b"],"titleSize":150,"accentColorOverride":"#ff0000",
			 "backgroundColor":"#000000","border":{"style":"solid"},"future":true}
			""");
		using var bad = JsonDocument.Parse("""{"cycleOutputs":"a"}""");

		Assert.That(schema.Evaluate(good.RootElement).IsValid, Is.True);
		Assert.That(schema.Evaluate(bad.RootElement).IsValid, Is.False);
	}

	[Test]
	public async Task The_tile_settings_list_the_apps_and_what_each_widget_adds()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		var routing = new FakeAudioRouting();
		await using var output = new TileConfigSession(Tiles.Configuration(OutputWidgetType.QualifiedId, new { outputMode = "cycle" }),
			source, data => OutputWidgetType.ConfigSection(data, routing), Serilog.Log.Logger);
		await using var volume = new TileConfigSession(Tiles.Configuration(VolumeWidgetType.QualifiedId), source,
			VolumeWidgetType.ConfigSection, Serilog.Log.Logger);
		var outputHost = UiTestHost.Render(output.View);
		var volumeHost = UiTestHost.Render(volume.View);

		Assert.That(outputHost.FindById(WidgetKeys.Apps), Is.Not.Null, outputHost.Describe());
		Assert.That(outputHost.FindById(TileKeys.CycleOutputs), Is.Not.Null);
		Assert.That(volumeHost.FindById(TileKeys.Orientation), Is.Not.Null);
		Assert.That(volumeHost.FindById(TileKeys.Step), Is.Not.Null);
		Assert.That(volumeHost.FindById(TileKeys.SpotifyVolume), Is.Not.Null);
		Assert.That(volumeHost.FindById(TileKeys.YouTubeVolume), Is.Not.Null);
	}

	[Test]
	public void The_samples_render_in_every_size()
	{
		foreach (var (width, height) in new[] { (1.0, 1.0), (2.0, 1.0), (1.0, 2.0), (2.0, 2.0), (4.0, 2.0) })
		{
			var tile = UiTestHost.Render(TileView.Build(new MacroDeck.Ui.Runtime.UiState<TileState>(TileSamples.Output),
				TileOptions.Default, OutputWidgetSession.Localize, null));
			tile.SetBox(width, height);
			var volume = UiTestHost.Render(VolumeView.Build(new MacroDeck.Ui.Runtime.UiState<VolumeState>(TileSamples.Volume),
				new VolumeOptions(), VolumeWidgetSession.Localize, []));
			volume.SetBox(width, height);

			Assert.That(Rendered.Shows(tile, "Casque"), Is.True);
			Assert.That(volume.ByType("ui.slider"), Is.Not.Empty, $"{width}x{height}");
		}
	}

	[TestCase(100, 100, 100)]
	[TestCase(300, 300, 300)]
	public void Big_text_shrinks_the_tile_instead_of_overflowing(double title, double subtitle, double icon)
	{
		var options = TileOptions.Default with { TitleSize = title, SubtitleSize = subtitle, IconSize = icon };

		var square = TileView.Fit(options, square: true, large: false);
		var wide = TileView.Fit(options, square: false, large: false);

		Assert.That(square, Is.InRange(0.3, 1.0));
		Assert.That(wide, Is.InRange(0.3, 1.0));
		if (title >= 300)
		{
			Assert.That(square, Is.LessThan(1.0));
		}
	}

	private static async Task<(PluginTestHarness Harness, PluginIntegration Integration)> StartAsync()
	{
		var source = new FakeMediaSessionSource();
		var harness = PluginTestHarness.Create(builder =>
		{
			builder.UseMusicPlayerStudio();
			builder.ConfigureServices((_, services) =>
			{
				services.AddSingleton<IMediaSessionSource>(source);
				services.AddSingleton<IAudioRouting>(new FakeAudioRouting());
				services.AddSingleton<IMixerVolume>(new FakeMixerVolume());
				services.AddSingleton<MusicPlayerStudio.Accounts.ISpicetifyBridge>(new FakeSpicetify());
			});
		});
		await harness.InitializeIntegrationsAsync();
		var integration = harness.Services.GetServices<MacroDeck.Sdk.IPluginIntegration>().OfType<PluginIntegration>().Single();
		return (harness, integration);
	}

	private static UiSessionRequest Request(UiSurface surface)
	{
		return new UiSessionRequest { Surface = surface, UiModelVersion = 1 };
	}
}

/// <summary>
/// The client binds a press only on stacks, modifiers, layers, transforms and buttons. A tree whose tile-level
/// press lands on any other node (a ui.responsive, say) claims the tile's press and then never answers it.
/// </summary>
[TestFixture]
public sealed class PressTargetTests
{
	private static readonly string[] _pressable = ["ui.stack", "ui.modifier", "ui.layer", "ui.transform", "ui.button"];

	[Test]
	public void The_tiles_take_their_press_on_a_node_the_client_binds()
	{
		foreach (var tree in new[]
		{
			TileView.Build(new MacroDeck.Ui.Runtime.UiState<TileState>(TileSamples.Output), TileOptions.Default, OutputWidgetSession.Localize, () => { }),
			TileView.Build(new MacroDeck.Ui.Runtime.UiState<TileState>(TileSamples.Playlist), TileOptions.Default, PlaylistWidgetSession.Localize, () => { })
		})
		{
			var root = UiTestHost.Render(tree).Root;

			Assert.That(DeclaresPress(root), Is.False, "the responsive root must not claim the press");
			Assert.That(root.Type, Is.EqualTo("ui.responsive"));
			foreach (var layout in root.Children)
			{
				var claimed = Claim(layout);
				Assert.That(claimed, Is.Not.Null, layout.Id);
				Assert.That(_pressable, Does.Contain(claimed!.Type), claimed.Id);
			}
		}
	}

	private static bool DeclaresPress(UiTestNode node)
	{
		return node.Property("events") is { ValueKind: JsonValueKind.Array } events
			&& events.EnumerateArray().Any(name => name.GetString() == "press");
	}

	/// <summary>The client's tile-level walk: the first node declaring press, depth first.</summary>
	private static UiTestNode? Claim(UiTestNode node)
	{
		if (DeclaresPress(node))
		{
			return node;
		}

		foreach (var child in node.Children)
		{
			if (Claim(child) is { } found)
			{
				return found;
			}
		}

		return null;
	}
}
