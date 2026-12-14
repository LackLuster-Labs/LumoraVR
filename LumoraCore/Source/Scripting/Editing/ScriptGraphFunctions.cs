// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// two runs of steps, releases first then new signatures, so undo restores every signature before any wire -xlinka
public static partial class ScriptGraphEditing
{
    // points a Return, Call Function or Evaluate Function at a Function and copies its ports, one undo step
    private static bool PointFunction(ScriptGraphNode user, ScriptGraphNode function, out string? error)
    {
        error = null;
        if (function.Overload is not { Definition.Kind: NodeKind.Function } shape)
        {
            error = $"a {user.Title} points at a Function";
            return false;
        }
        var entry = user.FindValue("fn");
        if (!ReferenceEquals(user.Board, function.Board)
            && !(entry != null ? entry.Reference.IsWriteAllowed() && entry.Json.IsWriteAllowed() : user.Values.IsWriteAllowed()))
        {
            error = "you may not change that node";
            return false;
        }
        if (!TryJoin(user, function, out var merge, out error))
            return false;
        var records = new List<IUndoBatch>();
        if (merge != null)
            records.Add(merge);
        var before = entry?.Reference.Value;
        try
        {
            user.SetReference("fn", function);
        }
        catch (UnauthorizedAccessException)
        {
            merge?.Undo();
            error = "you may not change that node";
            return false;
        }
        if (user.FindValue("fn") is not { } set || !ReferenceEquals(set.Reference.Target, function))
        {
            merge?.Undo();
            error = "you may not change that node";
            return false;
        }
        records.Add(new FieldEditUndoBatch(set.Reference, before ?? default(RefID), set.Reference.Value, ValueStep));

        var edits = new List<IUndoBatch>();
        if (!TakePorts(user, shape.Signature, records, edits))
        {
            for (int i = records.Count - 1; i >= 0; i--)
                records[i].Undo();
            error = "you may not change that node";
            return false;
        }
        records.AddRange(edits);
        Record(user.World!, ValueStep, records);
        return true;
    }

    private static bool SetFunctionPorts(ScriptGraphNode function, string signature, out string? error)
    {
        error = null;
        var drops = new List<IUndoBatch>();
        var edits = new List<IUndoBatch>();
        if (!TakePorts(function, signature, drops, edits))
        {
            error = "you may not change that node";
            return false;
        }
        foreach (var user in FollowersOf(function))
            TakePorts(user, signature, drops, edits);
        drops.AddRange(edits);
        if (drops.Count > 0)
            Record(function.World!, ValueStep, drops);
        return true;
    }

    // a value wire let go on the title of a Function, its Return or a call. a Function shows its inputs as outputs so
    // it takes a wire from an input, a Return only takes values, a call takes either
    public static bool TakesPortByWire(ScriptGraphNode? onto, ScriptCardHandleKind from)
    {
        if (onto is not { IsDestroyed: false } || onto.Language.Kind != GraphKind.Script || onto.Overload is not { } overload
            || from is not (ScriptCardHandleKind.DataOutput or ScriptCardHandleKind.DataInput))
            return false;
        var kind = overload.Definition.Kind;
        if (kind == NodeKind.Function)
            return from == ScriptCardHandleKind.DataInput;
        if (kind == NodeKind.Return)
            return from == ScriptCardHandleKind.DataOutput;
        return overload.Definition.HasPorts || FunctionSignature.FollowsFunction(kind);
    }

