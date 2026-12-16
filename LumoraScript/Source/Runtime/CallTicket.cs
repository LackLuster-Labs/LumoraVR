// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Threading;

namespace Lumora.Script;

// answered once, from any thread. values in the Function's declared output order -xlinka
public sealed class CallTicket : AwaitTicket
{
    public const string ReturnedExit = "returned";
    public const string FailedExit = "failed";
    public const string ReasonPort = "reason";

    private readonly NodeOverload _overload;

    internal CallTicket(ScriptAwaits owner, string nodeId, CancellationToken cancelled, NodeOverload overload, int word)
        : base(owner, nodeId, cancelled, word)
    {
        _overload = overload;
    }

    public FunctionSignature Signature => _overload.FunctionSignature ?? FunctionSignature.Empty;

    // OutputPlaces[i] is the Function output that comes out at call output i, null for the same order. set before the call runs
    public int[]? OutputPlaces { get; set; }

    public bool Return(IReadOnlyList<object?> outputs)
    {
        var values = new object?[_overload.Outputs.Count];
        for (int i = 0; i < Signature.Outputs.Count; i++)
        {
            int from = OutputPlaces is { } places && i < places.Length ? places[i] : i;
            if (from < outputs.Count)
                values[i] = outputs[from];
        }
        return Post(HasExit(ReturnedExit) ? ReturnedExit : "next", new CallAnswer(Signature.Canonical, values));
    }

    public bool Fail(string reason)
    {
        int at = _overload.OutputIndex(ReasonPort);
        if (!HasExit(FailedExit) || at < 0)
        {
            Abandon();
            return false;
        }
        var values = new object?[_overload.Outputs.Count];
        values[at] = reason;
        return Post(FailedExit, new CallAnswer(Signature.Canonical, values));
    }

    private bool HasExit(string exit)
    {
        foreach (var name in _overload.FlowOutputs)
        {
            if (name == exit)
                return true;
        }
        return false;
    }
}
