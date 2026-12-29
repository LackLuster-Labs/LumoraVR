// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

// one undo step per op. a script node lives on its own slot, wiring two nodes joins them
// a shader node stays in its material's graph and two shader graphs never join
// show and hide leave the slot switch on, off is what stops nodes -xlinka
public static partial class ScriptGraphEditing
{
    public static readonly LocaleText UnpackStep = LocaleText.Keyed("Loom.Undo.Unpack", "Unpack Nodes");
    public static readonly LocaleText PackStep = LocaleText.Keyed("Loom.Undo.Pack", "Pack Nodes");
    public static readonly LocaleText WireStep = LocaleText.Keyed("Loom.Undo.Wire", "Wire Nodes");
    public static readonly LocaleText AddNodeStep = LocaleText.Keyed("Loom.Undo.AddNode", "Add Node");
    public static readonly LocaleText ValueStep = LocaleText.Keyed("Loom.Undo.Value", "Set Node Value");
    public static readonly LocaleText JoinStep = LocaleText.Keyed("Loom.Undo.Join", "Join Groups");
    public static readonly LocaleText CutStep = LocaleText.Keyed("Loom.Undo.Cut", "Cut Wires");
    public static readonly LocaleText ConvertStep = LocaleText.Keyed("Loom.Undo.Convert", "Convert Wire");
    public static readonly LocaleText RelayStep = LocaleText.Keyed("Loom.Undo.Relay", "Add Relay");

    // relay node types for data and flow wires
    public const string DataRelayNode = "Relay";
    public const string FlowRelayNode = "FlowRelay";

    // slot name for the group object a shader node placement creates
    public const string GroupSlotName = "Nodes";

    private const string TwoShaders =
        "those nodes are in two different shader graphs, which never join: place the node again inside the graph that needs it";

    private const string TwoKinds = "a shader node and a script node never join";

    private static readonly string[] ConversionNodes =
    {
        "ToText", "ToFloat", "ToInt", "ToDouble", "ToLong", "ToUInt", "ToULong", "ToShort", "ToUShort", "ToByte", "ToSByte", "ToHalf",
        "Parse",
        "JsonParseObject", "JsonParseArray", "JsonParse", "JsonToText", "JsonAsObject", "JsonAsArray", "JsonFromValue", "JsonToValue",
    };

    private const float BodyDepth = 0.01f;
    private const float BodyGap = 0.002f;