    // the Function, or a call carrying its own ports, gains a port typed like the far end of the wire and named after
    // it, then the wire goes on that port. one undo step for both - xlinka
    public static bool AddPortByWire(ScriptGraphNode onto, ScriptGraphNode other, string otherPort, ScriptCardHandleKind otherKind,
        out string? added, out string? error)
    {
        added = null;
        error = null;
        if (onto is not { IsDestroyed: false } || other is not { IsDestroyed: false } || onto.Overload is not { } overload
            || other.Overload is not { } far)
        {
            error = "that node is gone";
            return false;
        }
        if (ReferenceEquals(onto, other) || !TakesPortByWire(onto, otherKind))
        {
            error = "that wire adds no port here";
            return false;
        }
        var owner = overload.Definition.HasPorts ? onto : onto.FindValue("fn")?.Reference.Target as ScriptGraphNode;
        if (owner is not { IsDestroyed: false } || owner.Overload?.FunctionSignature is not { } signature)
        {
            error = $"point this {onto.Title} at a Function first";
            return false;
        }

        bool fromOutput = otherKind == ScriptCardHandleKind.DataOutput;
        int index = fromOutput ? far.OutputIndex(otherPort) : far.ConnectableInputIndex(otherPort);
        if (index < 0)
        {
            error = "that port is gone";
            return false;
        }
        var type = fromOutput ? far.Outputs[index].Type : far.Inputs[index].Type;
        if (!ScriptTypes.TryGet(type.Name, out _))
        {
            error = $"a function cannot take or give {type.Name}";
            return false;
        }
        // a value into a call is something the Function takes, one out of a call something it gives
        bool takes = overload.Definition.Kind == NodeKind.Function || (overload.Definition.Kind != NodeKind.Return && fromOutput);
        string name = FreePortName(otherPort, signature, onto, owner);
        string port = name + ":" + type.Name;
        string text = signature.Canonical;
        int bar = text.IndexOf(FunctionSignature.Bar);
        string inputs = text[..bar];
        string outputs = text[(bar + 1)..];
        string next = takes
            ? (inputs.Length > 0 ? inputs + "," : string.Empty) + port + FunctionSignature.Bar + outputs
            : inputs + FunctionSignature.Bar + (outputs.Length > 0 ? outputs + "," : string.Empty) + port;
        if (!FunctionSignature.TryParse(next, out _, out error))
            return false;

        var undo = FindUndo(onto.World!);
        using var scope = undo != null ? undo.BeginBatch(WireStep) : default;
        if (!SetFunctionPorts(owner, next, out error))
            return false;
        // a value going in lands on the card it was let go on, a Function hands its new input out to the wire's end
        bool wired = fromOutput
            ? Wire(onto, false, name, other, otherPort, out error)
            : Wire(other, false, otherPort, onto, name, out error);
        if (!wired)
            return false;
        added = name;
        return true;
    }

