// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Lumora.Script;

// HANDLES 0 is null, made before the first call = pinned for life, made during one = released at its end unless stored
// WARNINGS never stop a script, each kind logs once then at most every WarnSeconds with a count - xlinka
public abstract class ScriptContextBase
{
    public const int WarnHandles = 65536;
    public const long WarnTextBytes = 64L * 1024 * 1024;
    public const int WarnTextLength = 64 * 1024;

    public const double WarnSeconds = 10.0;

    private static readonly int WarningKinds = Enum.GetValues<ScriptWarning>().Length;

    private object?[] _handles = new object?[32];
    private bool[] _pinned = new bool[32];
    private int _next = 1;
    private readonly Stack<int> _free = new();
    private readonly Dictionary<object, int> _index = new(HandleKeyComparer.Instance);
    private bool _pinning = true;

    // handles made since the instance started running and not released yet
    // a collect only looks at these, so it costs what the call made, not the table's peak - xlinka
    private readonly List<int> _live = new();

    // roots of one collect, kept between calls. a collect runs after every call a script makes
    private readonly HashSet<int> _keep = new();
    private long _textBytes;

    private readonly int[] _warnings = new int[WarningKinds];
    private readonly int[] _unlogged = new int[WarningKinds];
    private readonly double[] _loggedAt = Never(WarningKinds);

    public int HandleCount => _index.Count;

    public long TextBytes => _textBytes;

    internal int HandleEnd => _next;

    public long CollectionWarnBytes { get; init; } = ScriptCollectionBudget.WarnBytes;
    private ScriptCollectionBudget? _collections;
    public ScriptCollectionBudget Collections => _collections ??= new ScriptCollectionBudget(CollectionWarnBytes, this);

    public int Warnings { get; private set; }

    public NodeCosts NodeCosts { get; } = new();

    public string? LastWarning { get; private set; }

    public int WarningsOf(ScriptWarning kind) => _warnings[(int)kind];

    public ScriptAwaits? Awaits { get; internal set; }

    // call the next Delay or await starts in, taken by whichever comes first. 0 for none
    private int _word;

    internal void SetWord(int word) => _word = word;

    internal int TakeWord()
    {
        int word = _word;
        _word = 0;
        return word;
    }

    // what the flow arming the next Delay or starting the next await carries across it, handed over just before
    // and taken as it arms. tagged by whose import handed it so one a start never took cant ride the next wait - xlinka
    private object?[]? _carry;
    private object? _carryFor;

    internal void KeepCarry(object?[] values, object? owner = null)
    {
        _carry = values;
        _carryFor = owner;
    }

    internal object?[]? TakeCarry(object? owner = null)
    {
        var carry = _carry;
        bool mine = ReferenceEquals(_carryFor, owner);
        _carry = null;
        _carryFor = null;
        return mine ? carry : null;
    }

    // the Local Values of the flow running now, null when the graph has none
    internal ScriptRun? Run { get; set; }

    // the word a waited on event's flow starts under, set by whatever sets the event off, read once as it starts
    private int _ambient;

    internal int TakeAmbient()
    {
        int word = _ambient;
        _ambient = 0;
        return word;
    }

    // an action that waits, the word the module named just before calling it, 0 when it waits on nothing
    protected internal int TakeFlowWord() => TakeWord();

    // the word a flow this script runs for sender's action starts under. one script = the sender's own word, another =
    // a word of this script's tied to it. 0 when the sender waits on nothing - xlinka
    protected internal int JoinFlow(ScriptContextBase sender, int senderWord)
    {
        if (senderWord == 0 || Awaits == null || sender.Awaits == null)
            return 0;
        return Awaits.OpenLink(sender.Awaits, senderWord);
    }

    protected internal void StartJoined(int word) => _ambient = word;

    // after the flows started, a word of this script's tied to the sender is looked at like a call's first stretch
    protected internal void EndJoined(int word, int senderWord)
    {
        _ambient = 0;
        if (word != 0 && word != senderWord)
            Awaits?.Settle(word);
    }

