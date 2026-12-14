// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;
using Lumora.Shading;

namespace Lumora.Core.Scripting;

// bridge Loom values through shader properties and a Drive Field on the graph's own material
// attach after compilation creates the property; make the full bridge one undo step
// convert unsupported property types through Loom nodes; texture inputs drive their existing slot
// shader values cannot flow back into Loom - xlinka
public static partial class ScriptGraphEditing
{
    public static readonly LocaleText LinkStep = LocaleText.Keyed("Loom.Undo.LinkShader", "Wire Into Shader");
    private static readonly LocaleText FromShaderText = LocaleText.Keyed("Loom.Shader.Link.FromShader",
        "a shader's values stay on the graphics card: wire it inside its own graph");
    private static readonly LocaleText NoCarrierText = LocaleText.Keyed("Loom.Shader.Link.NoCarrier",
        "a shader takes numbers, vectors, colors, rotations, rects, on/off and textures from Loom");

    private static readonly Type TextureType = typeof(Assets.IAssetProvider<Assets.TextureAsset>);
    private static readonly LocaleText SlowText = LocaleText.Keyed("Loom.Shader.Link.Slow",
        "the shader graph has not compiled, so nothing drives its new property yet");
    private static readonly LocaleText LinkTitle = LocaleText.Keyed("Loom.Shader.Link.Title", "Shader graph");

    // updates between polls for the property, and seconds a link waits for it
    private const int LinkPollUpdates = 6;
    private const double LinkWaitSeconds = 12.0;

    // the property node carrying a Loom value of this type, and the output type it is picked by
    private static (string Type, Type Output)? CarrierFor(Type? given)
    {
        if (given == typeof(float))
            return ("FloatProperty", typeof(float));
        if (given == typeof(float2) || given == typeof(float3) || given == typeof(float4))
            return ("VectorProperty", given);
        if (given == typeof(color) || given == typeof(colorHDR))
            return ("ColorProperty", typeof(color));
        if (given == typeof(bool))
            return ("BooleanProperty", typeof(bool));
        return null;
    }

    private static NodeOverload? OverloadOf(string type, Func<NodeOverload, bool> match)
    {
        if (!ScriptEnvironment.Registry.TryGetDefinition(type, out var definition))
            return null;
        foreach (var overload in definition.KnownOverloads)
        {
            if (match(overload))
                return overload;
        }
        return null;
    }

    private static bool Takes(NodeOverload overload, Type given)
        => overload.Inputs.Count > 0 && overload.Inputs[0].Type.ClrType == given && overload.Outputs.Count > 0;

    // Loom nodes a value goes through before its drive, in order. empty when the property holds it as is
    private static NodeOverload[]? ChainFor(Type? given)
    {
        if (given == null)
            return null;
        if (CarrierFor(given) != null)
            return Array.Empty<NodeOverload>();
        if (OverloadOf("ToFloat", o => Takes(o, given)) is { } number)
            return new[] { number };
        var four = OverloadOf("MakeVector", o => o.Inputs.Count == 4 && o.Outputs.Count > 0 && o.Outputs[0].Type.ClrType == typeof(float4));
        if (four == null)
            return null;
        if (given == typeof(floatQ) && OverloadOf("SplitRotation", o => Takes(o, given)) is { } rotation)
            return new[] { rotation, four };
        if (given == typeof(Rect) && OverloadOf("SplitRectXYWH", o => Takes(o, given)) is { } rect)
            return new[] { rect, four };
        return null;
    }

    private static (string Type, Type Output, NodeOverload[] Chain)? CarrierOf(Type? given)
    {
        if (ChainFor(given) is not { } chain)
            return null;
        var arrives = chain.Length == 0 ? given! : chain[^1].Outputs[0].Type.ClrType;
        return CarrierFor(arrives) is { } carrier ? (carrier.Type, carrier.Output, chain) : null;
    }

    private static bool IsImageTexture(NodeOverload overload) => overload.Definition.ClrType == typeof(ImageTexture);

    // a Loom output this shader input could take through a property
    internal static bool LinksInto(ScriptGraphNode producer, string output, ScriptGraphNode consumer, string input)
    {
        if (producer is not { IsDestroyed: false, ShaderSpace: null } || consumer is not { IsDestroyed: false } || consumer.ShaderSpace == null
            || producer.Overload is not { } from || consumer.Overload is not { } to)
            return false;
        int given = from.OutputIndex(output);
        int wanted = to.ConnectableInputIndex(input);
        if (given < 0 || wanted < 0 || to.Inputs[wanted].IsSetting || !ShaderTypes.TryFrom(to.Inputs[wanted].Type, out var type))
            return false;
        var givenType = from.Outputs[given].Type.ClrType;
        if (type == ShaderType.Texture)
            return givenType == TextureType && IsImageTexture(to);
        return CarrierOf(givenType) != null;
    }

