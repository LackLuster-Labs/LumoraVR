// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

namespace Lumora.Audio.Wasapi;

// "System audio" = all output except this process, Windows 11+. speaker loopback would echo the room back -xlinka
public static class WasapiEndpoints
{
    public const string SystemAudioName = "System audio";

    private const int SystemSampleRate = 48000;

    // audio lib has no logger of its own, warnings go here
    public static Action<string>? Warn { get; set; }

    internal static void Report(string message)
    {
        try
        {
            Warn?.Invoke("WASAPI: " + message);
        }
        catch
        {
        }
    }

    // process loopback needs build 20348+, older fails activation outright
    public static bool SystemLoopbackAvailable
        => OperatingSystem.IsWindows() && Environment.Is64BitProcess && Environment.OSVersion.Version.Build >= 20348;

    public static IReadOnlyList<IAudioEndpointInput> Enumerate()
    {
        var found = new List<IAudioEndpointInput>();
        if (OperatingSystem.IsWindows())
            CollectOnMta(found);
        return found;
    }

    [SupportedOSPlatform("windows")]
    private static void CollectOnMta(List<IAudioEndpointInput> found) => OnMtaThread(() => Collect(found));

    [SupportedOSPlatform("windows")]
    private static void Collect(List<IAudioEndpointInput> found)
    {
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = CreateEnumerator();
            if (SystemLoopbackAvailable)
                found.Add(new WasapiEndpointInput(string.Empty, SystemAudioName, AudioEndpointKind.SystemLoopback, SystemSampleRate));
            Collect(enumerator, DataFlow.Render, AudioEndpointKind.OutputLoopback, found);
            Collect(enumerator, DataFlow.Capture, AudioEndpointKind.Capture, found);
        }
        catch (Exception ex)
        {
            Report("could not list the audio endpoints: " + ex.Message);
        }
        finally
        {
            Release(enumerator);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void Collect(IMMDeviceEnumerator enumerator, DataFlow flow, AudioEndpointKind kind, List<IAudioEndpointInput> found)
    {
        enumerator.EnumAudioEndpoints(flow, WasapiConstants.DeviceStateActive, out var collection);
        try
        {
            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    collection.Item(i, out device);
                    device.GetId(out string id);
                    var layout = ProbeLayout(device);
                    if (layout is { } probed && probed.SampleRate > 0)
                        found.Add(new WasapiEndpointInput(id, FriendlyName(device) ?? id, kind, probed.SampleRate, probed.Channels, probed.ChannelMask));
                }
                catch (Exception ex)
                {
                    Report("skipped an endpoint: " + ex.Message);
                }
                finally
                {
                    Release(device);
                }
            }
        }
        finally
        {
            Release(collection);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? FriendlyName(IMMDevice device)
    {
        device.OpenPropertyStore(WasapiConstants.StgmRead, out var store);
        try
        {
            var key = PropertyKey.DeviceFriendlyName;
            store.GetValue(ref key, out var value);
            try
            {
                return value.VarType == WasapiConstants.VtLpwstr && value.Pointer != IntPtr.Zero
                    ? Marshal.PtrToStringUni(value.Pointer)
                    : null;
            }
            finally
            {
                WasapiNative.PropVariantClear(ref value);
            }
        }
        finally
        {
            Release(store);
        }
    }

    // only rate and channels needed up front, the real client opens when capture starts
    [SupportedOSPlatform("windows")]
    private static WasapiSampleLayout? ProbeLayout(IMMDevice device)
    {
        IAudioClient? client = null;
        IntPtr format = IntPtr.Zero;
        try
        {
            var iid = WasapiConstants.IidAudioClient;
            device.Activate(ref iid, WasapiConstants.ClsctxAll, IntPtr.Zero, out object instance);
            client = (IAudioClient)instance;
            client.GetMixFormat(out format);
            return WasapiSampleLayout.From(format);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (format != IntPtr.Zero)
                Marshal.FreeCoTaskMem(format);
            Release(client);
        }
    }

    // every active output device like second speakers or a virtual cable for streaming software. id is what
    // WasapiEndpointOutput opens
    public static IReadOnlyList<AudioOutputEndpoint> EnumerateOutputs()
    {
        var found = new List<AudioOutputEndpoint>();
        if (OperatingSystem.IsWindows())
            CollectOutputsOnMta(found);
        return found;
    }

    [SupportedOSPlatform("windows")]
    private static void CollectOutputsOnMta(List<AudioOutputEndpoint> found) => OnMtaThread(() => CollectOutputs(found));

    [SupportedOSPlatform("windows")]
    private static void CollectOutputs(List<AudioOutputEndpoint> found)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        try
        {
            enumerator = CreateEnumerator();
            string? defaultId = DefaultOutputId(enumerator);
            enumerator.EnumAudioEndpoints(DataFlow.Render, WasapiConstants.DeviceStateActive, out collection);
            collection.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    collection.Item(i, out device);
                    device.GetId(out string id);
                    found.Add(new AudioOutputEndpoint(id, FriendlyName(device) ?? id, id == defaultId));
                }
                catch (Exception ex)
                {
                    Report("skipped an output: " + ex.Message);
                }
                finally
                {
                    Release(device);
                }
            }
        }
        catch (Exception ex)
        {
            Report("could not list the audio outputs: " + ex.Message);
        }
        finally
        {
            Release(collection);
            Release(enumerator);
        }
    }

    // no default when every output is unplugged, not worth a warning
    [SupportedOSPlatform("windows")]
    private static string? DefaultOutputId(IMMDeviceEnumerator enumerator)
    {
        IMMDevice? device = null;
        try
        {
            enumerator.GetDefaultAudioEndpoint(DataFlow.Render, WasapiConstants.RoleConsole, out device);
            device.GetId(out string id);
            return id;
        }
        catch
        {
            return null;
        }
        finally
        {
            Release(device);
        }
    }

    [SupportedOSPlatform("windows")]
    internal static IAudioClient? ActivateEndpoint(string id)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        try
        {
            enumerator = CreateEnumerator();
            enumerator.GetDevice(id, out device);
            var iid = WasapiConstants.IidAudioClient;
            device.Activate(ref iid, WasapiConstants.ClsctxAll, IntPtr.Zero, out object instance);
            return (IAudioClient)instance;
        }
        catch (Exception ex)
        {
            Report("could not open an endpoint: " + ex.Message);
            return null;
        }
        finally
        {
            Release(device);
            Release(enumerator);
        }
    }

    // every process except this one and its children. blocks on the callback, caller is the capture thread
    [SupportedOSPlatform("windows")]
    internal static IAudioClient? ActivateSystemLoopback()
    {
        int paramsSize = Marshal.SizeOf<ProcessLoopbackActivation>();
        IntPtr parameters = Marshal.AllocHGlobal(paramsSize);
        IntPtr variant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariant>());
        IActivateAudioInterfaceAsyncOperation? operation = null;
        try
        {
            Marshal.StructureToPtr(new ProcessLoopbackActivation
            {
                ActivationType = WasapiConstants.ActivationTypeProcessLoopback,
                TargetProcessId = (uint)Environment.ProcessId,
                LoopbackMode = WasapiConstants.LoopbackExcludeTargetTree,
            }, parameters, false);
            Marshal.StructureToPtr(new PropVariant
            {
                VarType = WasapiConstants.VtBlob,
                BlobSize = (uint)paramsSize,
                BlobData = parameters,
            }, variant, false);

            var completion = new ActivationCompletion();
            WasapiNative.ActivateAudioInterfaceAsync(WasapiConstants.ProcessLoopbackDevice, WasapiConstants.IidAudioClient,
                variant, completion, out operation);
            if (!completion.Wait(5000))
            {
                Report("system audio did not answer in time");
                return null;
            }
            if (completion.Result < 0 || completion.Activated is not IAudioClient client)
            {
                Report($"system audio was refused (0x{completion.Result:X8})");
                return null;
            }
            return client;
        }
        catch (Exception ex)
        {
            Report("could not open system audio: " + ex.Message);
            return null;
        }
        finally
        {
            Release(operation);
            Marshal.FreeHGlobal(variant);
            Marshal.FreeHGlobal(parameters);
        }
    }

    // WAVEFORMATEXTENSIBLE, float, the layouts own channel mask. 40 bytes, the tail after the header is the valid
    // bits, the mask, then the subformat guid
    internal static IntPtr AllocateFloatLayout(int sampleRate, AudioSpeakerLayout layout)
    {
        int channels = layout.ChannelCount;
        var pointer = Marshal.AllocHGlobal(40);
        Marshal.StructureToPtr(new WaveFormat
        {
            FormatTag = WasapiConstants.FormatExtensible,
            Channels = (ushort)channels,
            SamplesPerSecond = (uint)sampleRate,
            AverageBytesPerSecond = (uint)(sampleRate * 4 * channels),
            BlockAlign = (ushort)(4 * channels),
            BitsPerSample = 32,
            ExtraSize = 22,
        }, pointer, false);
        Marshal.WriteInt16(pointer, 18, 32);
        Marshal.WriteInt32(pointer, 20, unchecked((int)layout.Mask));
        Marshal.Copy(WasapiConstants.SubtypeIeeeFloat.ToByteArray(), 0, pointer + 24, 16);
        return pointer;
    }

    // output picker name to endpoint, exact name match else the default. null when theres no output at all
    public static AudioOutputEndpoint? FindOutput(string? name)
    {
        var outputs = EnumerateOutputs();
        AudioOutputEndpoint? fallback = null;
        for (int i = 0; i < outputs.Count; i++)
        {
            var output = outputs[i];
            if (!string.IsNullOrEmpty(name) && string.Equals(output.Name, name, StringComparison.Ordinal))
                return output;
            if (output.IsDefault)
                fallback = output;
        }
        return fallback;
    }

    // speaker mask from the device's shared mode mix format. 0 if the device can't be queried, no mask in the format
    // = default mask for the channel count
    public static uint ProbeSpeakerMask(string endpointId)
    {
        uint mask = 0;
        if (OperatingSystem.IsWindows())
            ProbeOnMta(endpointId, ref mask);
        return mask;
    }

    [SupportedOSPlatform("windows")]
    private static void ProbeOnMta(string endpointId, ref uint result)
    {
        uint found = 0;
        OnMtaThread(() => found = ProbeMask(endpointId));
        result = found;
    }

    [SupportedOSPlatform("windows")]
    private static uint ProbeMask(string endpointId)
    {
        IAudioClient? client = null;
        IntPtr format = IntPtr.Zero;
        try
        {
            client = ActivateEndpoint(endpointId);
            if (client == null)
                return 0;
            client.GetMixFormat(out format);
            var header = Marshal.PtrToStructure<WaveFormat>(format);
            uint mask = header.FormatTag == WasapiConstants.FormatExtensible && header.ExtraSize >= 22
                ? unchecked((uint)Marshal.ReadInt32(format, 20))
                : 0;
            return mask != 0 ? mask : AudioSpeakerLayout.DefaultMask(header.Channels);
        }
        catch
        {
            return 0;
        }
        finally
        {
            if (format != IntPtr.Zero)
                Marshal.FreeCoTaskMem(format);
            Release(client);
        }
    }

    internal static IntPtr AllocateFloatStereo(int sampleRate)
    {
        var pointer = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormat>());
        Marshal.StructureToPtr(new WaveFormat
        {
            FormatTag = WasapiConstants.FormatIeeeFloat,
            Channels = 2,
            SamplesPerSecond = (uint)sampleRate,
            AverageBytesPerSecond = (uint)sampleRate * 8,
            BlockAlign = 8,
            BitsPerSample = 32,
            ExtraSize = 0,
        }, pointer, false);
        return pointer;
    }

    // fucking COM interop, the enumerator is one object per process and if anything else already holds it the runtime
    // returns that holders wrapper
    // so cast straight to the interface, a plain QueryInterface, a cast to our own class type throws
    [SupportedOSPlatform("windows")]
    private static IMMDeviceEnumerator CreateEnumerator()
        => (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClassId, throwOnError: true)!)!;

    private static readonly Guid EnumeratorClassId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    [SupportedOSPlatform("windows")]
    internal static void Release(object? instance)
    {
        if (instance != null && Marshal.IsComObject(instance))
            Marshal.ReleaseComObject(instance);
    }

    // COM needs the enumerator and any client the audio thread calls on a multithreaded apartment
    // caller may be the engine's main thread, whatever the host made it
    [SupportedOSPlatform("windows")]
    internal static void OnMtaThread(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
        {
            action();
            return;
        }
        var thread = new Thread(() => action()) { IsBackground = true, Name = "Audio endpoints" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
    }
}
