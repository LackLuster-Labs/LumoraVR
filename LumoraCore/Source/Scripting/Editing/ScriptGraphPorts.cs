// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// every Return and call follows in the same undo step
// wires find the port by name so a rename takes them along - xlinka
public static partial class ScriptGraphEditing
{
    public static readonly LocaleText PortsStep = LocaleText.Keyed("Loom.Undo.Ports", "Change Inputs and Outputs");

    private static readonly LocaleText NameEmpty = LocaleText.Keyed("Loom.Ports.NameEmpty", "a name starts with a letter and holds letters, digits and _");
    private static readonly LocaleText NameTaken = LocaleText.Keyed("Loom.Ports.NameTaken", "there already is one called {0}");
    private static readonly LocaleText NameKept = LocaleText.Keyed("Loom.Ports.NameKept", "Loom needs the name {0} itself, pick another");
    private static readonly LocaleText PortGone = LocaleText.Keyed("Loom.Ports.Gone", "that one is gone");
    private static readonly LocaleText NotYours = LocaleText.Keyed("Loom.Card.MayNotChange", "you may not change that node");

    private const string FirstFunctionName = "MyFunction";

    // the node whose "sig" holds the ports this card lists, a Return edits what its Function gives
    public static ScriptGraphNode? PortOwner(ScriptGraphNode? node)
    {
        if (node is not { IsDestroyed: false } || node.Overload is not { } overload)
            return null;
        if (overload.Definition.HasPorts)
            return node;
        return overload.Definition.Kind == NodeKind.Return && FunctionOf(node) is { } function ? function : null;
    }

    public static ScriptGraphNode? FunctionOf(ScriptGraphNode node)
        => node.FindValue("fn")?.Reference.Target is ScriptGraphNode { IsDestroyed: false, Overload.Definition.Kind: NodeKind.Function } function
            ? function : null;

    public static PortList? PortsOf(ScriptGraphNode? owner, bool gives)
        => owner is { IsDestroyed: false, Overload.FunctionSignature: { } signature } ? (gives ? signature.Outputs : signature.Inputs) : null;

    // null type takes the type of the port before it
    public static bool AddPort(ScriptGraphNode owner, bool gives, string? type, out string? added, out string? error)
    {
        added = null;
        if (PortsOf(owner, gives) is not { } ports)
        {
            error = PortGone.Resolve();
            return false;
        }
        var signature = owner.Overload!.FunctionSignature!;
        type ??= ports.Count > 0 ? ports[ports.Count - 1].Type.Name : ScriptTypes.Float.Name;
        string name = NewPortName(owner, signature, gives);
        var (takes, hands) = Listed(signature);
        (gives ? hands : takes).Add((name, type));
        if (!Reshape(owner, takes, hands, out error))
            return false;
        added = name;
        return true;
    }

    public static bool RemovePort(ScriptGraphNode owner, bool gives, int index, out string? error)
    {
        if (PortsOf(owner, gives) is not { } ports || (uint)index >= (uint)ports.Count)
        {
            error = PortGone.Resolve();
            return false;
        }
        var (takes, hands) = Listed(owner.Overload!.FunctionSignature!);
        (gives ? hands : takes).RemoveAt(index);
        return Reshape(owner, takes, hands, out error);
    }

    public static bool MovePort(ScriptGraphNode owner, bool gives, int index, int step, out string? error)
    {
        error = null;
        if (PortsOf(owner, gives) is not { } ports || (uint)index >= (uint)ports.Count)
        {
            error = PortGone.Resolve();
            return false;
        }
        int to = index + step;
        if ((uint)to >= (uint)ports.Count)
            return true;
        var (takes, hands) = Listed(owner.Overload!.FunctionSignature!);
        var side = gives ? hands : takes;
        (side[index], side[to]) = (side[to], side[index]);
        return Reshape(owner, takes, hands, out error);
    }

