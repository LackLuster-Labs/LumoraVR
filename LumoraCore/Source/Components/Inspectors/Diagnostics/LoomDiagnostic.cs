// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;
using L = Lumora.Core.Components.LoomDiagnosticLocale;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public sealed class LoomDiagnostic : Component, IInspectorActionHandler
{
    public const float PanelWidth = 800f;
    public const float PanelHeight = 1080f;

    // canvas units are slot units, scaled down like the inspector
    public const float PanelScale = InspectorUI.PanelScale;
    private const float RowHeight = 30f;
    private const float GroupRowHeight = 60f;
    private const float LabelWidth = 240f;
    private const float PollSeconds = 0.5f;
    private const double ProcessSeconds = 1.0;
    private const int MaxGroupRows = 80;

    // heavy = 0.5 ms every frame or a HeavyPeakMs peak in one frame. busy = 0.1 ms a frame
    public const double HeavyMs = 0.5;
    public const double HeavyPeakMs = 4.0;
    public const double BusyMs = 0.1;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private enum Tab { Overview, Groups, Memory, Benchmark, SelfTest }

    public readonly Sync<int> SelectedPage = new();
    public readonly SyncRef<ScriptGraphNode> SelectedNode = new();

    private enum CostBand { Stopped, Idle, Light, Busy, Heavy }

    private readonly record struct Live(Text Text, Func<string> Value, Func<color>? Tint);

    private readonly record struct ScriptView(ScriptNodeGroup Group, ScriptGroupRuntime? Runtime, bool Running,
        double Ms, double CompileMs, string Status, CostBand Band);

    private readonly List<Live> _live = new();
    private readonly Dictionary<Tab, Button> _tabButtons = new();
    private readonly List<ScriptNodeGroup> _groups = new();
    private readonly List<ScriptNodeGroup> _listed = new();
    private readonly StringBuilder _text = new(512);
    private Tab _tab;
    private Slot? _view;
    private Slot? _body;
    private ScriptNodeGroup? _selected;
    private float _poll;
    private LocaleText _notice;

    // self-test runs one step a frame, then compiles every script here one a frame
    private readonly List<ScriptSelfTestResult> _results = new();
    private int _step = -1;
    private readonly Queue<ScriptNodeGroup> _compileQueue = new();
    private readonly List<(string Name, bool Ok, double Ms, LocaleText Detail)> _compiled = new();
    private int _compileTotal;
    private string _lastRun = string.Empty;

    // benchmark runs one case a frame on its own local stage, removed after the last case
    private ScriptBenchmark? _bench;
    private int _benchStep = -1;
    private readonly List<ScriptBenchmarkResult> _benchResults = new();
    private string _benchRun = string.Empty;

    // process sampled once a second, world update time averaged between polls
    private System.Diagnostics.Process? _process;
    private bool _processUnavailable;
    private long _sampleTicks;
    private long _nextDetailTicks;
    private TimeSpan _lastCpu;
    private long _lastAllocated;
    private double _cpuPercent;
    private double _allocatedPerSecond;
    private long _workingSet;
    private long _privateBytes;
    private int _threads;
    private DateTime _processStart;
    private readonly int[] _gcAtOpen = new int[3];
    private ulong _profileIndex = ulong.MaxValue;
    private double _worldMsSum;
    private double _scriptMsSum;
    private int _profileFrames;
    private double _worldMs;
    private double _scriptMs;

    public static LoomDiagnostic? Spawn(World world)
    {
        if (world?.RootSlot == null)
            return null;
        var existing = Find(world);
        if (existing != null)
        {
            if (existing.Slot.ActiveUserRoot == null || existing.Slot.IsUnderLocalUser)
                PlaceInFront(existing.Slot, world);
            return existing;
        }

        var panelSlot = world.AddSpawnSlot(world.RootSlot, "Loom Diagnostic");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panelSlot, world, PanelScale);
        return panelSlot.AttachComponent<LoomDiagnostic>();
    }

    public static LoomDiagnostic? Find(World world)
    {
        var panel = world?.RootSlot?.GetComponentInChildren<LoomDiagnostic>();
        return panel is { IsDestroyed: false } ? panel : null;
    }

    public static void Toggle(World world)
    {
        if (Find(world) is { } open)
            open.Slot.Destroy();
        else
            Spawn(world);
    }

    // an open one comes back in front and keeps the size it was given
    private static void PlaceInFront(Slot panelSlot, World world)
    {
        if (InspectorSpawnPose.TryInFront(world, InspectorSpawnPose.PanelDistance, out var position, out var rotation, panelSlot))
        {
            panelSlot.GlobalPosition = position;
            panelSlot.GlobalRotation = rotation;
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SelectedPage.MarkUiState();
        SelectedNode.MarkUiState();
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var theme = Slot.GetOrAttachComponent<UITheme>();
        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(L.Title);
        shell.Size.Value = new float2(PanelWidth, PanelHeight);
        theme.ApplyTo(shell);
        // build the shared shell before peers rebuild their own diagnostic controls
        _ = shell.ContentSlot;
    }

    public override void OnStart()
    {
        base.OnStart();
        EnsureView();
    }

    private void EnsureView()
    {
        if (_view is { IsDestroyed: false }) return;
        if (Slot.GetComponent<PanelShell>()?.ContentSlot is not { } content) return;
        for (int generation = 0; generation < _gcAtOpen.Length; generation++)
            _gcAtOpen[generation] = GC.CollectionCount(generation);
        SampleProcess();
        _view = content.AddLocalSlot("Loom View");
        InspectorUI.FillParent(_view.AttachComponent<RectTransform>());
        BuildLayout(new UIBuilder(_view));
    }

    public override void OnDestroy()
    {
        _bench?.Dispose();
        _bench = null;
        _process?.Dispose();
        _process = null;
        base.OnDestroy();
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);

        var column = page.AttachComponent<VerticalLayout>();
        column.Spacing.Value = 6f;
        column.PaddingLeft.Value = 6f;
        column.PaddingRight.Value = 6f;
        column.PaddingTop.Value = 6f;
        column.PaddingBottom.Value = 6f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        InspectorUI.FixedRow(page, "Tabs", 36f, out var tabs, Slot);
        _tabButtons.Clear();
        AddTab(tabs, Tab.Overview, L.TabOverview);
        AddTab(tabs, Tab.Groups, L.TabGroups);
        AddTab(tabs, Tab.Memory, L.TabMemory);
        AddTab(tabs, Tab.Benchmark, L.TabBenchmark);
        AddTab(tabs, Tab.SelfTest, L.TabSelfTest);

        var group = page.AddSlot("Body");
        group.AttachComponent<RectTransform>();
        var hostElement = group.AttachComponent<LayoutElement>();
        hostElement.FlexibleHeight.Value = 1f;
        hostElement.MinHeight.Value = 300f;

        var scrollUi = new UIBuilder(group);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 2f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _body = content.Slot;

        _selected = SelectedNode.Target?.Group;
        ShowTab(Enum.IsDefined(typeof(Tab), SelectedPage.Value) ? (Tab)SelectedPage.Value : Tab.Overview);
    }

    private void AddTab(UIBuilder ui, Tab tab, in LocaleText label)
    {
        _tabButtons[tab] = InspectorLook.Button(ui, this, "tab:" + tab, in label, 0f, null, InspectorLook.Tone.Sunk, WindowLook.ButtonSize);
    }

    private void ShowTab(Tab tab)
    {
        SelectedPage.Value = (int)tab;
        _tab = tab;
        _notice = LocaleText.Empty;
        if (tab == Tab.Memory)
            ReadProcessDetail();
        foreach (var (key, button) in _tabButtons)
        {
            if (button.IsDestroyed)
                continue;
            if (key == tab)
                WindowLook.Paint(button, InspectorLook.Tone.Accent);
            else
                WindowLook.Paint(button, InspectorUI.RowColor, color.Transparent, InspectorLook.Soft, DashTheme.SurfaceHover,
                    DashTheme.SurfacePressed, InspectorLook.Soft);
        }
        Rebuild();
    }

    private void Rebuild()
    {
        var body = _body;
        if (body == null || body.IsDestroyed)
            return;
        body.DestroyChildren();
        _live.Clear();
        Scan();
        switch (_tab)
        {
            case Tab.Overview:
                BuildOverview();
                break;
            case Tab.Groups:
                BuildGroups();
                break;
            case Tab.Memory:
                BuildMemory();
                break;
            case Tab.Benchmark:
                BuildBenchmark();
                break;
            case Tab.SelfTest:
                BuildSelfTest();
                break;
        }
        RefreshLive();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        EnsureView();
        var world = World;
        if (world == null || Slot == null || !Slot.IsActive)
            return;

        var page = Enum.IsDefined(typeof(Tab), SelectedPage.Value) ? (Tab)SelectedPage.Value : Tab.Overview;
        // a group disappears when it merges into another, the picked node survives so follow its current group
        var picked = SelectedNode.Target?.Group;
        if (_tab != page || !ReferenceEquals(_selected, picked))
        {
            _selected = picked;
            ShowTab(page);
        }

        var profile = world.LastFrameProfile;
        if (profile.UpdateIndex != _profileIndex)
        {
            _profileIndex = profile.UpdateIndex;
            _worldMsSum += profile.TotalMs;
            _scriptMsSum += profile.ScriptsMs;
            _profileFrames++;
        }

        StepSelfTest();
        StepBenchmark();

        _poll -= world.Time.Delta;
        if (_poll > 0f)
            return;
        _poll = PollSeconds;

        if (_profileFrames > 0)
        {
            _worldMs = _worldMsSum / _profileFrames;
            _scriptMs = _scriptMsSum / _profileFrames;
            _worldMsSum = 0;
            _scriptMsSum = 0;
            _profileFrames = 0;
        }
        SampleProcess();
        Scan();

        if (NeedsRebuild())
        {
            Rebuild();
            return;
        }
        RefreshLive();
    }

    private void RefreshLive()
    {
        foreach (var live in _live)
        {
            if (live.Text.IsDestroyed)
                continue;
            string value;
            color? tint = null;
            try
            {
                value = live.Value();
                tint = live.Tint?.Invoke();
            }
            catch (Exception ex)
            {
                value = "(" + ex.GetType().Name + ")";
            }
            if (live.Text.Content.Value != value)
                live.Text.Content.Value = value;
            if (tint is { } changed && live.Text.Color.Value != changed)
                live.Text.Color.Value = changed;
        }
    }

    private void Scan()
    {
        var world = World;
        _groups.Clear();
        if (world?.ScriptsIfAny is not { } scripts)
            return;
        _groups.AddRange(scripts.Groups.All);
    }

    private bool NeedsRebuild()
    {
        if (_tab == Tab.Groups)
        {
            if (_selected != null && _selected.IsDestroyed)
            {
                _selected = null;
                return true;
            }
            int shown = System.Math.Min(_groups.Count, MaxGroupRows);
            if (_listed.Count != shown)
                return true;
            foreach (var group in _listed)
            {
                if (group.IsDestroyed || !_groups.Contains(group))
                    return true;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ rows

    private void Section(in LocaleText title) => WindowLook.Section(_body!, in title, Slot);

    private void Info(in LocaleText label, Func<string> value, Func<color>? tint = null)
    {
        InspectorUI.FixedRow(_body!, LocaleManager.ResolveEnglish(in label), RowHeight, out var ui, Slot);
        ui.PushStyle().MinWidth(LabelWidth).PreferredWidth(LabelWidth).FlexibleWidth(0f);
        Align(ui.Text(in label, InspectorUI.FontSize - 1f, InspectorUI.MutedColor));
        ui.PopStyle();
        ui.PushStyle().MinWidth(0f).PreferredWidth(0f).FlexibleWidth(1f);
        var text = ui.Text(string.Empty, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        Fit(text);
        ui.PopStyle();
        _live.Add(new Live(text, value, tint));
    }

    private void Line(Func<string> value, Func<color>? tint = null)
    {
        InspectorUI.FixedRow(_body!, "Line", RowHeight, out var ui, Slot);
        ui.PushStyle().FlexibleWidth(1f);
        var text = ui.Text(string.Empty, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        Fit(text);
        ui.PopStyle();
        _live.Add(new Live(text, value, tint));
    }

    private void Note(in LocaleText value, color tint)
    {
        InspectorUI.FixedRow(_body!, "Note", RowHeight, out var ui, Slot);
        ui.PushStyle().FlexibleWidth(1f);
        Fit(ui.Text(in value, InspectorUI.FontSize - 2f, tint));
        ui.PopStyle();
    }

    private void Buttons(params (LocaleText Label, string Action)[] buttons)
    {
        InspectorUI.FixedRow(_body!, "Actions", RowHeight + 2f, out var ui, Slot);
        foreach (var (label, action) in buttons)
            InspectorLook.Centred(ui, this, action, in label, ActionIcon(action), InspectorLook.Tone.Plain, WindowLook.ButtonSize, bold: false);
    }

    private static string? ActionIcon(string action) => action switch
    {
        "sort" => "filter",
        "jump" => "location",
        "recompile-one" or "recompile" => "refresh",
        "back" => "close",
        "bench" or "test" => "media-play",
        "copy" => "copy",
        _ => null,
    };

    private static void Align(Text text)
    {
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
    }

    // long values shrink to fit, never run past the panel edge
    private static void Fit(Text text)
    {
        Align(text);
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeFloor.Value = 11f;
    }

    // ------------------------------------------------------------------ overview

    private void BuildOverview()
    {
        Section(L.SectionGlance);
        Info(L.NodeTime, () =>
        {
            var phase = Phase;
            if (phase == null || !phase.HasWindow)
                return L.NodeTimeNone.Resolve();
            return L.NodeTimeValue(Ms(phase.AverageMs), Ms(phase.PeakMs)).Resolve();
        }, () => Phase is { HasWindow: true } phase
            ? phase.PeakMs >= ScriptScheduler.WarnFrameMs ? DashTheme.Negative : phase.AverageMs >= 1.0 ? DashTheme.Warning : InspectorUI.TextColor
            : InspectorUI.MutedColor);
        Info(L.Share, () => _worldMs <= 0
            ? L.Measuring.Resolve()
            : L.ShareValue(_scriptMs / _worldMs * 100.0, Ms(_worldMs)).Resolve());
        Info(L.FrameRate, () =>
        {
            float fps = World?.Time.FramesPerSecond ?? 0f;
            return fps > 0f ? L.FrameRateValue(fps, 1000f / fps).Resolve() : "-";
        });
        Info(L.Groups, GroupCounts);
        Info(L.Heaviest, () =>
        {
            ScriptView? heaviest = null;
            foreach (var group in _groups)
            {
                var view = View(group);
                if (view.Running && (heaviest == null || view.Ms > heaviest.Value.Ms))
                    heaviest = view;
            }
            if (heaviest is not { } top || top.Ms <= 0)
                return L.HeaviestNone.Resolve();
            return L.HeaviestValue(NameOf(top.Group), Ms(top.Ms), BandName(top.Band).ToLowerInvariant()).Resolve();
        }, () =>
        {
            double most = 0;
            foreach (var group in _groups)
                most = System.Math.Max(most, View(group).Ms);
            return most >= HeavyMs ? DashTheme.Negative : most >= BusyMs ? DashTheme.Warning : InspectorUI.TextColor;
        });
        Info(L.Calls, () => Phase is { HasWindow: true } phase
            ? L.CallsValue(Rate(phase.CallsPerSecond), Rate(phase.FuelPerSecond)).Resolve()
            : "-");
        Info(L.Warnings, () => WarningTotal() is var total && total == 0
            ? L.WarningsNone.Resolve()
            : L.WarningsValue(total).Resolve(),
            () => WarningTotal() > 0 ? DashTheme.Warning : InspectorUI.TextColor);
        Info(L.GroupMemory, () => L.GroupMemoryValue(Bytes(ScriptMemory(out int count, out _)), count).Resolve());
        Info(L.ProcessMemory, () => _workingSet <= 0
            ? L.ProcessHeap(Bytes(GC.GetTotalMemory(false))).Resolve()
            : L.ProcessValue(Bytes(_workingSet), Bytes(GC.GetTotalMemory(false))).Resolve());

        Section(L.SectionNodes);
        Info(L.Here, () =>
        {
            var groups = World?.ScriptsIfAny?.Groups;
            if (groups == null)
                return L.HereNone.Resolve();
            int cards = 0;
            foreach (var group in _groups)
                cards += group.NodeList.Count;
            return L.HereValue(groups.NodeCount, _groups.Count, cards).Resolve();
        });
        Info(L.Grouped, () =>
        {
            var groups = World?.ScriptsIfAny?.Groups;
            return groups == null || groups.Regroups == 0
                ? L.GroupedNotYet.Resolve()
                : L.GroupedValue(groups.Regroups, Ms(groups.LastRegroupMs)).Resolve();
        });

        Section(L.SectionEngine);
        var options = ScriptInstanceOptions.Default;
        Info(L.RunsOn, () => L.RunsOnValue(World?.IsAuthority == true ? "host" : "guest").Resolve());
        Info(L.Engine, () => L.EngineValue.Resolve());
        Info(L.Fuel, () => L.FuelValue.Resolve());
        Info(L.Memory, () => L.MemoryValue.Resolve());
        Info(L.Stops, () => L.StopsValue(options.MaxCallMilliseconds / 1000.0, options.MaxCallDepth, ScriptJson.MaxDepth).Resolve());
        Info(L.Nodes, () =>
        {
            var registry = ScriptEnvironment.Registry;
            return registry.Problems.Count == 0
                ? L.NodesAvailable(registry.Definitions.Count).Resolve()
                : L.NodesLeftOut(registry.Definitions.Count, registry.Problems.Count).Resolve();
        }, () => ScriptEnvironment.Registry.Problems.Count == 0 ? InspectorUI.TextColor : DashTheme.Negative);
        Info(L.WarnsAt, () => L.WarnsAtValue(ScriptScheduler.WarnCallMs, ScriptScheduler.WarnFrameMs, ScriptContextBase.WarnHandles,
            ScriptContextBase.WarnTextBytes >> 20, ScriptCollectionBudget.WarnBytes >> 20, options.WarnDelays, options.WarnAwaits,
            ScriptGroupRuntime.WarnQueue).Resolve());
        Info(L.WorldAt, () => L.WorldAtValue(ScriptContext.WarnRaysPerFrame, ScriptContext.WarnMadePerSecond).Resolve());

        Section(L.SectionCompiling);
        Info(L.Cache, () =>
        {
            var stats = ScriptEnvironment.CompileStats;
            return L.CacheValue(stats.Cached, stats.CacheHits).Resolve();
        });
        Info(L.CompilesHere, () =>
        {
            var stats = ScriptEnvironment.CompileStats;
            return stats.Compiles == 0
                ? L.NoneYet.Resolve()
                : L.CompilesValue(stats.Compiles, Ms(stats.TotalMs), Ms(stats.TotalMs / stats.Compiles)).Resolve();
        });
        Info(L.Slowest, () => L.Milliseconds(Ms(ScriptEnvironment.CompileStats.SlowestMs)).Resolve());
        Info(L.OnWorkers, () =>
        {
            int running = ScriptEnvironment.Compiling;
            int waiting = World?.ScriptsIfAny?.CompilesWaiting ?? 0;
            return running == 0 && waiting == 0
                ? L.OnWorkersNone.Resolve()
                : L.OnWorkersValue(running, waiting).Resolve();
        });
        Info(L.Last, () =>
        {
            var last = ScriptEnvironment.CompileStats.Last;
            if (last.Hash == null)
                return "-";
            return last.Success
                ? L.LastValue(Ms(last.Milliseconds), last.Nodes, Bytes(last.ModuleBytes)).Resolve()
                : L.LastFailed(Ms(last.Milliseconds), last.Nodes, Bytes(last.ModuleBytes)).Resolve();
        });
        Info(L.Registry, () => L.RegistryValue(Ms(ScriptEnvironment.CompileStats.RegistryScanMs)).Resolve());
    }

    private ScriptPhaseStats? Phase => World?.ScriptsIfAny?.Phase;

    private string GroupCounts()
    {
        int running = 0, stopped = 0;
        foreach (var group in _groups)
        {
            if (View(group).Running)
                running++;
            else
                stopped++;
        }
        return stopped > 0
            ? L.GroupCountStopped(_groups.Count, running, stopped).Resolve()
            : L.GroupCount(_groups.Count, running).Resolve();
    }

    // ------------------------------------------------------------------ scripts

    private void BuildGroups()
    {
        _listed.Clear();
        var views = new List<ScriptView>(_groups.Count);
        foreach (var group in _groups)
            views.Add(View(group));
        // running first, heaviest first, then the rest by name
        static int Rank(in ScriptView view) => view.Running ? 0 : 1;
        views.Sort((a, b) =>
        {
            int rank = Rank(a).CompareTo(Rank(b));
            if (rank != 0)
                return rank;
            int cost = b.Ms.CompareTo(a.Ms);
            return cost != 0 ? cost : string.Compare(NameOf(a.Group), NameOf(b.Group), StringComparison.OrdinalIgnoreCase);
        });

        if (_selected is { IsDestroyed: false } selected)
            BuildSelected(selected);

        Section(L.SectionGroups);
        Line(GroupCounts);
        Note(L.HeavyNote(Ms(HeavyMs), Ms(HeavyPeakMs)), InspectorUI.MutedColor);
        Buttons((L.SortByCost, "sort"));
        if (views.Count == 0)
        {
            Note(L.NoNodes, InspectorUI.MutedColor);
            return;
        }

        for (int i = 0; i < views.Count && i < MaxGroupRows; i++)
        {
            var group = views[i].Group;
            _listed.Add(group);
            InspectorUI.FixedRow(_body!, "Group", GroupRowHeight, out var ui, Slot);
            var button = InspectorLook.Button(ui, this, "sel:" + i.ToString(Inv), LocaleText.Empty, 0f, null, InspectorLook.Tone.Sunk);
            if (button.Slot.GetComponentInChildren<Text>() is not { } text)
                continue;
            text.RichText.Value = true;
            text.Size.Value = InspectorUI.FontSize - 2f;
            Fit(text);
            if (text.RectTransform is { } rect)
            {
                rect.OffsetMin.Value = new float2(10f, 3f);
                rect.OffsetMax.Value = new float2(-10f, -3f);
            }
            _live.Add(new Live(text, () => ScriptRowText(group), null));
        }
        if (views.Count > MaxGroupRows)
            Note(L.More(views.Count - MaxGroupRows), InspectorUI.MutedColor);
    }

    private string ScriptRowText(ScriptNodeGroup group)
    {
        if (group.IsDestroyed)
            return L.Gone.Resolve();
        var view = View(group);
        var sb = _text.Clear();
        sb.Append("<b>").Append(Plain(Clip(NameOf(group), 36))).Append("</b>    ");
        sb.Append("<color=").Append(Hex(BandColor(view.Band))).Append('>').Append(BandName(view.Band)).Append("</color>");
        if (view.Running)
        {
            sb.Append("    ").Append(L.RowMs(Ms(view.Ms)).Resolve());
        }
        sb.Append('\n').Append("<color=").Append(Hex(InspectorUI.MutedColor)).Append('>');
        sb.Append(L.RowNodes(group.Members.Count).Resolve()).Append("  ·  ");
        sb.Append(Plain(Clip(view.Status, 40)));
        if (view.Runtime is { } runtime)
        {
            var stats = runtime.Stats;
            sb.Append("  ·  ").Append(L.RowStats(Ms(stats.PeakFrameMs), Rate(stats.CallsPerSecond), Bytes(runtime.MemoryHeld),
                Ms(stats.CompileMs)).Resolve());
        }
        sb.Append("</color>");
        return sb.ToString();
    }

    private void BuildSelected(ScriptNodeGroup group)
    {
        Section(L.Selected(Clip(NameOf(group), 48)));
        Info(L.Nodes, () =>
        {
            if (group.IsDestroyed)
                return L.Gone.Resolve();
            int cards = group.NodeList.Count;
            return cards == 0
                ? L.SelectedPacked(group.Members.Count).Resolve()
                : L.SelectedCards(group.Members.Count, cards).Resolve();
        });
        Info(L.Object, () => group.IsDestroyed ? L.Gone.Resolve() : Clip(group.Slot.ParentHierarchyToString(), 60));
        Info(L.Status, () => Clip(View(group).Status, 64), () => View(group).Running ? InspectorUI.TextColor : DashTheme.Warning);
        Info(L.Cost, () =>
        {
            var view = View(group);
            if (view.Runtime is { Stats: var stats })
                return stats.HasWindow
                    ? L.CostValue(Ms(stats.MsPerFrame), Ms(stats.PeakFrameMs), Ms(stats.PeakCallMs)).Resolve()
                    : L.Measuring.Resolve();
            return L.NotMeasured.Resolve();
        }, () => BandColor(View(group).Band));
        Info(L.Calls, () => Stats(group) is { } stats
            ? L.CallsSince(Rate(stats.CallsPerSecond), stats.Calls).Resolve()
            : "-");
        Info(L.Fuel, () => Stats(group) is { } stats
            ? L.FuelMost(Rate(stats.FuelPerSecond), stats.PeakCallFuel).Resolve()
            : "-");
        Info(L.Faults, () => Runtime(group) is { } runtime ? Faults(runtime.Stats) : "-",
            () => Runtime(group) is { } runtime && (runtime.Stats.Traps + runtime.Stats.OutOfFuel + runtime.Stats.OutOfTime) > 0 ? DashTheme.Warning : InspectorUI.TextColor);
        Info(L.Warnings, () => Runtime(group) is { Runner.Context: var context }
            ? context.Warnings == 0 ? L.None.Resolve() : L.CountLast(context.Warnings, Clip(context.LastWarning ?? "-", 56)).Resolve()
            : "-", () => Runtime(group) is { Runner.Context.Warnings: > 0 } ? DashTheme.Warning : InspectorUI.TextColor);
        Info(L.Events, () => Runtime(group) is { } runtime ? L.EventsWaiting(runtime.QueuedEvents).Resolve() : "-");
        Info(L.Memory, () => Runtime(group) is { } runtime
            ? L.MemoryHeld(Bytes(runtime.MemoryHeld), runtime.Runner.Context.HandleCount).Resolve()
            : "-");
        Info(L.Compile, () =>
        {
            var view = View(group);
            if (view.Runtime is { Stats: var stats })
                return stats.CompileCached
                    ? L.CompileCached(Ms(stats.CompileMs), Ms(stats.LoadMs)).Resolve()
                    : L.CompileLoaded(Ms(stats.CompileMs), Ms(stats.LoadMs)).Resolve();
            return "-";
        });
        Info(L.RunsAs, () => Runtime(group)?.Runner.Compiled is not { } compiled ? "-"
            : compiled.IsNative ? L.RunsNative.Resolve()
            : compiled.NativeRefusal is { } why ? L.RunsRefused(why).Resolve()
            : Lumora.Wasm.WasmStore.NativeCode ? L.RunsComing.Resolve() : L.RunsInterpreter.Resolve());
        Info(L.Compiled, () => Runtime(group) is { } runtime
            ? L.CompiledValue(runtime.Stats.Nodes, Bytes(runtime.Stats.ModuleBytes), runtime.Runner.Compiled.Events.Count,
                runtime.Runner.Compiled.Timers.Count, runtime.Runner.Compiled.Variables.Count).Resolve()
            : "-");
        Info(L.RefusedWrites, () =>
        {
            var runtime = Runtime(group);
            if (runtime == null)
                return "-";
            var context = runtime.Runner.Context;
            return context.RefusalCount == 0 ? L.None.Resolve() : L.CountLast(context.RefusalCount, Clip(context.LastRefusal ?? "", 48)).Resolve();
        }, () => Runtime(group)?.Runner.Context.RefusalCount > 0 ? DashTheme.Warning : InspectorUI.TextColor);
        Info(L.RunningFor, () => Runtime(group) is { } runtime && World is { } world
            ? Duration(TimeSpan.FromSeconds(System.Math.Max(0, world.Time.TotalTime - runtime.Stats.StartedAt)))
            : "-");
        Buttons((L.JumpTo, "jump"), (L.RecompileOne, "recompile-one"), (L.Close, "back"));
        Line(() => _notice.Resolve(), () => InspectorUI.CyanColor);
    }

    // a list of counts not a sentence so each piece is its own table line
    private static string Faults(ScriptRuntimeStats stats)
    {
        var text = L.Traps(stats.Traps).Resolve();
        if (stats.OutOfTime > 0)
            text += ", " + L.OutOfTime(stats.OutOfTime, ScriptInstanceOptions.Default.MaxCallMilliseconds / 1000.0).Resolve();
        if (stats.OutOfFuel > 0)
            text += ", " + L.OutOfFuel(stats.OutOfFuel).Resolve();
        return text;
    }

    // ------------------------------------------------------------------ memory

    private void BuildMemory()
    {
        Section(L.SectionMachine);
        Info(L.WorkingSet, () => _workingSet <= 0 ? L.NotAvailable.Resolve() : Bytes(_workingSet));
        Info(L.PrivateMemory, () => _processUnavailable || _privateBytes <= 0 ? L.NotAvailable.Resolve() : Bytes(_privateBytes));
        Info(L.ManagedHeap, () =>
        {
            var info = GC.GetGCMemoryInfo();
            return L.ManagedHeapValue(Bytes(GC.GetTotalMemory(false)), Bytes(info.HeapSizeBytes), Bytes(info.FragmentedBytes)).Resolve();
        });
        Info(L.Allocating, () => L.PerSecond(Bytes((long)_allocatedPerSecond)).Resolve(), () => _allocatedPerSecond >= 64 << 20 ? DashTheme.Warning : InspectorUI.TextColor);
        Info(L.Collections, () =>
        {
            int g0 = GC.CollectionCount(0) - _gcAtOpen[0];
            int g1 = GC.CollectionCount(1) - _gcAtOpen[1];
            int g2 = GC.CollectionCount(2) - _gcAtOpen[2];
            return L.CollectionsValue(g0, g1, g2).Resolve();
        });
        Info(L.GcPauses, () => L.GcPausesValue(GC.GetGCMemoryInfo().PauseTimePercentage).Resolve());
        Info(L.Cpu, () => _processUnavailable ? L.NotAvailable.Resolve() : L.CpuValue(_cpuPercent, Environment.ProcessorCount).Resolve());
        Info(L.Threads, () => _processUnavailable ? "-" : _threads.ToString(Inv));
        Info(L.UpFor, () => _processUnavailable ? "-" : Duration(DateTime.Now - _processStart));
        Info(L.Runtime, () => L.RuntimeValue(RuntimeInformation.FrameworkDescription, GCSettings.IsServerGC ? "server" : "workstation",
            GCSettings.LatencyMode.ToString()).Resolve());
        Info(L.System, () => $"{RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}");

        Section(L.SectionMachineGroups);
        Info(L.WorkingMemory, () =>
        {
            long total = ScriptMemory(out int count, out var largest);
            return count == 0
                ? L.WorkingMemoryNone.Resolve()
                : L.WorkingMemoryValue(Bytes(total), count, NameOf(largest!.Group), Bytes(largest.MemoryHeld)).Resolve();
        });
        Info(L.Handles, () =>
        {
            int total = 0, most = 0;
            foreach (var runtime in Runtimes())
            {
                int held = runtime.Runner.Context.HandleCount;
                total += held;
                most = System.Math.Max(most, held);
            }
            return L.HandlesValue(total, most).Resolve();
        });
        Info(L.Modules, () =>
        {
            long bytes = 0;
            foreach (var runtime in Runtimes())
                bytes += runtime.Stats.ModuleBytes;
            return L.ModulesValue(Bytes(bytes), ScriptEnvironment.CompileStats.Cached).Resolve();
        });

    }

    // ------------------------------------------------------------------ benchmark

    private void BuildBenchmark()
    {
        Buttons((L.RunBenchmark, "bench"));
        Line(BenchStatus, () => _benchResults.Exists(r => !r.Ok) ? DashTheme.Negative : InspectorUI.TextColor);
        Note(L.BenchNote, InspectorUI.MutedColor);
        string? group = null;
        var cases = ScriptBenchmark.Cases;
        for (int i = 0; i < cases.Count; i++)
        {
            if (cases[i].Group != group)
            {
                group = cases[i].Group;
                Section(group);
            }
            int index = i;
            var label = cases[i].Per switch
            {
                ScriptBenchmark.Per.Child => L.BenchPerChild(cases[i].Name),
                ScriptBenchmark.Per.Person => L.BenchPerPerson(cases[i].Name),
                _ => LocaleText.Plain(cases[i].Name),
            };
            Info(label, () => BenchText(index), () => BenchTint(index));
        }
    }

    private string BenchText(int index)
    {
        if (index < _benchResults.Count)
        {
            var result = _benchResults[index];
            return result.Ok
                ? L.BenchResult(Us(result.MicrosecondsPerOp), Rate(result.OpsPerSecond), result.FuelPerOp.ToString("0", Inv), result.Detail).Resolve()
                : L.BenchFails(result.Detail).Resolve();
        }
        return (_benchStep == index ? L.Running : _benchStep >= 0 ? L.Waiting : L.NotRun).Resolve();
    }

    private color BenchTint(int index)
    {
        if (index >= _benchResults.Count)
            return InspectorUI.MutedColor;
        return _benchResults[index].Ok ? InspectorUI.TextColor : DashTheme.Negative;
    }

    private string BenchStatus()
    {
        var cases = ScriptBenchmark.Cases;
        if (_benchStep >= 0)
            return L.BenchRunning(_benchStep + 1, cases.Count).Resolve();
        if (_benchResults.Count == 0)
            return L.BenchNotRun.Resolve();
        int ok = _benchResults.FindAll(r => r.Ok).Count;
        double ms = 0;
        foreach (var result in _benchResults)
            ms += result.Milliseconds;
        return L.BenchLast(_benchRun, ok, _benchResults.Count, Ms(ms), PeopleHere()).Resolve();
    }

    private int PeopleHere()
    {
        int count = 0;
        var world = World;
        if (world == null)
            return 0;
        foreach (var user in world.GetAllUsers())
        {
            if (!user.IsDestroyed)
                count++;
        }
        return count;
    }

    private void StartBenchmark()
    {
        var world = World;
        if (_benchStep >= 0 || world == null)
            return;
        _benchResults.Clear();
        _bench?.Dispose();
        _bench = new ScriptBenchmark(world);
        _benchStep = 0;
    }

    private void StepBenchmark()
    {
        if (_benchStep < 0 || _bench == null)
            return;
        var cases = ScriptBenchmark.Cases;
        if (_benchStep < cases.Count)
        {
            var bench = cases[_benchStep];
            ScriptBenchmarkResult result;
            try
            {
                result = _bench.Run(bench);
            }
            catch (Exception ex)
            {
                result = new ScriptBenchmarkResult(bench.Group, bench.Name, false, 0, 0, 0, ex.GetType().Name + ": " + ex.Message);
            }
            _benchResults.Add(result);
            _benchStep++;
        }
        if (_benchStep >= cases.Count)
        {
            _benchStep = -1;
            _bench.Dispose();
            _bench = null;
            _benchRun = DateTime.Now.ToString("HH:mm:ss", Inv);
        }
    }

    private static string Us(double microseconds) => microseconds switch
    {
        < 1 => microseconds.ToString("0.000", Inv),
        < 10 => microseconds.ToString("0.00", Inv),
        _ => microseconds.ToString("0.0", Inv),
    };

    // ------------------------------------------------------------------ self-test

    private void BuildSelfTest()
    {
        Buttons((L.RunSelfTest, "test"), (L.RecompileAll, "recompile"), (L.CopyReport, "copy"));
        Line(TestStatus, () => _results.Exists(r => !r.Passed) || _compiled.Exists(c => !c.Ok) ? DashTheme.Negative : InspectorUI.TextColor);
        Line(() => _notice.Resolve(), () => InspectorUI.CyanColor);

        Section(L.SectionEngineTest);
        var steps = ScriptSelfTest.Steps;
        for (int i = 0; i < steps.Count; i++)
        {
            int index = i;
            Info(steps[i].Name, () => index < _results.Count
                    ? (_results[index].Passed ? L.Pass(_results[index].Detail) : L.Fail(_results[index].Detail)).Resolve()
                    : (_step == index ? L.Running : _step >= 0 ? L.Waiting : L.NotRun).Resolve(),
                () => index < _results.Count ? (_results[index].Passed ? DashTheme.Positive : DashTheme.Negative) : InspectorUI.MutedColor);
        }

        Section(L.SectionCompiledHere);
        Line(CompileSummary);
        for (int i = 0; i < _compileTotal; i++)
        {
            int index = i;
            Line(() => index < _compiled.Count
                    ? (_compiled[index].Ok
                        ? L.CompiledOk(_compiled[index].Name, _compiled[index].Detail.Resolve())
                        : L.CompiledFails(_compiled[index].Name, _compiled[index].Detail.Resolve())).Resolve()
                    : L.Waiting.Resolve(),
                () => index < _compiled.Count ? (_compiled[index].Ok ? InspectorUI.TextColor : DashTheme.Negative) : InspectorUI.MutedColor);
        }
    }

    private string TestStatus()
    {
        var steps = ScriptSelfTest.Steps;
        if (_step >= 0)
            return L.TestRunning(_step + 1, steps.Count).Resolve();
        if (_compileQueue.Count > 0)
            return L.TestCompiling(_compiled.Count, _compileTotal).Resolve();
        if (_results.Count == 0 && _compiled.Count == 0)
            return L.TestNotRun.Resolve();
        int passed = _results.FindAll(r => r.Passed).Count;
        int failed = _results.Count - passed;
        double ms = 0;
        foreach (var result in _results)
            ms += result.Milliseconds;
        return _results.Count == 0
            ? L.TestCompiledAt(_lastRun).Resolve()
            : L.TestLast(_lastRun, passed, failed, Ms(ms)).Resolve();
    }

    private string CompileSummary()
    {
        if (_compileTotal == 0)
            return L.SummaryNotRun.Resolve();
        int ok = 0;
        double total = 0, slowest = 0;
        string slowestName = "";
        foreach (var (name, success, ms, _) in _compiled)
        {
            if (success)
                ok++;
            total += ms;
            if (ms > slowest)
            {
                slowest = ms;
                slowestName = name;
            }
        }
        return _compiled.Count == 0
            ? L.SummaryToCompile(_compileTotal).Resolve()
            : L.SummaryValue(ok, _compiled.Count, Ms(total), slowestName, Ms(slowest)).Resolve();
    }

    private void StartSelfTest()
    {
        _results.Clear();
        _compiled.Clear();
        _compileQueue.Clear();
        _compileTotal = 0;
        _step = 0;
        _notice = LocaleText.Empty;
        if (_tab == Tab.SelfTest)
            Rebuild();
    }

    private void StartRecompile()
    {
        _compiled.Clear();
        _compileQueue.Clear();
        foreach (var group in _groups)
        {
            if (!group.IsDestroyed)
                _compileQueue.Enqueue(group);
        }
        _compileTotal = _compileQueue.Count;
        if (_compileTotal == 0)
            _lastRun = DateTime.Now.ToString("HH:mm:ss", Inv);
        if (_tab == Tab.SelfTest)
            Rebuild();
    }

    private void StepSelfTest()
    {
        var steps = ScriptSelfTest.Steps;
        if (_step >= 0)
        {
            if (_step < steps.Count)
            {
                var (name, run) = steps[_step];
                ScriptSelfTestResult result;
                try
                {
                    result = run();
                }
                catch (Exception ex)
                {
                    result = new ScriptSelfTestResult(name, false, ex.GetType().Name + ": " + ex.Message, 0);
                }
                _results.Add(result);
                _step++;
            }
            if (_step >= steps.Count)
            {
                _step = -1;
                _lastRun = DateTime.Now.ToString("HH:mm:ss", Inv);
                StartRecompile();
            }
            return;
        }

        if (_compileQueue.Count == 0)
            return;
        var group = _compileQueue.Dequeue();
        _compiled.Add(Recompile(group));
        if (_compileQueue.Count == 0)
            _lastRun = DateTime.Now.ToString("HH:mm:ss", Inv);
    }

    private (string Name, bool Ok, double Ms, LocaleText Detail) Recompile(ScriptNodeGroup group)
    {
        string name = Clip(NameOf(group), 32);
        if (group.IsDestroyed)
            return (name, true, 0, L.RecompileGone);
        var graph = group.LastBuild?.Graph;
        if (graph == null)
            return (name, true, 0, L.RecompileUnread);
        try
        {
            var result = ScriptSelfTest.CompileFresh(graph, out double ms);
            if (result.Success)
                return (name, true, ms, L.RecompileDone(Ms(ms), graph.Nodes.Count, Bytes(result.Module?.Length ?? 0)));
            foreach (var error in result.Errors)
            {
                if (error.NeedsNewerBuild)
                    return (name, false, ms, L.RecompileNewer(error.Message));
            }
            return (name, false, ms, LocaleText.Plain(string.Join("; ", result.Errors)));
        }
        catch (Exception ex)
        {
            return (name, false, 0, LocaleText.Plain(ex.GetType().Name + ": " + ex.Message));
        }
    }

    // ------------------------------------------------------------------ actions

    public void HandleInspectorAction(string action)
    {
        EnsureView();
        if (action.StartsWith("tab:", StringComparison.Ordinal))
        {
            if (Enum.TryParse<Tab>(action[4..], out var tab))
                ShowTab(tab);
            return;
        }
        if (action.StartsWith("sel:", StringComparison.Ordinal))
        {
            if (int.TryParse(action[4..], NumberStyles.Integer, Inv, out int index) && index >= 0 && index < _listed.Count)
                _selected = ReferenceEquals(_selected, _listed[index]) ? null : _listed[index];
            SelectedNode.Value = _selected is { Members.Count: > 0 } picked ? picked.Members[0].ReferenceID : RefID.Null;
            _notice = LocaleText.Empty;
            Rebuild();
            return;
        }

        switch (action)
        {
            case "back":
                _selected = null;
                SelectedNode.Value = RefID.Null;
                Rebuild();
                return;
            case "sort":
                Rebuild();
                return;
            case "test":
                StartSelfTest();
                return;
            case "bench":
                StartBenchmark();
                return;
            case "recompile":
                _results.Clear();
                StartRecompile();
                return;
            case "copy":
                CopyReport();
                return;
            case "jump":
                JumpTo(_selected);
                return;
            case "recompile-one":
                if (_selected is { IsDestroyed: false } compiling)
                {
                    var (_, ok, _, detail) = Recompile(compiling);
                    _notice = ok ? L.CompiledHere(detail.Resolve()) : L.NotCompiledHere(detail.Resolve());
                }
                return;
        }
    }

    private void JumpTo(ScriptNodeGroup? group)
    {
        var userRoot = World?.LocalUser?.Root?.Slot;
        if (group is not { IsDestroyed: false, Slot: not null } || userRoot == null || userRoot.IsDestroyed)
            return;
        userRoot.GlobalPosition = group.Slot.GlobalPosition + new float3(0f, 0f, 1.2f);
    }

    private void CopyReport()
    {
        var report = BuildReport();
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (clipboard != null)
        {
            clipboard.SetText(report);
            _notice = L.Copied;
        }
        else
        {
            LumoraLogger.Log(report);
            _notice = L.NoClipboard;
        }
    }

    // everything the panel shows as plain text, for bug reports
    private string BuildReport()
    {
        var world = World;
        var sb = new StringBuilder(4096);
        sb.Append("Loom diagnostic, ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv)).Append('\n');
        sb.Append("World: ").Append(world?.WorldName.Value ?? "-").Append(world?.IsAuthority == true ? " (host)" : " (guest)").Append('\n');
        sb.Append("Runtime: ").Append(RuntimeInformation.FrameworkDescription).Append(", ").Append(RuntimeInformation.OSDescription)
            .Append(", ").Append(RuntimeInformation.ProcessArchitecture).Append(", ").Append(Environment.ProcessorCount).Append(" cores\n");
        sb.Append("Memory: working set ").Append(Bytes(_workingSet)).Append(", managed heap ").Append(Bytes(GC.GetTotalMemory(false)))
            .Append(", allocating ").Append(Bytes((long)_allocatedPerSecond)).Append("/s, CPU ").Append(_cpuPercent.ToString("0.#", Inv)).Append("%\n");
        if (Phase is { HasWindow: true } phase)
            sb.Append("Node time: ").Append(Ms(phase.AverageMs)).Append(" ms avg, ").Append(Ms(phase.PeakMs)).Append(" ms peak, ")
                .Append(Rate(phase.CallsPerSecond)).Append(" calls/s, ").Append(Rate(phase.FuelPerSecond)).Append(" fuel/s\n");
        var compile = ScriptEnvironment.CompileStats;
        sb.Append("Compiles: ").Append(compile.Compiles).Append(", ").Append(Ms(compile.TotalMs)).Append(" ms in all, slowest ")
            .Append(Ms(compile.SlowestMs)).Append(" ms, cache ").Append(compile.Cached).Append(", reused ").Append(compile.CacheHits)
            .Append(", registry scan ").Append(Ms(compile.RegistryScanMs)).Append(" ms\n");

        sb.Append("\nGroups (").Append(_groups.Count).Append("):\n");
        foreach (var group in _groups)
        {
            var view = View(group);
            sb.Append("  ").Append(NameOf(group)).Append(" | ").Append(group.Members.Count).Append(" nodes | ").Append(BandName(view.Band, english: true))
                .Append(" | ").Append(Ms(view.Ms)).Append(" ms/frame");
            if (view.Runtime is { } runtime)
            {
                var stats = runtime.Stats;
                sb.Append(" | peak ").Append(Ms(stats.PeakFrameMs)).Append(" ms | ").Append(Rate(stats.CallsPerSecond)).Append(" calls/s | ")
                    .Append(Bytes(runtime.MemoryHeld)).Append(" | compile ").Append(Ms(stats.CompileMs)).Append(" ms | load ")
                    .Append(Ms(stats.LoadMs)).Append(" ms | ").Append(stats.Nodes).Append(" nodes | faults ")
                    .Append(stats.Traps + stats.OutOfFuel + stats.OutOfTime).Append(" | warnings ").Append(runtime.Runner.Context.Warnings);
            }
            sb.Append(" | ").Append(view.Status).Append('\n');
        }

        if (_benchResults.Count > 0)
        {
            sb.Append("\nBenchmark ").Append(_benchRun).Append(":\n");
            foreach (var result in _benchResults)
            {
                sb.Append("  ").Append(result.Group).Append(" / ").Append(result.Name).Append(": ");
                if (result.Ok)
                    sb.Append(Us(result.MicrosecondsPerOp)).Append(" us each, ").Append(Rate(result.OpsPerSecond)).Append("/s, ")
                        .Append(result.FuelPerOp.ToString("0", Inv)).Append(" fuel (").Append(result.Detail).Append(")\n");
                else
                    sb.Append("FAILS ").Append(result.Detail).Append('\n');
            }
        }
        if (_results.Count > 0)
        {
            sb.Append("\nSelf-test ").Append(_lastRun).Append(":\n");
            foreach (var result in _results)
                sb.Append("  ").Append(result.Passed ? "PASS " : "FAIL ").Append(result.Name).Append(": ").Append(result.Detail).Append('\n');
        }
        if (_compiled.Count > 0)
        {
            sb.Append("\nCompiled here:\n");
            foreach (var (name, ok, _, detail) in _compiled)
                sb.Append("  ").Append(ok ? "ok    " : "FAILS ").Append(name).Append(": ").Append(LocaleManager.ResolveEnglish(in detail)).Append('\n');
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ measuring

    private ScriptView View(ScriptNodeGroup group)
    {
        var runtime = group.Runtime;
        bool running = runtime is { CanRun: true };
        return new ScriptView(group, runtime, running, running ? runtime!.Stats.MsPerFrame : 0, runtime?.Stats.CompileMs ?? 0,
            string.IsNullOrEmpty(group.Status) ? L.NotStarted.Resolve() : group.Status, BandOf(runtime, running));
    }

    private static CostBand BandOf(ScriptGroupRuntime? runtime, bool running)
        => running ? Band(runtime!.Stats) : CostBand.Stopped;

    private static CostBand Band(ScriptRuntimeStats stats)
    {
        if (!stats.HasWindow)
            return stats.Calls == 0 ? CostBand.Idle : CostBand.Light;
        if (stats.MsPerFrame >= HeavyMs || stats.PeakFrameMs >= HeavyPeakMs)
            return CostBand.Heavy;
        if (stats.MsPerFrame >= BusyMs)
            return CostBand.Busy;
        return stats.CallsPerSecond > 0 ? CostBand.Light : CostBand.Idle;
    }

    private static string BandName(CostBand band, bool english = false)
    {
        var name = band switch
        {
            CostBand.Stopped => L.BandStopped,
            CostBand.Idle => L.BandIdle,
            CostBand.Light => L.BandLight,
            CostBand.Busy => L.BandBusy,
            _ => L.BandHeavy,
        };
        return english ? LocaleManager.ResolveEnglish(in name) : name.Resolve();
    }

    private static color BandColor(CostBand band) => band switch
    {
        CostBand.Stopped => DashTheme.TextMuted,
        CostBand.Idle => DashTheme.TextDim,
        CostBand.Light => DashTheme.Positive,
        CostBand.Busy => DashTheme.Warning,
        _ => DashTheme.Negative,
    };

    private ScriptGroupRuntime? Runtime(ScriptNodeGroup group)
        => group.IsDestroyed ? null : group.Runtime;

    private ScriptRuntimeStats? Stats(ScriptNodeGroup group) => Runtime(group)?.Stats;

    private int WarningTotal()
    {
        int total = 0;
        foreach (var runtime in Runtimes())
            total += runtime.Runner.Context.Warnings;
        return total;
    }

    private IEnumerable<ScriptGroupRuntime> Runtimes()
    {
        foreach (var group in _groups)
        {
            if (group.Runtime is { CanRun: true } runtime)
                yield return runtime;
        }
    }

    private long ScriptMemory(out int count, out ScriptGroupRuntime? largest)
    {
        long total = 0;
        count = 0;
        largest = null;
        foreach (var runtime in Runtimes())
        {
            total += runtime.MemoryHeld;
            count++;
            if (largest == null || runtime.MemoryHeld > largest.MemoryHeld)
                largest = runtime;
        }
        return total;
    }

    private void SampleProcess()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double seconds = _sampleTicks == 0 ? 0 : (now - _sampleTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (_sampleTicks != 0 && seconds < ProcessSeconds)
            return;

        long allocated = GC.GetTotalAllocatedBytes(false);
        if (seconds > 0)
            _allocatedPerSecond = (allocated - _lastAllocated) / seconds;
        _lastAllocated = allocated;

        _workingSet = Environment.WorkingSet;
        if (!_processUnavailable)
        {
            try
            {
                _process ??= System.Diagnostics.Process.GetCurrentProcess();
                if (_processStart == default)
                    _processStart = _process.StartTime;
                var cpu = _process.TotalProcessorTime;
                if (seconds > 0)
                    _cpuPercent = (cpu - _lastCpu).TotalSeconds / seconds / Environment.ProcessorCount * 100.0;
                _lastCpu = cpu;

                if (_tab == Tab.Memory && now >= _nextDetailTicks)
                    ReadProcessDetail();
            }
            catch (Exception)
            {
                _processUnavailable = true;
            }
        }
        _sampleTicks = now;
    }

    // private memory and threads walk every process on some platforms, a few fucking ms on the world thread
    private void ReadProcessDetail()
    {
        if (_processUnavailable)
            return;
        try
        {
            _process ??= System.Diagnostics.Process.GetCurrentProcess();
            _nextDetailTicks = System.Diagnostics.Stopwatch.GetTimestamp() + 5 * System.Diagnostics.Stopwatch.Frequency;
            _process.Refresh();
            _privateBytes = _process.PrivateMemorySize64;
            _threads = _process.Threads.Count;
        }
        catch (Exception)
        {
            _processUnavailable = true;
        }
    }

    // ------------------------------------------------------------------ text

    private static string NameOf(ScriptNodeGroup group)
    {
        var name = group.Slot?.Name.Value;
        return string.IsNullOrWhiteSpace(name) ? L.Unnamed.Resolve() : name;
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 3)] + "...";

    // only the panel emits rich text tags, a name that looks like one shows as written
    private static string Plain(string text) => text.Replace('<', '(').Replace('>', ')');

    private static string Hex(in color value)
    {
        static int Byte(float channel) => (int)MathF.Round(System.Math.Clamp(channel, 0f, 1f) * 255f);
        return $"#{Byte(value.r):X2}{Byte(value.g):X2}{Byte(value.b):X2}";
    }

    private static string Ms(double ms) => ms switch
    {
        < 0.1 => ms.ToString("0.000", Inv),
        < 10 => ms.ToString("0.00", Inv),
        _ => ms.ToString("0.0", Inv),
    };

    private static string Rate(double perSecond) => perSecond switch
    {
        >= 1e6 => (perSecond / 1e6).ToString("0.0", Inv) + "M",
        >= 1e3 => (perSecond / 1e3).ToString("0.0", Inv) + "k",
        _ => perSecond.ToString("0.#", Inv),
    };

    private static string Bytes(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.00", Inv) + " GiB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", Inv) + " MiB",
        >= 1L << 10 => (bytes / 1024.0).ToString("0.#", Inv) + " KiB",
        _ => bytes.ToString(Inv) + " B",
    };

    private static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? $"{(int)span.TotalHours} h {span.Minutes} min"
        : span.TotalMinutes >= 1 ? $"{span.Minutes} min {span.Seconds} s" : $"{System.Math.Max(0, span.Seconds)} s";
}
