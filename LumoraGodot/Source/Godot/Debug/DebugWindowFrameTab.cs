// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;
using LogLevel = Lumora.Core.Logging.Logger.LogLevel;

namespace Lumora.Godot.Debug;

#nullable enable

public partial class DebugWindow
{
    // 0.25 s a sample, a bit over 20 min of history. capped so an overnight session doesn't become the memory hog
    // it's reporting on
    private const int MaxFrameSamples = 5000;

    // bump when the FRAM layout changes, a mismatch is reported, never guessed at
    private const int FrameFieldCount = 52 + DebugUdpSender.FrameTailFields;
    private bool _warnedFrameLayout;

    private readonly List<FrameSample> _frameSamples = new();
    private FrameSample? _latestFrame;
    private bool _frameUiDirty;
    private long _framePacketCount;
    private bool _frameRecording = true;
    private string _lastExportDirectory = string.Empty;

    private CheckButton? _frameRecordToggle;
    private Button? _frameExportBtn;
    private Button? _frameOpenFolderBtn;
    private Button? _frameClearBtn;
    private Label? _frameCaptureStatus;
    private Tree? _framePhaseTree;
    private Tree? _frameHookTree;
    private Label? _frameShadowHint;
    private Label? _frameStutterHint;
    private Tree? _frameViewportTree;
    private Label? _frameRenderCpuValue;
    private Label? _frameRenderGpuValue;
    private Label? _frameSetupValue;
    private Label? _frameCpuValue;
    private Label? _frameDrawsVisibleValue;
    private Label? _frameDrawsShadowValue;
    private Label? _frameDrawsCanvasValue;
    private Label? _frameObjectsVisibleValue;
    private Label? _frameObjectsShadowValue;
    private Label? _frameGpuMemValue;

    private sealed class HookCost
    {
        public string Name = string.Empty;
        public double Ms;
        public int Count;
    }

    private sealed class FrameSample
    {
        public double WallClockSeconds;
        public double CpuFrameMs;
        public double WorldTotalMs;
        public double SyncMs;
        public double PreMs;
        public double CompMs;
        public double ChangeMs;
        public double HooksMs;
        public double EndMs;
        public double LateMs;
        public double ScriptsMs;
        public double RenderCpuMs;
        public double RenderGpuMs;
        public double FrameSetupCpuMs;
        public double EngineInputMs;
        public double EngineCoroutinesMs;
        public double EngineFixedMs;
        public double EngineAssetsMs;
        public double HostNetworkMs;
        public double HostEngineMs;
        public double HostTailMs;
        public long DrawsVisible;
        public long DrawsShadow;
        public long DrawsCanvas;
        public long ObjectsVisible;
        public long ObjectsShadow;
        public long GpuTextureBytes;
        public long GpuBufferBytes;
        public long GpuTotalBytes;
        public long OrphanNodes;
        public long StaticMemBytes;
        public long PhysicsActiveObjects;
        public long PhysicsCollisionPairs;
        public long PhysicsIslands;
        public long PipeCanvas;
        public long PipeMesh;
        public long PipeSurface;
        public long PipeDraw;
        public long PipeSpecialization;
        public long DriverAllocationCount;
        public long DriverTotalMemBytes;
        public string PerfReport = string.Empty;
        // godots own stages with our hook code taken out, -1 when the game didn't see the frame whole
        public double GodotAfterMs;
        public double GodotDrawMs;
        public double GodotBetweenMs;
        public double GodotPhysicsMs;
        public double GodotBeforeMs;
        public double RunnerMs;
        public double OursGodotMs;
        public double[] GpuPassMs = new double[DebugUdpSender.GpuPassFields];
        public double OtherWorldsMs;
        public List<HookCost> Hooks = new();
        public List<HookCost> GodotSide = new();
        public List<ViewportCost> Viewports = new();

        public long PipelineTotal => PipeCanvas + PipeMesh + PipeSurface + PipeDraw + PipeSpecialization;

        public bool StagesSeen => GodotAfterMs >= 0 && GodotDrawMs >= 0 && GodotBetweenMs >= 0 && GodotPhysicsMs >= 0
            && GodotBeforeMs >= 0;

        // the old single row, whatever our measured parts don't cover
        public double GodotRemainderMs => System.Math.Max(0.0, CpuFrameMs - (HostEngineMs + HostNetworkMs + HostTailMs + RenderCpuMs));
    }

    private sealed class ViewportCost
    {
        public string Name = string.Empty;
        public long Draws;
        public double GpuMs;
        public double CpuMs;
    }

