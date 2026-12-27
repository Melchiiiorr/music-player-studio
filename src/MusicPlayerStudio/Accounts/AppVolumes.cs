using MusicPlayerStudio.Media.Audio;

namespace MusicPlayerStudio.Accounts;

/// <summary>Where a volume slider acts.</summary>
public enum VolumeSource
{
	/// <summary>Nothing can be controlled.</summary>
	None,

	/// <summary>The app's slider in Windows' volume mixer: any app, no account.</summary>
	Mixer,

	/// <summary>The volume inside Spotify, YouTube Music or Jellyfin, through the connected account or desktop app.</summary>
	App
}

/// <summary>How the user wants one platform's volume controlled. Stored, so never rename.</summary>
public static class VolumeModes
{
	/// <summary>Inside the app when its account or desktop app is connected, else the mixer.</summary>
	public const string Auto = "auto";

	public const string Mixer = "mixer";

	public const string App = "app";

	public static readonly IReadOnlyList<string> All = [Auto, Mixer, App];
}

/// <summary>Reads and sets an app's volume wherever the user chose: the mixer or inside the app.</summary>
public sealed class AppVolumes
{
	private readonly MusicServices _services;
	private readonly IMixerVolume _mixer;

	public AppVolumes(MusicServices services, IMixerVolume mixer)
	{
		_services = services;
		_mixer = mixer;
	}

	public MusicServices Services => _services;

	public bool MixerSupported => _mixer.IsSupported;

	/// <summary>
	/// Where the volume of <paramref name="platform" /> goes for <paramref name="mode" />. Apps other than Spotify,
	/// YouTube Music and Jellyfin only have the mixer. An explicit "inside the app" stays App even without an account, so the
	/// widget can say which one to connect instead of silently moving the mixer.
	/// </summary>
	public VolumeSource SourceFor(MusicPlatform platform, string mode)
	{
		if (platform == MusicPlatform.None || mode == VolumeModes.Mixer)
		{
			return _mixer.IsSupported ? VolumeSource.Mixer : VolumeSource.None;
		}

		if (mode == VolumeModes.App || _services.CanControlVolume(platform))
		{
			return VolumeSource.App;
		}

		return _mixer.IsSupported ? VolumeSource.Mixer : VolumeSource.None;
	}

	/// <summary>The volume in percent; <c>null</c> when the app has no sound session (mixer) or no active device
	/// (app).</summary>
	public async Task<int?> GetAsync(VolumeSource source, MusicPlatform platform, string appId, string appName,
		CancellationToken cancellationToken)
	{
		return source switch
		{
			VolumeSource.Mixer => await Task.Run(() => _mixer.GetVolume(appId, appName), cancellationToken).ConfigureAwait(false),
			VolumeSource.App => await _services.GetVolumeAsync(platform, cancellationToken).ConfigureAwait(false),
			_ => null
		};
	}

	/// <summary>Sets the volume; returns <c>false</c> when the mixer found no sound session of the app.</summary>
	public async Task<bool> SetAsync(VolumeSource source, MusicPlatform platform, string appId, string appName, int percent,
		CancellationToken cancellationToken)
	{
		var value = Math.Clamp(percent, 0, 100);
		switch (source)
		{
			case VolumeSource.Mixer:
				return await Task.Run(() => _mixer.SetVolume(appId, appName, value), cancellationToken).ConfigureAwait(false);
			case VolumeSource.App:
				await _services.SetVolumeAsync(platform, value, cancellationToken).ConfigureAwait(false);
				return true;
			default:
				return false;
		}
	}
}
