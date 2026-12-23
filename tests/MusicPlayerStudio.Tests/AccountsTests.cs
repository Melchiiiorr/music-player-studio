using System.Net;
using MacroDeck.Plugin.Testing;
using MacroDeck.Plugin.Testing.Fakes;
using MacroDeck.Sdk.ConfigFlow;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media.Audio;
using NUnit.Framework;
using Serilog;

namespace MusicPlayerStudio.Tests;

[TestFixture]
public sealed class AccountsTests
{
	[Test]
	public async Task An_expired_Spotify_sign_in_is_renewed_once_and_stored()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp()
			.On(HttpMethod.Post, SpotifyApi.TokenEndpoint, HttpStatusCode.OK,
				"""{"access_token":"access-2","token_type":"Bearer","expires_in":3600}""")
			.On(HttpMethod.Get, SpotifyApi.ApiBase + "me/player", (request, _) =>
				FakeHttp.Json(request.Headers.Authorization?.Parameter == "access-2" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
					"""{"device":{"volume_percent":20}}"""));
		var config = new FakeIntegrationConfig();
		var entry = Tiles.AddSpotify(config, Sessions.Now);
		var services = new MusicServices(Log.Logger, time, new HttpClient(http));
		await services.LoadAsync(config, CancellationToken.None);

		var volume = await services.GetVolumeAsync(MusicPlatform.Spotify, CancellationToken.None);

		Assert.That(volume, Is.EqualTo(20));
		Assert.That(http.Seen(HttpMethod.Post, "api/token"), Has.Count.EqualTo(1));
		Assert.That(http.Seen(HttpMethod.Post, "api/token")[0].Body, Does.Contain("grant_type=refresh_token").And.Contain("refresh_token=refresh-1"));
		Assert.That(await config.GetSecretAsync(entry, AccountKeys.AccessToken), Is.EqualTo("access-2"));
		Assert.That(await config.GetSecretAsync(entry, AccountKeys.RefreshToken), Is.EqualTo("refresh-1"), "kept when Spotify sends none");
	}

	[Test]
	public async Task Concurrent_callers_share_one_renewal()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		var refreshes = 0;
		using var keeper = new TokenKeeper(new OAuthTokens("old", "refresh", Sessions.Now.AddSeconds(-1)),
			async (_, _) =>
			{
				Interlocked.Increment(ref refreshes);
				await Task.Delay(30);
				return new OAuthTokens("new", string.Empty, Sessions.Now.AddHours(1));
			},
			_ => Task.CompletedTask, time);

		var tokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => keeper.GetAsync(CancellationToken.None)));

		Assert.That(tokens, Is.All.EqualTo("new"));
		Assert.That(refreshes, Is.EqualTo(1));
	}

	[Test]
	public async Task A_revoked_sign_in_reads_as_unauthorized()
	{
		var time = new ManualTimeProvider(Sessions.Now);
		using var http = new FakeHttp()
			.On(HttpMethod.Post, SpotifyApi.TokenEndpoint, HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
		var services = await Tiles.ServicesAsync(http, time, config => Tiles.AddSpotify(config, Sessions.Now.AddHours(-2)));

		var failure = Assert.ThrowsAsync<ServiceException>(() => services.GetVolumeAsync(MusicPlatform.Spotify, CancellationToken.None));

		Assert.That(failure!.Failure, Is.EqualTo(ServiceFailure.Unauthorized));
	}

	[Test]
	public async Task A_closed_desktop_app_reads_as_unreachable()
	{
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, new ManualTimeProvider(Sessions.Now), config => Tiles.AddPear(config));

		var exception = Assert.CatchAsync(() => services.GetVolumeAsync(MusicPlatform.YouTubeMusic, CancellationToken.None));

		Assert.That(ServiceMessages.FailureOf(exception!), Is.EqualTo(ServiceFailure.Unreachable));
	}

	[Test]
	public async Task Accounts_decide_what_each_platform_can_do()
	{
		using var http = new FakeHttp();
		var services = await Tiles.ServicesAsync(http, new ManualTimeProvider(Sessions.Now), config =>
		{
			Tiles.AddGoogle(config, Sessions.Now);
		});

		Assert.That(services.CanAddToPlaylist(MusicPlatform.YouTubeMusic), Is.True);
		Assert.That(services.CanControlVolume(MusicPlatform.YouTubeMusic), Is.False, "the volume needs the desktop app");
		Assert.That(services.CanAddToPlaylist(MusicPlatform.Spotify), Is.False);
		Assert.That(services.CanControlVolume(MusicPlatform.None), Is.False);
	}

	[TestCase("Spotify.exe", "Spotify", MusicPlatform.Spotify)]
	[TestCase("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", MusicPlatform.Spotify)]
	[TestCase("com.github.th-ch.youtube-music", "YouTube Music", MusicPlatform.YouTubeMusic)]
	[TestCase("Pear Desktop.exe", "Pear Desktop", MusicPlatform.YouTubeMusic)]
	[TestCase("app.ytmdesktop.ytmdesktop", "YouTube Music Desktop App", MusicPlatform.YouTubeMusic)]
	[TestCase("limusic-app.exe", "YouTube Music", MusicPlatform.YouTubeMusic)]
	[TestCase("com.limusic.desktop", "limusic", MusicPlatform.YouTubeMusic)]
	[TestCase("MSEdge", "Microsoft Edge", MusicPlatform.None)]
	[TestCase("Deezer.exe", "Deezer", MusicPlatform.None)]
	public void Apps_are_recognised_by_platform(string appId, string appName, MusicPlatform expected)
	{
		Assert.That(MusicPlatforms.Of(appId, appName), Is.EqualTo(expected));
	}
}

