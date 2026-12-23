using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace MusicPlayerStudio.Media;

internal static class MediaSessionSourceFactory
{
	public static IMediaSessionSource Create(IServiceProvider services)
	{
		if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
		{
			return new UnsupportedMediaSessionSource();
		}

		return new WindowsMediaSessionSource(
			services.GetRequiredService<ILogger>(),
			services.GetRequiredService<TimeProvider>());
	}
}