    // what a wait keeps for the flow, the host's own mark and whatever the runtime needs back when it carries on
    internal object? KeptMark(IReadOnlyList<ScriptCarried>? ports, object?[]? values)
    {
        var mark = FlowMark;
        if (values == null && Run == null)
            return mark;
        if (Run != null)
            Run.Kept = true;
        return new ScriptCarry(mark, ports ?? Array.Empty<ScriptCarried>(), values ?? Array.Empty<object?>(), Run);
    }

    // a flow carrying on with no host in between, a waiting loop's next turn, puts the host's mark back itself
    protected internal virtual void RestoreFlowMark(object? mark)
    {
    }

    // a due timer's carried values, between the host resuming it and the instance running it
    private ScriptCarry? _resumed;

    // a host resumes a flow with the due timer's mark just before running it and gets back its own mark for the flow
    // what the flow carried across the Delay stays here for the run - xlinka
    protected internal object? Resume(object? mark)
    {
        _resumed = mark as ScriptCarry;
        return _resumed != null ? _resumed.Mark : mark;
    }

    internal ScriptCarry? TakeResumed()
    {
        var carry = _resumed;
        _resumed = null;
        return carry;
    }

    // state a nested call must not leave changed
    internal readonly record struct CallState(int Word, object?[]? Carry, object? CarryFor, ScriptCarry? Resumed, string? Failure, ScriptRun? Run,
        string? CallingNode, string? CardWords);

    internal CallState SaveCallState() => new(_word, _carry, _carryFor, _resumed, _failure, Run, CallingNode, _cardWords);

    internal void RestoreCallState(in CallState state)
    {
        _word = state.Word;
        _carry = state.Carry;
        _carryFor = state.CarryFor;
        _resumed = state.Resumed;
        _failure = state.Failure;
        Run = state.Run;
        CallingNode = state.CallingNode;
        _cardWords = state.CardWords;
    }

    public int RefusalCount { get; private set; }

    public string? LastRefusal { get; private set; }

    // cleared as each action call begins, read as it ends
    private string? _failure;

    // last action failure reason, kept until another one fails. outlives the turn so a Display wired to it, which
    // reads in a turn of its own, shows the failure being debugged. empty until something failed - xlinka
    public string FailureReason { get; private set; } = string.Empty;

    public void Fail(string reason) => _failure ??= string.IsNullOrEmpty(reason) ? "it failed" : reason;

    // onCard is what the nodes card shows when it isnt the same words a graph reads
    public void Fail(string reason, string onCard)
    {
        if (_failure == null)
            _cardWords = onCard;
        Fail(reason);
    }

    // set only for nodes that call a function handed to them. without it a badly wired function just leaves by failed and
    // nothing tells you why the hell it did, with it the card can say - xlinka
    internal string? CallingNode { get; set; }

    private string? _cardWords;

    protected internal virtual void TellOnCard(string nodeId, string message)
    {
    }

    // the modules "failed" global, every action call sets it and the module reads it right after to leave by failed
    // or end the chain. null for a module with no action - xlinka
    internal Lumora.Wasm.WasmGlobal? FailedFlag { get; set; }

    internal void BeginAction()
    {
        _failure = null;
        _cardWords = null;
    }

    internal void EndAction()
    {
        bool failed = _failure != null;
        if (failed)
        {
            FailureReason = _failure!;
            _failure = null;
            if (CallingNode != null)
                TellOnCard(CallingNode, _cardWords ?? FailureReason);
        }
        FailedFlag?.SetRawValue(failed ? 1UL : 0UL);
    }

    internal void ResetFailures()
    {
        _failure = null;
        _cardWords = null;
        CallingNode = null;
    }

    // timer clock, seconds. world runtime returns world time, so a paused or throttled world's timers follow it
    public virtual double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // host frame count, what frame counted Delays wait on. with no host counting frames none ever pass
    public virtual ulong Frame => 0;

    private Random? _random;

    // one generator per instance. unseeded starts somewhere new every run, a seed makes a run repeat
    public Random Random => _random ??= new Random();

    public void SeedRandom(int seed) => _random = new Random(seed);

