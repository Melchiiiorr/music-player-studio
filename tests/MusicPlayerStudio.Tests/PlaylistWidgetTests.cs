using System.Net;
using System.Text.Json;
using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Widget.Playlist;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class PlaylistWidgetTests
{
	private const string SpotifyPlaylists = """
		{"items":[
		  {"id":"mine","name":"Chill","owner":{"id":"sam"},"collaborative":false,"items":{"total":12}},
		  {"id":"followed","name":"Top 50","owner":{"id":"spotify"},"collaborative":false,"tracks":{"total":50}},
		  {"id":"shared","name":"Soirée","owner":{"id":"friend"},"collaborative":true,"tracks":{"total":3}}
		],"next":null}
		""";

	private FakeMediaSessionSource _source = null!;
	private ManualTimeProvider _time = null!;
	private FakeHttp _http = null!;

	[SetUp]
	public void SetUp()
	{
		_source = new FakeMediaSessionSource();
		_time = new ManualTimeProvider(Sessions.Now);
		_http = new FakeHttp();
	}

	[TearDown]
	public void TearDown()
	{
		_http.Dispose();
	}

	[Test]
	public async Task A_press_adds_the_Spotify_track_to_the_playlist_picked()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/playlists", HttpStatusCode.OK, SpotifyPlaylists);
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player/currently-playing", HttpStatusCode.OK,
			"""{"item":{"uri":"spotify:track:abc123","name":"Spooky"}}""");
		_http.On(HttpMethod.Post, SpotifyApi.ApiBase + "playlists/mine/items", HttpStatusCode.Created, """{"snapshot_id":"x"}""");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();
		const string choice = "mine";
		Assert.That(Rendered.Shows(host, "Spooky"), Is.True, "the track as the second line");

		Tiles.Press(session, host, "face", origin);
		Tiles.Pick(session, host, origin, () => session.Picker, choice);

		await Tiles.Until(() => session.State.Title.Key == "playlist.added", "the confirmation");
		Assert.That(origin.OpenedModals, Is.Empty, "the list is drawn in the tile");
		var add = _http.Seen(HttpMethod.Post, "playlists/mine/items").Single();
		Assert.That(add.Body, Is.EqualTo("""{"uris":["spotify:track:abc123"]}"""));
		await Tiles.Until(() => Rendered.Shows(host, "Chill"), "the playlist name");

		_time.Advance(PlaylistWidgetSession.ResultShown);
		await Tiles.Until(() => session.State.Title.Key == "playlist.add", "the tile back to normal");
	}

	[Test]
	public async Task YouTube_Music_adds_the_exact_video_the_desktop_app_plays()
	{
		_source.Set(Tiles.YouTubeMusic());
		_http.On(HttpMethod.Get, "http://127.0.0.1:26538/api/v1/song", HttpStatusCode.OK,
			"""{"videoId":"dQw4w9WgXcQ","title":"Midnight City"}""");
		_http.On(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/playlists", HttpStatusCode.OK,
			"""{"items":[{"id":"PL1","snippet":{"title":"Running"},"contentDetails":{"itemCount":8}}]}""");
		_http.On(HttpMethod.Post, "https://www.googleapis.com/youtube/v3/playlistItems", HttpStatusCode.OK, "{}");
		var services = await Tiles.ServicesAsync(_http, _time, config =>
		{
			Tiles.AddGoogle(config, Sessions.Now);
			Tiles.AddPear(config);
		});
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();
		const string choice = "PL1";

		Tiles.Press(session, host, "face", origin);
		Tiles.Pick(session, host, origin, () => session.Picker, choice);

		await Tiles.Until(() => session.State.Title.Key == "playlist.added", "the confirmation");
		var body = _http.Seen(HttpMethod.Post, "playlistItems").Single().Body;
		Assert.That(body, Does.Contain("\"playlistId\":\"PL1\"").And.Contain("\"videoId\":\"dQw4w9WgXcQ\""));
		Assert.That(_http.Seen(HttpMethod.Get, "search?"), Is.Empty, "no search when the app names the video");
	}

	[Test]
	public async Task Without_a_desktop_app_YouTube_Music_searches_for_the_track()
	{
		_source.Set(Tiles.YouTubeMusic());
		_http.On(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/playlists", HttpStatusCode.OK,
			"""{"items":[{"id":"PL1","snippet":{"title":"Running"},"contentDetails":{"itemCount":8}}]}""");
		_http.On(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/search", HttpStatusCode.OK,
			"""{"items":[{"id":{"kind":"youtube#video","videoId":"found42"}}]}""");
		_http.On(HttpMethod.Post, "https://www.googleapis.com/youtube/v3/playlistItems", HttpStatusCode.OK, "{}");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddGoogle(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();
		const string choice = "PL1";

		Tiles.Press(session, host, "face", origin);
		Tiles.Pick(session, host, origin, () => session.Picker, choice);

		await Tiles.Until(() => _http.Seen(HttpMethod.Post, "playlistItems").Count == 1, "the add");
		Assert.That(_http.Seen(HttpMethod.Get, "search?").Single().Url, Does.Contain("Midnight").And.Contain("M83").And.Contain("videoCategoryId=10"));
		Assert.That(_http.Seen(HttpMethod.Post, "playlistItems").Single().Body, Does.Contain("found42"));
	}

	[Test]
	public async Task Without_the_account_a_press_says_which_one_to_connect()
	{
		_source.Set(Tiles.YouTubeMusic());
		var services = await Tiles.ServicesAsync(_http, _time);
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Assert.That(Rendered.Shows(host, "Connect your YouTube (Google) account"), Is.True, string.Join(" | ", Rendered.Texts(host)));
		Tiles.Press(session, host, "face", origin);

		await Tiles.Until(() => origin.ReportedFailures.Count == 1, "the explanation");
		Assert.That(session.Picker.Open, Is.False);
	}

	[Test]
	public async Task A_refused_add_is_reported_and_the_tile_recovers()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/playlists", HttpStatusCode.OK, SpotifyPlaylists);
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player/currently-playing", HttpStatusCode.OK,
			"""{"item":{"uri":"spotify:track:abc123"}}""");
		_http.On(HttpMethod.Post, SpotifyApi.ApiBase + "playlists/mine/items", HttpStatusCode.Forbidden,
			"""{"error":{"status":403,"message":"Forbidden"}}""");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();
		const string choice = "mine";

		Tiles.Press(session, host, "face", origin);
		Tiles.Pick(session, host, origin, () => session.Picker, choice);

		await Tiles.Until(() => origin.ReportedFailures.Count == 1, "the failure");
		Assert.That(Rendered.Resolve(origin.ReportedFailures[0]), Is.EqualTo("Spotify refused the request."));
		Assert.That(session.State.Busy, Is.False);
		Assert.That(session.State.Title.Key, Is.EqualTo("playlist.add"));
	}

	[Test]
	public async Task Another_app_cannot_add_to_a_playlist()
	{
		_source.Set(Sessions.Browser(status: MediaPlaybackStatus.Playing));
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		Assert.That(Rendered.Shows(host, "Only for Spotify, YouTube Music and Jellyfin"), Is.True);
		Assert.That(session.State.Inactive, Is.True);
	}

	[Test]
	public async Task The_list_shows_the_playlists_the_account_may_add_to()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/playlists", HttpStatusCode.OK, SpotifyPlaylists);
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		Tiles.Press(session, host, "face", new FakeUiEventOrigin());

		await Tiles.Until(() => session.Picker.Items.Count == 2, "the playlists");
		Assert.That(session.Picker.Items.Select(item => item.Name.Argument), Is.EqualTo(new[] { "Chill", "Soirée" }),
			"collaborative playlists can be added to, followed ones cannot");
		await Tiles.Until(() => Rendered.Shows(host, "Soirée") && Rendered.Shows(host, "Add to…"), "the rows drawn");
	}

	[Test]
	public async Task A_list_that_cannot_load_says_why_instead_of_loading_forever()
	{
		_source.Set(Tiles.YouTubeMusic());
		_http.On(HttpMethod.Get, "https://www.googleapis.com/youtube/v3/playlists", HttpStatusCode.Forbidden,
			"""{"error":{"code":403,"errors":[{"reason":"quotaExceeded"}]}}""");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddGoogle(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		Tiles.Press(session, host, "face", new FakeUiEventOrigin());

		await Tiles.Until(() => Rendered.Shows(host, "quota is used up"), "the quota message");
	}

	[Test]
	public async Task A_drag_on_the_list_scrolls_it_by_rows_and_cancels_nothing()
	{
		_source.Set(Sessions.Spotify());
		var many = string.Join(",", Enumerable.Range(1, 12).Select(i =>
			$$$"""{"id":"p{{{i}}}","name":"List {{{i}}}","owner":{"id":"sam"},"items":{"total":1}}"""));
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/playlists", HttpStatusCode.OK, "{\"items\":[" + many + "],\"next\":null}");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		Tiles.Press(session, host, "face", new FakeUiEventOrigin());
		await Tiles.Until(() => session.Picker.Items.Count == 12, "the playlists");
		await Tiles.Until(() => Nodes.All(host.Root).Any(node => node.Id.EndsWith(".picker", StringComparison.Ordinal)), "the picker drawn");
		var picker = Nodes.All(host.Root).First(node => node.Id.EndsWith(".picker", StringComparison.Ordinal));

		picker.Raise(MacroDeck.Ui.Components.UiComponentEvents.Drag, new { x = 0.0, y = -0.8 });
		Assert.That(session.Picker.Start, Is.EqualTo(3), "three rows up");
		picker.Raise(MacroDeck.Ui.Components.UiComponentEvents.DragEnd, new { x = 0.0, y = -0.8 });
		picker.Raise(MacroDeck.Ui.Components.UiComponentEvents.Drag, new { x = 0.0, y = -0.55 });
		Assert.That(session.Picker.Start, Is.EqualTo(5), "a second drag continues from there");
		picker.Raise(MacroDeck.Ui.Components.UiComponentEvents.DragEnd, new { x = 0.0, y = 9.0 });
		Assert.That(session.Picker.Start, Is.Zero, "never above the first row");
		picker.Raise(MacroDeck.Ui.Components.UiComponentEvents.Drag, new { x = 0.0, y = -9.0 });
		Assert.That(session.Picker.Start, Is.EqualTo(11), "never past the last row");
		await Tiles.Until(() => Rendered.Shows(host, "List 12") && !Rendered.Shows(host, "List 3"), "the window drawn");

		var origin = new FakeUiEventOrigin();
		Nodes.Press(session, host, Nodes.Pressable(host, ".up"), origin);
		Assert.That(session.Picker.Start, Is.EqualTo(9), "the up arrow scrolls two rows");
		Nodes.Press(session, host, Nodes.Pressable(host, ".down"), origin);
		Nodes.Press(session, host, Nodes.Pressable(host, ".down"), origin);
		Assert.That(session.Picker.Start, Is.EqualTo(11), "and never past the last row");
		Assert.That(session.Picker.Open, Is.True, "an arrow does not pick or close");
	}

	[Test]
	public async Task A_silent_service_ends_the_loading_after_a_while()
	{
		_source.Set(Sessions.Spotify());
		var services = await Tiles.ServicesAsync(_http, _time);
		services.UseSpicetify(new SilentSpicetify());
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		Tiles.Press(session, host, "face", new FakeUiEventOrigin());

		Assert.That(session.Picker.Message.Key, Is.EqualTo("playlist.pickerLoading"));
		await Task.Delay(50);
		_time.Advance(PlaylistWidgetSession.ListTimeout);
		await Tiles.Until(() => session.Picker.Message.Key == "playlist.failure", "the time limit");
		Assert.That(Rendered.Shows(host, "Loading"), Is.False);
	}

	[Test]
	public async Task Playlists_that_already_have_the_YouTube_video_are_ticked_and_not_added_to_twice()
	{
		const string api = "https://www.googleapis.com/youtube/v3/";
		_source.Set(Tiles.YouTubeMusic());
		_http.On(HttpMethod.Get, "http://127.0.0.1:26538/", HttpStatusCode.OK, """{"videoId":"vid1","title":"Midnight City"}""")
			.On(HttpMethod.Get, api + "playlists", HttpStatusCode.OK,
				"""{"items":[{"id":"p1","snippet":{"title":"Chill"},"contentDetails":{"itemCount":3}},{"id":"p2","snippet":{"title":"Run"},"contentDetails":{"itemCount":9}},{"id":"p3","snippet":{"title":"Empty"},"contentDetails":{"itemCount":0}}]}""")
			.On(HttpMethod.Get, api + "playlistItems", HttpStatusCode.OK, """{"items":[]}""")
			.On(HttpMethod.Get, api + "playlistItems?part=id&maxResults=1&playlistId=p2&videoId=vid1", HttpStatusCode.OK, """{"items":[{"id":"x"}]}""")
			.On(HttpMethod.Post, api + "playlistItems", HttpStatusCode.OK, "{}");
		var services = await Tiles.ServicesAsync(_http, _time, config =>
		{
			Tiles.AddGoogle(config, Sessions.Now);
			Tiles.AddPear(config);
		});
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();

		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => session.Picker.Items.Any(item => item.Current), "the tick");
		Assert.That(session.Picker.Items.Where(item => item.Current).Select(item => item.Id), Is.EqualTo(new[] { "p2" }));
		await Tiles.Until(() => Nodes.All(host.Root).Count(node => node.Id.Contains(".ip2.", StringComparison.Ordinal)
			&& node.Id.EndsWith(".check", StringComparison.Ordinal)) == 1, "the tick drawn");
		Assert.That(_http.Seen(HttpMethod.Get, "playlistId=p3"), Is.Empty, "an empty playlist needs no question");

		Tiles.Pick(session, host, origin, () => session.Picker, "p2");
		await Tiles.Until(() => session.State.Title.Key == "playlist.already", "the answer");
		await Tiles.Until(() => Rendered.Shows(host, "Already in it"), "the answer drawn");
		Assert.That(_http.Seen(HttpMethod.Post, "playlistItems"), Is.Empty);

		// Another playlist gets it, and is then ticked although YouTube does not list it yet.
		_time.Advance(PlaylistWidgetSession.ResultShown);
		Tiles.Press(session, host, "face", origin);
		Tiles.Pick(session, host, origin, () => session.Picker, "p1");
		await Tiles.Until(() => session.State.Title.Key == "playlist.added", "the add");
		Assert.That(_http.Seen(HttpMethod.Post, "playlistItems"), Has.Count.EqualTo(1));
		Assert.That(await services.ContainsAsync(new TrackRef(MusicPlatform.YouTubeMusic, "vid1", ""), "p1", CancellationToken.None, true), Is.True);
	}

	[Test]
	public async Task A_track_removed_since_the_tick_can_be_added_again()
	{
		var items = """{"items":[{"track":{"uri":"spotify:track:abc"}}],"next":null}""";
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/playlists", HttpStatusCode.OK, SpotifyPlaylists)
			.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player/currently-playing", HttpStatusCode.OK, """{"item":{"uri":"spotify:track:abc"}}""")
			.On(HttpMethod.Get, SpotifyApi.ApiBase + "playlists/mine/items", (_, _) => FakeHttp.Json(HttpStatusCode.OK, items))
			.On(HttpMethod.Post, SpotifyApi.ApiBase + "playlists/mine/items", HttpStatusCode.Created, "{}");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		var origin = new FakeUiEventOrigin();
		Tiles.Press(session, host, "face", origin);
		await Tiles.Until(() => session.Picker.Items.Any(item => item is { Id: "mine", Current: true }), "the tick");

		items = """{"items":[{"item":{"uri":"spotify:track:other"}}],"next":null}""";
		Tiles.Pick(session, host, origin, () => session.Picker, "mine");

		await Tiles.Until(() => session.State.Title.Key == "playlist.added", "the add");
	}

	private sealed class SilentSpicetify : ISpicetifyBridge
	{
		public event EventHandler? Changed { add { } remove { } }

		public bool IsConnected => true;

		public Task<int?> GetVolumeAsync(CancellationToken cancellationToken) => Never<int?>(cancellationToken);

		public Task SetVolumeAsync(int percent, CancellationToken cancellationToken) => Never<bool>(cancellationToken);

		public Task<TrackRef?> GetTrackAsync(CancellationToken cancellationToken) => Never<TrackRef?>(cancellationToken);

		public Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken cancellationToken)
			=> Never<IReadOnlyList<PlaylistInfo>>(cancellationToken);

		public Task<bool> ContainsAsync(string playlistUri, string trackUri, CancellationToken cancellationToken) => Never<bool>(cancellationToken);

		public Task AddAsync(string playlistUri, string trackUri, CancellationToken cancellationToken) => Never<bool>(cancellationToken);

		private static async Task<T> Never<T>(CancellationToken cancellationToken)
		{
			await Task.Delay(Timeout.Infinite, cancellationToken);
			return default!;
		}
	}

	private PlaylistWidgetSession Open(MusicServices services, object? data = null)
	{
		var surface = Tiles.Widget(PlaylistWidgetType.QualifiedId, data);
		var options = PlaylistOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface));
		return new PlaylistWidgetSession(surface, options, _source, services, _time, Log.Logger);
	}
}
