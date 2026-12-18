// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

// groups come from wires on each peer and never save or sync, Fires picks which peer runs each event. the old
// run keeps going while a worker compiles, home off pauses values flows and waits, new groups wait for on - xlinka
public sealed class ScriptNodeGroup : NodeBoard
{
    private static int _serials;

    private readonly ScriptNodeGroups _owner;
    private readonly List<ScriptGraphNode> _members = new();
    private readonly List<Handover> _handed = new();
    private ScriptNodeGroup? _takenBy;
    private bool _dissolved;
    private Slot? _home;

    private ScriptGroupRuntime? _runtime;
    private ScriptGraph? _runningGraph;
    private IReadOnlyDictionary<string, ScriptGraphNode>? _runNodes;
    private string _running = string.Empty;
    private string? _lastFault;
    private bool _switchedOff;
    private bool _refused;

    private System.Threading.Tasks.Task<CompileResult>? _compiling;
    private string? _compilingHash;
    private ScriptGroupRuntime? _linkedFor;

    // hash of the graph the host allowed to check joins this session, any edit revokes it
    // host's copy only, never synced or saved, so every session starts with no checks on -xlinka
    private string? _checksJoinsFor;

    private readonly record struct Handover(ScriptGroupRuntime Runtime, bool Owned);

    internal ScriptNodeGroup(ScriptNodeGroups owner)
    {
        _owner = owner;
        Serial = System.Threading.Interlocked.Increment(ref _serials);
    }

    internal int Serial { get; }

    public override World? World => _owner.World;

    public override Slot? Frame => _owner.Frame;

    public override GraphKind Kind => GraphKind.Script;

    public override bool IsDestroyed => _dissolved;

    public override IEnumerable<ScriptGraphNode> Nodes => _members;

    public IReadOnlyList<ScriptGraphNode> Members => _members;

    public override bool IsShown => !_dissolved && NodeList.Count > 0;

    // the slot the group's off root nodes share, or the first node's own slot when none sit on an object
    // This Object reads it and events without a source of their own listen on it - xlinka
    public Slot? Slot => _home;

    // the home this group is filed under in the world's index, only the index writes it
    internal Slot? IndexedHome;

    // this group, or whichever took over after it dissolved
    internal ScriptNodeGroup Current
    {
        get
        {
            var at = this;
            while (at._dissolved && at._takenBy is { } next)
                at = next;
            return at;
        }
    }

    protected override ulong PhaseSeed => (ulong)Serial;

    internal override ScriptGroupRuntime? Runtime => _runtime;

    public bool IsRunning => _runtime is { CanRun: true };

    // its object on, not checked yet or checked clean and compiling, nothing refused. one with problems, nothing to run
    // or waiting on its object counts as settled - xlinka
    internal bool StartPending
        => !_dissolved && _members.Count > 0 && _runtime == null && !IsPaused && !_refused && (!IsChecked || (!HasProblems && HasWork(LastCompile)));

    // home off, no event starts a flow and nothing updates or drives, but what was already waiting still comes due on
    // time like a Delay - xlinka
    public bool IsPaused => _dissolved || _home is not { IsActive: true };

    // needs the group on, the node's own slot on and the node enabled. lifecycle events always get through
    internal bool Hears(string runId, Type payload)
        => ScriptLifecycle.RunsWhileOff(payload) || (!IsPaused && NodeLive(runId));

    internal bool NodeLive(string runId)
        => NodeOf(runId) is not { } node || (!node.IsDestroyed && node.Enabled.Value && node.Slot is { IsActive: true });

    internal ScriptGraphNode? NodeOf(string runId)
    {
        if (_runNodes != null && _runNodes.TryGetValue(runId, out var node))
            return node;
        foreach (var member in _members)
        {
            if (member.RunId == runId)
                return member;
        }
        return null;
    }

    // local status text for the inspector and Diagnostic
    public string Status { get; private set; } = string.Empty;

