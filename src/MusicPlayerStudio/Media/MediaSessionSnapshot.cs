namespace MusicPlayerStudio.Media;

public enum MediaPlaybackStatus
{
	Stopped,
	Playing,
	Paused,
	Changing
}

public enum MediaSourceStatus
{
	Starting,
	Ready,
	Unsupported,
	Failed
}

/// <summary>
/// A cover read from a media app, already in a format Macro Deck accepts. Two covers are the same when their
/// content hash is: the bytes are only carried so they can be uploaded once.
/// </summary>
public sealed class ArtworkData : IEquatable<ArtworkData>
{
	public ArtworkData(string hash, ReadOnlyMemory<byte> content, string mediaType, string? averageColor)
	{
		ArgumentException.ThrowIfNullOrEmpty(hash);
		ArgumentException.ThrowIfNullOrEmpty(mediaType);

		Hash = hash;
		Content = content;
		MediaType = mediaType;
		AverageColor = averageColor;
	}

	public string Hash { get; }

	public ReadOnlyMemory<byte> Content { get; }

	public string MediaType { get; }

	/// <summary>The cover's average colour as <c>#rrggbb</c>, or <c>null</c> when it could not be computed.</summary>
	public string? AverageColor { get; }

	public bool Equals(ArtworkData? other)
	{
		return other is not null
			&& string.Equals(Hash, other.Hash, StringComparison.Ordinal)
			&& string.Equals(AverageColor, other.AverageColor, StringComparison.Ordinal);
	}

	public override bool Equals(object? obj)
	{
		return Equals(obj as ArtworkData);
	}

	public override int GetHashCode()
	{
		return StringComparer.Ordinal.GetHashCode(Hash);
	}
}

/// <summary>One media session as an app reports it to Windows, frozen at one read.</summary>
public sealed record MediaSessionSnapshot
{
	/// <summary>Identifies this session among the current ones. The app id, suffixed when one app has several
	/// sessions at once.</summary>
	public required string Key { get; init; }

	/// <summary>The app's AppUserModelId, what the widget stores to follow one app.</summary>
	public required string AppId { get; init; }

	public required string AppName { get; init; }

	/// <summary>Whether Windows considers this the current session, the one media keys control.</summary>
	public bool IsCurrent { get; init; }

	public string Title { get; init; } = string.Empty;

	public string Artist { get; init; } = string.Empty;

	public string Album { get; init; } = string.Empty;

	public MediaPlaybackStatus Status { get; init; }

	/// <summary>The playback position at <see cref="PositionUpdatedAt" />. <c>null</c> when the app reports
	/// no timeline.</summary>
	public TimeSpan? Position { get; init; }

	public TimeSpan? Duration { get; init; }

	public DateTimeOffset PositionUpdatedAt { get; init; }

	public bool CanTogglePlayPause { get; init; }

	public bool CanSkipNext { get; init; }

	public bool CanSkipPrevious { get; init; }

	public ArtworkData? Artwork { get; init; }

	public bool IsPlaying => Status == MediaPlaybackStatus.Playing;

	public bool HasTrack => Title.Length > 0 || Artist.Length > 0;
}