    // the far ports name when nothing on either card has it, else with 2, 3 and on after it
    private static string FreePortName(string wanted, FunctionSignature signature, ScriptGraphNode onto, ScriptGraphNode owner)
    {
        string root = NodePort.IsValidName(wanted) ? wanted : "value";
        for (int i = 1; ; i++)
        {
            string name = i == 1 ? root : root + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!NodePort.IsValidName(name) || FunctionSignature.IsReserved(name) || Names(signature.Inputs, name)
                || Names(signature.Outputs, name) || UsesPortName(onto, name) || UsesPortName(owner, name))
                continue;
            return name;
        }
    }

    private static bool Names(PortList ports, string name)
    {
        foreach (var port in ports)
        {
            if (port.Name == name)
                return true;
        }
        return false;
    }

    private static bool UsesPortName(ScriptGraphNode node, string name)
    {
        if (node.Overload is not { } overload)
            return false;
        if (overload.InputIndex(name) >= 0 || overload.OutputIndex(name) >= 0)
            return true;
        for (int i = 0; i < overload.FlowInputs.Count; i++)
        {
            if (overload.FlowInputs[i] == name)
                return true;
        }
        for (int i = 0; i < overload.FlowOutputs.Count; i++)
        {
            if (overload.FlowOutputs[i] == name)
                return true;
        }
        return false;
    }

    // Returns and calls in the Function's graph that point at it
    private static List<ScriptGraphNode> FollowersOf(ScriptGraphNode function)
    {
        var found = new List<ScriptGraphNode>();
        if (function?.Board is not { } space)
            return found;
        foreach (var node in space.Nodes)
        {
            if (ReferenceEquals(node, function) || node.Overload is not { } overload || !FunctionSignature.FollowsFunction(overload.Definition.Kind))
                continue;
            if (ReferenceEquals(node.FindValue("fn")?.Reference.Target, function))
                found.Add(node);
        }
        return found;
    }

    private static bool TakePorts(ScriptGraphNode node, string signature, List<IUndoBatch> drops, List<IUndoBatch> edits)
    {
        if (node == null || node.IsDestroyed)
            return false;
        var registry = node.Language.Registry;
        if (!registry.TryGetDefinition(node.NodeType.Value ?? string.Empty, out var definition)
            || !registry.TryResolveSaved(definition, node.NodeType.Value, signature, out var next, out _))
            return false;
        string current = node.Signature.Value ?? string.Empty;
        // same ports spelled differently count as no change
        bool changes = (node.Overload?.Signature ?? current) != next.Signature;
        if (changes && !node.Signature.IsWriteAllowed())
            return false;
        DropStalePorts(node, next, drops);
        if (!changes)
            return true;
        try
        {
            node.Signature.Value = next.Signature;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        if (node.Signature.Value != next.Signature)
            return false;
        edits.Add(new FieldEditUndoBatch(node.Signature, current, next.Signature, ValueStep));
        return true;
    }

    private static void DropStalePorts(ScriptGraphNode node, NodeOverload next, List<IUndoBatch> drops)
    {
        var inputs = new List<(string Port, ScriptGraphNode From, string FromPort)>();
        foreach (var wire in node.Inputs)
        {
            string port = wire.Port.Value ?? string.Empty;
            if (wire.Node.Target is { } from && next.InputIndex(port) < 0)
                inputs.Add((port, from, wire.NodePort.Value ?? string.Empty));
        }
        foreach (var (port, from, fromPort) in inputs)
            Unwired(node, port, from, fromPort, drops);

        if (node.Board is { } space)
        {
            var readers = new List<(ScriptGraphNode Reader, string Port, string FromPort)>();
            foreach (var other in space.Nodes)
            {
                if (ReferenceEquals(other, node))
                    continue;
                foreach (var wire in other.Inputs)
                {
                    string output = wire.NodePort.Value ?? string.Empty;
                    if (ReferenceEquals(wire.Node.Target, node) && next.OutputIndex(output) < 0)
                        readers.Add((other, wire.Port.Value ?? string.Empty, output));
                }
            }
            foreach (var (reader, port, output) in readers)
                Unwired(reader, port, node, output, drops);
        }

        foreach (var value in node.Values)
        {
            string port = value.Port.Value ?? string.Empty;
            if (FunctionSignature.IsReserved(port) || next.InputIndex(port) >= 0)
                continue;
            try
            {
                if (!string.IsNullOrEmpty(value.Json.Value))
                {
                    string json = value.Json.Value;
                    value.Json.Value = string.Empty;
                    if (string.IsNullOrEmpty(value.Json.Value))
                        drops.Add(new FieldEditUndoBatch(value.Json, json, string.Empty, ValueStep));
                }
                if (!value.Reference.Value.IsNull)
                {
                    var bound = value.Reference.Value;
                    value.Reference.Target = null!;
                    if (value.Reference.Value.IsNull)
                        drops.Add(new FieldEditUndoBatch(value.Reference, bound, value.Reference.Value, ValueStep));
                }
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void Unwired(ScriptGraphNode reader, string port, ScriptGraphNode from, string fromPort, List<IUndoBatch> drops)
    {
        try
        {
            reader.DisconnectInput(port);
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        if (reader.FindInput(port)?.Node.Target == null)
            drops.Add(new ScriptWireUndo(reader, false, port, from, fromPort, null, string.Empty));
    }
}