    private static void AddLinkFitting(NodeBoard other, ScriptGraphNode source, ScriptCardHandleKind kind, string sourcePort,
        List<(ScriptGraphNode, ScriptCardHandleKind, string)> fitting)
    {
        if (kind != ScriptCardHandleKind.DataOutput && kind != ScriptCardHandleKind.DataInput)
            return;
        foreach (var node in other.Nodes)
        {
            if (ReferenceEquals(node, source) || !node.IsShown || node.Overload is not { } overload)
                continue;
            if (kind == ScriptCardHandleKind.DataOutput)
            {
                foreach (var port in overload.Inputs)
                {
                    if (!port.IsSetting && LinksInto(source, sourcePort, node, port.Name))
                        fitting.Add((node, ScriptCardHandleKind.DataInput, port.Name));
                }
            }
            else
            {
                foreach (var port in overload.Outputs)
                {
                    if (LinksInto(node, port.Name, source, sourcePort))
                        fitting.Add((node, ScriptCardHandleKind.DataOutput, port.Name));
                }
            }
        }
    }

    // a wire whose ends are one Loom node and one shader node
    private static bool LinkAcross(ScriptGraphNode producer, string output, ScriptGraphNode consumer, string input, out string? error)
    {
        error = null;
        if (producer.ShaderSpace != null)
        {
            error = FromShaderText.Resolve();
            return false;
        }
        return LinkIntoShader(producer, output, consumer, input, out error) != null;
    }

    // the property node made, or null with the reason
    public static ScriptGraphNode? LinkIntoShader(ScriptGraphNode producer, string output, ScriptGraphNode consumer, string input, out string? error)
    {
        error = null;
        if (producer is not { IsDestroyed: false } || consumer is not { IsDestroyed: false } || producer.World is not { } world)
        {
            error = "that node is gone";
            return null;
        }
        if (consumer.ShaderSpace is not { } space)
        {
            error = "that is not a shader node";
            return null;
        }
        if (ShaderGraphOutput.MaterialOf(space) == null)
        {
            error = ShaderPropertyLinks.NoMaterialText.Resolve();
            return null;
        }
        if (!LinksInto(producer, output, consumer, input))
        {
            error = NoCarrierText.Resolve();
            return null;
        }
        if (!MayWire(consumer, false, input))
        {
            error = "you may not change that node";
            return null;
        }
        var given = producer.Overload!.Outputs[producer.Overload.OutputIndex(output)].Type.ClrType;
        if (given == TextureType)
        {
            AwaitTexture(world, producer, output, consumer, world.Time.TotalTime + LinkWaitSeconds);
            return consumer;
        }
        var carrier = CarrierOf(given)!.Value;
        if (!space.Language.Registry.TryGetDefinition(carrier.Type, out var definition))
        {
            error = $"'{carrier.Type}' is not a shader node";
            return null;
        }
        string? signature = null;
        string? port = null;
        foreach (var overload in definition.KnownOverloads)
        {
            if (overload.Outputs.Count > 0 && overload.Outputs[0].Type.ClrType == carrier.Output)
            {
                signature = definition.KnownOverloads.Count > 1 ? overload.Signature : null;
                port = overload.Outputs[0].Name;
                break;
            }
        }
        if (port == null)
        {
            error = NoCarrierText.Resolve();
            return null;
        }

        ScriptGraphNode? property;
        try
        {
            property = MakeNode(space, carrier.Type, signature, consumer.Slot.LocalPosition.Value, out error);
        }
        catch (UnauthorizedAccessException)
        {
            error = "you may not change that shader graph";
            return null;
        }
        if (property == null)
            return null;
        // left of the card it feeds, level with it, named after the Loom node so the material lists it as that
        float width = ScriptCardLayout.For(property, 0).Width * ScriptEditorStyle.CardScale;
        property.Slot.LocalPosition.Value = consumer.Slot.LocalPosition.Value - new float3(width + MakeBelowGap * ScriptEditorStyle.CardScale, 0f, 0f);
        NameUniquely(space, property, producer.Title is { Length: > 0 } title ? title : null);
        if (definition.Name == "FloatProperty")
        {
            // no range, the drive writes the value as is
            property.SetValue("min", GraphValue.Of(0.0));
            property.SetValue("max", GraphValue.Of(0.0));
        }

        string beforeSignature = consumer.Signature.Value ?? string.Empty;
        var widened = Widen(consumer, input, property, port);
        var wire = TryWire(consumer, false, input, property, port, out error);
        if (wire == null)
        {
            widened?.Undo();
            property.Slot.Destroy();
            return null;
        }
        wire.CaptureSignatures(beforeSignature, consumer.Signature.Value ?? string.Empty);
        var records = new List<IUndoBatch> { SlotExistenceUndoBatch.Created(world, new[] { property.Slot }, LinkStep), wire };
        AwaitProperty(world, producer, output, carrier.Chain, property, records, world.Time.TotalTime + LinkWaitSeconds);
        return property;
    }

