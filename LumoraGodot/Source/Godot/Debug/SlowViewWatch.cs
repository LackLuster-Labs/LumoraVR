// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Debug;

// counters sampled every view frame so a slow one can tell managed pauses from rendering and queued work - xlinka
internal static class SlowViewWatch
{
    private const double LongMs = 100.0;
    private const double LongPeriods = 4.0;
    private const double RepeatSeconds = 1.0;
    private const int ScopesShown = 4;
    private const double SmallestScopeMs = 1.0;

    private static long _pauseTicks = -1;
    private static long _faults = -1;
    private static long _drawPipelines = -1;
    private static long _nodes = -1;
    private static long _objects = -1;
    private static long _lastLine;
    private static int _unsaid;
    private static double _worstUnsaid;
    private static readonly List<(string Name, double Ms, int Calls)> _scopes = new();
    private static readonly string[] StageNames = { "nodes after ours", "draw and present", "between frames", "physics", "nodes before ours" };

    // runner, as a frame starts. wall, world and idle are the frame that just ended, the counters are read here so what
    // moved since the last call is that frame. stages are the debug split of the same frame or null
    public static void Frame(double wallMs, double worldMs, double idleMs, double periodMs, double[]? stages)
    {
        long pauseTicks = GC.GetTotalPauseDuration().Ticks;
        bool read = Lumora.Core.OwnProcessMemory.TryRead(out long workingSet, out long privateBytes, out long faults);
        double pausedMs = _pauseTicks >= 0 ? (pauseTicks - _pauseTicks) / (double)TimeSpan.TicksPerMillisecond : 0.0;
        long faulted = read && _faults >= 0 ? faults - _faults : -1;
        _pauseTicks = pauseTicks;
        if (read)
            _faults = faults;
        // two counters the engine keeps anyway. a frame that freed a leaver's whole body shows it here, one that ran
        // something of ours shows it under "ours" - xlinka
        long nodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        long nodesWere = _nodes, objectsWere = _objects;
        _nodes = nodes;
        _objects = objects;

        double own = wallMs - System.Math.Max(0.0, worldMs) - System.Math.Max(0.0, idleMs);
        if (!double.IsFinite(own) || own < System.Math.Max(LongMs, periodMs * LongPeriods))
            return;

        long now = System.Environment.TickCount64;
        if (_lastLine != 0 && now - _lastLine < RepeatSeconds * 1000.0)
        {
            _unsaid++;
            _worstUnsaid = System.Math.Max(_worstUnsaid, own);
            return;
        }
        _lastLine = now;

        var line = new StringBuilder(320);
        line.Append(CultureInfo.InvariantCulture, $"SlowView: {own:0} ms outside the world (frame {wallMs:0} ms, world {System.Math.Max(0.0, worldMs):0} ms");
        if (idleMs > 0.0)
            line.Append(CultureInfo.InvariantCulture, $", waited {idleMs:0} ms");
        line.Append("): ");
        var drain = Lumora.Godot.Hooks.MainThreadWork.LastDrainMs;
        line.Append(CultureInfo.InvariantCulture, $"main-thread work {drain:0.0} ms in {Lumora.Godot.Hooks.MainThreadWork.LastDrainItems}");
        if (Lumora.Godot.Hooks.MainThreadWork.LastSlowestMs >= 1.0)
            line.Append(CultureInfo.InvariantCulture, $" (slowest {Lumora.Godot.Hooks.MainThreadWork.LastSlowest} {Lumora.Godot.Hooks.MainThreadWork.LastSlowestMs:0.0} ms)");
        line.Append(CultureInfo.InvariantCulture, $", {Lumora.Godot.Hooks.MainThreadWork.Pending} waiting; collector {pausedMs:0} ms");
        if (faulted >= 0)
        {
            line.Append(CultureInfo.InvariantCulture, $"; {faulted:N0} page faults");
            if (privateBytes > 0)
                line.Append(CultureInfo.InvariantCulture, $", working set {workingSet / 1048576} MB, private {privateBytes / 1048576} MB");
            int load = Lumora.Core.OwnProcessMemory.MachineLoad();
            if (load >= 0)
                line.Append(CultureInfo.InvariantCulture, $", machine {load}% used");
        }
        if (nodesWere >= 0)
            line.Append(CultureInfo.InvariantCulture, $"; {nodes:N0} nodes ({nodes - nodesWere:+#,0;-#,0;0}), {objects:N0} engine objects ({objects - objectsWere:+#,0;-#,0;0})");
        if (Lumora.Core.Engine.PaceVrLoads)
        {
            // Asking the render thread for live counters can stall the next headset frame too.
            _drawPipelines = -1;
            long textureKiB = Lumora.Godot.Hooks.MainThreadWork.LastPictureBytes >> 10;
            int pending = Lumora.Core.Assets.ShaderBuildStatus.Pending;
            line.Append(CultureInfo.InvariantCulture, $"; VR load, last texture batch {textureKiB} KiB, {pending} shaders pending");
            line.Append(CultureInfo.InvariantCulture, $", last sample {Lumora.Core.MemoryWatch.CardBytes >> 20} MiB on card, {Lumora.Core.MemoryWatch.PipelinesCompiled} pipelines compiled");
        }
        else
        {
            long draw = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw);
            if (_drawPipelines >= 0)
                line.Append(CultureInfo.InvariantCulture, $"; {draw - _drawPipelines} pipelines built at draw time since the last of these");
            _drawPipelines = draw;
        }
        if (stages != null && stages.Length == StageNames.Length && stages[1] >= 0.0)
        {
            line.Append("; engine");
            for (int i = 0; i < StageNames.Length; i++)
                line.Append(CultureInfo.InvariantCulture, $"{(i == 0 ? " " : ", ")}{StageNames[i]} {stages[i]:0.0}");
            Lumora.Godot.Hooks.GodotSideCost.CollectLast(_scopes);
            _scopes.Sort(static (a, b) => b.Ms.CompareTo(a.Ms));
            int shown = 0;
            foreach (var (name, ms, calls) in _scopes)
            {
                if (shown >= ScopesShown || ms < SmallestScopeMs)
                    break;
                line.Append(CultureInfo.InvariantCulture, $"{(shown == 0 ? "; ours " : ", ")}{name} {ms:0.0} ms x{calls}");
                shown++;
            }
        }
        if (_unsaid > 0)
        {
            line.Append(CultureInfo.InvariantCulture, $" ({_unsaid} more since the last, worst {_worstUnsaid:0} ms)");
            _unsaid = 0;
            _worstUnsaid = 0.0;
        }
        LumoraLogger.Log(line.ToString());
    }
}
