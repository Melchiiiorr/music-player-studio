using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace MusicPlayerStudio.Media.Audio;

internal static class AudioRoutingFactory
{
	/// <summary>Per-app outputs exist since Windows 10 1803 (build 17134).</summary>
	public static IAudioRouting Create(IServiceProvider services)
	{
		return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134)
			? new WindowsAudioRouting(services.GetRequiredService<ILogger>())
			: UnsupportedAudioRouting.Instance;
	}
}
