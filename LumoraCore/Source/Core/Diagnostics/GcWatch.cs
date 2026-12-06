// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics.Tracing;
using System.Globalization;

namespace Lumora.Core;

// the runtime's own collector events, read in process. a stop of StopMs or more is logged with what the collector had
// to walk (handles, objects waiting on a finaliser, pinned objects, the old and large heaps) and how much of this
// process the system still holds in RAM, so a log says whether long stops come from the heap being paged out or from
// something piling up. one line per QuietMs at most, the worst stop of that stretch - xlinka
public sealed class GcWatch : EventListener
{
    private const double StopMs = 100.0;
    private const long QuietMs = 20000;
    private const string RuntimeSource = "Microsoft-Windows-DotNETRuntime";
    private const long GcKeyword = 0x1;

    private static GcWatch? s_current;

    private readonly object _lock = new();
    private long _suspendTicks;
    private int _gen = -1;
    private int _type = -1;
    private long _handles = -1;
    private long _finalizable = -1;
    private long _pinned = -1;
    private double _gen2Mb;
    private double _largeMb;
    private double _worstMs;
    private string _worstKind = "";
    private int _stopsOver;
    private long _lastLog;

    private GcWatch()
    {
    }

    // once, at engine start
    public static void Start()
    {
        if (s_current != null)
            return;
        try
        {
            s_current = new GcWatch();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"GcWatch: the runtime's collector events are not available here ({ex.Message})");
        }
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == RuntimeSource)
            EnableEvents(source, EventLevel.Informational, (EventKeywords)GcKeyword);
    }

    private static long Read(EventWrittenEventArgs e, string name)
    {
        int i = e.PayloadNames?.IndexOf(name) ?? -1;
        if (i < 0 || e.Payload == null || e.Payload[i] == null)
            return -1;
        return Convert.ToInt64(e.Payload[i], CultureInfo.InvariantCulture);
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        string? name = e.EventName;
        if (name == null)
            return;
        if (name.StartsWith("GCStart", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                _gen = (int)Read(e, "Depth");
                _type = (int)Read(e, "Type");
            }
        }
        else if (name.StartsWith("GCSuspendEEBegin", StringComparison.Ordinal))
        {
            lock (_lock)
                _suspendTicks = e.TimeStamp.Ticks;
        }
        else if (name.StartsWith("GCRestartEEEnd", StringComparison.Ordinal))
        {
            Stopped(e.TimeStamp.Ticks);
        }
        else if (name.StartsWith("GCHeapStats", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                _handles = Read(e, "GCHandleCount");
                _finalizable = Read(e, "FinalizationPromotedCount");
                _pinned = Read(e, "PinnedObjectCount");
                _gen2Mb = Read(e, "GenerationSize2") / 1048576.0;
                _largeMb = Read(e, "GenerationSize3") / 1048576.0;
            }
        }
    }

    private void Stopped(long restartTicks)
    {
        string? line = null;
        lock (_lock)
        {
            if (_suspendTicks == 0)
                return;
            double ms = (restartTicks - _suspendTicks) / (double)TimeSpan.TicksPerMillisecond;
            _suspendTicks = 0;
            if (ms < StopMs)
                return;
            _stopsOver++;
            if (ms > _worstMs)
            {
                _worstMs = ms;
                _worstKind = Kind(_gen, _type);
            }
            long now = Environment.TickCount64;
            if (_lastLog != 0 && now - _lastLog < QuietMs)
                return;
            _lastLog = now;
            string ram = OwnProcessMemory.TryRead(out long working, out long privateBytes, out _) && privateBytes > 0
                ? $"this process {100.0 * working / privateBytes:0}% in RAM"
                : "this process's RAM share unknown";
            int load = OwnProcessMemory.MachineLoad();
            string machine = load >= 0 ? $", machine memory {load}% in use" : "";
            line = $"GcWatch: {_stopsOver} stop(s) of {StopMs:0} ms or more, worst {_worstMs:0} ms in {_worstKind}; "
                + $"{_handles:N0} handles, {_finalizable:N0} waiting on finalisers, {_pinned:N0} pinned, old heap {_gen2Mb:0} MB, "
                + $"large objects {_largeMb:0} MB; {ram}{machine}";
            _stopsOver = 0;
            _worstMs = 0;
        }
        if (line != null)
            Logging.Logger.Log(line);
    }

    // the collection a stop belongs to. a background full collection stops twice, the second time near its end
    private static string Kind(int gen, int type) => type switch
    {
        1 => $"a background gen{gen} collection",
        2 => "a young collection during a background one",
        _ => $"a blocking gen{gen} collection",
    };
}
