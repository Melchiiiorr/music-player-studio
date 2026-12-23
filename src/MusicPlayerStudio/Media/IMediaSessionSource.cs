namespace MusicPlayerStudio.Media;

/// <summary>
/// The media sessions apps publish to the operating system, and the transport commands they accept. Shared by
/// every widget: one reader per plugin process, however many widgets and viewers there are.
/// </summary>
public interface IMediaSessionSource
{
	MediaSourceStatus Status { get; }

	/// <summary>The sessions at the last read, in the order the operating system lists them.</summary>
	IReadOnlyList<MediaSessionSnapshot> Sessions { get; }

	/// <summary>Raised on a background thread after <see cref="Status" /> or <see cref="Sessions" /> changed.</summary>
	event EventHandler? Changed;

	/// <summary>Starts reading if it has not started yet. Safe to call any number of times.</summary>
	void EnsureStarted();

	/// <returns><c>false</c> when the session is gone or the app refused the command.</returns>
	Task<bool> TogglePlayPauseAsync(string sessionKey, CancellationToken cancellationToken = default);

	/// <returns><c>false</c> when the session is gone or the app refused the command.</returns>
	Task<bool> SkipNextAsync(string sessionKey, CancellationToken cancellationToken = default);

	/// <returns><c>false</c> when the session is gone or the app refused the command.</returns>
	Task<bool> SkipPreviousAsync(string sessionKey, CancellationToken cancellationToken = default);
}

/// <summary>Stands in where Windows media sessions do not exist, so the widget explains why it is empty.</summary>
public sealed class UnsupportedMediaSessionSource : IMediaSessionSource
{
	public MediaSourceStatus Status => MediaSourceStatus.Unsupported;

	public IReadOnlyList<MediaSessionSnapshot> Sessions => [];

	public event EventHandler? Changed
	{
		add { }
		remove { }
	}

	public void EnsureStarted()
	{
	}

	public Task<bool> TogglePlayPauseAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return Task.FromResult(false);
	}

	public Task<bool> SkipNextAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return Task.FromResult(false);
	}

	public Task<bool> SkipPreviousAsync(string sessionKey, CancellationToken cancellationToken = default)
	{
		return Task.FromResult(false);
	}
}
