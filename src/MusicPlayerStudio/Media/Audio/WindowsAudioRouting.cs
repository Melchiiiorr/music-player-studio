using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using Serilog;

namespace MusicPlayerStudio.Media.Audio;

/// <summary>
/// <see cref="IAudioRouting" /> over Windows Core Audio. Every call reads the devices and sessions afresh: they
/// are few, the calls are fast, and nothing goes stale when a headset is plugged in or an app restarts. All COM
/// work happens on the caller's thread, which is a thread-pool (MTA) thread for every caller in this plugin.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class WindowsAudioRouting : IAudioRouting, IMixerVolume, IDisposable
{
	private static readonly StrategyBasedComWrappers _wrappers = new();

	private readonly ILogger _logger;
	private readonly Lock _gate = new();
	private AudioPolicyConfig? _policy;
	private bool _policyTried;
	private AudioRoutingStatus _status = AudioRoutingStatus.Ready;

	public WindowsAudioRouting(ILogger logger)
	{
		_logger = logger.ForContext<WindowsAudioRouting>();
	}

	public AudioRoutingStatus Status
	{
		get
		{
			lock (_gate)
			{
				return _status;
			}
		}
	}

	public IReadOnlyList<AudioOutput> GetOutputs()
	{
		lock (_gate)
		{
			try
			{
				var enumerator = CreateEnumerator();
				var defaultId = DefaultOutputId(enumerator);
				var outputs = new List<AudioOutput>();
				foreach (var device in ActiveOutputs(enumerator))
				{
					if (device.GetId(out var id) < 0 || string.IsNullOrEmpty(id))
					{
						continue;
					}

					outputs.Add(new AudioOutput(id, FriendlyName(device) ?? id, id == defaultId));
				}

				_status = AudioRoutingStatus.Ready;
				return outputs;
			}
			catch (Exception exception)
			{
				_logger.Warning(exception, "Reading the audio outputs failed");
				_status = AudioRoutingStatus.Failed;
				return [];
			}
		}
	}

	public AppRoute GetRoute(string appId, string appName)
	{
		lock (_gate)
		{
			try
			{
				var processes = FindProcesses(appId, appName);
				if (processes.Count == 0)
				{
					return new AppRoute(null, false);
				}

				var policy = Policy();
				return new AppRoute(policy?.GetOutput(processes[0]), true);
			}
			catch (Exception exception)
			{
				_logger.Warning(exception, "Reading the output of {App} failed", appName);
				return new AppRoute(null, false);
			}
		}
	}

	public bool SetRoute(string appId, string appName, string? outputId)
	{
		lock (_gate)
		{
			try
			{
				var policy = Policy();
				if (policy is null)
				{
					_logger.Warning("This Windows does not offer per-app outputs");
					return false;
				}

				var processes = FindProcesses(appId, appName);
				var routed = false;
				foreach (var processId in processes)
				{
					routed |= policy.SetOutput(processId, outputId);
				}

				_logger.Information("Routed {App} ({Count} processes) to {Output}: {Routed}",
					appName, processes.Count, outputId ?? "the default output", routed);
				return routed;
			}
			catch (Exception exception)
			{
				_logger.Warning(exception, "Routing {App} failed", appName);
				return false;
			}
		}
	}

	public bool IsSupported => true;

	public int? GetVolume(string appId, string appName)
	{
		lock (_gate)
		{
			try
			{
				var keys = AudioProcessMatcher.KeysFor(appId, appName);
				float? level = null;
				var levelActive = false;
				foreach (var (session, state) in AppSessions(keys))
				{
					var active = state == CoreAudioNative.AudioSessionStateActive;
					if ((level is null || (active && !levelActive))
						&& ((ISimpleAudioVolume)session).GetMasterVolume(out var value) >= 0)
					{
						level = value;
						levelActive = active;
					}
				}

				return level is { } found ? (int)Math.Round(Math.Clamp(found, 0f, 1f) * 100) : null;
			}
			catch (Exception exception)
			{
				_logger.Warning(exception, "Reading the mixer volume of {App} failed", appName);
				return null;
			}
		}
	}

	public bool SetVolume(string appId, string appName, int percent)
	{
		lock (_gate)
		{
			try
			{
				var keys = AudioProcessMatcher.KeysFor(appId, appName);
				var level = Math.Clamp(percent, 0, 100) / 100f;
				var set = false;
				foreach (var (session, _) in AppSessions(keys))
				{
					set |= ((ISimpleAudioVolume)session).SetMasterVolume(level, 0) >= 0;
				}

				return set;
			}
			catch (Exception exception)
			{
				_logger.Warning(exception, "Setting the mixer volume of {App} failed", appName);
				return false;
			}
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_policy?.Dispose();
			_policy = null;
		}
	}

	private AudioPolicyConfig? Policy()
	{
		if (!_policyTried)
		{
			_policyTried = true;
			try
			{
				_policy = AudioPolicyConfig.TryCreate();
			}
			catch (Exception exception)
			{
				_logger.Warning(exception, "The per-app output service could not be reached");
			}
		}

		return _policy;
	}

	/// <summary>
	/// The app's processes: those with an audio session on any output first (the ones actually playing), then,
	/// when none plays yet, any running process with a matching name. One process per executable is enough for
	/// Windows, which remembers the choice per app, but every session's process is routed in case an app plays
	/// from several executables.
	/// </summary>
	private static List<uint> FindProcesses(string appId, string appName)
	{
		var keys = AudioProcessMatcher.KeysFor(appId, appName);
		var found = new List<uint>();

		var enumerator = CreateEnumerator();
		foreach (var device in ActiveOutputs(enumerator))
		{
			foreach (var processId in SessionProcesses(device))
			{
				if (!found.Contains(processId) && ProcessName(processId) is { } name
					&& AudioProcessMatcher.Matches(name, keys))
				{
					found.Add(processId);
				}
			}
		}

		if (found.Count > 0)
		{
			return found;
		}

		foreach (var process in Process.GetProcesses())
		{
			using (process)
			{
				try
				{
					if (process.Id > 4 && AudioProcessMatcher.Matches(process.ProcessName, keys))
					{
						found.Add((uint)process.Id);
						break;
					}
				}
				catch (InvalidOperationException)
				{
					// Exited while being read.
				}
			}
		}

		return found;
	}

	/// <summary>The app's audio sessions on every active output, with their state.</summary>
	private static IEnumerable<(IAudioSessionControl2 Session, int State)> AppSessions(IReadOnlyList<string> keys)
	{
		var enumerator = CreateEnumerator();
		foreach (var device in ActiveOutputs(enumerator))
		{
			foreach (var (session, processId, state) in Sessions(device))
			{
				if (ProcessName(processId) is { } name && AudioProcessMatcher.Matches(name, keys))
				{
					yield return (session, state);
				}
			}
		}
	}

	private static IEnumerable<uint> SessionProcesses(IMMDevice device)
	{
		foreach (var (_, processId, _) in Sessions(device))
		{
			yield return processId;
		}
	}

	private static IEnumerable<(IAudioSessionControl2 Session, uint ProcessId, int State)> Sessions(IMMDevice device)
	{
		var iid = CoreAudioNative.AudioSessionManager2Iid;
		if (device.Activate(iid, CoreAudioNative.ClsctxAll, 0, out var pointer) < 0 || pointer == 0)
		{
			yield break;
		}

		var manager = Wrap<IAudioSessionManager2>(pointer);
		if (manager.GetSessionEnumerator(out var sessions) < 0 || sessions.GetCount(out var count) < 0)
		{
			yield break;
		}

		for (var index = 0; index < count; index++)
		{
			if (sessions.GetSession(index, out var session) < 0)
			{
				continue;
			}

			if (session.GetState(out var state) < 0 || state == CoreAudioNative.AudioSessionStateExpired
				|| session.IsSystemSoundsSession() == 0
				|| session.GetProcessId(out var processId) < 0 || processId == 0)
			{
				continue;
			}

			yield return (session, processId, state);
		}
	}

	private static string? ProcessName(uint processId)
	{
		try
		{
			using var process = Process.GetProcessById((int)processId);
			return process.ProcessName;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
		{
			return null;
		}
	}

	private static IMMDeviceEnumerator CreateEnumerator()
	{
		var hr = CoreAudioNative.CoCreateInstance(CoreAudioNative.MMDeviceEnumeratorClsid, 0,
			CoreAudioNative.ClsctxAll, CoreAudioNative.MMDeviceEnumeratorIid, out var pointer);
		Marshal.ThrowExceptionForHR(hr);
		return Wrap<IMMDeviceEnumerator>(pointer);
	}

	private static IEnumerable<IMMDevice> ActiveOutputs(IMMDeviceEnumerator enumerator)
	{
		if (enumerator.EnumAudioEndpoints(EDataFlow.Render, CoreAudioNative.DeviceStateActive, out var devices) < 0
			|| devices.GetCount(out var count) < 0)
		{
			yield break;
		}

		for (uint index = 0; index < count; index++)
		{
			if (devices.Item(index, out var device) >= 0)
			{
				yield return device;
			}
		}
	}

	private static string? DefaultOutputId(IMMDeviceEnumerator enumerator)
	{
		return enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var device) >= 0
			&& device.GetId(out var id) >= 0
				? id
				: null;
	}

	private static unsafe string? FriendlyName(IMMDevice device)
	{
		if (device.OpenPropertyStore(CoreAudioNative.StgmRead, out var store) < 0)
		{
			return null;
		}

		var key = PropertyKey.DeviceFriendlyName;
		if (store.GetValue(key, out var value) < 0)
		{
			return null;
		}

		try
		{
			return value.ValueType == PropVariant.VtLpwstr && value.Pointer != 0
				? Marshal.PtrToStringUni(value.Pointer)
				: null;
		}
		finally
		{
			_ = CoreAudioNative.PropVariantClear(ref value);
		}
	}

	private static T Wrap<T>(nint pointer)
	{
		try
		{
			return (T)_wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None);
		}
		finally
		{
			Marshal.Release(pointer);
		}
	}
}
