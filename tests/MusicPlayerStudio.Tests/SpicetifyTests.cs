using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MacroDeck.Plugin.Testing;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Spicetify;
using MusicPlayerStudio.Widget.Playlist;
using MusicPlayerStudio.Widget.Volume;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

/// <summary>An extension in memory: answers what it is asked and records what it was told to do.</summary>
internal sealed class FakeSpicetify : ISpicetifyBridge
{
	private bool _connected = true;

	public event EventHandler? Changed;

	public bool IsConnected => _connected;

	public int Volume { get; set; } = 40;

	public List<(string Playlist, string Track)> Added { get; } = [];

	public List<PlaylistInfo> Playlists { get; } = [new("spotify:playlist:chill", "Chill", 12), new("spotify:playlist:run", "Run", null)];

	public TrackRef? Track { get; set; } = new(MusicPlatform.Spotify, "spotify:track:abc", "Spooky");

	public void Disconnect()
	{
		_connected = false;
		Changed?.Invoke(this, EventArgs.Empty);
	}

	public Task<int?> GetVolumeAsync(CancellationToken cancellationToken)
	{
		return Task.FromResult<int?>(Volume);
	}

	public Task SetVolumeAsync(int percent, CancellationToken cancellationToken)
	{
		Volume = percent;
		return Task.CompletedTask;
	}

	public Task<TrackRef?> GetTrackAsync(CancellationToken cancellationToken)
	{
		return Task.FromResult(Track);
	}

	public Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken cancellationToken)
	{
		return Task.FromResult<IReadOnlyList<PlaylistInfo>>(Playlists);
	}

	public Task<bool> ContainsAsync(string playlistUri, string trackUri, CancellationToken cancellationToken)
	{
		return Task.FromResult(Added.Contains((playlistUri, trackUri)));
	}

	public Task AddAsync(string playlistUri, string trackUri, CancellationToken cancellationToken)
	{
		Added.Add((playlistUri, trackUri));
		return Task.CompletedTask;
	}
}

