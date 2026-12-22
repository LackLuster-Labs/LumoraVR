// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;

namespace Lumora.Audio.Pulse;

// libpulse gets opened at run time and every function looked up by name, so a machine without it like bare ALSA or a
// container with no client lib just gets no endpoints instead of a DllNotFoundException on the first call
// pipewire serves the same calls through pipewire-pulse, linux audio is a right mess -xlinka
internal sealed unsafe class PulseApi
{
    public const string LibraryName = "libpulse.so.0";

    private static readonly object Gate = new();
    private static PulseApi? _system;
    private static bool _tried;

    public delegate* unmanaged[Cdecl]<IntPtr> MainloopNew;
    public delegate* unmanaged[Cdecl]<IntPtr, IntPtr> MainloopGetApi;
    public delegate* unmanaged[Cdecl]<IntPtr, int, int> MainloopPrepare;
    public delegate* unmanaged[Cdecl]<IntPtr, int> MainloopPoll;
    public delegate* unmanaged[Cdecl]<IntPtr, int> MainloopDispatch;
    public delegate* unmanaged[Cdecl]<IntPtr, void> MainloopFree;

    public delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr> ContextNew;
    public delegate* unmanaged[Cdecl]<IntPtr, byte*, int, IntPtr, int> ContextConnect;
    public delegate* unmanaged[Cdecl]<IntPtr, int> ContextGetState;
    public delegate* unmanaged[Cdecl]<IntPtr, int> ContextErrno;
    public delegate* unmanaged[Cdecl]<IntPtr, void> ContextDisconnect;
    public delegate* unmanaged[Cdecl]<IntPtr, void> ContextUnref;
    public delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> ContextGetSourceInfoList;
    public delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> ContextGetSinkInputInfoList;
    public delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> ContextGetServerInfo;

    public delegate* unmanaged[Cdecl]<IntPtr, int> OperationGetState;
    public delegate* unmanaged[Cdecl]<IntPtr, void> OperationCancel;
    public delegate* unmanaged[Cdecl]<IntPtr, void> OperationUnref;

    public delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr> ProplistGets;

    public delegate* unmanaged[Cdecl]<IntPtr, byte*, PaSampleSpec*, IntPtr, IntPtr> StreamNew;
    public delegate* unmanaged[Cdecl]<IntPtr, byte*, PaBufferAttr*, int, int> StreamConnectRecord;
    public delegate* unmanaged[Cdecl]<IntPtr, int> StreamGetState;
    public delegate* unmanaged[Cdecl]<IntPtr, nuint> StreamReadableSize;
    public delegate* unmanaged[Cdecl]<IntPtr, void**, nuint*, int> StreamPeek;
    public delegate* unmanaged[Cdecl]<IntPtr, int> StreamDrop;
    public delegate* unmanaged[Cdecl]<IntPtr, int> StreamDisconnect;
    public delegate* unmanaged[Cdecl]<IntPtr, void> StreamUnref;

    public delegate* unmanaged[Cdecl]<int, IntPtr> StrError;

    // records one app's playing stream on its own, null on a lib without it and then only whole monitors are offered
    public delegate* unmanaged[Cdecl]<IntPtr, uint, int> StreamSetMonitorStream;

    public bool HasMonitorStreams => StreamSetMonitorStream != null;

    // only names the outputs in the device list, so a lib without it still records
    public delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr> ContextGetSinkInfoList;

    // playing into a sink, only the stream device uses these. a lib without them still records
    public delegate* unmanaged[Cdecl]<IntPtr, byte*, PaBufferAttr*, int, IntPtr, IntPtr, int> StreamConnectPlayback;
    public delegate* unmanaged[Cdecl]<IntPtr, nuint> StreamWritableSize;
    public delegate* unmanaged[Cdecl]<IntPtr, void*, nuint, IntPtr, long, int, int> StreamWrite;

    public bool HasPlayback => StreamConnectPlayback != null && StreamWritableSize != null && StreamWrite != null;

    // the machines libpulse, looked up once and only on linux. android reads as linux under some RIDs because of
    // course it does, and has none
    public static PulseApi? System
    {
        get
        {
            lock (Gate)
            {
                if (!_tried)
                {
                    _tried = true;
                    if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
                        _system = Load(LibraryName);
                }
                return _system;
            }
        }
    }

    public static PulseApi? Load(string path)
    {
        if (!NativeLibrary.TryLoad(path, out IntPtr library))
            return null;
        var api = new PulseApi();
        if (api.Bind(library))
            return api;
        NativeLibrary.Free(library);
        return null;
    }