    public int Refusals => _runtime?.Runner.Context.RefusalCount ?? 0;

    public string? LastRefusal => _runtime?.Runner.Context.LastRefusal;

    protected override bool Shows(ScriptGraphNode node)
        => !node.Packed.Value && node.Slot is { IsDestroyed: false, IsActive: true };

    protected override void AfterCheck(GraphCheck result) => Reconcile();

    internal void SetMembers(List<ScriptGraphNode> nodes)
    {
        _personByteKnown = false;
        _members.Clear();
        _members.AddRange(nodes);
        foreach (var node in _members)
            node.AssignGroup(this);
        NodesChanged();
    }

    // fresh nodes joining, sorted by id. members stay in id order like a regroup leaves them, a spawner's new ids sort
    // last so this is nearly always just an append - xlinka
    internal void AddMembers(List<ScriptGraphNode> added)
    {
        if (added.Count == 0)
            return;
        _personByteKnown = false;
        int before = _members.Count;
        _members.AddRange(added);
        if (before > 0 && _members[before - 1].ReferenceID.CompareTo(added[0].ReferenceID) > 0)
            _members.Sort(static (a, b) => a.ReferenceID.CompareTo(b.ReferenceID));
        foreach (var node in added)
            node.AssignGroup(this);
        NodesChanged();
    }

    internal void TakesOverFrom(ScriptNodeGroup other)
    {
        if (other._runtime is not { } runtime)
            return;
        foreach (var handed in _handed)
        {
            if (ReferenceEquals(handed.Runtime, runtime))
                return;
        }
        _handed.Add(new Handover(runtime, false));
        other._takenBy ??= this;
    }

    private void OwnHanded(ScriptGroupRuntime runtime)
    {
        for (int i = 0; i < _handed.Count; i++)
        {
            if (ReferenceEquals(_handed[i].Runtime, runtime))
                _handed[i] = new Handover(runtime, true);
        }
    }

    // nodes may already be in another group, their drive links stay for that one to keep or release
    internal void Dissolve()
    {
        if (_dissolved)
            return;
        _dissolved = true;
        CloseView();
        _members.Clear();
        _personByteKnown = false;
        // a group taking over reads the stored values first, then stops this runtime
        var runtime = _runtime;
        _runtime = null;
        _runningGraph = null;
        if (runtime != null)
        {
            if (_takenBy is { IsDestroyed: false } taker)
                taker.OwnHanded(runtime);
            else if (!runtime.EndAfterLastCalls())
                runtime.Dispose();
        }
        foreach (var handed in _handed)
        {
            if (handed.Owned)
                handed.Runtime.Dispose();
        }
        _handed.Clear();
    }

    // a node at the world root never drags the home there, saves can have every browser node at the root and wiring one
    // in would move This Object onto its slot. a graph wholly at the root keeps its lowest id nodes slot - xlinka
    internal void UpdateHome()
    {
        Slot? common = null;
        foreach (var node in _members)
        {
            if (node.Place is not { IsDestroyed: false, IsRootSlot: false } at)
                continue;
            common = common == null ? at : Common(common, at);
            if (common == null)
                break;
        }
        _homeShared = common is { IsRootSlot: false };
        if (common == null || common.IsRootSlot)
            common = _members.Count > 0 ? _members[0].Slot : null;
        if (ReferenceEquals(common, _home))
            return;
        _home = common;
        _runtime?.Rehome(common);
    }

    // home came from the nodes' shared slot rather than the first node's own, so joining nodes only ever narrow it
    private bool _homeShared;