    private void CacheFrameTabReferences()
    {
        _frameRecordToggle = GetNodeOrNull<CheckButton>("%FrameRecordToggle");
        _frameExportBtn = GetNodeOrNull<Button>("%FrameExportBtn");
        _frameOpenFolderBtn = GetNodeOrNull<Button>("%FrameOpenFolderBtn");
        _frameClearBtn = GetNodeOrNull<Button>("%FrameClearBtn");
        _frameCaptureStatus = GetNodeOrNull<Label>("%FrameCaptureStatus");
        _framePhaseTree = GetNodeOrNull<Tree>("%FramePhaseTree");
        _frameHookTree = GetNodeOrNull<Tree>("%FrameHookTree");
        _frameShadowHint = GetNodeOrNull<Label>("%FrameShadowHint");
        _frameStutterHint = GetNodeOrNull<Label>("%FrameStutterHint");
        _frameViewportTree = GetNodeOrNull<Tree>("%FrameViewportTree");
        _frameRenderCpuValue = GetNodeOrNull<Label>("%FrameRenderCpuValue");
        _frameRenderGpuValue = GetNodeOrNull<Label>("%FrameRenderGpuValue");
        _frameSetupValue = GetNodeOrNull<Label>("%FrameSetupValue");
        _frameCpuValue = GetNodeOrNull<Label>("%FrameCpuValue");
        _frameDrawsVisibleValue = GetNodeOrNull<Label>("%FrameDrawsVisibleValue");
        _frameDrawsShadowValue = GetNodeOrNull<Label>("%FrameDrawsShadowValue");
        _frameDrawsCanvasValue = GetNodeOrNull<Label>("%FrameDrawsCanvasValue");
        _frameObjectsVisibleValue = GetNodeOrNull<Label>("%FrameObjectsVisibleValue");
        _frameObjectsShadowValue = GetNodeOrNull<Label>("%FrameObjectsShadowValue");
        _frameGpuMemValue = GetNodeOrNull<Label>("%FrameGpuMemValue");
    }

    private void ConfigureFrameTab()
    {
        ConfigureProfilerTree(_framePhaseTree, "Phase");
        _framePhaseTree?.SetColumnTitle(2, "Share");
        ConfigureProfilerTree(_frameHookTree, "Hook Type");
        _frameHookTree?.SetColumnTitle(2, "Calls");
        ConfigureProfilerTree(_frameViewportTree, "Viewport");
        _frameViewportTree?.SetColumnTitle(1, "GPU");
        _frameViewportTree?.SetColumnTitle(2, "Draws");

        _frameRecordToggle?.Connect("toggled", Callable.From<bool>(pressed => _frameRecording = pressed));
        _frameExportBtn?.Connect("pressed", Callable.From(ExportFrameCsv));
        _frameOpenFolderBtn?.Connect("pressed", Callable.From(OpenExportFolder));
        _frameClearBtn?.Connect("pressed", Callable.From(ClearFrameSamples));
    }

    private readonly Dictionary<string, HookCost> _componentTotals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _componentPeaks = new(StringComparer.Ordinal);
    private int _componentSamples;

    private void AccumulateComponentProfile(List<(string name, float ms, int count)> components)
    {
        if (!_frameRecording)
        {
            return;
        }

        _componentSamples++;
        foreach (var entry in components)
        {
            if (!_componentTotals.TryGetValue(entry.name, out var acc))
            {
                acc = new HookCost { Name = entry.name };
                _componentTotals[entry.name] = acc;
            }
            acc.Ms += entry.ms;
            acc.Count += entry.count;

            _componentPeaks.TryGetValue(entry.name, out double worst);
            if (entry.ms > worst)
                _componentPeaks[entry.name] = entry.ms;
        }
    }