    public void Warn(ScriptWarning kind, string text)
    {
        int index = (int)kind;
        _warnings[index]++;
        Warnings++;
        LastWarning = text;
        double now = Now;
        if (now - _loggedAt[index] < WarnSeconds)
        {
            _unlogged[index]++;
            return;
        }
        _loggedAt[index] = now;
        int since = _unlogged[index];
        _unlogged[index] = 0;
        WriteWarning(since > 0 ? $"{text} ({since} more since the last)" : text);
    }

    protected virtual void WriteWarning(string text)
    {
    }

    private static double[] Never(int count)
    {
        var times = new double[count];
        Array.Fill(times, double.NegativeInfinity);
        return times;
    }

    public int AddHandle(object? value)
    {
        if (value == null)
            return 0;
        if (_index.TryGetValue(value, out int existing))
            return existing;

        int handle;
        if (_free.Count > 0)
        {
            handle = _free.Pop();
        }
        else
        {
            handle = _next++;
            if (handle >= _handles.Length)
            {
                Array.Resize(ref _handles, _handles.Length * 2);
                Array.Resize(ref _pinned, _pinned.Length * 2);
            }
        }

        _handles[handle] = value;
        _pinned[handle] = _pinning;
        _index.Add(value, handle);
        if (value is string text)
            CountText(text);
        if (!_pinning)
        {
            _live.Add(handle);
            if (_live.Count == WarnHandles)
                Warn(ScriptWarning.Handles, $"more than {WarnHandles:N0} handles made in one call");
        }
        return handle;
    }

    private void CountText(string text)
    {
        bool under = _textBytes < WarnTextBytes;
        _textBytes += (long)text.Length * sizeof(char);
        if (under && _textBytes >= WarnTextBytes)
            Warn(ScriptWarning.TextHeld, $"more than {WarnTextBytes >> 20} MiB of text held at once");
        if (text.Length > WarnTextLength)
            Warn(ScriptWarning.LongText, $"a text {text.Length:N0} characters long");
    }

    public object? GetHandle(int handle)
        => handle > 0 && handle < _next ? _handles[handle] : null;

    // binding slot n becomes handle n + 1, before anything else is made. an empty slot stays an empty handle
    // an object bound twice keeps both numbers. the module bakes these numbers in - xlinka
    internal void PinBindings(IReadOnlyList<object?> values)
    {
        if (_next != 1)
            throw new InvalidOperationException("bindings are pinned before the instance makes any handle");

        foreach (var value in values)
        {
            int handle = _next++;
            if (handle >= _handles.Length)
            {
                Array.Resize(ref _handles, Math.Max(_handles.Length * 2, handle + 1));
                Array.Resize(ref _pinned, _handles.Length);
            }
            _handles[handle] = value;
            _pinned[handle] = true;
            if (value != null && _index.TryAdd(value, handle) && value is string text)
                _textBytes += (long)text.Length * sizeof(char);
        }
    }

    public T? Resolve<T>(int handle) where T : class => GetHandle(handle) as T;

    // what an unwired [TellsUnwired] input carries. never in the table, so it reads as nothing to everything but the node
    public const int UnwiredHandle = -1;

    // unwired input count on [TellsUnwired] ports for the node call under way, values and handles both
    // a node with two handle ones compares its empty count to this, more empty than unwired = a dead wire - xlinka
    public int UnwiredInputs { get; private set; }

    public bool TookUnwired => UnwiredInputs > 0;

    // inputs past this cant tell no wire on a value, the call site passes them as bits of one i32
    public const int MaxUnwiredInputs = 32;

    private NodeOverload? _unwiredOf;
    private uint _unwired;

    // whether the node call under way had no wire on its [TellsUnwired] input called port, nameof(parameter) for a
    // port the node did not rename. read it before the node runs anything of its own -xlinka
    public bool IsUnwired(string port)
    {
        if (_unwired == 0 || _unwiredOf == null)
            return false;
        int input = _unwiredOf.InputIndex(port);
        return input is >= 0 and < MaxUnwiredInputs && (_unwired & (1u << input)) != 0;
    }

