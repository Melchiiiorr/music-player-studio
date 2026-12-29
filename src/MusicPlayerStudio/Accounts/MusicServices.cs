using System.Globalization;
using MacroDeck.Sdk.ConfigFlow;
using MacroDeck.Sdk.Http;
using MusicPlayerStudio.Media;
using Serilog;

namespace MusicPlayerStudio.Accounts;

/// <summary>The music services the volume and playlist widgets know.</summary>
public enum MusicPlatform
{
	None,
	Spotify,
	YouTubeMusic,
	Jellyfin
}

public static class MusicPlatforms
{
	/// <summary>The service a media app is, from its id and name: the Spotify app, a YouTube Music app, or
	/// Jellyfin's.</summary>
	public static MusicPlatform Of(string? appId, string? appName)
	{
		var name = (appName ?? string.Empty) + " " + AppNames.FromAppId(appId) + " " + (appId ?? string.Empty);
		if (name.Contains("spotify", StringComparison.OrdinalIgnoreCase))
		{
			return MusicPlatform.Spotify;
		}

		if (name.Contains("jellyfin", StringComparison.OrdinalIgnoreCase))
		{
			return MusicPlatform.Jellyfin;
		}

		return name.Contains("youtube music", StringComparison.OrdinalIgnoreCase)
			|| name.Contains("youtube-music", StringComparison.OrdinalIgnoreCase)
			|| name.Contains("ytmdesktop", StringComparison.OrdinalIgnoreCase)
			|| AppNames.IsLimusic(appId, appName)
			|| name.Contains("pear", StringComparison.OrdinalIgnoreCase)
				? MusicPlatform.YouTubeMusic
				: MusicPlatform.None;
	}
}

/// <summary>A track captured when the user pressed, so a song that changes while they pick a playlist is not
/// the one added.</summary>
public sealed record TrackRef(MusicPlatform Platform, string Id, string Title);

/// <summary>
/// The connected accounts and apps, loaded from the integration's config entries, and what the widgets do with
/// them. Reloaded every time the integration initializes, which Macro Deck does after an account is added or
/// removed.
/// </summary>
public sealed class MusicServices
{
	private static readonly TimeSpan _playlistCache = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan _contentCache = TimeSpan.FromMinutes(5);

	/// <summary>YouTube lists a video a moment after it was added; until then, what this plugin added is trusted.</summary>
	private static readonly TimeSpan _addedTrust = TimeSpan.FromMinutes(1);
	private static readonly TimeSpan _volumeCache = TimeSpan.FromSeconds(2);

	private readonly ILogger _logger;
	private readonly TimeProvider _time;
	private readonly HttpJson _http;
	private readonly Lock _gate = new();
	private readonly Dictionary<MusicPlatform, (DateTimeOffset At, IReadOnlyList<PlaylistInfo> Playlists)> _playlists = [];
	private readonly Dictionary<MusicPlatform, (DateTimeOffset At, int? Volume)> _volumes = [];

	// What is known of the playlists: all a playlist holds where the service lists it, else one answer per track.
	private readonly Dictionary<(MusicPlatform Platform, string Playlist), (DateTimeOffset At, IReadOnlySet<string> Ids)> _contents = [];
	private readonly Dictionary<(MusicPlatform Platform, string Playlist, string Track), (DateTimeOffset At, bool Inside)> _inside = [];
	private readonly Dictionary<(MusicPlatform Platform, string Playlist, string Track), DateTimeOffset> _added = [];

	private IHostHttp _hostHttp = DefaultHostHttp.Instance;
	private Connected _connected = Connected.None;
	private ISpicetifyBridge? _spicetify;

	public MusicServices(ILogger logger, TimeProvider time)
		: this(logger, time, null)
	{
	}

	internal MusicServices(ILogger logger, TimeProvider time, HttpClient? client)
	{
		_logger = logger.ForContext<MusicServices>();
		_time = time;
		_http = new HttpJson(client ?? HttpJson.CreateClient(), () => Volatile.Read(ref _hostHttp).UserAgent);
	}

	/// <summary>Raised after the accounts were reloaded.</summary>
	public event EventHandler? Changed;

	public HttpJson Http => _http;

	public void UseHost(IHostHttp hostHttp)
	{
		Volatile.Write(ref _hostHttp, hostHttp ?? DefaultHostHttp.Instance);
	}

