// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// reads the exit counters the run keeps anyway, compiled or interpreted, so its free while nobody has it on
// a light fired again before it fades just stays lit, a node going every frame glows and never strobes - xlinka
internal sealed class ScriptFlowFlashes
{
    public const double HoldSeconds = 0.4;
    public const double FadeSeconds = 0.6;
    // held longer so a failure is still lit after stepping back to look for it
    public const double FailHoldSeconds = 2.5;
    public const double FailFadeSeconds = 1.0;
    // brightness steps of a fade, the mesh is only made again when a step changes
    private const int Steps = 14;

    // canvas units, the edge round a card, the glow past it, and how far in front of the card's face they stand
    private const float Band = 8f;
    private const float FailBand = 14f;
    private const float Glow = 26f;
    private const float Lift = 3f;
    private const float PortLift = 5f;
    private const float PortRadius = 15f;
    private const float PortGlow = 12f;

    private sealed class Lit
    {
        public double Failed = double.NegativeInfinity;
        public double Worked = double.NegativeInfinity;
        public double Passed = double.NegativeInfinity;
        public double[] Ports = Array.Empty<double>();
    }

    private struct Exit
    {
        public Lit Lit;
        public int Trace;
        public int Port;
        public int Seen;
        public ScriptFlowOutcome Outcome;
    }

    private readonly NodeBoard _space;
    private readonly ScriptGraphView _view;
    private readonly List<Exit> _exits = new();
    private readonly Dictionary<ScriptGraphNode, Lit> _lit = new();
    private readonly Dictionary<string, ScriptGraphNode> _byRunId = new(StringComparer.Ordinal);
    private readonly List<ScriptGraphNode> _gone = new();
    private readonly List<ScriptFlashShape> _shapes = new();
    private ScriptGroupRuntime? _runtime;
    private bool _watched;
    private int _nodesVersion = -1;
    private double _litUntil = double.NegativeInfinity;
    private double _faultsSeen = double.NegativeInfinity;
    private int _stamp;
    private Slot? _slot;
    private ScriptFlashMesh? _mesh;

    public ScriptFlowFlashes(NodeBoard space, ScriptGraphView view)
    {
        _space = space;
        _view = view;
    }

    public IReadOnlyList<ScriptFlashShape> Shapes => _shapes;

    public int MeshBuilds { get; private set; }

    public int ExitCount => _exits.Count;

    public void Update(double now)
    {
        var runtime = _space.Runtime;
        if (!ReferenceEquals(runtime, _runtime) || _nodesVersion != _space.NodeListVersion)
            Watch(runtime, now);
        if (runtime != null)
            Read(runtime, now);
        Draw(now);
    }

    public void Dispose()
    {
        if (_slot is { IsDestroyed: false })
            _slot.Destroy();
        _slot = null;
        _mesh = null;
        _exits.Clear();
        _lit.Clear();
        _shapes.Clear();
        _runtime = null;
    }

    // a graph already running when this comes on has old counts and none of that just happened. a fresh run under it
    // counts from 0 so its first flow does light up
    private void Watch(ScriptGroupRuntime? runtime, double now)
    {
        bool fresh = _watched && !ReferenceEquals(runtime, _runtime);
        var seen = new Dictionary<int, int>();
        if (!fresh)
        {
            foreach (var exit in _exits)
                seen[exit.Trace] = exit.Seen;
        }
        _runtime = runtime;
        _nodesVersion = _space.NodeListVersion;
        _exits.Clear();
        _byRunId.Clear();
        foreach (var node in _space.NodeList)
            _byRunId[node.RunId] = node;
        _gone.Clear();
        foreach (var node in _lit.Keys)
        {
            if (node.IsDestroyed || !_byRunId.TryGetValue(node.RunId, out var still) || !ReferenceEquals(still, node))
                _gone.Add(node);
        }
        foreach (var node in _gone)
            _lit.Remove(node);
        if (runtime == null)
            return;
        if (!_watched)
            _faultsSeen = now;
        _watched = true;
        var traces = runtime.Runner.Compiled.Traces;
        for (int i = 0; i < traces.Count; i++)
        {
            if (!_byRunId.TryGetValue(traces[i].NodeId, out var node) || node.Overload is not { } overload)
                continue;
            int port = IndexOf(overload.FlowOutputs, traces[i].Exit);
            if (port < 0)
                continue;
            if (!_lit.TryGetValue(node, out var lit))
                _lit[node] = lit = new Lit();
            if (lit.Ports.Length != overload.FlowOutputs.Count)
            {
                lit.Ports = new double[overload.FlowOutputs.Count];
                Array.Fill(lit.Ports, double.NegativeInfinity);
            }
            _exits.Add(new Exit
            {
                Lit = lit,
                Trace = i,
                Port = port,
                Outcome = ScriptFlowFlash.OutcomeOf(overload, port),
                Seen = fresh ? 0 : seen.TryGetValue(i, out int before) ? before : runtime.ReadTrace(i),
            });
        }
    }

