// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Audio.Pulse;

// libpulse structs field for field in header order, the compiler pads them the same way and LP64 linux lays them
// out alike on x86_64 and arm64. only the leading fields are read and we never allocate any of these except the
// two small ones passed in -xlinka

[StructLayout(LayoutKind.Sequential)]
internal struct PaSampleSpec
{
    public int Format;
    public uint Rate;
    public byte Channels;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PaBufferAttr
{
    public uint MaxLength;
    public uint TargetLength;
    public uint PreBuffer;
    public uint MinimumRequest;
    public uint FragmentSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PaChannelMap
{
    public byte Channels;
    public fixed int Map[PulseConstants.ChannelsMax];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PaCVolume
{
    public byte Channels;
    public fixed uint Values[PulseConstants.ChannelsMax];
}

[StructLayout(LayoutKind.Sequential)]
internal struct PaSourceInfo
{
    public IntPtr Name;
    public uint Index;
    public IntPtr Description;
    public PaSampleSpec SampleSpec;
    public PaChannelMap ChannelMap;
    public uint OwnerModule;
    public PaCVolume Volume;
    public int Mute;
    public uint MonitorOfSink;
    public IntPtr MonitorOfSinkName;
    public ulong Latency;
    public IntPtr Driver;
    public int Flags;
    public IntPtr Proplist;
}

// leading three only, the rest of pa_sink_info is never read
[StructLayout(LayoutKind.Sequential)]
internal struct PaSinkInfo
{
    public IntPtr Name;
    public uint Index;
    public IntPtr Description;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PaSinkInputInfo
{
    public uint Index;
    public IntPtr Name;
    public uint OwnerModule;
    public uint Client;
    public uint Sink;
    public PaSampleSpec SampleSpec;
    public PaChannelMap ChannelMap;
    public PaCVolume Volume;
    public ulong BufferUsec;
    public ulong SinkUsec;
    public IntPtr ResampleMethod;
    public IntPtr Driver;
    public int Mute;
    public IntPtr Proplist;
    public int Corked;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PaServerInfo
{
    public IntPtr UserName;
    public IntPtr HostName;
    public IntPtr ServerVersion;
    public IntPtr ServerName;
    public PaSampleSpec SampleSpec;
    public IntPtr DefaultSinkName;
    public IntPtr DefaultSourceName;
    public uint Cookie;
}

internal static class PulseConstants
{
    public const int ChannelsMax = 32;
    public const uint InvalidIndex = uint.MaxValue;

    public const int SampleFloat32Le = 5;

    public const int ContextNoAutospawn = 0x0001;
    public const int ContextReady = 4;
    public const int ContextFailed = 5;
    public const int ContextTerminated = 6;

    public const int StreamReady = 2;
    public const int StreamFailed = 3;
    public const int StreamTerminated = 4;

    public const int OperationRunning = 0;

    // a stream whose source goes away ends instead of moving to whatever the server picks next, a monitor that
    // quietly turned into the mic would put the whole bloody room in the stream -xlinka
    public const int StreamDontMove = 0x0200;
    public const int StreamAdjustLatency = 0x2000;

    public const int Rate = 48000;
    public const int Channels = 2;
    public const int FrameBytes = 8;
    public const uint FragmentBytes = Rate / 100 * FrameBytes;
}