    // wires that stop fitting stay and the check marks them, as with any other type change. a typed value the new type
    // cannot hold goes
    public static bool SetPortType(ScriptGraphNode owner, bool gives, int index, string type, out string? error)
    {
        if (PortsOf(owner, gives) is not { } ports || (uint)index >= (uint)ports.Count)
        {
            error = PortGone.Resolve();
            return false;
        }
        if (!ScriptTypes.TryGet(type, out _))
        {
            error = DoesNotFit.Resolve();
            return false;
        }
        var (takes, hands) = Listed(owner.Overload!.FunctionSignature!);
        var side = gives ? hands : takes;
        string name = side[index].Name;
        side[index] = (name, type);
        return Reshape(owner, takes, hands, out error, retyped: name);
    }

    private static readonly LocaleText DoesNotFit = LocaleText.Keyed("Loom.Card.DoesNotFit", "that does not fit this node");

    public static bool RenamePort(ScriptGraphNode owner, bool gives, int index, string typed, out string? error)
    {
        error = null;
        if (PortsOf(owner, gives) is not { } ports || (uint)index >= (uint)ports.Count)
        {
            error = PortGone.Resolve();
            return false;
        }
        string old = ports[index].Name;
        string name = PlainName(typed);
        if (name == old)
            return true;
        if (!NodePort.IsValidName(name))
        {
            error = NameEmpty.Resolve();
            return false;
        }
        if (FunctionSignature.IsReserved(name))
        {
            error = NameKept.WithArgs(name).Resolve();
            return false;
        }
        var signature = owner.Overload!.FunctionSignature!;
        if (Names(signature.Inputs, name) || Names(signature.Outputs, name))
        {
            error = NameTaken.WithArgs(name).Resolve();
            return false;
        }
        var (takes, hands) = Listed(signature);
        var side = gives ? hands : takes;
        side[index] = (name, side[index].Type);
        return Reshape(owner, takes, hands, out error, old, name);
    }

