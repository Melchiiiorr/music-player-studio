using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace MusicPlayerStudio.Accounts;

/// <summary>A device code to show the user: they open <see cref="VerificationUrl" /> and type <see cref="UserCode" />.</summary>
public sealed record GoogleDeviceCode(string DeviceCode, string UserCode, string VerificationUrl, TimeSpan ExpiresIn, TimeSpan Interval);

public enum GooglePollStatus
{
	Success,
	Pending,
	SlowDown,
	Denied,
	Expired,
	Rejected
}

/// <summary>
/// The YouTube Data API calls behind YouTube Music playlists: a YouTube Music playlist is a YouTube playlist, so
/// listing the account's playlists and inserting a video into one is what "add to playlist" does in the app. The
/// sign-in is Google's device flow, the same as Macro Deck's own YouTube integration, with a client of the type
/// "TVs and Limited Input devices".
/// </summary>
public sealed class GoogleApi
{
	public const string DeviceCodeEndpoint = "https://oauth2.googleapis.com/device/code";
	public const string TokenEndpoint = "https://oauth2.googleapis.com/token";
	public const string ApiBase = "https://www.googleapis.com/youtube/v3/";
	public const string Scope = "https://www.googleapis.com/auth/youtube";

	private const int MaxPlaylists = 300;

	private readonly HttpJson _http;
	private readonly TokenKeeper? _tokens;
	private readonly TimeProvider _time;

	public GoogleApi(HttpJson http, TokenKeeper? tokens, TimeProvider time)
	{
		_http = http;
		_tokens = tokens;
		_time = time;
	}

