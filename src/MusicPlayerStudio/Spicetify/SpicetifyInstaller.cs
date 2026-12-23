using System.Diagnostics;
using System.Reflection;
using Serilog;

namespace MusicPlayerStudio.Spicetify;

public enum SpicetifyInstallOutcome
{
	/// <summary>The extension is in place and applied: Spotify restarts with it.</summary>
	Applied,

	/// <summary>The file is in place but Spicetify could not be run: the user runs two commands.</summary>
	CopiedOnly,

	/// <summary>No Spicetify configuration folder on this PC.</summary>
	SpicetifyMissing,

	Failed
}

/// <summary>
/// Puts the plugin's extension into Spicetify's Extensions folder, adds it to Spicetify's list and runs
/// <c>spicetify apply</c>, the steps the Spicetify docs give for a manual install. Run only when the user asks for
/// it in the accounts flow.
/// </summary>
public sealed class SpicetifyInstaller
{
	public const string FileName = "music-player-studio.js";

	private readonly ILogger _logger;
	private readonly string _configFolder;
	private readonly string? _executable;

	public SpicetifyInstaller(ILogger logger, string? configFolder = null, string? executable = null)
	{
		_logger = logger.ForContext<SpicetifyInstaller>();
		_configFolder = configFolder
			?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "spicetify");
		_executable = executable ?? FindExecutable();
	}

	public static string Script()
	{
		using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MusicPlayerStudio.Spicetify." + FileName)
			?? throw new InvalidOperationException("The Spicetify extension is missing from the plugin.");
		using var reader = new StreamReader(stream);
		return reader.ReadToEnd();
	}

	/// <summary>Whether Spicetify's list names an extension, from its <c>config-xpui.ini</c> line.</summary>
	internal static bool Lists(string configText, string fileName)
	{
		foreach (var raw in configText.Split('\n'))
		{
			var line = raw.Trim();
			if (!line.StartsWith("extensions", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}

			var equals = line.IndexOf('=', StringComparison.Ordinal);
			if (equals < 0 || !string.IsNullOrWhiteSpace(line[10..equals]))
			{
				continue;
			}

			return line[(equals + 1)..].Split('|', StringSplitOptions.TrimEntries)
				.Any(name => string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase));
		}

		return false;
	}

	public async Task<SpicetifyInstallOutcome> InstallAsync(CancellationToken cancellationToken)
	{
		if (!Directory.Exists(_configFolder))
		{
			return SpicetifyInstallOutcome.SpicetifyMissing;
		}

		try
		{
			var extensions = Path.Combine(_configFolder, "Extensions");
			Directory.CreateDirectory(extensions);
			var target = Path.Combine(extensions, FileName);
			var script = Script();
			var changed = !File.Exists(target)
				|| !string.Equals(await File.ReadAllTextAsync(target, cancellationToken).ConfigureAwait(false), script, StringComparison.Ordinal);
			if (changed)
			{
				await File.WriteAllTextAsync(target, script, cancellationToken).ConfigureAwait(false);
			}

			var configPath = Path.Combine(_configFolder, "config-xpui.ini");
			var listed = File.Exists(configPath)
				&& Lists(await File.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false), FileName);
			if (_executable is null)
			{
				return SpicetifyInstallOutcome.CopiedOnly;
			}

			if (!listed && !await RunAsync("config extensions " + FileName, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false))
			{
				return SpicetifyInstallOutcome.CopiedOnly;
			}

			if ((changed || !listed) && !await RunAsync("apply", TimeSpan.FromMinutes(3), cancellationToken).ConfigureAwait(false))
			{
				return SpicetifyInstallOutcome.CopiedOnly;
			}

			return SpicetifyInstallOutcome.Applied;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			_logger.Warning(exception, "Installing the Spicetify extension failed");
			return SpicetifyInstallOutcome.Failed;
		}
	}

	private static string? FindExecutable()
	{
		var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "spicetify",
			OperatingSystem.IsWindows() ? "spicetify.exe" : "spicetify");
		if (File.Exists(local))
		{
			return local;
		}

		var name = OperatingSystem.IsWindows() ? "spicetify.exe" : "spicetify";
		foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
		{
			try
			{
				var candidate = Path.Combine(folder.Trim('"'), name);
				if (File.Exists(candidate))
				{
					return candidate;
				}
			}
			catch (ArgumentException)
			{
			}
		}

		return null;
	}

	private async Task<bool> RunAsync(string arguments, TimeSpan timeout, CancellationToken cancellationToken)
	{
		try
		{
			using var process = new Process
			{
				StartInfo = new ProcessStartInfo(_executable!, arguments)
				{
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					RedirectStandardInput = true
				}
			};
			process.Start();
			process.StandardInput.Close();
			var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			var errors = process.StandardError.ReadToEndAsync(cancellationToken);
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			limit.CancelAfter(timeout);
			try
			{
				await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				process.Kill(entireProcessTree: true);
				_logger.Warning("spicetify {Arguments} did not finish in time", arguments);
				return false;
			}

			_logger.Information("spicetify {Arguments} exited with {Code}: {Output} {Errors}", arguments, process.ExitCode,
				await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
			return process.ExitCode == 0;
		}
		catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
		{
			_logger.Warning(exception, "spicetify {Arguments} could not run", arguments);
			return false;
		}
	}
}