    // values arrive counted, handles count as they are read
    internal void BeginNodeInputs(NodeOverload? overload = null, uint values = 0, uint handles = 0)
    {
        _unwiredOf = overload;
        _unwired = values | handles;
        UnwiredInputs = System.Numerics.BitOperations.PopCount(values);
    }

    // null once the object is destroyed, same as an unbound input
    // table keeps the object so a stored value keeps its handle, no node acts on it - xlinka
    public object? GetLive(int handle)
    {
        if (handle == UnwiredHandle)
        {
            UnwiredInputs++;
            return null;
        }
        var value = GetHandle(handle);
        return value != null && IsGone(value) ? null : value;
    }

    protected internal virtual bool IsGone(object value) => false;

    protected internal virtual string GoneWords(string port, object value) => $"the {port} is gone";

    internal void EndPinning() => _pinning = false;

    // handles calls have made and not let go of, a nested call only lets go of those past this
    internal int LiveCount => _live.Count;

    internal void Collect(ReadOnlySpan<int> roots, int from = 0)
    {
        if (_live.Count <= from)
            return;

        var keep = _keep;
        keep.Clear();
        foreach (int root in roots)
            keep.Add(root);

        int kept = from;
        for (int i = from; i < _live.Count; i++)
        {
            int handle = _live[i];
            if (keep.Contains(handle))
            {
                _live[kept++] = handle;
                continue;
            }
            var value = _handles[handle]!;
            if (value is string text)
                _textBytes -= (long)text.Length * sizeof(char);
            _index.Remove(value);
            _handles[handle] = null;
            _free.Push(handle);
        }
        _live.RemoveRange(kept, _live.Count - kept);
    }

    // opened around every host call a node makes. the world runtime runs the node as the script's principal here so
    // no node body can forget to - xlinka
    protected internal virtual IDisposable? EnterCall(NodeOverload overload) => null;

    // called once per import at link time
    protected internal virtual bool AllowsCapability(Capability capability) => true;

    // shared Once, Toggle or Latch bools by node id. a host keeps them where every machine reads the same
    // one, with nowhere to keep them they live here as this instance's own - xlinka
    private Dictionary<string, bool>? _flags;

    protected internal virtual bool ReadSharedFlag(string node) => _flags != null && _flags.TryGetValue(node, out bool held) && held;

    protected internal virtual void WriteSharedFlag(string node, bool value) => (_flags ??= new Dictionary<string, bool>(StringComparer.Ordinal))[node] = value;

    // a Stopwatch by node id, 0 start, 1 stop, 2 reset. a host keeps it where every machine reads the same one and it
    // saves, with nowhere to keep it it runs here on this instance's clock - xlinka
    private Dictionary<string, (bool Running, double Since, double Held)>? _watches;

    protected internal virtual void StopwatchDo(string node, int what)
    {
        _watches ??= new Dictionary<string, (bool Running, double Since, double Held)>(StringComparer.Ordinal);
        _watches.TryGetValue(node, out var watch);
        double now = Now;
        _watches[node] = what switch
        {
            0 => watch.Running ? watch : (true, now, watch.Held),
            1 => watch.Running ? (false, now, watch.Held + now - watch.Since) : watch,
            _ => (watch.Running, now, 0.0),
        };
    }

    protected internal virtual double StopwatchTime(string node)
        => _watches != null && _watches.TryGetValue(node, out var watch) ? watch.Held + (watch.Running ? Now - watch.Since : 0.0) : 0.0;

    protected internal virtual bool StopwatchRunning(string node) => _watches != null && _watches.TryGetValue(node, out var watch) && watch.Running;

    // what a flow takes across a Delay or await, handed back when it carries on. the runtime never looks inside
    protected internal virtual object? FlowMark => null;

    protected internal virtual int EachCount(EachSource source, object? of) => 0;

    protected internal virtual object? EachItem(EachSource source, object? of, int index) => null;

    // searching For Each, the host searches once with the nodes query floats and the loop walks the result through
    // EachCount and EachItem. null by default - xlinka
    protected internal virtual object? EachQuery(EachSource source, ReadOnlySpan<float> query) => null;

