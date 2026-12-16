// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// what a pick does depends on the card. a call points at it, a function input gets a Function Value wired in,
// a call by name gets name, target and ports - xlinka
public static partial class ScriptGraphEditing
{
    public static readonly LocaleText FunctionStep = LocaleText.Keyed("Loom.Undo.Function", "Pick a Function");

    private static readonly LocaleText ListHolds = LocaleText.Keyed("Loom.Function.ListHolds", "{0} takes {1}, what is wired in here is {2}");
    private static readonly LocaleText NotUsable = LocaleText.Keyed("Loom.Function.NotUsable", "{0} gives {1}, this cannot work with that");

    public const string FunctionPort = "function";

    public static bool TakesFunction(ScriptGraphNode node) => node.Overload?.Definition is { } definition
        && (definition.IsValueCall || definition.TakesFunction != null);

    // whether the card gets the Function list in its drawer
    public static bool PicksFunction(ScriptGraphNode node) => node.Overload?.Definition is { } definition
        && (FunctionSignature.FollowsFunction(definition.Kind) || definition.IsScriptCall || definition.IsScriptRun || definition.IsValueCall
            || definition.TakesFunction != null || definition.ClrType == typeof(FunctionValue));

    // Functions in the nodes own graph first, then the nearest. packed graphs only count on the same object
    public static List<ScriptFunctionChoice> FunctionsFor(ScriptGraphNode node)
    {
        var found = new List<(ScriptFunctionChoice Choice, float Distance)>();
        if (node is not { IsDestroyed: false, World: { ScriptsIfAny: { } scripts } } || node.ShaderSpace != null)
            return new List<ScriptFunctionChoice>();
        var own = node.Group;
        var at = node.Slot.GlobalPosition;
        foreach (var group in scripts.Groups.All)
        {
            bool here = ReferenceEquals(group, own);
            if (!here && !group.IsShown && (own?.Slot == null || !ReferenceEquals(group.Slot, own.Slot)))
                continue;
            foreach (var member in group.Members)
            {
                if (member is not { IsDestroyed: false, Overload: { Definition.Kind: NodeKind.Function, FunctionSignature: { } ports } })
                    continue;
                found.Add((new ScriptFunctionChoice(member, FunctionName(member), ports, here), Math.float3.DistanceSquared(member.Slot.GlobalPosition, at)));
            }
        }
        return found.OrderByDescending(f => f.Choice.Here).ThenBy(f => f.Distance).Select(f => f.Choice).ToList();
    }

    // port is the function input the pick is for, empty means the card itself. one undo step
    public static bool UseFunction(ScriptGraphNode node, ScriptGraphNode function, string port, out string? error)
    {
        error = null;
        if (node is not { IsDestroyed: false, World: { } world } || node.Overload is not { } overload
            || function is not { IsDestroyed: false, Overload.Definition.Kind: NodeKind.Function })
        {
            error = PortGone.Resolve();
            return false;
        }
        var definition = overload.Definition;
        var undo = FindUndo(world);
        using var scope = undo != null ? undo.BeginBatch(FunctionStep) : default;
        try
        {
            if (port.Length > 0)
                return HandFunction(node, port, function, out error);
            if (FunctionSignature.FollowsFunction(definition.Kind))
                return PointFunction(node, function, out error);
            if (definition.ClrType == typeof(FunctionValue))
            {
                NameOn(node, "name", "target", function);
                return true;
            }
            if (definition.IsScriptCall || definition.IsScriptRun)
            {
                NameOn(node, FunctionPort, "target", function);
                return TakeShape(node, function, out error);
            }
            if (TakesFunction(node))
                return node.FindInput(FunctionPort)?.Node.Target == null
                    ? HandFunction(node, FunctionPort, function, out error)
                    : TakeShape(node, function, out error);
            error = DoesNotFit.Resolve();
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            error = NotYours.Resolve();
            return false;
        }
    }