    // letters, digits and _ only, a new word starts with a capital. "Max speed (m/s)" comes out as maxSpeedMS
    public static string PlainName(string? typed)
    {
        var name = new StringBuilder();
        bool word = false;
        foreach (char c in (typed ?? string.Empty).Trim())
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                word = name.Length > 0;
                continue;
            }
            if (name.Length == 0 && !char.IsAsciiLetter(c))
                continue;
            name.Append(word ? char.ToUpperInvariant(c) : c);
            word = false;
            if (name.Length == NodePort.MaxNameLength)
                break;
        }
        return name.ToString();
    }

    private static (List<(string Name, string Type)> Takes, List<(string Name, string Type)> Gives) Listed(FunctionSignature signature)
    {
        var takes = new List<(string, string)>();
        var gives = new List<(string, string)>();
        foreach (var port in signature.Inputs)
            takes.Add((port.Name, port.Type.Name));
        foreach (var port in signature.Outputs)
            gives.Add((port.Name, port.Type.Name));
        return (takes, gives);
    }

    private static string Spelled(List<(string Name, string Type)> takes, List<(string Name, string Type)> gives)
    {
        var text = new StringBuilder();
        foreach (var side in new[] { takes, gives })
        {
            if (ReferenceEquals(side, gives))
                text.Append(FunctionSignature.Bar);
            for (int i = 0; i < side.Count; i++)
                text.Append(i > 0 ? "," : string.Empty).Append(side[i].Name).Append(':').Append(side[i].Type);
        }
        return text.ToString();
    }

    // a, b, c for inputs and result, result2 for outputs, skipping names the Function or any call to it already uses
    private static string NewPortName(ScriptGraphNode owner, FunctionSignature signature, bool gives)
    {
        var cards = FollowersOf(owner);
        cards.Add(owner);
        for (int i = 0; ; i++)
        {
            string name = gives ? i == 0 ? "result" : "result" + (i + 1).ToString(CultureInfo.InvariantCulture)
                : i < 26 ? ((char)('a' + i)).ToString() : "a" + (i - 24).ToString(CultureInfo.InvariantCulture);
            if (FunctionSignature.IsReserved(name) || Names(signature.Inputs, name) || Names(signature.Outputs, name)
                || cards.Exists(card => UsesPortName(card, name)))
                continue;
            return name;
        }
    }

    // check every field can be written before writing the first, half a changed Function is worse than none
    private static bool Reshape(ScriptGraphNode owner, List<(string Name, string Type)> takes, List<(string Name, string Type)> gives,
        out string? error, string? from = null, string? to = null, string? retyped = null)
    {
        string next = Spelled(takes, gives);
        var registry = owner.Language.Registry;
        if (!registry.TryGetDefinition(owner.NodeType.Value ?? string.Empty, out var definition)
            || !registry.TryResolve(definition, next, out _, out error))
        {
            error = DoesNotFit.Resolve();
            return false;
        }
        var cards = new List<ScriptGraphNode> { owner };
        cards.AddRange(FollowersOf(owner));
        foreach (var card in cards)
        {
            if (!ScriptGraphOverloads.CanWrite(card.Signature))
            {
                error = NotYours.Resolve();
                return false;
            }
        }
        var names = new List<(Sync<string> Field, string Name)>();
        if (from != null && to != null)
        {
            foreach (var card in cards)
                CollectNames(card, from, to, names);
            foreach (var (field, _) in names)
            {
                if (!ScriptGraphOverloads.CanWrite(field))
                {
                    error = NotYours.Resolve();
                    return false;
                }
            }
        }

        var drops = new List<IUndoBatch>();
        var edits = new List<IUndoBatch>();
        bool whole = true;
        try
        {
            foreach (var (field, name) in names)
            {
                string before = field.Value;
                field.Value = name;
                whole &= field.Value == name;
                drops.Add(new FieldEditUndoBatch(field, before, name, PortsStep, mergeable: false));
            }
            foreach (var card in cards)
                whole &= TakePorts(card, next, drops, edits);
            if (whole && retyped != null)
            {
                foreach (var card in cards)
                    ClearUnfit(card, retyped, drops);
            }
        }
        catch (UnauthorizedAccessException)
        {
            whole = false;
        }
        drops.AddRange(edits);
        if (!whole)
        {
            for (int i = drops.Count - 1; i >= 0; i--)
                drops[i].Undo();
            error = NotYours.Resolve();
            return false;
        }
        if (drops.Count > 0)
            Record(owner.World!, PortsStep, drops);
        error = null;
        return true;
    }

    // every field holding the old name. a leftover entry that already has the new name swaps with it, or it would be found
    // first and the wire would read as gone - xlinka
    private static void CollectNames(ScriptGraphNode card, string from, string to, List<(Sync<string>, string)> into)
    {
        if (card.Overload is not { } overload)
            return;
        void Swap(Sync<string> field)
        {
            if (field.Value == from)
                into.Add((field, to));
            else if (field.Value == to)
                into.Add((field, from));
        }
        if (overload.InputIndex(from) >= 0)
        {
            foreach (var wire in card.Inputs)
                Swap(wire.Port);
            foreach (var value in card.Values)
                Swap(value.Port);
        }
        if (overload.OutputIndex(from) < 0 || card.Board is not { } board)
            return;
        foreach (var reader in board.Nodes)
        {
            foreach (var wire in reader.Inputs)
            {
                if (ReferenceEquals(wire.Node.Target, card) && wire.NodePort.Value == from)
                    into.Add((wire.NodePort, to));
            }
        }
    }

    private static void ClearUnfit(ScriptGraphNode card, string port, List<IUndoBatch> drops)
    {
        if (card.Overload is not { } overload || overload.InputIndex(port) is not (int index and >= 0) || card.FindValue(port) is not { } value)
            return;
        var type = overload.Inputs[index].Type;
        if (!string.IsNullOrEmpty(value.Json.Value) && !Holds(value.Json.Value, type))
        {
            string json = value.Json.Value;
            value.Json.Value = string.Empty;
            drops.Add(new FieldEditUndoBatch(value.Json, json, string.Empty, PortsStep, mergeable: false));
        }
        if (!value.Reference.Value.IsNull && !type.ClrType.IsInstanceOfType(value.Reference.Target))
        {
            var bound = value.Reference.Value;
            value.Reference.Target = null!;
            drops.Add(new FieldEditUndoBatch(value.Reference, bound, value.Reference.Value, PortsStep, mergeable: false));
        }
    }

    private static bool Holds(string json, ScriptType type)
    {
        try
        {
            return GraphValue.ParseJson(json).TryValidate(type, out _);
        }
        catch (GraphFormatException)
        {
            return false;
        }
    }

    public static string FunctionName(ScriptGraphNode function) => TypedName(function, "name");

    // first free of MyFunction, MyFunction2 and on across the world. two with the same name never run in one graph and a call
    // by name has to mean just one - xlinka
    private static string NewFunctionName(World world)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (world.ScriptsIfAny is { } scripts)
        {
            foreach (var group in scripts.Groups.All)
            {
                foreach (var node in group.Members)
                {
                    if (node is { IsDestroyed: false, Overload.Definition.Kind: NodeKind.Function })
                        taken.Add(FunctionName(node));
                }
            }
        }
        for (int i = 1; ; i++)
        {
            string name = i == 1 ? FirstFunctionName : FirstFunctionName + i.ToString(CultureInfo.InvariantCulture);
            if (!taken.Contains(name))
                return name;
        }
    }

    // one undo step for the Function, its name and its Return
    public static ScriptGraphNode? PlaceFunction(World world, string? signature, Math.float3 at, Math.float3 facing, out string? error,
        NodeBoard? beside = null, float size = 1f, Math.floatQ? turn = null)
    {
        var function = PlaceNode(world, nameof(Function), signature, at, facing, out error, GraphKind.Script, beside, size, record: false, turn);
        if (function == null)
            return null;
        ScriptGraphNode? back = null;
        try
        {
            function.SetValue("name", GraphValue.Of(NewFunctionName(world)));
            back = MakeReturn(function, out error);
        }
        catch (UnauthorizedAccessException)
        {
            error = NotYours.Resolve();
        }
        if (back == null)
        {
            function.Slot.Destroy();
            return null;
        }
        InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { function.Slot, back.Slot }, AddNodeStep));
        return function;
    }

    // the caller records the undo
    private static ScriptGraphNode? MakeReturn(ScriptGraphNode function, out string? error)
    {
        var spot = function.Slot.GlobalPosition + Along(function, ScriptCardLayout.For(function, 0).Width + ReturnGap, 0f);
        var back = MakeNear(function, nameof(Return), function.Overload!.Signature, spot, out error);
        if (back == null)
            return null;
        back.SetReference("fn", function);
        if (function.ConnectExit("next", back, "in", out error))
            return back;
        back.Slot.Destroy();
        return null;
    }

    // a Function made from a Return runs into that one, anything else gets a new Return
    private static void FinishFunction(ScriptGraphNode function, ScriptGraphNode asker)
    {
        function.SetValue("name", GraphValue.Of(NewFunctionName(function.World!)));
        if (asker.Overload?.Definition.Kind != NodeKind.Return)
        {
            if (MakeReturn(function, out _) is { } back)
                InspectorUndo.Record(function.World, SlotExistenceUndoBatch.Created(function.World!, new[] { back.Slot }, AddNodeStep));
            return;
        }
        if (asker.Board is { } board && !board.Nodes.Any(node => node.Exits.Any(exit => ReferenceEquals(exit.Node.Target, asker))))
            Wire(function, true, "next", asker, "in", out _);
    }

    private const float ReturnGap = 260f;
}
