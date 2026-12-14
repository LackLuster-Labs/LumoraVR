// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Assets;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Assets;

// Passes draw in list order after the main pass. Parameter names resolve against the parent material.
public sealed class CustomShaderPass : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;
    public readonly AssetRef<ShaderSourceAsset> Shader = new();
    public readonly Sync<BlendMode> BlendMode = new();
    public readonly Sync<Culling> Culling = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
    }

    protected override void InternalClearDirty()
    {
    }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Shader", Shader.Save(control));
        dictionary.Add("BlendMode", BlendMode.Save(control));
        dictionary.Add("Culling", Culling.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Shader") is { } shaderNode)
            Shader.Load(shaderNode, control);
        if (dictionary.TryGetNode("BlendMode") is { } blendNode)
            BlendMode.Load(blendNode, control);
        if (dictionary.TryGetNode("Culling") is { } cullingNode)
            Culling.Load(cullingNode, control);
    }
}
