using System.Globalization;
using System.Net;
using System.Text.Json;

namespace MusicPlayerStudio.Accounts;

/// <summary>A sign-in waiting for its code to be accepted in Jellyfin.</summary>
public sealed record JellyfinQuickConnect(string Server, string Code, string Secret);

/// <summary>Where Jellyfin Desktop is in its track, as the server last heard.</summary>
/// <param name="Poster">The server path of the series' or film's poster; <c>null</c> for music, whose own cover the app
/// already gives.</param>
public sealed record JellyfinPlayback(TimeSpan Position, TimeSpan? Duration, bool Paused, string? Poster = null);

public sealed record JellyfinLogin(string Token, string UserId, string UserName);

/// <summary>
/// The Jellyfin server the desktop app plays from. Jellyfin Desktop has no API of its own, but the server knows
/// what each of its apps plays, passes them commands, and holds the playlists. Signed in with Quick Connect: the
/// user accepts a code in Jellyfin, so no password is asked for.
/// </summary>
public sealed class JellyfinApi
{
	/// <summary>How long a volume just set stands before the server's own is believed: the app reports it back a
	/// moment later.</summary>
	internal static readonly TimeSpan VolumeSettle = TimeSpan.FromSeconds(4);

	private static readonly TimeSpan _sessionCache = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan _trackRetry = TimeSpan.FromMilliseconds(500);
	private const int TrackAttempts = 6;

	private readonly HttpJson _http;
	private readonly TimeProvider _time;
	private readonly string _server;
	private readonly string _token;
	private readonly string _userId;
	private readonly string _deviceId;
	private readonly Lock _gate = new();
	private (string Id, DateTimeOffset At)? _session;
	private (int Volume, DateTimeOffset At)? _set;

	public JellyfinApi(HttpJson http, string server, string token, string userId, string deviceId, TimeProvider time)
	{
		_http = http;
		_server = server;
		_token = token;
		_userId = userId;
		_deviceId = deviceId;
		_time = time;
	}

	// ---- Signing in -------------------------------------------------------------------------------------------

	/// <summary>The server's base address from what the user typed: <c>192.168.1.10:8096</c>, a full URL, or the
	/// web page's address. <c>null</c> when it is none of these.</summary>
	public static string? NormalizeServer(string? text)
	{
		var address = (text ?? string.Empty).Trim();
		if (address.Length == 0)
		{
			return null;
		}

		if (!address.Contains("://", StringComparison.Ordinal))
		{
			address = "http://" + address;
		}

		if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
		{
			return null;
		}

		var path = uri.AbsolutePath;
		var web = path.IndexOf("/web", StringComparison.OrdinalIgnoreCase);
		if (web >= 0 && (web + 4 == path.Length || path[web + 4] == '/'))
		{
			path = path[..web];
		}

		return uri.GetLeftPart(UriPartial.Authority) + path.TrimEnd('/');
	}

	/// <exception cref="ServiceException"><see cref="ServiceFailure.Unauthorized" /> when Quick Connect is off.</exception>
	public static async Task<JellyfinQuickConnect> StartQuickConnectAsync(HttpJson http, string server, string deviceId,
		CancellationToken cancellationToken)
	{
		// Also follows a redirection to https, which a POST would not survive.
		using (var info = await http.SendAsync(() => Request(HttpMethod.Get, server + "/System/Info/Public", deviceId, null), cancellationToken)
			.ConfigureAwait(false))
		{
			Ensure(info);
			using var document = await ReadAsync(info, cancellationToken).ConfigureAwait(false);
			if (HttpJson.Text(document.RootElement, "Id") is null)
			{
				throw new ServiceException(ServiceFailure.Unreachable, "This address is not a Jellyfin server.");
			}

			if (info.RequestMessage?.RequestUri is { } final
				&& final.AbsoluteUri.IndexOf("/System/Info/Public", StringComparison.OrdinalIgnoreCase) is > 0 and var end)
			{
				server = final.AbsoluteUri[..end];
			}
		}

		var url = server + "/QuickConnect/Initiate";
		var response = await http.SendAsync(() => Request(HttpMethod.Post, url, deviceId, null), cancellationToken).ConfigureAwait(false);
		if (response.StatusCode == HttpStatusCode.MethodNotAllowed)
		{
			// Servers before 10.9.
			response.Dispose();
			response = await http.SendAsync(() => Request(HttpMethod.Get, url, deviceId, null), cancellationToken).ConfigureAwait(false);
		}

		using (response)
		{
			Ensure(response);
			using var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
			var code = HttpJson.Text(document.RootElement, "Code");
			var secret = HttpJson.Text(document.RootElement, "Secret");
			return code is null || secret is null
				? throw new ServiceException(ServiceFailure.Rejected, "The server gave no Quick Connect code.")
				: new JellyfinQuickConnect(server, code, secret);
		}
	}