    // at is the cards top centre. a script node near a graph takes on its transform, a lone one gets a world slot
    // shader nodes start in an unbound group till theyre wired to a material
    // record false lets the caller own the undo step, with no turn the card faces facing upright - xlinka
    public static ScriptGraphNode? PlaceNode(World world, string type, string? signature, Math.float3 at, Math.float3 facing,
        out string? error, GraphKind kind = GraphKind.Script, NodeBoard? beside = null, float size = 1f, bool record = true,
        Math.floatQ? turn = null)
    {
        if (!Resolves(GraphLanguage.For(kind), type, signature, out _, out error))
            return null;
        size = size > 1e-4f && float.IsFinite(size) ? size : 1f;
        if (kind == GraphKind.Script)
            return PlaceScriptNode(world, type, signature, at, facing, beside, size, record, turn, out error);
        var space = MakeGroup(world, at, facing, size, turn, out error);
        if (space == null)
            return null;
        var group = space.Slot.Parent!;
        var place = Math.float3.Zero;
        ScriptGraphNode? node = null;
        try
        {
            node = MakeNode(space, type, signature, place, out error);
            if (node != null)
                node.Slot.LocalPosition.Value = new Math.float3(-ScriptCardLayout.For(node, 0).Width * ScriptEditorStyle.CardScale * 0.5f, 0f, 0f);
        }
        finally
        {
            // destroy the group if nothing got placed in it
            if (node == null && !group.IsDestroyed)
                group.Destroy();
        }
        if (node != null && record)
            InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { group }, AddNodeStep));
        return node;
    }

    // next to a graph it goes under that graph's own object so it moves and packs with the rest. a world root node never
    // moves a group's home but it would get left behind when the object goes -xlinka
    private static ScriptGraphNode? PlaceScriptNode(World world, string type, string? signature, Math.float3 at, Math.float3 facing,
        NodeBoard? beside, float size, bool record, Math.floatQ? turn, out string? error)
    {
        error = null;
        ScriptGraphNode? node = null;
        if (beside is { Kind: GraphKind.Script, IsDestroyed: false } && Neighbour(beside, at) is { } neighbour)
        {
            try
            {
                node = MakeNear(neighbour, type, signature, at, out error);
            }
            catch (UnauthorizedAccessException)
            {
                node = null;
            }
        }
        if (node == null)
        {
            Slot slot;
            try
            {
                slot = world.RootSlot.AddSlot(type);
            }
            catch (UnauthorizedAccessException)
            {
                error = "you may not add objects here";
                return null;
            }
            slot.GlobalRotation = turn ?? Facing(at, facing);
            slot.GlobalScale = Math.float3.One * size;
            node = Init(slot, GraphLanguage.Script, type, signature, out error);
            if (node == null)
            {
                slot.Destroy();
                return null;
            }
        }
        node.Slot.GlobalPosition = at - Along(node, ScriptCardLayout.For(node, 0).Width * 0.5f, 0f);
        if (record)
            InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { node.Slot }, AddNodeStep));
        return node;
    }

    // prefer the nearest card whose node sits on an object, else just the nearest
    private static ScriptGraphNode? Neighbour(NodeBoard board, Math.float3 point)
    {
        ScriptGraphNode? nearest = null, placed = null;
        float nearestDistance = float.MaxValue, placedDistance = float.MaxValue;
        foreach (var node in board.NodeList)
        {
            if (node.IsDestroyed || node.Slot is not { IsDestroyed: false } slot)
                continue;
            float distance = Math.float3.DistanceSquared(slot.GlobalPosition, point);
            if (distance < nearestDistance)
            {
                nearest = node;
                nearestDistance = distance;
            }
            if (node.Place is { IsDestroyed: false, IsRootSlot: false } && distance < placedDistance)
            {
                placed = node;
                placedDistance = distance;
            }
        }
        return placed ?? nearest;
    }

    // cards saved before hand sizing existed, let the grabbing hand scale them
    internal static void LetScale(Grabbable grab)
    {
        if (grab.IsDestroyed || grab.Scalable.Value || !grab.Scalable.IsWriteAllowed())
            return;
        try
        {
            grab.Scalable.Value = true;
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static Math.floatQ Facing(Math.float3 at, Math.float3 facing)
    {
        var toward = facing - at;
        toward.y = 0f;
        return toward.LengthSquared > 1e-6f ? Math.floatQ.LookRotation(toward.Normalized, Math.float3.Up).Inverse : Math.floatQ.Identity;
    }

    private static ScriptGraphSpace? MakeGroup(World world, Math.float3 at, Math.float3 facing, float size, Math.floatQ? turn, out string? error)
    {
        error = null;
        Slot slot;
        try
        {
            slot = world.RootSlot.AddSlot(GroupSlotName);
        }
        catch (UnauthorizedAccessException)
        {
            error = "you may not add objects here";
            return null;
        }
        slot.GlobalPosition = at;
        slot.GlobalRotation = turn ?? Facing(at, facing);
        slot.GlobalScale = Math.float3.One * size;
        var loose = slot.AddSlot(ShaderGraphMaterials.GraphSlotName).AttachComponent<ScriptGraphSpace>();
        loose.Kind.Value = GraphKind.Shader;
        return loose;
    }

    // shader graph with no material yet, can still join one
    public static bool IsImplicit(ScriptGraphSpace? space)
    {
        if (space == null || space.ShaderSource.Target != null || space.Slot?.Parent is not { IsDestroyed: false } slot || slot.IsRootSlot
            || slot.Name.Value != GroupSlotName || slot.ChildCount != 1)
            return false;
        foreach (var _ in slot.Components)
            return false;
        return true;
    }

    public static string? JoinRefusal(NodeBoard? a, NodeBoard? b)
    {
        if (a == null || b == null || a.IsDestroyed || b.IsDestroyed)
            return "that node is not in a graph";
        if (ReferenceEquals(a, b))
            return null;
        if (a.Kind != b.Kind)
            return TwoKinds;
        if (a.Kind == GraphKind.Script)
            return null;
        return IsImplicit((a as ScriptGraphSpace.ShaderBoard)?.Space) || IsImplicit((b as ScriptGraphSpace.ShaderBoard)?.Space) ? null : TwoShaders;
    }

    // join isnt in undo history yet, caller records it with the edit or undoes it if the edit doesnt happen
    internal static bool TryJoin(ScriptGraphNode consumer, ScriptGraphNode producer, out ScriptMergeUndo? merge, out string? error)
    {
        merge = null;
        var into = consumer.ShaderSpace;
        var from = producer.ShaderSpace;
        error = null;
        if (into == null && from == null)
            return true;
        error = JoinRefusal(consumer.Board, producer.Board);
        if (error != null)
            return false;
        if (ReferenceEquals(into, from))
            return true;
        if (!IsImplicit(into) || (IsImplicit(from) && Count(from!) <= Count(into!)))
            merge = ScriptMergeUndo.Take(into!, from!, out error);
        else
            merge = ScriptMergeUndo.Take(from!, into!, out error);
        return merge != null;
    }

    private static int Count(ScriptGraphSpace space)
    {
        int count = 0;
        foreach (var _ in space.Nodes)
            count++;
        return count;
    }

    // graph slot where old saves from before nodes had their own slots kept a scripts nodes
    internal static ScriptGraphSpace? FindSpace(ScriptHost host)
    {
        var slot = host?.Slot;
        if (slot == null)
            return null;
        foreach (var child in slot.Children)
        {
            var space = child.GetComponent<ScriptGraphSpace>();
            if (space != null && !space.IsDestroyed && ReferenceEquals(space.Host.Target, host))
                return space;
        }
        return null;
    }

    // box sized without problem lines so it matches on every machine
    public static void FitNodeBody(ScriptGraphNode node)
    {
        if (node == null || node.IsDestroyed)
            return;
        // a packed node has no collider to point at or grab. nodes of a material graph all go by the graphs own Packed
        var material = node.ShaderSpace;
        if (material != null ? material.Packed.Value : node.Packed.Value)
        {
            DropNodeBody(node);
            return;
        }
        var layout = ScriptCardLayout.For(node, 0);
        float width = layout.Width * ScriptEditorStyle.CardScale;
        float height = layout.Height * ScriptEditorStyle.CardScale;
        // just behind the card, the laser takes the nearest hit and the card's ports have to win
        var size = new Math.float3(width, height, BodyDepth);
        var offset = new Math.float3(width * 0.5f, -height * 0.5f, -(BodyDepth * 0.5f + BodyGap));
        var box = node.Slot.GetComponent<BoxCollider>() ?? node.Slot.AttachComponent<BoxCollider>();
        if (box.Size.Value != size)
            box.Size.Value = size;
        if (box.Offset.Value != offset)
            box.Offset.Value = offset;
        if (box.Type.Value != Physics.ColliderType.Trigger)
            box.Type.Value = Physics.ColliderType.Trigger;
        if (box.CharacterSolid.Value)
            box.CharacterSolid.Value = false;
        if (!box.Enabled.Value)
            box.Enabled.Value = true;
        var grab = node.Slot.GetComponent<Grabbable>() ?? node.Slot.AttachComponent<Grabbable>();
        if (!grab.Scalable.Value)
            grab.Scalable.Value = true;
        if (!grab.Enabled.Value)
            grab.Enabled.Value = true;
        node.HookGrab();
    }

    // false while a hand holds it, the Grabbable is what remembers where it came from
    internal static bool DropNodeBody(ScriptGraphNode node)
    {
        if (node.ShaderSpace != null && node.Slot.GetComponent<Grabbable>() is { IsGrabbed: true })
            return false;
        node.Slot.GetComponent<BoxCollider>()?.Destroy();
        node.Slot.GetComponent<Grabbable>()?.Destroy();
        return true;
    }

    internal static bool HasNodeBody(ScriptGraphNode node)
        => node.Slot.GetComponent<BoxCollider>() is { Enabled.Value: true } && node.Slot.GetComponent<Grabbable>() is { Enabled.Value: true };

    // own undo step
    public static ScriptGraphNode? AddNode(ScriptGraphSpace space, string type, string? signature, in Math.float3 localPosition,
        out string? error)
    {
        var node = MakeNode(space, type, signature, localPosition, out error);
        if (node != null)
            InspectorUndo.Record(space.World, SlotExistenceUndoBatch.Created(space.World, new[] { node.Slot }, AddNodeStep));
        return node;
    }

    internal static ScriptGraphNode? MakeNode(ScriptGraphSpace space, string type, string? signature, in Math.float3 localPosition,
        out string? error)
    {
        if (!Resolves(space.Language, type, signature, out _, out error))
            return null;
        var slot = space.Slot.AddSlot(type);
        slot.LocalPosition.Value = localPosition;
        var node = Init(slot, space.Language, type, signature, out error)!;
        if (space.Kind.Value == GraphKind.Shader)
            NameUniquely(space, node);
        FitNodeBody(node);
        return node;
    }

    private static ScriptGraphNode? Init(Slot slot, GraphLanguage language, string type, string? signature, out string? error)
    {
        if (!Resolves(language, type, signature, out var definition, out error))
            return null;
        var node = slot.AttachComponent<ScriptGraphNode>();
        // a card placed from an old name is a new card of the node that stayed, at the form and values the old one meant -xlinka
        var former = definition.FormerNamed(type);
        node.NodeType.Value = definition.Name;
        node.Signature.Value = (string.IsNullOrEmpty(signature) ? former?.Signature : signature) ?? string.Empty;
        node.Version.Value = definition.Version;
        if (former != null)
        {
            foreach (var (port, json) in former.Values)
                node.SetValue(port, GraphValue.ParseJson(json));
        }
        // settings a card placed now starts with, a saved card without the value keeps the old default
        if (node.Overload is { } made)
        {
            foreach (var input in made.Inputs)
            {
                if (input.NewCard is bool fresh && node.FindValue(input.Name) == null)
                    node.SetValue(input.Name, GraphValue.Of(fresh));
            }
        }
        slot.Name.Value = node.Title;
        FitNodeBody(node);
        return node;
    }

    // at a world point, turned and sized like near. in a shader graph it goes into that graph
    internal static ScriptGraphNode? MakeNear(ScriptGraphNode near, string type, string? signature, Math.float3 point, out string? error)
    {
        if (near.ShaderSpace is { } space)
        {
            var made = MakeNode(space, type, signature, space.Slot.GlobalPointToLocal(point), out error);
            return made;
        }
        if (!Resolves(GraphLanguage.Script, type, signature, out _, out error))
            return null;
        var from = near.Slot;
        var slot = (near.Place ?? near.World!.RootSlot).AddSlot(type);
        slot.GlobalPosition = point;
        slot.GlobalRotation = from.GlobalRotation;
        slot.GlobalScale = from.GlobalScale;
        var node = Init(slot, GraphLanguage.Script, type, signature, out error);
        if (node == null)
            slot.Destroy();
        return node;
    }

    private static float SizeOf(ScriptGraphNode node)
    {
        float size = node.Slot.GlobalScale.x;
        return MathF.Abs(size) > 1e-6f ? size : 1f;
    }

    // card units to a world offset along the node's card
    private static Math.float3 Along(ScriptGraphNode node, float x, float y)
        => node.Slot.GlobalRotation * new Math.float3(x, y, 0f) * (ScriptEditorStyle.CardScale * SizeOf(node));

    // property nodes get a name unique in their graph so two never clash
    // named after the node, not its id, so a copied material keeps its textures and values. Image, Image 2, Amount, Amount 2
    private static void NameUniquely(ScriptGraphSpace space, ScriptGraphNode node, string? root = null)
    {
        if (node.Overload is not { } overload || overload.InputIndex("name") is not (int index and >= 0)
            || overload.Inputs[index].Type != ScriptTypes.String || (root == null && !string.IsNullOrEmpty(node.FindValue("name")?.Json.Value)))
            return;
        root ??= overload.Inputs[index].Default as string is { Length: > 0 } given ? given : "Image";
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var other in space.Nodes)
        {
            if (ReferenceEquals(other, node) || other.Overload is not { } otherOverload || otherOverload.InputIndex("name") is not (int at and >= 0))
                continue;
            string? text = otherOverload.Inputs[at].Default as string;
            if (other.FindValue("name")?.Json.Value is { Length: > 0 } json)
            {
                try
                {
                    text = GraphValue.ParseJson(json).String;
                }
                catch (GraphFormatException)
                {
                }
            }
            if (!string.IsNullOrEmpty(text))
                taken.Add(Lumora.Shading.GlslNames.FromText(text, text));
        }
        string name = root;
        for (int i = 2; taken.Contains(Lumora.Shading.GlslNames.FromText(name, name)); i++)
            name = $"{root} {i}";
        node.SetValue("name", GraphValue.Of(name));
    }

    private static bool Resolves(GraphLanguage language, string type, string? signature, out NodeDefinition definition, out string? error)
    {
        error = null;
        var registry = language.Registry;
        if (!registry.TryGetDefinition(type, out definition))
        {
            error = language.Kind == GraphKind.Shader ? $"'{type}' is not a shader node" : $"unknown node type '{type}'";
            return false;
        }
        if (!registry.TryResolveSaved(definition, type, signature, out _, out var why))
        {
            error = why;
            return false;
        }
        return true;
    }

    public static bool Connect(ScriptCardHandle a, ScriptCardHandle b, out string? error)
    {
        error = null;
        if (a.Node is not { IsDestroyed: false } first || b.Node is not { IsDestroyed: false } second)
        {
            error = "that node is gone";
            return false;
        }
        if (DataEnds(a, b, out var output, out var input) && (output.Node!.ShaderSpace == null) != (input.Node!.ShaderSpace == null))
            return LinkAcross(output.Node, output.Port, input.Node, input.Port, out error);
        switch (a.Kind, b.Kind)
        {
            case (ScriptCardHandleKind.DataOutput, ScriptCardHandleKind.DataInput):
                return Wire(second, false, b.Port, first, a.Port, out error);
            case (ScriptCardHandleKind.DataInput, ScriptCardHandleKind.DataOutput):
                return Wire(first, false, a.Port, second, b.Port, out error);
            case (ScriptCardHandleKind.FlowOutput, ScriptCardHandleKind.FlowInput):
                return Wire(first, true, a.Port, second, b.Port, out error);
            case (ScriptCardHandleKind.FlowInput, ScriptCardHandleKind.FlowOutput):
                return Wire(second, true, b.Port, first, a.Port, out error);
            case (ScriptCardHandleKind.Variable, _):
                return PointVariable(first, second, out error);
            case (_, ScriptCardHandleKind.Variable):
                return PointVariable(second, first, out error);
        }
        error = "those two ports do not join";
        return false;
    }

    private const float MakeBelowGap = 24f;

    // point is world space
    public static ScriptGraphNode? AddHelper(ScriptCardHandle from, Math.float3 point, out string? error)
    {
        error = null;
        if (from.Node is not { IsDestroyed: false } node || node.Overload is not { } overload)
        {
            error = "that node is gone";
            return null;
        }
        if (node.ShaderSpace is { } space)
            return AddShaderHelper(from, node, space, overload, space.Slot.GlobalPointToLocal(point), out error);

        string type;
        string? signature = null;
        bool names = false;
        bool leftOfPoint = from.Kind is ScriptCardHandleKind.DataInput or ScriptCardHandleKind.FlowInput or ScriptCardHandleKind.Variable;
        switch (from.Kind)
        {
            case ScriptCardHandleKind.DataInput when overload.ConnectableInputIndex(from.Port) is int input and >= 0:
                // a Constant holds no function, a Function Value names one
                names = overload.Inputs[input].Type.ClrType == typeof(ScriptFunctionRef);
                type = names ? nameof(FunctionValue) : "Constant";
                signature = names ? null : overload.Inputs[input].Type.Name;
                break;
            case ScriptCardHandleKind.DataOutput when overload.OutputIndex(from.Port) is int output and >= 0:
                type = "Display";
                signature = overload.Outputs[output].Type.Name;
                break;
            case ScriptCardHandleKind.FlowInput:
                type = "Call";
                break;
            case ScriptCardHandleKind.FlowOutput:
                type = "Pulse";
                break;
            case ScriptCardHandleKind.Variable when FunctionSignature.FollowsFunction(overload.Definition.Kind):
                type = "Function";
                signature = overload.Signature;
                break;
            case ScriptCardHandleKind.Variable when overload.Inputs.Count > 0:
                type = "StoredValue";
                signature = overload.Inputs[0].Type.Name;
                break;
            default:
                error = "nothing to make from that port";
                return null;
        }

        var place = point + Along(node, 0f, ScriptEditorStyle.HeaderHeight + ScriptEditorStyle.Padding + ScriptEditorStyle.RowHeight * 0.5f);

        var undo = FindUndo(node.World!);
        using var scope = undo != null ? undo.BeginBatch(AddNodeStep) : default;
        var helper = MakeNear(node, type, signature, place, out error);
        if (helper == null)
            return null;
        InspectorUndo.Record(node.World, SlotExistenceUndoBatch.Created(node.World!, new[] { helper.Slot }, AddNodeStep));
        if (leftOfPoint)
            helper.Slot.GlobalPosition -= Along(helper, ScriptCardLayout.For(helper, 0).Width, 0f);

        switch (from.Kind)
        {
            case ScriptCardHandleKind.DataInput:
                if (!names && node.FindValue(from.Port) is { } given)
                {
                    if (given.Reference.Target is { IsDestroyed: false } bound and not ScriptGraphNode)
                        helper.SetReference("value", bound);
                    else if (!string.IsNullOrEmpty(given.Json.Value))
                    {
                        try
                        {
                            helper.SetValue("value", GraphValue.ParseJson(given.Json.Value));
                        }
                        catch (GraphFormatException)
                        {
                        }
                    }
                }
                Wire(node, false, from.Port, helper, names ? FunctionPort : "result", out error);
                break;
            case ScriptCardHandleKind.DataOutput:
                Wire(helper, false, "value", node, from.Port, out error);
                break;
            case ScriptCardHandleKind.FlowInput:
                Wire(helper, true, "next", node, from.Port, out error);
                break;
            case ScriptCardHandleKind.FlowOutput:
                Wire(node, true, from.Port, helper, "in", out error);
                break;
            default:
                if (PointVariable(node, helper, out error) && helper.Overload?.Definition.Kind == NodeKind.Function)
                    FinishFunction(helper, node);
                break;
        }
        return helper;
    }

    // press on an empty pointer makes a new node under the card, left edges aligned, already connected. one undo step
    public static ScriptGraphNode? MakeBelow(ScriptCardHandle from, float cardHeight, out string? error)
    {
        if (from.Node is not { IsDestroyed: false } node)
        {
            error = "that node is gone";
            return null;
        }
        var below = node.Slot.GlobalPosition + Along(node, 0f, -(cardHeight + MakeBelowGap));
        var made = AddHelper(from, below, out error);
        if (made == null)
            return null;
        var shift = below - made.Slot.GlobalPosition;
        made.Slot.GlobalPosition = below;
        // a new Function comes with a Return, move that by the same amount so it stays beside it
        if (made.Overload?.Definition.Kind == NodeKind.Function && made.FindExit("next")?.Node.Target is { } back && !ReferenceEquals(back, node))
            back.Slot.GlobalPosition += shift;
        return made;
    }

    // shader graph, a wire off an input makes a constant node of its type holding the inputs value
    // nothing for an output, every cards preview already shows its result
    private static ScriptGraphNode? AddShaderHelper(ScriptCardHandle from, ScriptGraphNode node, ScriptGraphSpace space, NodeOverload overload,
        Math.float3 localPoint, out string? error)
    {
        error = null;
        if (from.Kind != ScriptCardHandleKind.DataInput || overload.ConnectableInputIndex(from.Port) is not (int input and >= 0)
            || ShaderGraphLanguage.ConstantFor(overload.Inputs[input].Type) is not { } constant)
        {
            error = from.Kind == ScriptCardHandleKind.DataOutput ? "the card's preview already shows that" : "nothing to make from that port";
            return null;
        }

        var place = localPoint;
        place.y += (ScriptEditorStyle.HeaderHeight + ScriptEditorStyle.Padding + ScriptEditorStyle.RowHeight * 0.5f) * ScriptEditorStyle.CardScale;

        var undo = FindUndo(space.World);
        using var scope = undo != null ? undo.BeginBatch(AddNodeStep) : default;
        var helper = AddNode(space, constant.Type, constant.Signature, place, out error);
        if (helper == null)
            return null;
        helper.Slot.LocalPosition.Value -= new Math.float3(ScriptCardLayout.For(helper, 0).Width * ScriptEditorStyle.CardScale, 0f, 0f);
        if (node.FindValue(from.Port) is { } given && !string.IsNullOrEmpty(given.Json.Value))
        {
            try
            {
                helper.SetValue(constant.ValuePort, GraphValue.ParseJson(given.Json.Value));
            }
            catch (GraphFormatException)
            {
            }
        }
        Wire(node, false, from.Port, helper, constant.OutputPort, out error);
        return helper;
    }

    public static int CutWires(World world, IReadOnlyList<ScriptWireKey> wires, out string? error)
    {
        error = null;
        if (world == null || wires.Count == 0)
            return 0;
        var undo = FindUndo(world);
        using var scope = undo != null ? undo.BeginBatch(CutStep) : default;
        int cut = 0, refused = 0;
        foreach (var wire in wires)
        {
            var node = wire.Owner;
            if (node.IsDestroyed || !ReferenceEquals(node.World, world))
                continue;
            var existing = wire.Exit ? node.FindExit(wire.Port) : node.FindInput(wire.Port);
            if (existing?.Node.Target is not { } before)
                continue;
            string beforePort = existing.NodePort.Value ?? string.Empty;
            try
            {
                if (wire.Exit)
                    node.DisconnectExit(wire.Port);
                else
                    node.DisconnectInput(wire.Port);
            }
            catch (UnauthorizedAccessException)
            {
                refused++;
                continue;
            }
            InspectorUndo.Record(node, new ScriptWireUndo(node, wire.Exit, wire.Port, before, beforePort, null, string.Empty));
            cut++;
        }
        if (refused > 0)
            error = refused == 1 ? "one wire is not yours to cut" : $"{refused} wires are not yours to cut";
        return cut;
    }

    // ports a dragged wire can join, including nodes that can safely switch overload
    // own graph's ports first, then other graphs it could join
    public static List<(ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port)> FittingPorts(ScriptCardHandle from)
    {
        var fitting = new List<(ScriptGraphNode, ScriptCardHandleKind, string)>();
        if (from.Node is not { IsDestroyed: false } source || source.Board is not { } space || source.Overload is not { } overload)
            return fitting;
        bool validPort = from.Kind switch
        {
            ScriptCardHandleKind.DataOutput => overload.OutputIndex(from.Port) >= 0,
            ScriptCardHandleKind.DataInput => overload.ConnectableInputIndex(from.Port) >= 0,
            ScriptCardHandleKind.FlowOutput => overload.FlowOutputs.Contains(from.Port),
            ScriptCardHandleKind.FlowInput => overload.FlowInputs.Contains(from.Port),
            _ => false,
        };
        if (!validPort)
            return fitting;

        AddFitting(space, source, from.Kind, from.Port, fitting);
        var spaces = new List<NodeBoard>();
        ScriptNodeGroups.AllBoards(source.World, spaces);
        foreach (var other in spaces)
        {
            if (!ReferenceEquals(other, space) && other.IsShown && JoinRefusal(space, other) == null)
                AddFitting(other, source, from.Kind, from.Port, fitting);
            else if (other.IsShown && other.Kind != space.Kind)
                AddLinkFitting(other, source, from.Kind, from.Port, fitting);
        }
        return fitting;
    }

    private static void AddFitting(NodeBoard space, ScriptGraphNode source, ScriptCardHandleKind kind, string sourcePort,
        List<(ScriptGraphNode, ScriptCardHandleKind, string)> fitting)
    {
        foreach (var node in space.Nodes)
        {
            if (ReferenceEquals(node, source) || !node.IsShown || node.Overload is not { } other)
                continue;
            switch (kind)
            {
                case ScriptCardHandleKind.DataOutput:
                    foreach (var port in other.Inputs)
                    {
                        if (!port.IsSetting && node.WireProblem(false, port.Name, source, sourcePort) == null)
                            fitting.Add((node, ScriptCardHandleKind.DataInput, port.Name));
                    }
                    break;
                case ScriptCardHandleKind.DataInput:
                    foreach (var port in other.Outputs)
                    {
                        if (source.WireProblem(false, sourcePort, node, port.Name) == null)
                            fitting.Add((node, ScriptCardHandleKind.DataOutput, port.Name));
                    }
                    break;
                case ScriptCardHandleKind.FlowOutput:
                    foreach (var port in other.FlowInputs)
                        fitting.Add((node, ScriptCardHandleKind.FlowInput, port));
                    break;
                default:
                    foreach (var port in other.FlowOutputs)
                        fitting.Add((node, ScriptCardHandleKind.FlowOutput, port));
                    break;
            }
        }
    }

    public static List<ScriptConversion> ConversionsFor(ScriptCardHandle a, ScriptCardHandle b)
    {
        var found = new List<ScriptConversion>();
        if (!DataEnds(a, b, out var output, out var input) || JoinRefusal(output.Node!.Board, input.Node!.Board) != null)
            return found;
        if (output.Node!.ShaderSpace != null)
            return found;
        if (output.Node!.Overload is not { } producer || input.Node!.Overload is not { } consumer
            || producer.OutputIndex(output.Port) is not (int from and >= 0) || consumer.ConnectableInputIndex(input.Port) is not (int to and >= 0))
            return found;
        var given = producer.Outputs[from].Type;
        var wanted = consumer.Inputs[to].Type;
        if (Lumora.Script.ScriptTypes.Accepts(wanted, given)
            || ScriptGraphOverloads.SelectInput(input.Node!, input.Port, given) != null)
            return found;

        var registry = ScriptEnvironment.Registry;
        foreach (var name in ConversionNodes)
        {
            // a retired node or a former name is never offered, the node that stayed is on the list under its own name -xlinka
            if (!registry.TryGetOffered(name, out var definition))
                continue;
            IReadOnlyList<NodeOverload> overloads;
            if (!definition.IsGeneric)
            {
                overloads = definition.KnownOverloads;
            }
            else if (definition.GenericArity == 1)
            {
                var closed = new List<NodeOverload>();
                if (registry.TryResolve(definition, given.Name, out var onGiven, out _))
                    closed.Add(onGiven);
                if (wanted != given && registry.TryResolve(definition, wanted.Name, out var onWanted, out _))
                    closed.Add(onWanted);
                overloads = closed;
            }
            else
            {
                continue;
            }
            foreach (var overload in overloads)
            {
                if (overload.Inputs.Count == 0 || overload.Inputs[0].IsSetting || overload.Inputs.Skip(1).Any(port => !port.HasDefault) || overload.Outputs.Count == 0
                    || !Lumora.Script.ScriptTypes.Accepts(overload.Inputs[0].Type, given)
                    || !Lumora.Script.ScriptTypes.Accepts(wanted, overload.Outputs[0].Type))
                    continue;
                string title = definition.Path[(definition.Path.LastIndexOf('/') + 1)..];
                found.Add(new ScriptConversion(definition.Name, definition.IsGeneric || overloads.Count > 1 ? overload.Signature : null, title,
                    overload.Inputs[0].Name, overload.Outputs[0].Name));
            }
        }
        return found;
    }

    // a lossless join, the kind a typed language does by itself. a whole number into a wider one or into
    // float/double, half or float into anything wider, char into text
    // narrowing, sign changes at one width, vectors and the rest get the conversion prompt -xlinka
    public static bool Widens(ScriptType from, ScriptType to)
    {
        if (from == null || to == null || from == to)
            return false;
        var given = from.ClrType;
        var wanted = to.ClrType;
        if (given == typeof(char))
            return wanted == typeof(string);
        int a = NumberRank(given, out var aKind);
        int b = NumberRank(wanted, out var bKind);
        if (a < 0 || b < 0)
            return false;
        if (aKind == bKind)
            return b > a;
        return bKind switch
        {
            'f' => aKind is 's' or 'u' && wanted != typeof(Half),
            's' => aKind == 'u' && b > a,
            _ => false,
        };
    }

    // width step and kind, s signed u unsigned f floating, -1 for anything else
    private static int NumberRank(Type type, out char kind)
    {
        kind = type == typeof(sbyte) || type == typeof(short) || type == typeof(int) || type == typeof(long) ? 's'
            : type == typeof(byte) || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong) ? 'u'
            : type == typeof(Half) || type == typeof(float) || type == typeof(double) ? 'f'
            : ' ';
        if (type == typeof(sbyte) || type == typeof(byte) || type == typeof(Half))
            return 0;
        if (type == typeof(short) || type == typeof(ushort) || type == typeof(float))
            return 1;
        if (type == typeof(int) || type == typeof(uint) || type == typeof(double))
            return 2;
        if (type == typeof(long) || type == typeof(ulong))
            return 3;
        return -1;
    }

    private static readonly Dictionary<string, string> WideningNodes = new(StringComparer.Ordinal)
    {
        ["short"] = "ToShort",
        ["ushort"] = "ToUShort",
        ["int"] = "ToInt",
        ["uint"] = "ToUInt",
        ["long"] = "ToLong",
        ["ulong"] = "ToULong",
        ["float"] = "ToFloat",
        ["double"] = "ToDouble",
        ["string"] = "ToText",
    };

    // the single conversion a widening join goes through out of what ConversionsFor offered
    // null when the join narrows or there is no single To node of the wanted type
    public static ScriptConversion? WideningFor(ScriptCardHandle a, ScriptCardHandle b, IReadOnlyList<ScriptConversion> offered)
    {
        if (offered.Count == 0 || !DataEnds(a, b, out var output, out var input)
            || output.Node!.Overload is not { } producer || input.Node!.Overload is not { } consumer
            || producer.OutputIndex(output.Port) is not (int from and >= 0) || consumer.ConnectableInputIndex(input.Port) is not (int to and >= 0))
            return null;
        var given = producer.Outputs[from].Type;
        var wanted = consumer.Inputs[to].Type;
        if (!Widens(given, wanted) || !WideningNodes.TryGetValue(wanted.Name, out var node))
            return null;
        ScriptConversion? found = null;
        foreach (var conversion in offered)
        {
            if (conversion.NodeType != node)
                continue;
            if (found != null)
                return null;
            found = conversion;
        }
        return found;
    }

    public static ScriptGraphNode? ConnectThrough(ScriptCardHandle a, ScriptCardHandle b, ScriptConversion conversion, out string? error)
    {
        error = null;
        if (!DataEnds(a, b, out var output, out var input))
        {
            error = "a conversion goes between an output and an input";
            return null;
        }
        return ConnectThrough(output.Node!, output.Port, input.Node!, input.Port, conversion, out error);
    }

    public static ScriptGraphNode? ConnectThrough(ScriptGraphNode producer, string output, ScriptGraphNode consumer, string input,
        ScriptConversion conversion, out string? error)
    {
        error = null;
        if (producer.IsDestroyed || consumer.IsDestroyed || consumer.Board is not { IsDestroyed: false } space
            || producer.Board is not { IsDestroyed: false })
        {
            error = "those nodes are not in a graph any more";
            return null;
        }
        if (!Resolves(consumer.Language, conversion.NodeType, conversion.Signature, out _, out error)
            || !TryJoin(consumer, producer, out var merge, out error))
            return null;
        // halfway between the two ports, input level with the midpoint
        var from = producer.Slot.GlobalPosition;
        var to = consumer.Slot.GlobalPosition;
        if (space.View is { } view && view.TryPortPoint(producer, ScriptCardHandleKind.DataOutput, output, out var outPoint)
            && view.TryPortPoint(consumer, ScriptCardHandleKind.DataInput, input, out var inPoint))
        {
            from = outPoint;
            to = inPoint;
        }
        var place = (from + to) * 0.5f + Along(consumer, 0f, ScriptEditorStyle.HeaderHeight + ScriptEditorStyle.Padding + ScriptEditorStyle.RowHeight * 0.5f);

        ScriptGraphNode? converter;
        try
        {
            converter = MakeNear(consumer, conversion.NodeType, conversion.Signature, place, out error);
        }
        catch (UnauthorizedAccessException)
        {
            merge?.Undo();
            throw;
        }
        if (converter == null)
        {
            merge?.Undo();
            return null;
        }

        converter.Slot.GlobalPosition -= Along(converter, ScriptCardLayout.For(converter, 0).Width * 0.5f, 0f);

        var records = new List<IUndoBatch>();
        if (merge != null)
            records.Add(merge);
        if (SlotExistenceUndoBatch.Created(space.World, new[] { converter.Slot }, AddNodeStep) is { } made)
            records.Add(made);
        if (TryWire(converter, false, conversion.Input, producer, output, out error) is { } into)
        {
            records.Add(into);
            if (TryWire(consumer, false, input, converter, conversion.Output, out error) is { } onward)
                records.Add(onward);
        }
        Record(space.World!, ConvertStep, records);
        return converter;
    }

    public static ScriptGraphNode? InsertRelay(ScriptWireKey wire, Math.float3 point, out string? error)
    {
        var relay = MakeRelay(wire, point, out error, out var wires);
        if (relay != null)
            RecordRelay(relay, wires);
        return relay;
    }

    // relay made and wired with its step kept out of history, RecordRelay writes it once the relay settles
    // so a relay dragged off as it's made is still one step and redo puts it where it was released
    internal static ScriptGraphNode? MakeRelay(ScriptWireKey wire, Math.float3 point, out string? error, out List<IUndoBatch> wires)
    {
        error = null;
        wires = new List<IUndoBatch>();
        var owner = wire.Owner;
        if (owner == null || owner.IsDestroyed || owner.Board is not { IsDestroyed: false } space || owner.World is not { } world)
        {
            error = "that wire is gone";
            return null;
        }
        if (!owner.IsShown || space.Kind != GraphKind.Script)
        {
            error = "relays go on the wires of nodes with their cards out";
            return null;
        }
        var entry = wire.Exit ? owner.FindExit(wire.Port) : owner.FindInput(wire.Port);
        if (entry?.Node.Target is not { IsDestroyed: false } other || !ReferenceEquals(other.Board, space))
        {
            error = "that wire is gone";
            return null;
        }
        string otherPort = entry.NodePort.Value ?? string.Empty;
        string? signature = null;
        if (!wire.Exit)
        {
            if (other.Overload is not { } producer || producer.OutputIndex(otherPort) is not (int output and >= 0))
            {
                error = $"{other.Title} has no output '{otherPort}'";
                return null;
            }
            signature = producer.Outputs[output].Type.Name;
        }
        if (!MayWire(owner, wire.Exit, wire.Port))
        {
            error = "you may not change that wire";
            return null;
        }

        ScriptGraphNode? relay;
        try
        {
            relay = MakeNear(owner, wire.Exit ? FlowRelayNode : DataRelayNode, signature, point, out error);
        }
        catch (UnauthorizedAccessException)
        {
            error = "you may not add nodes to that graph";
            return null;
        }
        if (relay == null)
            return null;
        var layout = ScriptCardLayout.For(relay, 0);
        relay.Slot.GlobalPosition = point + Along(relay, -layout.Width * 0.5f, layout.Height * 0.5f);

        // relay's own wire first, then the existing wire moved onto the relay
        var own = wire.Exit
            ? TryWire(relay, true, "next", other, otherPort, out error)
            : TryWire(relay, false, "value", other, otherPort, out error);
        var moved = own == null ? null
            : wire.Exit
                ? TryWire(owner, true, wire.Port, relay, "in", out error)
                : TryWire(owner, false, wire.Port, relay, "result", out error);
        if (own == null || moved == null)
        {
            if (!relay.Slot.IsDestroyed)
                relay.Slot.Destroy();
            return null;
        }
        wires.Add(own);
        wires.Add(moved);
        return relay;
    }

    internal static void RecordRelay(ScriptGraphNode relay, List<IUndoBatch> wires)
    {
        if (relay.World is not { } world)
            return;
        var records = new List<IUndoBatch>();
        if (!relay.IsDestroyed && SlotExistenceUndoBatch.Created(world, new[] { relay.Slot }, AddNodeStep) is { } made)
            records.Add(made);
        records.AddRange(wires);
        Record(world, RelayStep, records);
    }

    // orders two data ports as output, input
    private static bool DataEnds(ScriptCardHandle a, ScriptCardHandle b, out ScriptCardHandle output, out ScriptCardHandle input)
    {
        output = a;
        input = b;
        if (a.Node is not { IsDestroyed: false } || b.Node is not { IsDestroyed: false } || ReferenceEquals(a.Node, b.Node))
            return false;
        if (a.Kind == ScriptCardHandleKind.DataOutput && b.Kind == ScriptCardHandleKind.DataInput)
            return true;
        if (a.Kind == ScriptCardHandleKind.DataInput && b.Kind == ScriptCardHandleKind.DataOutput)
        {
            output = b;
            input = a;
            return true;
        }
        return false;
    }

    public static bool Unwire(ScriptCardHandle handle)
    {
        if (handle.Node is not { IsDestroyed: false } node || handle.Kind is not (ScriptCardHandleKind.DataInput or ScriptCardHandleKind.FlowOutput))
            return false;
        bool exit = handle.Kind == ScriptCardHandleKind.FlowOutput;
        var existing = exit ? node.FindExit(handle.Port) : node.FindInput(handle.Port);
        if (existing?.Node.Target is not { } before)
            return false;
        string beforePort = existing.NodePort.Value ?? string.Empty;
        try
        {
            if (exit)
                node.DisconnectExit(handle.Port);
            else
                node.DisconnectInput(handle.Port);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        InspectorUndo.Record(node, new ScriptWireUndo(node, exit, handle.Port, before, beforePort, null, string.Empty));
        return true;
    }

    public static bool DeleteNode(ScriptGraphNode node, out string? error)
    {
        error = null;
        var world = node?.World;
        if (node == null || world == null || node.IsDestroyed)
        {
            error = "that node is gone";
            return false;
        }
        var records = new List<IUndoBatch>();
        bool committed = false;
        try
        {
            var gone = node.Slot;
            if (node.ShaderSpace is { } space && IsImplicit(space) && space.Nodes.All(n => ReferenceEquals(n, node))
                && space.Slot?.Parent is { IsRootSlot: false } group)
                gone = group;
            if (!gone.MayDestroy())
            {
                error = "you may not delete that node";
                return false;
            }
            // splice consumers before parking, undo restores the relay before its wires
            // any protected end refuses the whole edit -xlinka
            if (!SpliceRelay(node, records, out error))
                return false;
            if (FindUndo(world) != null && SlotExistenceUndoBatch.Destroy(world, new[] { gone }) is { } removed)
                records.Add(removed);
            else
                gone.Destroy();
            Record(world, DeleteStep, records);
            committed = true;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            error = "you may not delete that node or change its wires";
            return false;
        }
        finally
        {
            if (!committed)
                for (int i = records.Count - 1; i >= 0; i--)
                    records[i].Undo();
        }
    }

    private static bool SpliceRelay(ScriptGraphNode relay, List<IUndoBatch> records, out string? error)
    {
        error = null;
        bool flow = relay.NodeType.Value == FlowRelayNode;
        if ((!flow && relay.NodeType.Value != DataRelayNode) || relay.Board is not { } board)
            return true;
        var through = flow ? relay.FindExit("next") : relay.FindInput("value");
        var target = through?.Node.Target;
        string targetPort = through?.NodePort.Value ?? string.Empty;
        if (ReferenceEquals(target, relay))
            target = null;
        var ends = new List<(ScriptGraphNode Node, string Port)>();
        foreach (var consumer in board.Nodes)
        {
            if (ReferenceEquals(consumer, relay))
                continue;
            foreach (var wire in flow ? consumer.Exits : consumer.Inputs)
            {
                if (!ReferenceEquals(wire.Node.Target, relay))
                    continue;
                if (!MayWire(consumer, flow, wire.Port.Value))
                {
                    error = "you may not reconnect a wire attached to that relay";
                    return false;
                }
                if (target != null && consumer.WireProblem(flow, wire.Port.Value, target, targetPort) is { } problem)
                {
                    error = problem;
                    return false;
                }
                ends.Add((consumer, wire.Port.Value));
            }
        }
        foreach (var (consumer, port) in ends)
        {
            var wire = flow ? consumer.FindExit(port) : consumer.FindInput(port);
            var change = new ScriptWireUndo(consumer, flow, port, relay, wire?.NodePort.Value ?? string.Empty, target, targetPort);
            if (!change.Redo())
            {
                error = "that relay's wire could not be reconnected";
                return false;
            }
            records.Add(change);
        }
        return true;
    }

    public static bool Wire(ScriptGraphNode owner, bool exit, string port, ScriptGraphNode other, string otherPort, out string? error)
    {
        if (owner == null || other == null || owner.IsDestroyed || other.IsDestroyed)
        {
            error = "that node is gone";
            return false;
        }
        error = owner.WireProblem(exit, port, other, otherPort);
        if (error != null)
            return false;
        if (!MayWire(owner, exit, port))
        {
            error = "you may not change that node";
            return false;
        }
        if (!TryJoin(exit ? other : owner, exit ? owner : other, out var merge, out error))
            return false;
        string beforeSignature = owner.Signature.Value ?? string.Empty;
        string? inferredSignature = null;
        if (!exit && owner.Language.Kind == GraphKind.Script && other.Overload is { } producer
            && producer.OutputIndex(otherPort) is int output and >= 0)
            inferredSignature = ScriptGraphOverloads.SelectInput(owner, port, producer.Outputs[output].Type)?.Signature;
        var widened = exit ? null : Widen(owner, port, other, otherPort);
        var wire = TryWire(owner, exit, port, other, otherPort, out error, inferredSignature);
        if (wire == null)
        {
            widened?.Undo();
            merge?.Undo();
            return false;
        }
        wire.CaptureSignatures(beforeSignature, owner.Signature.Value ?? string.Empty);
        if (merge == null)
        {
            InspectorUndo.Record(owner, wire);
            return true;
        }
        var records = new List<IUndoBatch>();
        if (merge != null)
            records.Add(merge);
        records.Add(wire);
        Record(owner.World!, WireStep, records);
        return true;
    }

    private static FieldEditUndoBatch? Widen(ScriptGraphNode consumer, string input, ScriptGraphNode producer, string output)
    {
        if (consumer.ShaderSpace == null || consumer.Overload is not { } current || producer.Overload is not { } from
            || current.Definition.IsGeneric || !ScriptGraphOverloads.CanWrite(consumer.Signature))
            return null;
        int given = from.OutputIndex(output);
        int wanted = current.ConnectableInputIndex(input);
        if (given < 0 || wanted < 0)
            return null;
        var givenType = from.Outputs[given].Type;
        var wantedType = current.Inputs[wanted].Type;
        if (givenType == wantedType || !Lumora.Shading.ShaderTypes.TryFrom(givenType, out var givenShader)
            || !Lumora.Shading.ShaderTypes.TryFrom(wantedType, out var wantedShader))
            return null;
        int givenWidth = Lumora.Shading.ShaderTypes.Width(givenShader);
        int wantedWidth = Lumora.Shading.ShaderTypes.Width(wantedShader);
        bool colorOfSameWidth = givenWidth == wantedWidth && (givenShader == Lumora.Shading.ShaderType.Color) != (wantedShader == Lumora.Shading.ShaderType.Color);
        if (givenWidth < wantedWidth || (givenWidth == wantedWidth && !colorOfSameWidth))
            return null;

        foreach (var candidate in current.Definition.KnownOverloads)
        {
            int index = candidate.ConnectableInputIndex(input);
            if (index < 0 || candidate.Inputs[index].Type != givenType || candidate.Folds != null)
                continue;
            string before = consumer.Signature.Value ?? string.Empty;
            try
            {
                consumer.Signature.Value = candidate.Signature;
                FitNodeBody(consumer);
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            return consumer.Signature.Value == candidate.Signature
                ? new FieldEditUndoBatch(consumer.Signature, before, candidate.Signature, ValueStep)
                : null;
        }
        return null;
    }

    // null with the reason on failure
    private static ScriptWireUndo? TryWire(ScriptGraphNode owner, bool exit, string port, ScriptGraphNode other, string otherPort,
        out string? error, string? signature = null)
    {
        var existing = exit ? owner.FindExit(port) : owner.FindInput(port);
        var beforeNode = existing?.Node.Target;
        string beforePort = existing?.NodePort.Value ?? string.Empty;
        string beforeSignature = owner.Signature.Value ?? string.Empty;
        bool connected = false;
        try
        {
            if (signature != null && owner.Overload?.Signature != signature)
            {
                owner.Signature.Value = signature;
                if (owner.Signature.Value != signature)
                {
                    error = "you may not change that node's type";
                    return null;
                }
                FitNodeBody(owner);
            }
            if (!(exit ? owner.ConnectExit(port, other, otherPort, out error) : owner.ConnectInput(port, other, otherPort, out error)))
                return null;
            var wire = exit ? owner.FindExit(port) : owner.FindInput(port);
            connected = ReferenceEquals(wire?.Node.Target, other) && wire?.NodePort.Value == otherPort;
            if (!connected)
            {
                error = "you may not change that node";
                return null;
            }
            return new ScriptWireUndo(owner, exit, port, beforeNode, beforePort, other, otherPort);
        }
        catch (UnauthorizedAccessException)
        {
            error = "you may not change that node";
            return null;
        }
        finally
        {
            if (!connected && owner.Signature.Value != beforeSignature)
            {
                owner.Signature.Value = beforeSignature;
                FitNodeBody(owner);
            }
        }
    }

    private static bool MayWire(ScriptGraphNode owner, bool exit, string port)
    {
        var entry = exit ? owner.FindExit(port) : owner.FindInput(port);
        if (entry != null)
            return ScriptGraphOverloads.CanWrite(entry.Node) && ScriptGraphOverloads.CanWrite(entry.NodePort);
        return ScriptGraphOverloads.CanWrite(exit ? owner.Exits : owner.Inputs);
    }

    private static bool PointVariable(ScriptGraphNode writer, ScriptGraphNode variable, out string? error)
    {
        error = null;
        var writes = writer.Overload;
        var holds = variable.Overload;
        if (writes != null && FunctionSignature.FollowsFunction(writes.Definition.Kind))
            return PointFunction(writer, variable, out error);
        if (writes?.Definition.Kind != NodeKind.WriteVariable || holds?.Definition.Kind != NodeKind.StoredVariable)
        {
            error = "a Write Value points at a Stored Value or a Local Value";
            return false;
        }
        if (writes.Inputs[0].Type != holds.Outputs[0].Type)
        {
            error = $"it writes {writes.Inputs[0].Type.Name}, that holds {holds.Outputs[0].Type.Name}";
            return false;
        }
        var entry = writer.FindValue("var");
        if (!ReferenceEquals(writer.Board, variable.Board)
            && !(entry != null ? entry.Reference.IsWriteAllowed() && entry.Json.IsWriteAllowed() : writer.Values.IsWriteAllowed()))
        {
            error = "you may not change that node";
            return false;
        }
        if (!TryJoin(writer, variable, out var merge, out error))
            return false;
        var before = entry?.Reference.Value;
        try
        {
            writer.SetReference("var", variable);
        }
        catch (UnauthorizedAccessException)
        {
            merge?.Undo();
            error = "you may not change that node";
            return false;
        }
        if (writer.FindValue("var") is not { } set || !ReferenceEquals(set.Reference.Target, variable))
        {
            merge?.Undo();
            error = "you may not change that node";
            return false;
        }
        var edit = new FieldEditUndoBatch(set.Reference, before ?? default(RefID), set.Reference.Value, ValueStep);
        if (merge == null)
            InspectorUndo.Record(writer, edit);
        else
            Record(writer.World!, ValueStep, new List<IUndoBatch> { merge, edit });
        return true;
    }

    // with no history, a group parked by a join goes at once
    private static void Record(World world, LocaleText step, List<IUndoBatch> records)
    {
        if (FindUndo(world) is { } undo)
        {
            undo.Record(CompositeUndoBatch.Combine(step, records));
            return;
        }
        foreach (var record in records)
        {
            if (record is ScriptMergeUndo merge)
                merge.Forget();
        }
    }

    private static readonly string[] CommonTypes =
    {
        "bool", "int", "float", "double", "string", "float3", "floatQ", "color", "slot", "user", "component",
        "long", "float2", "float4", "colorHDR", "int2", "int3", "int4", "char", "datetime", "timespan",
        "jsonobject", "jsonarray", "jsontoken",
    };

    // a node's own overloads, or the usual types for a generic with one type arg
    // function node ports are typed, never stepped through
    public static IReadOnlyList<string> SignatureChoices(ScriptGraphNode node)
    {
        var registry = node.Language.Registry;
        var choices = new List<string>();
        if (!registry.TryGetDefinition(node.NodeType.Value ?? string.Empty, out var definition) || FunctionSignature.IsFunctionNode(definition.Kind)
            || definition.HasPorts)
            return choices;
        if (!definition.IsGeneric)
        {
            // variadic nodes keep their input count while stepping types
            int count = definition.IsVariadic ? InputCount(node) : 2;
            foreach (var overload in definition.KnownOverloads)
            {
                if (overload.Folds != null)
                    continue;
                if (count <= 2)
                    choices.Add(overload.Signature);
                else if (Foldable(overload))
                    choices.Add(string.Join(",", Enumerable.Repeat(overload.Inputs[0].Type.Name, count)));
            }
            return choices;
        }
        if (definition.GenericArity != 1)
            return choices;
        choices.AddRange(TypeChoices(definition, registry));
        return choices;
    }

    private static readonly Dictionary<NodeDefinition, string[]> _typeChoices = new();

    // usual types a one-type node takes, else for enum and quantity nodes every type it takes by name
    // cached per node, the card reads this every layout and each refused type costs a fucking thrown exception -xlinka
    private static string[] TypeChoices(NodeDefinition definition, NodeRegistry registry)
    {
        lock (_typeChoices)
        {
            if (_typeChoices.TryGetValue(definition, out var known))
                return known;
        }
        var found = CommonTypes.Where(type => registry.TryResolve(definition, type, out _, out _)).ToList();
        if (found.Count == 0)
            found.AddRange(OtherTypes().Where(type => registry.TryResolve(definition, type, out _, out _)));
        var made = found.ToArray();
        lock (_typeChoices)
            _typeChoices[definition] = made;
        return made;
    }

    // every plain type name past the usual ones. closed generics like list<int> are left out, type those in to open a
    // node over them
    private static IEnumerable<string> OtherTypes()
        => ScriptTypes.Known.Select(t => t.Name).Where(name => name.IndexOf('<') < 0 && Array.IndexOf(CommonTypes, name) < 0)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

    public static string? DefaultSignature(NodeDefinition definition, GraphLanguage? language = null)
    {
        var registry = (language ?? GraphLanguage.Script).Registry;
        if (definition.IsGeneric)
            return DefaultTypes(definition, registry);
        var overloads = definition.KnownOverloads;
        // no sig opens as the first declared which is the former form when a node kept one, so those always write it
        if (overloads.Count == 0)
            return null;
        if (overloads.Count == 1)
            return definition.HasFormerForms ? overloads[0].Signature : null;
        if (definition.Preferred is { } preferred)
            return preferred.Signature;
        foreach (var overload in overloads)
        {
            if (overload.Signature.StartsWith("float", StringComparison.Ordinal))
                return overload.Signature;
        }
        return overloads[0].Signature;
    }

    private static string? DefaultTypes(NodeDefinition definition, NodeRegistry registry)
    {
        int arity = definition.GenericArity;
        if (arity == 1)
        {
            if (registry.TryResolve(definition, "float", out _, out _))
                return "float";
            var choices = TypeChoices(definition, registry);
            return choices.Length > 0 ? choices[0] : null;
        }
        var places = new string[arity][];
        for (int i = 0; i < arity; i++)
        {
            string first = i == 0 ? "string" : "float";
            places[i] = CommonTypes.Where(t => t != first).Prepend(first).ToArray();
        }
        var at = new int[arity];
        while (true)
        {
            var signature = string.Join(",", at.Select((index, place) => places[place][index]));
            if (registry.TryResolve(definition, signature, out _, out _))
                return signature;
            int step = arity - 1;
            while (step >= 0 && ++at[step] == places[step].Length)
                at[step--] = 0;
            if (step < 0)
                return null;
        }
    }

    public static int InputCount(ScriptGraphNode node)
        => ScriptTypes.SplitTopLevel(node.Signature.Value ?? string.Empty) is { Length: > 1 } names ? names.Length : 2;

    private static bool Foldable(NodeOverload overload)
        => overload.Inputs.Count == 2 && overload.Inputs[0].Type == overload.Inputs[1].Type && overload.Outputs.Count == 1
           && overload.Outputs[0].Type == overload.Inputs[0].Type;

    // min two inputs. wires to a removed input stay, marked by the check
    public static bool ChangeInputCount(ScriptGraphNode node, int delta)
    {
        if (node?.Overload is { Definition.GrowsPicks: true } picks && !node.IsDestroyed)
            return ChangePickCount(node, picks, delta);
        if (node?.Overload is { Definition.GrowsRepeats: true } repeats && !node.IsDestroyed)
            return ChangeRepeatCount(node, repeats, delta);
        if (node == null || node.IsDestroyed || node.Overload is not { } overload || !overload.Definition.IsVariadic)
            return false;
        var type = overload.Inputs[0].Type.Name;
        int count = System.Math.Clamp(overload.Inputs.Count + delta, 2, overload.Definition.MaxInputs);
        if (count == overload.Inputs.Count)
            return false;
        var binary = overload.Folds ?? overload;
        if (!Foldable(binary))
            return false;
        string current = node.Signature.Value ?? string.Empty;
        string next = string.Join(",", Enumerable.Repeat(type, count));
        try
        {
            node.Signature.Value = next;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        InspectorUndo.Record(node, new FieldEditUndoBatch(node.Signature, current, next, ValueStep));
        return true;
    }

    // a repeating run like Color Ramp's stops, "sig" is the count or empty at the declared one so a card that never
    // grew reads as it always did. typed values on a repeat taken away stay on the card and come back with it
    private static bool ChangeRepeatCount(ScriptGraphNode node, NodeOverload overload, int delta)
    {
        var definition = overload.Definition;
        int had = string.IsNullOrEmpty(node.Signature.Value)
            ? definition.RepeatRun
            : int.TryParse(node.Signature.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var stored)
                ? stored : definition.RepeatRun;
        int count = System.Math.Clamp(had + delta, definition.MinRepeats, definition.MaxRepeats);
        if (count == had)
            return false;
        string current = node.Signature.Value ?? string.Empty;
        string next = count == definition.RepeatRun ? string.Empty : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            node.Signature.Value = next;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        InspectorUndo.Record(node, new FieldEditUndoBatch(node.Signature, current, next, ValueStep));
        return true;
    }

    // a growing pick like Select picks from 2 up to its max. its "sig" is just its types at the declared count so a node
    // that never grew reads as it always did. values wired to an input taken away stay, flagged by the check
    private static bool ChangePickCount(ScriptGraphNode node, NodeOverload overload, int delta)
    {
        var definition = overload.Definition;
        int had = NodeRegistry.PickCount(overload);
        int count = System.Math.Clamp(had + delta, 2, definition.MaxPicks);
        if (count == had)
            return false;
        string current = node.Signature.Value ?? string.Empty;
        string next = NodeRegistry.PickSignature(definition, PickTypes(overload), count);
        try
        {
            node.Signature.Value = next;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        InspectorUndo.Record(node, new FieldEditUndoBatch(node.Signature, current, next, ValueStep));
        return true;
    }

    // growing pick types without the count, "float" from "float*6". any other node's signature passes as is
    public static string PickTypes(NodeOverload overload)
    {
        string signature = overload.Signature;
        if (!overload.Definition.GrowsPicks)
            return signature;
        int star = signature.LastIndexOf('*');
        return star > 0 && int.TryParse(signature.AsSpan(star + 1), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out _) ? signature[..star] : signature;
    }

    // back at the declared length "sig" clears, so the node reads as never grown
    // wires from a removed exit stay, marked by the check
    public static bool ChangeExitCount(ScriptGraphNode node, int delta)
    {
        if (node == null || node.IsDestroyed || node.Overload is not { } overload || !overload.Definition.GrowsExits)
            return false;
        var definition = overload.Definition;
        int count = System.Math.Clamp(overload.FlowOutputs.Count + delta, FlowBuilder.MinExits, FlowBuilder.MaxExits);
        if (count == overload.FlowOutputs.Count)
            return false;
        string current = node.Signature.Value ?? string.Empty;
        string next = count == definition.ExitRun ? string.Empty : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            node.Signature.Value = next;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        InspectorUndo.Record(node, new FieldEditUndoBatch(node.Signature, current, next, ValueStep));
        return true;
    }

    // generic = "list<int>", "dict<string,float>". Function = "a:int,b:float|sum:float", Returns and calls follow
    public static bool TrySetSignature(ScriptGraphNode node, string text, out string? error)
    {
        error = null;
        if (node == null || node.IsDestroyed)
            return false;
        var registry = node.Language.Registry;
        if (!registry.TryGetDefinition(node.NodeType.Value ?? string.Empty, out var definition))
        {
            error = "unknown node";
            return false;
        }
        if (FunctionSignature.FollowsFunction(definition.Kind))
        {
            error = $"a {node.Title} takes its Function's ports; change the Function's instead";
            return false;
        }
        text = (text ?? string.Empty).Trim();
        // a grown pick keeps its count through a new type, unless one is typed with it
        if (definition.GrowsPicks && text.IndexOf('*') < 0 && node.Overload is { Definition.GrowsPicks: true } grown)
            text = NodeRegistry.PickSignature(definition, text, NodeRegistry.PickCount(grown));
        if (!registry.TryResolve(definition, text, out var overload, out error))
        {
            // the inspector writes SyncList, the type is syncList. typed in the wrong case still means that type -xlinka
            string cased = ScriptTypes.FixCase(text);
            if (cased == text || !registry.TryResolve(definition, cased, out overload, out _))
                return false;
            error = null;
        }
        if (definition.HasPorts)
            return SetFunctionPorts(node, overload.Signature, out error);
        string current = node.Signature.Value ?? string.Empty;
        if (overload.Signature == current)
            return true;
        try
        {
            node.Signature.Value = overload.Signature;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            error = "you may not change that node";
            return false;
        }
        InspectorUndo.Record(node, new FieldEditUndoBatch(node.Signature, current, overload.Signature, ValueStep));
        return true;
    }

    // wires that stop fitting stay, marked by the check, so stepping past an overload loses nothing
    public static bool CycleOverload(ScriptGraphNode node, int step)
    {
        if (node == null || node.IsDestroyed)
            return false;
        var choices = SignatureChoices(node);
        if (choices.Count < 2)
            return false;
        string current = node.Signature.Value ?? string.Empty;
        // a grown pick steps through its types and keeps its count
        var picks = node.Overload is { Definition.GrowsPicks: true } grown ? grown : null;
        string types = picks != null ? PickTypes(picks) : current;
        int index = -1;
        for (int i = 0; i < choices.Count; i++)
        {
            if (choices[i] == types)
                index = i;
        }
        int next = index < 0 ? 0 : ((index + step) % choices.Count + choices.Count) % choices.Count;
        string chosen = picks != null ? NodeRegistry.PickSignature(picks.Definition, choices[next], NodeRegistry.PickCount(picks)) : choices[next];
        try
        {
            node.Signature.Value = chosen;
            FitNodeBody(node);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        InspectorUndo.Record(node, new FieldEditUndoBatch(node.Signature, current, chosen, ValueStep));
        return true;
    }

    private static string Describe(ScriptGraphNode? node, string message)
        => node == null ? message : $"{node.Title}: {message}";

    internal static UndoManager? FindUndo(World world)
        => OwnParts.Component<UndoManager>(world.LocalUser?.Root?.Slot);
}
