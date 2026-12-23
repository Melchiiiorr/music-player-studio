using System.Text.Json;
using MacroDeck.Ui.Model.Events;
using MacroDeck.Ui.Components;
using MacroDeck.Ui;
using MacroDeck.Ui.Config;
using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Widget.Output;
using MusicPlayerStudio.Widget.Tiles;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class OutputWidgetTests
{
	private FakeMediaSessionSource _source = null!;
	private FakeAudioRouting _routing = null!;
	private ManualTimeProvider _time = null!;

	[SetUp]
	public void SetUp()
	{
		_source = new FakeMediaSessionSource();
		_routing = new FakeAudioRouting();
		_time = new ManualTimeProvider(Sessions.Now);
	}

	[Test]
	public async Task It_shows_where_the_followed_app_plays()
	{
		_source.Set(Sessions.Spotify());
		_routing.Routes["Spotify.exe"] = "headset";
		await using var session = Open(new { apps = new[] { "Spotify.exe" } });
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => Rendered.Shows(host, "Casque"), "the output name");
		Assert.That(Rendered.Shows(host, "Spotify"), Is.True, string.Join(" | ", Rendered.Texts(host)));
		Assert.That(session.State.Icon, Is.EqualTo(MacroDeck.Ui.Components.UiIcons.DeviceHeadphones));
	}

	[Test]
	public async Task An_app_on_the_default_names_the_default_output()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open();
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => Rendered.Shows(host, "Default · Spotify"), "the default output");
		Assert.That(Rendered.Shows(host, "Haut-parleurs"), Is.True);
		Assert.That(Rendered.Shows(host, "(Realtek)"), Is.False, "the adapter is left out");
	}

	[Test]
	public async Task Without_the_app_it_says_so_and_a_press_does_nothing()
	{
		await using var session = Open(new { apps = new[] { "Spotify.exe" } });
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Assert.That(Rendered.Shows(host, "Spotify is not open"), Is.True, string.Join(" | ", Rendered.Texts(host)));
		Tiles.Press(session, host, "face", origin);

		Assert.That(origin.OpenedModals, Is.Empty);
		Assert.That(_routing.Moves, Is.Empty);
	}

	[Test]
	public async Task Without_per_app_outputs_it_explains_why()
	{
		_routing.Status = AudioRoutingStatus.Unsupported;
		_source.Set(Sessions.Spotify());
		await using var session = Open();
		var host = UiTestHost.Render(session.View);

		Assert.That(Rendered.Shows(host, "Audio output unavailable"), Is.True, string.Join(" | ", Rendered.Texts(host)));
	}

	[Test]
	public async Task A_press_lists_the_outputs_in_the_tile_and_moves_only_that_app()
	{
		_source.Set(Sessions.Browser(status: MediaPlaybackStatus.Paused), Sessions.Spotify());
		await using var session = Open(new { apps = new[] { "Spotify.exe" } });
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => session.Picker.Items.Count == 4, "the outputs in the tile");

		Assert.That(origin.OpenedModals, Is.Empty, "nothing pops up");
		Assert.That(session.Picker.Items.Select(item => item.Id), Is.EqualTo(new[] { "default", "speakers", "headset", "tv" }));
		Assert.That(session.Picker.Items[0].Current, Is.True, "Spotify follows the default");
		await Tiles.Until(() => Rendered.Shows(host, "LG TV"), "the rows drawn");
		Nodes.Press(session, host, Nodes.Pressable(host, ".itv"), origin);

		await Tiles.Until(() => _routing.Moves.Count == 1, "the move");
		Assert.That(_routing.Moves.Single(), Is.EqualTo(("Spotify.exe", (string?)"tv")));
		Assert.That(session.Picker.Open, Is.False);
		await Tiles.Until(() => Rendered.Shows(host, "LG TV") && !Rendered.Shows(host, "Output ·"), "the tile back with the new output");
	}

	[Test]
	public async Task Picking_the_system_default_sends_the_app_back_to_it()
	{
		_source.Set(Sessions.Spotify());
		_routing.Routes["Spotify.exe"] = "headset";
		await using var session = Open();
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => session.Picker.Items.Count == 4, "the outputs");
		Assert.That(session.Picker.Items.Single(item => item.Current).Id, Is.EqualTo("headset"));
		await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Id.EndsWith(".idefault", StringComparison.Ordinal)), "the rows drawn");
		Nodes.Press(session, host, Nodes.Pressable(host, ".idefault"), origin);
		await Tiles.Until(() => _routing.Moves.Count == 1, "the move");

		Assert.That(_routing.Moves.Single().OutputId, Is.Null);
	}

	[Test]
	public async Task Closing_the_list_changes_nothing_and_it_closes_by_itself_too()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open();
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => session.Picker.Items.Count > 0 && Nodes.All(host.Root).Any(node => node.Id.EndsWith(".close", StringComparison.Ordinal)), "the list");
		Nodes.Press(session, host, Nodes.Pressable(host, ".close"), origin);
		Assert.That(session.Picker.Open, Is.False);
		await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Id.EndsWith(".square", StringComparison.Ordinal)), "the closing animation");

		Tiles.Press(session, host, "face", origin);
		Assert.That(session.Picker.Open, Is.True);
		_time.Advance(PickerControl.IdleClose);
		await Tiles.Until(() => !session.Picker.Open, "the list to close when left alone");
		Assert.That(_routing.Moves, Is.Empty);
	}

	[Test]
	public async Task The_list_stays_open_while_a_finger_is_on_it_and_closes_after_it_lifts()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { pickerTimeout = 5 });
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Id.EndsWith(".itv", StringComparison.Ordinal)), "the rows");
		var row = Nodes.Pressable(host, ".itv");

		session.Dispatch(new UiEvent { NodeId = row.Id, Name = "press-start", Revision = host.Revision }, origin);
		_time.Advance(TimeSpan.FromSeconds(30));
		Assert.That(session.Picker.Open, Is.True, "a finger scrolling the list keeps it open");

		session.Dispatch(new UiEvent { NodeId = row.Id, Name = "press-end", Revision = host.Revision }, origin);
		_time.Advance(TimeSpan.FromSeconds(4));
		Assert.That(session.Picker.Open, Is.True);
		_time.Advance(TimeSpan.FromSeconds(1));
		await Tiles.Until(() => !session.Picker.Open, "the list to close 5 s after the finger lifted");
		Assert.That(_routing.Moves, Is.Empty);
	}

	[Test]
	public async Task The_list_can_drop_its_header_and_close_after_a_chosen_time()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { pickerTitle = false, pickerArrows = false, pickerClose = false, pickerTimeout = 5 });
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => session.Picker.Items.Count == 4 && Rendered.Shows(host, "LG TV"), "the rows");

		var ids = Nodes.All(host.Root).Select(node => node.Id).ToList();
		Assert.That(ids.Any(id => id.EndsWith(".header", StringComparison.Ordinal)), Is.False, "no header row at all");
		Assert.That(ids.Any(id => id.EndsWith(".close", StringComparison.Ordinal) || id.EndsWith(".up", StringComparison.Ordinal)), Is.False);
		Assert.That(Rendered.Shows(host, "Output ·"), Is.False);

		_time.Advance(TimeSpan.FromSeconds(5));
		await Tiles.Until(() => !session.Picker.Open, "the list to close after 5 s");
	}

	[Test]
	public async Task In_cycle_mode_a_press_moves_to_the_next_chosen_output()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open(new { outputMode = OutputModes.Cycle, cycleOutputs = new[] { "speakers", "headset" } });
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();
		await Tiles.Until(() => Rendered.Shows(host, "Default · Spotify"), "the first read");

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => _routing.Moves.Count == 1, "the first move");
		await Tiles.Until(() => Rendered.Shows(host, "Casque"), "the headset");
		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => _routing.Moves.Count == 2, "the second move");

		Assert.That(origin.OpenedModals, Is.Empty);
		// Back to the speakers, which are the default: the app follows the default again.
		Assert.That(_routing.Moves, Is.EqualTo(new[] { ("Spotify.exe", (string?)"headset"), ("Spotify.exe", (string?)null) }));
	}

	[Test]
	public async Task A_physical_deck_button_moves_to_the_next_output_instead_of_opening_a_list()
	{
		_source.Set(Sessions.Spotify());
		await using var session = Open();
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin(clientId: null);
		await Tiles.Until(() => Rendered.Shows(host, "Default · Spotify"), "the first read");

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => _routing.Moves.Count == 1, "the move");

		Assert.That(origin.OpenedModals, Is.Empty);
		Assert.That(_routing.Moves.Single().OutputId, Is.EqualTo("headset"));
	}

	[Test]
	public async Task A_failed_move_is_reported_on_the_device_that_pressed()
	{
		_source.Set(Sessions.Spotify());
		_routing.SetResult = false;
		await using var session = Open(new { outputMode = OutputModes.Cycle });
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => origin.ReportedFailures.Count == 1, "the failure");

		Assert.That(session.State.Busy, Is.False);
	}

	[TestCase(null, "headset")]
	[TestCase("speakers", "headset")]
	[TestCase("headset", "tv")]
	[TestCase("tv", "speakers")]
	public void Cycling_through_all_outputs_wraps_around(string? current, string expected)
	{
		Assert.That(OutputWidgetSession.NextInCycle(_routing.Outputs, [], current), Is.EqualTo(expected));
	}

	[Test]
	public void Cycling_skips_chosen_outputs_that_are_unplugged()
	{
		Assert.That(OutputWidgetSession.NextInCycle(_routing.Outputs, ["gone", "tv", "speakers"], "tv"), Is.EqualTo("speakers"));
		Assert.That(OutputWidgetSession.NextInCycle([], ["tv"], null), Is.Null);
	}

	[Test]
	public void Two_outputs_with_the_same_name_keep_their_adapter()
	{
		AudioOutput[] outputs = [new("a", "Speakers (Realtek)", true), new("b", "Speakers (USB DAC)", false), new("c", "Casque (Arctis 7)", false)];

		Assert.That(OutputWidgetSession.ShortName(outputs[0], outputs), Is.EqualTo("Speakers (Realtek)"));
		Assert.That(OutputWidgetSession.ShortName(outputs[2], outputs), Is.EqualTo("Casque"));
	}

	[TestCase("Casque (Arctis 7)", true)]
	[TestCase("Headphones (WH-1000XM4)", true)]
	[TestCase("Haut-parleurs (Realtek)", false)]
	public void Headsets_get_the_headphones_icon(string name, bool headset)
	{
		Assert.That(OutputWidgetSession.IsHeadset(name), Is.EqualTo(headset));
	}

	[Test]
	public void The_list_marks_the_current_output_and_offers_the_default()
	{
		var items = OutputWidgetSession.Choices(new RouteReading("x", new AppRoute("headset", true), _routing.Outputs));

		Assert.That(items.Skip(1).Select(item => item.Name.Argument), Is.EqualTo(new[] { "Haut-parleurs", "Casque", "LG TV" }));
		Assert.That(items.Single(item => item.Current).Id, Is.EqualTo("headset"));
	}

	[Test]
	public void An_app_without_sound_marks_nothing_current()
	{
		var items = OutputWidgetSession.Choices(new RouteReading("x", new AppRoute(null, false), _routing.Outputs));

		Assert.That(items, Has.Count.EqualTo(4));
		Assert.That(items.Any(item => item.Current), Is.False);
	}

	[Test]
	public void Each_output_can_get_its_own_icon()
	{
		var data = new Dictionary<string, object>
		{
			[OutputOptions.IconKey("tv")] = UiIcons.Star,
			[OutputOptions.IconKey("headset")] = "not-an-icon"
		};
		var options = OutputOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(Tiles.Widget(OutputWidgetType.QualifiedId, data)));
		var items = OutputWidgetSession.Choices(new RouteReading("x", new AppRoute("tv", true), _routing.Outputs), options);

		Assert.That(items.Single(item => item.Id == "tv").Icon, Is.EqualTo(UiIcons.Star));
		Assert.That(items.Single(item => item.Id == "headset").Icon, Is.EqualTo(UiIcons.DeviceHeadphones), "unknown icons fall back");
		Assert.That(items.Single(item => item.Id == "speakers").Icon, Is.EqualTo(UiIcons.DeviceSpeaker));
	}

	[Test]
	public void The_settings_offer_an_icon_for_every_output()
	{
		var section = OutputWidgetType.ConfigSection(default, _routing);
		var keys = section.OfType<UiChoiceInput>().Select(input => input.Key).ToList();

		foreach (var output in _routing.Outputs)
		{
			Assert.That(keys, Does.Contain(OutputOptions.IconKey(output.Id)));
		}
	}

	private OutputWidgetSession Open(object? data = null)
	{
		var surface = Tiles.Widget(OutputWidgetType.QualifiedId, data);
		var options = OutputOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface));
		return new OutputWidgetSession(surface, options, _source, _routing, _time, Log.Logger);
	}
}
