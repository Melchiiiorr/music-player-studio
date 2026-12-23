using System.Security.Cryptography;
using System.Text;
using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Resources;
using MusicPlayerStudio.Media;
using Serilog;

namespace MusicPlayerStudio.Widget;

/// <summary>
/// Uploads covers to Macro Deck as UI resources, once per cover however many widgets and viewers show it.
///
/// <para>
/// Each media session gets one fixed resource name, so a new track replaces the previous cover's bytes rather
/// than adding to the plugin's quota. Uploads for one name run one after another, because two overlapping
/// registrations of the same name can finish out of order and leave the older cover in place.
/// </para>
/// </summary>
public sealed class ArtworkPublisher
{
	private static readonly TimeSpan _failureBackoff = TimeSpan.FromSeconds(30);

	private readonly ILogger _logger;
	private readonly TimeProvider _time;
	private readonly Lock _gate = new();
	private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
	private readonly Dictionary<string, SemaphoreSlim> _nameLocks = new(StringComparer.Ordinal);

	private IUiResourceRegistry? _registry;
	private int _generation;

	public ArtworkPublisher(ILogger logger, TimeProvider time, IMediaSessionSource source)
	{
		ArgumentNullException.ThrowIfNull(source);

		_logger = logger.ForContext<ArtworkPublisher>();
		_time = time;

		// A cover only matters while its session exists. Browsers in particular open and close a session per
		// tab, so without this the covers of long-gone tabs would pile up in the plugin's resource quota.
		source.Changed += (_, _) => Prune(source.Sessions.Select(session => session.Key));
	}

	/// <summary>Raised after the registry changed, so every widget asks for its cover again.</summary>
	public event EventHandler? Reset;

	/// <summary>
	/// Uses <paramref name="registry" /> from now on. Resources live as long as the plugin's session with Macro
	/// Deck, and a new session comes with a new initialization, so everything uploaded before is forgotten.
	/// </summary>
	public void Attach(IUiResourceRegistry registry)
	{
		ArgumentNullException.ThrowIfNull(registry);

		lock (_gate)
		{
			_registry = registry;
			_generation++;
			_entries.Clear();
		}

		try
		{
			Reset?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception exception)
		{
			_logger.Error(exception, "An artwork reset handler failed");
		}
	}

	/// <summary>The handle of <paramref name="artwork" /> if it has already been uploaded, otherwise <c>null</c>.</summary>
	public UiResource? TryGet(string sessionKey, ArtworkData artwork)
	{
		lock (_gate)
		{
			return _entries.TryGetValue(ResourceName(sessionKey), out var entry)
				&& entry.Hash == artwork.Hash
				&& entry.Task.IsCompletedSuccessfully
					? entry.Task.Result
					: null;
		}
	}

	/// <summary>
	/// Uploads <paramref name="artwork" /> unless it already is, and returns its handle. <c>null</c> when there
	/// is nowhere to upload to yet, or the upload failed (retried after a pause, never in a loop).
	/// </summary>
	public Task<UiResource?> PublishAsync(string sessionKey, ArtworkData artwork, CancellationToken cancellationToken = default)
	{
		return PublishNamedAsync(ResourceName(sessionKey), artwork, cancellationToken);
	}

	/// <summary>Largest picture accepted as a custom icon.</summary>
	internal const int MaxIconBytes = 2 * 1024 * 1024;

