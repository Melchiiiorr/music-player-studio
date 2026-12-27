using System.Security.Cryptography;

namespace MusicPlayerStudio.Media;

/// <summary>Turns a downloaded picture into a cover, with Windows' own codecs where they are.</summary>
internal static class PictureDecoder
{
	public static Task<ArtworkData?> DecodeAsync(byte[] bytes, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(bytes);

		if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
		{
			return WindowsArtworkReader.DecodeAsync(bytes, cancellationToken);
		}

		return Task.FromResult(ArtworkBytes.SniffMediaType(bytes) is { } type
			? new ArtworkData(Convert.ToHexStringLower(SHA256.HashData(bytes))[..32], bytes, type, null)
			: null);
	}
}
