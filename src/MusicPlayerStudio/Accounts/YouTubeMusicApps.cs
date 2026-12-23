using System.Globalization;
using System.Net;
using System.Text.Json;

namespace MusicPlayerStudio.Accounts;

/// <summary>The video the YouTube Music desktop app plays.</summary>
public sealed record YouTubeMusicTrack(string VideoId, string Title);

/// <summary>A YouTube Music desktop app's local API: the in-app volume and the exact video playing.</summary>
public interface IYouTubeMusicApp
{
	string Name { get; }

	Task<int?> GetVolumeAsync(CancellationToken cancellationToken);

	Task SetVolumeAsync(int percent, CancellationToken cancellationToken);

	/// <summary>The video playing. <paramref name="expectedTitle" /> is the title Windows shows, so that a state read
	/// just before the track changed is not taken for the current one.</summary>
	Task<YouTubeMusicTrack?> GetCurrentAsync(string expectedTitle, CancellationToken cancellationToken);
}

/// <summary>
/// Pear Desktop (formerly th-ch YouTube Music) through its API Server plugin: <c>POST /auth/{id}</c> asks the
/// app, which shows an Allow dialog, for a token; the API then takes it as a Bearer token.
/// </summary>
public sealed class PearApi : IYouTubeMusicApp
{
	public const int DefaultPort = 26538;
	public const string ClientId = "macro-deck-music-player-studio";

	private readonly HttpJson _http;
	private readonly Uri _base;
	private readonly string _token;

	public PearApi(HttpJson http, string host, int port, string token)
	{
		_http = http;
		_base = BaseUri(host, port);
		_token = token;
	}

	public string Name => "Pear Desktop";

	public static Uri BaseUri(string host, int port)
	{
		return new UriBuilder(Uri.UriSchemeHttp, string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim(),
			port is > 0 and <= 65535 ? port : DefaultPort).Uri;
	}

	/// <summary>Asks the app for a token; the user clicks Allow in the app. Throws when they refuse.</summary>
	public static async Task<string> RequestTokenAsync(HttpJson http, string host, int port, CancellationToken cancellationToken)
	{
		var uri = new Uri(BaseUri(host, port), "auth/" + Uri.EscapeDataString(ClientId));
		using var response = await http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, uri), cancellationToken,
				HttpJson.ApprovalTimeout)
			.ConfigureAwait(false);
		if (response.StatusCode == HttpStatusCode.Forbidden)
		{
			throw new ServiceException(ServiceFailure.Rejected, "Pear Desktop refused the connection.");
		}

		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceException(ServiceFailure.Unreachable, $"Pear Desktop answered {(int)response.StatusCode}.");
		}

		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		return HttpJson.Text(document.RootElement, "accessToken")
			?? throw new ServiceException(ServiceFailure.Rejected, "Pear Desktop sent no token.");
	}

	public async Task<int?> GetVolumeAsync(CancellationToken cancellationToken)
	{
		using var document = await GetAsync("api/v1/volume", cancellationToken).ConfigureAwait(false);
		return document is null ? null : HttpJson.Number(document.RootElement, "state");
	}

	public async Task SetVolumeAsync(int percent, CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(() => Authorized(HttpMethod.Post, "api/v1/volume",
				HttpJson.Json(new { volume = Math.Clamp(percent, 0, 100) })), cancellationToken)
			.ConfigureAwait(false);
		Ensure(response);
	}

	public async Task<YouTubeMusicTrack?> GetCurrentAsync(string expectedTitle, CancellationToken cancellationToken)
	{
		using var document = await GetAsync("api/v1/song", cancellationToken).ConfigureAwait(false);
		if (document is null)
		{
			return null;
		}

		var videoId = HttpJson.Text(document.RootElement, "videoId");
		return string.IsNullOrEmpty(videoId)
			? null
			: new YouTubeMusicTrack(videoId, HttpJson.Text(document.RootElement, "title") ?? string.Empty);
	}

	private async Task<JsonDocument?> GetAsync(string path, CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(() => Authorized(HttpMethod.Get, path, null), cancellationToken)
			.ConfigureAwait(false);
		if (response.StatusCode == HttpStatusCode.NoContent)
		{
			return null;
		}

		Ensure(response);
		return await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
	}

	private HttpRequestMessage Authorized(HttpMethod method, string path, HttpContent? content)
	{
		var request = new HttpRequestMessage(method, new Uri(_base, path)) { Content = content };
		if (_token.Length > 0)
		{
			request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _token);
		}

		return request;
	}

	private static void Ensure(HttpResponseMessage response)
	{
		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceException(
				response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
					? ServiceFailure.Unauthorized
					: ServiceFailure.Rejected,
				$"Pear Desktop answered {(int)response.StatusCode}.");
		}
	}
}