    // the shared slot of what was there and what joined is the shared slot of the lot, no need to walk every member
    internal void UpdateHomeAdding(List<ScriptGraphNode> added)
    {
        if (!_homeShared || _home is not { IsDestroyed: false, IsRootSlot: false } home)
        {
            UpdateHome();
            return;
        }
        Slot? common = home;
        foreach (var node in added)
        {
            if (node.Place is not { IsDestroyed: false, IsRootSlot: false } at)
                continue;
            common = Common(common, at);
            if (common == null)
                break;
        }
        if (common is not { IsRootSlot: false })
        {
            UpdateHome();
            return;
        }
        if (ReferenceEquals(common, _home))
            return;
        _home = common;
        _runtime?.Rehome(common);
    }

    private static Slot? Common(Slot a, Slot b)
    {
        for (var at = a; at != null; at = at.Parent)
        {
            if (ReferenceEquals(at, b) || b.IsDescendantOf(at))
                return at;
        }
        return null;
    }

    // home slot toggled since the last check
    internal void KeepSwitch()
    {
        bool off = _home is not { IsActive: true };
        if (off == _switchedOff)
            return;
        _switchedOff = off;
        // a graph that waited switched off went unpolled, a change made meanwhile has it checked before it starts
        if (!off && _runtime == null && World is { } world)
            PollNow(world.Time.TotalTime);
        Reconcile();
    }

    // dormant graphs cant run till switched on, polling and hashing them is world sized work for nothing - xlinka
    protected override bool Polls => !(IsPaused && _runtime == null && _handed.Count == 0 && CheckCount > 0);

    // every member reports its edits here, see ScriptGraphNode.Edited
    protected override bool CountsEdits => true;

    // the timed sweep only ever finds a card coming out or going, which can't happen while every node is packed. a
    // node unpacking or joining marks the list stale and that sweep looks again - xlinka
    private bool _anyUnpacked = true;

    protected override bool SweepsOnTime => _anyUnpacked;

    protected override void BeforeList()
    {
        bool any = false;
        foreach (var node in _members)
        {
            if (!node.Packed.Value)
            {
                any = true;
                break;
            }
        }
        _anyUnpacked = any;
    }

    public void Reconcile()
    {
        var world = World;
        if (world == null || _dissolved)
            return;
        KeepRunning();
        if (world.IsAuthority)
            KeepClipsWarm(IsRunning);
        KeepDriveLinks();
    }

    // off with a run going, the run stays and pauses. off with none it waits so something hidden since load costs no
    // compile and no instance till its first shown, and its On Start comes then -xlinka
    private void KeepRunning()
    {
        if (_home != null && Lumora.Core.Components.UndoGraveyard.Holds(_home))
        {
            Deleted();
            return;
        }
        if (IsPaused && _runtime == null && _handed.Count == 0)
        {
            SetStatus(WaitsToStart);
            return;
        }
        if (!IsChecked)
            return;
        if (!HasProblems && LastBuild is { } live)
        {
            if (!HasWork(LastCompile))
            {
                Halt(NothingToRun);
                return;
            }
            var bindings = new object?[live.Bindings.Count];
            for (int i = 0; i < bindings.Length; i++)
                bindings[i] = live.Bindings[i];
            Run(live, bindings, "running");
            return;
        }
        SetStatus(_runtime != null ? "running the last good nodes; these have problems" : "the nodes have problems");
    }

    private void Run(ScriptGraphBuild live, object?[] bindings, string status)
    {
        var graph = live.Graph;
        if (_runtime != null && SameGraph(graph) && SameBindings(_runtime.Bindings, bindings))
        {
            _runNodes = live.Nodes;
            _running = status;
            SetStatus(RunningStatus());
            ReleaseHanded();
            return;
        }
        Start(live, bindings, status);
    }

    private const string NothingToRun = "nothing to run yet: no event in these nodes";

    private static string WaitsToStart => "Loom.Status.WaitsToStart".AsLocale("waits for its object to be switched on").Resolve();

    private static string PausedOff => "Loom.Status.Paused".AsLocale("paused while its object is switched off").Resolve();

    private static string WasDeleted => "Loom.Status.Deleted".AsLocale("its object was deleted").Resolve();

