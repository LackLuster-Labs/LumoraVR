// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

// every node call enters the graph's permission scope on the executing peer - xlinka
public sealed class ScriptContext : ScriptContextBase
{
    public World World { get; }

    public Slot? Self { get; private set; }

    internal List<User> UserScratch { get; } = new();

    internal List<Slot> HitScratch { get; } = new();

    internal List<User> PeopleScratch { get; } = new();

    // owned by ScriptScopedVariables, the scopes this script's variable paths resolved
    internal object? ScopeLookups;

    // cached slot searches, valid until the tree changes
    internal ScriptSearchCache Searches => _searches ??= new ScriptSearchCache();
    private ScriptSearchCache? _searches;

    public const int WarnRaysPerFrame = 512;
    public const int WarnMadePerSecond = 256;
    public const int WarnCopySlots = 1024;

    private double _madeWindow = double.NegativeInfinity;
    private int _madeInWindow;
    private ulong _castFrame = ulong.MaxValue;
    private int _castsInFrame;

    // web budget key. everything made under one user's byte shares a budget, world-made stuff shares one
    internal string WebRequester => "graph:" + (Group?.MadeInByte ?? Self?.ReferenceID.GetUserByte() ?? RefIDConstants.AUTHORITY_BYTE);

    // local user, null when there isn't one
    internal User? MachineUser => World.LocalUser is { IsDestroyed: false } user ? user : null;

    // null for a script run without a group
    internal ScriptNodeGroup? Group { get; set; }

    // user behind the running call so the events user, presser or grabber, kept across a Delay or an await
    // null when the event names no user. set as each event is raised
    public User? Cause
    {
        get => _cause;
        internal set
        {
            _cause = value;
            _acted = false;
        }
    }

    private User? _cause;

    // the flow came from the user's own input, not an event that only names them. kept across a Delay or await with the cause
    private bool _acted;

    private sealed record ActedFlow(User? By);

    internal void MarkActed() => _acted = true;

    internal bool ActedByThisPerson => _acted && _cause is { IsDestroyed: false } && ReferenceEquals(_cause, World.LocalUser);

    protected override object? FlowMark => _acted ? new ActedFlow(_cause) : _cause;

    internal void ResumeFlow(object? mark)
    {
        mark = Resume(mark);
        Cause = mark is ActedFlow acted ? acted.By : mark as User;
        _acted = mark is ActedFlow;
    }

    // guests get the fields writer as Cause so a graph can show it, but undo steps and haptics from the guests copy
    // stay its own
    // a run caused by another user could only route those to that user from the host
    internal void SetCause<T>(in T payload) where T : struct
    {
        Cause = typeof(T) == typeof(FieldChanged) && !World.IsAuthority
            ? null : Causes<T>.Read?.Invoke(payload);
        if (_handedActed)
        {
            _handedActed = false;
            _acted = Cause != null;
        }
    }

    // a signal from a flow the user set off by hand counts as theirs too, the sender sets this right before raising it
    // and the signal's cause keeps it
    private bool _handedActed;

    internal void HandActed(bool acted) => _handedActed = acted;

    internal bool IsActedFlow => _acted;

    // a waiting loop's next turn carries on its flow with nothing raised in between
    protected override void RestoreFlowMark(object? mark) => RestoreFlow(mark);

    // a Send Signal that waits, the word its receivers' flows start under and the one each runs in here
    internal int TakeWaitWord() => TakeFlowWord();

    internal int JoinWith(ScriptContext sender, int senderWord) => JoinFlow(sender, senderWord);

    internal void StartJoinedFlow(int word) => StartJoined(word);

    internal void EndJoinedFlow(int word, int senderWord) => EndJoined(word, senderWord);

    // snapshot of the flow's cause, put back after a nested call
    internal object? HoldFlow() => FlowMark;

    internal void RestoreFlow(object? held)
    {
        Cause = held is ActedFlow acted ? acted.By : held as User;
        _acted = held is ActedFlow;
    }

    private ScriptUndoRecorder? _undo;

