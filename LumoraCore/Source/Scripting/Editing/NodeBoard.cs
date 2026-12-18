// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Script;
using Lumora.Shading;

namespace Lumora.Core.Scripting;

// compiles locally on a worker, no network traffic and no datamodel writes - xlinka
public abstract class NodeBoard
{
    public const double CheckDelaySeconds = 0.25;

    // seconds between edit polls on nodes with no cards out
    public const double PollSeconds = 0.5;

    // node list rebuilds on add/remove and this often anyway to catch a component that turns up after its slot
    private const double NodeSweepSeconds = 1.0;

    // false when the timed sweep can find nothing, see ScriptNodeGroup
    protected virtual bool SweepsOnTime => true;

    // reading nodes for a check is main thread work. ms per frame across the whole world, always at least one node
    private const double CheckBudgetMs = 2.0;

    private static readonly IReadOnlyList<string> NoProblems = Array.Empty<string>();

    private sealed class CheckTurn
    {
        public ulong Frame = ulong.MaxValue;
        public long Spent;
        public int Boards;
        public int Nodes;
    }

    // checks begun this world frame, for a slow frame's line to say a big graph's nodes were read again - xlinka
    internal static (int Boards, int Nodes, double Ms) ChecksThisFrame(World world)
    {
        if (!CheckTurns.TryGetValue(world, out var turn) || turn.Frame != world.Time.UpdateIndex)
            return default;
        return (turn.Boards, turn.Nodes, turn.Spent * 1000.0 / Stopwatch.Frequency);
    }

    private static readonly ConditionalWeakTable<World, CheckTurn> CheckTurns = new();

    private readonly Dictionary<ScriptGraphNode, List<string>> _problems = new();
    private readonly Dictionary<ScriptGraphNode, List<string>> _notes = new();
    private readonly List<string> _graphProblems = new();
    private readonly List<ScriptGraphNode> _all = new();
    private readonly List<ScriptGraphNode> _sweep = new();
    private readonly List<ScriptGraphNode> _shown = new();
    // edits get counted as nodes make them so a poll with none since the last walk only rehashes nodes pointing into
    // the world. walking every graph twice a second cost a millisecond a frame in a big world, mostly memory - xlinka
    private int _edits;
    private int _walkedEdits = int.MinValue;
    private int _listVersion;
    private int _walkedList = -1;
    private int _plainHash;
    private readonly List<ScriptGraphNode> _pointing = new();
    // bound objects only change by going or arriving, neither since the last hash means nothing to rehash - xlinka
    private long _pointedAt = long.MinValue;
    private int _pointedRevision;
    private bool _stopsTheGraph;
    private int _revision = int.MinValue;
    private double _changedAt;
    private bool _dirty = true;
    private ScriptGraphView? _view;
    private Task<(GraphCheck Check, string? Format)>? _checking;
    private ScriptGraphBuild? _checkingBuild;
    private int _checkingRevision;
    private double _polledAt = double.NaN;
    private bool _nodesStale = true;
    private double _nodesSweptAt = double.NegativeInfinity;

    public abstract World? World { get; }

    // slot the view draws its wires and marks in
    public abstract Slot? Frame { get; }

    public abstract GraphKind Kind { get; }

    public abstract bool IsDestroyed { get; }

    // every node, cards out or not
    public abstract IEnumerable<ScriptGraphNode> Nodes { get; }

    // cards out and in reach
    public abstract bool IsShown { get; }

    // null for a script
    public virtual ShaderGraphSource? ShaderSource => null;

    // this machine's runtime, null for a shader graph
    internal virtual ScriptGroupRuntime? Runtime => null;

    protected abstract ulong PhaseSeed { get; }

    public GraphLanguage Language => GraphLanguage.For(Kind);

    // this machine's cards and wires
    public ScriptGraphView? View => _view;

    public event Action<NodeBoard>? Checked;

    public int CheckCount { get; private set; }

    public bool IsChecked => CheckCount > 0 && !_dirty;

    // graph as a whole can't run. a flow stopped at its own node doesn't count
    public bool HasProblems => _stopsTheGraph || _graphProblems.Count > 0;

    // running but not the current nodes, they dont compile or got refused on start so the last good ones keep going
    // also briefly true while a good edit is still on its way in - xlinka
    public bool RunsStale => Runtime is { CanRun: true } runtime && LastCompile is { } last && runtime.GraphHash != last.GraphHash;

    public IReadOnlyList<string> GraphProblems => _graphProblems;

