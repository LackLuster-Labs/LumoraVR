// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace Lumora.Script;

public sealed class ScriptAwaits
{
    private readonly object _lock = new();
    private readonly Queue<ScriptAnswer> _answers = new();

    // queue count, set under the lock and read without it, the script phase polls every script every frame and a lock
    // per poll was most of the bloody cost
    private int _waiting;
    private readonly List<CancellationTokenSource> _inherited = new();
    private readonly IReadOnlyList<ScriptAwaitEntry> _entries;
    private readonly ConstructorInfo?[] _tickets;
    private readonly int _warnAt;
    private readonly ScriptContextBase _context;
    private CancellationTokenSource _cancel = new();
    private ScriptAwaits? _forward;
    private int _out;
    private bool _stopped;

    // a waiting Function call, or a waiting loop when Loop is set. a loop has no ticket, its parent word hears when it
    // ends, the call or loop it was reached in, 0 for an event's own flow
    private sealed class UnderWay
    {
        public CallTicket? Ticket;
        public FunctionSignature Signature = FunctionSignature.Empty;
        public string Function = string.Empty;
        public object?[]? Arguments;
        public int Waits;
        public bool Answered;
        public int Parent;
        public LoopState? Loop;

        // a flow set off in this script by another script's action that waits, its end tells that one
        public ScriptAwaits? LinkTo;
        public int LinkWord;
    }

    // a waiting loop between turns. the counter only moves here so a turn after a wait picks up the right number -xlinka
    internal sealed class LoopState
    {
        public int Index;
        public int Limit;
        public int First;
        public int Stride;
        public object? Of;
        public int Counter;
        public object?[] Carried = Array.Empty<object?>();
        public object? Mark;
        public ScriptRun? Run;
        public bool Parked;
        public bool Stopped;

        // an action that waits, what it gave and whether it failed, for what follows it
        public object?[] Out = Array.Empty<object?>();
        public bool Failed;
    }

    private readonly Dictionary<int, UnderWay> _running = new();

    // words whose waits may have run out since the last look, a loop among them runs its next turn. the hint is read
    // without the lock every call, set under it whenever a word goes in
    private readonly HashSet<int> _ready = new();
    private int _readyHint;

    private void MarkReady(int word)
    {
        _ready.Add(word);
        Volatile.Write(ref _readyHint, 1);
    }

    // words are unique across every instance so a wait from a swapped-out script never finds a call of the new one
    private static int _lastWord;

    internal ScriptAwaits(IReadOnlyList<ScriptAwaitEntry> entries, int warnAt, ScriptContextBase context)
    {
        _entries = entries;
        _tickets = new ConstructorInfo?[entries.Count];
        _warnAt = warnAt;
        _context = context;
    }

    // started, unanswered. 0 once a newer instance takes over
    public int Out
    {
        get
        {
            lock (_lock)
                return _forward != null ? 0 : _out;
        }
    }

    public int Waiting => Volatile.Read(ref _waiting);

    public int CallsUnderWay
    {
        get
        {
            lock (_lock)
                return _running.Count;
        }
    }

    internal AwaitTicket Open(int awaitIndex, int word = 0)
    {
        if ((uint)awaitIndex >= (uint)_entries.Count)
            throw new ScriptLimitException($"no await {awaitIndex}");
        var entry = _entries[awaitIndex];
        ConstructorInfo? make = null;
        if (entry.PayloadType != typeof(CallAnswer))
            make = _tickets[awaitIndex] ??= typeof(AwaitTicket<>).MakeGenericType(entry.PayloadType).GetConstructor(
                BindingFlags.NonPublic | BindingFlags.Instance, new[] { typeof(ScriptAwaits), typeof(string), typeof(CancellationToken), typeof(int) })!;
        CancellationToken token;
        bool many;
        lock (_lock)
        {
            if (_stopped)
                throw new ScriptLimitException("the script is stopping");
            many = ++_out == _warnAt + 1;
            token = _cancel.Token;
            if (word != 0 && _running.TryGetValue(word, out var running))
                running.Waits++;
        }
        if (many)
            _context.Warn(ScriptWarning.Awaits, $"more than {_warnAt:N0} awaits out at once");
        var ticket = make == null
            ? new CallTicket(this, entry.NodeId, token, entry.Overload, word)
            : (AwaitTicket)make.Invoke(new object[] { this, entry.NodeId, token, word });
        ticket.Mark = _context.FlowMark;
        var carried = _context.TakeCarry(entry);
        if (carried != null || _context.Run != null)
            ticket.Kept = _context.KeptMark(entry.Carried, carried);
        return ticket;
    }

