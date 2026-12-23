using MacroDeck.Plugin.Hosting;
using MacroDeck.Plugin.Serilog;
using MusicPlayerStudio;

var plugin = MacroDeckPlugin.CreatePlugin(args)
	.UseMacroDeckLogging()
	.UseMusicPlayerStudio()
	.Build();

await plugin.RunAsync();
