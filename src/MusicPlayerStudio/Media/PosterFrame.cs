namespace MusicPlayerStudio.Media;

/// <summary>
/// Fits a tall picture, such as a film's or a series' poster, into the square covers are shown in: whole, in the
/// middle, over a dark blur of itself. Cropped to a square, a poster loses its title or its faces.
/// </summary>
internal static class PosterFrame
{
	/// <summary>Taller than this for its width, a picture is a poster rather than a cover.</summary>
	private const double TallRatio = 1.2;

	private const int BlurCells = 12;
	private const double Dim = 0.5;

	public static bool IsPoster(uint width, uint height)
	{
		return width > 0 && height >= width * TallRatio;
	}

	/// <param name="pixels">The poster as BGRA, 4 bytes a pixel, row by row.</param>
	/// <returns>A square of <paramref name="height" /> pixels, in the same format and opaque.</returns>
	public static byte[] Square(byte[] pixels, int width, int height)
	{
		ArgumentNullException.ThrowIfNull(pixels);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
		ArgumentOutOfRangeException.ThrowIfLessThan(height, width);
		ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, width * height * 4);

		var cells = Blur(Blur(Cells(pixels, width, height)));
		var square = new byte[height * height * 4];
		var left = (height - width) / 2;
		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < height; x++)
			{
				if (x < left || x >= left + width)
				{
					Sample(cells, (x + 0.5) / height, (y + 0.5) / height, square.AsSpan(((y * height) + x) * 4, 4));
				}
			}

			var row = square.AsSpan(((y * height) + left) * 4, width * 4);
			pixels.AsSpan(y * width * 4, width * 4).CopyTo(row);
			for (var alpha = 3; alpha < row.Length; alpha += 4)
			{
				row[alpha] = 255;
			}
		}

		return square;
	}

	/// <summary>The average colours of the poster's middle square, on a coarse grid.</summary>
	private static double[,,] Cells(byte[] pixels, int width, int height)
	{
		var cells = new double[BlurCells, BlurCells, 3];
		var counts = new int[BlurCells, BlurCells];
		var top = (height - width) / 2;
		for (var y = 0; y < width; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var row = y * BlurCells / width;
				var column = x * BlurCells / width;
				var at = (((top + y) * width) + x) * 4;
				for (var channel = 0; channel < 3; channel++)
				{
					cells[row, column, channel] += pixels[at + channel];
				}

				counts[row, column]++;
			}
		}

		for (var row = 0; row < BlurCells; row++)
		{
			for (var column = 0; column < BlurCells; column++)
			{
				for (var channel = 0; channel < 3; channel++)
				{
					cells[row, column, channel] /= Math.Max(1, counts[row, column]);
				}
			}
		}

		return cells;
	}

	private static double[,,] Blur(double[,,] cells)
	{
		var blurred = new double[BlurCells, BlurCells, 3];
		for (var row = 0; row < BlurCells; row++)
		{
			for (var column = 0; column < BlurCells; column++)
			{
				for (var channel = 0; channel < 3; channel++)
				{
					var sum = 0.0;
					for (var dy = -1; dy <= 1; dy++)
					{
						for (var dx = -1; dx <= 1; dx++)
						{
							sum += cells[Math.Clamp(row + dy, 0, BlurCells - 1), Math.Clamp(column + dx, 0, BlurCells - 1), channel];
						}
					}

					blurred[row, column, channel] = sum / 9;
				}
			}
		}

		return blurred;
	}

	private static void Sample(double[,,] cells, double u, double v, Span<byte> pixel)
	{
		var x = Math.Clamp((u * BlurCells) - 0.5, 0, BlurCells - 1);
		var y = Math.Clamp((v * BlurCells) - 0.5, 0, BlurCells - 1);
		var (x0, y0) = ((int)x, (int)y);
		var (x1, y1) = (Math.Min(x0 + 1, BlurCells - 1), Math.Min(y0 + 1, BlurCells - 1));
		var (fx, fy) = (x - x0, y - y0);
		for (var channel = 0; channel < 3; channel++)
		{
			var upper = (cells[y0, x0, channel] * (1 - fx)) + (cells[y0, x1, channel] * fx);
			var lower = (cells[y1, x0, channel] * (1 - fx)) + (cells[y1, x1, channel] * fx);
			pixel[channel] = (byte)Math.Clamp(((upper * (1 - fy)) + (lower * fy)) * Dim, 0, 255);
		}

		pixel[3] = 255;
	}
}
