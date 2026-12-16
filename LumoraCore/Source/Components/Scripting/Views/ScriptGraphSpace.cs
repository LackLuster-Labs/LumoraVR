// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Scripting;
using Lumora.Script;
using Lumora.Shading;

namespace Lumora.Core.Components.Scripting;

// Shader graphs retain output when closed. Legacy script containers migrate to standalone nodes. Packed slots stay active; deactivation stops execution.
[ComponentCategory("Hidden")]
public sealed class ScriptGraphSpace : Component
{
    // old save link from before script nodes stood alone, only for converting what's left
    public readonly SyncRef<ScriptHost> Host = new();

    public readonly Sync<GraphKind> Kind = new();

    public readonly SyncRef<ShaderGraphSource> ShaderSource = new();

    public readonly Sync<bool> Packed = new();

    [HideInInspector]
    public readonly Sync<float3> HoldAt = new();
    [HideInInspector]
    public readonly Sync<floatQ> HoldTurn = new(default(floatQ));
    [HideInInspector]
    public readonly Sync<float> HoldSize = new(1f);

    private FieldDrive<float3>? _heldAt;
    private FieldDrive<floatQ>? _heldTurn;
    private FieldDrive<float3>? _heldSize;

    public bool IsShown => !Packed.Value && Slot is { IsDestroyed: false, IsActive: true };

    public bool IsHeld => HoldTurn.Value.LengthSquared > 0.5f;

    public void HoldHere()
    {
        if (Slot is not { IsDestroyed: false } slot)
            return;
        HoldAt.Value = slot.GlobalPosition;
        HoldTurn.Value = slot.GlobalRotation.Normalized;
        HoldSize.Value = slot.GlobalScale.x;
    }

    // every frame on every machine while held, recompute the slots local place under its object from the graphs world pose
    private void KeepHeld()
    {
        var slot = Slot;
        if (!IsHeld || slot?.Parent is not { IsDestroyed: false } parent)
        {
            LetGo();
            return;
        }
        if (_heldAt == null)
        {
            _heldAt = FieldDrive<float3>.CreateLocal(this);
            _heldAt.LocalValueOnly = true;
            _heldAt.DriveTarget(slot.LocalPosition);
            _heldTurn = FieldDrive<floatQ>.CreateLocal(this);
            _heldTurn.LocalValueOnly = true;
            _heldTurn.DriveTarget(slot.LocalRotation);
            _heldSize = FieldDrive<float3>.CreateLocal(this);
            _heldSize.LocalValueOnly = true;
            _heldSize.DriveTarget(slot.LocalScale);
        }
        _heldAt.SetValue(parent.GlobalPointToLocal(HoldAt.Value));
        _heldTurn!.SetValue((parent.GlobalRotation.Inverse * HoldTurn.Value.Normalized).Normalized);
        var outer = parent.GlobalScale;
        float size = HoldSize.Value > 1e-4f ? HoldSize.Value : 1f;
        _heldSize!.SetValue(new float3(size / NonZero(outer.x), size / NonZero(outer.y), size / NonZero(outer.z)));
    }

    private static float NonZero(float value) => MathF.Abs(value) > 1e-6f ? value : 1e-6f;

    private void LetGo()
    {
        _heldAt?.Dispose();
        _heldTurn?.Dispose();
        _heldSize?.Dispose();
        _heldAt = null;
        _heldTurn = null;
        _heldSize = null;
    }

    public GraphLanguage Language => GraphLanguage.For(Kind.Value);

    // every graph per world, so tools find swipe or snap targets without walking the slot tree
    private static readonly ConditionalWeakTable<World, List<ScriptGraphSpace>> Open = new();

    private readonly HashSet<ScriptGraphNode> _held = new();
    private ShaderBoard? _board;
    private Slot? _watched;
    private bool _activeChangeQueued;
    private bool _fromOlderSave;
    private bool? _bodiesPacked;
    private int _bodiesCount = -1;
    private readonly List<ScriptGraphNode> _letGo = new();

    public sealed class ShaderBoard : NodeBoard
    {
        internal ShaderBoard(ScriptGraphSpace space)
        {
            Space = space;
        }

        public ScriptGraphSpace Space { get; }

