using MacroDeck.Plugin.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MusicPlayerStudio.Accounts;
using MusicPlayerStudio.Media;
using MusicPlayerStudio.Media.Audio;
using MusicPlayerStudio.Widget;

namespace MusicPlayerStudio;

/// <summary>Everything the plugin is made of, in one place, so the tests build exactly what Macro Deck runs.</summary>
public static class PluginServices
{
	public static PluginHostBuilder UseMusicPlayerStudio(this PluginHostBuilder builder)
	{
		ArgumentNullException.ThrowIfNull(builder);

		return builder
			.UseLocalization(Strings.LocalizationCatalog)
			.ConfigureServices((_, services) =>
			{
				// TryAdd: a test harness supplies its own clock and media source first.
				services.TryAddSingleton(TimeProvider.System);
				services.TryAddSingleton<IMediaSessionSource>(MediaSessionSourceFactory.Create);
				services.TryAddSingleton<JellyfinTimeline>();
				services.TryAddSingleton<ArtworkPublisher>();
				services.TryAddSingleton<IAudioRouting>(AudioRoutingFactory.Create);
				services.TryAddSingleton<IMixerVolume>(provider =>
					provider.GetRequiredService<IAudioRouting>() as IMixerVolume ?? UnsupportedMixerVolume.Instance);
				services.TryAddSingleton<SpicetifyBridge>();
				services.TryAddSingleton<ISpicetifyBridge>(provider => provider.GetRequiredService<SpicetifyBridge>());
				services.TryAddSingleton<MusicServices>();
				services.TryAddSingleton<AppVolumes>();
			})
			.RegisterIntegration<PluginIntegration>();
	}
}