    // a Loom node to the right of another's card, facing the same way
    private static ScriptGraphNode? PlaceBeside(World world, ScriptGraphNode beside, string type, string? signature, out string? error)
    {
        float width = ScriptCardLayout.For(beside, 0).Width * ScriptEditorStyle.CardScale;
        var slot = beside.Slot;
        var point = slot.LocalPointToGlobal(new float3(width * 1.5f + slot.GlobalScaleToLocal(0.025f), 0f, 0f));
        var facing = slot.LocalPointToGlobal(new float3(width * 1.5f, 0f, 1f));
        return PlaceNode(world, type, signature, point, facing, out error, beside: beside.Board, record: false);
    }

    // the conversion nodes in a row beside the Loom card, each fed by the one before. output for input where the
    // counts match like a split into a Make Vector, else the first output. feed is what the drive takes from
    private static bool MakeChain(World world, ScriptGraphNode producer, string output, NodeOverload[] chain, List<IUndoBatch> records,
        out ScriptGraphNode feed, out string feedPort, out string? error)
    {
        feed = producer;
        feedPort = output;
        error = null;
        var outs = new List<string> { output };
        foreach (var step in chain)
        {
            var node = PlaceBeside(world, feed, step.Definition.Name, step.Signature, out error);
            if (node == null)
                return false;
            bool each = outs.Count == step.Inputs.Count;
            for (int i = 0; i < (each ? step.Inputs.Count : 1); i++)
            {
                if (!node.ConnectInput(step.Inputs[i].Name, feed, each ? outs[i] : outs[0], out error))
                {
                    node.Slot.Destroy();
                    return false;
                }
            }
            records.Add(SlotExistenceUndoBatch.Created(world, new[] { node.Slot }, LinkStep));
            feed = node;
            outs.Clear();
            foreach (var port in step.Outputs)
                outs.Add(port.Name);
            feedPort = outs[0];
        }
        return true;
    }

    // a texture onto an image node holds the slot that node already samples, on the graph's own material
    private static void AwaitTexture(World world, ScriptGraphNode producer, string output, ScriptGraphNode image, double until)
    {
        world.RunInUpdates(LinkPollUpdates, () =>
        {
            if (world.IsDestroyed || producer.IsDestroyed || image.IsDestroyed)
                return;
            if (ShaderPropertyLinks.TextureParamOf(image) is { } param)
            {
                string? error = null;
                ScriptGraphNode? drive = null;
                try
                {
                    drive = PlaceBeside(world, producer, "DriveReference", "texture", out error);
                    if (drive != null)
                    {
                        drive.SetReference("reference", param.Texture);
                        if (!drive.ConnectInput("target", producer, output, out error))
                        {
                            drive.Slot.Destroy();
                            drive = null;
                        }
                    }
                }
                catch (UnauthorizedAccessException ex)
                {
                    error = ex.Message;
                }
                if (drive != null)
                    Record(world, LinkStep, new List<IUndoBatch> { SlotExistenceUndoBatch.Created(world, new[] { drive.Slot }, LinkStep) });
                else
                    ToolNotice.Say(world, LinkTitle.Resolve(), error ?? SlowText.Resolve());
                return;
            }
            if (world.Time.TotalTime >= until)
            {
                ToolNotice.Say(world, LinkTitle.Resolve(), SlowText.Resolve());
                return;
            }
            AwaitTexture(world, producer, output, image, until);
        });
    }

    // the drive joins the step once the property is on the material. a graph that never compiles keeps its property node
    private static void AwaitProperty(World world, ScriptGraphNode producer, string output, NodeOverload[] chain, ScriptGraphNode property,
        List<IUndoBatch> records, double until)
    {
        world.RunInUpdates(LinkPollUpdates, () =>
        {
            if (world.IsDestroyed)
                return;
            if (property.IsDestroyed || producer.IsDestroyed)
            {
                if (!property.IsDestroyed)
                    Record(world, LinkStep, records);
                return;
            }
            if (ShaderPropertyLinks.TakesLoom(property))
            {
                string? error = null;
                ScriptGraphNode? drive = null;
                try
                {
                    if (MakeChain(world, producer, output, chain, records, out var feed, out var feedPort, out error))
                        drive = ShaderPropertyLinks.DriveFrom(feed, feedPort, property, out error, record: false);
                }
                catch (UnauthorizedAccessException ex)
                {
                    error = ex.Message;
                }
                if (drive != null)
                    records.Add(SlotExistenceUndoBatch.Created(world, new[] { drive.Slot }, LinkStep));
                else
                    ToolNotice.Say(world, LinkTitle.Resolve(), error ?? SlowText.Resolve());
                Record(world, LinkStep, records);
                return;
            }
            if (world.Time.TotalTime >= until)
            {
                Record(world, LinkStep, records);
                ToolNotice.Say(world, LinkTitle.Resolve(), SlowText.Resolve());
                return;
            }
            AwaitProperty(world, producer, output, chain, property, records, until);
        });
    }
}
