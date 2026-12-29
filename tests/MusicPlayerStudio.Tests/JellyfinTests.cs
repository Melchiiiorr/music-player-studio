using System.Net;
using System.Text.Json;
using MacroDeck.Plugin.Testing;
using MacroDeck.Sdk.ConfigFlow;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Widget;
using MusicPlayerStudio.Widget.Volume;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class JellyfinTests
{
	private const string Server = "http://nas:8096";
	private const string User = "0123456789abcdef0123456789abcdef";

	private FakeHttp _http = null!;
	private ManualTimeProvider _time = null!;
	private string _sessions = "[]";

	[SetUp]
	public void SetUp()
	{
		_sessions = "[]";
		_time = new ManualTimeProvider(Sessions.Now);
		_http = new FakeHttp()
			.On(HttpMethod.Get, Server + "/Sessions", (_, _) => FakeHttp.Json(HttpStatusCode.OK, _sessions))
			.On(HttpMethod.Post, Server + "/Sessions/", HttpStatusCode.NoContent)
			.On(HttpMethod.Post, Server + "/Playlists/", HttpStatusCode.NoContent)
			.On(HttpMethod.Get, Server + "/Items", HttpStatusCode.OK,
				"""{"Items":[{"Id":"p1","Name":"Chill","MediaType":"Audio","ChildCount":12},{"Id":"p2","Name":"Films","MediaType":"Video"},{"Id":"p3","Name":"New","MediaType":"Unknown"}]}""");
	}

	[TearDown]
	public void TearDown()
	{
		_http.Dispose();
	}

	private static string Session(string id, string title, int volume = 40, string client = "Jellyfin Desktop",
		string user = "01234567-89ab-cdef-0123-456789abcdef", string device = "PC")
	{
		return $$$"""{"Id":"{{{id}}}","UserId":"{{{user}}}","Client":"{{{client}}}","DeviceName":"{{{device}}}","PlayState":{"VolumeLevel":{{{volume}}}},"NowPlayingItem":{"Id":"item-{{{title}}}","Name":"{{{title}}}"}}""";
	}

	private static string Playing(string title, double seconds, double length = 200, bool paused = false)
	{
		return $$$"""[{"Id":"mine","UserId":"{{{User}}}","Client":"Jellyfin Desktop","PlayState":{"PositionTicks":{{{(long)(seconds * 1e7)}}},"IsPaused":{{{(paused ? "true" : "false")}}}},"NowPlayingItem":{"Id":"i","Name":"{{{title}}}","RunTimeTicks":{{{(long)(length * 1e7)}}}}}]""";
	}

	private static MediaSessionSnapshot Desktop(string title, MediaPlaybackStatus status = MediaPlaybackStatus.Playing)
	{
		return Sessions.Spotify(title: title) with
		{
			Key = "Jellyfin Desktop.exe", AppId = "Jellyfin Desktop.exe", AppName = "Jellyfin", Status = status, Position = null, Duration = null
		};
	}

	private double Shown(JellyfinTimeline timeline)
	{
		var session = timeline.Sessions.Single();
		return (session.Position!.Value + (session.IsPlaying ? _time.GetUtcNow() - session.PositionUpdatedAt : TimeSpan.Zero)).TotalSeconds;
	}

	/// <summary>Lets the timers run without moving the clock by more than <paramref name="seconds" />.</summary>
	private async Task Pass(double seconds)
	{
		for (var left = seconds; left > 0; left -= 0.1)
		{
			_time.Advance(TimeSpan.FromSeconds(0.1));
			await Task.Delay(3);
		}
	}

	[Test]
	public async Task The_position_comes_from_the_server_and_follows_pauses_seeks_and_tracks()
	{
		_sessions = Playing("One", 30);
		var source = new FakeMediaSessionSource();
		source.Set(Desktop("One"));
		using var timeline = new JellyfinTimeline(source, await ServicesAsync(), _time, Log.Logger);
		await Pass(1);
		Assert.That(_http.Seen(HttpMethod.Get, "/Sessions"), Is.Empty, "nothing is asked while no widget is shown");

		timeline.Changed += (_, _) => { };
		await Tiles.Until(() => { _time.Advance(TimeSpan.FromMilliseconds(1)); return timeline.Sessions.Single().Duration is not null; }, "the position");
		Assert.That(timeline.Sessions.Single().Duration, Is.EqualTo(TimeSpan.FromSeconds(200)));
		Assert.That(Shown(timeline), Is.EqualTo(30).Within(0.5));

		// Paused: stands still at once, before the server knows.
		_time.Advance(TimeSpan.FromSeconds(2));
		source.Set(Desktop("One", MediaPlaybackStatus.Paused));
		Assert.That(Shown(timeline), Is.EqualTo(32).Within(0.6));
		_sessions = Playing("One", 32, paused: true);
		await Pass(5);
		Assert.That(Shown(timeline), Is.EqualTo(32).Within(0.6));

		// Resumed, then moved in the app.
		source.Set(Desktop("One"));
		_sessions = Playing("One", 150);
		await Pass(4);
		Assert.That(Shown(timeline), Is.GreaterThan(149));

		// Next track: from zero at once, with its own length as soon as the server knows it.
		source.Set(Desktop("Two"));
		Assert.That(Shown(timeline), Is.EqualTo(0).Within(0.1));
		await Pass(0.5);
		_sessions = Playing("Two", 1, length: 90);
		await Pass(1);
		Assert.That(timeline.Sessions.Single().Duration, Is.EqualTo(TimeSpan.FromSeconds(90)));

		source.Set();
		Assert.That(timeline.Sessions, Is.Empty);
	}

	[Test]
	public async Task An_episode_shows_its_series_poster_and_music_keeps_its_cover()
	{
		static string With(string title, string item)
		{
			return $$$"""[{"Id":"mine","UserId":"{{{User}}}","Client":"Jellyfin Desktop","PlayState":{"PositionTicks":10},"NowPlayingItem":{"Id":"i1","Name":"{{{title}}}","RunTimeTicks":2000000000,{{{item}}}}}]""";
		}

		var still = Sessions.Cover("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
		_http.On(HttpMethod.Get, Server + "/Items/s1/Images/Primary?maxHeight=640&quality=90&tag=t1", (_, _) =>
			new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(SampleCover.ReadBundled()!) });
		_sessions = With("E1", "\"Type\":\"Episode\",\"SeriesId\":\"s1\",\"SeriesPrimaryImageTag\":\"t1\"");
		var source = new FakeMediaSessionSource();
		source.Set(Desktop("E1") with { Artwork = still });
		using var timeline = new JellyfinTimeline(source, await ServicesAsync(), _time, Log.Logger);
		timeline.Changed += (_, _) => { };
		ArtworkData? Shown() => timeline.Sessions.Single().Artwork;
		await Pass(1);
		var poster = Shown();
		Assert.That(poster, Is.Not.Null.And.Not.EqualTo(still));

		// The next episode, after the session closed for a moment: no flash of the still, no second download.
		source.Set();
		await Pass(1);
		source.Set(Desktop("E2") with { Artwork = still });
		Assert.That(Shown(), Is.EqualTo(poster));
		_sessions = _sessions.Replace("E1", "E2", StringComparison.Ordinal);
		await Pass(4);
		Assert.That(Shown(), Is.EqualTo(poster));
		Assert.That(_http.Seen(HttpMethod.Get, "/Images/"), Has.Count.EqualTo(1));

		_sessions = With("Song", "\"Type\":\"Audio\"");
		source.Set(Desktop("Song") with { Artwork = still });
		await Pass(1);
		Assert.That(Shown(), Is.EqualTo(still));

		// A film whose poster cannot be loaded keeps what the app gives.
		_sessions = With("Film", "\"Type\":\"Movie\",\"ImageTags\":{\"Primary\":\"gone\"}");
		source.Set(Desktop("Film") with { Artwork = still });
		await Pass(5);
		Assert.That(Shown(), Is.EqualTo(still));
		Assert.That(_http.Seen(HttpMethod.Get, "/Items/i1/Images/Primary"), Has.Count.EqualTo(1));
	}

	[Test]
	public void A_poster_is_framed_whole_in_a_square()
	{
		const int width = 200;
		const int height = 300;
		var pixels = new byte[width * height * 4];
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var at = ((y * width) + x) * 4;
				(pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)(x % 256), (byte)(y % 256), 200);
			}
		}

		var square = PosterFrame.Square(pixels, width, height);

		Assert.That(square, Has.Length.EqualTo(height * height * 4));
		int At(int x, int y, int channel) => square[(((y * height) + x) * 4) + channel];
		Assert.That((At(50, 0, 0), At(50, 0, 1), At(50, 0, 2), At(50, 0, 3)), Is.EqualTo((0, 0, 200, 255)), "the poster's own corner");
		Assert.That((At(249, 299, 0), At(249, 299, 1)), Is.EqualTo((199, 299 % 256)));
		Assert.That(At(10, 150, 2), Is.EqualTo(100).Within(1), "darker behind");
		Assert.That(PosterFrame.IsPoster(400, 600), Is.True);
		Assert.That(PosterFrame.IsPoster(640, 640), Is.False);
		Assert.That(PosterFrame.IsPoster(1280, 720), Is.False);
	}

	[Test]
	public async Task A_track_the_server_never_names_ends_up_without_a_bar_rather_than_a_wrong_one()
	{
		_sessions = Playing("One", 30);
		var source = new FakeMediaSessionSource();
		source.Set(Desktop("One"));
		using var timeline = new JellyfinTimeline(source, await ServicesAsync(), _time, Log.Logger);
		timeline.Changed += (_, _) => { };
		await Tiles.Until(() => { _time.Advance(TimeSpan.FromMilliseconds(1)); return timeline.Sessions.Single().Duration is not null; }, "the position");

		source.Set(Desktop("Two"));
		await Pass(8);

		Assert.That(timeline.Sessions.Single().Duration, Is.Null);
	}

	[Test]
	public async Task Other_apps_keep_their_own_position()
	{
		var spotify = Sessions.Spotify();
		var source = new FakeMediaSessionSource();
		source.Set(spotify);
		using var timeline = new JellyfinTimeline(source, await ServicesAsync(), _time, Log.Logger);
		timeline.Changed += (_, _) => { };
		await Pass(1);

		Assert.That(timeline.Sessions.Single(), Is.EqualTo(spotify));
		Assert.That(_http.Seen(HttpMethod.Get, "/Sessions"), Is.Empty);
	}

	private Task<MusicServices> ServicesAsync()
	{
		return Tiles.ServicesAsync(_http, _time, config =>
		{
			var id = config.AddEntry("Jellyfin");
			config.SeedString(id, AccountKeys.Service, AccountServices.Jellyfin);
			config.SeedString(id, AccountKeys.Server, Server);
			config.SeedString(id, AccountKeys.UserId, User);
			config.SeedString(id, AccountKeys.DeviceId, "device-1");
			config.SeedSecret(id, AccountKeys.Token, "jelly-token");
		});
	}

	[TestCase("Jellyfin Desktop.exe")]
	[TestCase("JellyfinMediaPlayer.exe")]
	[TestCase("org.jellyfin.JellyfinDesktop")]
	public void Jellyfin_Desktop_is_recognised(string appId)
	{
		var name = AppNames.FromAppId(appId);

		Assert.That(name, Is.EqualTo("Jellyfin"));
		Assert.That(MusicPlatforms.Of(appId, name), Is.EqualTo(MusicPlatform.Jellyfin));
		Assert.That(AudioProcessMatcher.Matches("Jellyfin Desktop", AudioProcessMatcher.KeysFor(appId, name)), Is.True);
		Assert.That(AudioProcessMatcher.Matches("Spotify", AudioProcessMatcher.KeysFor(appId, name)), Is.False);
	}

	[TestCase("192.168.1.10:8096", "http://192.168.1.10:8096")]
	[TestCase(" https://media.example.com/ ", "https://media.example.com")]
	[TestCase("http://nas:8096/web/#/home.html", "http://nas:8096")]
	[TestCase("https://example.com/jellyfin/web/index.html", "https://example.com/jellyfin")]
	[TestCase("https://example.com/website", "https://example.com/website")]
	[TestCase("", null)]
	[TestCase("ftp://nas", null)]
	public void The_server_address_is_understood_however_it_is_typed(string typed, string? expected)
	{
		Assert.That(JellyfinApi.NormalizeServer(typed), Is.EqualTo(expected));
	}

	[Test]
	public async Task The_volume_is_the_desktop_apps_never_a_phones_or_another_users()
	{
		_sessions = "[" + string.Join(',',
			Session("phone", "Song", 90, client: "Jellyfin Android"),
			Session("other", "Song", 80, user: "ffffffffffffffffffffffffffffffff"),
			Session("mine", "Song", 40)) + "]";
		var services = await ServicesAsync();

		Assert.That(await services.GetVolumeAsync(MusicPlatform.Jellyfin, CancellationToken.None), Is.EqualTo(40));
		await services.SetVolumeAsync(MusicPlatform.Jellyfin, 65, CancellationToken.None);

		var command = _http.Seen(HttpMethod.Post, "/Sessions/").Single();
		Assert.That(command.Url, Is.EqualTo(Server + "/Sessions/mine/Command"));
		using var body = JsonDocument.Parse(command.Body);
		Assert.That(body.RootElement.GetProperty("Name").GetString(), Is.EqualTo("SetVolume"));
		Assert.That(body.RootElement.GetProperty("Arguments").GetProperty("Volume").GetString(), Is.EqualTo("65"));

		_time.Advance(TimeSpan.FromSeconds(2.5));
		Assert.That(await services.GetVolumeAsync(MusicPlatform.Jellyfin, CancellationToken.None), Is.EqualTo(65),
			"the server still reports the volume from before");
		_time.Advance(JellyfinApi.VolumeSettle);
		Assert.That(await services.GetVolumeAsync(MusicPlatform.Jellyfin, CancellationToken.None), Is.EqualTo(40));
	}

	[Test]
	public async Task A_restarted_app_is_found_again()
	{
		_sessions = "[" + Session("old", "Song") + "]";
		var services = await ServicesAsync();
		await services.GetVolumeAsync(MusicPlatform.Jellyfin, CancellationToken.None);
		_sessions = "[" + Session("new", "Song") + "]";
		_http.On(HttpMethod.Post, Server + "/Sessions/old/", HttpStatusCode.NotFound);

		await services.SetVolumeAsync(MusicPlatform.Jellyfin, 30, CancellationToken.None);

		Assert.That(_http.Seen(HttpMethod.Post, "/Sessions/new/Command"), Has.Count.EqualTo(1));
	}

	[Test]
	public async Task Nothing_playing_is_said_so()
	{
		var services = await ServicesAsync();

		Assert.That(await services.GetVolumeAsync(MusicPlatform.Jellyfin, CancellationToken.None), Is.Null);
		var failure = Assert.ThrowsAsync<ServiceException>(() => services.SetVolumeAsync(MusicPlatform.Jellyfin, 30, CancellationToken.None));
		Assert.That(failure!.Failure, Is.EqualTo(ServiceFailure.NoActiveDevice));
	}

	[Test]
	public async Task The_exact_track_is_added_to_a_playlist()
	{
		_sessions = "[" + Session("a", "Other", device: Environment.MachineName) + "," + Session("b", "Song") + "]";
		var services = await ServicesAsync();

		var playlists = await services.GetPlaylistsAsync(MusicPlatform.Jellyfin, CancellationToken.None);
		var track = await services.CaptureTrackAsync(MusicPlatform.Jellyfin, "Song", "Artist", CancellationToken.None);
		await services.AddAsync(track, "p1", CancellationToken.None);

		Assert.That(playlists.Select(playlist => playlist.Name), Is.EqualTo(new[] { "Chill", "New" }), "video playlists are left out");
		Assert.That(_http.Seen(HttpMethod.Post, "/Playlists/").Single().Url,
			Is.EqualTo(Server + "/Playlists/p1/Items?ids=item-Song&userId=" + User));
	}

	[TestCase(true)]
	[TestCase(false)]
	public async Task A_playlist_says_whether_it_holds_the_track(bool recent)
	{
		const string id = "ded935c408c213c8a6dfe896cbbc66e0";
		_http.On(HttpMethod.Get, Server + "/Playlists/p1", recent ? HttpStatusCode.OK : HttpStatusCode.MethodNotAllowed,
				"""{"OpenAccess":false,"ItemIds":["ded935c4-08c2-13c8-a6df-e896cbbc66e0"]}""")
			.On(HttpMethod.Get, Server + "/Playlists/p1/Items", HttpStatusCode.OK, $$$"""{"Items":[{"Id":"{{{id}}}"}]}""");
		var services = await ServicesAsync();

		Assert.That(await services.ContainsAsync(new TrackRef(MusicPlatform.Jellyfin, id, "Song"), "p1", CancellationToken.None), Is.True);
		Assert.That(await services.ContainsAsync(new TrackRef(MusicPlatform.Jellyfin, "other", "Song"), "p1", CancellationToken.None), Is.False);
	}

	[Test]
	public async Task A_server_late_by_one_track_is_asked_again_and_never_adds_the_wrong_one()
	{
		_sessions = "[" + Session("mine", "Before") + "]";
		var services = await ServicesAsync();

		var late = services.CaptureTrackAsync(MusicPlatform.Jellyfin, "Song", "", CancellationToken.None);
		await Tiles.Until(() => _http.Seen(HttpMethod.Get, "/Sessions").Count == 1, "the first question");
		_sessions = "[" + Session("mine", "Song") + "]";
		Assert.That((await Finish(late)).Id, Is.EqualTo("item-Song"));

		var never = services.CaptureTrackAsync(MusicPlatform.Jellyfin, "Missing", "", CancellationToken.None);
		var failure = Assert.ThrowsAsync<ServiceException>(() => Finish(never));
		Assert.That(failure!.Failure, Is.EqualTo(ServiceFailure.TrackNotFound));
	}

	private async Task<T> Finish<T>(Task<T> task)
	{
		for (var i = 0; i < 200 && !task.IsCompleted; i++)
		{
			_time.Advance(TimeSpan.FromMilliseconds(500));
			await Task.Delay(5);
		}

		return await task;
	}

	[Test]
	public void The_volume_widget_has_its_own_choice_and_colour_for_Jellyfin()
	{
		var options = VolumeOptions.Parse(JsonDocument.Parse("""{"jellyfinVolume":"mixer","jellyfinSliderColor":"#112233"}""").RootElement);

		Assert.That(options.ModeFor(MusicPlatform.Jellyfin), Is.EqualTo(VolumeModes.Mixer));
		Assert.That(options.SliderColor(MusicPlatform.Jellyfin), Is.EqualTo("#112233"));
		Assert.That(new VolumeOptions().ModeFor(MusicPlatform.Jellyfin), Is.EqualTo(VolumeModes.Auto));
	}

	[Test]
	public async Task Signing_in_shows_a_code_and_stores_the_access_once_it_is_accepted()
	{
		var accepted = false;
		string? identity = null;
		_http.On(HttpMethod.Get, Server + "/System/Info/Public", HttpStatusCode.OK, """{"Id":"server-1","ServerName":"NAS"}""")
			.On(HttpMethod.Post, Server + "/QuickConnect/Initiate", (request, _) =>
			{
				identity = request.Headers.GetValues("Authorization").Single();
				return FakeHttp.Json(HttpStatusCode.OK, """{"Authenticated":false,"Secret":"s3","Code":"123456"}""");
			})
			.On(HttpMethod.Get, Server + "/QuickConnect/Connect?secret=s3",
				(_, _) => FakeHttp.Json(HttpStatusCode.OK, accepted ? """{"Authenticated":true}""" : """{"Authenticated":false}"""))
			.On(HttpMethod.Post, Server + "/Users/AuthenticateWithQuickConnect", HttpStatusCode.OK,
				$$$"""{"AccessToken":"t0k","User":{"Id":"{{{User}}}","Name":"Sam"}}""");
		var services = new MusicServices(Log.Logger, _time, new HttpClient(_http));
		var flow = new AccountsConfigFlow(services, _time, Log.Logger, (_, _) => Task.CompletedTask);
		var context = new FlowContext();

		await flow.SubmitAsync(AccountsConfigFlow.ServiceStep,
			new Dictionary<string, object?> { [AccountKeys.Service] = AccountServices.Jellyfin }, context, CancellationToken.None);
		var code = await flow.SubmitAsync(AccountsConfigFlow.JellyfinStep,
			new Dictionary<string, object?> { [AccountKeys.Server] = "nas:8096" }, context, CancellationToken.None);
		Assert.That(code.NextStep!.Instructions[0].Values[0].Value, Is.EqualTo("123456"));
		Assert.That(identity, Does.StartWith("MediaBrowser Client=\"Music Player Studio\"").And.Contain("DeviceId=\"music-player-studio-"));

		var waiting = await flow.SubmitAsync(AccountsConfigFlow.JellyfinCodeStep, new Dictionary<string, object?>(), context, CancellationToken.None);
		Assert.That(waiting.Kind, Is.EqualTo(ConfigFlowResultKind.Error));

		accepted = true;
		var done = await flow.SubmitAsync(AccountsConfigFlow.JellyfinCodeStep, new Dictionary<string, object?>(), context, CancellationToken.None);
		Assert.That(done.Kind, Is.EqualTo(ConfigFlowResultKind.Complete));
		Assert.That(done.EntryTitle, Is.EqualTo("Jellyfin (Sam)"));
		Assert.That(done.Values![AccountKeys.Token].IsSecret, Is.True);
		Assert.That(done.Values[AccountKeys.Token].Value, Is.EqualTo("t0k"));
		Assert.That(done.Values[AccountKeys.Server].Value, Is.EqualTo(Server));
	}

	[TestCase(HttpStatusCode.Unauthorized, "Quick Connect")]
	[TestCase(HttpStatusCode.InternalServerError, "nas:8096")]
	public async Task A_refused_sign_in_is_explained(HttpStatusCode status, string expected)
	{
		_http.On(HttpMethod.Get, Server + "/System/Info/Public", HttpStatusCode.OK, """{"Id":"server-1"}""")
			.On(HttpMethod.Post, Server + "/QuickConnect/Initiate", status);
		var flow = new AccountsConfigFlow(new MusicServices(Log.Logger, _time, new HttpClient(_http)), _time, Log.Logger);

		var result = await flow.SubmitAsync(AccountsConfigFlow.JellyfinStep,
			new Dictionary<string, object?> { [AccountKeys.Server] = Server }, new FlowContext(), CancellationToken.None);

		Assert.That(Rendered.Resolve(result.ErrorMessage), Does.Contain(expected));
	}

	private sealed class FlowContext : IConfigFlowContext, IOAuthSession
	{
		public IOAuthSession OAuth => this;

		public string RedirectUri => "http://127.0.0.1/callback";

		public string State => "state";

		public string? AuthorizationCode => null;
	}
}
