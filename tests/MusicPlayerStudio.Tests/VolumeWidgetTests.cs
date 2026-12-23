using System.Net;
using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Testing;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Variables;
using MusicPlayerStudio.Widget.Volume;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class VolumeWidgetTests
{
	private FakeMediaSessionSource _source = null!;
	private ManualTimeProvider _time = null!;
	private FakeHttp _http = null!;
	private FakeMixerVolume _mixer = null!;

	[SetUp]
	public void SetUp()
	{
		_source = new FakeMediaSessionSource();
		_time = new ManualTimeProvider(Sessions.Now);
		_http = new FakeHttp();
		_mixer = new FakeMixerVolume();
	}

	[TearDown]
	public void TearDown()
	{
		_http.Dispose();
	}

	[Test]
	public async Task Without_an_account_Spotify_moves_its_slider_in_the_mixer()
	{
		_source.Set(Sessions.Spotify());
		_mixer.Levels["Spotify.exe"] = 30;
		var services = await Tiles.ServicesAsync(_http, _time);
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => session.State.Level is 0.3, "the mixer level");
		Assert.That(session.State.Source, Is.EqualTo(VolumeSource.Mixer));
		host.ById("layout.horizontal.body.row.slider").Raise(UiComponentEvents.Change, 0.5);

		await Tiles.Until(() => _mixer.Sets.Count == 1, "the mixer set");
		Assert.That(_mixer.Sets[0], Is.EqualTo(("Spotify.exe", 50)));
		Assert.That(_http.Requests, Is.Empty, "nothing goes to Spotify");
	}

	[Test]
	public async Task The_mixer_can_be_chosen_even_with_an_account()
	{
		_source.Set(Sessions.Spotify());
		_mixer.Levels["Spotify.exe"] = 70;
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services, new { spotifyVolume = VolumeModes.Mixer });

		await Tiles.Until(() => session.State.Level is 0.7, "the mixer level");
		Assert.That(_http.Seen(HttpMethod.Get, "me/player"), Is.Empty);
	}

	[Test]
	public async Task In_the_app_without_an_account_it_says_which_one_to_connect()
	{
		_source.Set(Sessions.Spotify());
		_mixer.Levels["Spotify.exe"] = 30;
		var services = await Tiles.ServicesAsync(_http, _time);
		await using var session = Open(services, new { spotifyVolume = VolumeModes.App });
		var host = UiTestHost.Render(session.View);

		Assert.That(session.State.HasSlider, Is.False);
		Assert.That(Rendered.Shows(host, "Connect Spotify (Spicetify, or a Premium account) in Integrations"), Is.True, string.Join(" | ", Rendered.Texts(host)));
	}

	[Test]
	public async Task Any_other_app_uses_the_mixer()
	{
		_source.Set(Sessions.Browser(status: MediaPlaybackStatus.Playing));
		_mixer.Levels["MSEdge"] = 45;
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services, new { spotifyVolume = VolumeModes.App });

		await Tiles.Until(() => session.State.Level is 0.45, "the browser's mixer level");
	}

	[Test]
	public async Task An_app_without_sound_says_so_and_a_slide_is_reported()
	{
		_source.Set(Sessions.Spotify());
		var services = await Tiles.ServicesAsync(_http, _time);
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => Rendered.Shows(host, "Spotify is not playing sound yet"), "the silent message");
		Assert.That(session.State.HasSlider, Is.False);
	}

	[TestCase("app.ytmdesktop.ytmdesktop", "YouTube Music Desktop App")]
	[TestCase("limusic-app.exe", "YouTube Music")]
	public async Task YouTube_Music_Desktop_and_Limusic_move_their_own_volume_when_chosen(string appId, string appName)
	{
		var ytmd = Tiles.YouTubeMusic() with { AppId = appId, AppName = appName };
		_source.Set(ytmd);
		_mixer.Levels[ytmd.AppId] = 100;
		_http.On(HttpMethod.Get, "http://127.0.0.1:9863/api/v1/state", HttpStatusCode.OK, """{"player":{"volume":42},"video":{"id":"v1","title":"t"}}""");
		_http.On(HttpMethod.Post, "http://127.0.0.1:9863/api/v1/command", HttpStatusCode.NoContent);
		var services = await Tiles.ServicesAsync(_http, _time, config =>
		{
			var id = config.AddEntry("YouTube Music Desktop");
			config.SeedString(id, AccountKeys.Service, AccountServices.YtmDesktop);
			config.SeedSecret(id, AccountKeys.Token, "ytmd-token");
		});
		await using var session = Open(services, new { youtubeVolume = VolumeModes.App });
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => session.State.Level is 0.42, "the in-app volume");
		Assert.That(session.State.Source, Is.EqualTo(VolumeSource.App));
		host.ById("layout.horizontal.body.row.slider").Raise(UiComponentEvents.Change, 0.6);

		await Tiles.Until(() => _http.Seen(HttpMethod.Post, "api/v1/command").Count == 1, "the command");
		Assert.That(_http.Seen(HttpMethod.Post, "api/v1/command")[0].Body, Is.EqualTo("""{"command":"setVolume","data":60}"""));
		Assert.That(_mixer.Sets, Is.Empty);
	}

	[Test]
	public async Task It_shows_Spotify_s_own_volume_and_moves_it_with_the_slider()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", HttpStatusCode.OK, """{"device":{"volume_percent":40}}""");
		_http.On(HttpMethod.Put, SpotifyApi.ApiBase + "me/player/volume", HttpStatusCode.NoContent);
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => session.State.Level is 0.4, "the volume read");
		Assert.That(Rendered.Shows(host, "40 %"), Is.True);

		host.ById("layout.horizontal.body.row.slider").Raise(UiComponentEvents.Adjust, 0.73);

		await Tiles.Until(() => _http.Seen(HttpMethod.Put, "volume_percent=74").Count == 1, "the volume sent");
		Assert.That(session.State.Level, Is.EqualTo(0.74).Within(0.001));
		var auth = _http.Requests.Last();
		Assert.That(auth.Url, Does.EndWith("volume_percent=74"));
	}

	[Test]
	public async Task A_drag_sends_its_last_position_without_flooding_the_service()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", HttpStatusCode.OK, """{"device":{"volume_percent":40}}""");
		_http.On(HttpMethod.Put, SpotifyApi.ApiBase + "me/player/volume", HttpStatusCode.NoContent);
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		await Tiles.Until(() => session.State.HasSlider, "the slider");
		var slider = host.ById("layout.horizontal.body.row.slider");

		slider.Raise(UiComponentEvents.Adjust, 0.5);
		await Tiles.Until(() => _http.Seen(HttpMethod.Put, "volume").Count == 1, "the first send");
		slider.Raise(UiComponentEvents.Adjust, 0.6);
		slider.Raise(UiComponentEvents.Adjust, 0.7);
		slider.Raise(UiComponentEvents.Change, 0.8);
		await Task.Delay(50);
		Assert.That(_http.Seen(HttpMethod.Put, "volume"), Has.Count.EqualTo(1), "nothing more before the spacing");

		_time.Advance(VolumeWidgetSession.PushSpacing);
		await Tiles.Until(() => _http.Seen(HttpMethod.Put, "volume").Count == 2, "the last position");
		Assert.That(_http.Seen(HttpMethod.Put, "volume")[1].Url, Does.EndWith("volume_percent=80"));
	}

	[Test]
	public async Task Spotify_without_Premium_says_so()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", HttpStatusCode.Forbidden,
			"""{"error":{"status":403,"message":"Player command failed: Premium required","reason":"PREMIUM_REQUIRED"}}""");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => Rendered.Shows(host, "Spotify Premium is needed"), "the Premium message");
		Assert.That(session.State.HasSlider, Is.False);
	}

	[Test]
	public async Task A_failed_change_is_reported_on_the_device_that_slid()
	{
		_source.Set(Sessions.Spotify());
		_http.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", HttpStatusCode.OK, """{"device":{"volume_percent":40}}""");
		_http.On(HttpMethod.Put, SpotifyApi.ApiBase + "me/player/volume", HttpStatusCode.NotFound,
			"""{"error":{"status":404,"message":"Player command failed: No active device found","reason":"NO_ACTIVE_DEVICE"}}""");
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddSpotify(config, Sessions.Now));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);
		await Tiles.Until(() => session.State.HasSlider, "the slider");
		var origin = new FakeUiEventOrigin();

		session.Dispatch(new MacroDeck.Ui.Model.Events.UiEvent
		{
			NodeId = "layout.horizontal.body.row.slider", Name = UiComponentEvents.Change, Revision = host.Revision,
			Data = System.Text.Json.JsonSerializer.SerializeToElement(0.2)
		}, origin);

		await Tiles.Until(() => origin.ReportedFailures.Count == 1, "the failure");
		Assert.That(Rendered.Resolve(origin.ReportedFailures[0]), Does.Contain("no active device"));
	}

	[Test]
	public async Task YouTube_Music_s_volume_goes_through_Pear_Desktop()
	{
		_source.Set(Tiles.YouTubeMusic());
		_http.On(HttpMethod.Get, "http://127.0.0.1:26538/api/v1/volume", HttpStatusCode.OK, """{"state":55,"isMuted":false}""");
		_http.On(HttpMethod.Post, "http://127.0.0.1:26538/api/v1/volume", HttpStatusCode.NoContent);
		var services = await Tiles.ServicesAsync(_http, _time, config => Tiles.AddPear(config));
		await using var session = Open(services);
		var host = UiTestHost.Render(session.View);

		await Tiles.Until(() => session.State.Level is 0.55, "the volume read");
		host.ById("layout.horizontal.body.row.slider").Raise(UiComponentEvents.Change, 0.3);

		await Tiles.Until(() => _http.Seen(HttpMethod.Post, "api/v1/volume").Count == 1, "the volume sent");
		Assert.That(_http.Seen(HttpMethod.Post, "api/v1/volume")[0].Body, Is.EqualTo("""{"volume":30}"""));
	}

	[Test]
	public async Task A_tall_tile_gets_a_vertical_slider()
	{
		_source.Set(Sessions.Spotify());
		var services = await Tiles.ServicesAsync(_http, _time);
		await using var session = Open(services, new { orientation = VolumeOrientations.Vertical });
		var host = UiTestHost.Render(session.View);

		Assert.That(host.FindById("vertical"), Is.Not.Null);
	}

	[TestCase(0.0, 2, 0)]
	[TestCase(0.73, 2, 74)]
	[TestCase(0.731, 5, 75)]
	[TestCase(1.2, 2, 100)]
	[TestCase(-0.1, 2, 0)]
	public void A_position_snaps_to_the_step(double level, int step, int expected)
	{
		Assert.That(VolumeWidgetSession.ToPercent(level, step), Is.EqualTo(expected));
	}

	private VolumeWidgetSession Open(MusicServices services, object? data = null)
	{
		var surface = Tiles.Widget(VolumeWidgetType.QualifiedId, data);
		var options = VolumeOptions.Parse(MacroDeck.Ui.Widgets.UiWidgetSurface.Data(surface));
		return new VolumeWidgetSession(surface, options, _source, new AppVolumes(services, _mixer), _time, Log.Logger);
	}
}

[TestFixture]
public sealed class VolumeVariableTests
{
	[Test]
	public async Task The_variable_reads_and_writes_the_playing_app_s_volume()
	{
		var source = new FakeMediaSessionSource();
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp()
			.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", HttpStatusCode.OK, """{"device":{"volume_percent":62}}""")
			.On(HttpMethod.Put, SpotifyApi.ApiBase + "me/player/volume", HttpStatusCode.NoContent);
		var services = await Tiles.ServicesAsync(http, time, config => Tiles.AddSpotify(config, Sessions.Now));
		var variable = new VolumeVariable(source, new AppVolumes(services, new FakeMixerVolume()), Log.Logger);

		Assert.That((await variable.ReadAsync(CancellationToken.None)).Value, Is.Null, "nothing playing");

		source.Set(Sessions.Browser(status: MediaPlaybackStatus.Paused), Sessions.Spotify());
		var reading = await variable.ReadAsync(CancellationToken.None);
		Assert.That(reading.Value, Is.EqualTo(62));
		Assert.That(reading.Max, Is.EqualTo(100));

		var written = await variable.WriteAsync("35", CancellationToken.None);
		Assert.That(written.Status, Is.EqualTo(MacroDeck.Sdk.Variables.VariableWriteStatus.Applied));
		Assert.That(http.Seen(HttpMethod.Put, "volume_percent=35"), Has.Count.EqualTo(1));
		Assert.That((await variable.ReadAsync(CancellationToken.None)).Value, Is.EqualTo(35), "the written value, cached");

		var refused = await variable.WriteAsync("loud", CancellationToken.None);
		Assert.That(refused.Status, Is.EqualTo(MacroDeck.Sdk.Variables.VariableWriteStatus.InvalidValue));
	}

	[Test]
	public async Task Without_an_account_the_variable_uses_the_mixer()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		var mixer = new FakeMixerVolume();
		mixer.Levels["Spotify.exe"] = 20;
		var services = await Tiles.ServicesAsync(new FakeHttp(), new ManualTimeProvider(Sessions.Now));
		var variable = new VolumeVariable(source, new AppVolumes(services, mixer), Log.Logger);

		Assert.That((await variable.ReadAsync(CancellationToken.None)).Value, Is.EqualTo(20));
		var result = await variable.WriteAsync(55, CancellationToken.None);

		Assert.That(result.Status, Is.EqualTo(MacroDeck.Sdk.Variables.VariableWriteStatus.Applied));
		Assert.That(mixer.Levels["Spotify.exe"], Is.EqualTo(55));
	}

	[Test]
	public async Task An_app_without_sound_cannot_be_written()
	{
		var source = new FakeMediaSessionSource();
		source.Set(Sessions.Spotify());
		var services = await Tiles.ServicesAsync(new FakeHttp(), new ManualTimeProvider(Sessions.Now));
		var variable = new VolumeVariable(source, new AppVolumes(services, new FakeMixerVolume()), Log.Logger);

		var result = await variable.WriteAsync(50, CancellationToken.None);

		Assert.That(result.Status, Is.EqualTo(MacroDeck.Sdk.Variables.VariableWriteStatus.Unavailable));
	}

	[Test]
	public void The_playing_app_wins_and_music_apps_win_ties()
	{
		var paused = Sessions.Spotify(status: MediaPlaybackStatus.Paused);
		var playing = Tiles.YouTubeMusic() with { IsCurrent = false };
		var browser = Sessions.Browser(status: MediaPlaybackStatus.Paused, current: true);

		Assert.That(VolumeVariable.Target([paused, playing])!.AppName, Is.EqualTo("YouTube Music"));
		Assert.That(VolumeVariable.Target([browser, paused])!.AppName, Is.EqualTo("Spotify"));
		Assert.That(VolumeVariable.Target([]), Is.Null);
	}

	[TestCase(42, 42)]
	[TestCase(42.6, 43)]
	[TestCase("70 %", 70)]
	[TestCase(150, 100)]
	[TestCase(-3, 0)]
	public void Values_become_whole_percentages(object value, int expected)
	{
		Assert.That(VolumeVariable.TryPercent(value, out var percent), Is.True);
		Assert.That(percent, Is.EqualTo(expected));
	}

	[Test]
	public void The_variable_is_declared_writable()
	{
		Assert.That(VolumeVariable.Definition.CanWrite, Is.True);
		Assert.That(VolumeVariable.Definition.ResolvedId, Is.EqualTo(VolumeVariable.Id));
		Assert.That(VolumeVariable.Definition.Name, Is.EqualTo("music_player_studio_volume"));
	}
}
