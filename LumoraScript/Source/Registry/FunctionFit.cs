// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// a port that moved up or down on one side still matches by name. a function value matches by type in order when
// the names differ, its call is made for a shape and not for one Function. a misfit names the first wrong port - xlinka
public sealed class FunctionFit
{
    private const int MostKept = 512;

    private static readonly FunctionFit InOrder = new(null, null, null);
    private static readonly Dictionary<(string Function, string Call, bool ByPlace), FunctionFit> Kept = new();

    // Inputs[i] is the call input that goes into Function input i, Outputs[i] the Function output that comes out at call
    // output i. null when the order is the same
    public int[]? Inputs { get; }
    public int[]? Outputs { get; }

    public FunctionMisfit? Misfit { get; }

    public bool Fits => Misfit == null;

    private FunctionFit(int[]? inputs, int[]? outputs, FunctionMisfit? misfit)
    {
        Inputs = inputs;
        Outputs = outputs;
        Misfit = misfit;
    }

    public static FunctionFit Of(FunctionSignature function, FunctionSignature call, bool byPlace)
    {
        if (function.Canonical == call.Canonical)
            return InOrder;
        var key = (function.Canonical, call.Canonical, byPlace);
        lock (Kept)
        {
            if (Kept.TryGetValue(key, out var known))
                return known;
        }
        var made = Match(function, call, byPlace);
        lock (Kept)
        {
            if (Kept.Count >= MostKept)
                Kept.Clear();
            Kept[key] = made;
        }
        return made;
    }

    public object?[] Arguments(object?[] given) => Placed(Inputs, given);

    public object?[] Answers(object?[] given) => Placed(Outputs, given);

    private static object?[] Placed(int[]? places, object?[] given)
    {
        if (places == null)
            return given;
        var placed = new object?[places.Length];
        for (int i = 0; i < places.Length; i++)
            placed[i] = places[i] < given.Length ? given[places[i]] : null;
        return placed;
    }

    private static FunctionFit Match(FunctionSignature function, FunctionSignature call, bool byPlace)
    {
        if (SameNames(function.Inputs, call.Inputs) && SameNames(function.Outputs, call.Outputs))
        {
            var byName = Named(function, call);
            if (byName.Fits || !byPlace)
                return byName;
        }
        return byPlace ? Placed(function, call) : Named(function, call);
    }

    private static FunctionFit Named(FunctionSignature function, FunctionSignature call)
    {
        var inputs = new int[function.Inputs.Count];
        for (int i = 0; i < inputs.Length; i++)
        {
            var wanted = function.Inputs[i];
            inputs[i] = IndexOf(call.Inputs, wanted.Name);
            if (inputs[i] < 0)
                return Off(FunctionMisfitKind.InputMissing, wanted.Name, wanted.Type, null);
            var given = call.Inputs[inputs[i]].Type;
            if (!ScriptTypes.Accepts(wanted.Type, given))
                return Off(FunctionMisfitKind.InputType, wanted.Name, wanted.Type, given);
        }
        foreach (var port in call.Inputs)
        {
            if (IndexOf(function.Inputs, port.Name) < 0)
                return Off(FunctionMisfitKind.InputExtra, port.Name, null, port.Type);
        }
        var outputs = new int[call.Outputs.Count];
        for (int i = 0; i < outputs.Length; i++)
        {
            var wanted = call.Outputs[i];
            outputs[i] = IndexOf(function.Outputs, wanted.Name);
            if (outputs[i] < 0)
                return Off(FunctionMisfitKind.OutputExtra, wanted.Name, wanted.Type, null);
            var given = function.Outputs[outputs[i]].Type;
            if (!ScriptTypes.Accepts(wanted.Type, given))
                return Off(FunctionMisfitKind.OutputType, wanted.Name, wanted.Type, given);
        }
        foreach (var port in function.Outputs)
        {
            if (IndexOf(call.Outputs, port.Name) < 0)
                return Off(FunctionMisfitKind.OutputMissing, port.Name, null, port.Type);
        }
        return new FunctionFit(inputs, outputs, null);
    }

    private static FunctionFit Placed(FunctionSignature function, FunctionSignature call)
    {
        for (int i = 0; i < function.Inputs.Count; i++)
        {
            var wanted = function.Inputs[i];
            if (i >= call.Inputs.Count)
                return Off(FunctionMisfitKind.InputMissing, wanted.Name, wanted.Type, null);
            if (!ScriptTypes.Accepts(wanted.Type, call.Inputs[i].Type))
                return Off(FunctionMisfitKind.InputType, wanted.Name, wanted.Type, call.Inputs[i].Type);
        }
        if (call.Inputs.Count > function.Inputs.Count)
            return Off(FunctionMisfitKind.InputExtra, call.Inputs[function.Inputs.Count].Name, null, call.Inputs[function.Inputs.Count].Type);
        for (int i = 0; i < call.Outputs.Count; i++)
        {
            var wanted = call.Outputs[i];
            if (i >= function.Outputs.Count)
                return Off(FunctionMisfitKind.OutputExtra, wanted.Name, wanted.Type, null);
            if (!ScriptTypes.Accepts(wanted.Type, function.Outputs[i].Type))
                return Off(FunctionMisfitKind.OutputType, function.Outputs[i].Name, wanted.Type, function.Outputs[i].Type);
        }
        if (function.Outputs.Count > call.Outputs.Count)
            return Off(FunctionMisfitKind.OutputMissing, function.Outputs[call.Outputs.Count].Name, null, function.Outputs[call.Outputs.Count].Type);
        return InOrder;
    }

    private static FunctionFit Off(FunctionMisfitKind kind, string port, ScriptType? wanted, ScriptType? given)
        => new(null, null, new FunctionMisfit(kind, port, wanted?.Name ?? string.Empty, given?.Name ?? string.Empty));

    private static bool SameNames(PortList a, PortList b)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var port in a)
        {
            if (IndexOf(b, port.Name) < 0)
                return false;
        }
        return true;
    }

    private static int IndexOf(PortList ports, string name)
    {
        for (int i = 0; i < ports.Count; i++)
        {
            if (string.Equals(ports[i].Name, name, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }
}