    internal bool Post(string nodeId, string exit, object payload, int word = 0, object? mark = null)
    {
        while (true)
        {
            var owner = Owner();
            lock (owner._lock)
            {
                if (owner._forward != null)
                    continue;
                if (owner._stopped)
                    return false;
                owner._out = Math.Max(0, owner._out - 1);
                owner._answers.Enqueue(new ScriptAnswer(nodeId, exit, payload, word, mark));
                Volatile.Write(ref owner._waiting, owner._answers.Count);
                return true;
            }
        }
    }

    internal void Release(int word = 0)
    {
        ScriptAwaits owner;
        while (true)
        {
            owner = Owner();
            lock (owner._lock)
            {
                if (owner._forward != null)
                    continue;
                owner._out = Math.Max(0, owner._out - 1);
                break;
            }
        }
        if (word != 0 && owner.Resume(word))
            owner.Settle(word);
    }

    internal int Begin(CallTicket ticket, FunctionSignature signature, string function)
    {
        int word;
        do
            word = Interlocked.Increment(ref _lastWord) & int.MaxValue;
        while (word == 0);
        lock (_lock)
            _running[word] = new UnderWay { Ticket = ticket, Signature = signature, Function = function };
        return word;
    }

    // a Delay armed in a call, one more wait under way there
    internal void Wait(int word)
    {
        if (word == 0)
            return;
        lock (_lock)
        {
            if (_running.TryGetValue(word, out var running))
                running.Waits++;
        }
    }

