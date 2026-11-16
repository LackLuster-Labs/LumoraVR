// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;
using Lumora.Shading;

namespace Lumora.Core.Scripting;

// resolve through the property node so renames, recompiles and brief unwiring preserve the field reference
// links address this graph's own material; other materials retain independent values - xlinka
public static class ShaderPropertyLinks
{
    // metres between a Loom card and the Drive Field made next to it
    private const float CardGap = 0.025f;

    private static readonly LocaleText ShaderNodeText = LocaleText.Keyed("Loom.Shader.Link.ShaderNode", "that is a shader node: wire it inside the shader graph");
    internal static readonly LocaleText NoMaterialText = LocaleText.Keyed("Loom.Shader.Link.NoMaterial",
        "this shader graph has no material yet: spawn its orb from the Material Output");
    private static readonly LocaleText NotPropertyText = LocaleText.Keyed("Loom.Shader.Link.NotProperty",
        "only a property node takes a Loom value, once the graph has compiled");
    private static readonly LocaleText NotYetText = LocaleText.Keyed("Loom.Shader.Link.NotYet", "that property is not on the material yet");
    private static readonly LocaleText NotAllowedText = LocaleText.Keyed("Loom.Shader.Link.NotAllowed", "you may not change that material");
    private static readonly LocaleText NoTypeText = LocaleText.Keyed("Loom.Shader.Link.NoType", "that property has no Loom type");

    // null for a node that makes none, a texture, or a graph that has not compiled yet
    public static string? UniformOf(ScriptGraphNode? node)
    {
        if (node is not { IsDestroyed: false } || node.ShaderSpace?.ShaderSource.Target is not { IsDestroyed: false } source
            || source.WornProgram is not { } program)
            return null;
        string runId = node.RunId;
        string nodeId = node.NodeId.Value ?? string.Empty;
        foreach (var list in new[] { program.Uniforms, program.Idle })
        {
            foreach (var uniform in list)
            {
                if (uniform.NodeId != null && (uniform.NodeId == runId || uniform.NodeId == nodeId))
                    return uniform.Type == ShaderType.Texture ? null : uniform.Name;
            }
        }
        return null;
    }

    public static ShaderUniformParam? ParamOf(ScriptGraphNode? node)
    {
        if (UniformOf(node) is not { } uniform || node!.ShaderSpace?.ShaderSource.Target?.Material.Target is not { IsDestroyed: false } material)
            return null;
        foreach (var param in material.Parameters)
        {
            if (param.Name.Value == uniform)
                return param;
        }
        return null;
    }

    // the texture an image node samples on its graph's own material, null before the graph has compiled
    public static ShaderUniformParam? TextureParamOf(ScriptGraphNode? node)
    {
        if (node is not { IsDestroyed: false } || node.ShaderSpace?.ShaderSource.Target is not { IsDestroyed: false } source
            || source.WornProgram is not { } program || source.Material.Target is not { IsDestroyed: false } material)
            return null;
        string runId = node.RunId;
        string nodeId = node.NodeId.Value ?? string.Empty;
        foreach (var list in new[] { program.Uniforms, program.Idle })
        {
            foreach (var uniform in list)
            {
                if (uniform.Type != ShaderType.Texture || uniform.NodeId == null || (uniform.NodeId != runId && uniform.NodeId != nodeId))
                    continue;
                foreach (var param in material.Parameters)
                {
                    if (param.Name.Value == uniform.Name && param.Type.Value == Assets.ShaderUniformType.Texture2D)
                        return param;
                }
            }
        }
        return null;
    }

    public static bool TakesLoom(ScriptGraphNode? node) => ParamOf(node) is { } param && ShaderPropertyFields.Natural(param) != null;

    // a Loom output wired onto a shader property makes a Drive Field next to the Loom card holding the property, fed by
    // that output. wires never cross into the shader graph, this is what dropping one there means. the made node and its
    // wire are one undo step
    public static ScriptGraphNode? DriveFrom(ScriptGraphNode producer, string output, ScriptGraphNode property, out string? error,
        bool record = true)
    {
        error = null;
        if (producer is not { IsDestroyed: false } || producer.World is not { } world)
        {
            error = "that node is gone";
            return null;
        }
        if (producer.ShaderSpace != null)
        {
            error = ShaderNodeText.Resolve();
            return null;
        }
        if (property?.ShaderSpace?.ShaderSource.Target?.Material.Target is not { IsDestroyed: false })
        {
            error = NoMaterialText.Resolve();
            return null;
        }
        if (ParamOf(property) is not { } param || ShaderPropertyFields.Natural(param) is not { } natural)
        {
            error = (UniformOf(property) == null ? NotPropertyText : NotYetText).Resolve();
            return null;
        }
        if (!param.Value.IsWriteAllowed())
        {
            error = NotAllowedText.Resolve();
            return null;
        }
        if (producer.Resolve(out var why) is not { } overload)
        {
            error = why;
            return null;
        }
        int at = overload.OutputIndex(output);
        if (at < 0)
        {
            error = $"{producer.Title} has no output '{output}'";
            return null;
        }
        var given = overload.Outputs[at].Type.ClrType;
        var held = ShaderPropertyLanes.Fits(given, param) ? given : natural.ValueType;
        if (!ScriptTypes.TryGet(held, out var type))
        {
            error = NoTypeText.Resolve();
            return null;
        }

        float width = ScriptCardLayout.For(producer, 0).Width * ScriptEditorStyle.CardScale;
        var slot = producer.Slot;
        var point = slot.LocalPointToGlobal(new float3(width * 1.5f + slot.GlobalScaleToLocal(CardGap), 0f, 0f));
        var facing = slot.LocalPointToGlobal(new float3(width * 1.5f, 0f, 1f));
        var drive = ScriptGraphEditing.PlaceNode(world, "DriveField", type.Name, point, facing, out error, beside: producer.Board, record: record);
        if (drive == null)
            return null;
        drive.SetReference("field", param);
        if (!drive.ConnectInput("value", producer, output, out error))
        {
            drive.Slot.Destroy();
            return null;
        }
        return drive;
    }
}
