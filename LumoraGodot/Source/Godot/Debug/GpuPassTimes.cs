// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Debug;

// samples finished gpu profile timestamps now and then without waiting on the GPU, a build without the
// profiling calls gets skipped - xlinka
internal partial class GpuPassTimes : Node
{
    private const string EnableCall = "set_frame_profiling_enabled";
    private const string AreasCall = "get_frame_profile_areas";
    private const string FrameCall = "get_frame_profile_frame";

    private const double FirstAfterSeconds = 45.0;
    private const double EverySeconds = 120.0;
    private const int FramesPerSample = 60;
    // gives up on a sample when finished frames stop coming back, a minimised window draws nothing
    private const int MostFramesWaited = 600;
    private const int PassesShown = 12;
    private const double SmallestShownMs = 0.05;

    private bool _supported;
    private bool _sampling;
    private double _untilNext = FirstAfterSeconds;
    private ulong _lastFrame;
    private int _frames;
    private int _waited;
    private double _totalMs;
    private double _totalCpuMs;
    private int _cpuFrames;
    private readonly Dictionary<string, double> _passMs = new();
    // since start for the first line
    private long _drawPipelines;
    private long _otherPipelines;

    public override void _Ready()
    {
        var server = RenderingServer.Singleton;
        _supported = server.HasMethod(EnableCall) && server.HasMethod(AreasCall) && server.HasMethod(FrameCall);
        SetProcess(_supported);
    }

    public override void _Process(double delta)
    {
        if (Lumora.Core.Engine.PaceVrLoads)
        {
            if (_sampling)
            {
                RenderingServer.Singleton.Call(EnableCall, false);
                _sampling = false;
            }
            return;
        }
        if (!_sampling)
        {
            _untilNext -= delta;
            if (_untilNext <= 0.0)
                Begin();
            return;
        }

        _waited++;
        ulong frame = RenderingServer.Singleton.Call(FrameCall).AsUInt64();
        if (frame != 0 && frame != _lastFrame)
        {
            _lastFrame = frame;
            Add(RenderingServer.Singleton.Call(AreasCall).AsGodotArray());
        }
        if (_frames >= FramesPerSample || _waited >= MostFramesWaited)
            End();
    }

    private void Begin()
    {
        _sampling = true;
        _frames = 0;
        _waited = 0;
        _totalMs = 0.0;
        _totalCpuMs = 0.0;
        _cpuFrames = 0;
        _passMs.Clear();
        // whatever profile sits there now is from before, only frames read back after this count
        _lastFrame = RenderingServer.Singleton.Call(FrameCall).AsUInt64();
        RenderingServer.Singleton.Call(EnableCall, true);
    }

    // one frame: each timestamp's gpu time to the next is that pass, viewport begin and end marks only split them
    private void Add(global::Godot.Collections.Array areas)
    {
        int count = areas.Count;
        if (count < 2)
            return;
        double previousGpu = 0.0;
        string? previousName = null;
        for (int i = 0; i < count; i++)
        {
            var entry = areas[i].AsGodotArray();
            if (entry.Count < 2)
                continue;
            string name = entry[0].AsString();
            double gpu = entry[1].AsDouble();
            if (previousName != null && previousName.Length > 0 && previousName[0] != '<' && previousName[0] != '>')
            {
                double ms = gpu - previousGpu;
                if (ms > 0.0)
                    _passMs[previousName] = (_passMs.TryGetValue(previousName, out var sum) ? sum : 0.0) + ms;
            }
            previousName = name;
            previousGpu = gpu;
        }
        _totalMs += previousGpu;
        _frames++;

        var first = areas[0].AsGodotArray();
        var last = areas[count - 1].AsGodotArray();
        if (first.Count < 3 || last.Count < 3
            || first[0].AsString() != "Frame Begin" || last[0].AsString() != "< Render Viewports")
            return;
        double firstCpu = first[2].AsDouble();
        double lastCpu = last[2].AsDouble();
        if (!double.IsFinite(firstCpu) || !double.IsFinite(lastCpu) || firstCpu < 0.0 || lastCpu < firstCpu)
            return;
        // Render markers exclude xrWaitFrame, desktop acquire/present, the next-frame fence and xrEndFrame. - xlinka
        _totalCpuMs += lastCpu - firstCpu;
        _cpuFrames++;
    }

    private void End()
    {
        RenderingServer.Singleton.Call(EnableCall, false);
        _sampling = false;
        _untilNext = EverySeconds;
        if (_frames == 0)
            return;

        var line = new StringBuilder();
        line.Append(CultureInfo.InvariantCulture, $"GpuPassTimes: {_totalMs / _frames:0.00} ms on the graphics card a frame over {_frames} frames");
        line.Append(Lumora.Source.Godot.Bootstrap.XRModeManager.Instance?.IsVRActive == true ? " in VR" : " on the desktop");
        if (_cpuFrames > 0)
            line.Append(CultureInfo.InvariantCulture, $"; render recording {_totalCpuMs / _cpuFrames:0.00} ms CPU");
        double shown = 0.0;
        foreach (var (name, ms) in _passMs.OrderByDescending(pair => pair.Value).Take(PassesShown))
        {
            double each = ms / _frames;
            if (each < SmallestShownMs)
                break;
            shown += each;
            line.Append(CultureInfo.InvariantCulture, $"; {name} {each:0.00}");
        }
        double rest = _passMs.Values.Sum() / _frames - shown;
        if (rest >= SmallestShownMs)
            line.Append(CultureInfo.InvariantCulture, $"; everything else {rest:0.00}");
        AppendPipelines(line);
        LumoraLogger.Log(line.ToString());
    }

    // pipelines built since the last line. the ones built at draw time held up a frame, the rest were built off to the
    // side while the stand-in or the shared shader drew
    private void AppendPipelines(StringBuilder line)
    {
        long draw = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw);
        long other = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsCanvas)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsMesh)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSpecialization);
        line.Append(CultureInfo.InvariantCulture, $"; pipelines since the last line {draw - _drawPipelines} built at draw time, {other - _otherPipelines} in the background");
        _drawPipelines = draw;
        _otherPipelines = other;
    }

    public override void _ExitTree()
    {
        if (_sampling)
            RenderingServer.Singleton.Call(EnableCall, false);
        _sampling = false;
        base._ExitTree();
    }
}