	public async Task<GoogleDeviceCode> RequestDeviceCodeAsync(string clientId, CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, DeviceCodeEndpoint)
			{
				Content = new FormUrlEncodedContent(new Dictionary<string, string>
				{
					["client_id"] = clientId, ["scope"] = Scope
				})
			}, cancellationToken)
			.ConfigureAwait(false);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var root = document.RootElement;
		if (!response.IsSuccessStatusCode)
		{
			throw new ServiceException(ServiceFailure.Rejected,
				"Google refused the client: " + (HttpJson.Text(root, "error") ?? response.StatusCode.ToString()));
		}

		return new GoogleDeviceCode(
			HttpJson.Text(root, "device_code") ?? string.Empty,
			HttpJson.Text(root, "user_code") ?? string.Empty,
			HttpJson.Text(root, "verification_url") ?? HttpJson.Text(root, "verification_uri")
			?? "https://www.google.com/device",
			TimeSpan.FromSeconds(HttpJson.Number(root, "expires_in") ?? 1800),
			TimeSpan.FromSeconds(Math.Max(HttpJson.Number(root, "interval") ?? 5, 1)));
	}

	public async Task<(GooglePollStatus Status, OAuthTokens? Tokens)> PollAsync(
		string clientId,
		string clientSecret,
		string deviceCode,
		CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
			{
				Content = new FormUrlEncodedContent(new Dictionary<string, string>
				{
					["client_id"] = clientId,
					["client_secret"] = clientSecret,
					["device_code"] = deviceCode,
					["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
				})
			}, cancellationToken)
			.ConfigureAwait(false);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var root = document.RootElement;
		if (response.IsSuccessStatusCode)
		{
			return (GooglePollStatus.Success, ReadTokens(root, null));
		}

		return (HttpJson.Text(root, "error") switch
		{
			"authorization_pending" => GooglePollStatus.Pending,
			"slow_down" => GooglePollStatus.SlowDown,
			"access_denied" => GooglePollStatus.Denied,
			"expired_token" => GooglePollStatus.Expired,
			_ => GooglePollStatus.Rejected
		}, null);
	}

	public async Task<OAuthTokens> RefreshAsync(
		string clientId,
		string clientSecret,
		string refreshToken,
		CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
			{
				Content = new FormUrlEncodedContent(new Dictionary<string, string>
				{
					["client_id"] = clientId,
					["client_secret"] = clientSecret,
					["refresh_token"] = refreshToken,
					["grant_type"] = "refresh_token"
				})
			}, cancellationToken)
			.ConfigureAwait(false);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		if (!response.IsSuccessStatusCode)
		{
			var error = HttpJson.Text(document.RootElement, "error") ?? response.StatusCode.ToString();
			throw new ServiceException(
				error is "invalid_grant" or "invalid_client" or "unauthorized_client"
					? ServiceFailure.Unauthorized
					: ServiceFailure.Rejected,
				"Google refused to renew the sign-in: " + error);
		}

		return ReadTokens(document.RootElement, refreshToken);
	}

	/// <summary>The YouTube channel behind the account, for naming the entry.</summary>
	public async Task<string?> GetChannelTitleAsync(CancellationToken cancellationToken)
	{
		using var document = await GetJsonAsync("channels?part=snippet&mine=true", cancellationToken).ConfigureAwait(false);
		var items = HttpJson.Child(document.RootElement, "items");
		return items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
			? HttpJson.Text(HttpJson.Child(items[0], "snippet"), "title")
			: null;
	}

	public async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken cancellationToken)
	{
		var playlists = new List<PlaylistInfo>();
		string? page = null;
		do
		{
			var path = "playlists?part=snippet,contentDetails&mine=true&maxResults=50"
				+ (page is null ? string.Empty : "&pageToken=" + Uri.EscapeDataString(page));
			using var document = await GetJsonAsync(path, cancellationToken).ConfigureAwait(false);
			var root = document.RootElement;
			var items = HttpJson.Child(root, "items");
			if (items.ValueKind == JsonValueKind.Array)
			{
				foreach (var item in items.EnumerateArray())
				{
					var id = HttpJson.Text(item, "id");
					var title = HttpJson.Text(HttpJson.Child(item, "snippet"), "title");
					if (!string.IsNullOrEmpty(id) && title is not null)
					{
						playlists.Add(new PlaylistInfo(id, title,
							HttpJson.Number(HttpJson.Child(item, "contentDetails"), "itemCount")));
					}
				}
			}

			page = HttpJson.Text(root, "nextPageToken");
		}
		while (page is not null && playlists.Count < MaxPlaylists);

		return playlists;
	}

	/// <summary>Whether the playlist holds this exact video. Costs 1 unit of the project's 10,000 a day, however long
	/// the playlist is.</summary>
	public async Task<bool> ContainsAsync(string playlistId, string videoId, CancellationToken cancellationToken)
	{
		using var document = await GetJsonAsync("playlistItems?part=id&maxResults=1&playlistId=" + Uri.EscapeDataString(playlistId)
				+ "&videoId=" + Uri.EscapeDataString(videoId), cancellationToken)
			.ConfigureAwait(false);
		var items = HttpJson.Child(document.RootElement, "items");
		return items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0;
	}

	public async Task AddAsync(string playlistId, string videoId, CancellationToken cancellationToken)
	{
		var body = new
		{
			snippet = new { playlistId, resourceId = new { kind = "youtube#video", videoId } }
		};
		using var response = await AuthorizedAsync(token =>
			{
				var request = new HttpRequestMessage(HttpMethod.Post, ApiBase + "playlistItems?part=snippet")
				{
					Content = HttpJson.Json(body)
				};
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
				return request;
			}, cancellationToken)
			.ConfigureAwait(false);
		await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	/// The video a search for <paramref name="title" /> by <paramref name="artist" /> finds first, among music
	/// videos. Only used when no YouTube Music desktop app is connected to name the exact video; costs 100 units
	/// of the project's 10,000 a day.
	/// </summary>
	public async Task<string?> SearchVideoAsync(string title, string artist, CancellationToken cancellationToken)
	{
		var query = Uri.EscapeDataString((title + " " + artist).Trim());
		using var document = await GetJsonAsync(
				"search?part=snippet&type=video&videoCategoryId=10&maxResults=1&q=" + query,
				cancellationToken)
			.ConfigureAwait(false);
		var items = HttpJson.Child(document.RootElement, "items");
		return items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
			? HttpJson.Text(HttpJson.Child(items[0], "id"), "videoId")
			: null;
	}

	private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken)
	{
		using var response = await AuthorizedAsync(token =>
			{
				var request = new HttpRequestMessage(HttpMethod.Get, ApiBase + path);
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
				return request;
			}, cancellationToken)
			.ConfigureAwait(false);
		await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
		return await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
	}

	private async Task<HttpResponseMessage> AuthorizedAsync(
		Func<string, HttpRequestMessage> build,
		CancellationToken cancellationToken)
	{
		if (_tokens is null)
		{
			throw new ServiceException(ServiceFailure.NotConnected, "No Google account is connected.");
		}

		var token = await _tokens.GetAsync(cancellationToken).ConfigureAwait(false);
		var response = await _http.SendAsync(() => build(token), cancellationToken).ConfigureAwait(false);
		if (response.StatusCode != HttpStatusCode.Unauthorized)
		{
			return response;
		}

		response.Dispose();
		var fresh = await _tokens.RefreshAsync(token, cancellationToken).ConfigureAwait(false);
		return await _http.SendAsync(() => build(fresh), cancellationToken).ConfigureAwait(false);
	}

	private OAuthTokens ReadTokens(JsonElement root, string? previousRefresh)
	{
		return new OAuthTokens(
			HttpJson.Text(root, "access_token") ?? string.Empty,
			HttpJson.Text(root, "refresh_token") ?? previousRefresh ?? string.Empty,
			_time.GetUtcNow().AddSeconds(HttpJson.Number(root, "expires_in") ?? 3600));
	}

	private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		if (response.IsSuccessStatusCode)
		{
			return;
		}

		string? reason = null;
		try
		{
			using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
			var errors = HttpJson.Child(HttpJson.Child(document.RootElement, "error"), "errors");
			if (errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
			{
				reason = HttpJson.Text(errors[0], "reason");
			}
		}
		catch (JsonException)
		{
		}

		var failure = (response.StatusCode, reason) switch
		{
			(_, "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded") => ServiceFailure.QuotaExceeded,
			(_, "videoNotFound") => ServiceFailure.TrackNotFound,
			(HttpStatusCode.Unauthorized, _) => ServiceFailure.Unauthorized,
			_ => ServiceFailure.Rejected
		};
		throw new ServiceException(failure, $"YouTube answered {(int)response.StatusCode} {reason ?? response.ReasonPhrase}");
	}
}
