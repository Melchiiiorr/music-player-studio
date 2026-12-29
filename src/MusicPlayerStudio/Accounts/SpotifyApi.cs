using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace MusicPlayerStudio.Accounts;

/// <summary>
/// The few Spotify Web API calls the widgets need, as they stand after Spotify's February 2026 changes: playlist
/// items are added through <c>POST /playlists/{id}/items</c>. A Development Mode app needs its owner to have
/// Premium, which the volume endpoint needs anyway.
/// </summary>
public sealed class SpotifyApi
{
	public const string AuthorizeEndpoint = "https://accounts.spotify.com/authorize";
	public const string TokenEndpoint = "https://accounts.spotify.com/api/token";
	public const string ApiBase = "https://api.spotify.com/v1/";

	public static readonly IReadOnlyList<string> Scopes =
	[
		"user-read-playback-state", "user-modify-playback-state", "user-read-currently-playing",
		"playlist-read-private", "playlist-read-collaborative", "playlist-modify-private", "playlist-modify-public"
	];

	private const int MaxPlaylists = 300;

	/// <summary>Longer playlists are only read this far: Spotify gives 100 tracks a request.</summary>
	private const int MaxPlaylistItems = 2000;

	private readonly HttpJson _http;
	private readonly TokenKeeper? _tokens;
	private readonly TimeProvider _time;

	public SpotifyApi(HttpJson http, TokenKeeper? tokens, TimeProvider time)
	{
		_http = http;
		_tokens = tokens;
		_time = time;
	}

