using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MusicPlayerStudio.Media.Audio;

/// <summary>
/// The per-app output device, as Windows' own "App volume and device preferences" sets it: the undocumented
/// <c>Windows.Media.Internal.AudioPolicyConfig</c> activation factory that tools such as EarTrumpet use. Windows
/// remembers the choice per app, so setting it for one of the app's processes routes the whole app, live.
/// </summary>
/// <remarks>
/// The factory's interface id changed in Windows 10 build 21390 (21H2); its method table did not. Only three of
/// its methods are called, at fixed vtable slots after IUnknown (3) and IInspectable (3) and 19 others, so they
/// are reached through function pointers rather than a declared interface.
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed unsafe class AudioPolicyConfig : IDisposable
{
	private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";
	private const string RenderInterface = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
	private const string DevicePrefix = @"\\?\SWD#MMDEVAPI#";

	private const int SetSlot = 25;
	private const int GetSlot = 26;

	private static readonly Guid _iid21H2 = new("ab3d4648-e242-459f-b02f-541c70306324");
	private static readonly Guid _iidDownlevel = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");

	private nint _factory;

	private AudioPolicyConfig(nint factory)
	{
		_factory = factory;
	}

	/// <summary>The factory, or <c>null</c> when this Windows does not offer it.</summary>
	public static AudioPolicyConfig? TryCreate()
	{
		var iid = Environment.OSVersion.Version.Build >= 21390 ? _iid21H2 : _iidDownlevel;
		var name = nint.Zero;
		try
		{
			if (CoreAudioNative.WindowsCreateString(ClassName, (uint)ClassName.Length, out name) < 0)
			{
				return null;
			}

			return CoreAudioNative.RoGetActivationFactory(name, iid, out var factory) >= 0 && factory != 0
				? new AudioPolicyConfig(factory)
				: null;
		}
		finally
		{
			if (name != 0)
			{
				_ = CoreAudioNative.WindowsDeleteString(name);
			}
		}
	}

	/// <summary>Routes the app that owns <paramref name="processId" /> to <paramref name="deviceId" />, or back
	/// to the system default when it is <c>null</c>.</summary>
	public bool SetOutput(uint processId, string? deviceId)
	{
		var factory = _factory;
		if (factory == 0)
		{
			return false;
		}

		var hstring = nint.Zero;
		try
		{
			if (!string.IsNullOrEmpty(deviceId))
			{
				var full = Pack(deviceId);
				if (CoreAudioNative.WindowsCreateString(full, (uint)full.Length, out hstring) < 0)
				{
					return false;
				}
			}

			var set = (delegate* unmanaged[Stdcall]<nint, uint, int, int, nint, int>)(*(nint**)factory)[SetSlot];
			var multimedia = set(factory, processId, (int)EDataFlow.Render, (int)ERole.Multimedia, hstring);
			var console = set(factory, processId, (int)EDataFlow.Render, (int)ERole.Console, hstring);
			return multimedia >= 0 && console >= 0;
		}
		finally
		{
			if (hstring != 0)
			{
				_ = CoreAudioNative.WindowsDeleteString(hstring);
			}
		}
	}

	/// <summary>The output the app of <paramref name="processId" /> is routed to, or <c>null</c> when it follows
	/// the system default.</summary>
	public string? GetOutput(uint processId)
	{
		var factory = _factory;
		if (factory == 0)
		{
			return null;
		}

		var hstring = nint.Zero;
		try
		{
			var get = (delegate* unmanaged[Stdcall]<nint, uint, int, int, nint*, int>)(*(nint**)factory)[GetSlot];
			if (get(factory, processId, (int)EDataFlow.Render, (int)ERole.Multimedia, &hstring) < 0 || hstring == 0)
			{
				return null;
			}

			var buffer = CoreAudioNative.WindowsGetStringRawBuffer(hstring, out var length);
			var value = length == 0 || buffer == null ? string.Empty : new string(buffer, 0, (int)length);
			return Unpack(value) is { Length: > 0 } id ? id : null;
		}
		finally
		{
			if (hstring != 0)
			{
				_ = CoreAudioNative.WindowsDeleteString(hstring);
			}
		}
	}

	public void Dispose()
	{
		var factory = Interlocked.Exchange(ref _factory, 0);
		if (factory != 0)
		{
			Marshal.Release(factory);
		}
	}

	/// <summary>The device interface path the factory wants, from the endpoint id Core Audio hands out.</summary>
	internal static string Pack(string deviceId)
	{
		return DevicePrefix + deviceId + RenderInterface;
	}

	internal static string Unpack(string devicePath)
	{
		var id = devicePath;
		if (id.StartsWith(DevicePrefix, StringComparison.OrdinalIgnoreCase))
		{
			id = id[DevicePrefix.Length..];
		}

		if (id.EndsWith(RenderInterface, StringComparison.OrdinalIgnoreCase))
		{
			id = id[..^RenderInterface.Length];
		}

		return id;
	}
}
