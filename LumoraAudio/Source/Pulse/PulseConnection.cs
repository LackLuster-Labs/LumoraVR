// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio.Pulse;

// one context on its own plain mainloop, driven by the thread that holds it. every callback and stream read runs on
// that thread so nothing here locks
// each wait is a short poll, never a blocking iterate, so a dead server costs a timeout, not a hung thread -xlinka
internal sealed unsafe class PulseConnection : IDisposable
{
    private const int StepMicros = 10_000;

    private readonly PulseApi _api;
    private IntPtr _loop;
    private IntPtr _context;

    private PulseConnection(PulseApi api, IntPtr loop, IntPtr context)
    {
        _api = api;
        _loop = loop;
        _context = context;
    }

    public PulseApi Api => _api;

    public IntPtr Context => _context;

    public int State => _context != IntPtr.Zero ? _api.ContextGetState(_context) : PulseConstants.ContextTerminated;

    public bool Broken => State is PulseConstants.ContextFailed or PulseConstants.ContextTerminated;

    public string LastError => _context != IntPtr.Zero ? _api.ErrorText(_api.ContextErrno(_context)) : "no connection";

    public static PulseConnection? Open(PulseApi api, string application, int timeoutMs, Func<bool>? stopped, out string? error)
    {
        error = null;
        IntPtr loop = api.MainloopNew();
        if (loop == IntPtr.Zero)
        {
            error = "no mainloop";
            return null;
        }
        IntPtr context;
        using (var name = new Utf8(application))
            context = api.ContextNew(api.MainloopGetApi(loop), name.Pointer);
        if (context == IntPtr.Zero)
        {
            api.MainloopFree(loop);
            error = "no context";
            return null;
        }

        var connection = new PulseConnection(api, loop, context);
        // never autospawn a server of our own, no server running is a valid state and not ours to fix
        if (api.ContextConnect(context, null, PulseConstants.ContextNoAutospawn, IntPtr.Zero) < 0)
        {
            error = connection.LastError;
            connection.Dispose();
            return null;
        }

        var clock = Stopwatch.StartNew();
        while (true)
        {
            int state = connection.State;
            if (state == PulseConstants.ContextReady)
                return connection;
            if (state is PulseConstants.ContextFailed or PulseConstants.ContextTerminated)
            {
                error = connection.LastError;
                break;
            }
            if (clock.ElapsedMilliseconds > timeoutMs)
            {
                error = "the sound server did not answer in time";
                break;
            }
            if (stopped?.Invoke() == true)
            {
                error = "stopped";
                break;
            }
            if (!connection.Iterate(StepMicros))
            {
                error = "the mainloop stopped";
                break;
            }
        }
        connection.Dispose();
        return null;
    }

    public bool Iterate(int timeoutMicros)
    {
        if (_loop == IntPtr.Zero)
            return false;
        if (_api.MainloopPrepare(_loop, timeoutMicros) < 0)
            return false;
        if (_api.MainloopPoll(_loop) < 0)
            return false;
        return _api.MainloopDispatch(_loop) >= 0;
    }

    // on a timeout or a stop the operation is cancelled and its callback never runs again, so the caller can free the
    // gathering handle
    private bool Complete(IntPtr operation, int timeoutMs, Func<bool>? stopped)
    {
        if (operation == IntPtr.Zero)
            return false;
        try
        {
            var clock = Stopwatch.StartNew();
            while (_api.OperationGetState(operation) == PulseConstants.OperationRunning)
            {
                if (clock.ElapsedMilliseconds > timeoutMs || stopped?.Invoke() == true || Broken || !Iterate(StepMicros))
                {
                    _api.OperationCancel(operation);
                    return false;
                }
            }
            return true;
        }
        finally
        {
            _api.OperationUnref(operation);
        }
    }

    public List<PulseSourceRecord>? ListSources(int timeoutMs, Func<bool>? stopped)
    {
        var gather = new Gather<PulseSourceRecord>(_api);
        var handle = GCHandle.Alloc(gather);
        try
        {
            delegate* unmanaged[Cdecl]<IntPtr, PaSourceInfo*, int, IntPtr, void> callback = &OnSource;
            IntPtr operation = _api.ContextGetSourceInfoList(_context, (IntPtr)callback, GCHandle.ToIntPtr(handle));
            return Complete(operation, timeoutMs, stopped) && gather.Ended ? gather.Items : null;
        }
        finally
        {
            handle.Free();
        }
    }

    // every output by name and description. null on a lib without the call or a server that never finished
    public List<(string Name, string Description)>? ListSinks(int timeoutMs, Func<bool>? stopped)
    {
        if (_api.ContextGetSinkInfoList == null)
            return null;
        var gather = new Gather<(string Name, string Description)>(_api);
        var handle = GCHandle.Alloc(gather);
        try
        {
            delegate* unmanaged[Cdecl]<IntPtr, PaSinkInfo*, int, IntPtr, void> callback = &OnSink;
            IntPtr operation = _api.ContextGetSinkInfoList(_context, (IntPtr)callback, GCHandle.ToIntPtr(handle));
            return Complete(operation, timeoutMs, stopped) && gather.Ended ? gather.Items : null;
        }
        finally
        {
            handle.Free();
        }
    }