	public static string AuthorizeUrl(string clientId, string redirectUri, string state, string codeChallenge)
	{
		var query = new Dictionary<string, string>
		{
			["client_id"] = clientId,
			["response_type"] = "code",
			["redirect_uri"] = redirectUri,
			["state"] = state,
			["scope"] = string.Join(' ', Scopes),
			["code_challenge_method"] = "S256",
			["code_challenge"] = codeChallenge
		};
		return AuthorizeEndpoint + "?" + string.Join('&',
			query.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
	}

	public Task<OAuthTokens> ExchangeCodeAsync(
		string clientId,
		string code,
		string redirectUri,
		string verifier,
		CancellationToken cancellationToken)
	{
		return TokenRequestAsync(new Dictionary<string, string>
		{
			["grant_type"] = "authorization_code",
			["code"] = code,
			["redirect_uri"] = redirectUri,
			["client_id"] = clientId,
			["code_verifier"] = verifier
		}, cancellationToken);
	}

	public Task<OAuthTokens> RefreshAsync(string clientId, string refreshToken, CancellationToken cancellationToken)
	{
		return TokenRequestAsync(new Dictionary<string, string>
		{
			["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["client_id"] = clientId
		}, cancellationToken);
	}

	/// <summary>The account's id and display name.</summary>
	public async Task<(string Id, string Name)> GetMeAsync(CancellationToken cancellationToken)
	{
		using var document = await GetJsonAsync("me", cancellationToken).ConfigureAwait(false);
		var root = document!.RootElement;
		var id = HttpJson.Text(root, "id") ?? string.Empty;
		return (id, HttpJson.Text(root, "display_name") is { Length: > 0 } name ? name : id);
	}

	/// <summary>The playlists the account may add to: its own and the collaborative ones.</summary>
	public async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(string userId, CancellationToken cancellationToken)
	{
		var playlists = new List<PlaylistInfo>();
		for (var offset = 0; offset < MaxPlaylists; offset += 50)
		{
			using var document = await GetJsonAsync(
					string.Create(CultureInfo.InvariantCulture, $"me/playlists?limit=50&offset={offset}"),
					cancellationToken)
				.ConfigureAwait(false);
			var root = document!.RootElement;
			var items = HttpJson.Child(root, "items");
			if (items.ValueKind != JsonValueKind.Array)
			{
				break;
			}

			foreach (var item in items.EnumerateArray())
			{
				var id = HttpJson.Text(item, "id");
				var name = HttpJson.Text(item, "name");
				if (string.IsNullOrEmpty(id) || name is null)
				{
					continue;
				}

				var owner = HttpJson.Text(HttpJson.Child(item, "owner"), "id");
				var collaborative = HttpJson.Child(item, "collaborative").ValueKind == JsonValueKind.True;
				if (!collaborative && !string.Equals(owner, userId, StringComparison.Ordinal))
				{
					continue;
				}

				// "items" since February 2026, "tracks" before; absent for playlists the user only follows.
				var count = HttpJson.Number(HttpJson.Child(item, "items"), "total")
					?? HttpJson.Number(HttpJson.Child(item, "tracks"), "total");
				playlists.Add(new PlaylistInfo(id, name, count));
			}

			if (HttpJson.Child(root, "next").ValueKind != JsonValueKind.String)
			{
				break;
			}
		}

		return playlists;
	}

	/// <summary>The Spotify URI of what plays on the account, or <c>null</c> when nothing does.</summary>
	public async Task<string?> GetCurrentItemUriAsync(CancellationToken cancellationToken)
	{
		using var document = await GetJsonAsync("me/player/currently-playing?additional_types=episode", cancellationToken)
			.ConfigureAwait(false);
		if (document is null)
		{
			return null;
		}

		var uri = HttpJson.Text(HttpJson.Child(document.RootElement, "item"), "uri");
		return uri is not null && (uri.StartsWith("spotify:track:", StringComparison.Ordinal)
			|| uri.StartsWith("spotify:episode:", StringComparison.Ordinal))
			? uri
			: null;
	}

	/// <summary>The URIs of what a playlist holds.</summary>
	public async Task<IReadOnlySet<string>> GetPlaylistUrisAsync(string playlistId, CancellationToken cancellationToken)
	{
		var uris = new HashSet<string>(StringComparer.Ordinal);
		for (var offset = 0; offset < MaxPlaylistItems; offset += 100)
		{
			using var document = await GetJsonAsync("playlists/" + Uri.EscapeDataString(playlistId)
					+ string.Create(CultureInfo.InvariantCulture, $"/items?limit=100&offset={offset}"), cancellationToken)
				.ConfigureAwait(false);
			var root = document!.RootElement;
			var items = HttpJson.Child(root, "items");
			if (items.ValueKind != JsonValueKind.Array)
			{
				break;
			}

			foreach (var entry in items.EnumerateArray())
			{
				// "item" since February 2026, "track" before.
				if ((HttpJson.Text(HttpJson.Child(entry, "item"), "uri") ?? HttpJson.Text(HttpJson.Child(entry, "track"), "uri")) is { } uri)
				{
					uris.Add(uri);
				}
			}

			if (HttpJson.Child(root, "next").ValueKind != JsonValueKind.String)
			{
				break;
			}
		}

		return uris;
	}

	public async Task AddAsync(string playlistId, string itemUri, CancellationToken cancellationToken)
	{
		using var response = await AuthorizedAsync(token =>
			{
				var request = new HttpRequestMessage(HttpMethod.Post,
					ApiBase + "playlists/" + Uri.EscapeDataString(playlistId) + "/items")
				{
					Content = HttpJson.Json(new { uris = new[] { itemUri } })
				};
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
				return request;
			}, cancellationToken)
			.ConfigureAwait(false);
		await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>The active device's volume, or <c>null</c> when no device is active or it has no volume.</summary>
	public async Task<int?> GetVolumeAsync(CancellationToken cancellationToken)
	{
		using var document = await GetJsonAsync("me/player", cancellationToken).ConfigureAwait(false);
		return document is null ? null : HttpJson.Number(HttpJson.Child(document.RootElement, "device"), "volume_percent");
	}

	public async Task SetVolumeAsync(int percent, CancellationToken cancellationToken)
	{
		var value = Math.Clamp(percent, 0, 100);
		using var response = await AuthorizedAsync(token =>
			{
				var request = new HttpRequestMessage(HttpMethod.Put,
					string.Create(CultureInfo.InvariantCulture, $"{ApiBase}me/player/volume?volume_percent={value}"))
				{
					Content = new StringContent(string.Empty)
				};
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
				return request;
			}, cancellationToken)
			.ConfigureAwait(false);
		await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>The JSON a GET returns, or <c>null</c> for 204 No Content (nothing playing, no device).</summary>
	private async Task<JsonDocument?> GetJsonAsync(string path, CancellationToken cancellationToken)
	{
		using var response = await AuthorizedAsync(token =>
			{
				var request = new HttpRequestMessage(HttpMethod.Get, ApiBase + path);
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
				return request;
			}, cancellationToken)
			.ConfigureAwait(false);

		if (response.StatusCode == HttpStatusCode.NoContent)
		{
			return null;
		}

		await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
		return await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
	}

	private async Task<HttpResponseMessage> AuthorizedAsync(
		Func<string, HttpRequestMessage> build,
		CancellationToken cancellationToken)
	{
		if (_tokens is null)
		{
			throw new ServiceException(ServiceFailure.NotConnected, "No Spotify account is connected.");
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

	private async Task<OAuthTokens> TokenRequestAsync(
		Dictionary<string, string> form,
		CancellationToken cancellationToken)
	{
		using var response = await _http.SendAsync(
				() => new HttpRequestMessage(HttpMethod.Post, TokenEndpoint) { Content = new FormUrlEncodedContent(form) },
				cancellationToken)
			.ConfigureAwait(false);
		using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var root = document.RootElement;
		if (!response.IsSuccessStatusCode)
		{
			var error = HttpJson.Text(root, "error") ?? response.StatusCode.ToString();
			throw new ServiceException(
				error is "invalid_grant" or "invalid_client" ? ServiceFailure.Unauthorized : ServiceFailure.Rejected,
				"Spotify refused the sign-in: " + error);
		}

		var access = HttpJson.Text(root, "access_token") ?? string.Empty;
		var refresh = HttpJson.Text(root, "refresh_token") ?? string.Empty;
		var expiresIn = HttpJson.Number(root, "expires_in") ?? 3600;
		return new OAuthTokens(access, refresh, _time.GetUtcNow().AddSeconds(expiresIn));
	}

	private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		if (response.IsSuccessStatusCode)
		{
			return;
		}

		string? reason = null;
		string? message = null;
		try
		{
			using var document = await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
			var error = HttpJson.Child(document.RootElement, "error");
			reason = HttpJson.Text(error, "reason");
			message = HttpJson.Text(error, "message");
		}
		catch (JsonException)
		{
		}

		var failure = (response.StatusCode, reason) switch
		{
			(_, "PREMIUM_REQUIRED") => ServiceFailure.PremiumRequired,
			(_, "NO_ACTIVE_DEVICE") => ServiceFailure.NoActiveDevice,
			(HttpStatusCode.NotFound, _) when message?.Contains("device", StringComparison.OrdinalIgnoreCase) == true
				=> ServiceFailure.NoActiveDevice,
			(HttpStatusCode.Unauthorized, _) => ServiceFailure.Unauthorized,
			(HttpStatusCode.TooManyRequests, _) => ServiceFailure.QuotaExceeded,
			_ => ServiceFailure.Rejected
		};
		throw new ServiceException(failure,
			$"Spotify answered {(int)response.StatusCode} {reason ?? message ?? response.ReasonPhrase}");
	}
}
