using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace UnTune.Audio;

// The small part of Windows Core Audio that UnTune needs, declared by hand so the program has no audio dependency.

internal enum EDataFlow { Render, Capture, All }
internal enum ERole { Console, Multimedia, Communications }

[Flags]
internal enum StreamFlags : uint
{
    None = 0,
    Loopback = 0x00020000,
    EventCallback = 0x00040000,
    NoPersist = 0x00080000,
    SrcDefaultQuality = 0x08000000,
    AutoConvertPcm = 0x80000000,
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormat
{
    public ushort Tag, Channels;
    public uint SampleRate, AvgBytesPerSec;
    public ushort BlockAlign, BitsPerSample, ExtraSize;

    public static WaveFormat Float(int rate, int channels) => new()
    {
        Tag = 3, Channels = (ushort)channels, SampleRate = (uint)rate, BitsPerSample = 32,
        BlockAlign = (ushort)(4 * channels), AvgBytesPerSec = (uint)(rate * 4 * channels), ExtraSize = 0,
    };
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey(Guid id, int pid)
{
    public Guid Id = id;
    public int Pid = pid;
    public static readonly PropertyKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
}

[StructLayout(LayoutKind.Explicit)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public nint Pointer;
    [FieldOffset(8)] public uint BlobSize;
    [FieldOffset(16)] public nint BlobData;
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom { }

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int Item(int index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetAt(int index, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
    [PreserveSig] int Commit();
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
    void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
    void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
    void OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
    void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
}

[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient
{
    [PreserveSig] int Initialize(int shareMode, StreamFlags flags, long bufferDuration, long periodicity, nint format, nint sessionGuid);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, nint format, out nint closest);
    [PreserveSig] int GetMixFormat(out nint format);
    [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(nint handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient3
{
    [PreserveSig] int Initialize(int shareMode, StreamFlags flags, long bufferDuration, long periodicity, nint format, nint sessionGuid);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, nint format, out nint closest);
    [PreserveSig] int GetMixFormat(out nint format);
    [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(nint handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    [PreserveSig] int IsOffloadCapable(int category, out int capable);
    [PreserveSig] int SetClientProperties(nint properties);
    [PreserveSig] int GetBufferSizeLimits(nint format, int eventDriven, out long min, out long max);
    [PreserveSig] int GetSharedModeEnginePeriod(nint format, out uint defaultFrames, out uint fundamentalFrames, out uint minFrames, out uint maxFrames);
    [PreserveSig] int GetCurrentSharedModeEnginePeriod(out nint format, out uint frames);
    [PreserveSig] int InitializeSharedAudioStream(StreamFlags flags, uint periodFrames, nint format, nint sessionGuid);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint frames, out nint data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(nint sessionGuid, uint flags, out IAudioSessionControl2 session);
    [PreserveSig] int GetSimpleAudioVolume(nint sessionGuid, uint flags, out ISimpleAudioVolume volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification client);
    [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification client);
    [PreserveSig] int RegisterDuckNotification(nint id, nint client);
    [PreserveSig] int UnregisterDuckNotification(nint client);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
}

[ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionNotification
{
    [PreserveSig] int OnSessionCreated(nint newSession);
}

[ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);                       // 0 inactive, 1 active, 2 expired
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, nint context);
    [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, nint context);
    [PreserveSig] int GetGroupingParam(out Guid group);
    [PreserveSig] int SetGroupingParam(ref Guid group, nint context);
    [PreserveSig] int RegisterAudioSessionNotification(nint events);
    [PreserveSig] int UnregisterAudioSessionNotification(nint events);
    [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int IsSystemSoundsSession();
    [PreserveSig] int SetDuckingPreference(int optOut);
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, ref Guid context);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute(int mute, ref Guid context);
    [PreserveSig] int GetMute(out int mute);
}

// The balance of a program, one level per speaker. Unlike the volume above, Windows does not show it in the volume mixer.
[ComImport, Guid("1C158861-B533-4B30-B1CF-E853E51C59B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IChannelAudioVolume
{
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetChannelVolume(uint index, float level, ref Guid context);
    [PreserveSig] int GetChannelVolume(uint index, out float level);
    [PreserveSig] int SetAllVolumes(uint count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] levels, ref Guid context);
    [PreserveSig] int GetAllVolumes(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] levels);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
}

[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IActivateAudioInterfaceCompletionHandler
{
    void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
}

[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IActivateAudioInterfaceAsyncOperation
{
    void GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object? instance);
}

[ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAgileObject { }

internal static class CoreAudio
{
    public const int ClsCtxAll = 23, Shared = 0, StateActive = 1;
    public const uint BufferSilent = 2, BufferDiscontinuity = 1;

    [DllImport("ole32.dll")] public static extern int PropVariantClear(ref PropVariant value);
    [DllImport("mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid iid,
        nint activationParams, IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new AudioException(what, hr);
    }

    public static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();

    public static T Activate<T>(IMMDevice device) where T : class
    {
        Guid iid = typeof(T).GUID;
        Check(device.Activate(ref iid, ClsCtxAll, 0, out object o), "open " + typeof(T).Name);
        return (T)o;
    }

    public static T Service<T>(IAudioClient client) where T : class
    {
        Guid iid = typeof(T).GUID;
        Check(client.GetService(ref iid, out object o), "get " + typeof(T).Name);
        return (T)o;
    }

    public static string NameOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out IPropertyStore store) < 0) return "Unknown device";
        PropertyKey key = PropertyKey.FriendlyName;
        if (store.GetValue(ref key, out PropVariant v) < 0) return "Unknown device";
        string name = v.Type == 31 ? Marshal.PtrToStringUni(v.Pointer) ?? "" : "";
        PropVariantClear(ref v);
        Marshal.ReleaseComObject(store);
        return name;
    }

    private sealed class Completion : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Done = new();
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation) => Done.Set();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LoopbackParams { public int Type, ProcessId, Mode; }

    /// <summary>An audio client that hears what programs play, without any extra driver (Windows 10 2004 and later).
    /// include: only this process and its children. Otherwise: everything except them.</summary>
    public static IAudioClient ProcessLoopback(int processId, bool include)
    {
        nint blob = Marshal.AllocHGlobal(Marshal.SizeOf<LoopbackParams>()), variant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariant>());
        try
        {
            Marshal.StructureToPtr(new LoopbackParams { Type = 1, ProcessId = processId, Mode = include ? 0 : 1 }, blob, false);
            Marshal.StructureToPtr(new PropVariant { Type = 65, BlobSize = (uint)Marshal.SizeOf<LoopbackParams>(), BlobData = blob }, variant, false);
            Guid iid = typeof(IAudioClient).GUID;
            var done = new Completion();
            Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, variant, done, out var operation), "ask Windows for the sound of other programs");
            if (!done.Done.Wait(5000)) throw new AudioException("Windows did not answer the request for the sound of other programs", 0);
            operation.GetActivateResult(out int hr, out object? client);
            Check(hr, "hear other programs");
            return (IAudioClient)client!;
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(variant);
        }
    }
}

public sealed class AudioException(string what, int hr) : Exception(hr == 0 ? what : $"Could not {what} (0x{hr:X8})")
{
    public int Code { get; } = hr;
}