    private static bool HandFunction(ScriptGraphNode node, string port, ScriptGraphNode function, out string? error)
    {
        if (!MayWire(node, false, port))
        {
            error = NotYours.Resolve();
            return false;
        }
        if (TakesFunction(node) && port == FunctionPort && !TakeShape(node, function, out error))
            return false;
        var layout = ScriptCardLayout.For(node, 0);
        float down = layout.TryAnchor(ScriptCardHandleKind.DataInput, port, out var anchor) ? anchor.y : 0f;
        var spot = node.Slot.GlobalPosition + Along(node, 0f, down + ScriptEditorStyle.HeaderHeight + ScriptEditorStyle.Padding + ScriptEditorStyle.RowHeight * 0.5f);
        var value = MakeNear(node, nameof(FunctionValue), null, spot, out error);
        if (value == null)
            return false;
        value.Slot.GlobalPosition -= Along(value, ScriptCardLayout.For(value, 0).Width + ValueGap, 0f);
        InspectorUndo.Record(node.World, SlotExistenceUndoBatch.Created(node.World!, new[] { value.Slot }, AddNodeStep));
        if (!Wire(node, false, port, value, FunctionPort, out error))
            return false;
        NameOn(value, "name", "target", function);
        return true;
    }

    private const float ValueGap = 90f;

    // target stays empty when a search from here finds it anyway, same graph or same object
    // a loose card has no object so its own slot stands in
    private static void NameOn(ScriptGraphNode node, string namePort, string targetPort, ScriptGraphNode function)
    {
        string name = FunctionName(function);
        if (name.Length == 0)
        {
            name = NewFunctionName(function.World!);
            Put(function, "name", GraphValue.Of(name));
        }
        Put(node, namePort, GraphValue.Of(name));
        bool needsTarget = node.Overload?.Definition.ClrType != typeof(FunctionValue);
        var home = function.Group?.Slot;
        bool near = ReferenceEquals(node.Group, function.Group) || (home != null && ReferenceEquals(node.Group?.Slot, home));
        if (node.FindInput(targetPort)?.Node.Target != null)
            return;
        // the target input of a call by name is never allowed to be empty
        Slot? target = near && !needsTarget ? null : near ? home : function.Slot;
        PutReference(node, targetPort, target);
    }

    private static void Put(ScriptGraphNode node, string port, GraphValue value)
    {
        var entry = node.FindValue(port);
        string before = entry?.Json.Value ?? string.Empty;
        var bound = entry?.Reference.Value ?? default;
        node.SetValue(port, value);
        entry = node.FindValue(port)!;
        if (entry.Json.Value != value.ToJson())
            throw new UnauthorizedAccessException();
        InspectorUndo.Record(node, new FieldEditUndoBatch(entry.Json, before, entry.Json.Value, FunctionStep, mergeable: false));
        if (!bound.IsNull)
            InspectorUndo.Record(node, new FieldEditUndoBatch(entry.Reference, bound, entry.Reference.Value, FunctionStep, mergeable: false));
    }

    private static void PutReference(ScriptGraphNode node, string port, IWorldElement? target)
    {
        var entry = node.FindValue(port);
        if (target == null && (entry == null || entry.Reference.Value.IsNull))
            return;
        var before = entry?.Reference.Value ?? default;
        if (target == null)
            node.ClearValue(port);
        else
            node.SetReference(port, target);
        entry = node.FindValue(port)!;
        if (!ReferenceEquals(entry.Reference.Target, target))
            throw new UnauthorizedAccessException();
        InspectorUndo.Record(node, new FieldEditUndoBatch(entry.Reference, before, entry.Reference.Value, FunctionStep, mergeable: false));
    }

    // null when the name or target only turns up at run time, like a function that comes in as an argument
    public static ScriptGraphNode? KnownFunction(ScriptGraphNode node)
    {
        if (node is not { IsDestroyed: false } || node.Overload?.Definition is not { } definition)
            return null;
        if (definition.IsScriptCall || definition.IsScriptRun)
            return Named(node, FunctionPort, "target", ownWhenUnset: false);
        if (definition.ClrType == typeof(FunctionValue))
            return Named(node, "name", "target", ownWhenUnset: true);
        if (!TakesFunction(node))
            return null;
        var from = node.FindInput(FunctionPort)?.Node.Target;
        for (int hops = 0; from is { IsDestroyed: false, NodeType.Value: DataRelayNode } && hops < 64; hops++)
            from = from.FindInput("value")?.Node.Target;
        return from is { IsDestroyed: false, Overload: { } given } && given.Definition.ClrType == typeof(FunctionValue)
            ? Named(from, "name", "target", ownWhenUnset: true) : null;
    }