	/// <summary>The sign-in once the user accepted the code; <c>null</c> until then.</summary>
	/// <exception cref="ServiceException"><see cref="ServiceFailure.TrackNotFound" /> when the code expired.</exception>
	public static async Task<JellyfinLogin?> FinishQuickConnectAsync(HttpJson http, JellyfinQuickConnect pending, string deviceId,
		CancellationToken cancellationToken)
	{
		using (var state = await http.SendAsync(() => Request(HttpMethod.Get,
				pending.Server + "/QuickConnect/Connect?secret=" + Uri.EscapeDataString(pending.Secret), deviceId, null), cancellationToken)
			.ConfigureAwait(false))
		{
			Ensure(state);
			using var document = await ReadAsync(state, cancellationToken).ConfigureAwait(false);
			if (HttpJson.Child(document.RootElement, "Authenticated").ValueKind != JsonValueKind.True)
			{
				return null;
			}
		}

		using var response = await http.SendAsync(() =>
			{
				var request = Request(HttpMethod.Post, pending.Server + "/Users/AuthenticateWithQuickConnect", deviceId, null);
				request.Content = HttpJson.Json(new { pending.Secret });
				return request;
			}, cancellationToken)
			.ConfigureAwait(false);
		Ensure(response);
		using var login = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var token = HttpJson.Text(login.RootElement, "AccessToken");
		var user = HttpJson.Child(login.RootElement, "User");
		var userId = HttpJson.Text(user, "Id");
		return token is null || userId is null
			? throw new ServiceException(ServiceFailure.Rejected, "The server gave no access.")
			: new JellyfinLogin(token, userId, HttpJson.Text(user, "Name") ?? string.Empty);
	}

	// ---- Volume -----------------------------------------------------------------------------------------------

	/// <summary>The volume inside Jellyfin Desktop; <c>null</c> while it plays nothing.</summary>
	public async Task<int?> GetVolumeAsync(CancellationToken cancellationToken)
	{
		lock (_gate)
		{
			if (_set is { } set && _time.GetUtcNow() - set.At < VolumeSettle)
			{
				return set.Volume;
			}
		}

		return (await FindSessionAsync(null, cancellationToken).ConfigureAwait(false))?.Volume;
	}

	public async Task SetVolumeAsync(int percent, CancellationToken cancellationToken)
	{
		var volume = Math.Clamp(percent, 0, 100);
		string? known;
		lock (_gate)
		{
			known = _session is { } session && _time.GetUtcNow() - session.At < _sessionCache ? session.Id : null;
		}

		for (var attempt = 0; ; attempt++)
		{
			var id = known ?? (await FindSessionAsync(null, cancellationToken).ConfigureAwait(false))?.Id
				?? throw new ServiceException(ServiceFailure.NoActiveDevice, "Jellyfin Desktop plays nothing.");
			using var response = await SendAsync(HttpMethod.Post, "/Sessions/" + Uri.EscapeDataString(id) + "/Command",
					new
					{
						Name = "SetVolume",
						Arguments = new Dictionary<string, string> { ["Volume"] = volume.ToString(CultureInfo.InvariantCulture) }
					}, cancellationToken)
				.ConfigureAwait(false);
			if (response.StatusCode == HttpStatusCode.NotFound && known is not null && attempt == 0)
			{
				// The app was restarted since: it has another session now.
				known = null;
				continue;
			}

			Ensure(response);
			break;
		}

		lock (_gate)
		{
			_set = (volume, _time.GetUtcNow());
		}
	}

	/// <summary>Where the app is in <paramref name="title" />; <c>null</c> when the server does not name that track (yet).</summary>
	public async Task<JellyfinPlayback?> GetPlaybackAsync(string title, CancellationToken cancellationToken)
	{
		var session = await FindSessionAsync(title, cancellationToken).ConfigureAwait(false);
		return session is not null && SameTitle(session.Title, title) ? session.Playback : null;
	}