    // parked by a delete counts as destroyed here, its On Before Destroy flows get their last calls and if an undo brings
    // it back its a new life, On Start and all - xlinka
    private void Deleted()
    {
        foreach (var node in _members)
            ScriptLifecycle.Forget(node);
        _runtime?.Going();
        if (_runtime is { } going && going.EndAfterLastCalls())
        {
            _runtime = null;
            _runningGraph = null;
            SetStatus(WasDeleted);
            return;
        }
        Halt(WasDeleted);
    }

    // an event, a drive, a Display that computes its own value or a Function another group can call. a Pulse or a
    // Display fed by an event only ever shows what an event did - xlinka
    private static bool HasWork(CompileResult? compiled)
    {
        if (compiled == null || compiled.Events.Count > 0 || compiled.Drives.Count > 0 || compiled.Functions.Count > 0)
            return true;
        foreach (var display in compiled.Displays)
        {
            if (display.Refreshed)
                return true;
        }
        return false;
    }

    private bool SameGraph(ScriptGraph graph)
        => ReferenceEquals(graph, _runningGraph) || _runtime!.GraphHash == HashOf(graph);

    // the check already compiled the checked graph on its worker and the result carries its hash, hashing it again
    // here serialised the whole graph on the world thread for nothing - xlinka
    private string HashOf(ScriptGraph graph)
        => LastCompile is { } checkedOne && ReferenceEquals(LastBuild?.Graph, graph) ? checkedOne.GraphHash : graph.ComputeHash();

    private void Start(ScriptGraphBuild live, object?[] bindings, string status)
    {
        var graph = live.Graph;
        if (CompiledNow(graph, out bool cached) is not { } compiled)
        {
            if (_runtime == null)
                SetStatus("compiling");
            return;
        }
        foreach (var error in compiled.Errors)
        {
            if (error.NeedsNewerBuild)
            {
                _refused = true;
                StopRuntime();
                SetStatus("this machine needs a newer build to run it: " + error.Message);
                return;
            }
        }
        var previous = _runtime;
        ScriptGroupRuntime next;
        _runNodes = live.Nodes;
        try
        {
            next = ScriptGroupRuntime.Start(this, compiled, cached, bindings);
        }
        catch (Exception ex)
        {
            if (ex is not (ScriptLinkException or ScriptLimitException or Lumora.Wasm.WasmException))
                LumoraLogger.Warn($"Loom group on {_home?.Name.Value}: failed to start: {ex}");

            // new nodes that fail leave the last good run going
            if (previous is { CanRun: true })
            {
                SetStatus("these nodes were refused, still running the last ones: " + ex.Message);
            }
            else
            {
                _refused = true;
                StopRuntime();
                SetStatus(ex.Message);
            }
            return;
        }

        _refused = false;
        _runtime = next;
        _runningGraph = graph;
        GiveSyncedStore();
        // read before the old runtime goes, a disposed one never reads as running so a live swap would look fresh
        bool swapped = previous is { CanRun: true };
        if (swapped)
        {
            next.Runner.Instance.AdoptStoredValues(previous!.Runner.Instance);
            next.Runner.Instance.AdoptFlowState(previous.Runner.Instance);
        }
        previous?.Dispose();
        foreach (var handed in _handed)
        {
            if (handed.Runtime.IsDisposed)
                continue;
            next.Runner.Instance.AdoptStoredValues(handed.Runtime.Runner.Instance);
            // merged-in group, its pending awaits carry over here open sockets and all
            if (handed.Owned)
                next.Runner.Instance.AdoptAwaits(handed.Runtime.Runner.Instance);
        }
        swapped |= _handed.Count > 0;
        ReleaseHanded();
        RaiseStarts(next, swapped);
        if (!swapped && TakeJustCopied() && next.Runner.Instance.Handles(typeof(ObjectDuplicated)))
            next.Enqueue(runner => runner.Raise(new ObjectDuplicated()));
        _running = status;
        _lastFault = null;
        SetStatus(RunningStatus());
    }