[TestFixture]
public sealed class AudioProcessMatcherTests
{
	[TestCase("Spotify.exe", "Spotify", "Spotify", true)]
	[TestCase("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", "Spotify", true)]
	[TestCase("com.github.th-ch.youtube-music", "YouTube Music", "YouTube Music", true)]
	[TestCase("limusic-app.exe", "YouTube Music", "limusic-app", true)]
	[TestCase("com.limusic.desktop", "YouTube Music", "limusic-app", true)]
	[TestCase("com.limusic.desktop", "YouTube Music", "YouTube Music Desktop App", false)]
	[TestCase("app.ytmdesktop.ytmdesktop", "YouTube Music Desktop App", "limusic-app", false)]
	[TestCase("Spotify.exe", "Spotify", "chrome", false)]
	[TestCase("Spotify.exe", "Spotify", "svchost", false)]
	[TestCase("Spotify.exe", "Spotify", "audiodg", false)]
	public void Processes_are_matched_to_the_app(string appId, string appName, string process, bool expected)
	{
		var keys = AudioProcessMatcher.KeysFor(appId, appName);

		Assert.That(AudioProcessMatcher.Matches(process, keys), Is.EqualTo(expected), string.Join(", ", keys));
	}
}

[TestFixture]
public sealed class AccountsConfigFlowTests
{
	[Test]
	public async Task The_flow_starts_with_the_choice_of_service()
	{
		var flow = Create(new FakeHttp(), out _);

		var result = await flow.StartAsync(new FlowContext(), CancellationToken.None);

		Assert.That(result.Kind, Is.EqualTo(ConfigFlowResultKind.Step));
		Assert.That(result.NextStep!.StepId, Is.EqualTo(AccountsConfigFlow.ServiceStep));
	}