	/// <summary>
	/// Uploads a picture file chosen as a widget's icon (PNG, JPEG, GIF or WebP, up to 2 MB), once per file
	/// content. <c>null</c> when the file is missing, too big or not a picture. Icons are never pruned with the
	/// covers.
	/// </summary>
	public async Task<UiResource?> PublishIconAsync(string path, CancellationToken cancellationToken = default)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return null;
		}

		byte[] bytes;
		try
		{
			var file = new FileInfo(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
			if (!file.Exists || file.Length is 0 or > MaxIconBytes)
			{
				_logger.Warning("The icon file {Path} is missing, empty or bigger than 2 MB", path);
				return null;
			}

			bytes = await File.ReadAllBytesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
			or NotSupportedException)
		{
			_logger.Warning(exception, "The icon file {Path} could not be read", path);
			return null;
		}

		if (Media.ArtworkBytes.SniffMediaType(bytes) is not { } mediaType)
		{
			_logger.Warning("The icon file {Path} is not a PNG, JPEG, GIF or WebP picture", path);
			return null;
		}

		var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
		var name = "icon-" + hash[..24];
		return await PublishNamedAsync(name, new ArtworkData(hash, bytes, mediaType, null), cancellationToken).ConfigureAwait(false);
	}

	private Task<UiResource?> PublishNamedAsync(string name, ArtworkData artwork, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(artwork);

		lock (_gate)
		{
			if (_registry is not { } registry)
			{
				return Task.FromResult<UiResource?>(null);
			}

			if (_entries.TryGetValue(name, out var existing) && existing.Hash == artwork.Hash)
			{
				var retry = existing.Task.IsCompleted
					&& existing.Task.Result is null
					&& _time.GetUtcNow() - existing.StartedAt > _failureBackoff;
				if (!retry)
				{
					return existing.Task;
				}
			}

			if (!_nameLocks.TryGetValue(name, out var nameLock))
			{
				nameLock = new SemaphoreSlim(1, 1);
				_nameLocks[name] = nameLock;
			}

			var task = UploadAsync(registry, nameLock, name, artwork, _generation, cancellationToken);
			_entries[name] = new Entry(artwork.Hash, task, _time.GetUtcNow());
			return task;
		}
	}

	/// <summary>Forgets the covers of sessions not in <paramref name="liveSessionKeys" /> and frees their
	/// resources in Macro Deck.</summary>
	public void Prune(IEnumerable<string> liveSessionKeys)
	{
		ArgumentNullException.ThrowIfNull(liveSessionKeys);

		IUiResourceRegistry registry;
		List<(string Name, SemaphoreSlim Lock)> dead;
		lock (_gate)
		{
			if (_registry is null || _entries.Count == 0)
			{
				return;
			}

			registry = _registry;
			var live = liveSessionKeys.Select(ResourceName).ToHashSet(StringComparer.Ordinal);
			dead = [];
			// Only covers follow the sessions; custom icons stay.
			foreach (var name in _entries.Keys.Where(name => name.StartsWith("cover-", StringComparison.Ordinal) && !live.Contains(name)).ToList())
			{
				_entries.Remove(name);
				if (_nameLocks.TryGetValue(name, out var nameLock))
				{
					dead.Add((name, nameLock));
				}
			}
		}

		foreach (var (name, nameLock) in dead)
		{
			_ = RemoveAsync(registry, nameLock, name);
		}
	}

	internal static string ResourceName(string sessionKey)
	{
		var digest = SHA256.HashData(Encoding.UTF8.GetBytes(sessionKey));
		return "cover-" + Convert.ToHexStringLower(digest)[..24];
	}

	private async Task<UiResource?> UploadAsync(
		IUiResourceRegistry registry,
		SemaphoreSlim nameLock,
		string name,
		ArtworkData artwork,
		int generation,
		CancellationToken cancellationToken)
	{
		await Task.Yield();

		try
		{
			await nameLock.WaitAsync(cancellationToken).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
			return null;
		}

		try
		{
			lock (_gate)
			{
				// Superseded while waiting for the name: uploading now could overwrite the newer cover.
				if (generation != _generation
					|| !_entries.TryGetValue(name, out var current)
					|| current.Hash != artwork.Hash)
				{
					return null;
				}
			}

			return await registry.RegisterAsync(name, artwork.Content, artwork.MediaType, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			_logger.Warning(exception, "Uploading a cover as {ResourceName} failed", name);
			return null;
		}
		finally
		{
			nameLock.Release();
		}
	}

	private async Task RemoveAsync(IUiResourceRegistry registry, SemaphoreSlim nameLock, string name)
	{
		await Task.Yield();
		await nameLock.WaitAsync().ConfigureAwait(false);
		try
		{
			lock (_gate)
			{
				// The session came back meanwhile and has its cover under this name again: keep it.
				if (_entries.ContainsKey(name) || !ReferenceEquals(registry, _registry))
				{
					return;
				}
			}

			await registry.RemoveAsync(name).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			_logger.Debug(exception, "Removing the cover {ResourceName} failed", name);
		}
		finally
		{
			nameLock.Release();
		}
	}

	private sealed record Entry(string Hash, Task<UiResource?> Task, DateTimeOffset StartedAt);
}