    // null for a shader graph
    public CompileResult? LastCompile { get; private set; }

    // null for a script
    public ShaderProgram? LastShader { get; private set; }

    // nodes as of the last check, with the objects they point at
    public ScriptGraphBuild? LastBuild { get; private set; }

    // nodes with cards out as of this frame, what the view draws from
    // rebuilt only on change so a big open graph walks no slots per frame - xlinka
    public IReadOnlyList<ScriptGraphNode> NodeList => _shown;

    // bumped whenever NodeList is rebuilt
    public int NodeListVersion { get; private set; }

    public IReadOnlyList<string> ProblemsOf(ScriptGraphNode node)
        => _problems.TryGetValue(node, out var list) ? list : NoProblems;

    // warnings from the last check that aren't errors, shown on the card but not in red
    public IReadOnlyList<string> NotesOf(ScriptGraphNode node)
        => _notes.TryGetValue(node, out var list) ? list : NoProblems;

    internal void NodesChanged() => _nodesStale = true;

    // whether the card is out, for nodes on this board
    protected abstract bool Shows(ScriptGraphNode node);

    // true re-lists even when nothing flagged a change
    protected virtual bool ListIsLive => false;

    protected virtual void BeforeList()
    {
    }

    // after a check lands, the runtime or material picks up the result
    protected virtual void AfterCheck(GraphCheck result)
    {
    }

    // false while nothing can come of a poll, a graph waiting switched off to be first shown. it looks again as it is
    // switched on, before it starts -xlinka
    protected virtual bool Polls => true;

    internal void Tick(double now)
    {
        bool open = IsShown;
        if (double.IsNaN(_polledAt))
            _polledAt = now - PollSeconds * (1.0 - PollPhase());
        if (open || _nodesStale || now - _polledAt >= PollSeconds && Polls)
        {
            PollNow(now);
            open = IsShown;
        }
        if (_checking is { IsCompleted: true })
            FinishCheck();
        if (_dirty && _checking == null && now - _changedAt >= CheckDelaySeconds)
            TakeCheck();

        if (!open)
        {
            CloseView();
            return;
        }
        _view ??= new ScriptGraphView(this);
        _view.Update();
    }

    internal void PollNow(double now)
    {
        _polledAt = now;
        RefreshNodes(now);
        int revision = Revision();
        if (revision != _revision)
        {
            _revision = revision;
            _changedAt = now;
            _dirty = true;
        }
    }

    internal void CloseView()
    {
        _view?.Dispose();
        _view = null;
    }

    // offset in the poll period, [0, 1) from a golden-ratio hash so boards made back to back land far apart
    private double PollPhase() => ((PhaseSeed * 0x9E3779B97F4A7C15UL) >> 11) / (double)(1UL << 53);

    private void TakeCheck()
    {
        var world = World;
        if (world == null)
        {
            BeginCheck();
            return;
        }
        var turn = CheckTurns.GetOrCreateValue(world);
        ulong frame = world.Time.UpdateIndex;
        if (turn.Frame != frame)
        {
            turn.Frame = frame;
            turn.Spent = 0;
            turn.Boards = 0;
            turn.Nodes = 0;
        }
        else if (turn.Spent * 1000.0 / Stopwatch.Frequency >= CheckBudgetMs)
        {
            return;
        }
        long since = Stopwatch.GetTimestamp();
        BeginCheck();
        turn.Spent += Stopwatch.GetTimestamp() - since;
        turn.Boards++;
        turn.Nodes += _checkingBuild?.Nodes.Count ?? 0;
    }

    // only reading the nodes has to be on this thread, the json round trip and the hash both serialise the whole graph
    // and on a few thousand nodes that was 60 ms and 12 MB of the frame every time a big graph changed - xlinka
    private void BeginCheck()
    {
        var build = ScriptGraphPacking.Build(this, withPositions: false, validate: false);
        _checkingBuild = build;
        _checkingRevision = _revision;
        var language = Language;
        _checking = Task.Run(async () =>
        {
            string? format = ScriptGraphPacking.FormatProblem(build.Graph);
            return (await language.CheckAsync(build.Graph).ConfigureAwait(false), format);
        });
    }

