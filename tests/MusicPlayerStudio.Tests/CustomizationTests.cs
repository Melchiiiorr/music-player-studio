using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget;
using MusicPlayerStudio.Widget.Output;
using MusicPlayerStudio.Widget.Playlist;
using MusicPlayerStudio.Widget.Tiles;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class CustomizationTests
{
	[Test]
	public async Task The_user_s_texts_replace_the_automatic_ones_with_the_track_filled_in()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		var routing = new FakeAudioRouting();
		routing.Routes["Spotify.exe"] = "headset";
		var surface = Tiles.Widget(OutputWidgetType.QualifiedId, new { customTitle = "🎧 {output}", customSubtitle = "{track} · {artist}", customPickerTitle = "Où ?" });
		await using var session = new OutputWidgetSession(surface, OutputOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
			source, routing, new ManualTimeProvider(Sessions.Now), Log.Logger);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => Rendered.Shows(host, "🎧 Casque"), "the custom main text");
		Assert.That(session.State.Subtitle.Argument, Is.EqualTo(Sessions.Spotify().Title + " · " + Sessions.Spotify().Artist));

		Tiles.Press(session, host, "face", new FakeUiEventOrigin());
		Assert.That(session.Picker.Title.Argument, Is.EqualTo("Où ?"));
	}

	[Test]
	public async Task Messages_keep_their_own_text()
	{
		var source = new FakeMediaSessionSource();
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, new ManualTimeProvider(Sessions.Now));
		var surface = Tiles.Widget(PlaylistWidgetType.QualifiedId, new { apps = new[] { "Spotify.exe" }, customTitle = "Mine" });
		await using var session = new PlaylistWidgetSession(surface, PlaylistOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
			source, services, new ManualTimeProvider(Sessions.Now), Log.Logger);

		Assert.That(session.State.Title.Key, Is.EqualTo(TileTexts.AppNotRunning), "the app is closed: that is what the tile says");
	}

	[Test]
	public async Task A_picture_file_becomes_the_icon()
	{
		var folder = Directory.CreateTempSubdirectory("mps-icon-").FullName;
		try
		{
			var path = Path.Combine(folder, "my icon.png");
			byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
			await File.WriteAllBytesAsync(path, png);
			var source = new FakeMediaSessionSource();
			source.Set(Sessions.Spotify());
			var time = new ManualTimeProvider(Sessions.Now);
			var publisher = new ArtworkPublisher(Log.Logger, time, source);
			var registry = new FakeUiResourceRegistry();
			publisher.Attach(registry);
			var surface = Tiles.Widget(OutputWidgetType.QualifiedId, new { iconFile = path });
			await using var session = new OutputWidgetSession(surface, OutputOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
				source, new FakeAudioRouting(), time, Log.Logger, publisher);
			var host = UiTestHost.Render(session.View);

			await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Type == "ui.image"), "the picture drawn");
			Assert.That(Nodes.All(host.Root).Any(node => node.Type == "ui.icon" && node.Id.EndsWith(".icon", StringComparison.Ordinal)), Is.False);

			source.Set(Sessions.Browser());
			Assert.That(Nodes.All(host.Root).Any(node => node.Type == "ui.image"), Is.True, "icons are not pruned with covers");
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task Each_output_can_have_its_own_picture_on_the_tile_and_in_the_list()
	{
		var folder = Directory.CreateTempSubdirectory("mps-output-").FullName;
		try
		{
			var path = Path.Combine(folder, "speakers.png");
			await File.WriteAllBytesAsync(path, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 });
			var source = new FakeMediaSessionSource();
			source.Set(Sessions.Spotify());
			var time = new ManualTimeProvider(Sessions.Now);
			var publisher = new ArtworkPublisher(Log.Logger, time, source);
			publisher.Attach(new FakeUiResourceRegistry());
			var data = new Dictionary<string, object> { [OutputOptions.PictureKey("speakers")] = path };
			var surface = Tiles.Widget(OutputWidgetType.QualifiedId, data);
			await using var session = new OutputWidgetSession(surface, OutputOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
				source, new FakeAudioRouting(), time, Log.Logger, publisher);
			var host = UiTestHost.Render(session.View);

			// Spotify follows the default output, the speakers: their picture replaces the icon.
			await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Type == "ui.image"), "the speakers' picture on the tile");

			var origin = new FakeUiEventOrigin();
			Tiles.Press(session, host, "face", origin);
			await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Type == "ui.image" && node.Id.Contains(".ispeakers.", StringComparison.Ordinal)),
				"the speakers' picture in the list");
			Assert.That(Nodes.All(host.Root).Any(node => node.Type == "ui.image" && node.Id.Contains(".iheadset.", StringComparison.Ordinal)), Is.False);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task A_file_that_is_not_a_picture_is_refused()
	{
		var folder = Directory.CreateTempSubdirectory("mps-icon-").FullName;
		try
		{
			var path = Path.Combine(folder, "notes.txt");
			await File.WriteAllTextAsync(path, "hello");
			var source = new FakeMediaSessionSource();
			var publisher = new ArtworkPublisher(Log.Logger, new ManualTimeProvider(), source);
			publisher.Attach(new FakeUiResourceRegistry());

			Assert.That(await publisher.PublishIconAsync(path), Is.Null);
			Assert.That(await publisher.PublishIconAsync(Path.Combine(folder, "missing.png")), Is.Null);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}
}