    private string BuildComponentCsv()
    {
        var ordered = new List<HookCost>(_componentTotals.Values);
        ordered.Sort((a, b) => b.Ms.CompareTo(a.Ms));

        var sb = new StringBuilder(ordered.Count * 90);
        sb.AppendLine("component_type,total_ms,mean_ms_per_sample,peak_ms_in_one_sample,total_calls,samples_seen");
        int samples = System.Math.Max(1, _componentSamples);
        foreach (var entry in ordered)
        {
            _componentPeaks.TryGetValue(entry.Name, out double worst);
            sb.Append(Csv(entry.Name)).Append(',');
            sb.Append(F(entry.Ms)).Append(',');
            sb.Append(F(entry.Ms / samples)).Append(',');
            sb.Append(F(worst)).Append(',');
            sb.Append(entry.Count).Append(',');
            sb.AppendLine(samples.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private void ClearFrameSamples()
    {
        _frameSamples.Clear();
        _componentTotals.Clear();
        _componentPeaks.Clear();
        _componentSamples = 0;
        _frameUiDirty = true;
    }

    // FRAM|cpuFrame|total|sync|pre|comp|change|hooks|end|late|renderCpu|renderGpu|frameSetup
    //     |drawsVis|drawsShadow|drawsCanvas|objVis|objShadow|gpuTex|gpuBuf|gpuTotal|hookList
    private void HandleFramePacket(string[] parts)
    {
        // EXACT count, a minimum-length check cant catch a layout change, only a truncation -xlinka
        if (parts.Length != FrameFieldCount)
        {
            if (!_warnedFrameLayout)
            {
                _warnedFrameLayout = true;
                AddLocalLog(LogLevel.ERROR,
                    $"Frame packet has {parts.Length} fields, this console expects {FrameFieldCount}. "
                    + "The game and the debug console are different builds - close this window and let the "
                    + "game respawn it. Ignoring frame packets until then.");
                _logsDirty = true;
            }
            return;
        }

        var sample = new FrameSample
        {
            WallClockSeconds = Time.GetTicksMsec() / 1000.0,
            CpuFrameMs = ParseD(parts[1]),
            WorldTotalMs = ParseD(parts[2]),
            SyncMs = ParseD(parts[3]),
            PreMs = ParseD(parts[4]),
            CompMs = ParseD(parts[5]),
            ChangeMs = ParseD(parts[6]),
            HooksMs = ParseD(parts[7]),
            EndMs = ParseD(parts[8]),
            LateMs = ParseD(parts[9]),
            RenderCpuMs = ParseD(parts[10]),
            RenderGpuMs = ParseD(parts[11]),
            FrameSetupCpuMs = ParseD(parts[12]),
            EngineInputMs = ParseD(parts[13]),
            EngineCoroutinesMs = ParseD(parts[14]),
            EngineFixedMs = ParseD(parts[15]),
            EngineAssetsMs = ParseD(parts[16]),
            HostNetworkMs = ParseD(parts[17]),
            HostEngineMs = ParseD(parts[18]),
            HostTailMs = ParseD(parts[19]),
            DrawsVisible = ParseL(parts[20]),
            DrawsShadow = ParseL(parts[21]),
            DrawsCanvas = ParseL(parts[22]),
            ObjectsVisible = ParseL(parts[23]),
            ObjectsShadow = ParseL(parts[24]),
            GpuTextureBytes = ParseL(parts[25]),
            GpuBufferBytes = ParseL(parts[26]),
            GpuTotalBytes = ParseL(parts[27]),
            OrphanNodes = ParseL(parts[28]),
            StaticMemBytes = ParseL(parts[29]),
            PhysicsActiveObjects = ParseL(parts[30]),
            PhysicsCollisionPairs = ParseL(parts[31]),
            PhysicsIslands = ParseL(parts[32]),
            PipeCanvas = ParseL(parts[33]),
            PipeMesh = ParseL(parts[34]),
            PipeSurface = ParseL(parts[35]),
            PipeDraw = ParseL(parts[36]),
            PipeSpecialization = ParseL(parts[37]),
            DriverAllocationCount = ParseL(parts[38]),
            DriverTotalMemBytes = ParseL(parts[39]),
            PerfReport = parts[42],
            ScriptsMs = ParseD(parts[43]),
            GodotAfterMs = ParseD(parts[44]),
            GodotDrawMs = ParseD(parts[45]),
            GodotBetweenMs = ParseD(parts[46]),
            GodotPhysicsMs = ParseD(parts[47]),
            GodotBeforeMs = ParseD(parts[48]),
            RunnerMs = ParseD(parts[49]),
            OursGodotMs = ParseD(parts[50]),
        };
        for (int pass = 0; pass < DebugUdpSender.GpuPassFields; pass++)
            sample.GpuPassMs[pass] = ParseD(parts[52 + pass]);
        sample.OtherWorldsMs = ParseD(parts[52 + DebugUdpSender.GpuPassFields]);

        foreach (var entry in parts[51].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = entry.Split(':');
            if (fields.Length != 3)
                continue;
            sample.GodotSide.Add(new HookCost
            {
                Name = fields[0],
                Ms = ParseD(fields[1]),
                Count = TryInt(fields[2], out int calls) ? calls : 0,
            });
        }

        foreach (var row in parts[41].Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = row.Split('~');
            if (f.Length < 4)
                continue;
            sample.Viewports.Add(new ViewportCost
            {
                Name = f[0],
                Draws = ParseL(f[1]),
                GpuMs = ParseD(f[2]),
                CpuMs = ParseD(f[3]),
            });
        }

        foreach (var entry in parts[40].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = entry.Split(':');
            if (fields.Length != 3)
                continue;
            sample.Hooks.Add(new HookCost
            {
                Name = fields[0],
                Ms = ParseD(fields[1]),
                Count = TryInt(fields[2], out int c) ? c : 0,
            });
        }

        _framePacketCount++;
        _latestFrame = sample;

        if (_frameRecording)
        {
            _frameSamples.Add(sample);
            if (_frameSamples.Count > MaxFrameSamples)
            {
                _frameSamples.RemoveRange(0, _frameSamples.Count - MaxFrameSamples);
            }
        }

        _frameUiDirty = true;
    }

    private void RefreshFrameUi()
    {
        if (!_frameUiDirty)
        {
            return;
        }
        _frameUiDirty = false;

        var sample = _latestFrame;
        if (sample == null)
        {
            SetLabel(_frameCaptureStatus, "Waiting for frame packets...");
            return;
        }

        SetLabel(_frameCaptureStatus,
            $"{_framePacketCount} frame packets   |   {_frameSamples.Count} samples held"
            + (_frameRecording ? " (recording)" : " (paused)")
            + (_lastExportDirectory.Length > 0 ? $"   |   last export: {_lastExportDirectory}" : ""));

        SetLabel(_frameRenderCpuValue, Ms(sample.RenderCpuMs));
        SetLabel(_frameRenderGpuValue, sample.RenderGpuMs > 0.0 ? Ms(sample.RenderGpuMs) : "n/a");
        SetLabel(_frameSetupValue, Ms(sample.FrameSetupCpuMs));
        SetLabel(_frameCpuValue, Ms(sample.CpuFrameMs));
        SetLabel(_frameDrawsVisibleValue, sample.DrawsVisible.ToString("N0", CultureInfo.InvariantCulture));
        SetLabel(_frameDrawsShadowValue, sample.DrawsShadow.ToString("N0", CultureInfo.InvariantCulture));
        SetLabel(_frameDrawsCanvasValue, sample.DrawsCanvas.ToString("N0", CultureInfo.InvariantCulture));
        SetLabel(_frameObjectsVisibleValue, sample.ObjectsVisible.ToString("N0", CultureInfo.InvariantCulture));
        SetLabel(_frameObjectsShadowValue, sample.ObjectsShadow.ToString("N0", CultureInfo.InvariantCulture));
        SetLabel(_frameGpuMemValue,
            $"{FormatBytes(sample.GpuTextureBytes)} / {FormatBytes(sample.GpuBufferBytes)} / {FormatBytes(sample.GpuTotalBytes)}");

        UpdateShadowHint(sample);
        UpdateStutterHint(sample);
        RebuildPhaseTree(sample);
        RebuildHookTree(sample);
        RebuildViewportTree(sample);
    }

    private void UpdateStutterHint(FrameSample sample)
    {
        if (_frameStutterHint == null)
        {
            return;
        }

        if (sample.PipelineTotal > 0)
        {
            SetLabel(_frameStutterHint,
                $"Shader pipelines compiled this frame: {sample.PipelineTotal} "
                + $"(canvas {sample.PipeCanvas}, mesh {sample.PipeMesh}, surface {sample.PipeSurface}, "
                + $"draw {sample.PipeDraw}, specialization {sample.PipeSpecialization}). "
                + "That is a compile stall this sample, not slow content.",
                new Color(1f, 0.6f, 0.35f));
        }
        else
        {
            string orphans = sample.OrphanNodes > 0 ? $"   |   orphan nodes: {sample.OrphanNodes}" : "";
            SetLabel(_frameStutterHint,
                $"No shader compiles this frame.   |   physics: {sample.PhysicsActiveObjects} active, "
                + $"{sample.PhysicsCollisionPairs} pairs, {sample.PhysicsIslands} islands{orphans}",
                new Color(0.55f, 0.55f, 0.62f));
        }
    }

    private void RebuildViewportTree(FrameSample sample)
    {
        if (_frameViewportTree == null)
        {
            return;
        }

        _frameViewportTree.Clear();
        var root = _frameViewportTree.CreateItem();

        if (sample.Viewports.Count == 0)
        {
            var empty = _frameViewportTree.CreateItem(root);
            empty.SetText(0, "No viewports reported.");
            return;
        }

        sample.Viewports.Sort((a, b) => b.GpuMs.CompareTo(a.GpuMs));
        foreach (var viewport in sample.Viewports)
        {
            var item = _frameViewportTree.CreateItem(root);
            item.SetText(0, viewport.Name);
            item.SetText(1, viewport.GpuMs > 0.0 ? Ms(viewport.GpuMs) : "n/a");
            item.SetText(2, viewport.Draws.ToString("N0", CultureInfo.InvariantCulture));
        }

        if (sample.PerfReport.Length > 0)
        {
            var report = _frameViewportTree.CreateItem(root);
            report.SetText(0, "driver: " + sample.PerfReport);
            report.SetCustomColor(0, new Color(0.55f, 0.55f, 0.62f));
        }
        if (sample.DriverTotalMemBytes > 0)
        {
            var driver = _frameViewportTree.CreateItem(root);
            driver.SetText(0, $"driver allocations: {sample.DriverAllocationCount:N0}");
            driver.SetText(1, FormatBytes(sample.DriverTotalMemBytes));
            driver.SetCustomColor(0, new Color(0.55f, 0.55f, 0.62f));
        }
    }

    private void UpdateShadowHint(FrameSample sample)
    {
        long total = sample.DrawsVisible + sample.DrawsShadow + sample.DrawsCanvas;
        if (_frameShadowHint == null || total <= 0)
        {
            SetLabel(_frameShadowHint, "");
            return;
        }

        double shadowShare = sample.DrawsShadow * 100.0 / total;
        if (shadowShare >= 40.0)
        {
            SetLabel(_frameShadowHint,
                $"Shadows are {shadowShare:F0}% of all draw calls this frame. Cutting shadow distance, "
                + "splits, or turning shadows off on lights that do not need them is the biggest single lever here.",
                new Color(1f, 0.6f, 0.35f));
        }
        else
        {
            SetLabel(_frameShadowHint, $"Shadow pass is {shadowShare:F0}% of draw calls.",
                new Color(0.55f, 0.55f, 0.62f));
        }
    }

    private void RebuildPhaseTree(FrameSample sample)
    {
        if (_framePhaseTree == null)
        {
            return;
        }

        _framePhaseTree.Clear();
        var root = _framePhaseTree.CreateItem();

        // world total not process delta, these seven are parts of the world update
        double denominator = sample.WorldTotalMs > 0.0001 ? sample.WorldTotalMs : 1.0;

        void Row(string name, double ms, bool emphasise = false)
        {
            var item = _framePhaseTree.CreateItem(root);
            item.SetText(0, name);
            item.SetText(1, Ms(ms));
            item.SetText(2, $"{ms * 100.0 / denominator:F1}%");
            if (emphasise)
            {
                var colour = new Color(1f, 0.75f, 0.4f);
                item.SetCustomColor(0, colour);
                item.SetCustomColor(1, colour);
                item.SetCustomColor(2, colour);
            }
        }

        double worst = System.Math.Max(sample.SyncMs, System.Math.Max(sample.PreMs, System.Math.Max(sample.ScriptsMs,
            System.Math.Max(sample.CompMs, System.Math.Max(sample.ChangeMs,
            System.Math.Max(sample.HooksMs, System.Math.Max(sample.EndMs, sample.LateMs)))))));

        Row("sync (queued input work: particles, cloth, bones, IK + transport)", sample.SyncMs, sample.SyncMs >= worst);
        Row("pre (assets, events, input, coroutines)", sample.PreMs, sample.PreMs >= worst);
        Row("scripts (queued events + per-frame updates)", sample.ScriptsMs, sample.ScriptsMs >= worst);
        Row("comp (component OnUpdate)", sample.CompMs, sample.CompMs >= worst);
        Row("change (OnChanges drain)", sample.ChangeMs, sample.ChangeMs >= worst);
        Row("hooks (engine flush, budgeted)", sample.HooksMs, sample.HooksMs >= worst);
        Row("end (destructions, trash)", sample.EndMs, sample.EndMs >= worst);
        Row("late (late updates + 2nd hook flush)", sample.LateMs, sample.LateMs >= worst);

        var engine = _framePhaseTree.CreateItem(root);
        engine.SetText(0, "-- outside the world update --");
        engine.SetCustomColor(0, new Color(0.55f, 0.55f, 0.62f));

        TreeItem Flat(string name, double ms, TreeItem? under = null)
        {
            var item = _framePhaseTree.CreateItem(under ?? root);
            item.SetText(0, name);
            item.SetText(1, Ms(ms));
            item.SetText(2, sample.CpuFrameMs > 0.0001 ? $"{ms * 100.0 / sample.CpuFrameMs:F1}% of frame" : "-");
            return item;
        }

        Flat("engine: input pass (poll + queue)", sample.EngineInputMs);
        Flat("engine: coroutines", sample.EngineCoroutinesMs);
        Flat("engine: fixed updates", sample.EngineFixedMs);
        Flat("engine: assets", sample.EngineAssetsMs);
        Flat("host: network pump", sample.HostNetworkMs);
        Flat("host: overlays, telemetry, platform polls", sample.HostTailMs);

        if (sample.StagesSeen)
        {
            // the whole frame in stages that add up, our hook code taken out of godots and listed on its own
            // vsync blocks in present so it lands in draw, an fps cap sleeps between frames -xlinka
            var ours = Flat("ours, called by godot (frame signals + hook nodes)", sample.OursGodotMs);
            sample.GodotSide.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            foreach (var entry in sample.GodotSide)
            {
                var child = Flat(entry.Name, entry.Ms, ours);
                child.SetText(2, $"{entry.Count} call{(entry.Count == 1 ? "" : "s")}");
            }
            ours.Collapsed = sample.GodotSide.Count > 8;
            Flat("godot: nodes before ours", sample.GodotBeforeMs);
            Flat("godot: physics step", sample.GodotPhysicsMs);
            Flat("godot: nodes after ours + deferred calls", sample.GodotAfterMs);
            var draw = Flat("godot: draw + present (GPU and vsync waits land here)", sample.GodotDrawMs);
            Flat("render submit, main view (CPU)", sample.RenderCpuMs, draw);
            Flat("godot: between frames (OS events, input, audio, fps cap)", sample.GodotBetweenMs);
            double counted = sample.RunnerMs + sample.OursGodotMs + sample.GodotBeforeMs + sample.GodotPhysicsMs
                + sample.GodotAfterMs + sample.GodotDrawMs + sample.GodotBetweenMs;
            double untimed = System.Math.Max(0.0, sample.RunnerMs - (sample.HostEngineMs + sample.HostNetworkMs + sample.HostTailMs))
                + System.Math.Max(0.0, sample.CpuFrameMs - counted);
            Flat("unaccounted (runner glue, rounding)", untimed);
        }
        else
        {
            // stages not seen whole, render thread on or an older game build
            Flat("render submit (CPU)", sample.RenderCpuMs);
            Flat("GODOT + vsync (not split this frame)", sample.GodotRemainderMs);
        }

        var totalItem = _framePhaseTree.CreateItem(root);
        totalItem.SetText(0, "world update total");
        totalItem.SetText(1, Ms(sample.WorldTotalMs));
        totalItem.SetText(2, sample.CpuFrameMs > 0.0001
            ? $"{sample.WorldTotalMs * 100.0 / sample.CpuFrameMs:F1}% of frame"
            : "-");
    }

    private void RebuildHookTree(FrameSample sample)
    {
        if (_frameHookTree == null)
        {
            return;
        }

        _frameHookTree.Clear();
        var root = _frameHookTree.CreateItem();

        if (sample.Hooks.Count == 0)
        {
            var empty = _frameHookTree.CreateItem(root);
            empty.SetText(0, "No hook cost recorded this frame.");
            return;
        }

        sample.Hooks.Sort((a, b) => b.Ms.CompareTo(a.Ms));
        foreach (var hook in sample.Hooks)
        {
            var item = _frameHookTree.CreateItem(root);
            item.SetText(0, hook.Name);
            item.SetText(1, Ms(hook.Ms));
            item.SetText(2, hook.Count.ToString(CultureInfo.InvariantCulture));
        }
    }

    private void ExportFrameCsv()
    {
        if (_frameSamples.Count == 0)
        {
            SetLabel(_frameCaptureStatus, "Nothing captured yet - turn Record on and reproduce the problem first.",
                new Color(1f, 0.6f, 0.35f));
            return;
        }

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string directory = ProjectSettings.GlobalizePath("user://profiles");

        try
        {
            System.IO.Directory.CreateDirectory(directory);
            string framesPath = System.IO.Path.Combine(directory, $"lumora-frames-{stamp}.csv");
            string hooksPath = System.IO.Path.Combine(directory, $"lumora-hooks-{stamp}.csv");
            string componentsPath = System.IO.Path.Combine(directory, $"lumora-components-{stamp}.csv");

            System.IO.File.WriteAllText(framesPath, BuildFrameCsv(), Encoding.UTF8);
            System.IO.File.WriteAllText(hooksPath, BuildHookCsv(), Encoding.UTF8);
            System.IO.File.WriteAllText(componentsPath, BuildComponentCsv(), Encoding.UTF8);

            _lastExportDirectory = directory;
            SetLabel(_frameCaptureStatus,
                $"Exported {_frameSamples.Count} frame samples and {_componentTotals.Count} component types to {directory}",
                new Color(0.5f, 0.9f, 0.55f));
            AddLocalLog(LogLevel.LOG, $"Profile exported: {framesPath}");
        }
        catch (Exception ex)
        {
            SetLabel(_frameCaptureStatus, $"Export failed: {ex.Message}", new Color(1f, 0.45f, 0.45f));
            AddLocalLog(LogLevel.ERROR, $"Profile export failed: {ex}");
        }
    }

    private string BuildFrameCsv()
    {
        var sb = new StringBuilder(_frameSamples.Count * 160);
        sb.AppendLine("sample,time_s,process_delta_ms,world_total_ms,sync_ms,pre_ms,scripts_ms,comp_ms,change_ms,"
            + "hooks_ms,end_ms,late_ms,render_cpu_ms,render_gpu_ms,frame_setup_cpu_ms,"
            + "engine_input_ms,engine_coroutines_ms,engine_fixed_ms,engine_assets_ms,"
            + "host_network_ms,host_engine_ms,host_tail_ms,godot_and_vsync_ms,"
            + "draws_visible,draws_shadow,draws_canvas,objects_visible,objects_shadow,"
            + "gpu_texture_bytes,gpu_buffer_bytes,gpu_total_bytes,"
            + "orphan_nodes,static_mem_bytes,physics_active,physics_pairs,physics_islands,"
            + "pipeline_compilations,driver_allocations,driver_total_bytes,"
            + "viewport_count,busiest_viewport,busiest_viewport_gpu_ms,top_hook,top_hook_ms,"
            + "runner_ms,ours_called_by_godot_ms,godot_before_ms,godot_physics_ms,godot_after_ms,godot_draw_present_ms,"
            + "godot_between_frames_ms,top_godot_side,top_godot_side_ms,"
            + "pipelines_canvas,pipelines_mesh,pipelines_surface,pipelines_draw,pipelines_specialization,"
            + "gpu_prepass_ms,gpu_shadows_opaque_ms,gpu_sky_ms,gpu_before_transparent_ms,gpu_transparent_ms,gpu_post_2d_ms,"
            + "other_worlds_ms");

        double start = _frameSamples[0].WallClockSeconds;
        for (int i = 0; i < _frameSamples.Count; i++)
        {
            var s = _frameSamples[i];
            HookCost? top = null;
            foreach (var hook in s.Hooks)
            {
                if (top == null || hook.Ms > top.Ms)
                    top = hook;
            }

            sb.Append(i.ToString(CultureInfo.InvariantCulture)).Append(',');
            sb.Append(F(s.WallClockSeconds - start)).Append(',');
            sb.Append(F(s.CpuFrameMs)).Append(',');
            sb.Append(F(s.WorldTotalMs)).Append(',');
            sb.Append(F(s.SyncMs)).Append(',');
            sb.Append(F(s.PreMs)).Append(',');
            sb.Append(F(s.ScriptsMs)).Append(',');
            sb.Append(F(s.CompMs)).Append(',');
            sb.Append(F(s.ChangeMs)).Append(',');
            sb.Append(F(s.HooksMs)).Append(',');
            sb.Append(F(s.EndMs)).Append(',');
            sb.Append(F(s.LateMs)).Append(',');
            sb.Append(F(s.RenderCpuMs)).Append(',');
            sb.Append(F(s.RenderGpuMs)).Append(',');
            sb.Append(F(s.FrameSetupCpuMs)).Append(',');
            sb.Append(F(s.EngineInputMs)).Append(',');
            sb.Append(F(s.EngineCoroutinesMs)).Append(',');
            sb.Append(F(s.EngineFixedMs)).Append(',');
            sb.Append(F(s.EngineAssetsMs)).Append(',');
            sb.Append(F(s.HostNetworkMs)).Append(',');
            sb.Append(F(s.HostEngineMs)).Append(',');
            sb.Append(F(s.HostTailMs)).Append(',');
            sb.Append(F(System.Math.Max(0.0, s.CpuFrameMs - (s.HostEngineMs + s.HostNetworkMs
                + s.HostTailMs + s.RenderCpuMs)))).Append(',');
            sb.Append(s.DrawsVisible).Append(',');
            sb.Append(s.DrawsShadow).Append(',');
            sb.Append(s.DrawsCanvas).Append(',');
            sb.Append(s.ObjectsVisible).Append(',');
            sb.Append(s.ObjectsShadow).Append(',');
            sb.Append(s.GpuTextureBytes).Append(',');
            sb.Append(s.GpuBufferBytes).Append(',');
            sb.Append(s.GpuTotalBytes).Append(',');
            sb.Append(s.OrphanNodes).Append(',');
            sb.Append(s.StaticMemBytes).Append(',');
            sb.Append(s.PhysicsActiveObjects).Append(',');
            sb.Append(s.PhysicsCollisionPairs).Append(',');
            sb.Append(s.PhysicsIslands).Append(',');
            sb.Append(s.PipelineTotal).Append(',');
            sb.Append(s.DriverAllocationCount).Append(',');
            sb.Append(s.DriverTotalMemBytes).Append(',');

            ViewportCost? busiest = null;
            foreach (var viewport in s.Viewports)
            {
                if (busiest == null || viewport.GpuMs > busiest.GpuMs)
                    busiest = viewport;
            }
            sb.Append(s.Viewports.Count).Append(',');
            sb.Append(Csv(busiest?.Name ?? "")).Append(',');
            sb.Append(F(busiest?.GpuMs ?? 0.0)).Append(',');
            sb.Append(Csv(top?.Name ?? "")).Append(',');
            sb.Append(F(top?.Ms ?? 0.0)).Append(',');

            HookCost? topSide = null;
            foreach (var entry in s.GodotSide)
            {
                if (topSide == null || entry.Ms > topSide.Ms)
                    topSide = entry;
            }
            // -1 stages stay -1 so a spreadsheet can tell an unsplit frame from a free one
            sb.Append(F(s.RunnerMs)).Append(',');
            sb.Append(F(s.OursGodotMs)).Append(',');
            sb.Append(F(s.GodotBeforeMs)).Append(',');
            sb.Append(F(s.GodotPhysicsMs)).Append(',');
            sb.Append(F(s.GodotAfterMs)).Append(',');
            sb.Append(F(s.GodotDrawMs)).Append(',');
            sb.Append(F(s.GodotBetweenMs)).Append(',');
            sb.Append(Csv(topSide?.Name ?? "")).Append(',');
            sb.Append(F(topSide?.Ms ?? 0.0)).Append(',');
            sb.Append(s.PipeCanvas).Append(',');
            sb.Append(s.PipeMesh).Append(',');
            sb.Append(s.PipeSurface).Append(',');
            sb.Append(s.PipeDraw).Append(',');
            sb.Append(s.PipeSpecialization);
            // -1 is a pass the game didnt see that sample, not a free one
            for (int pass = 0; pass < s.GpuPassMs.Length; pass++)
                sb.Append(',').Append(F(s.GpuPassMs[pass]));
            sb.Append(',').AppendLine(F(s.OtherWorldsMs));
        }
        return sb.ToString();
    }

    private string BuildHookCsv()
    {
        var totals = new Dictionary<string, HookCost>(StringComparer.Ordinal);
        var peak = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (var sample in _frameSamples)
        {
            foreach (var hook in sample.Hooks)
            {
                if (!totals.TryGetValue(hook.Name, out var acc))
                {
                    acc = new HookCost { Name = hook.Name };
                    totals[hook.Name] = acc;
                }
                acc.Ms += hook.Ms;
                acc.Count += hook.Count;

                peak.TryGetValue(hook.Name, out double worst);
                if (hook.Ms > worst)
                    peak[hook.Name] = hook.Ms;
            }
        }

        var ordered = new List<HookCost>(totals.Values);
        ordered.Sort((a, b) => b.Ms.CompareTo(a.Ms));

        var sb = new StringBuilder(ordered.Count * 80);
        sb.AppendLine("hook_type,total_ms,mean_ms_per_sample,peak_ms_in_one_sample,total_calls,samples_seen");
        int samples = System.Math.Max(1, _frameSamples.Count);
        foreach (var hook in ordered)
        {
            peak.TryGetValue(hook.Name, out double worst);
            sb.Append(Csv(hook.Name)).Append(',');
            sb.Append(F(hook.Ms)).Append(',');
            sb.Append(F(hook.Ms / samples)).Append(',');
            sb.Append(F(worst)).Append(',');
            sb.Append(hook.Count).Append(',');
            sb.AppendLine(samples.ToString(CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private void OpenExportFolder()
    {
        string directory = _lastExportDirectory.Length > 0
            ? _lastExportDirectory
            : ProjectSettings.GlobalizePath("user://profiles");
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            OS.ShellOpen(directory);
        }
        catch (Exception ex)
        {
            SetLabel(_frameCaptureStatus, $"Could not open {directory}: {ex.Message}",
                new Color(1f, 0.45f, 0.45f));
        }
    }

    private static string Ms(double value) => value.ToString("F2", CultureInfo.InvariantCulture) + " ms";

    private static string F(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static string Csv(string value)
    {
        if (value.IndexOf(',') < 0 && value.IndexOf('"') < 0 && value.IndexOf('\n') < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static double ParseD(string value)
        => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : 0.0;

    private static long ParseL(string value)
        => long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0L;
}