    internal ScriptUndoRecorder Undo => _undo ??= new ScriptUndoRecorder(this);

    // builds the cause getter on the compile worker so the first event of that payload doesn't pay for it
    internal static void WarmCause(Type payload)
    {
        if (payload.IsValueType)
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Causes<>).MakeGenericType(payload).TypeHandle);
    }

    private static class Causes<T> where T : struct
    {
        // first User property through a getter cached per payload type, every update and press calls this
        public static readonly Func<T, User?>? Read = Make();

        private static Func<T, User?>? Make()
        {
            var property = Array.Find(typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance),
                static property => property.PropertyType == typeof(User) && property.GetIndexParameters().Length == 0);
            if (property?.GetMethod == null)
                return null;
            try
            {
                var payload = System.Linq.Expressions.Expression.Parameter(typeof(T), "payload");
                return System.Linq.Expressions.Expression.Lambda<Func<T, User?>>(
                    System.Linq.Expressions.Expression.Property(payload, property), payload).Compile();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or PlatformNotSupportedException)
            {
                return payload => property.GetValue(payload) as User;
            }
        }
    }

    // wraps every scheduler call. a batch the call left open closes when it ends
    internal void BeginCall()
    {
        Cause = null;
        _undo?.CloseAll();
    }

    internal void EndCall()
    {
        _undo?.CloseAll();
        Cause = null;
    }

    // destroyed mid-call the group dies under the running flow ffs, deferred to return, re-checked as the same writer -xlinka
    private Slot? _ownDestroy;
    private bool _ownDestroyKeepsAssets;

    internal void DestroyOwn(Slot slot, bool keepAssets)
    {
        if (Group == null)
            throw new UnauthorizedAccessException("a script cannot destroy the slot it runs on");
        if (_ownDestroy is { IsDestroyed: false } asked && (ReferenceEquals(asked, slot) || slot.IsDescendantOf(asked)))
            return;
        _ownDestroy = slot;
        _ownDestroyKeepsAssets = keepAssets;
    }

    internal bool HasOwnDestroy => _ownDestroy != null;

    // runs as the scheduler's call returns
    internal void RunOwnDestroy()
    {
        var slot = _ownDestroy;
        if (slot == null)
            return;
        _ownDestroy = null;
        if (slot.IsDestroyed)
            return;
        bool entered = EnterWholeCall(out var mark);
        try
        {
            if (_ownDestroyKeepsAssets)
            {
                ScriptSlotWrites.DestroyOwnKeepingAssets(this, slot);
            }
            else
            {
                ScriptWrites.CheckDestroy(this, slot, own: true);
                slot.Destroy();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            Warn(ScriptWarning.Fault, $"its own slot was not destroyed: {ex.Message}");
        }
        finally
        {
            LeaveWholeCall(entered, mark);
        }
    }

    public ScriptContext(World world, Slot? self = null)
    {
        World = world;
        Self = self;
        Actor = ScriptPrincipal.Of(this, self);
    }

    // what the gate checks this graph as, a graph principal plus its slot so its own worn or held object still counts
    // as its own
    internal ScriptPrincipal Actor { get; private set; }

    internal void Rehome(Slot? self)
    {
        Self = self;
        Actor = ScriptPrincipal.Of(this, self);
    }

    public override double Now => World.Time.TotalTime;

    public override ulong Frame => World.Time.UpdateIndex;

    private const int MaxLoggedName = 80;
    private const int MaxLoggedText = 400;

    // names and fault texts are whatever a builder typed, so a script's warning is one line and cut short -xlinka
    protected override void WriteWarning(string text)
        => LumoraLogger.Warn($"Loom {OneLine(Self?.Name.Value, MaxLoggedName)} under '{OneLine(Self?.Parent?.Name.Value, MaxLoggedName)}' in "
            + $"'{OneLine(World.Name, MaxLoggedName)}': {OneLine(text, MaxLoggedText)}");

    private static string OneLine(string? text, int most)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        return (text.Length > most ? text[..most] + "..." : text).ReplaceLineEndings(" ");
    }

    protected override IDisposable? EnterCall(NodeOverload overload)
    {
        if (World.DataModelPermissions == null)
            return null;
        if (Lumora.Warden.PermissionEngine.IsActingAs(Actor))
            return null;
        _callMarks.Add(Lumora.Warden.PermissionEngine.SetActor(Actor));
        return _leaveCall ??= new LeaveCall(_callMarks);
    }

    // pair with LeaveWholeCall. false when there is no gate
    internal bool EnterWholeCall(out Lumora.Warden.PermissionEngine.ActorMark mark)
    {
        mark = default;
        if (World.DataModelPermissions == null)
            return false;
        mark = Lumora.Warden.PermissionEngine.SetActor(Actor);
        return true;
    }

    internal static void LeaveWholeCall(bool entered, in Lumora.Warden.PermissionEngine.ActorMark mark)
    {
        if (entered)
            Lumora.Warden.PermissionEngine.Restore(mark);
    }

    private readonly List<Lumora.Warden.PermissionEngine.ActorMark> _callMarks = new();
    private LeaveCall? _leaveCall;

    private sealed class LeaveCall : IDisposable
    {
        private readonly List<Lumora.Warden.PermissionEngine.ActorMark> _marks;

        public LeaveCall(List<Lumora.Warden.PermissionEngine.ActorMark> marks) => _marks = marks;

        public void Dispose()
        {
            int last = _marks.Count - 1;
            if (last < 0)
                return;
            Lumora.Warden.PermissionEngine.Restore(_marks[last]);
            _marks.RemoveAt(last);
        }
    }

    internal IDisposable? EnterWriter() => World.DataModelPermissions?.EnterActor(Actor);

    protected override void CallScriptFunction(CallTicket ticket, object? target, string function, FunctionSignature signature,
        object?[] arguments)
        => ScriptFunctionCalls.Start(this, ticket, target, function, signature, arguments);

    protected override object?[]? CallMethod(object? target, string? method, FunctionSignature signature, object?[] arguments)
        => ScriptMethodCalls.Call(this, target, method, signature, arguments);

    protected override object?[]? RunScriptFunction(object? target, string? function, FunctionSignature signature, object?[] arguments, bool byPlace)
        => ScriptFunctionCalls.Run(this, target, function, signature, arguments, byPlace);

    protected override ScriptFunctionCall? OpenFunction(ScriptFunctionRef? function, FunctionSignature shape)
        => ScriptFunctionCalls.Open(this, function, shape);

    protected override void TellOnCard(string nodeId, string message) => Tell(nodeId, message);

    internal void Tell(string nodeId, string message) => Group?.Current.Runtime?.Tell(nodeId, message, Now);

    protected override void StartMethod(CallTicket ticket, object? target, string? method, FunctionSignature signature, object?[] arguments)
        => ScriptMethodCalls.Start(this, ticket, target, method, signature, arguments);

    // shared Once, Toggle and Latch keep their bool as a synced value on the nodes' object, every machine reads the
    // last write and it saves with the object
    // with no object it's local to this run
    internal const string FlagPrefix = "flow:";

    protected override bool ReadSharedFlag(string node)
    {
        if (Self is not { IsDestroyed: false } home)
            return base.ReadSharedFlag(node);
        foreach (var component in home.Components)
        {
            if (component is ScriptObjectState { IsDestroyed: false } state && state.TryReadSynced(FlagPrefix + node, out bool held))
                return held;
        }
        return false;
    }

    protected override void WriteSharedFlag(string node, bool value)
    {
        if (Self is not { IsDestroyed: false } home)
        {
            base.WriteSharedFlag(node, value);
            return;
        }
        ScriptObjectState.Of(home).WriteSynced(FlagPrefix + node, ScriptSynced.TypeName<bool>(), value ? "true" : "false");
    }

    // a Stopwatch lives on its node's slot, any machine whose graph may write there starts, stops and resets it and every
    // machine reads it. with no node to keep it on it's local to this run
    protected override void StopwatchDo(string node, int what)
    {
        if (StopwatchSlot(node) is not { } slot)
        {
            base.StopwatchDo(node, what);
            return;
        }
        // one machine makes it, the one that makes the nodes' drive links, so two starting it in one frame can't make
        // two. elsewhere an act before it has arrived does nothing, the maker's own act still reaches everyone
        var watch = ScriptStopwatch.On(slot);
        if (watch == null)
        {
            if (Group is not { } group || !ScriptDriveLinks.MakesLink(group, slot) || ScriptWrites.RefusalFor(this, group.NodeOf(node)!.Enabled) != null)
                return;
            watch = ScriptStopwatch.Of(slot);
        }
        else if (ScriptWrites.RefusalFor(this, watch.Watch) != null)
        {
            return;
        }
        switch (what)
        {
            case 0:
                if (!watch.Watch.IsPlaying)
                    watch.Watch.Resume();
                break;
            case 1:
                if (watch.Watch.IsPlaying)
                    watch.Watch.Pause();
                break;
            default:
                watch.Watch.Position = 0f;
                break;
        }
    }

    protected override double StopwatchTime(string node)
        => StopwatchSlot(node) is not { } slot ? base.StopwatchTime(node) : ScriptStopwatch.On(slot)?.Watch.Position ?? 0.0;

    protected override bool StopwatchRunning(string node)
        => StopwatchSlot(node) is not { } slot ? base.StopwatchRunning(node) : ScriptStopwatch.On(slot)?.Watch.IsPlaying == true;

    // the maker puts every shared stopwatch on its node as the group starts, so another machine's first act finds it
    internal void MakeStopwatches(CompileResult compiled)
    {
        if (Group is not { } group || compiled.Stopwatches.Count == 0)
            return;
        using var writer = EnterWriter();
        foreach (string node in compiled.Stopwatches)
        {
            if (StopwatchSlot(node) is not { } slot || ScriptStopwatch.On(slot) != null || !ScriptDriveLinks.MakesLink(group, slot)
                || ScriptWrites.RefusalFor(this, group.NodeOf(node)!.Enabled) != null)
                continue;
            ScriptStopwatch.Of(slot);
        }
    }

    private Slot? StopwatchSlot(string node)
        => Group?.NodeOf(node) is { IsDestroyed: false, Slot: { IsDestroyed: false } slot } ? slot : null;

    // destroyed slots, components, fields and users read as nothing, except this call's Cause user. closed worlds too
    protected override bool IsGone(object value)
        => value is User user ? user.IsDestroyed && !ReferenceEquals(user, Cause)
            : value is IWorldElement { IsDestroyed: true } || value is ScriptWorld { IsGone: true }
                || (value is Networking.Sync.SyncElement element && OwnerGone(element));

    protected override string GoneWords(string port, object value)
        => value is User ? $"the {port} has left" : value is ScriptWorld ? $"the {port} is closed" : $"the {port} is gone";

    // a destroyed components fields stay up till end of frame and read as alive ffs, check the holder too
    private static bool OwnerGone(Networking.Sync.SyncElement element)
    {
        var owner = element.Parent;
        for (int depth = 0; owner is Networking.Sync.SyncElement member && depth < 8; depth++)
            owner = member.Parent;
        return owner is { IsDestroyed: true };
    }

    // Tree reads invalidate on slot/component add, remove, move or reorder, names and tags
    protected override long TreeStamp => ((long)Slot.StructureEpoch << 32) | (uint)Slot.LabelEpoch;

    // Field reads invalidate on the fields version, MaxValue once its gone
    protected override ulong? FieldStamp(object field)
        => (field as Networking.Sync.SyncElement ?? (field as IFieldView)?.Member) is { } element
            ? (element.IsDestroyed || field is IField { IsDestroyed: true } ? ulong.MaxValue : element.Version)
            : null;

    internal bool MayUse(Capability capability) => AllowsCapability(capability);

    internal bool IsMachineUser(User? user) => user is { IsDestroyed: false } && ReferenceEquals(user, World.LocalUser);

    // true when the call has no cause or the cause is the local user
    // an event every machine hears runs every copy, only the cause's machine acts
    internal bool CausedHere => Cause == null || ReferenceEquals(Cause, MachineUser);

    // actions on the user here run as that user, like own movement
    internal IDisposable? AsSelf(User user) => World.DataModelPermissions?.EnterActor(user);

    // user-affecting nodes run on the target's machine inside role and locomotion rules, the host asks for the rest
    protected override bool AllowsCapability(Capability capability) => capability switch
    {
        Capability.Core or Capability.WorldRead or Capability.WorldWrite or Capability.WorldStructure
            or Capability.UsersRead or Capability.Physics or Capability.Audio or Capability.Events
            or Capability.Input or Capability.UsersAffect => true,
        // links allowed for every script, each request still needs the sending machine's user to approve its host
        Capability.Web => true,
        _ => false,
    };

    internal void CountCast()
    {
        ulong frame = World.Time.UpdateIndex;
        if (frame != _castFrame)
        {
            _castFrame = frame;
            _castsInFrame = 0;
        }
        if (++_castsInFrame == WarnRaysPerFrame + 1)
            Warn(ScriptWarning.Rays, $"more than {WarnRaysPerFrame} rays in one frame");
    }

    internal void ReserveMade(int count)
    {
        double now = Now;
        if (now - _madeWindow >= 1.0)
        {
            _madeWindow = now;
            _madeInWindow = 0;
        }
        if (_madeInWindow <= WarnMadePerSecond && _madeInWindow + count > WarnMadePerSecond)
            Warn(ScriptWarning.SlotsMade, $"more than {WarnMadePerSecond} slots made in a second");
        if (count > WarnCopySlots)
            Warn(ScriptWarning.Copy, $"one copy of {count:N0} slots");
    }

    internal void Made(int count) => _madeInWindow += count;

    // For Each sources = session users, a slots children or search results, same read rules as the user and slot
    // nodes
    // a slot the script cant see has no children
    protected override int EachCount(EachSource source, object? of) => source switch
    {
        EachSource.Users when AllowsCapability(Capability.UsersRead) => ScriptReads.Users(this).Count,
        EachSource.Children when AllowsCapability(Capability.WorldRead) && of is Slot slot && ScriptReads.Visible(this, slot) => slot.ChildCount,
        EachSource.OverlapSphere or EachSource.OverlapBox when of is Found found => found.Slots.Count,
        _ => 0,
    };

    // snapshot the search once at loop start and hold it for the call - xlinka
    private sealed class Found
    {
        public readonly List<Slot> Slots = new();
    }

    protected override object? EachQuery(EachSource source, ReadOnlySpan<float> query)
    {
        if (!AllowsCapability(Capability.Physics))
            return null;
        var found = new Found();
        switch (source)
        {
            case EachSource.OverlapSphere:
                ScriptPhysics.SearchSphere(this, new float3(query[0], query[1], query[2]), query[3], found.Slots);
                break;
            case EachSource.OverlapBox:
                ScriptPhysics.SearchBox(this, new float3(query[0], query[1], query[2]), new float3(query[3], query[4], query[5]),
                    new floatQ(query[6], query[7], query[8], query[9]), found.Slots);
                break;
            default:
                return null;
        }
        return found;
    }

    protected override object? EachItem(EachSource source, object? of, int index)
    {
        if (index < 0)
            return null;
        switch (source)
        {
            case EachSource.Users when AllowsCapability(Capability.UsersRead):
                var users = ScriptReads.Users(this);
                return index < users.Count ? users[index] : null;
            case EachSource.Children when AllowsCapability(Capability.WorldRead) && of is Slot slot && ScriptReads.Visible(this, slot):
                var children = slot.Children;
                var child = index < children.Count ? children[index] : null;
                return ScriptReads.Visible(this, child) ? child : null;
            case EachSource.OverlapSphere or EachSource.OverlapBox when of is Found found:
                var hit = index < found.Slots.Count ? found.Slots[index] : null;
                return ScriptReads.Visible(this, hit) ? hit : null;
            default:
                return null;
        }
    }
}
