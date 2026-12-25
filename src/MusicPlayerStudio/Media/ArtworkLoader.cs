using Serilog;

namespace MusicPlayerStudio.Media;

/// <summary>
/// Reads each session's cover in the background, so that a new title never waits for it. A cover is often a link
/// that Windows downloads when it is opened, which takes from a tenth of a second to several seconds.
///
/// <para>
/// Until a new track's cover is there, the previous one stays for up to <see cref="KeepPrevious" />, which avoids a
/// flash of the placeholder. Apps also publish the title before the cover, so a cover that is missing or still the
/// previous track's is read again a few times.
/// </para>
/// </summary>
internal sealed class ArtworkLoader
{
	internal static readonly TimeSpan KeepPrevious = TimeSpan.FromSeconds(2);

	/// <summary>Several notices usually come for one track: they share a reading.</summary>
	internal static readonly TimeSpan NoticeSpacing = TimeSpan.FromMilliseconds(400);

	internal static readonly TimeSpan ForgetAfter = TimeSpan.FromSeconds(6);

	private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(8);

	/// <summary>How long after a reading that gave nothing new the next one starts.</summary>
	private static readonly TimeSpan[] _retries =
	[
		TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(700), TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)
	];

	private readonly TimeProvider _time;
	private readonly Action _loaded;
	private readonly ILogger _logger;
	private readonly CancellationToken _stopping;
	private readonly Lock _gate = new();
	private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

	/// <param name="loaded">Called on a background thread once a reading ended.</param>
	public ArtworkLoader(TimeProvider time, Action loaded, ILogger logger, CancellationToken stopping)
	{
		_time = time;
		_loaded = loaded;
		_logger = logger;
		_stopping = stopping;
	}

	/// <summary>The app said its track or cover changed: the cover is read again even if one is known.</summary>
	public void Notice(string sessionKey)
	{
		lock (_gate)
		{
			if (_entries.TryGetValue(sessionKey, out var entry))
			{
				entry.Noticed = true;
			}
		}
	}

	/// <summary>The cover to show now for <paramref name="trackKey" />. Never waits: starts a reading when one is
	/// due. <paramref name="read" /> is <c>null</c> when the app offers no cover.</summary>
	public ArtworkData? Get(string sessionKey, string trackKey, Func<CancellationToken, Task<ArtworkData?>>? read)
	{
		lock (_gate)
		{
			var now = _time.GetUtcNow();
			if (!_entries.TryGetValue(sessionKey, out var entry) || entry.TrackKey != trackKey)
			{
				entry = new Entry(trackKey, now, entry is null ? null : Shown(entry, now));
				_entries[sessionKey] = entry;
			}

			if (read is not null && IsDue(entry, now))
			{
				entry.Attempts++;
				entry.Noticed = false;
				entry.Loading = true;
				entry.LastStart = now;
				_ = LoadAsync(sessionKey, entry, read);
			}

			return Shown(entry, now);
		}
	}

	/// <summary>The cover shown last, for a moment when the app's track could not be read.</summary>
	public ArtworkData? Current(string sessionKey)
	{
		lock (_gate)
		{
			return _entries.TryGetValue(sessionKey, out var entry) ? Shown(entry, _time.GetUtcNow()) : null;
		}
	}

	/// <summary>Forgets the sessions gone for longer than <see cref="ForgetAfter" />: many apps close theirs and open
	/// another at each track, and the cover shown must survive that.</summary>
	public void Keep(IReadOnlySet<string> sessionKeys)
	{
		lock (_gate)
		{
			var now = _time.GetUtcNow();
			foreach (var (key, entry) in _entries.ToList())
			{
				if (sessionKeys.Contains(key))
				{
					entry.GoneSince = null;
				}
				else if (now - (entry.GoneSince ??= now) >= ForgetAfter)
				{
					_entries.Remove(key);
				}
			}
		}
	}

	private static ArtworkData? Shown(Entry entry, DateTimeOffset now)
	{
		return entry.Own ?? (now - entry.Since < KeepPrevious ? entry.Previous : null);
	}

	private static bool IsDue(Entry entry, DateTimeOffset now)
	{
		if (entry.Loading)
		{
			return false;
		}

		if (entry.Attempts == 0)
		{
			return true;
		}

		if (entry.Noticed)
		{
			return now - entry.LastStart >= NoticeSpacing;
		}

		var settled = entry.Own is not null && !entry.Own.Equals(entry.Previous);
		return !settled
			&& entry.Attempts <= _retries.Length
			&& now - entry.LastEnd >= _retries[entry.Attempts - 1];
	}

	private async Task LoadAsync(string sessionKey, Entry entry, Func<CancellationToken, Task<ArtworkData?>> read)
	{
		await Task.Yield();
		ArtworkData? artwork = null;
		try
		{
			artwork = await read(_stopping).WaitAsync(_timeout, _time, _stopping).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
		{
			return;
		}
		catch (Exception exception)
		{
			_logger.Debug(exception, "Reading the cover of {SessionKey} failed", sessionKey);
		}

		lock (_gate)
		{
			entry.Loading = false;
			entry.LastEnd = _time.GetUtcNow();
			entry.Own = artwork ?? entry.Own;
		}

		_loaded();
	}

	private sealed class Entry(string trackKey, DateTimeOffset since, ArtworkData? previous)
	{
		public string TrackKey { get; } = trackKey;

		public DateTimeOffset Since { get; } = since;

		public ArtworkData? Previous { get; } = previous;

		public ArtworkData? Own { get; set; }

		public int Attempts { get; set; }

		public bool Loading { get; set; }

		public bool Noticed { get; set; }

		public DateTimeOffset LastStart { get; set; }

		public DateTimeOffset LastEnd { get; set; }

		public DateTimeOffset? GoneSince { get; set; }
	}
}
