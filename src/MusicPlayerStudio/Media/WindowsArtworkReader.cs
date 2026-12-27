using System.Runtime.InteropServices.WindowsRuntime;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace MusicPlayerStudio.Media;

/// <summary>
/// Turns the thumbnail a media app hands Windows into a cover Macro Deck accepts: PNG, JPEG, GIF or WebP up to
/// <see cref="KeepOriginalBytes" /> is kept as it is. Anything else, such as a bitmap or a heavy picture, is
/// re-encoded as a JPEG (a PNG if that fails) of at most <see cref="MaxEdge" /> pixels, so a cover stays small
/// in Macro Deck's per-plugin resource quota. A poster is framed in a square (<see cref="PosterFrame" />). Also measures the cover's average colour for the widget's tints.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal static class WindowsArtworkReader
{
	private const int KeepOriginalBytes = 1_000_000;

	/// <summary>What Macro Deck accepts for one resource.</summary>
	private const int MaxBytes = 2 * 1024 * 1024;

	private const uint MaxEdge = 640;
	private const uint ColorSampleEdge = 24;

	public static async Task<ArtworkData?> ReadAsync(IRandomAccessStreamReference reference, CancellationToken cancellationToken)
	{
		byte[] original;
		using (var stream = await reference.OpenReadAsync().AsTask(cancellationToken).ConfigureAwait(false))
		{
			if (stream.Size == 0 || stream.Size > 32_000_000)
			{
				return null;
			}

			original = await ReadAllAsync(stream, cancellationToken).ConfigureAwait(false);
		}

		return await DecodeAsync(original, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>The same for a picture file's bytes.</summary>
	public static async Task<ArtworkData?> DecodeAsync(byte[] original, CancellationToken cancellationToken)
	{
		if (original.Length == 0)
		{
			return null;
		}

		var mediaType = ArtworkBytes.SniffMediaType(original);
		var content = mediaType is not null && original.Length <= KeepOriginalBytes ? original : null;
		string? averageColor = null;

		try
		{
			using var decodable = await ToStreamAsync(original, cancellationToken).ConfigureAwait(false);
			var decoder = await BitmapDecoder.CreateAsync(decodable).AsTask(cancellationToken).ConfigureAwait(false);
			averageColor = await AverageColorAsync(decoder, cancellationToken).ConfigureAwait(false);

			if (PosterFrame.IsPoster(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight)
				&& decoder.OrientedPixelWidth == decoder.PixelWidth
				&& await FramePosterAsync(decoder, cancellationToken).ConfigureAwait(false) is { } framed)
			{
				(content, mediaType) = (framed, "image/jpeg");
			}

			if (content is null)
			{
				(content, mediaType) = await ReencodeAsync(decoder, cancellationToken).ConfigureAwait(false);
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			// A thumbnail Windows cannot decode is still shown when it is already in an accepted format; only
			// its colour is missing then.
			if (content is null)
			{
				return null;
			}
		}

		if (content is null || content.Length == 0 || content.Length > MaxBytes || mediaType is null)
		{
			return null;
		}

		var hash = Convert.ToHexStringLower(SHA256.HashData(content))[..32];
		return new ArtworkData(hash, content, mediaType, averageColor);
	}

	private static async Task<byte[]> ReadAllAsync(IRandomAccessStreamWithContentType stream, CancellationToken cancellationToken)
	{
		var size = (uint)stream.Size;
		var buffer = new Windows.Storage.Streams.Buffer(size);
		var read = await stream.ReadAsync(buffer, size, InputStreamOptions.None).AsTask(cancellationToken).ConfigureAwait(false);
		return read.ToArray();
	}

	private static async Task<InMemoryRandomAccessStream> ToStreamAsync(byte[] bytes, CancellationToken cancellationToken)
	{
		var stream = new InMemoryRandomAccessStream();
		try
		{
			await stream.WriteAsync(bytes.AsBuffer()).AsTask(cancellationToken).ConfigureAwait(false);
			stream.Seek(0);
			return stream;
		}
		catch
		{
			stream.Dispose();
			throw;
		}
	}

	private static async Task<string?> AverageColorAsync(BitmapDecoder decoder, CancellationToken cancellationToken)
	{
		var transform = new BitmapTransform
		{
			ScaledWidth = ColorSampleEdge,
			ScaledHeight = ColorSampleEdge,
			InterpolationMode = BitmapInterpolationMode.Fant
		};

		var provider = await decoder.GetPixelDataAsync(
				BitmapPixelFormat.Bgra8,
				BitmapAlphaMode.Straight,
				transform,
				ExifOrientationMode.IgnoreExifOrientation,
				ColorManagementMode.DoNotColorManage)
			.AsTask(cancellationToken)
			.ConfigureAwait(false);

		return ArtworkBytes.AverageColor(provider.DetachPixelData());
	}

	private static async Task<byte[]?> FramePosterAsync(BitmapDecoder decoder, CancellationToken cancellationToken)
	{
		var height = Math.Min(MaxEdge, decoder.PixelHeight);
		var width = Math.Clamp((uint)Math.Round((double)decoder.PixelWidth * height / decoder.PixelHeight), 1u, height);
		var transform = new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant };
		var provider = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
				ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)
			.AsTask(cancellationToken)
			.ConfigureAwait(false);
		var square = PosterFrame.Square(provider.DetachPixelData(), (int)width, (int)height);

		using var output = new InMemoryRandomAccessStream();
		var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, JpegOptions())
			.AsTask(cancellationToken)
			.ConfigureAwait(false);
		encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, height, height, 96, 96, square);
		await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);
		return await ReadOutputAsync(output, cancellationToken).ConfigureAwait(false);
	}

	private static BitmapPropertySet JpegOptions()
	{
		return new BitmapPropertySet
		{
			["ImageQuality"] = new BitmapTypedValue(0.88, Windows.Foundation.PropertyType.Single)
		};
	}

	/// <summary>A JPEG of at most <see cref="MaxEdge" /> pixels, or a PNG when the JPEG encoder refuses.</summary>
	private static async Task<(byte[]? Content, string? MediaType)> ReencodeAsync(
		BitmapDecoder decoder,
		CancellationToken cancellationToken)
	{
		try
		{
			var jpeg = await EncodeAsync(decoder, BitmapEncoder.JpegEncoderId, BitmapAlphaMode.Ignore, cancellationToken)
				.ConfigureAwait(false);
			if (jpeg is { Length: > 0 })
			{
				return (jpeg, "image/jpeg");
			}
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			// Some pixel formats the JPEG encoder will not take; a PNG takes them all.
		}

		var png = await EncodeAsync(decoder, BitmapEncoder.PngEncoderId, BitmapAlphaMode.Straight, cancellationToken)
			.ConfigureAwait(false);
		return (png, png is null ? null : "image/png");
	}

	private static async Task<byte[]?> EncodeAsync(
		BitmapDecoder decoder,
		Guid encoderId,
		BitmapAlphaMode alphaMode,
		CancellationToken cancellationToken)
	{
		var width = decoder.OrientedPixelWidth;
		var height = decoder.OrientedPixelHeight;
		if (width == 0 || height == 0)
		{
			return null;
		}

		var scale = Math.Min(1.0, (double)MaxEdge / Math.Max(width, height));
		var transform = new BitmapTransform
		{
			ScaledWidth = Math.Max(1u, (uint)Math.Round(width * scale)),
			ScaledHeight = Math.Max(1u, (uint)Math.Round(height * scale)),
			InterpolationMode = BitmapInterpolationMode.Fant
		};

		using var bitmap = await decoder.GetSoftwareBitmapAsync(
				BitmapPixelFormat.Bgra8,
				alphaMode,
				transform,
				ExifOrientationMode.RespectExifOrientation,
				ColorManagementMode.DoNotColorManage)
			.AsTask(cancellationToken)
			.ConfigureAwait(false);

		using var output = new InMemoryRandomAccessStream();
		BitmapEncoder encoder;
		if (encoderId == BitmapEncoder.JpegEncoderId)
		{
			encoder = await BitmapEncoder.CreateAsync(encoderId, output, JpegOptions())
				.AsTask(cancellationToken)
				.ConfigureAwait(false);
		}
		else
		{
			encoder = await BitmapEncoder.CreateAsync(encoderId, output)
				.AsTask(cancellationToken)
				.ConfigureAwait(false);
		}

		encoder.SetSoftwareBitmap(bitmap);
		await encoder.FlushAsync().AsTask(cancellationToken).ConfigureAwait(false);
		return await ReadOutputAsync(output, cancellationToken).ConfigureAwait(false);
	}

	private static async Task<byte[]?> ReadOutputAsync(InMemoryRandomAccessStream output, CancellationToken cancellationToken)
	{
		var size = (uint)output.Size;
		if (size == 0)
		{
			return null;
		}

		output.Seek(0);
		var buffer = new Windows.Storage.Streams.Buffer(size);
		var read = await output.ReadAsync(buffer, size, InputStreamOptions.None).AsTask(cancellationToken).ConfigureAwait(false);
		return read.ToArray();
	}
}
