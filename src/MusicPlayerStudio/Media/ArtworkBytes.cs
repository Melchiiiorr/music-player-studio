using System.Globalization;

namespace MusicPlayerStudio.Media;

/// <summary>The platform-free part of reading a cover: what format its bytes are, and its average colour.</summary>
internal static class ArtworkBytes
{
	internal static string? SniffMediaType(ReadOnlySpan<byte> bytes)
	{
		if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
		{
			return "image/png";
		}

		if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
		{
			return "image/jpeg";
		}

		if (bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38)
		{
			return "image/gif";
		}

		if (bytes.Length >= 12
			&& bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
			&& bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
		{
			return "image/webp";
		}

		return null;
	}

	internal static string? AverageColor(ReadOnlySpan<byte> bgra)
	{
		double red = 0, green = 0, blue = 0, weight = 0;

		for (var index = 0; index + 3 < bgra.Length; index += 4)
		{
			var alpha = bgra[index + 3] / 255.0;
			blue += bgra[index] * alpha;
			green += bgra[index + 1] * alpha;
			red += bgra[index + 2] * alpha;
			weight += alpha;
		}

		if (weight < 0.5)
		{
			return null;
		}

		return string.Create(CultureInfo.InvariantCulture,
			$"#{(int)Math.Round(red / weight):x2}{(int)Math.Round(green / weight):x2}{(int)Math.Round(blue / weight):x2}");
	}
}