/// <summary>
/// YouTube Music Desktop App (YTMDesktop) through its Companion Server: a code is requested, the user approves
/// it in the app, and the token that comes back is sent raw in the Authorization header. Limusic serves the same API
/// on the same port. Both answer one state request per <see cref="StateSpacing" />, so each answer is shared by the
/// volume and the track until the next one is allowed.
/// </summary>
#pragma warning disable CA1001 // The semaphore holds nothing to release: its wait handle is never asked for.
public sealed class YtmDesktopApi : IYouTubeMusicApp
#pragma warning restore CA1001
{
	public const int DefaultPort = 9863;
	public const string AppId = "musicplayerstudio";
	public const string AppName = "Music Player Studio";

	private readonly HttpJson _http;
	private readonly Uri _base;
	private readonly string _token;
	private readonly TimeProvider _time;
	private readonly SemaphoreSlim _reading = new(1, 1);
	private PlayerState? _last;

	/// <summary>The servers allow one state request every 5 s; a little more keeps clear of the edge.</summary>
	internal static readonly TimeSpan StateSpacing = TimeSpan.FromSeconds(5.2);

	public YtmDesktopApi(HttpJson http, string host, int port, string token, TimeProvider? time = null)
	{
		_time = time ?? TimeProvider.System;
		_http = http;
		_base = BaseUri(host, port);
		_token = token;
	}

	public string Name => "YouTube Music Desktop";

	public static Uri BaseUri(string host, int port)
	{
		return new UriBuilder(Uri.UriSchemeHttp, string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim(),
			port is > 0 and <= 65535 ? port : DefaultPort).Uri;
	}

	public static async Task<string> RequestCodeAsync(
		HttpJson http,
		string host,
		int port,
		string appVersion,
		CancellationToken cancellationToken)
	{
		var uri = new Uri(BaseUri(host, port), "api/v1/auth/requestcode");
		using var response = await http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, uri)
			{
				Content = HttpJson.Json(new { appId = AppId, appName = AppName, appVersion })
			}, cancellationToken)
			.ConfigureAwait(false);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceException(ServiceFailure.Rejected,
				"YouTube Music Desktop refused: " + (HttpJson.Text(document.RootElement, "code")
					?? HttpJson.Text(document.RootElement, "message") ?? response.StatusCode.ToString()));
		}

		return HttpJson.Text(document.RootElement, "code")
			?? throw new ServiceException(ServiceFailure.Rejected, "YouTube Music Desktop sent no code.");
	}

	/// <summary>Waits for the user to approve <paramref name="code" /> in the app (the server holds the request
	/// open meanwhile) and returns the token.</summary>
	public static async Task<string> RequestTokenAsync(
		HttpJson http,
		string host,
		int port,
		string code,
		CancellationToken cancellationToken)
	{
		var uri = new Uri(BaseUri(host, port), "api/v1/auth/request");
		using var response = await http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, uri)
			{
				Content = HttpJson.Json(new { appId = AppId, code })
			}, cancellationToken, HttpJson.ApprovalTimeout)
			.ConfigureAwait(false);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceException(ServiceFailure.Rejected,
				"YouTube Music Desktop did not approve: " + (HttpJson.Text(document.RootElement, "code")
					?? response.StatusCode.ToString()));
		}

		return HttpJson.Text(document.RootElement, "token")
			?? throw new ServiceException(ServiceFailure.Rejected, "YouTube Music Desktop sent no token.");
	}

	public async Task<int?> GetVolumeAsync(CancellationToken cancellationToken)
	{
		return (await StateAsync(null, cancellationToken).ConfigureAwait(false)).Volume;
	}

	public async Task SetVolumeAsync(int percent, CancellationToken cancellationToken)
	{
		var volume = Math.Clamp(percent, 0, 100);
		using var response = await _http.SendAsync(() => Authorized(HttpMethod.Post, "api/v1/command",
				HttpJson.Json(new { command = "setVolume", data = volume })), cancellationToken)
			.ConfigureAwait(false);
		Ensure(response);

		// The state kept from before would move the slider back until the next one may be read.
		if (Volatile.Read(ref _last) is { } last)
		{
			Volatile.Write(ref _last, last with { Volume = volume });
		}
	}

	public async Task<YouTubeMusicTrack?> GetCurrentAsync(string expectedTitle, CancellationToken cancellationToken)
	{
		return (await StateAsync(expectedTitle, cancellationToken).ConfigureAwait(false)).Track;
	}

	/// <summary>The app's state, read again only once the server allows it. A kept state that names another track than
	/// <paramref name="expectedTitle" /> is out of date: that one waits for a new reading.</summary>
	private async Task<PlayerState> StateAsync(string? expectedTitle, CancellationToken cancellationToken)
	{
		await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			if (Volatile.Read(ref _last) is { } last && StateSpacing - _time.GetElapsedTime(last.At) is var left
				&& left > TimeSpan.Zero)
			{
				if (string.IsNullOrWhiteSpace(expectedTitle)
					|| string.Equals(last.Track?.Title.Trim(), expectedTitle.Trim(), StringComparison.OrdinalIgnoreCase))
				{
					return last;
				}

				await Task.Delay(left, _time, cancellationToken).ConfigureAwait(false);
			}

			PlayerState state;
			try
			{
				state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (ServiceException exception) when (exception.Failure == ServiceFailure.QuotaExceeded)
			{
				// Read moments ago by this plugin before it restarted: the next one is allowed after the spacing.
				await Task.Delay(StateSpacing, _time, cancellationToken).ConfigureAwait(false);
				state = await ReadStateAsync(cancellationToken).ConfigureAwait(false);
			}

			Volatile.Write(ref _last, state);
			return state;
		}
		finally
		{
			_reading.Release();
		}
	}

	private async Task<PlayerState> ReadStateAsync(CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(() => Authorized(HttpMethod.Get, "api/v1/state", null), cancellationToken)
			.ConfigureAwait(false);
		Ensure(response);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var video = HttpJson.Child(document.RootElement, "video");
		var id = HttpJson.Text(video, "id");
		return new PlayerState(_time.GetTimestamp(),
			HttpJson.Number(HttpJson.Child(document.RootElement, "player"), "volume"),
			string.IsNullOrEmpty(id) ? null : new YouTubeMusicTrack(id, HttpJson.Text(video, "title") ?? string.Empty));
	}

	private sealed record PlayerState(long At, int? Volume, YouTubeMusicTrack? Track);

	private HttpRequestMessage Authorized(HttpMethod method, string path, HttpContent? content)
	{
		var request = new HttpRequestMessage(method, new Uri(_base, path)) { Content = content };
		request.Headers.TryAddWithoutValidation("Authorization", _token);
		return request;
	}

	private static void Ensure(HttpResponseMessage response)
	{
		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceException(
				response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
					? ServiceFailure.Unauthorized
					: ServiceFailure.Rejected,
				string.Create(CultureInfo.InvariantCulture,
					$"YouTube Music Desktop answered {(int)response.StatusCode}."));
		}
	}
}
