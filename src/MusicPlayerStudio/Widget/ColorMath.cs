using System.Globalization;

namespace MusicPlayerStudio.Widget;

/// <summary>The few colour operations the widget needs to derive readable tints from a cover.</summary>
public static class ColorMath
{
	public const string Transparent = "transparent";

	/// <summary>Lowercase <c>#rrggbb</c> or <c>#rrggbbaa</c>, or <c>null</c> for anything else, including empty.</summary>
	public static string? Normalize(string? color)
	{
		if (string.IsNullOrWhiteSpace(color))
		{
			return null;
		}

		var value = color.Trim();
		if (value.Length == 4 && value[0] == '#' && IsHex(value.AsSpan(1)))
		{
			return string.Concat("#", new string([value[1], value[1], value[2], value[2], value[3], value[3]]))
				.ToLowerInvariant();
		}

		if ((value.Length == 7 || value.Length == 9) && value[0] == '#' && IsHex(value.AsSpan(1)))
		{
			return value.ToLowerInvariant();
		}

		return null;
	}

	public static bool TryParse(string? color, out double red, out double green, out double blue)
	{
		red = green = blue = 0;
		var normalized = Normalize(color);
		if (normalized is null)
		{
			return false;
		}

		red = int.Parse(normalized.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
		green = int.Parse(normalized.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
		blue = int.Parse(normalized.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
		return true;
	}

	/// <summary>Relative luminance in <c>0..1</c> as WCAG defines it, or <c>null</c> for an unreadable colour.</summary>
	public static double? Luminance(string? color)
	{
		if (!TryParse(color, out var red, out var green, out var blue))
		{
			return null;
		}

		return 0.2126 * Linear(red) + 0.7152 * Linear(green) + 0.0722 * Linear(blue);
	}

	/// <summary>Whether text drawn on <paramref name="background" /> should be light.</summary>
	public static bool IsDark(string? background)
	{
		return Luminance(background) is { } luminance && luminance < 0.4;
	}

	/// <summary>Blends <paramref name="color" /> towards <paramref name="target" /> by <paramref name="amount" /> (0..1).</summary>
	public static string Mix(string color, string target, double amount)
	{
		if (!TryParse(color, out var red, out var green, out var blue)
			|| !TryParse(target, out var targetRed, out var targetGreen, out var targetBlue))
		{
			return Normalize(color) ?? "#000000";
		}

		amount = Math.Clamp(amount, 0, 1);
		return Format(red + (targetRed - red) * amount,
			green + (targetGreen - green) * amount,
			blue + (targetBlue - blue) * amount);
	}

	/// <summary>A dark backdrop that keeps the cover's hue, light enough to still read as that colour.</summary>
	public static string Backdrop(string coverColor)
	{
		var mixed = Mix(coverColor, "#000000", 0.55);
		var guard = 0;
		while (Luminance(mixed) > 0.06 && guard++ < 10)
		{
			mixed = Mix(mixed, "#000000", 0.2);
		}

		return mixed;
	}

	/// <summary>
	/// A vivid colour in the cover's hue, for the progress bar and the play button on a dark backdrop. A cover's
	/// average is usually a muddy mid-tone, so its saturation is raised and its lightness brought into a band that
	/// stands out; a cover with no real hue (black and white, grey) gives a soft white instead of a tinted grey.
	/// </summary>
	/// <param name="onLight">Whether the accent sits on a light face, which needs a deep tone instead.</param>
	public static string Accent(string coverColor, bool onLight = false)
	{
		if (!TryParse(coverColor, out var red, out var green, out var blue))
		{
			return onLight ? "#202024" : "#ffffff";
		}

		var (hue, saturation, _) = ToHsl(red, green, blue);
		if (saturation < 0.08)
		{
			return onLight ? "#3a3a40" : "#e8e8ec";
		}

		return FromHsl(hue, Math.Clamp(saturation * 1.6, 0.55, 0.85), onLight ? 0.42 : 0.68);
	}

	/// <summary>Hue in degrees, saturation and lightness in <c>0..1</c>.</summary>
	internal static (double Hue, double Saturation, double Lightness) ToHsl(double red, double green, double blue)
	{
		var max = Math.Max(red, Math.Max(green, blue));
		var min = Math.Min(red, Math.Min(green, blue));
		var lightness = (max + min) / 2;
		var delta = max - min;
		if (delta < 1e-9)
		{
			return (0, 0, lightness);
		}

		var saturation = delta / (1 - Math.Abs(2 * lightness - 1));
		double hue;
		if (max == red)
		{
			hue = 60 * (((green - blue) / delta) % 6);
		}
		else if (max == green)
		{
			hue = 60 * ((blue - red) / delta + 2);
		}
		else
		{
			hue = 60 * ((red - green) / delta + 4);
		}

		if (hue < 0)
		{
			hue += 360;
		}

		return (hue, Math.Clamp(saturation, 0, 1), lightness);
	}

	internal static string FromHsl(double hue, double saturation, double lightness)
	{
		var chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
		var segment = (hue % 360 + 360) % 360 / 60;
		var second = chroma * (1 - Math.Abs(segment % 2 - 1));
		var (red, green, blue) = (int)Math.Floor(segment) switch
		{
			0 => (chroma, second, 0.0),
			1 => (second, chroma, 0.0),
			2 => (0.0, chroma, second),
			3 => (0.0, second, chroma),
			4 => (second, 0.0, chroma),
			_ => (chroma, 0.0, second)
		};

		var match = lightness - chroma / 2;
		return Format(red + match, green + match, blue + match);
	}

	/// <summary>Black or white, whichever reads better on <paramref name="background" />.</summary>
	public static string OnColor(string background)
	{
		return Luminance(background) is { } luminance && luminance > 0.45 ? "#000000" : "#ffffff";
	}

	/// <summary>The colour as <c>#rrggbb</c> or <c>#rrggbbaa</c>, with <c>transparent</c> as <c>#00000000</c>, for
	/// properties that only take hex.</summary>
	public static string ToHex(string color)
	{
		return string.Equals(color, Transparent, StringComparison.OrdinalIgnoreCase)
			? "#00000000"
			: Normalize(color) ?? "#00000000";
	}

	/// <summary><c>#rrggbb</c> without any alpha, for properties that only accept opaque colours.</summary>
	public static string Opaque(string color)
	{
		return Normalize(color) is { } normalized ? normalized[..7] : "#000000";
	}

	/// <summary>The same colour at <paramref name="opacity" /> (0..1), as <c>#rrggbbaa</c>.</summary>
	public static string WithOpacity(string color, double opacity)
	{
		var normalized = Normalize(color) ?? "#ffffff";
		var alpha = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
		return string.Create(CultureInfo.InvariantCulture, $"{normalized[..7]}{alpha:x2}");
	}

	private static string Format(double red, double green, double blue)
	{
		return string.Create(CultureInfo.InvariantCulture,
			$"#{ToByte(red):x2}{ToByte(green):x2}{ToByte(blue):x2}");
	}

	private static int ToByte(double channel)
	{
		return (int)Math.Round(Math.Clamp(channel, 0, 1) * 255);
	}

	private static double Linear(double channel)
	{
		return channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
	}

	private static bool IsHex(ReadOnlySpan<char> value)
	{
		foreach (var ch in value)
		{
			if (!char.IsAsciiHexDigit(ch))
			{
				return false;
			}
		}

		return true;
	}
}