    public static List<ScriptGraphNode> NamersOf(ScriptGraphNode function)
    {
        var found = new List<ScriptGraphNode>();
        if (function is not { IsDestroyed: false, World.ScriptsIfAny: { } scripts } || FunctionName(function).Length == 0)
            return found;
        foreach (var group in scripts.Groups.All)
        {
            foreach (var member in group.Members)
            {
                if (member is { IsDestroyed: false, Overload.Definition: { } definition }
                    && (definition.ClrType == typeof(FunctionValue) || definition.IsScriptCall || definition.IsScriptRun)
                    && ReferenceEquals(KnownFunction(member), function))
                    found.Add(member);
            }
        }
        return found;
    }

    // one undo step with the rename, rename records its own part. a card that cant be changed keeps the old name and says so
    public static void FollowName(ScriptGraphNode function, List<ScriptGraphNode> namers, Action rename)
    {
        var undo = function.World is { } world ? FindUndo(world) : null;
        using var scope = undo != null ? undo.BeginBatch(ValueStep) : default;
        rename();
        string name = function.IsDestroyed ? string.Empty : FunctionName(function);
        if (name.Length == 0)
            return;
        foreach (var namer in namers)
        {
            if (namer.IsDestroyed)
                continue;
            string port = namer.Overload?.Definition.ClrType == typeof(FunctionValue) ? "name" : FunctionPort;
            if (TypedName(namer, port) == name)
                continue;
            try
            {
                Put(namer, port, GraphValue.Of(name));
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    // empty when all is well, or when the name or the target is only known at run time
    public static string LostFunction(ScriptGraphNode node)
    {
        if (node.Overload?.Definition is not { } definition)
            return string.Empty;
        bool value = definition.ClrType == typeof(FunctionValue);
        if (!value && !definition.IsScriptCall && !definition.IsScriptRun)
            return string.Empty;
        string port = value ? "name" : FunctionPort;
        string name = TypedName(node, port);
        if (name.Length == 0 || node.FindInput(port)?.Node.Target != null || node.FindInput("target")?.Node.Target != null
            || (node.FindValue("target")?.Reference.Target is not Slot && (!value || node.FindValue("target") is { Reference.Value.IsNull: false })))
            return string.Empty;
        return Named(node, port, "target", value) == null ? ScriptFunctionWords.NotThere.WithArgs(name).Resolve() : string.Empty;
    }

    private static string TypedName(ScriptGraphNode node, string port)
        => node.FindValue(port)?.Json.Value is { Length: > 0 } json && TryText(json, out string text) ? text.Trim() : string.Empty;

    private static bool TryText(string json, out string text)
    {
        text = string.Empty;
        try
        {
            text = GraphValue.ParseJson(json).String ?? string.Empty;
            return true;
        }
        catch (GraphFormatException)
        {
            return false;
        }
    }

    private static ScriptGraphNode? Named(ScriptGraphNode node, string namePort, string targetPort, bool ownWhenUnset)
    {
        if (node.FindInput(namePort)?.Node.Target != null || node.FindInput(targetPort)?.Node.Target != null || node.World is not { } world)
            return null;
        string name = TypedName(node, namePort);
        if (name.Length == 0)
            return null;
        var target = node.FindValue(targetPort)?.Reference.Target as Slot;
        if (target == null && (!ownWhenUnset || node.FindValue(targetPort) is { Reference.Value.IsNull: false }))
            return null;
        var groups = new List<ScriptNodeGroup>();
        if (target == null && node.Group is { } own)
        {
            groups.Add(own);
            target = own.Slot;
        }
        if (target is { IsDestroyed: false })
        {
            foreach (var group in world.Scripts.Groups.On(target))
            {
                if (!groups.Contains(group))
                    groups.Add(group);
            }
            if (target.GetComponent<ScriptGraphNode>()?.Group is { } carried && !groups.Contains(carried))
                groups.Add(carried);
        }
        foreach (var group in groups)
        {
            foreach (var member in group.Members)
            {
                if (member is { IsDestroyed: false, Overload.Definition.Kind: NodeKind.Function } && FunctionName(member) == name)
                    return member;
            }
        }
        return null;
    }

    // empty when the card and the Function fit
    public static string ShapeProblem(ScriptGraphNode node, ScriptGraphNode function)
    {
        if (node.Overload is not { } overload || function.Overload?.FunctionSignature is not { } ports)
            return string.Empty;
        bool byPlace = overload.Definition.IsValueCall || overload.Definition.TakesFunction != null;
        if ((overload.FunctionSignature ?? WantedShape(overload)) is not { } own)
            return string.Empty;
        var fit = FunctionFit.Of(ports, own, byPlace);
        return fit.Misfit is { } misfit ? ScriptFunctionWords.Of(FunctionName(function), misfit).Resolve() : string.Empty;
    }

    // wires on ports of the same name stay, a list node only gets its types set
    public static bool TakeShape(ScriptGraphNode node, ScriptGraphNode function, out string? error)
    {
        if (node.Overload is not { } overload || function.Overload?.FunctionSignature is not { } ports)
        {
            error = PortGone.Resolve();
            return false;
        }
        if (overload.Definition.TakesFunction == null)
        {
            // a Call Function Value keeps its own port names when the types already line up
            if (overload.FunctionSignature is { } own && FunctionFit.Of(ports, own, overload.Definition.IsValueCall).Fits)
            {
                error = null;
                return true;
            }
            return SetFunctionPorts(node, ports.Canonical, out error);
        }
        if (ShapeOf(node, overload, function, ports, out error) is not { } signature)
            return false;
        error = null;
        return signature == overload.Signature || TrySetSignature(node, signature, out error);
    }

    // null for a node that calls nothing
    private static FunctionSignature? WantedShape(NodeOverload overload)
    {
        if (overload.Definition.TakesFunction is not { } wanted)
            return null;
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        if (overload.Definition.ClrType.IsGenericTypeDefinition)
        {
            var names = overload.Definition.ClrType.GetGenericArguments();
            for (int i = 0; i < names.Length && i < overload.TypeArguments.Count; i++)
                types[names[i].Name] = overload.TypeArguments[i].Name;
        }
        return FunctionShape.Filled(wanted.Shape, types);
    }

    // null and a problem when the Function has ports the node cant call, or a list is wired in that it doesnt take
    private static string? ShapeOf(ScriptGraphNode node, NodeOverload overload, ScriptGraphNode function, FunctionSignature ports, out string? problem)
    {
        problem = null;
        var definition = overload.Definition;
        var names = definition.ClrType.IsGenericTypeDefinition
            ? definition.ClrType.GetGenericArguments().Select(t => t.Name).ToArray() : Array.Empty<string>();
        var types = overload.TypeArguments.Select(t => t.Name).ToArray();
        var set = new bool[types.Length];
        var (takes, gives) = FunctionShape.Slots(definition.TakesFunction!.Shape);
        bool fits = takes.Count == ports.Inputs.Count && gives.Count == ports.Outputs.Count;
        // goes through what both sides have even when the counts differ, so the problem told is the first one really wrong
        for (int i = 0; i < takes.Count && i < ports.Inputs.Count; i++)
            fits &= Settle(takes[i].Type, ports.Inputs[i].Type.Name);
        for (int i = 0; i < gives.Count && i < ports.Outputs.Count; i++)
            fits &= Settle(gives[i].Type, ports.Outputs[i].Type.Name);
        if (!fits)
        {
            var settled = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Length && i < types.Length; i++)
                settled[names[i]] = types[i];
            var misfit = FunctionFit.Of(ports, FunctionShape.Filled(definition.TakesFunction!.Shape, settled), byPlace: true).Misfit;
            problem = misfit != null ? ScriptFunctionWords.Of(FunctionName(function), misfit).Resolve() : DoesNotFit.Resolve();
            return null;
        }
        string signature = string.Join(",", types);
        if (!node.Language.Registry.TryResolve(definition, signature, out var next, out _))
        {
            problem = NotUsable.WithArgs(FunctionName(function), ports.Outputs[0].Type.Name).Resolve();
            return null;
        }
        foreach (var wire in node.Inputs)
        {
            if (wire.Node.Target is not { IsDestroyed: false, Overload: { } from } || next.InputIndex(wire.Port.Value) is not (int at and >= 0)
                || from.OutputIndex(wire.NodePort.Value) is not (int output and >= 0) || node.Language.Accepts(next.Inputs[at].Type, from.Outputs[output].Type))
                continue;
            problem = ListHolds.WithArgs(FunctionName(function), ports.Inputs[ports.Inputs.Count - 1].Type.Name, from.Outputs[output].Type.Name).Resolve();
            return null;
        }
        return signature;

        bool Settle(string token, string type)
        {
            int own = Array.IndexOf(names, token);
            if (own < 0)
                return token == type;
            if (set[own])
                return types[own] == type;
            set[own] = true;
            types[own] = type;
            return true;
        }
    }
}
