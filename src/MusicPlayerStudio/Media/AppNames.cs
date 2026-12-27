using System.Globalization;

namespace MusicPlayerStudio.Media;

/// <summary>
/// Readable names for the AppUserModelIds media apps register with, such as <c>Spotify.exe</c> or
/// <c>SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify</c>. Used when Windows cannot name the app itself, and for an
/// app the user picked earlier that is not running now.
/// </summary>
public static class AppNames
{
	/// <summary>Limusic, a YouTube Music client: <c>limusic-app.exe</c>, or <c>com.limusic.desktop</c> once
	/// installed.</summary>
	internal const string Limusic = "limusic";

	private static readonly (string Fragment, string Name)[] _known =
	[
		("spotify", "Spotify"),
		("deezer", "Deezer"),
		("applemusic", "Apple Music"),
		("itunes", "iTunes"),
		("zunemusic", "Media Player"),
		("microsoft.media.player", "Media Player"),
		("wmplayer", "Windows Media Player"),
		("tidal", "TIDAL"),
		("amazon music", "Amazon Music"),
		("amazonmusic", "Amazon Music"),
		("youtube music", "YouTube Music"),
		("youtube-music", "YouTube Music"),
		("ytmdesktop", "YouTube Music"),
		(Limusic, "YouTube Music"),
		("youtubemusic", "YouTube Music"),
		("music.youtube", "YouTube Music"),
		("jellyfin", "Jellyfin"),
		("soundcloud", "SoundCloud"),
		("qobuz", "Qobuz"),
		("plexamp", "Plexamp"),
		("foobar2000", "foobar2000"),
		("musicbee", "MusicBee"),
		("aimp", "AIMP"),
		("winamp", "Winamp"),
		("vlc", "VLC"),
		("potplayer", "PotPlayer"),
		("mpc-hc", "MPC-HC"),
		("discord", "Discord"),
		("msedge", "Microsoft Edge"),
		("microsoftedge", "Microsoft Edge"),
		("chrome", "Google Chrome"),
		("firefox", "Firefox"),
		("opera", "Opera"),
		("brave", "Brave"),
		("vivaldi", "Vivaldi")
	];

	/// <summary>Whether an app is Limusic, from its id or its name.</summary>
	public static bool IsLimusic(string? appId, string? appName)
	{
		return (appId ?? string.Empty).Contains(Limusic, StringComparison.OrdinalIgnoreCase)
			|| string.Equals(appName?.Trim(), Limusic, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>The name to show: Windows' own when it has one, except for Limusic, shown as the service it plays.</summary>
	public static string Resolve(string appId, string? windowsName)
	{
		return string.IsNullOrWhiteSpace(windowsName) || IsLimusic(appId, windowsName)
			? FromAppId(appId)
			: windowsName.Trim();
	}

	public static string FromAppId(string? appId)
	{
		if (string.IsNullOrWhiteSpace(appId))
		{
			return string.Empty;
		}

		var lower = appId.ToLowerInvariant();
		foreach (var (fragment, name) in _known)
		{
			if (lower.Contains(fragment, StringComparison.Ordinal))
			{
				return name;
			}
		}

		return Prettify(appId);
	}

	private static string Prettify(string appId)
	{
		var name = appId;

		var bang = name.LastIndexOf('!');
		if (bang >= 0 && bang < name.Length - 1)
		{
			name = name[(bang + 1)..];
		}

		var slash = name.LastIndexOfAny(['\\', '/']);
		if (slash >= 0 && slash < name.Length - 1)
		{
			name = name[(slash + 1)..];
		}

		if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			name = name[..^4];
		}

		var dot = name.LastIndexOf('.');
		if (dot >= 0 && dot < name.Length - 1)
		{
			name = name[(dot + 1)..];
		}

		name = name.Replace('_', ' ').Replace('-', ' ').Trim();
		if (name.Length == 0)
		{
			return appId;
		}

		return char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];
	}
}