    // each On Start once per life on this machine whenever its run begins. a node added to a running group starts as it
    // joins, a show or a regroup starts nothing again - xlinka
    private void RaiseStarts(ScriptGroupRuntime next, bool swapped)
    {
        foreach (var entry in next.Runner.Instance.Events)
        {
            if (entry.PayloadType != typeof(ScriptStarted))
                continue;
            if (NodeOf(entry.NodeId) is { } node ? !ScriptLifecycle.FirstStart(node) : swapped)
                continue;
            var id = entry.NodeId;
            next.Enqueue(runner => runner.Raise(id, new ScriptStarted()));
        }
        foreach (var entry in next.Runner.Instance.Events)
        {
            if (entry.PayloadType != typeof(ObjectLoaded) || NodeOf(entry.NodeId) is not { } node || !ScriptLifecycle.TakeLoaded(node))
                continue;
            var id = entry.NodeId;
            next.Enqueue(runner => runner.Raise(id, new ObjectLoaded()));
        }
    }

    private void ReleaseHanded()
    {
        foreach (var handed in _handed)
        {
            if (handed.Owned)
                handed.Runtime.Dispose();
        }
        _handed.Clear();
    }

    private bool TakeJustCopied()
    {
        bool any = false;
        foreach (var node in _members)
            any |= node.TakeJustCopied();
        return any;
    }

    private string RunningStatus()
    {
        string now = IsPaused ? PausedOff : _running;
        return _lastFault == null ? now : $"{now}, last fault: {_lastFault}";
    }

    private CompileResult? CompiledNow(ScriptGraph graph, out bool cached)
    {
        cached = false;
        string hash = HashOf(graph);
        if (_compiling != null && _compilingHash == hash)
        {
            if (!_compiling.IsCompleted)
                return null;
            var landed = _compiling.Result;
            _compiling = null;
            _compilingHash = null;
            return landed;
        }
        if (ScriptEnvironment.TryGetCached(hash, out var hit))
        {
            cached = true;
            return hit;
        }
        _compilingHash = hash;
        _compiling = ScriptEnvironment.CompileAsync(graph, hash);
        World!.Scripts.AwaitCompile(this, _compiling);
        return null;
    }

    private void Halt(string status)
    {
        StopRuntime();
        SetStatus(status);
    }

    private void StopRuntime()
    {
        var runtime = _runtime;
        _runtime = null;
        _runningGraph = null;
        runtime?.Dispose();
    }

    internal void RuntimeStopped(ScriptGroupRuntime runtime, string reason)
    {
        if (ReferenceEquals(runtime, _runtime))
            Halt(reason);
    }

    internal void RuntimeFaulted(ScriptGroupRuntime runtime, string reason)
    {
        if (!ReferenceEquals(runtime, _runtime))
            return;
        _lastFault = reason;
        SetStatus(RunningStatus());
    }

    private void SetStatus(string text) => Status = text;

    private static bool SameBindings(IReadOnlyList<object?> running, object?[] current)
    {
        if (running.Count != current.Length)
            return false;
        for (int i = 0; i < current.Length; i++)
        {
            if (!ReferenceEquals(ShaderPropertyFields.Unwrap(running[i]), current[i]))
                return false;
        }
        return true;
    }