	/// <summary>A picture of the server, from a path such as <see cref="JellyfinPlayback.Poster" />.</summary>
	public async Task<byte[]> GetPictureAsync(string path, CancellationToken cancellationToken)
	{
		using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
		Ensure(response);
		return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <summary>For an episode, the app shows Windows a still of it: its series' poster says better what is playing.</summary>
	private static string? PosterOf(JsonElement item)
	{
		var (id, tag) = HttpJson.Text(item, "Type") switch
		{
			"Episode" => (HttpJson.Text(item, "SeriesId"), HttpJson.Text(item, "SeriesPrimaryImageTag")),
			"Movie" => (HttpJson.Text(item, "Id"), HttpJson.Text(HttpJson.Child(item, "ImageTags"), "Primary")),
			_ => (null, null)
		};
		return id is null || tag is null
			? null
			: "/Items/" + Uri.EscapeDataString(id) + "/Images/Primary?maxHeight=640&quality=90&tag=" + Uri.EscapeDataString(tag);
	}

	// ---- Playlists --------------------------------------------------------------------------------------------

	/// <summary>The id of the track playing. The server hears of a new track a moment after Windows does, so it is
	/// asked again until it names <paramref name="title" />; another track is never returned in its place.</summary>
	public async Task<string?> GetCurrentItemIdAsync(string title, CancellationToken cancellationToken)
	{
		for (var attempt = 1; ; attempt++)
		{
			var session = await FindSessionAsync(title, cancellationToken).ConfigureAwait(false);
			if (session is not null && (string.IsNullOrWhiteSpace(title) || SameTitle(session.Title, title)))
			{
				return session.ItemId;
			}

			if (attempt == TrackAttempts)
			{
				return null;
			}

			await Task.Delay(_trackRetry, _time, cancellationToken).ConfigureAwait(false);
		}
	}

	public async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(CancellationToken cancellationToken)
	{
		using var response = await SendAsync(HttpMethod.Get, "/Items?userId=" + Uri.EscapeDataString(_userId)
				+ "&includeItemTypes=Playlist&recursive=true&sortBy=SortName&fields=ChildCount&enableImages=false", null, cancellationToken)
			.ConfigureAwait(false);
		Ensure(response);
		using var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var playlists = new List<PlaylistInfo>();
		foreach (var item in Items(HttpJson.Child(document.RootElement, "Items")))
		{
			if (HttpJson.Text(item, "Id") is { } id && HttpJson.Text(item, "Name") is { } name
				&& HttpJson.Text(item, "MediaType") != "Video")
			{
				playlists.Add(new PlaylistInfo(id, name, HttpJson.Number(item, "ChildCount")));
			}
		}

		return playlists;
	}

	/// <summary>The ids of what a playlist holds, each without dashes.</summary>
	public async Task<IReadOnlySet<string>> GetPlaylistItemIdsAsync(string playlistId, CancellationToken cancellationToken)
	{
		var path = "/Playlists/" + Uri.EscapeDataString(playlistId);
		using (var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false))
		{
			if (response.StatusCode is not (HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound))
			{
				Ensure(response);
				using var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
				return Ids(Items(HttpJson.Child(document.RootElement, "ItemIds")).Select(id => id.GetString()));
			}
		}

		// Servers before 10.9 only give the items themselves.
		using var full = await SendAsync(HttpMethod.Get, path + "/Items?enableImages=false&userId=" + Uri.EscapeDataString(_userId), null,
				cancellationToken)
			.ConfigureAwait(false);
		Ensure(full);
		using var items = await ReadAsync(full, cancellationToken).ConfigureAwait(false);
		return Ids(Items(HttpJson.Child(items.RootElement, "Items")).Select(item => HttpJson.Text(item, "Id")));
	}

	/// <summary>An item's id as <see cref="GetPlaylistItemIdsAsync" /> gives it: servers write it with dashes or not.</summary>
	public static string PlainId(string id)
	{
		return Guid.TryParse(id, out var guid) ? guid.ToString("N") : id;
	}

	private static HashSet<string> Ids(IEnumerable<string?> ids)
	{
		return ids.OfType<string>().Select(PlainId).ToHashSet(StringComparer.Ordinal);
	}

	public async Task AddAsync(string playlistId, string itemId, CancellationToken cancellationToken)
	{
		using var response = await SendAsync(HttpMethod.Post, "/Playlists/" + Uri.EscapeDataString(playlistId) + "/Items?ids="
				+ Uri.EscapeDataString(itemId) + "&userId=" + Uri.EscapeDataString(_userId), null, cancellationToken)
			.ConfigureAwait(false);
		Ensure(response);
	}

	// ---- Shared -----------------------------------------------------------------------------------------------

