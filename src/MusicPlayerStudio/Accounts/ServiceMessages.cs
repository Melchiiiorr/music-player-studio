using MacroDeck.Localization;

namespace MusicPlayerStudio.Accounts;

/// <summary>What a widget is asking of a service, which decides the account it needs.</summary>
public enum ServicePurpose
{
	Volume,
	Playlist
}

/// <summary>Turns a service's failure into the sentence a toast or a tile shows.</summary>
public static class ServiceMessages
{
	public static string ServiceName(MusicPlatform platform)
	{
		return platform switch
		{
			MusicPlatform.Spotify => "Spotify",
			MusicPlatform.Jellyfin => "Jellyfin",
			_ => "YouTube Music"
		};
	}

	public static LocalizedText For(ServiceFailure failure, MusicPlatform platform, ServicePurpose purpose)
	{
		var service = ServiceName(platform);
		return failure switch
		{
			ServiceFailure.NotConnected => Connect(platform, purpose),
			ServiceFailure.Unauthorized => Strings.Service.Unauthorized(service),
			ServiceFailure.PremiumRequired => Strings.Service.PremiumRequired(),
			ServiceFailure.NoActiveDevice when platform == MusicPlatform.Jellyfin => Strings.Service.JellyfinIdle(),
			ServiceFailure.NoActiveDevice => Strings.Service.NoActiveDevice(),
			ServiceFailure.TrackNotFound => Strings.Service.TrackNotFound(service),
			ServiceFailure.QuotaExceeded => Strings.Service.QuotaExceeded(),
			ServiceFailure.Unreachable => Strings.Accounts.Unreachable(service),
			_ => Strings.Service.Rejected(service)
		};
	}

	/// <summary>Which account to connect, and where, for what the widget wants of the platform.</summary>
	public static LocalizedText Connect(MusicPlatform platform, ServicePurpose purpose)
	{
		return (platform, purpose) switch
		{
			(MusicPlatform.Spotify, _) => Strings.Service.Connect.Spotify(),
			(MusicPlatform.YouTubeMusic, ServicePurpose.Volume) => Strings.Service.Connect.YouTubeApp(),
			(MusicPlatform.Jellyfin, _) => Strings.Service.Connect.Jellyfin(),
			_ => Strings.Service.Connect.Google()
		};
	}

	public static ServiceFailure FailureOf(Exception exception)
	{
		return exception switch
		{
			ServiceException service => service.Failure,
			HttpRequestException or TimeoutException or TaskCanceledException => ServiceFailure.Unreachable,
			_ => ServiceFailure.Rejected
		};
	}
}