[TestFixture]
public sealed class SpicetifyServicesTests
{
	[Test]
	public async Task A_free_account_gets_volume_and_playlists_through_Spicetify()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, time);
		var bridge = new FakeSpicetify();
		services.UseSpicetify(bridge);

		Assert.That(services.CanControlVolume(MusicPlatform.Spotify), Is.True);
		Assert.That(services.CanAddToPlaylist(MusicPlatform.Spotify), Is.True);
		Assert.That(await services.GetVolumeAsync(MusicPlatform.Spotify, CancellationToken.None), Is.EqualTo(40));
		await services.SetVolumeAsync(MusicPlatform.Spotify, 70, CancellationToken.None);
		Assert.That(bridge.Volume, Is.EqualTo(70));

		var track = await services.CaptureTrackAsync(MusicPlatform.Spotify, "Spooky", "Dusty", CancellationToken.None);
		await services.AddAsync(track, "spotify:playlist:chill", CancellationToken.None);
		Assert.That(bridge.Added.Single(), Is.EqualTo(("spotify:playlist:chill", "spotify:track:abc")));
		Assert.That(http.Requests, Is.Empty, "nothing goes to Spotify's Web API");
	}

	[Test]
	public async Task Spicetify_goes_before_a_Web_API_account_and_hands_over_when_it_leaves()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp()
			.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", System.Net.HttpStatusCode.OK, """{"device":{"volume_percent":15}}""");
		var services = await Tiles.ServicesAsync(http, time, config => Tiles.AddSpotify(config, Sessions.Now));
		var bridge = new FakeSpicetify();
		services.UseSpicetify(bridge);
		var changes = 0;
		services.Changed += (_, _) => changes++;

		Assert.That(await services.GetVolumeAsync(MusicPlatform.Spotify, CancellationToken.None), Is.EqualTo(40));
		bridge.Disconnect();

		Assert.That(changes, Is.EqualTo(1));
		Assert.That(await services.GetVolumeAsync(MusicPlatform.Spotify, CancellationToken.None), Is.EqualTo(15), "the cache was dropped");
	}

	[Test]
	public async Task The_playlist_widget_adds_through_Spicetify()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, time);
		var bridge = new FakeSpicetify();
		services.UseSpicetify(bridge);
		var surface = Tiles.Widget(PlaylistWidgetType.QualifiedId);
		await using var session = new PlaylistWidgetSession(surface, PlaylistOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
			source, services, time, Log.Logger);
		var host = UiTestHost.Render(session.View);
		var origin = new MacroDeck.Plugin.Testing.Fakes.FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		Tiles.Pick(session, host, origin, () => session.Picker, "spotify:playlist:run");

		await Tiles.Until(() => session.State.Title.Key == "playlist.added", "the confirmation");
		Assert.That(bridge.Added.Single(), Is.EqualTo(("spotify:playlist:run", "spotify:track:abc")));
		await Tiles.Until(() => Rendered.Shows(host, "Run"), "the playlist name");
	}

	[Test]
	public async Task The_volume_widget_moves_Spotify_s_own_volume_through_Spicetify()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, time);
		var bridge = new FakeSpicetify();
		services.UseSpicetify(bridge);
		var surface = Tiles.Widget(VolumeWidgetType.QualifiedId);
		await using var session = new VolumeWidgetSession(surface, VolumeOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface)),
			source, new AppVolumes(services, new FakeMixerVolume()), time, Log.Logger);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => session.State.Level is 0.4, "the in-app volume");
		Assert.That(session.State.Source, Is.EqualTo(VolumeSource.App));
		host.ById("layout.horizontal.body.row.slider").Raise(MacroDeck.Ui.Components.UiComponentEvents.Change, 0.9);

		await Tiles.Until(() => bridge.Volume == 90, "the volume set");
	}
}

[TestFixture]
public sealed class SpicetifyBridgeTests
{
	[Test]
	public async Task The_bridge_carries_requests_and_answers()
	{
		var port = FreePort();
		await using var bridge = new SpicetifyBridge(Log.Logger, port);
		bridge.Start();
		var connected = 0;
		bridge.Changed += (_, _) => Interlocked.Increment(ref connected);
		using var client = new ClientWebSocket();
		client.Options.SetRequestHeader("Origin", "https://xpui.app.spotify.com");
		await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/spicetify"), CancellationToken.None);
		await Tiles.Until(() => bridge.IsConnected, "the connection");
		using var stop = new CancellationTokenSource();
		var extension = Task.Run(() => AnswerAsync(client, stop.Token));

		Assert.That(await bridge.GetVolumeAsync(CancellationToken.None), Is.EqualTo(35));
		await bridge.SetVolumeAsync(80, CancellationToken.None);
		var playlists = await bridge.GetPlaylistsAsync(CancellationToken.None);
		Assert.That(playlists.Select(playlist => playlist.Name), Is.EqualTo(new[] { "Chill", "Run" }));
		Assert.That(playlists[0].ItemCount, Is.EqualTo(12));
		Assert.That((await bridge.GetTrackAsync(CancellationToken.None))!.Id, Is.EqualTo("spotify:track:abc"));
		await bridge.AddAsync("spotify:playlist:chill", "spotify:track:abc", CancellationToken.None);
		var refused = Assert.ThrowsAsync<ServiceException>(() => bridge.AddAsync("spotify:playlist:locked", "x", CancellationToken.None));
		Assert.That(refused!.Failure, Is.EqualTo(ServiceFailure.Rejected));

		client.Abort();
		await Tiles.Until(() => !bridge.IsConnected, "the disconnection");
		Assert.That(connected, Is.EqualTo(2), "connected, then gone");
		Assert.ThrowsAsync<ServiceException>(() => bridge.GetVolumeAsync(CancellationToken.None));
		try
		{
			await extension;
		}
		catch (Exception exception) when (exception is OperationCanceledException or WebSocketException)
		{
		}
	}

	[Test]
	public async Task A_web_page_cannot_connect()
	{
		var port = FreePort();
		await using var bridge = new SpicetifyBridge(Log.Logger, port);
		bridge.Start();
		using var client = new ClientWebSocket();
		client.Options.SetRequestHeader("Origin", "https://evil.example");

		Assert.CatchAsync<WebSocketException>(() => client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), CancellationToken.None));
		Assert.That(bridge.IsConnected, Is.False);
	}

	[TestCase(null, true)]
	[TestCase("https://xpui.app.spotify.com", true)]
	[TestCase("https://open.spotify.com", true)]
	[TestCase("https://notspotify.com", false)]
	[TestCase("https://spotify.com.evil.example", false)]
	[TestCase("http://localhost:3000", false)]
	public void Only_Spotify_or_a_local_program_is_let_in(string? origin, bool allowed)
	{
		Assert.That(SpicetifyBridge.OriginAllowed(origin), Is.EqualTo(allowed));
	}

	[Test]
	public void The_handshake_answer_follows_RFC_6455()
	{
		Assert.That(SpicetifyBridge.AcceptFor("dGhlIHNhbXBsZSBub25jZQ=="), Is.EqualTo("s3pPLMBiTxaQ9kYGzzhZRbK+xOo="));
	}

	/// <summary>
	/// The real extension, run by Node against the real bridge with a stand-in for Spotify's client APIs: proves
	/// the script connects, answers and calls the APIs it should.
	/// </summary>
	[Test]
	public async Task The_extension_script_works_against_the_bridge()
	{
		var node = FindNode();
		if (node is null)
		{
			Assert.Ignore("Node is not installed.");
		}

		var port = FreePort();
		await using var bridge = new SpicetifyBridge(Log.Logger, port);
		bridge.Start();
		var folder = Directory.CreateTempSubdirectory("mps-spicetify-").FullName;
		var script = SpicetifyInstaller.Script().Replace("26560", port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
		var harness = """
			const calls = [];
			globalThis.window = globalThis;
			let volume = 0.25;
			globalThis.Spicetify = {
			  Player: {
			    data: { item: { uri: "spotify:track:abc", name: "Spooky" } },
			    getVolume: () => volume,
			    setVolume: v => { volume = v; calls.push("setVolume " + v); },
			    addEventListener: () => {}
			  },
			  Platform: {
			    RootlistAPI: { getContents: async () => ({ items: [
			      { type: "playlist", uri: "spotify:playlist:mine", name: "Mine", canAdd: true, totalLength: 7 },
			      { type: "playlist", uri: "spotify:playlist:theirs", name: "Theirs", canAdd: false },
			      { type: "folder", uri: "spotify:user:x:folder:1", name: "Folder" }
			    ] }) },
			    PlaylistAPI: { getContents: async uri => ({ items: uri === "spotify:playlist:mine" ? [{ uri: "spotify:track:abc" }] : [] }),
			      add: async (playlist, tracks, position) => { calls.push("add " + playlist + " " + tracks.join(",") + " " + JSON.stringify(position)); } }
			  }
			};
			setInterval(() => { if (calls.length) { console.log(calls.shift()); } }, 20);
			""";
		var path = Path.Combine(folder, "run.js");
		await File.WriteAllTextAsync(path, harness + "\n" + script);
		using var process = Process.Start(new ProcessStartInfo(node, $"\"{path}\"")
		{
			RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
		})!;
		var output = new StringBuilder();
		process.OutputDataReceived += (_, line) => { lock (output) { output.AppendLine(line.Data); } };
		process.BeginOutputReadLine();
		try
		{
			await Tiles.Until(() => bridge.IsConnected, "the extension to connect", 15000);

			Assert.That(await bridge.GetVolumeAsync(CancellationToken.None), Is.EqualTo(25));
			await bridge.SetVolumeAsync(60, CancellationToken.None);
			var playlists = await bridge.GetPlaylistsAsync(CancellationToken.None);
			Assert.That(playlists, Is.EqualTo(new[] { new PlaylistInfo("spotify:playlist:mine", "Mine", 7) }));
			var track = await bridge.GetTrackAsync(CancellationToken.None);
			Assert.That(track, Is.EqualTo(new TrackRef(MusicPlatform.Spotify, "spotify:track:abc", "Spooky")));
			Assert.That(await bridge.ContainsAsync("spotify:playlist:mine", "spotify:track:abc", CancellationToken.None), Is.True);
			Assert.That(await bridge.ContainsAsync("spotify:playlist:other", "spotify:track:abc", CancellationToken.None), Is.False);
			await bridge.AddAsync("spotify:playlist:mine", "spotify:track:abc", CancellationToken.None);
			Assert.That(await bridge.GetVolumeAsync(CancellationToken.None), Is.EqualTo(60));

			await Tiles.Until(() => { lock (output) { return output.ToString().Contains("add spotify:playlist:mine", StringComparison.Ordinal); } },
				"the add call");
			lock (output)
			{
				Assert.That(output.ToString(), Does.Contain("setVolume 0.6"));
				Assert.That(output.ToString(), Does.Contain("add spotify:playlist:mine spotify:track:abc {\"after\":\"end\"}"));
			}
		}
		finally
		{
			process.Kill(true);
			Directory.Delete(folder, true);
		}
	}

	private static async Task AnswerAsync(ClientWebSocket client, CancellationToken token)
	{
		var buffer = new byte[64 * 1024];
		while (!token.IsCancellationRequested && client.State == WebSocketState.Open)
		{
			var result = await client.ReceiveAsync(buffer, token);
			if (result.MessageType == WebSocketMessageType.Close)
			{
				return;
			}

			using var message = JsonDocument.Parse(buffer.AsMemory(0, result.Count));
			var id = message.RootElement.GetProperty("id").GetInt64();
			var method = message.RootElement.GetProperty("method").GetString();
			string reply = method switch
			{
				"getVolume" => $$"""{"id":{{id}},"ok":true,"result":0.35}""",
				"setVolume" => $$"""{"id":{{id}},"ok":true,"result":0.8}""",
				"getPlaylists" => "{\"id\":" + id + ""","ok":true,"result":[{"uri":"spotify:playlist:chill","name":"Chill","count":12},{"uri":"spotify:playlist:run","name":"Run","count":null}]}""",
				"getTrack" => "{\"id\":" + id + ""","ok":true,"result":{"uri":"spotify:track:abc","title":"Spooky"}}""",
				"addToPlaylist" when message.RootElement.GetProperty("params").GetProperty("playlist").GetString() == "spotify:playlist:locked"
					=> $$"""{"id":{{id}},"ok":false,"error":"Not allowed"}""",
				_ => $$"""{"id":{{id}},"ok":true,"result":true}"""
			};
			await client.SendAsync(Encoding.UTF8.GetBytes(reply), WebSocketMessageType.Text, true, token);
		}
	}

	private static int FreePort()
	{
		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var port = ((IPEndPoint)listener.LocalEndpoint).Port;
		listener.Stop();
		return port;
	}

	private static string? FindNode()
	{
		foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator).Append("/opt/node22/bin"))
		{
			var candidate = Path.Combine(folder, "node");
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}

		return null;
	}
}

[TestFixture]
public sealed class SpicetifyInstallerTests
{
	[TestCase("extensions = a.js|music-player-studio.js|b.js", true)]
	[TestCase("extensions            = music-player-studio.js", true)]
	[TestCase("extensions = a.js", false)]
	[TestCase("extensions_backup = music-player-studio.js", false)]
	public void The_list_is_read_from_Spicetify_s_config(string line, bool listed)
	{
		Assert.That(SpicetifyInstaller.Lists("[AdditionalOptions]\r\n" + line + "\r\ncustom_apps = \r\n", SpicetifyInstaller.FileName), Is.EqualTo(listed));
	}

	[Test]
	public async Task Without_Spicetify_nothing_is_written()
	{
		var folder = Path.Combine(Path.GetTempPath(), "mps-missing-" + Guid.NewGuid().ToString("N"));

		var outcome = await new SpicetifyInstaller(Log.Logger, folder, null).InstallAsync(CancellationToken.None);

		Assert.That(outcome, Is.EqualTo(SpicetifyInstallOutcome.SpicetifyMissing));
		Assert.That(Directory.Exists(folder), Is.False);
	}

	[Test]
	public async Task The_extension_is_copied_listed_and_applied()
	{
		if (OperatingSystem.IsWindows())
		{
			Assert.Ignore("The stand-in spicetify is a shell script.");
		}

		var folder = Directory.CreateTempSubdirectory("mps-spicetify-config-").FullName;
		try
		{
			await File.WriteAllTextAsync(Path.Combine(folder, "config-xpui.ini"), "[AdditionalOptions]\nextensions = other.js\n");
			var log = Path.Combine(folder, "calls.log");
			var executable = Path.Combine(folder, "spicetify");
			await File.WriteAllTextAsync(executable, $"#!/bin/sh\necho \"$@\" >> \"{log}\"\nexit 0\n");
			File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

			var outcome = await new SpicetifyInstaller(Log.Logger, folder, executable).InstallAsync(CancellationToken.None);

			Assert.That(outcome, Is.EqualTo(SpicetifyInstallOutcome.Applied));
			Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, "Extensions", SpicetifyInstaller.FileName)),
				Is.EqualTo(SpicetifyInstaller.Script()));
			Assert.That((await File.ReadAllLinesAsync(log)).ToList(),
				Is.EqualTo(new[] { "config extensions " + SpicetifyInstaller.FileName, "apply" }));
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task Without_the_spicetify_command_the_file_is_still_copied()
	{
		var folder = Directory.CreateTempSubdirectory("mps-spicetify-config-").FullName;
		try
		{
			var outcome = await new SpicetifyInstaller(Log.Logger, folder, null).InstallAsync(CancellationToken.None);

			Assert.That(outcome, Is.EqualTo(SpicetifyInstallOutcome.CopiedOnly));
			Assert.That(File.Exists(Path.Combine(folder, "Extensions", SpicetifyInstaller.FileName)), Is.True);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task The_flow_installs_then_waits_for_the_extension()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, time);
		var bridge = new FakeSpicetify();
		var installs = 0;
		var flow = new AccountsConfigFlow(services, time, Log.Logger, (_, _) => Task.CompletedTask, _ =>
		{
			installs++;
			services.UseSpicetify(bridge);
			return Task.FromResult(SpicetifyInstallOutcome.Applied);
		});

		var service = await flow.SubmitAsync(AccountsConfigFlow.ServiceStep,
			new Dictionary<string, object?> { [AccountKeys.Service] = AccountServices.Spicetify }, new NoContext(), CancellationToken.None);
		var done = await flow.SubmitAsync(AccountsConfigFlow.SpicetifyStep,
			new Dictionary<string, object?> { [AccountsConfigFlow.SpicetifyInstallKey] = true }, new NoContext(), CancellationToken.None);

		Assert.That(service.NextStep!.StepId, Is.EqualTo(AccountsConfigFlow.SpicetifyStep));
		Assert.That(installs, Is.EqualTo(1));
		Assert.That(done.Kind, Is.EqualTo(MacroDeck.Sdk.ConfigFlow.ConfigFlowResultKind.Complete));
		Assert.That(done.Values![AccountKeys.Service].Value, Is.EqualTo(AccountServices.Spicetify));
	}

	[Test]
	public async Task Without_a_connection_the_flow_says_what_is_left_to_do()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, time);
		var flow = new AccountsConfigFlow(services, time, Log.Logger, (delay, _) =>
		{
			time.Advance(delay);
			return Task.CompletedTask;
		}, _ => Task.FromResult(SpicetifyInstallOutcome.CopiedOnly));

		var result = await flow.SubmitAsync(AccountsConfigFlow.SpicetifyStep,
			new Dictionary<string, object?> { [AccountsConfigFlow.SpicetifyInstallKey] = true }, new NoContext(), CancellationToken.None);
		var again = await flow.SubmitAsync(AccountsConfigFlow.SpicetifyStep,
			new Dictionary<string, object?> { [AccountsConfigFlow.SpicetifyInstallKey] = false }, new NoContext(), CancellationToken.None);

		Assert.That(Rendered.Resolve(result.ErrorMessage), Does.Contain("Run the two commands"));
		Assert.That(Rendered.Resolve(again.ErrorMessage), Does.Contain("has not connected yet"));
	}

	private sealed class NoContext : MacroDeck.Sdk.ConfigFlow.IConfigFlowContext
	{
		public MacroDeck.Sdk.ConfigFlow.IOAuthSession OAuth => throw new NotSupportedException();
	}
}