	/// <summary>This user's Jellyfin Desktop that is playing. Never a phone or a TV on the same account. With several
	/// computers, the one playing <paramref name="title" />, then this one, goes first.</summary>
	private async Task<Session?> FindSessionAsync(string? title, CancellationToken cancellationToken)
	{
		using var response = await SendAsync(HttpMethod.Get, "/Sessions?activeWithinSeconds=960", null, cancellationToken).ConfigureAwait(false);
		Ensure(response);
		using var document = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
		var found = Items(document.RootElement)
			.Where(IsMyDesktopApp)
			.Select(session =>
			{
				var item = HttpJson.Child(session, "NowPlayingItem");
				var state = HttpJson.Child(session, "PlayState");
				return (Device: HttpJson.Text(session, "DeviceName"), Session: new Session(
					HttpJson.Text(session, "Id") ?? string.Empty, HttpJson.Text(item, "Id") ?? string.Empty,
					HttpJson.Text(item, "Name") ?? string.Empty,
					HttpJson.Number(state, "VolumeLevel"),
					new JellyfinPlayback(Ticks(state, "PositionTicks") ?? TimeSpan.Zero, Ticks(item, "RunTimeTicks"),
						HttpJson.Child(state, "IsPaused").ValueKind == JsonValueKind.True, PosterOf(item))));
			})
			.Where(entry => entry.Session.Id.Length > 0 && entry.Session.ItemId.Length > 0)
			.OrderByDescending(entry => !string.IsNullOrWhiteSpace(title) && SameTitle(entry.Session.Title, title))
			.ThenByDescending(entry => string.Equals(entry.Device, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
			.Select(entry => entry.Session)
			.FirstOrDefault();

		lock (_gate)
		{
			_session = found is null ? null : (found.Id, _time.GetUtcNow());
		}

		return found;
	}

	private bool IsMyDesktopApp(JsonElement session)
	{
		var client = HttpJson.Text(session, "Client") ?? string.Empty;
		return SameId(HttpJson.Text(session, "UserId"), _userId)
			&& (client.Contains("Jellyfin Desktop", StringComparison.OrdinalIgnoreCase)
				|| client.Contains("Jellyfin Media Player", StringComparison.OrdinalIgnoreCase));
	}

	private static TimeSpan? Ticks(JsonElement element, string name)
	{
		var value = HttpJson.Child(element, name);
		return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var ticks) && ticks >= 0 ? TimeSpan.FromTicks(ticks) : null;
	}

	private static bool SameId(string? left, string right)
	{
		return Guid.TryParse(left, out var a) && Guid.TryParse(right, out var b) ? a == b : left == right;
	}

	private static bool SameTitle(string left, string right)
	{
		return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
	}

	private static List<JsonElement> Items(JsonElement element)
	{
		return element.ValueKind == JsonValueKind.Array ? [.. element.EnumerateArray()] : [];
	}

	private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
	{
		return _http.SendAsync(() =>
		{
			var request = Request(method, _server + path, _deviceId, _token);
			if (body is not null)
			{
				request.Content = HttpJson.Json(body);
			}

			return request;
		}, cancellationToken);
	}

	private static HttpRequestMessage Request(HttpMethod method, string url, string deviceId, string? token)
	{
		var request = new HttpRequestMessage(method, url);
		var identity = "MediaBrowser Client=\"Music Player Studio\", Device=\"Macro Deck\", DeviceId=\"" + deviceId
			+ "\", Version=\"" + AccountsConfigFlow.PluginVersion() + "\"";
		request.Headers.TryAddWithoutValidation("Authorization", token is null ? identity : identity + ", Token=\"" + token + "\"");
		return request;
	}

	/// <summary>Reads the answer; a page that is not JSON means the address is not Jellyfin's.</summary>
	private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		try
		{
			return await HttpJson.ReadAsync(response, cancellationToken).ConfigureAwait(false);
		}
		catch (JsonException exception)
		{
			throw new ServiceException(ServiceFailure.Unreachable, "This address is not a Jellyfin server.", exception);
		}
	}

	private static void Ensure(HttpResponseMessage response)
	{
		if (response.IsSuccessStatusCode)
		{
			return;
		}

		var failure = response.StatusCode switch
		{
			HttpStatusCode.Unauthorized => ServiceFailure.Unauthorized,
			HttpStatusCode.NotFound => ServiceFailure.TrackNotFound,
			HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => ServiceFailure.Unreachable,
			_ => ServiceFailure.Rejected
		};
		throw new ServiceException(failure, "Jellyfin answered " + (int)response.StatusCode + ".");
	}

	private sealed record Session(string Id, string ItemId, string Title, int? Volume, JellyfinPlayback Playback);
}