    // a component's method by name with its arguments and what it gives back typed by signature. null = it failed, the
    // reason given through Fail. base has no components so every call fails - xlinka
    protected internal virtual object?[]? CallMethod(object? target, string? method, FunctionSignature signature, object?[] arguments)
    {
        Fail("this script cannot call methods here");
        return null;
    }

    // same for one that finishes later, answered through the ticket
    protected internal virtual void StartMethod(CallTicket ticket, object? target, string? method, FunctionSignature signature, object?[] arguments)
        => ticket.Fail("this script cannot call methods here");

    // synchronous, null = it failed and the reason went through Fail. base has no other scripts so every call fails
    // byPlace is a function values call, matched by the types in order when the names differ, see FunctionFit - xlinka
    protected internal virtual object?[]? RunScriptFunction(object? target, string? function, FunctionSignature signature, object?[] arguments,
        bool byPlace)
    {
        Fail("this script cannot call other scripts here");
        return null;
    }

    // for a node that calls it many times, the shape is checked once before the first call
    // null = it failed and the reason went through Fail
    protected internal virtual ScriptFunctionCall? OpenFunction(ScriptFunctionRef? function, FunctionSignature shape)
    {
        Fail("this script cannot call other scripts here");
        return null;
    }

    // never runs in this call, the other script runs it in its own turn. base has no other scripts so every call fails
    protected internal virtual void CallScriptFunction(CallTicket ticket, object? target, string function, FunctionSignature signature,
        object?[] arguments)
        => ticket.Fail("this script cannot call other scripts here");

    // WHAT THE DRIVES READ -xlinka
    internal bool Recording { get; private set; }
    private bool _unsettled;
    private bool _readsTree;
    private long _treeStamp;
    private readonly List<(object Field, ulong Stamp)> _fieldsRead = new();

    // always watch the tree, a pure node can check whether a handed object is gone with or without a Tree read
    internal void BeginRecording()
    {
        Recording = true;
        _unsettled = false;
        _readsTree = true;
        _fieldsRead.Clear();
        _treeStamp = TreeStamp;
    }

    internal bool EndRecording()
    {
        Recording = false;
        return !_unsettled;
    }

    internal void Note(Evaluation evaluation, object? watched)
    {
        switch (evaluation)
        {
            case Evaluation.Pure:
            case Evaluation.Fixed:
                return;
            case Evaluation.Tree:
                _readsTree = true;
                return;
            case Evaluation.Field when watched != null && FieldStamp(watched) is { } stamp:
                _fieldsRead.Add((watched, stamp));
                _readsTree = true;
                return;
            default:
                _unsettled = true;
                return;
        }
    }

    internal void NoteUnsettled() => _unsettled = true;

    internal bool ReadsCurrent()
    {
        if (_readsTree && TreeStamp != _treeStamp)
            return false;
        foreach (var (field, stamp) in _fieldsRead)
        {
            if (FieldStamp(field) != stamp)
                return false;
        }
        return true;
    }

    protected internal virtual long TreeStamp => 0;

    protected internal virtual ulong? FieldStamp(object field) => null;

    // refusal without a throw, for one that can come every frame. invoker handles it like a thrown one
    private string? _turnedDown;

    public void TurnDown(string reason) => _turnedDown = reason;

    internal string? TakeTurnedDown()
    {
        var reason = _turnedDown;
        _turnedDown = null;
        return reason;
    }

    protected internal virtual void OnRefused(NodeOverload overload, UnauthorizedAccessException refusal)
    {
        RefusalCount++;
        LastRefusal = $"{overload.Definition.Name}: {refusal.Message}";
    }

    private sealed class HandleKeyComparer : IEqualityComparer<object>
    {
        public static readonly HandleKeyComparer Instance = new();

        public new bool Equals(object? x, object? y)
            => x is string a && y is string b ? string.Equals(a, b, StringComparison.Ordinal) : ReferenceEquals(x, y);

        public int GetHashCode(object obj)
            => obj is string s ? StringComparer.Ordinal.GetHashCode(s) : RuntimeHelpers.GetHashCode(obj);
    }
}
