using System.Text.Json;
using MusicPlayerStudio.Media;

namespace MusicPlayerStudio.Widget;

/// <summary>
/// Which media apps a widget follows. Empty means automatic: whatever plays. Otherwise only the listed apps,
/// so a widget tied to Spotify and YouTube Music never shows the browser, a game or a call; optionally it falls
/// back to whatever plays while none of them is open.
/// </summary>
public sealed record AppFilter
{
	public static readonly AppFilter Automatic = new([], false);

	public AppFilter(IReadOnlyList<string> apps, bool fallbackToPlaying)
	{
		ArgumentNullException.ThrowIfNull(apps);

		Apps = [.. apps.Where(app => !string.IsNullOrWhiteSpace(app)
				&& !string.Equals(app, WidgetKeys.AutoApp, StringComparison.OrdinalIgnoreCase))
			.Select(app => app.Trim())
			.Distinct(StringComparer.OrdinalIgnoreCase)];
		FallbackToPlaying = fallbackToPlaying;
		Names = [.. Apps.Select(AppNames.FromAppId).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
	}

	/// <summary>The chosen apps' ids, in the order the user listed them.</summary>
	public IReadOnlyList<string> Apps { get; }

	public bool FallbackToPlaying { get; }

	/// <summary>The chosen apps' readable names, for matching an app that came back under another id and for
	/// telling the user which apps are expected.</summary>
	public IReadOnlyList<string> Names { get; }

	public bool FollowsPlayingApp => Apps.Count == 0;

	/// <summary>Whether <paramref name="session" /> belongs to one of the chosen apps: by id first, then by name,
	/// for apps that register under more than one id (an exe name, a packaged or Electron id).</summary>
	public bool MatchesById(MediaSessionSnapshot session)
	{
		return Apps.Contains(session.AppId, StringComparer.OrdinalIgnoreCase);
	}

	public bool MatchesByName(MediaSessionSnapshot session)
	{
		return Names.Contains(session.AppName, StringComparer.OrdinalIgnoreCase)
			|| Names.Contains(AppNames.FromAppId(session.AppId), StringComparer.OrdinalIgnoreCase);
	}

	public AppFilter WithApps(IReadOnlyList<string> apps)
	{
		return new AppFilter(apps, FallbackToPlaying);
	}

	public AppFilter WithFallback(bool fallbackToPlaying)
	{
		return new AppFilter(Apps, fallbackToPlaying);
	}

	public bool Equals(AppFilter? other)
	{
		return other is not null
			&& FallbackToPlaying == other.FallbackToPlaying
			&& Apps.SequenceEqual(other.Apps, StringComparer.OrdinalIgnoreCase);
	}

	public override int GetHashCode()
	{
		var hash = new HashCode();
		hash.Add(FallbackToPlaying);
		foreach (var app in Apps)
		{
			hash.Add(app, StringComparer.OrdinalIgnoreCase);
		}

		return hash.ToHashCode();
	}

	/// <summary>
	/// Reads <c>apps</c> (a list) and, for widgets saved before it existed, <c>app</c> (one id or <c>auto</c>).
	/// </summary>
	public static AppFilter Read(JsonElement data)
	{
		var apps = new List<string>();
		if (data.ValueKind == JsonValueKind.Object)
		{
			// Once the list exists it is the truth, even empty: clearing it means automatic, and an older
			// widget's single app must not come back.
			var hasList = data.TryGetProperty(WidgetKeys.Apps, out var list) && list.ValueKind == JsonValueKind.Array;
			if (hasList)
			{
				apps.AddRange(list.EnumerateArray()
					.Where(item => item.ValueKind == JsonValueKind.String)
					.Select(item => item.GetString()!));
			}
			else if (data.TryGetProperty(WidgetKeys.App, out var single) && single.ValueKind == JsonValueKind.String)
			{
				apps.Add(single.GetString()!);
			}
		}

		var fallback = data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(WidgetKeys.FallbackToPlaying, out var stored)
			&& stored.ValueKind == JsonValueKind.True;
		return new AppFilter(apps, fallback);
	}
}