    // while the group can run its clips stay loaded on every machine, see ScriptClipWarmer
    private void KeepClipsWarm(bool running)
    {
        if (_members.Count == 0 || World is not { IsAuthority: true } world)
            return;
        var clips = new List<IAssetProvider<AudioClip>>();
        if (running && _runtime != null)
        {
            foreach (var bound in _runtime.Bindings)
            {
                if (bound is IAssetProvider<AudioClip> clip and Component { IsDestroyed: false, IsLocalElement: false } && !clips.Contains(clip))
                    clips.Add(clip);
            }
        }
        // nothing to warm and no warmer anywhere to clear, so no walk over every member's components
        if (clips.Count == 0 && ScriptClipWarmer.Live == 0)
            return;
        ScriptClipWarmer? warmer = null;
        List<ScriptClipWarmer>? extra = null;
        foreach (var node in _members)
        {
            if (node.Slot is not { IsDestroyed: false } slot)
                continue;
            foreach (var existing in slot.GetComponents<ScriptClipWarmer>())
            {
                if (warmer == null)
                    warmer = existing;
                else
                    (extra ??= new List<ScriptClipWarmer>()).Add(existing);
            }
        }
        if (clips.Count == 0 && warmer == null)
            return;

        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            if (extra != null)
            {
                foreach (var spare in extra)
                    spare.Destroy();
            }
            if (clips.Count == 0)
            {
                warmer!.Destroy();
                return;
            }
            if (warmer == null)
            {
                warmer = _members[0].Slot.AttachComponent<ScriptClipWarmer>();
                warmer.Persistent = false;
            }
            bool same = warmer.Clips.Count == clips.Count;
            for (int i = 0; same && i < clips.Count; i++)
                same = ReferenceEquals(warmer.Clips[i], clips[i]);
            if (!same)
            {
                warmer.Clips.Clear();
                foreach (var clip in clips)
                    warmer.Clips.Add(clip);
            }
        }
    }

    // drive links belong to their node and save with it, stopped or broken nodes leave the field held at its last value
    // each new run checks them against what it drives - xlinka
    private void KeepDriveLinks()
    {
        var world = World;
        if (world == null || _dissolved)
            return;
        var owner = _runtime is { CanRun: true } running ? running : null;
        if (ReferenceEquals(owner, _linkedFor))
            return;
        _linkedFor = owner;
        if (owner == null)
            return;
        if (ScriptDriveLinks.Reconcile(this, owner.Runner.Compiled, owner.Bindings, owner.Runner.Context) is { } refused)
            owner.Runner.Context.Warn(ScriptWarning.Fault, refused);
    }

    // local user pressing a Call card. the button only exists on the card, so it only counts while the card is out on this machine
    public static void Call(ScriptGraphNode node)
    {
        var world = node?.World;
        if (node == null || world == null || node.IsDestroyed || !node.IsShown || node.Group?.Runtime is not { CanRun: true } runtime)
            return;
        if (world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Touch) == false)
            return;
        runtime.EnqueueCall(world.LocalUser, node.RunId);
    }

    // the running group the host allowed to check joins, only while its graph hash still matches
    internal ScriptGroupRuntime? JoinCheck
        => _checksJoinsFor != null && !IsPaused && _runtime is { CanRun: true } runtime && runtime.GraphHash == _checksJoinsFor
            && runtime.Runner.Instance.Handles(typeof(JoinRequested))
            ? runtime : null;

    public bool ChecksJoins => JoinCheck != null;

    public bool CanCheckJoins => World is { IsAuthority: true } && _runtime is { CanRun: true } runtime
        && runtime.Runner.Instance.Handles(typeof(JoinRequested));

    public void ToggleJoinChecks()
    {
        if (!CanCheckJoins)
            return;
        if (_checksJoinsFor == _runtime!.GraphHash)
        {
            _checksJoinsFor = null;
            return;
        }
        _checksJoinsFor = _runtime.GraphHash;
        LumoraLogger.Log($"Loom group on {_home?.Name.Value}: checks joins this session");
    }

    // every node allocated in a byte matching who, tells a guest-made group apart from the host's own
    public bool AllMadeBy(Func<byte, bool> who)
    {
        foreach (var node in _members)
        {
            if (node.Slot is not { } slot || !who(slot.ReferenceID.GetUserByte()))
                return false;
        }
        return _members.Count > 0;
    }

    // every node in the user's allocation with no later foreign or flow edits, world bytes never count. worn graphs
    // must sit under their root, worn=false allows their own stuff elsewhere. carrying a graph grants nothing - xlinka
    internal bool IsOwnGraphOf(User person, bool worn = true)
    {
        if (World?.ReferenceController is not { } ids || _members.Count == 0)
            return false;
        bool Minted(in RefID id) => RefIDConstants.IsValidUserByte(id.GetUserByte()) && person.HoldsByte(id.GetUserByte()) && ids.BelowScriptFence(id);
        foreach (var node in _members)
        {
            if (node.TouchedByOthers || node.Slot is not { } slot || (worn && !ReferenceEquals(slot.ActiveUser, person))
                || !Minted(slot.ReferenceID) || !Minted(node.ReferenceID))
                return false;
        }
        return true;
    }

    // the worlds byte is the hosts too so on the host this only counts on what they wear, a world graph has to read as
    // the worlds not the hosts or every world could talk as whoever hosts it - xlinka
    internal bool IsWhollyMadeBy(User person)
    {
        if (World?.ReferenceController is not { } ids || _members.Count == 0)
            return false;
        bool Minted(in RefID id) => person.HoldsByte(id.GetUserByte()) && ids.BelowScriptFence(id);
        foreach (var node in _members)
        {
            if (node.TouchedByOthers || node.Slot is not { } slot || !Minted(slot.ReferenceID) || !Minted(node.ReferenceID))
                return false;
            if (!RefIDConstants.IsValidUserByte(slot.ReferenceID.GetUserByte()) && !ReferenceEquals(slot.ActiveUser, person))
                return false;
        }
        return true;
    }

    // world content, every node in the worlds byte and none of it on a person
    internal bool IsWorldsOwn
    {
        get
        {
            foreach (var node in _members)
            {
                if (node.Slot is not { } slot || slot.ReferenceID.GetUserByte() != RefIDConstants.AUTHORITY_BYTE
                    || node.ReferenceID.GetUserByte() != RefIDConstants.AUTHORITY_BYTE || slot.ActiveUserRoot != null)
                    return false;
            }
            return _members.Count > 0;
        }
    }

    // a guest cant add parts to the worlds things in a frozen world, so when the host starts a world graph that keeps
    // synced values it gives the graph its store up front and a guests press writes into that -xlinka
    private void GiveSyncedStore()
    {
        if (_home is not { IsDestroyed: false } home || home.World is not { IsAuthority: true } world
            || world.DataModelPermissions?.SocialLock != true || PersonByte != 0
            || home.GetComponent<Components.Scripting.ScriptObjectState>() != null)
            return;
        foreach (var node in _members)
        {
            if (node.NodeType.Value is "WriteSynced" or "RemoveSynced")
            {
                Components.Scripting.ScriptObjectState.Of(home);
                return;
            }
        }
    }

    // byte of the first node a persons game made, the node or the slot it stands on, 0 when the world made them all.
    // read on every write a graph makes so its kept till the members change, ids never change hands -xlinka
    private byte _personByte;
    private bool _personByteKnown;

    internal byte PersonByte
    {
        get
        {
            if (_personByteKnown)
                return _personByte;
            byte found = 0;
            foreach (var node in _members)
            {
                byte each = node.ReferenceID.GetUserByte();
                if (!RefIDConstants.IsValidUserByte(each) && node.Slot is { } slot)
                    each = slot.ReferenceID.GetUserByte();
                if (RefIDConstants.IsValidUserByte(each))
                {
                    found = each;
                    break;
                }
            }
            _personByte = found;
            _personByteKnown = true;
            return found;
        }
    }

    // allocation byte shared by every node here, null when they differ
    public byte? MadeInByte
    {
        get
        {
            byte? found = null;
            foreach (var node in _members)
            {
                if (node.Slot is not { } slot)
                    continue;
                byte each = slot.ReferenceID.GetUserByte();
                if (found == null)
                    found = each;
                else if (found != each)
                    return null;
            }
            return found;
        }
    }
}
