using System.Globalization;
using System.Text;

namespace MusicPlayerStudio.Media.Audio;

/// <summary>
/// Ties a media app, known by its AppUserModelId and display name, to the processes that make its sound, known
/// by their executable name: <c>Spotify.exe</c> and <c>SpotifyAB.SpotifyMusic_…!Spotify</c> are process
/// <c>Spotify</c>, <c>com.github.th-ch.youtube-music</c> is <c>YouTube Music</c>, <c>MSEdge</c> is <c>msedge</c>,
/// <c>com.limusic.desktop</c> is <c>limusic-app</c>.
/// </summary>
public static class AudioProcessMatcher
{
	private const int MinFragment = 4;

	/// <summary>Executables that play for others and must never be taken for the app.</summary>
	private static readonly HashSet<string> _never = new(StringComparer.Ordinal)
	{
		"audiodg", "svchost", "system", "idle", "explorer", "runtimebroker", "applicationframehost", "macrodeck",
		"musicplayerstudio", "dotnet"
	};

	public static IReadOnlyList<string> KeysFor(string appId, string appName)
	{
		// Limusic shows as "YouTube Music", but its sound is limusic-app.exe's alone: going by that name would also
		// move YouTube Music Desktop App or Pear Desktop when one of them is open.
		if (AppNames.IsLimusic(appId, appName))
		{
			return [AppNames.Limusic];
		}

		var keys = new List<string>();
		Add(keys, appName);
		Add(keys, AppNames.FromAppId(appId));

		var id = appId ?? string.Empty;
		var bang = id.LastIndexOf('!');
		if (bang >= 0)
		{
			Add(keys, id[(bang + 1)..]);
			var package = id[..bang];
			var underscore = package.IndexOf('_', StringComparison.Ordinal);
			Add(keys, underscore > 0 ? package[..underscore] : package);
		}

		var slash = id.LastIndexOfAny(['\\', '/']);
		var file = slash >= 0 ? id[(slash + 1)..] : id;
		if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			file = file[..^4];
		}

		Add(keys, file);
		var dot = file.LastIndexOf('.');
		if (dot >= 0 && dot < file.Length - 1)
		{
			Add(keys, file[(dot + 1)..]);
		}

		return keys;
	}

	public static bool Matches(string processName, IReadOnlyList<string> keys)
	{
		var process = Normalize(processName);
		if (process.Length == 0 || _never.Contains(process))
		{
			return false;
		}

		foreach (var key in keys)
		{
			if (key == process)
			{
				return true;
			}

			// "SpotifyMusic" for "Spotify", "YouTubeMusicDesktopApp" for "YouTube Music": one name inside the
			// other, as long as the shorter one is not a fragment that could be anything.
			var shorter = key.Length < process.Length ? key : process;
			var longer = key.Length < process.Length ? process : key;
			if (shorter.Length >= MinFragment && longer.Contains(shorter, StringComparison.Ordinal))
			{
				return true;
			}
		}

		return false;
	}

	internal static string Normalize(string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return string.Empty;
		}

		var builder = new StringBuilder(text.Length);
		foreach (var c in text.Normalize(NormalizationForm.FormD))
		{
			if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				builder.Append(char.ToLowerInvariant(c));
			}
		}

		return builder.ToString();
	}

	private static void Add(List<string> keys, string? text)
	{
		var key = Normalize(text);
		if (key.Length > 0 && !keys.Contains(key))
		{
			keys.Add(key);
		}
	}
}