    public List<PulseSinkInputRecord>? ListSinkInputs(int timeoutMs, Func<bool>? stopped)
    {
        var gather = new Gather<PulseSinkInputRecord>(_api);
        var handle = GCHandle.Alloc(gather);
        try
        {
            delegate* unmanaged[Cdecl]<IntPtr, PaSinkInputInfo*, int, IntPtr, void> callback = &OnSinkInput;
            IntPtr operation = _api.ContextGetSinkInputInfoList(_context, (IntPtr)callback, GCHandle.ToIntPtr(handle));
            return Complete(operation, timeoutMs, stopped) && gather.Ended ? gather.Items : null;
        }
        finally
        {
            handle.Free();
        }
    }

    public PulseServerRecord? ServerInfo(int timeoutMs, Func<bool>? stopped)
    {
        var gather = new Gather<PulseServerRecord>(_api);
        var handle = GCHandle.Alloc(gather);
        try
        {
            delegate* unmanaged[Cdecl]<IntPtr, PaServerInfo*, IntPtr, void> callback = &OnServer;
            IntPtr operation = _api.ContextGetServerInfo(_context, (IntPtr)callback, GCHandle.ToIntPtr(handle));
            return Complete(operation, timeoutMs, stopped) && gather.Items.Count > 0 ? gather.Items[0] : null;
        }
        finally
        {
            handle.Free();
        }
    }

    public void Dispose()
    {
        if (_context != IntPtr.Zero)
        {
            _api.ContextDisconnect(_context);
            _api.ContextUnref(_context);
            _context = IntPtr.Zero;
        }
        if (_loop != IntPtr.Zero)
        {
            _api.MainloopFree(_loop);
            _loop = IntPtr.Zero;
        }
    }

    // CALLBACKS. these run inside dispatch on the holders thread and a throw out of one takes the whole fucking
    // process down
    // so each swallows whatever goes wrong and the list just comes back short or empty

    private sealed class Gather<T>
    {
        public readonly PulseApi Api;
        public readonly List<T> Items = new();
        public bool Ended;

        public Gather(PulseApi api) => Api = api;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSource(IntPtr context, PaSourceInfo* info, int eol, IntPtr userdata)
    {
        try
        {
            if (GCHandle.FromIntPtr(userdata).Target is not Gather<PulseSourceRecord> gather)
                return;
            if (eol != 0 || info == null)
            {
                gather.Ended = eol > 0;
                return;
            }
            gather.Items.Add(new PulseSourceRecord
            {
                Name = Text(info->Name) ?? string.Empty,
                Index = info->Index,
                Description = Text(info->Description) ?? string.Empty,
                MonitorOfSink = info->MonitorOfSink,
                MonitorOfSinkName = Text(info->MonitorOfSinkName),
                DeviceClass = Property(gather.Api, info->Proplist, "device.class"),
            });
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSink(IntPtr context, PaSinkInfo* info, int eol, IntPtr userdata)
    {
        try
        {
            if (GCHandle.FromIntPtr(userdata).Target is not Gather<(string Name, string Description)> gather)
                return;
            if (eol != 0 || info == null)
            {
                gather.Ended = eol > 0;
                return;
            }
            gather.Items.Add((Text(info->Name) ?? string.Empty, Text(info->Description) ?? string.Empty));
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSinkInput(IntPtr context, PaSinkInputInfo* info, int eol, IntPtr userdata)
    {
        try
        {
            if (GCHandle.FromIntPtr(userdata).Target is not Gather<PulseSinkInputRecord> gather)
                return;
            if (eol != 0 || info == null)
            {
                gather.Ended = eol > 0;
                return;
            }
            gather.Items.Add(new PulseSinkInputRecord
            {
                Index = info->Index,
                Sink = info->Sink,
                ProcessId = Property(gather.Api, info->Proplist, "application.process.id"),
                Application = Property(gather.Api, info->Proplist, "application.name"),
            });
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnServer(IntPtr context, PaServerInfo* info, IntPtr userdata)
    {
        try
        {
            if (info == null || GCHandle.FromIntPtr(userdata).Target is not Gather<PulseServerRecord> gather)
                return;
            gather.Items.Add(new PulseServerRecord
            {
                ServerName = Text(info->ServerName) ?? string.Empty,
                ServerVersion = Text(info->ServerVersion) ?? string.Empty,
                DefaultSinkName = Text(info->DefaultSinkName),
                DefaultSourceName = Text(info->DefaultSourceName),
            });
        }
        catch
        {
        }
    }

    private static string? Text(IntPtr pointer) => pointer != IntPtr.Zero ? Marshal.PtrToStringUTF8(pointer) : null;

    private static string? Property(PulseApi api, IntPtr list, string key)
    {
        if (list == IntPtr.Zero)
            return null;
        using var name = new Utf8(key);
        return Text(api.ProplistGets(list, name.Pointer));
    }
}

// utf-8 copy that only lives for one native call
internal readonly unsafe struct Utf8 : IDisposable
{
    private readonly IntPtr _memory;

    public Utf8(string? text) => _memory = text != null ? Marshal.StringToCoTaskMemUTF8(text) : IntPtr.Zero;

    public byte* Pointer => (byte*)_memory;

    public void Dispose()
    {
        if (_memory != IntPtr.Zero)
            Marshal.FreeCoTaskMem(_memory);
    }
}
