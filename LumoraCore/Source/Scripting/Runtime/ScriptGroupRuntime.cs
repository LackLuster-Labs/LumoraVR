// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// queue execution so scripts cannot inherit a touch control's permission scope
// every peer has a runtime, each event's Fires decides which peer runs it - xlinka
internal sealed class ScriptGroupRuntime : IDisposable
{
    public const int WarnQueue = 256;
    public const double DisplaySeconds = 0.1;

    // seconds a faulted node stays marked in the open graph after its last fault
    public const double FaultMarkSeconds = 8.0;
    private const int MaxFaultText = 90;

    private readonly Queue<Func<ScriptRunner, ScriptCallResult>> _queue = new();
    private readonly List<(int Timer, int Word, object? Mark)> _dueTimers = new();
    // a timer with no call word or flow mark runs the same way every time it comes due, one delegate each, not one a
    // frame. a delay in a loop that runs every frame made a closure a frame per graph - xlinka
    private Func<ScriptRunner, ScriptCallResult>?[] _plainTimers = Array.Empty<Func<ScriptRunner, ScriptCallResult>?>();

    private Func<ScriptRunner, ScriptCallResult> PlainTimer(int timer)
    {
        if ((uint)timer >= 4096)
            return runner => runner.RunTimer(timer, 0, null);
        if (_plainTimers.Length <= timer)
            Array.Resize(ref _plainTimers, System.Math.Max(timer + 1, _plainTimers.Length * 2));
        return _plainTimers[timer] ??= runner => runner.RunTimer(timer, 0, null);
    }
    private readonly List<TouchControl> _controls = new();
    private readonly List<(Slot Slot, ScriptEventEntry Entry)> _listeners = new();
    private readonly List<Slot> _watched = new();
    private readonly Dictionary<string, ScriptGraphNode> _shownNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Message, double At)> _faultMarks = new(StringComparer.Ordinal);
    private readonly List<(string NodeId, float Seconds, double Due, int Count)> _intervals = new();
    private readonly List<(string NodeId, Type Payload, ScriptGraphNode Node, bool Active)> _activation = new();
    private double _pausedAt = double.NaN;
    private double _nextDisplays = double.NegativeInfinity;
    private readonly double _displayPhase = (System.Threading.Interlocked.Increment(ref _started) & 7) / 8.0 * DisplaySeconds;
    private static int _started;
    private readonly Action<TouchControl, TouchResponse, TouchContact> _onResponded;
    private readonly Action<Slot, Component> _onComponentsChanged;
    private readonly ScriptEventSources _sources;
    private readonly long _memory;
    private readonly HashSet<User> _knownUsers = new();
    private readonly List<User> _userScratch = new();
    private readonly List<User> _pulseUsers = new();
    private ScriptPulseTally? _tally;
    private readonly bool _tracksUsers;
    private ScriptStartTogether? _gate;
    private bool _disposed;
    private int _due;
    private readonly List<Action> _lifeUndo = new();
    // object is going, On Before Destroy flows get queued then this run ends
    private bool _going;
    private bool _lastCalls;

    public ScriptNodeGroup Group { get; }
    public ScriptRunner Runner { get; }
    public string GraphHash { get; }
    public IReadOnlyList<object?> Bindings { get; }
    public bool WantsUpdate { get; }
    public bool WatchesConditions { get; }
    public ScriptRuntimeStats Stats { get; } = new();

    public int QueuedEvents => _queue.Count;

    public double FrameMs { get; set; }

    // events and replies queued when this frame's phase began run this frame. true when any are queued
    internal bool TakeDue()
    {
        _due = _queue.Count + Runner.Instance.WaitingAnswers;
        return _due > 0;
    }

    internal bool TryTakeDue()
    {
        if (_due <= 0 || !HasQueued)
            return false;
        _due--;
        return true;
    }

    private readonly ScriptDriveApplier? _drives;

    public bool IsDisposed => _disposed;

    // under a Start Together still waiting on the rest nothing runs yet, no queued event and no update. events keep
    // queueing and run once it lets go - xlinka
    public bool Held => _gate is { } gate && gate.Holds();

    // the nodes' slot moved, This Object and sourceless events follow it
    internal void Rehome(Slot? home)
    {
        if (_gate is not { Released: true })
            _gate = ScriptStartTogether.Above(home);
        Runner.Context.Rehome(home);
        if (!_disposed)
            Resubscribe();
    }

    public bool DrivesHere => _drives != null;

    public void ApplyDrives(double now) => _drives?.Apply(now);

    public long MemoryHeld => _memory;

    // a dissolved group is marked right away and torn down at end of frame, nothing runs in between
    public bool CanRun => !_disposed && !Runner.Stopped && (!Group.IsDestroyed || _lastCalls);

    // outlives its group for the On Before Destroy flows already queued, the scheduler ends it after this frame's calls
    public bool EndsAfterLastCalls => _lastCalls && !_disposed;

    // true when the run stays for its last calls, false with nothing changed when it has none and should end now
    internal bool EndAfterLastCalls()
    {
        if (_disposed || !_going || _queue.Count == 0)
            return false;
        _lastCalls = true;
        Unsubscribe();
        // only the queued calls, nothing a wait or an answer would carry on with
        Runner.Instance.StopAwaits();
        return true;
    }

    // await results wait in the instance behind queued events, a live graph swap hands unrun ones to the new one
    public bool HasQueued => _queue.Count > 0 || Runner.Instance.WaitingAnswers > 0;

    public ScriptEventSources Sources => _sources;

    public bool DisplaysDue(double now)
    {
        if (now < _nextDisplays)
            return false;
        if (Group.IsShown)
            return true;
        _nextDisplays = double.IsNegativeInfinity(_nextDisplays) ? now + _displayPhase : now + DisplaySeconds;
        return false;
    }

    // per exit, how many times flow left through it on this machine
    public int ReadTrace(int index) => Runner.Instance.ReadTrace(index);

    // by node id. not a fault, the graph carries on through the failed exit
    private readonly Dictionary<string, (string Message, double At)> _told = new(StringComparer.Ordinal);

    public void Tell(string nodeId, string message, double now) => _told[nodeId] = (message, now);

    public bool TryGetTold(string nodeId, double now, out string message)
    {
        message = string.Empty;
        if (!_told.TryGetValue(nodeId, out var told) || now - told.At > FaultMarkSeconds)
            return false;
        message = told.Message;
        return true;
    }

    // last fault message for a node, only while it's recent
    public bool TryGetFaultMark(string nodeId, double now, out string message)
    {
        message = string.Empty;
        if (!_faultMarks.TryGetValue(nodeId, out var mark) || now - mark.At > FaultMarkSeconds)
            return false;
        message = mark.Message;
        return true;
    }

    // world time
    public double LastFaultAt { get; private set; } = double.NegativeInfinity;

    public IEnumerable<(string NodeId, double At)> FaultsSince(double since)
    {
        foreach (var (id, mark) in _faultMarks)
        {
            if (mark.At > since)
                yield return (id, mark.At);
        }
    }

    private ScriptGroupRuntime(ScriptNodeGroup group, ScriptRunner runner, string graphHash, IReadOnlyList<object?> bindings, long memory)
    {
        Group = group;
        Runner = runner;
        GraphHash = graphHash;
        Bindings = bindings;
        _memory = memory;
        if (runner.Instance.HasDrives)
            _drives = new ScriptDriveApplier(this);
        if ((runner.Instance.Handles(typeof(UserJoined)) || runner.Instance.Handles(typeof(UserLeft))) && group.World is { } world)
        {
            _tracksUsers = true;
            world.GetAllUsers(_userScratch);
            foreach (var user in _userScratch)
            {
                if (!user.IsDestroyed)
                    _knownUsers.Add(user);
            }
        }
        WantsUpdate = runner.Instance.Handles(typeof(FrameTick));
        WatchesConditions = runner.Instance.Handles(typeof(ConditionCheck));
        double start = group.World?.Time.TotalTime ?? 0.0;
        foreach (var entry in runner.Instance.Events)
        {
            if (entry.IntervalSeconds > 0f)
                _intervals.Add((entry.NodeId, entry.IntervalSeconds, start + entry.IntervalSeconds, 0));
            if ((entry.PayloadType == typeof(ObjectActivated) || entry.PayloadType == typeof(ObjectDeactivated)) && group.NodeOf(entry.NodeId) is { } node)
                _activation.Add((entry.NodeId, entry.PayloadType, node, !node.IsDestroyed && node.Slot is { IsActive: true }));
        }
        if (group.IsPaused)
            _pausedAt = start;
        _gate = ScriptStartTogether.Above(group.Slot);
        if (_gate is { Released: true })
            _gate = null;
        _sources = new ScriptEventSources(this);
        _onResponded = OnResponded;
        _onComponentsChanged = (_, component) =>
        {
            if (component is TouchControl)
                HookControls();
        };
    }

    // shader properties are bound as themselves and run as the field type their port takes, see ShaderPropertyFields
    private static IReadOnlyList<object?> AsDeclared(CompileResult compiled, IReadOnlyList<object?> bindings)
    {
        object?[]? adapted = null;
        for (int i = 0; i < bindings.Count && i < compiled.Bindings.Count; i++)
        {
            var value = ShaderPropertyFields.Adapt(bindings[i], compiled.Bindings[i].Type.ClrType);
            if (ReferenceEquals(value, bindings[i]))
                continue;
            if (adapted == null)
            {
                adapted = new object?[bindings.Count];
                for (int j = 0; j < bindings.Count; j++)
                    adapted[j] = bindings[j];
            }
            adapted[i] = value;
        }
        return adapted ?? bindings;
    }

    public static ScriptGroupRuntime Start(ScriptNodeGroup group, CompileResult compiled, bool cached, IReadOnlyList<object?> bindings)
    {
        ScriptEnvironment.TryGetCompileRecord(compiled.GraphHash, out var record);
        bindings = AsDeclared(compiled, bindings);
        var runner = ScriptRunner.Start(group.World!, compiled, record, cached, bindings, self: group.Slot);
        runner.Context.Group = group;
        runner.Context.MakeStopwatches(compiled);
        long memory = runner.Instance.MemorySize;
        var runtime = new ScriptGroupRuntime(group, runner, runner.Compiled.GraphHash, bindings, memory);
        var stats = runtime.Stats;
        stats.Nodes = compiled.TagNodes.Count;
        stats.ModuleBytes = runner.Compiled.Module?.Length ?? 0;
        stats.CompileMs = runner.CompileMs;
        stats.CompileCached = runner.CompileCached;
        stats.LoadMs = runner.LoadMs;
        stats.StartedAt = group.World!.Time.TotalTime;
        runtime.Resubscribe();
        group.World!.Scripts.Add(runtime);
        return runtime;
    }

    public void Enqueue(Func<ScriptRunner, ScriptCallResult> call)
    {
        if (!CanRun)
            return;
        _queue.Enqueue(call);
        if (_queue.Count == WarnQueue + 1)
            Runner.Context.Warn(ScriptWarning.Queue, $"more than {WarnQueue} events waiting");
    }

    public Func<ScriptRunner, ScriptCallResult> Dequeue()
    {
        if (_queue.Count > 0)
            return _queue.Dequeue();
        if (!Runner.Instance.TryTakeAnswer(out var answer))
            return static _ => new ScriptCallResult(ScriptCallStatus.NoSuchEvent, null, "nothing waiting", 0);
        return runner => runner.RunAnswer(answer);
    }

    // due timers go after pending events. paused, sources keep contact state but drop events, Delays keep their due
    // times and periodic beats resume from where they froze - xlinka
    public void QueueDueTimers(double now)
    {
        if (!CanRun || _lastCalls)
            return;
        bool paused = Group.IsPaused;
        if (paused != !double.IsNaN(_pausedAt))
        {
            if (paused)
                _pausedAt = now;
            else
            {
                ShiftIntervals(now - _pausedAt);
                _pausedAt = double.NaN;
            }
        }
        _sources.PollTriggers(now);
        _sources.FollowBeams(now);
        _sources.PollSynced();
        _sources.PollStays();
        _sources.PollWorld();
        WatchActivation();
        if (_tracksUsers)
            WatchUsers();
        for (int i = 0; i < _intervals.Count && !paused; i++)
        {
            var (node, seconds, due, count) = _intervals[i];
            if (now < due)
                continue;
            int fired = count + 1;
            // a frame past the next beat restarts from now so theres no second fire a frame after the late one -xlinka
            double next = due + seconds;
            _intervals[i] = (node, seconds, next > now ? next : now + seconds, fired);
            Enqueue(runner => runner.Raise(node, new IntervalElapsed(fired)));
        }
        // a waiting loop or Send Signal another script let go of, an answer given up on, carries on here
        if (Runner.Instance.HasReadyTurns)
            Enqueue(static runner => runner.RunReadyTurns());
        if (Runner.Instance.PendingTimers == 0)
            return;
        _dueTimers.Clear();
        Runner.Instance.TakeDueTimers(now, _dueTimers);
        foreach (var (timer, word, mark) in _dueTimers)
            Enqueue(word == 0 && mark == null ? PlainTimer(timer) : runner => runner.RunTimer(timer, word, mark));
    }

    private void ShiftIntervals(double by)
    {
        if (!(by > 0.0))
            return;
        for (int i = 0; i < _intervals.Count; i++)
        {
            var (node, seconds, due, count) = _intervals[i];
            _intervals[i] = (node, seconds, due + by, count);
        }
    }

    // each On Activated / On Deactivated follows its own slot, starting from how it stood when this run began
    private void WatchActivation()
    {
        for (int i = 0; i < _activation.Count; i++)
        {
            var (id, payload, node, was) = _activation[i];
            bool now = !node.IsDestroyed && node.Slot is { IsActive: true };
            if (now == was)
                continue;
            _activation[i] = (id, payload, node, now);
            if (now && payload == typeof(ObjectActivated))
                Enqueue(runner => runner.Raise(id, new ObjectActivated()));
            else if (!now && payload == typeof(ObjectDeactivated))
                Enqueue(runner => runner.Raise(id, new ObjectDeactivated()));
        }
    }

    public void RecordFault(double now, in ScriptCallResult result)
    {
        if (result.NodeId != null)
        {
            string message = result.Message ?? result.Status.ToString();
            _faultMarks[result.NodeId] = (message.Length > MaxFaultText ? message[..(MaxFaultText - 3)] + "..." : message, now);
            LastFaultAt = now;
        }
        Group.RuntimeFaulted(this, result.ToString());
        Runner.Context.Warn(ScriptWarning.Fault, result.ToString());
    }

    private void Resubscribe()
    {
        Unsubscribe();
        var home = Group.Slot;
        if (_disposed || home == null || home.IsDestroyed)
            return;

        foreach (var entry in Runner.Instance.Events)
        {
            if (entry.PayloadType != typeof(ButtonPressed) && entry.PayloadType != typeof(ControlTouched)
                && !ScriptEventSources.IsPressStep(entry))
                continue;
            if (SourceOf(entry) is not { IsDestroyed: false } slot)
                continue;
            _listeners.Add((slot, entry));
            if (!_watched.Contains(slot))
                _watched.Add(slot);
        }
        for (int i = 0; i < _watched.Count; i++)
        {
            var slot = _watched[i];
            slot.OnComponentAdded += _onComponentsChanged;
            slot.OnComponentRemoved += _onComponentsChanged;
            foreach (var control in slot.GetComponents<TouchControl>())
                Hook(control);
        }
        _sources.Subscribe(Runner.Instance.Events, BoundSource);
        WatchGoing(home);
    }

    // On Before Destroy fires when the home or the node's own slot starts going, destroyed or parked for an undo
    private void WatchGoing(Slot home)
    {
        var slots = new List<Slot>();
        foreach (var entry in Runner.Instance.Events)
        {
            if (entry.PayloadType != typeof(ObjectDestroying))
                continue;
            if (!slots.Contains(home))
                slots.Add(home);
            if (Group.NodeOf(entry.NodeId)?.Slot is { IsDestroyed: false } own && !slots.Contains(own))
                slots.Add(own);
        }
        foreach (var slot in slots)
        {
            Action<Slot> destroyed = _ => Going();
            ReferenceEvent<Slot> moved = reference =>
            {
                if (!reference.IsInInitPhase && reference.Target is { } to && Lumora.Core.Components.UndoGraveyard.Holds(to))
                    Going();
            };
            slot.OnPrepareDestroy += destroyed;
            slot.ParentSlotRef.OnTargetChange += moved;
            _lifeUndo.Add(() =>
            {
                slot.OnPrepareDestroy -= destroyed;
                slot.ParentSlotRef.OnTargetChange -= moved;
            });
        }
    }

    internal void Going()
    {
        if (_going || _disposed || !CanRun)
            return;
        foreach (var entry in Runner.Instance.Events)
        {
            if (entry.PayloadType != typeof(ObjectDestroying))
                continue;
            _going = true;
            var id = entry.NodeId;
            Enqueue(runner => runner.Raise(id, new ObjectDestroying()));
        }
    }

    private void Hook(TouchControl control)
    {
        control.Responded += _onResponded;
        control.RespondedHere += _onResponded;
        _controls.Add(control);
    }

    private void Unhook(TouchControl control)
    {
        control.Responded -= _onResponded;
        control.RespondedHere -= _onResponded;
    }

    // re-hook controls only, restart every source and it re-fires enter for every bloody thing already in a trigger
    // or beam -xlinka
    private void HookControls()
    {
        foreach (var control in _controls)
            Unhook(control);
        _controls.Clear();
        if (_disposed)
            return;
        foreach (var slot in _watched)
        {
            if (slot.IsDestroyed)
                continue;
            foreach (var control in slot.GetComponents<TouchControl>())
                Hook(control);
        }
    }

    private void Unsubscribe()
    {
        foreach (var control in _controls)
            Unhook(control);
        _controls.Clear();
        for (int i = 0; i < _watched.Count; i++)
        {
            _watched[i].OnComponentAdded -= _onComponentsChanged;
            _watched[i].OnComponentRemoved -= _onComponentsChanged;
        }
        _watched.Clear();
        _listeners.Clear();
        _sources.Unsubscribe();
        foreach (var undo in _lifeUndo)
            undo();
        _lifeUndo.Clear();
    }

    // the bound source as is, the script's slot when unbound, null when the bound object didn't come back
    private object? BoundSource(ScriptEventEntry entry)
    {
        if (entry.SourceBinding == ScriptEventEntry.NoSource)
            return null;
        if (entry.SourceBinding < 0)
            return Group.Slot;
        var bound = entry.SourceBinding < Bindings.Count ? Bindings[entry.SourceBinding] : null;
        // a slot event gets the component's slot, a node naming another kind of source gets what is bound
        return bound is Component component && entry.Overload.Definition.SourceType == "slot" ? component.Slot : bound;
    }

    private Slot? SourceOf(ScriptEventEntry entry)
    {
        if (entry.SourceBinding == ScriptEventEntry.NoSource)
            return null;
        if (entry.SourceBinding < 0)
            return Group.Slot;
        var bound = entry.SourceBinding < Bindings.Count ? Bindings[entry.SourceBinding] : null;
        return bound switch
        {
            Slot slot => slot,
            Component component => component.Slot,
            _ => null,
        };
    }

    // a failing Display shows on its own card and isn't counted against the script
    public void PublishDisplays(double now)
    {
        _nextDisplays = now + DisplaySeconds;
        _shownNodes.Clear();
        foreach (var node in Group.Nodes)
            _shownNodes[node.RunId] = node;

        var instance = Runner.Instance;
        foreach (var entry in Runner.Compiled.Displays)
        {
            if (!_shownNodes.TryGetValue(entry.NodeId, out var node))
                continue;
            string text;
            if (entry.CountsRuns)
            {
                int runs = instance.ReadVariable(entry.NodeId) is int counted ? counted : 0;
                if (Group.World is { } world)
                {
                    ScriptPulseTally.Note(world, node, runs, now, ref _tally);
                    text = ScriptPulseTally.Readout(world, node, runs, _pulseUsers);
                }
                else
                    text = runs == 1 ? "ran once" : $"ran {runs} times";
            }
            else if (!entry.Refreshed && !entry.Captured)
                text = "not shown";
            else if (entry.Refreshed && Runner.RefreshDisplay(entry.NodeId) is { Ok: false } failed)
                text = "error: " + (failed.Message ?? failed.Status.ToString());
            else
                text = ScriptValueText.Readout(instance.ReadVariable(entry.NodeId));
            node.Show(text);
        }
    }

    private void WatchUsers()
    {
        var world = Group.World;
        if (world == null)
            return;
        world.GetAllUsers(_userScratch);
        foreach (var user in _userScratch)
        {
            if (!user.IsDestroyed && ScriptReads.RootOf(user)?.Slot != null && !string.IsNullOrEmpty(user.UserName.Value) && _knownUsers.Add(user))
            {
                var joined = user;
                Enqueue(runner => runner.Raise(new UserJoined(joined)));
            }
        }
        if (_knownUsers.Count == _userScratch.Count)
            return;
        foreach (var user in new List<User>(_knownUsers))
        {
            if (user.IsDestroyed || !_userScratch.Contains(user))
            {
                _knownUsers.Remove(user);
                var left = user;
                Enqueue(runner => runner.Raise(new UserLeft(left)));
            }
        }
    }

    // calls from other scripts run in this scripts turn as this script. stopped or deleted caller = nothing runs
    // still waiting when this script stops = ticket fails - xlinka
    private readonly List<(CallTicket Ticket, string Function, string Where)> _inbound = new();

    public void EnqueueFunctionCall(ScriptContext caller, CallTicket ticket, string function, object?[] arguments, string where)
    {
        if (!CanRun)
        {
            ticket.Fail($"the script on {where} is not running");
            return;
        }
        var waiting = (ticket, function, where);
        _inbound.Add(waiting);
        Enqueue(runner =>
        {
            _inbound.Remove(waiting);
            if (ticket.IsAnswered || ticket.Cancelled.IsCancellationRequested || caller.Group is { IsDestroyed: true })
            {
                ticket.Abandon();
                return new ScriptCallResult(ScriptCallStatus.NoSuchEvent, null, "its caller is gone", 0);
            }
            return runner.CallFunction(function, arguments, ticket, $"{function} on {where}");
        });
    }

    // press on a Call node's card, only if the running graph has that node
    public void EnqueueCall(User? caller, string nodeId)
    {
        foreach (var entry in Runner.Instance.Events)
        {
            if (entry.NodeId != nodeId || entry.PayloadType != typeof(CallPressed))
                continue;
            Enqueue(runner => runner.Raise(nodeId, new CallPressed(caller)));
            return;
        }
    }

    public void EnqueuePress(Slot pressed, User? presser, float3 point) => EnqueuePress(pressed, presser, point, worn: false);

    internal void EnqueueWornPress(Slot pressed, User? presser, float3 point) => EnqueuePress(pressed, presser, point, worn: true);

    private void EnqueuePress(Slot pressed, User? presser, float3 point, bool worn)
    {
        if (!CanRun || !Answers(pressed, worn))
            return;
        foreach (var (slot, entry) in _listeners)
        {
            if (entry.PayloadType != typeof(ButtonPressed) || !ReferenceEquals(slot, pressed))
                continue;
            var node = entry.NodeId;
            Enqueue(runner => worn ? runner.RaiseWorn(node, new ButtonPressed(presser, point)) : runner.Raise(node, new ButtonPressed(presser, point)));
        }
    }

    // a press relayed from another user's machine is for the wearer's own graphs only
    // a local press on a control a user made and wears belongs to their machine and already got sent there - xlinka
    private bool Answers(Slot pressed, bool worn)
    {
        var wearer = ScriptEventRules.WearerOf(Group);
        var local = Group.World?.LocalUser;
        if (worn)
            return wearer != null && ReferenceEquals(wearer, local);
        return wearer == null || ReferenceEquals(wearer, local) || !ReferenceEquals(Components.Interaction.WornPress.WearerOf(pressed), wearer);
    }

    internal void HearWornTouch(TouchControl control, TouchResponse response, in TouchContact contact)
    {
        if (!CanRun || !ReferenceEquals(ScriptEventRules.WearerOf(Group), Group.World?.LocalUser))
            return;
        Respond(control, response, contact, worn: true);
    }

    private void OnResponded(TouchControl control, TouchResponse response, TouchContact contact)
    {
        // local user's touches only. the host gets everyone's, other machines get their own
        if (!ReferenceEquals(contact.User, Group.World?.LocalUser))
            return;
        // the wearer's own graph on a control they made runs on their machine, so the touch gets sent there
        if (ScriptEventRules.WearerOf(Group) is { } wearer && !ReferenceEquals(wearer, contact.User)
            && ReferenceEquals(Components.Interaction.WornPress.WearerOf(control), wearer))
        {
            int phase = Components.Interaction.WornPress.PhaseOf(response);
            if (phase >= 0)
                Components.Interaction.WornPress.Send(control, phase, contact.Point, contact.Tip, contact.Hand, contact.Kind);
            return;
        }
        Respond(control, response, contact, worn: false);
    }

    private void Respond(TouchControl control, TouchResponse response, TouchContact contact, bool worn)
    {
        var presser = contact.User;
        var point = contact.Point;
        foreach (var (slot, entry) in _listeners)
        {
            if (!ReferenceEquals(slot, control.Slot))
                continue;
            var node = entry.NodeId;
            if (response == TouchResponse.Pressed && entry.PayloadType == typeof(ButtonPressed))
                Fire(node, worn, new ButtonPressed(presser, point));
            else if (response is TouchResponse.Pressed or TouchResponse.Pressing or TouchResponse.Released
                && entry.PayloadType == typeof(ControlTouched))
            {
                var touched = new ControlTouched(presser, response == TouchResponse.Pressed, response == TouchResponse.Pressing,
                    response == TouchResponse.Released, point, contact.Tip, contact.Hand, contact.Kind == TouchProbeKind.Fingertip);
                Fire(node, worn, touched);
            }
            else if (ScriptEventSources.IsPressStep(entry))
            {
                var (local, normalized) = PointsOn(control, point);
                if (response == TouchResponse.Pressed && entry.PayloadType == typeof(PressBegan))
                    Fire(node, worn, new PressBegan(presser, point, local, normalized));
                else if (response == TouchResponse.Pressing && entry.PayloadType == typeof(PressHeld))
                    Fire(node, worn, new PressHeld(presser, point, local, normalized));
                else if (response == TouchResponse.Released && entry.PayloadType == typeof(PressEnded))
                    Fire(node, worn, new PressEnded(presser, point, local, normalized));
            }
        }
    }

    private void Fire<T>(string node, bool worn, T payload) where T : struct
        => Enqueue(runner => worn ? runner.RaiseWorn(node, payload) : runner.Raise(node, payload));

    // touch point in the control's space, and normalised across its box collider if it has one, lower left to upper
    // right like a panel button - xlinka
    private static (float2 Local, float2 Normalized) PointsOn(TouchControl control, float3 point)
    {
        var slot = control.Slot;
        if (slot == null || slot.IsDestroyed)
            return (float2.Zero, float2.Zero);
        var local = slot.GlobalPointToLocal(point);
        var box = slot.GetComponent<BoxCollider>();
        var size = box?.Size.Value ?? float3.Zero;
        var from = local - (box?.Offset.Value ?? float3.Zero) + size * 0.5f;
        return (new float2(local.x, local.y), new float2(size.x != 0f ? from.x / size.x : 0f, size.y != 0f ? from.y / size.y : 0f));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _queue.Clear();
        foreach (var (ticket, function, where) in _inbound)
            ticket.Fail($"the script on {where} stopped before {function} ran");
        _inbound.Clear();
        Unsubscribe();
        Runner.Instance.StopAwaits();
        Group.World?.ScriptsIfAny?.Remove(this);
        Runner.Stop();
    }
}