        public override World? World => Space.World;

        public override Slot? Frame => Space.Slot;

        public override GraphKind Kind => Space.Kind.Value;

        public override bool IsDestroyed => Space.IsDestroyed;

        public override IEnumerable<ScriptGraphNode> Nodes => Space.Nodes;

        public override bool IsShown => Space.IsShown;

        public override ShaderGraphSource? ShaderSource => Space.ShaderSource.Target;

        protected override ulong PhaseSeed => Space.ReferenceID.RawValue;

        protected override bool Shows(ScriptGraphNode node) => true;

        protected override bool ListIsLive => Space._held.Count > 0;

        protected override void BeforeList() => Space.SortHeld();

        protected override void AfterCheck(GraphCheck result)
        {
            if (Space.ShaderSource.Target is { IsDestroyed: false } source && result.Shader != null)
                source.TakeCheck(Space, result.Shader);
        }
    }

    public ShaderBoard Board => _board ??= new ShaderBoard(this);

    // local cards and wires
    public ScriptGraphView? View => _board?.View;

    public int CheckCount => _board?.CheckCount ?? 0;

    public bool IsChecked => _board?.IsChecked ?? false;

    public bool HasProblems => _board?.HasProblems ?? false;

    public IReadOnlyList<string> GraphProblems => Board.GraphProblems;

    public ShaderProgram? LastShader => _board?.LastShader;

    public ScriptGraphBuild? LastBuild => _board?.LastBuild;

    public IReadOnlyList<ScriptGraphNode> NodeList => Board.NodeList;

    public int NodeListVersion => Board.NodeListVersion;

    public IReadOnlyList<string> ProblemsOf(ScriptGraphNode node) => Board.ProblemsOf(node);

    public IReadOnlyList<string> NotesOf(ScriptGraphNode node) => Board.NotesOf(node);

    public int ContentRevision() => Board.ContentRevision();

    public event Action<NodeBoard>? Checked
    {
        add => Board.Checked += value;
        remove => Board.Checked -= value;
    }

    // nodes under this graph plus any held node picked up from here
    public IEnumerable<ScriptGraphNode> Nodes
    {
        get
        {
            var slot = Slot;
            if (slot == null)
                yield break;
            foreach (var child in slot.Children)
            {
                if (child.IsDestroyed)
                    continue;
                var node = child.GetComponent<ScriptGraphNode>();
                if (node != null && !node.IsDestroyed)
                    yield return node;
            }
            foreach (var node in _held)
            {
                if (IsHeldFromHere(node))
                    yield return node;
            }
        }
    }

    private bool IsHeldFromHere(ScriptGraphNode node)
        => !node.IsDestroyed && node.Slot?.Parent != Slot && node.Slot?.GetComponent<Grabbable>() is { IsGrabbed: true } grab
           && ReferenceEquals(grab.LastParentRef.Target, Slot);

    internal void NoteHeld(ScriptGraphNode node)
    {
        if (node != null && IsHeldFromHere(node))
            _held.Add(node);
    }

    public static void GetAll(World? world, List<ScriptGraphSpace> into)
    {
        into.Clear();
        if (world == null || !Open.TryGetValue(world, out var spaces))
            return;
        lock (spaces)
        {
            foreach (var space in spaces)
            {
                if (!space.IsDestroyed)
                    into.Add(space);
            }
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (World is { } world)
        {
            var spaces = Open.GetValue(world, static _ => new List<ScriptGraphSpace>());
            lock (spaces)
                spaces.Add(this);
        }
        _watched = Slot;
        if (_watched != null)
        {
            _watched.ActiveChanged += OnActiveChanged;
            _watched.OnChildAdded += OnChildrenChanged;
            _watched.OnChildRemoved += OnChildrenChanged;
        }
    }

    private void OnChildrenChanged(Slot parent, Slot child) => _board?.NodesChanged();

    // saves from before Packed used slot off for put away, load as packed with slot on
    // an off slot means a stopped graph
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        _fromOlderSave = !Packed.ValueCameFromData;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (World is not { } world)
            return;
        if (_fromOlderSave)
            world.RunSynchronously(TakeOlderSave);
        if (Kind.Value == GraphKind.Script)
            world.RunSynchronously(() => ScriptGraphMigration.Step(this));
    }

