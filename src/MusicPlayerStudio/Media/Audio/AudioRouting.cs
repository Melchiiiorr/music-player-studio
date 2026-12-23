namespace MusicPlayerStudio.Media.Audio;

/// <summary>An output device: speakers, a headset, a monitor's audio.</summary>
public sealed record AudioOutput(string Id, string Name, bool IsDefault);

/// <summary>Where an app's sound goes.</summary>
/// <param name="OutputId">The output the app is routed to, or <c>null</c> when it follows the system default.</param>
/// <param name="HasProcess">Whether a process of the app was found; without one nothing can be routed.</param>
public sealed record AppRoute(string? OutputId, bool HasProcess);

public enum AudioRoutingStatus
{
	Ready,
	Unsupported,
	Failed
}

/// <summary>
/// Lists the output devices and routes one app to one of them, the way Windows' volume mixer does. Reads are
/// cheap enough to make on demand; nothing is cached across calls, so a headset plugged in shows at once.
/// </summary>
public interface IAudioRouting
{
	AudioRoutingStatus Status { get; }

	IReadOnlyList<AudioOutput> GetOutputs();

	AppRoute GetRoute(string appId, string appName);

	/// <summary>Routes the app to <paramref name="outputId" />, or back to the system default when it is
	/// <c>null</c>. Returns whether a process of the app was found and routed.</summary>
	bool SetRoute(string appId, string appName, string? outputId);
}

internal sealed class UnsupportedAudioRouting : IAudioRouting
{
	public static readonly UnsupportedAudioRouting Instance = new();

	public AudioRoutingStatus Status => AudioRoutingStatus.Unsupported;

	public IReadOnlyList<AudioOutput> GetOutputs()
	{
		return [];
	}

	public AppRoute GetRoute(string appId, string appName)
	{
		return new AppRoute(null, false);
	}

	public bool SetRoute(string appId, string appName, string? outputId)
	{
		return false;
	}
}

/// <summary>
/// An app's level in Windows' volume mixer: the slider next to the app, not the PC's volume and not the app's own.
/// Works for every app that plays sound, with no account.
/// </summary>
public interface IMixerVolume
{
	bool IsSupported { get; }

	/// <summary>The app's mixer level in percent, or <c>null</c> when it has no audio session yet.</summary>
	int? GetVolume(string appId, string appName);

	/// <summary>Sets every session of the app; returns whether one was found.</summary>
	bool SetVolume(string appId, string appName, int percent);
}

internal sealed class UnsupportedMixerVolume : IMixerVolume
{
	public static readonly UnsupportedMixerVolume Instance = new();

	public bool IsSupported => false;

	public int? GetVolume(string appId, string appName)
	{
		return null;
	}

	public bool SetVolume(string appId, string appName, int percent)
	{
		return false;
	}
}