    // a wait in a call returning before it runs on. false when the call is gone, its caller in another script
    // stopping too, then nothing runs
    internal bool Resume(int word)
    {
        if (word == 0)
            return true;
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running))
                return false;
            if (running.Ticket?.Cancelled.IsCancellationRequested == true)
            {
                _running.Remove(word);
                return false;
            }
            running.Waits = Math.Max(0, running.Waits - 1);
            return true;
        }
    }

    // LOOPS. a loop's word counts its turn's waits like a call's, the turn after starts once they're done

    internal int OpenLoop(int index, int parent, int limit, int first, int stride, object? of, object? mark, ScriptRun? run)
    {
        int word;
        do
            word = Interlocked.Increment(ref _lastWord) & int.MaxValue;
        while (word == 0);
        lock (_lock)
        {
            if (_stopped)
                throw new ScriptLimitException("the script is stopping");
            _running[word] = new UnderWay
            {
                Parent = parent != 0 && _running.ContainsKey(parent) ? parent : 0,
                Loop = new LoopState { Index = index, Limit = Math.Max(0, limit), First = first, Stride = stride, Of = of, Mark = mark, Run = run },
            };
            if (parent != 0 && _running.TryGetValue(parent, out var over))
                over.Waits++;
        }
        return word;
    }

    internal void KeepOut(int word, object?[] outputs, bool failed)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(word, out var running) && running.Loop is { } loop)
            {
                loop.Out = outputs;
                loop.Failed = failed;
            }
        }
    }

    // LINKS. a flow set off here by an action in another script that waits for it, under a word of this script's that
    // counts its waits and tells the sender's word once they're done

    internal int OpenLink(ScriptAwaits sender, int senderWord)
    {
        if (senderWord == 0 || ReferenceEquals(sender, this) || !sender.Hold(senderWord))
            return ReferenceEquals(sender, this) ? senderWord : 0;
        int word;
        do
            word = Interlocked.Increment(ref _lastWord) & int.MaxValue;
        while (word == 0);
        lock (_lock)
        {
            if (_stopped)
            {
                sender.LinkDone(senderWord);
                return 0;
            }
            _running[word] = new UnderWay { LinkTo = sender, LinkWord = senderWord };
        }
        return word;
    }

    // one more wait on a word of this script's for a flow another script runs, false when the word is gone
    private bool Hold(int word)
    {
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running))
                return false;
            running.Waits++;
            return true;
        }
    }

    private void LinkDone(int word)
    {
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running))
                return;
            running.Waits = Math.Max(0, running.Waits - 1);
            MarkReady(word);
        }
    }

    internal void KeepLoop(int word, object?[] carried)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(word, out var running) && running.Loop is { } loop)
                loop.Carried = carried;
        }
    }

    internal int LoopInt(int word, int which)
    {
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running) || running.Loop is not { } loop)
                return 0;
            return which switch { 0 => loop.Limit, 1 => loop.First, _ => loop.Stride };
        }
    }

    internal object? LoopOf(int word)
    {
        lock (_lock)
            return _running.TryGetValue(word, out var running) ? running.Loop?.Of : null;
    }

    internal int LoopParent(int word)
    {
        lock (_lock)
            return _running.TryGetValue(word, out var running) ? running.Parent : 0;
    }

    // this turn's number and on to the next, -1 when the turns ran out, -2 when the loop is gone or stopped
    internal int LoopTurn(int word)
    {
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running) || running.Loop is not { } loop)
                return -2;
            if (loop.Stopped || Over(running))
            {
                EndLoop(word, running);
                return -2;
            }
            if (loop.Counter >= loop.Limit)
                return -1;
            return loop.Counter++;
        }
    }

    // true when the turn function returns now, its turn left waits under way or the loop was stopped
    internal bool LoopPark(int word)
    {
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running) || running.Loop is not { } loop)
                return true;
            if (loop.Stopped || Over(running))
            {
                EndLoop(word, running);
                return true;
            }
            if (running.Waits == 0)
                return false;
            loop.Parked = true;
            return true;
        }
    }

    internal void CloseLoop(int word)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(word, out var running) && running.Loop != null)
                EndLoop(word, running);
        }
    }

    // a loop gone, whatever it was reached in has one wait fewer and may be done. under the lock
    private void EndLoop(int word, UnderWay running)
    {
        _running.Remove(word);
        _ready.Remove(word);
        if (running.Parent != 0 && _running.TryGetValue(running.Parent, out var over))
        {
            over.Waits = Math.Max(0, over.Waits - 1);
            MarkReady(running.Parent);
        }
    }

    // a Return already answered the Function call this loop runs inside, its turns are over
    private bool Over(UnderWay running)
    {
        for (int up = running.Parent, guard = 0; up != 0 && guard < 4096; guard++)
        {
            if (!_running.TryGetValue(up, out var over))
                return false;
            if (over.Loop == null)
                return over.Answered;
            if (over.Loop.Stopped)
                return true;
            up = over.Parent;
        }
        return false;
    }

    internal bool HasReady => Volatile.Read(ref _readyHint) != 0;

    // next parked loop whose waits are done, ready for its next turn. a Function call found done on the way ends
    internal bool TakeReady(out int word, out LoopState? loop)
    {
        (ScriptAwaits? Sender, int Word) linked = default;
        while (true)
        {
            CallTicket? ended = null;
            lock (_lock)
            {
                word = 0;
                loop = null;
                if (_ready.Count == 0)
                {
                    Volatile.Write(ref _readyHint, 0);
                    return false;
                }
                foreach (int each in _ready)
                {
                    word = each;
                    break;
                }
                _ready.Remove(word);
                if (!_running.TryGetValue(word, out var running) || running.Waits > 0)
                    continue;
                if (running.LinkTo is { } sender)
                {
                    _running.Remove(word);
                    linked = (sender, running.LinkWord);
                }
                else if (running.Loop is { } waiting)
                {
                    if (waiting.Stopped || Over(running))
                    {
                        EndLoop(word, running);
                        continue;
                    }
                    if (!waiting.Parked)
                        continue;
                    waiting.Parked = false;
                    loop = waiting;
                    return true;
                }
                else
                {
                    _running.Remove(word);
                    if (!running.Answered)
                        ended = running.Ticket;
                }
            }
            ended?.Return(Array.Empty<object?>());
            linked.Sender?.LinkDone(linked.Word);
            linked = default;
        }
    }

    internal void Keep(int word, object?[] arguments)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(word, out var running))
                running.Arguments = arguments;
        }
    }

    // a call argument plus its port type, for a body flow that runs after a wait
    internal object? Argument(int word, int port, out ScriptType? type)
    {
        type = null;
        lock (_lock)
        {
            word = CallOf(word);
            if (!_running.TryGetValue(word, out var running) || (uint)port >= (uint)running.Signature.Inputs.Count)
                return null;
            type = running.Signature.Inputs[port].Type;
            return running.Arguments != null && port < running.Arguments.Length ? running.Arguments[port] : null;
        }
    }

    // first Return only goes to the caller. work still running in the call finishes, result discarded
    // a Return in a loop's turn names the loop's word, the call is the first one up that isn't a loop
    internal void Finish(int word, IReadOnlyList<object?> outputs)
    {
        CallTicket? ticket;
        lock (_lock)
        {
            word = CallOf(word);
            if (!_running.TryGetValue(word, out var running) || running.Answered)
                return;
            running.Answered = true;
            ticket = running.Ticket;
            if (running.Waits == 0)
                _running.Remove(word);
        }
        ticket?.Return(outputs);
    }

    // under the lock. the word itself when it isn't a loop's
    private int CallOf(int word)
    {
        for (int guard = 0; guard < 4096 && _running.TryGetValue(word, out var running) && running.Loop != null; guard++)
            word = running.Parent;
        return word;
    }

    // no flows left ends the call. no Return reached = every output defaults
    // a loop's word only gets looked at again, its next turn starts after the call running now
    internal void Settle(int word)
    {
        if (word == 0)
            return;
        CallTicket? ticket = null;
        (ScriptAwaits? Sender, int Word) linked = default;
        lock (_lock)
        {
            if (!_running.TryGetValue(word, out var running) || running.Waits > 0)
                return;
            if (running.Loop != null)
            {
                MarkReady(word);
                return;
            }
            _running.Remove(word);
            if (running.LinkTo != null)
                linked = (running.LinkTo, running.LinkWord);
            else if (!running.Answered)
                ticket = running.Ticket;
        }
        ticket?.Return(Array.Empty<object?>());
        linked.Sender?.LinkDone(linked.Word);
    }

    // a fault in a loop's turn ends the loop and whatever it was reached in, up to the call
    internal void Fault(int word, string reason, bool onlyIfIdle = false)
    {
        if (word == 0)
            return;
        CallTicket? ticket = null;
        string function = string.Empty;
        (ScriptAwaits? Sender, int Word) linked = default;
        lock (_lock)
        {
            for (int guard = 0; guard < 4096; guard++)
            {
                if (!_running.TryGetValue(word, out var running) || (onlyIfIdle && running.Waits > 0))
                    return;
                _running.Remove(word);
                _ready.Remove(word);
                // a flow another script set off that faulted is done as far as that script is concerned
                if (running.LinkTo != null)
                {
                    linked = (running.LinkTo, running.LinkWord);
                    break;
                }
                if (running.Loop == null)
                {
                    function = running.Function;
                    if (!running.Answered)
                        ticket = running.Ticket;
                    break;
                }
                word = running.Parent;
                onlyIfIdle = false;
                if (word == 0)
                    return;
            }
        }
        ticket?.Fail($"{function} failed: {reason}");
        linked.Sender?.LinkDone(linked.Word);
    }

    internal bool TryTake(out ScriptAnswer answer)
    {
        lock (_lock)
        {
            bool took = _answers.TryDequeue(out answer);
            Volatile.Write(ref _waiting, _answers.Count);
            return took;
        }
    }

    internal void Take(List<ScriptAnswer> into)
    {
        lock (_lock)
        {
            while (_answers.Count > 0)
                into.Add(_answers.Dequeue());
            Volatile.Write(ref _waiting, 0);
        }
    }

    // live swap, previous instances pending awaits resolve here, cancelled only when this one stops
    // waiting Function calls end at the swap, callers in other scripts get told and awaited results dropped
    internal void Absorb(ScriptAwaits previous)
    {
        if (ReferenceEquals(previous, this))
            return;
        List<UnderWay> ended;
        lock (previous._lock)
        {
            ended = new List<UnderWay>(previous._running.Values);
            previous._running.Clear();
            previous._ready.Clear();
            lock (_lock)
            {
                while (previous._answers.Count > 0)
                    _answers.Enqueue(previous._answers.Dequeue());
                Volatile.Write(ref previous._waiting, 0);
                Volatile.Write(ref _waiting, _answers.Count);
                _out += previous._out;
                previous._out = 0;
                _inherited.Add(previous._cancel);
                _inherited.AddRange(previous._inherited);
                previous._inherited.Clear();
                previous._cancel = new CancellationTokenSource();
                previous._forward = this;
            }
        }
        foreach (var running in ended)
        {
            if (!running.Answered)
                running.Ticket?.Fail($"its script changed before {running.Function} returned");
        }
    }

    internal void Stop()
    {
        List<CancellationTokenSource> cancel;
        List<UnderWay> ended;
        lock (_lock)
        {
            if (_stopped)
                return;
            _stopped = true;
            _answers.Clear();
            Volatile.Write(ref _waiting, 0);
            _out = 0;
            cancel = new List<CancellationTokenSource>(_inherited) { _cancel };
            ended = new List<UnderWay>(_running.Values);
            _running.Clear();
            _ready.Clear();
        }
        foreach (var source in cancel)
        {
            try
            {
                source.Cancel();
            }
            catch (AggregateException)
            {
            }
        }
        foreach (var running in ended)
        {
            if (!running.Answered)
                running.Ticket?.Fail($"its script stopped before {running.Function} returned");
        }
    }

    private ScriptAwaits Owner()
    {
        var owner = this;
        while (owner._forward is { } next)
            owner = next;
        return owner;
    }
}