    private void TakeOlderSave()
    {
        _fromOlderSave = false;
        if (IsDestroyed || Slot is not { IsDestroyed: false } slot || slot.ActiveSelf.Value)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            Packed.Value = true;
            slot.ActiveSelf.Value = true;
        }
    }

    // deferred till the whole change lands, parking moves and turns off the slot, from another machine those arrive apart, cheers
    private void OnActiveChanged(Slot slot)
    {
        if (_activeChangeQueued || World == null)
            return;
        _activeChangeQueued = true;
        World.RunSynchronously(AfterActiveChanged);
    }

    private void AfterActiveChanged()
    {
        _activeChangeQueued = false;
        var world = World;
        if (IsDestroyed || world == null || Slot == null)
            return;
        if (!Slot.IsActive)
        {
            _board?.CloseView();
            HandOverHeld();
            if (ShaderSource.Target is { IsDestroyed: false } source)
                source.CompileIfNone(this);
        }
    }

    private void HandOverHeld()
    {
        foreach (var node in _held)
        {
            if (!node.IsDestroyed && !IsHeldFromHere(node) && node.ShaderSpace is { } now && !ReferenceEquals(now, this))
                now.NoteHeld(node);
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (Kind.Value != GraphKind.Shader)
            return;
        if (Slot?.IsActive != true)
        {
            LetGo();
            return;
        }

        bool packed = Packed.Value;
        KeepHeld();
        if (World?.IsAuthority == true)
            KeepBodies(packed);
        if (packed && _board?.View != null)
        {
            _board.CloseView();
            HandOverHeld();
        }
        Board.Tick(World?.Time.TotalTime ?? 0.0);
    }

    // ms a frame the host spends making or dropping bodies, a big graph's come over a few frames
    private const double BodyBudgetMs = 3.0;

    // nodes of a packed graph carry no collider and no Grabbable. older saves only had them switched off, the
    // first frame after load drops those too. held cards are skipped, putting one down changes the child count
    // and runs this again - xlinka
    private void KeepBodies(bool packed)
    {
        int count = Slot.ChildCount;
        if (_bodiesPacked == packed && _bodiesCount == count)
            return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            foreach (var node in Nodes)
            {
                if (node.Slot is not { IsDestroyed: false } at)
                    continue;
                var grab = at.GetComponent<Grabbable>();
                if (packed ? grab == null && at.GetComponent<BoxCollider>() == null : ScriptGraphEditing.HasNodeBody(node))
                {
                    if (grab is { Scalable.Value: true })
                        grab.Scalable.Value = false;
                    continue;
                }
                if (!packed)
                {
                    ScriptGraphEditing.FitNodeBody(node);
                    if (at.GetComponent<Grabbable>() is { Scalable.Value: true } made)
                        made.Scalable.Value = false;
                }
                else if (!ScriptGraphEditing.DropNodeBody(node))
                {
                    continue;
                }
                // only reached after real work, nodes that are already right skip out above and dont eat into the budget
                if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= BodyBudgetMs)
                    return;
            }
        }
        _bodiesPacked = packed;
        _bodiesCount = count;
    }

    public override void OnDestroy()
    {
        if (_watched != null)
        {
            _watched.ActiveChanged -= OnActiveChanged;
            _watched.OnChildAdded -= OnChildrenChanged;
            _watched.OnChildRemoved -= OnChildrenChanged;
        }
        _watched = null;
        if (World is { } world && Open.TryGetValue(world, out var spaces))
        {
            lock (spaces)
                spaces.Remove(this);
        }
        _board?.CloseView();
        LetGo();
        base.OnDestroy();
    }

    // a grabbed node leaves the children and comes back on release, rebuild the list then. while one is held it's
    // checked every frame
    private void SortHeld()
    {
        foreach (var node in Board.NodeList)
        {
            if (IsHeldFromHere(node))
                _held.Add(node);
        }
        if (_held.Count == 0)
            return;
        HandOverHeld();
        _letGo.Clear();
        foreach (var node in _held)
        {
            if (!IsHeldFromHere(node))
                _letGo.Add(node);
        }
        foreach (var node in _letGo)
            _held.Remove(node);
    }
}