	/// <summary>
	/// Uses the Spicetify extension in the Spotify desktop app for Spotify's volume and playlists whenever it is
	/// connected: it needs no Premium and no developer app, and goes before the Web API account.
	/// </summary>
	public void UseSpicetify(ISpicetifyBridge bridge)
	{
		ArgumentNullException.ThrowIfNull(bridge);
		if (Interlocked.Exchange(ref _spicetify, bridge) is { } previous)
		{
			previous.Changed -= OnSpicetifyChanged;
		}

		bridge.Changed += OnSpicetifyChanged;
	}

	public bool HasSpotify => Volatile.Read(ref _connected).Spotify is not null;

	/// <summary>The Spicetify extension inside the Spotify desktop app is connected right now.</summary>
	public bool HasSpicetify => Volatile.Read(ref _spicetify) is { IsConnected: true };

	public bool HasGoogle => Volatile.Read(ref _connected).Google is not null;

	public bool HasYouTubeMusicApp => Volatile.Read(ref _connected).YouTubeApp is not null;

	public bool HasJellyfin => Volatile.Read(ref _connected).Jellyfin is not null;

	public bool CanControlVolume(MusicPlatform platform)
	{
		return platform switch
		{
			MusicPlatform.Spotify => HasSpicetify || HasSpotify,
			MusicPlatform.YouTubeMusic => HasYouTubeMusicApp,
			MusicPlatform.Jellyfin => HasJellyfin,
			_ => false
		};
	}

	public bool CanAddToPlaylist(MusicPlatform platform)
	{
		return platform switch
		{
			MusicPlatform.Spotify => HasSpicetify || HasSpotify,
			MusicPlatform.YouTubeMusic => HasGoogle,
			MusicPlatform.Jellyfin => HasJellyfin,
			_ => false
		};
	}

