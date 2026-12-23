using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Model.Resources;
using Serilog;

namespace MusicPlayerStudio.Widget;

/// <summary>
/// The cover the widget picker's sample and the developer previews show: an original illustration bundled with
/// the plugin, registered once per session with Macro Deck. Without it the sample shows the placeholder note.
/// </summary>
public static class SampleCover
{
	public const string ResourceName = "sample-cover";

	/// <summary>The cover's average colour, for the sample's tints.</summary>
	public const string AverageColor = "#65354f";

	private const string ManifestResourceName = "MusicPlayerStudio.Resources.sample-cover.jpg";

	private static UiResource? _current;

	/// <summary>The registered cover, or <c>null</c> before registration or when it failed.</summary>
	public static UiResource? Current => Volatile.Read(ref _current);

	/// <summary>Registers the bundled cover. Never throws: a sample without its cover still draws.</summary>
	public static async Task RegisterAsync(IUiResourceRegistry registry, ILogger logger, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(registry);
		ArgumentNullException.ThrowIfNull(logger);

		try
		{
			var content = ReadBundled();
			if (content is null)
			{
				logger.Warning("The sample cover is missing from the plugin");
				return;
			}

			var handle = await registry.RegisterAsync(ResourceName, content, "image/jpeg", cancellationToken)
				.ConfigureAwait(false);
			Volatile.Write(ref _current, handle);
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
		}
		catch (Exception exception)
		{
			logger.Debug(exception, "The sample cover could not be registered");
		}
	}

	internal static byte[]? ReadBundled()
	{
		using var stream = typeof(SampleCover).Assembly.GetManifestResourceStream(ManifestResourceName);
		if (stream is null)
		{
			return null;
		}

		using var buffer = new MemoryStream();
		stream.CopyTo(buffer);
		return buffer.ToArray();
	}
}