	[Test]
	public async Task Spotify_signs_in_with_PKCE_and_stores_the_account()
	{
		using var http = new FakeHttp()
			.On(HttpMethod.Post, SpotifyApi.TokenEndpoint, HttpStatusCode.OK,
				"""{"access_token":"a1","refresh_token":"r1","expires_in":3600}""")
			.On(HttpMethod.Get, SpotifyApi.ApiBase + "me", HttpStatusCode.OK, """{"id":"mel","display_name":"Mel"}""");
		var flow = Create(http, out _);
		var context = new FlowContext();
		await flow.StartAsync(context, CancellationToken.None);

		var service = await flow.SubmitAsync(AccountsConfigFlow.ServiceStep,
			new Dictionary<string, object?> { [AccountKeys.Service] = AccountServices.Spotify }, context, CancellationToken.None);
		var external = await flow.SubmitAsync(AccountsConfigFlow.SpotifyClientStep,
			new Dictionary<string, object?> { [AccountKeys.ClientId] = "my-client" }, context, CancellationToken.None);

		Assert.That(service.NextStep!.StepId, Is.EqualTo(AccountsConfigFlow.SpotifyClientStep));
		Assert.That(external.Kind, Is.EqualTo(ConfigFlowResultKind.External));
		Assert.That(external.ExternalUrl, Does.StartWith(SpotifyApi.AuthorizeEndpoint)
			.And.Contain("client_id=my-client")
			.And.Contain("code_challenge_method=S256")
			.And.Contain("state=" + context.OAuth.State)
			.And.Contain("playlist-modify-private"));

		context.Code = "the-code";
		var done = await flow.SubmitAsync(external.ResumeStepId!, new Dictionary<string, object?>(), context, CancellationToken.None);

		Assert.That(done.Kind, Is.EqualTo(ConfigFlowResultKind.Complete));
		Assert.That(done.EntryTitle, Is.EqualTo("Spotify (Mel)"));
		Assert.That(done.Values![AccountKeys.RefreshToken].Value, Is.EqualTo("r1"));
		Assert.That(done.Values[AccountKeys.RefreshToken].IsSecret, Is.True);
		Assert.That(done.Values[AccountKeys.UserId].Value, Is.EqualTo("mel"));
		var exchange = http.Seen(HttpMethod.Post, "api/token").Single().Body;
		Assert.That(exchange, Does.Contain("code=the-code").And.Contain("code_verifier=").And.Contain("client_id=my-client"));
	}

	[Test]
	public async Task A_missing_client_id_is_asked_again()
	{
		var flow = Create(new FakeHttp(), out _);
		var context = new FlowContext();

		var result = await flow.SubmitAsync(AccountsConfigFlow.SpotifyClientStep,
			new Dictionary<string, object?> { [AccountKeys.ClientId] = " " }, context, CancellationToken.None);

		Assert.That(result.Kind, Is.EqualTo(ConfigFlowResultKind.Error));
		Assert.That(result.FieldErrors, Does.ContainKey(AccountKeys.ClientId));
	}

	[Test]
	public async Task Pear_Desktop_is_connected_with_the_token_it_grants()
	{
		using var http = new FakeHttp()
			.On(HttpMethod.Post, "http://127.0.0.1:26538/auth/", HttpStatusCode.OK, """{"accessToken":"pear-123"}""");
		var flow = Create(http, out _);
		var context = new FlowContext();

		var result = await flow.SubmitAsync(AccountsConfigFlow.PearStep,
			new Dictionary<string, object?> { [AccountKeys.Host] = "127.0.0.1", [AccountKeys.Port] = 26538d }, context,
			CancellationToken.None);

		Assert.That(result.Kind, Is.EqualTo(ConfigFlowResultKind.Complete), result.ErrorMessage.ToString());
		Assert.That(result.Values![AccountKeys.Token].Value, Is.EqualTo("pear-123"));
		Assert.That(result.Values[AccountKeys.Service].Value, Is.EqualTo(AccountServices.Pear));
	}

	[Test]
	public async Task A_closed_Pear_Desktop_is_explained()
	{
		var flow = Create(new FakeHttp(), out _);

		var result = await flow.SubmitAsync(AccountsConfigFlow.PearStep, new Dictionary<string, object?>(), new FlowContext(),
			CancellationToken.None);

		Assert.That(result.Kind, Is.EqualTo(ConfigFlowResultKind.Error));
		Assert.That(Rendered.Resolve(result.ErrorMessage), Does.Contain("127.0.0.1:26538"));
	}

	private static AccountsConfigFlow Create(FakeHttp http, out MusicServices services)
	{
		var time = new ManualTimeProvider(Sessions.Now);
		services = new MusicServices(Log.Logger, time, new HttpClient(http));
		return new AccountsConfigFlow(services, time, Log.Logger);
	}

	private sealed class FlowContext : IConfigFlowContext
	{
		public string? Code { get; set; }

		public IOAuthSession OAuth => new Session(this);

		private sealed class Session(FlowContext owner) : IOAuthSession
		{
			public string RedirectUri => "http://127.0.0.1:8191/api/integrations/oauth/callback";

			public string State => "state-xyz";

			public string? AuthorizationCode => owner.Code;
		}
	}
}
