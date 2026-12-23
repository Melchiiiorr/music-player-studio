using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace MusicPlayerStudio.Media.Audio;

// The Windows Core Audio interfaces the output widget needs, declared for the COM source generator. Only the
// methods called are typed; the others keep their vtable slot with a placeholder signature, which is all the
// layout requires.

internal enum EDataFlow
{
	Render = 0,
	Capture = 1
}

internal enum ERole
{
	Console = 0,
	Multimedia = 1,
	Communications = 2
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
	public Guid FormatId;
	public uint PropertyId;

	/// <summary>PKEY_Device_FriendlyName: "Speakers (Realtek Audio)".</summary>
	public static readonly PropertyKey DeviceFriendlyName = new()
	{
		FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14
	};
}

/// <summary>Just enough of a PROPVARIANT to read a string property: the type tag and the pointer.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
	public const ushort VtLpwstr = 31;

	[FieldOffset(0)] public ushort ValueType;
	[FieldOffset(8)] public nint Pointer;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
internal partial interface IMMDeviceEnumerator
{
	[PreserveSig]
	int EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);

	[PreserveSig]
	int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);

	[PreserveSig]
	int GetDevice(string id, out IMMDevice device);

	[PreserveSig]
	int RegisterEndpointNotificationCallback(nint client);

	[PreserveSig]
	int UnregisterEndpointNotificationCallback(nint client);
}

[GeneratedComInterface]
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
internal partial interface IMMDeviceCollection
{
	[PreserveSig]
	int GetCount(out uint count);

	[PreserveSig]
	int Item(uint index, out IMMDevice device);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
internal partial interface IMMDevice
{
	[PreserveSig]
	int Activate(in Guid iid, uint classContext, nint activationParams, out nint instance);

	[PreserveSig]
	int OpenPropertyStore(uint access, out IPropertyStore properties);

	[PreserveSig]
	int GetId(out string id);

	[PreserveSig]
	int GetState(out uint state);
}

[GeneratedComInterface]
[Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
internal partial interface IPropertyStore
{
	[PreserveSig]
	int GetCount(out uint count);

	[PreserveSig]
	int GetAt(uint index, out PropertyKey key);

	[PreserveSig]
	int GetValue(in PropertyKey key, out PropVariant value);

	[PreserveSig]
	int SetValue(in PropertyKey key, in PropVariant value);

	[PreserveSig]
	int Commit();
}

/// <summary>IAudioSessionManager2, with IAudioSessionManager's two methods first.</summary>
[GeneratedComInterface]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
internal partial interface IAudioSessionManager2
{
	[PreserveSig]
	int GetAudioSessionControl(nint sessionGuid, uint streamFlags, out nint sessionControl);

	[PreserveSig]
	int GetSimpleAudioVolume(nint sessionGuid, uint streamFlags, out nint volume);

	[PreserveSig]
	int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}

[GeneratedComInterface]
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
internal partial interface IAudioSessionEnumerator
{
	[PreserveSig]
	int GetCount(out int count);

	[PreserveSig]
	int GetSession(int index, out IAudioSessionControl2 session);
}

/// <summary>IAudioSessionControl2, with IAudioSessionControl's nine methods first.</summary>
[GeneratedComInterface]
[Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
internal partial interface IAudioSessionControl2
{
	[PreserveSig]
	int GetState(out int state);

	[PreserveSig]
	int GetDisplayName(out nint name);

	[PreserveSig]
	int SetDisplayName(nint name, nint eventContext);

	[PreserveSig]
	int GetIconPath(out nint path);

	[PreserveSig]
	int SetIconPath(nint path, nint eventContext);

	[PreserveSig]
	int GetGroupingParam(out Guid grouping);

	[PreserveSig]
	int SetGroupingParam(in Guid grouping, nint eventContext);

	[PreserveSig]
	int RegisterAudioSessionNotification(nint client);

	[PreserveSig]
	int UnregisterAudioSessionNotification(nint client);

	[PreserveSig]
	int GetSessionIdentifier(out nint identifier);

	[PreserveSig]
	int GetSessionInstanceIdentifier(out nint identifier);

	[PreserveSig]
	int GetProcessId(out uint processId);

	/// <summary>S_OK (0) for the system sounds session, S_FALSE (1) otherwise.</summary>
	[PreserveSig]
	int IsSystemSoundsSession();

	[PreserveSig]
	int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

/// <summary>A session's own level, the slider the volume mixer shows for an app. Reached by casting an
/// <see cref="IAudioSessionControl2" />: the session object implements both.</summary>
[GeneratedComInterface]
[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
internal partial interface ISimpleAudioVolume
{
	[PreserveSig]
	int SetMasterVolume(float level, nint eventContext);

	[PreserveSig]
	int GetMasterVolume(out float level);

	[PreserveSig]
	int SetMute(int mute, nint eventContext);

	[PreserveSig]
	int GetMute(out int mute);
}

[SupportedOSPlatform("windows10.0.19041.0")]
internal static partial class CoreAudioNative
{
	public const uint DeviceStateActive = 0x1;
	public const uint ClsctxAll = 0x17;
	public const uint StgmRead = 0;
	public const int AudioSessionStateActive = 1;
	public const int AudioSessionStateExpired = 2;

	public static readonly Guid MMDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
	public static readonly Guid MMDeviceEnumeratorIid = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
	public static readonly Guid AudioSessionManager2Iid = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

	[LibraryImport("ole32.dll")]
	public static partial int CoCreateInstance(in Guid classId, nint outer, uint classContext, in Guid iid, out nint instance);

	[LibraryImport("ole32.dll")]
	public static partial int PropVariantClear(ref PropVariant value);

	[LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
	public static partial int WindowsCreateString(string source, uint length, out nint hstring);

	[LibraryImport("combase.dll")]
	public static partial int WindowsDeleteString(nint hstring);

	[LibraryImport("combase.dll")]
	public static unsafe partial char* WindowsGetStringRawBuffer(nint hstring, out uint length);

	[LibraryImport("combase.dll")]
	public static partial int RoGetActivationFactory(nint activatableClassId, in Guid iid, out nint factory);
}
