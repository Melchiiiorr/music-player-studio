namespace MusicPlayerStudio.Accounts;

/// <summary>The keys of an account's stored config entry. Persisted, so never rename one.</summary>
public static class AccountKeys
{
	public const string Service = "service";
	public const string ClientId = "clientId";
	public const string ClientSecret = "clientSecret";
	public const string AccessToken = "accessToken";
	public const string RefreshToken = "refreshToken";
	public const string ExpiresAt = "expiresAt";
	public const string UserId = "userId";
	public const string DisplayName = "displayName";
	public const string Host = "host";
	public const string Port = "port";
	public const string Token = "token";
	public const string Server = "server";
	public const string DeviceId = "deviceId";
}

/// <summary>What a stored entry connects.</summary>
public static class AccountServices
{
	/// <summary>A Spotify account: in-app volume and playlists.</summary>
	public const string Spotify = "spotify";

	/// <summary>The plugin's Spicetify extension in the Spotify desktop app: volume and playlists, free account.
	/// Its entry only records that it was set up; the connection is live.</summary>
	public const string Spicetify = "spicetify";

	/// <summary>A Google account: YouTube Music playlists through the YouTube Data API.</summary>
	public const string Google = "google";

	/// <summary>Pear Desktop (formerly th-ch YouTube Music) through its API Server plugin: in-app volume and
	/// the exact track playing.</summary>
	public const string Pear = "pear";

	/// <summary>YouTube Music Desktop App (YTMDesktop) or Limusic, which serves the same API,
	/// through its Companion Server: same as Pear.</summary>
	public const string YtmDesktop = "ytmdesktop";

	/// <summary>A Jellyfin server: Jellyfin Desktop's in-app volume, the exact track, and playlists.</summary>
	public const string Jellyfin = "jellyfin";

	public static readonly IReadOnlyList<string> All = [Spotify, Google, Pear, YtmDesktop, Jellyfin];
}

/// <summary>A playlist the current track can be added to.</summary>
public sealed record PlaylistInfo(string Id, string Name, int? ItemCount);

/// <summary>What failed, in terms the widget can tell the user.</summary>
public enum ServiceFailure
{
	None,
	NotConnected,
	Unauthorized,
	PremiumRequired,
	NoActiveDevice,
	TrackNotFound,
	QuotaExceeded,
	Unreachable,
	Rejected
}

public sealed class ServiceException(ServiceFailure failure, string message, Exception? inner = null)
	: Exception(message, inner)
{
	public ServiceFailure Failure { get; } = failure;
}