    private bool Bind(IntPtr lib)
    {
        bool ok = true;
        IntPtr Need(string name)
        {
            if (NativeLibrary.TryGetExport(lib, name, out IntPtr address))
                return address;
            ok = false;
            return IntPtr.Zero;
        }

        MainloopNew = (delegate* unmanaged[Cdecl]<IntPtr>)Need("pa_mainloop_new");
        MainloopGetApi = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Need("pa_mainloop_get_api");
        MainloopPrepare = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)Need("pa_mainloop_prepare");
        MainloopPoll = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_mainloop_poll");
        MainloopDispatch = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_mainloop_dispatch");
        MainloopFree = (delegate* unmanaged[Cdecl]<IntPtr, void>)Need("pa_mainloop_free");

        ContextNew = (delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)Need("pa_context_new");
        ContextConnect = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int, IntPtr, int>)Need("pa_context_connect");
        ContextGetState = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_context_get_state");
        ContextErrno = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_context_errno");
        ContextDisconnect = (delegate* unmanaged[Cdecl]<IntPtr, void>)Need("pa_context_disconnect");
        ContextUnref = (delegate* unmanaged[Cdecl]<IntPtr, void>)Need("pa_context_unref");
        ContextGetSourceInfoList = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)Need("pa_context_get_source_info_list");
        ContextGetSinkInputInfoList = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)Need("pa_context_get_sink_input_info_list");
        ContextGetServerInfo = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)Need("pa_context_get_server_info");

        OperationGetState = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_operation_get_state");
        OperationCancel = (delegate* unmanaged[Cdecl]<IntPtr, void>)Need("pa_operation_cancel");
        OperationUnref = (delegate* unmanaged[Cdecl]<IntPtr, void>)Need("pa_operation_unref");

        ProplistGets = (delegate* unmanaged[Cdecl]<IntPtr, byte*, IntPtr>)Need("pa_proplist_gets");

        StreamNew = (delegate* unmanaged[Cdecl]<IntPtr, byte*, PaSampleSpec*, IntPtr, IntPtr>)Need("pa_stream_new");
        StreamConnectRecord = (delegate* unmanaged[Cdecl]<IntPtr, byte*, PaBufferAttr*, int, int>)Need("pa_stream_connect_record");
        StreamGetState = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_stream_get_state");
        StreamReadableSize = (delegate* unmanaged[Cdecl]<IntPtr, nuint>)Need("pa_stream_readable_size");
        StreamPeek = (delegate* unmanaged[Cdecl]<IntPtr, void**, nuint*, int>)Need("pa_stream_peek");
        StreamDrop = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_stream_drop");
        StreamDisconnect = (delegate* unmanaged[Cdecl]<IntPtr, int>)Need("pa_stream_disconnect");
        StreamUnref = (delegate* unmanaged[Cdecl]<IntPtr, void>)Need("pa_stream_unref");

        StrError = (delegate* unmanaged[Cdecl]<int, IntPtr>)Need("pa_strerror");

        if (NativeLibrary.TryGetExport(lib, "pa_stream_set_monitor_stream", out IntPtr monitor))
            StreamSetMonitorStream = (delegate* unmanaged[Cdecl]<IntPtr, uint, int>)monitor;
        if (NativeLibrary.TryGetExport(lib, "pa_context_get_sink_info_list", out IntPtr sinks))
            ContextGetSinkInfoList = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)sinks;
        if (NativeLibrary.TryGetExport(lib, "pa_stream_connect_playback", out IntPtr connectPlayback)
            && NativeLibrary.TryGetExport(lib, "pa_stream_writable_size", out IntPtr writable)
            && NativeLibrary.TryGetExport(lib, "pa_stream_write", out IntPtr write))
        {
            StreamConnectPlayback = (delegate* unmanaged[Cdecl]<IntPtr, byte*, PaBufferAttr*, int, IntPtr, IntPtr, int>)connectPlayback;
            StreamWritableSize = (delegate* unmanaged[Cdecl]<IntPtr, nuint>)writable;
            StreamWrite = (delegate* unmanaged[Cdecl]<IntPtr, void*, nuint, IntPtr, long, int, int>)write;
        }

        return ok;
    }

    public string ErrorText(int code)
    {
        try
        {
            IntPtr text = StrError(code);
            return text != IntPtr.Zero ? Marshal.PtrToStringUTF8(text) ?? $"error {code}" : $"error {code}";
        }
        catch
        {
            return $"error {code}";
        }
    }
}