	/// <summary>Reads every stored entry and connects what they describe. Never throws: an entry that cannot be
	/// read is skipped and logged.</summary>
	public async Task LoadAsync(IIntegrationConfig config, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(config);

		SpotifyConnection? spotify = null;
		GoogleApi? google = null;
		IYouTubeMusicApp? youTubeApp = null;
		JellyfinApi? jellyfin = null;

		IReadOnlyList<ConfigEntrySnapshot> entries;
		try
		{
			entries = await config.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			_logger.Warning(exception, "The connected accounts could not be read");
			entries = [];
		}

		foreach (var entry in entries)
		{
			try
			{
				var service = await config.GetStringAsync(entry.Id, AccountKeys.Service, cancellationToken)
					.ConfigureAwait(false);
				switch (service)
				{
					case AccountServices.Spotify:
						spotify = await LoadSpotifyAsync(config, entry.Id, cancellationToken).ConfigureAwait(false) ?? spotify;
						break;
					case AccountServices.Google:
						google = await LoadGoogleAsync(config, entry.Id, cancellationToken).ConfigureAwait(false) ?? google;
						break;
					case AccountServices.Pear or AccountServices.YtmDesktop:
						youTubeApp = await LoadAppAsync(config, entry.Id, service, cancellationToken).ConfigureAwait(false)
							?? youTubeApp;
						break;
					case AccountServices.Jellyfin:
						jellyfin = await LoadJellyfinAsync(config, entry.Id, cancellationToken).ConfigureAwait(false) ?? jellyfin;
						break;
				}
			}
			catch (Exception exception) when (exception is not OperationCanceledException)
			{
				_logger.Warning(exception, "The account {Entry} could not be loaded", entry.Title);
			}
		}

		lock (_gate)
		{
			_connected = new Connected(spotify, google, youTubeApp, jellyfin);
			_playlists.Clear();
			_volumes.Clear();
		}

		_logger.Information("Accounts: Spotify {Spotify}, Google {Google}, YouTube Music app {App}, Jellyfin {Jellyfin}",
			spotify is not null, google is not null, youTubeApp?.Name ?? "none", jellyfin is not null);
		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Where Jellyfin Desktop is in the track named <paramref name="title" />, or <c>null</c>.</summary>
	public async Task<JellyfinPlayback?> GetJellyfinPlaybackAsync(string title, CancellationToken cancellationToken)
	{
		return Volatile.Read(ref _connected).Jellyfin is { } jellyfin
			? await jellyfin.GetPlaybackAsync(title, cancellationToken).ConfigureAwait(false)
			: null;
	}

	/// <summary>The bytes of a picture of the Jellyfin server.</summary>
	public async Task<byte[]> GetJellyfinPictureAsync(string path, CancellationToken cancellationToken)
	{
		return Volatile.Read(ref _connected).Jellyfin is { } jellyfin
			? await jellyfin.GetPictureAsync(path, cancellationToken).ConfigureAwait(false)
			: throw new ServiceException(ServiceFailure.NotConnected, "Jellyfin is not connected.");
	}

	/// <summary>The in-app volume, cached for a moment so several widgets and the variable share one read.</summary>
	public async Task<int?> GetVolumeAsync(MusicPlatform platform, CancellationToken cancellationToken, bool fresh = false)
	{
		lock (_gate)
		{
			if (!fresh && _volumes.TryGetValue(platform, out var cached) && _time.GetUtcNow() - cached.At < _volumeCache)
			{
				return cached.Volume;
			}
		}

		var connected = Volatile.Read(ref _connected);
		var bridge = Bridge();
		int? volume = platform switch
		{
			MusicPlatform.Spotify when bridge is not null
				=> await bridge.GetVolumeAsync(cancellationToken).ConfigureAwait(false),
			MusicPlatform.Spotify when connected.Spotify is { } spotify
				=> await spotify.Api.GetVolumeAsync(cancellationToken).ConfigureAwait(false),
			MusicPlatform.YouTubeMusic when connected.YouTubeApp is { } app
				=> await app.GetVolumeAsync(cancellationToken).ConfigureAwait(false),
			MusicPlatform.Jellyfin when connected.Jellyfin is { } jellyfin
				=> await jellyfin.GetVolumeAsync(cancellationToken).ConfigureAwait(false),
			_ => throw new ServiceException(ServiceFailure.NotConnected, "No account controls this app's volume.")
		};

		lock (_gate)
		{
			_volumes[platform] = (_time.GetUtcNow(), volume);
		}

		return volume;
	}

	public async Task SetVolumeAsync(MusicPlatform platform, int percent, CancellationToken cancellationToken)
	{
		var value = Math.Clamp(percent, 0, 100);
		var connected = Volatile.Read(ref _connected);
		var bridge = Bridge();
		switch (platform)
		{
			case MusicPlatform.Spotify when bridge is not null:
				await bridge.SetVolumeAsync(value, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Spotify when connected.Spotify is { } spotify:
				await spotify.Api.SetVolumeAsync(value, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.YouTubeMusic when connected.YouTubeApp is { } app:
				await app.SetVolumeAsync(value, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Jellyfin when connected.Jellyfin is { } jellyfin:
				await jellyfin.SetVolumeAsync(value, cancellationToken).ConfigureAwait(false);
				break;
			default:
				throw new ServiceException(ServiceFailure.NotConnected, "No account controls this app's volume.");
		}

		lock (_gate)
		{
			_volumes[platform] = (_time.GetUtcNow(), value);
		}
	}

	public async Task<IReadOnlyList<PlaylistInfo>> GetPlaylistsAsync(
		MusicPlatform platform,
		CancellationToken cancellationToken,
		bool fresh = false)
	{
		lock (_gate)
		{
			if (!fresh && _playlists.TryGetValue(platform, out var cached) && _time.GetUtcNow() - cached.At < _playlistCache)
			{
				return cached.Playlists;
			}
		}

		var connected = Volatile.Read(ref _connected);
		var bridge = Bridge();
		var playlists = platform switch
		{
			MusicPlatform.Spotify when bridge is not null
				=> await bridge.GetPlaylistsAsync(cancellationToken).ConfigureAwait(false),
			MusicPlatform.Spotify when connected.Spotify is { } spotify
				=> await spotify.Api.GetPlaylistsAsync(spotify.UserId, cancellationToken).ConfigureAwait(false),
			MusicPlatform.YouTubeMusic when connected.Google is { } google
				=> await google.GetPlaylistsAsync(cancellationToken).ConfigureAwait(false),
			MusicPlatform.Jellyfin when connected.Jellyfin is { } jellyfin
				=> await jellyfin.GetPlaylistsAsync(cancellationToken).ConfigureAwait(false),
			_ => throw new ServiceException(ServiceFailure.NotConnected, "No account holds this app's playlists.")
		};

		lock (_gate)
		{
			_playlists[platform] = (_time.GetUtcNow(), playlists);
		}

		return playlists;
	}

	/// <summary>
	/// Names the track playing now, at press time: Spotify's item URI; for YouTube Music the desktop app's exact
	/// video when one is connected, else the first music video a search for the title and artist finds.
	/// </summary>
	public async Task<TrackRef> CaptureTrackAsync(
		MusicPlatform platform,
		string title,
		string artist,
		CancellationToken cancellationToken)
	{
		var connected = Volatile.Read(ref _connected);
		var bridge = Bridge();
		switch (platform)
		{
			case MusicPlatform.Spotify when bridge is not null:
			{
				var track = await bridge.GetTrackAsync(cancellationToken).ConfigureAwait(false);
				return track is null
					? throw new ServiceException(ServiceFailure.TrackNotFound, "Spotify reports nothing playing.")
					: track with { Title = track.Title.Length > 0 ? track.Title : title };
			}

			case MusicPlatform.Spotify when connected.Spotify is { } spotify:
			{
				var uri = await spotify.Api.GetCurrentItemUriAsync(cancellationToken).ConfigureAwait(false);
				return uri is null
					? throw new ServiceException(ServiceFailure.TrackNotFound, "Spotify reports nothing playing.")
					: new TrackRef(platform, uri, title);
			}

			case MusicPlatform.YouTubeMusic when connected.Google is { } google:
			{
				if (connected.YouTubeApp is { } app)
				{
					try
					{
						if (await app.GetCurrentAsync(title, cancellationToken).ConfigureAwait(false) is { } current)
						{
							return new TrackRef(platform, current.VideoId, current.Title.Length > 0 ? current.Title : title);
						}
					}
					catch (ServiceException exception)
					{
						_logger.Debug(exception, "The YouTube Music app could not name the track; searching instead");
					}
				}

				if (string.IsNullOrWhiteSpace(title))
				{
					throw new ServiceException(ServiceFailure.TrackNotFound, "Nothing to search for.");
				}

				var videoId = await google.SearchVideoAsync(title, artist, cancellationToken).ConfigureAwait(false);
				return videoId is null
					? throw new ServiceException(ServiceFailure.TrackNotFound, "No video found for the track.")
					: new TrackRef(platform, videoId, title);
			}

			case MusicPlatform.Jellyfin when connected.Jellyfin is { } jellyfin:
			{
				var itemId = await jellyfin.GetCurrentItemIdAsync(title, cancellationToken).ConfigureAwait(false);
				return itemId is null
					? throw new ServiceException(ServiceFailure.TrackNotFound, "The Jellyfin server does not name this track.")
					: new TrackRef(platform, itemId, title);
			}

			default:
				throw new ServiceException(ServiceFailure.NotConnected, "No account holds this app's playlists.");
		}
	}

	/// <summary>Whether a playlist already holds a track. <paramref name="fresh" /> asks the service even when an answer
	/// from the last minutes is known.</summary>
	public async Task<bool> ContainsAsync(TrackRef track, string playlistId, CancellationToken cancellationToken, bool fresh = false)
	{
		ArgumentNullException.ThrowIfNull(track);

		var connected = Volatile.Read(ref _connected);
		var bridge = Bridge();
		var trackId = track.Platform == MusicPlatform.Jellyfin ? JellyfinApi.PlainId(track.Id) : track.Id;
		var playlist = (track.Platform, playlistId);
		var entry = (track.Platform, playlistId, track.Id);
		lock (_gate)
		{
			var now = _time.GetUtcNow();
			if (_added.TryGetValue(entry, out var added) && now - added < _addedTrust)
			{
				return true;
			}

			if (!fresh && _contents.TryGetValue(playlist, out var known) && now - known.At < _contentCache)
			{
				return known.Ids.Contains(trackId);
			}

			if (!fresh && _inside.TryGetValue(entry, out var answer) && now - answer.At < _contentCache)
			{
				return answer.Inside;
			}
		}

		IReadOnlySet<string>? ids = null;
		bool inside;
		switch (track.Platform)
		{
			case MusicPlatform.Spotify when bridge is not null:
				inside = await bridge.ContainsAsync("spotify:playlist:" + SpotifyId(playlistId), trackId, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Spotify when connected.Spotify is { } spotify:
				ids = await spotify.Api.GetPlaylistUrisAsync(SpotifyId(playlistId), cancellationToken).ConfigureAwait(false);
				inside = ids.Contains(trackId);
				break;
			case MusicPlatform.YouTubeMusic when connected.Google is { } google:
				inside = await google.ContainsAsync(playlistId, trackId, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Jellyfin when connected.Jellyfin is { } jellyfin:
				ids = await jellyfin.GetPlaylistItemIdsAsync(playlistId, cancellationToken).ConfigureAwait(false);
				inside = ids.Contains(trackId);
				break;
			default:
				throw new ServiceException(ServiceFailure.NotConnected, "No account holds this app's playlists.");
		}

		lock (_gate)
		{
			var now = _time.GetUtcNow();
			if (ids is not null)
			{
				_contents[playlist] = (now, ids);
			}
			else
			{
				foreach (var old in _inside.Where(pair => now - pair.Value.At >= _contentCache).Select(pair => pair.Key).ToList())
				{
					_inside.Remove(old);
				}

				_inside[entry] = (now, inside);
			}
		}

		return inside;
	}

	public async Task AddAsync(TrackRef track, string playlistId, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(track);

		var connected = Volatile.Read(ref _connected);
		var bridge = Bridge();
		switch (track.Platform)
		{
			// The desktop app lists playlists by URI and the Web API by id: each id goes back to whoever listed it.
			case MusicPlatform.Spotify when bridge is not null && playlistId.StartsWith("spotify:", StringComparison.Ordinal):
				await bridge.AddAsync(playlistId, track.Id, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Spotify when connected.Spotify is { } spotify:
				await spotify.Api.AddAsync(SpotifyId(playlistId), track.Id, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Spotify when bridge is not null:
				await bridge.AddAsync("spotify:playlist:" + playlistId, track.Id, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.YouTubeMusic when connected.Google is { } google:
				await google.AddAsync(playlistId, track.Id, cancellationToken).ConfigureAwait(false);
				break;
			case MusicPlatform.Jellyfin when connected.Jellyfin is { } jellyfin:
				await jellyfin.AddAsync(playlistId, track.Id, cancellationToken).ConfigureAwait(false);
				break;
			default:
				throw new ServiceException(ServiceFailure.NotConnected, "No account holds this app's playlists.");
		}

		lock (_gate)
		{
			_playlists.Remove(track.Platform);
			_contents.Remove((track.Platform, playlistId));
			var now = _time.GetUtcNow();
			_inside[(track.Platform, playlistId, track.Id)] = (now, true);
			foreach (var old in _added.Where(pair => now - pair.Value >= _addedTrust).Select(pair => pair.Key).ToList())
			{
				_added.Remove(old);
			}

			_added[(track.Platform, playlistId, track.Id)] = now;
		}
	}

	private static string SpotifyId(string playlistId)
	{
		const string prefix = "spotify:playlist:";
		return playlistId.StartsWith(prefix, StringComparison.Ordinal) ? playlistId[prefix.Length..] : playlistId;
	}

	private ISpicetifyBridge? Bridge()
	{
		return Volatile.Read(ref _spicetify) is { IsConnected: true } bridge ? bridge : null;
	}

	private void OnSpicetifyChanged(object? sender, EventArgs args)
	{
		lock (_gate)
		{
			_playlists.Remove(MusicPlatform.Spotify);
			_volumes.Remove(MusicPlatform.Spotify);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	private async Task<SpotifyConnection?> LoadSpotifyAsync(IIntegrationConfig config, Guid entryId, CancellationToken cancellationToken)
	{
		var clientId = await config.GetStringAsync(entryId, AccountKeys.ClientId, cancellationToken).ConfigureAwait(false);
		var refresh = await config.GetSecretAsync(entryId, AccountKeys.RefreshToken, cancellationToken).ConfigureAwait(false);
		if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(refresh))
		{
			return null;
		}

		var tokens = await ReadTokensAsync(config, entryId, refresh, cancellationToken).ConfigureAwait(false);
		var userId = await config.GetStringAsync(entryId, AccountKeys.UserId, cancellationToken).ConfigureAwait(false) ?? string.Empty;

		var tokenApi = new SpotifyApi(_http, null, _time);
		var keeper = new TokenKeeper(tokens,
			(token, ct) => tokenApi.RefreshAsync(clientId, token, ct),
			fresh => PersistTokensAsync(config, entryId, fresh),
			_time);
		var api = new SpotifyApi(_http, keeper, _time);
		if (userId.Length == 0)
		{
			try
			{
				userId = (await api.GetMeAsync(cancellationToken).ConfigureAwait(false)).Id;
				await config.SetStringAsync(entryId, AccountKeys.UserId, userId, cancellationToken).ConfigureAwait(false);
			}
			catch (ServiceException exception)
			{
				_logger.Warning(exception, "The Spotify account's id could not be read");
			}
		}

		return new SpotifyConnection(api, userId);
	}

	private async Task<GoogleApi?> LoadGoogleAsync(IIntegrationConfig config, Guid entryId, CancellationToken cancellationToken)
	{
		var clientId = await config.GetStringAsync(entryId, AccountKeys.ClientId, cancellationToken).ConfigureAwait(false);
		var secret = await config.GetSecretAsync(entryId, AccountKeys.ClientSecret, cancellationToken).ConfigureAwait(false);
		var refresh = await config.GetSecretAsync(entryId, AccountKeys.RefreshToken, cancellationToken).ConfigureAwait(false);
		if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(refresh))
		{
			return null;
		}

		var tokens = await ReadTokensAsync(config, entryId, refresh, cancellationToken).ConfigureAwait(false);
		var tokenApi = new GoogleApi(_http, null, _time);
		var keeper = new TokenKeeper(tokens,
			(token, ct) => tokenApi.RefreshAsync(clientId, secret, token, ct),
			fresh => PersistTokensAsync(config, entryId, fresh),
			_time);
		return new GoogleApi(_http, keeper, _time);
	}

	private async Task<IYouTubeMusicApp?> LoadAppAsync(
		IIntegrationConfig config,
		Guid entryId,
		string service,
		CancellationToken cancellationToken)
	{
		var host = await config.GetStringAsync(entryId, AccountKeys.Host, cancellationToken).ConfigureAwait(false) ?? "127.0.0.1";
		var portText = await config.GetStringAsync(entryId, AccountKeys.Port, cancellationToken).ConfigureAwait(false);
		var token = await config.GetSecretAsync(entryId, AccountKeys.Token, cancellationToken).ConfigureAwait(false) ?? string.Empty;
		var port = int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

		return service == AccountServices.Pear
			? new PearApi(_http, host, port is 0 ? PearApi.DefaultPort : port, token)
			: new YtmDesktopApi(_http, host, port is 0 ? YtmDesktopApi.DefaultPort : port, token, _time);
	}

	private async Task<JellyfinApi?> LoadJellyfinAsync(IIntegrationConfig config, Guid entryId, CancellationToken cancellationToken)
	{
		var server = await config.GetStringAsync(entryId, AccountKeys.Server, cancellationToken).ConfigureAwait(false);
		var user = await config.GetStringAsync(entryId, AccountKeys.UserId, cancellationToken).ConfigureAwait(false);
		var device = await config.GetStringAsync(entryId, AccountKeys.DeviceId, cancellationToken).ConfigureAwait(false);
		var token = await config.GetSecretAsync(entryId, AccountKeys.Token, cancellationToken).ConfigureAwait(false);
		return string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(device) || string.IsNullOrEmpty(token)
			? null
			: new JellyfinApi(_http, server, token, user, device, _time);
	}

	private static async Task<OAuthTokens> ReadTokensAsync(
		IIntegrationConfig config,
		Guid entryId,
		string refresh,
		CancellationToken cancellationToken)
	{
		var access = await config.GetSecretAsync(entryId, AccountKeys.AccessToken, cancellationToken).ConfigureAwait(false);
		var expires = await config.GetStringAsync(entryId, AccountKeys.ExpiresAt, cancellationToken).ConfigureAwait(false);
		return new OAuthTokens(access ?? string.Empty, refresh, OAuthTokens.ParseExpiry(expires));
	}

	private async Task PersistTokensAsync(IIntegrationConfig config, Guid entryId, OAuthTokens tokens)
	{
		try
		{
			await config.SetSecretAsync(entryId, AccountKeys.AccessToken, tokens.AccessToken).ConfigureAwait(false);
			await config.SetSecretAsync(entryId, AccountKeys.RefreshToken, tokens.RefreshToken).ConfigureAwait(false);
			await config.SetStringAsync(entryId, AccountKeys.ExpiresAt, tokens.ExpiresAtText).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			_logger.Warning(exception, "A renewed sign-in could not be stored");
			throw;
		}
	}

	private sealed record SpotifyConnection(SpotifyApi Api, string UserId);

	private sealed record Connected(SpotifyConnection? Spotify, GoogleApi? Google, IYouTubeMusicApp? YouTubeApp, JellyfinApi? Jellyfin)
	{
		public static readonly Connected None = new(null, null, null, null);
	}
}