    private static int IndexOf(IReadOnlyList<string> exits, string name)
    {
        for (int i = 0; i < exits.Count; i++)
        {
            if (exits[i] == name)
                return i;
        }
        return -1;
    }

    private void Read(ScriptGroupRuntime runtime, double now)
    {
        var exits = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_exits);
        for (int i = 0; i < exits.Length; i++)
        {
            ref var exit = ref exits[i];
            int count = runtime.ReadTrace(exit.Trace);
            if (count == exit.Seen)
                continue;
            exit.Seen = count;
            exit.Lit.Ports[exit.Port] = now;
            Light(exit.Lit, exit.Outcome, now);
        }
        // a node that threw at run time never left through an exit, so faults get read separately
        if (runtime.LastFaultAt <= _faultsSeen)
            return;
        foreach (var (id, at) in runtime.FaultsSince(_faultsSeen))
        {
            if (!_byRunId.TryGetValue(id, out var node))
                continue;
            if (!_lit.TryGetValue(node, out var lit))
                _lit[node] = lit = new Lit();
            Light(lit, ScriptFlowOutcome.Failed, at);
        }
        _faultsSeen = runtime.LastFaultAt;
    }

    private void Light(Lit lit, ScriptFlowOutcome outcome, double now)
    {
        switch (outcome)
        {
            case ScriptFlowOutcome.Failed: lit.Failed = now; break;
            case ScriptFlowOutcome.Worked: lit.Worked = now; break;
            default: lit.Passed = now; break;
        }
        _litUntil = System.Math.Max(_litUntil, now + (outcome == ScriptFlowOutcome.Failed ? FailHoldSeconds + FailFadeSeconds : HoldSeconds + FadeSeconds));
    }

    // 1 through the hold then down to 0, in steps
    private static float Level(double now, double at, ScriptFlowOutcome outcome)
    {
        double hold = outcome == ScriptFlowOutcome.Failed ? FailHoldSeconds : HoldSeconds;
        double fade = outcome == ScriptFlowOutcome.Failed ? FailFadeSeconds : FadeSeconds;
        double left = 1.0 - (now - at - hold) / fade;
        if (!(left > 0.0))
            return 0f;
        return left >= 1.0 ? 1f : (float)(System.Math.Ceiling(left * Steps) / Steps);
    }

    private void Draw(double now)
    {
        _shapes.Clear();
        if (now <= _litUntil)
        {
            foreach (var (node, lit) in _lit)
            {
                if (!node.IsDestroyed && _view.CardOf(node) is { } card)
                    Shape(node, card, lit, now);
            }
        }
        var hash = new HashCode();
        hash.Add(_shapes.Count);
        foreach (var shape in _shapes)
        {
            hash.Add((int)MathF.Round(shape.Center.x * 4000f));
            hash.Add((int)MathF.Round(shape.Center.y * 4000f));
            hash.Add((int)MathF.Round(shape.Center.z * 4000f));
            hash.Add((int)MathF.Round(shape.Rotation.x * 2000f));
            hash.Add((int)MathF.Round(shape.Rotation.y * 2000f));
            hash.Add((int)MathF.Round(shape.Rotation.z * 2000f));
            hash.Add(shape.Size);
            hash.Add(shape.Tint);
            hash.Add(shape.Level);
        }
        int stamp = _shapes.Count == 0 ? 0 : hash.ToHashCode();
        if (stamp == _stamp)
            return;
        _stamp = stamp;
        if (_shapes.Count == 0)
        {
            if (_slot is { IsDestroyed: false } dark)
                dark.ActiveSelf.Value = false;
            return;
        }
        Ensure();
        _slot!.ActiveSelf.Value = true;
        _mesh!.SetShapes(_shapes);
        MeshBuilds++;
    }

    private void Shape(ScriptGraphNode node, ScriptNodeCard card, Lit lit, double now)
    {
        float failed = Level(now, lit.Failed, ScriptFlowOutcome.Failed);
        float worked = Level(now, lit.Worked, ScriptFlowOutcome.Worked);
        float passed = Level(now, lit.Passed, ScriptFlowOutcome.Passed);
        float level = MathF.Max(failed, MathF.Max(worked, passed));
        if (level <= 0f || _space.Frame is not { } frame)
            return;
        // the failure colour wins over the others while its lit and blends away as it fades
        var under = worked >= passed ? ScriptFlowFlash.WorkedTint : ScriptFlowFlash.PassedTint;
        var tint = failed <= 0f ? under
            : failed >= 1f || MathF.Max(worked, passed) <= 0f ? ScriptFlowFlash.FailedTint
            : color.Lerp(under, ScriptFlowFlash.FailedTint, failed);
        var slot = node.Slot;
        var rotation = frame.GlobalRotation.Inverse * slot.GlobalRotation;
        float scale = MathF.Abs(slot.GlobalScale.x) / MathF.Max(1e-6f, MathF.Abs(frame.GlobalScale.x)) * ScriptEditorStyle.CardScale;
        var layout = card.Layout;
        _shapes.Add(new ScriptFlashShape(
            At(frame, slot, layout.Width * 0.5f, -layout.Height * 0.5f, Lift), rotation,
            new float2(layout.Width, layout.Height) * scale, ScriptEditorStyle.CornerRadius * scale,
            (failed > 0f ? FailBand : Band) * scale, Glow * scale, tint, level, failed > 0f ? 0.30f : 0.16f, false));
        var exits = node.Overload?.FlowOutputs;
        for (int i = 0; exits != null && i < lit.Ports.Length && i < exits.Count; i++)
        {
            var outcome = ScriptFlowFlash.OutcomeOf(node.Overload!, i);
            float lamp = Level(now, lit.Ports[i], outcome);
            if (lamp <= 0f || !layout.TryAnchor(ScriptCardHandleKind.FlowOutput, exits[i], out var anchor))
                continue;
            _shapes.Add(new ScriptFlashShape(At(frame, slot, anchor.x, anchor.y, PortLift), rotation, new float2(PortRadius * scale, 0f), 0f, 0f,
                PortGlow * scale, ScriptFlowFlash.TintOf(outcome), lamp, 1f, true));
        }
    }

    private static float3 At(Slot frame, Slot slot, float x, float y, float lift)
        => frame.GlobalPointToLocal(slot.LocalPointToGlobal(new float3(x, y, lift) * ScriptEditorStyle.CardScale));

    private void Ensure()
    {
        if (_slot is { IsDestroyed: false } && _mesh != null)
            return;
        _slot = ScriptGraphView.Shared(_space.Frame!.AddLocalSlot("Flow flashes"));
        _mesh = _slot.AttachComponent<ScriptFlashMesh>();
        ScriptGraphView.Draw(_slot, _mesh);
        _slot.GetComponent<UnlitMaterial>()!.BlendMode.Value = BlendMode.Alpha;
    }
}