    private void FinishCheck()
    {
        var (result, format) = _checking!.Result;
        var build = _checkingBuild!;
        _checking = null;
        _checkingBuild = null;
        if (_checkingRevision != _revision)
            return;

        _problems.Clear();
        _notes.Clear();
        _graphProblems.Clear();
        _stopsTheGraph = build.Problems.Count > 0 || format != null;
        foreach (var (node, message) in build.Problems)
            Note(_problems, node, message);
        if (format != null)
            Note(_problems, null, format);
        foreach (var diagnostic in result.Diagnostics)
        {
            bool error = diagnostic.Severity == DiagnosticSeverity.Error;
            // script warnings stay off the cards but a node left out of the run still shows its own
            if (!error && Kind != GraphKind.Shader && !diagnostic.Unfinished)
                continue;
            _stopsTheGraph |= error;
            var into = error ? _problems : _notes;
            if (diagnostic.NodeId != null && build.Nodes.TryGetValue(diagnostic.NodeId, out var node))
                Note(into, node, diagnostic.Message);
            else if (error)
                Note(into, null, diagnostic.Message);
        }

        LastCompile = result.Script;
        LastShader = result.Shader;
        LastBuild = build;
        _dirty = false;
        CheckCount++;
        Checked?.Invoke(this);
        AfterCheck(result);
    }

    private void Note(Dictionary<ScriptGraphNode, List<string>> into, ScriptGraphNode? node, string message)
    {
        if (node == null)
        {
            if (!_graphProblems.Contains(message))
                _graphProblems.Add(message);
            return;
        }
        if (!into.TryGetValue(node, out var list))
            into[node] = list = new List<string>();
        if (!list.Contains(message))
            list.Add(message);
    }

    public int ContentRevision()
    {
        var hash = new HashCode();
        int count = 0;
        foreach (var node in Nodes)
        {
            hash.Add(node.ReferenceID.RawValue);
            hash.Add(node.ContentHash());
            count++;
        }
        hash.Add(count);
        return hash.ToHashCode();
    }

    // a member node's edit, counted for Revision. only boards whose nodes report every edit use the count
    internal void NoteEdit() => _edits++;

    protected virtual bool CountsEdits => false;

    private void RefreshNodes(double now)
    {
        if (!_nodesStale && !ListIsLive && (now - _nodesSweptAt < NodeSweepSeconds || !SweepsOnTime))
            return;
        BeforeList();
        _sweep.Clear();
        foreach (var node in Nodes)
            _sweep.Add(node);
        bool sameList = _sweep.Count == _all.Count;
        for (int i = 0; sameList && i < _sweep.Count; i++)
            sameList = ReferenceEquals(_sweep[i], _all[i]);
        if (!sameList)
        {
            _all.Clear();
            _all.AddRange(_sweep);
            _listVersion++;
        }
        _sweep.Clear();
        bool same = true;
        int shown = 0;
        foreach (var node in _all)
        {
            if (!Shows(node))
                continue;
            same &= shown < _shown.Count && ReferenceEquals(_shown[shown], node);
            shown++;
        }
        _nodesStale = false;
        _nodesSweptAt = now;
        if (same && shown == _shown.Count)
            return;
        _shown.Clear();
        foreach (var node in _all)
        {
            if (Shows(node))
                _shown.Add(node);
        }
        NodeListVersion++;
    }

    // cheap enough per frame for a 1000 node graph, a node's content hash only gets recomputed after an edit to it
    // same number either way, the walked part kept and the pointing nodes hashed again each time - xlinka
    private int Revision()
    {
        long changes = CountsEdits ? World?.ReferenceController?.ElementChanges ?? long.MinValue : long.MinValue;
        if (!CountsEdits || _walkedEdits != _edits || _walkedList != _listVersion)
        {
            _pointedAt = long.MinValue;
            var plain = new HashCode();
            plain.Add(_all.Count);
            _pointing.Clear();
            foreach (var node in _all)
            {
                plain.Add(node.ReferenceID.RawValue);
                int content = node.ContentHash();
                if (node.PointsOut)
                    _pointing.Add(node);
                else
                    plain.Add(content);
            }
            _plainHash = plain.ToHashCode();
            _walkedEdits = _edits;
            _walkedList = _listVersion;
        }
        else if (changes != long.MinValue && changes == _pointedAt)
        {
            return _pointedRevision;
        }
        var hash = new HashCode();
        hash.Add(_plainHash);
        foreach (var node in _pointing)
        {
            hash.Add(node.ReferenceID.RawValue);
            hash.Add(node.ContentHash());
        }
        _pointedRevision = hash.ToHashCode();
        _pointedAt = changes;
        return _pointedRevision;
    }
}
