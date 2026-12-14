// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Script;

// settled once from any thread. a second result, an unknown exit or one after the script stopped gets dropped
// Word = the waiting Functions call, 0 for an events own flow
public abstract class AwaitTicket
{
    private readonly ScriptAwaits _owner;
    private int _answered;

    private protected AwaitTicket(ScriptAwaits owner, string nodeId, CancellationToken cancelled, int word)
    {
        _owner = owner;
        NodeId = nodeId;
        Cancelled = cancelled;
        Word = word;
    }

    public string NodeId { get; }

    public int Word { get; }

    // mark kept by the flow that opened this
    public object? Mark { get; internal set; }

    // the flow's mark plus what it carried into the answer and its run, what the answer is posted with. null = Mark
    internal object? Kept { get; set; }

    public CancellationToken Cancelled { get; }

    public bool IsAnswered => Volatile.Read(ref _answered) != 0;

    private protected bool Post(string exit, object payload)
    {
        if (Interlocked.Exchange(ref _answered, 1) != 0)
            return false;
        return _owner.Post(NodeId, exit, payload, Word, Kept ?? Mark);
    }

    public void Abandon()
    {
        if (Interlocked.Exchange(ref _answered, 1) == 0)
            _owner.Release(Word);
    }
}

public sealed class AwaitTicket<TPayload> : AwaitTicket where TPayload : struct
{
    internal AwaitTicket(ScriptAwaits owner, string nodeId, CancellationToken cancelled, int word) : base(owner, nodeId, cancelled, word)
    {
    }

    public bool Answer(string exit, in TPayload payload) => Post(exit, payload);
}
