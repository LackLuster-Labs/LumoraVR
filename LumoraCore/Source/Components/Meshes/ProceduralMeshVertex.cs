// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Meshes;

// Normal and Tangent only count where the mesh doesn't work them out
public sealed class ProceduralMeshVertex : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<float3> Position;
    public readonly Sync<float2> UV0;
    public readonly Sync<float2> UV1 = new(float2.Zero);
    public readonly Sync<float2> UV2 = new(float2.Zero);
    public readonly Sync<float2> UV3 = new(float2.Zero);
    public readonly Sync<color> Color = new(color.White);
    public readonly Sync<float3> Normal = new(float3.Backward);
    public readonly Sync<float4> Tangent = new(new float4(1f, 0f, 0f, -1f));

    public ProceduralMeshVertex() : this(float3.Zero, float2.Zero)
    {
    }

    public ProceduralMeshVertex(float3 position, float2 uv)
    {
        Position = new Sync<float3>(position);
        UV0 = new Sync<float2>(uv);
    }

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public float2 GetUV(int channel) => channel switch
    {
        0 => UV0.Value,
        1 => UV1.Value,
        2 => UV2.Value,
        3 => UV3.Value,
        _ => float2.Zero,
    };

    // hooks every member, rebuild when one changes
    public void Listen(Action changed)
    {
        Position.OnChanged += _ => changed();
        UV0.OnChanged += _ => changed();
        UV1.OnChanged += _ => changed();
        UV2.OnChanged += _ => changed();
        UV3.OnChanged += _ => changed();
        Color.OnChanged += _ => changed();
        Normal.OnChanged += _ => changed();
        Tangent.OnChanged += _ => changed();
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Position", Position.Save(control));
        dictionary.Add("UV0", UV0.Save(control));
        dictionary.Add("UV1", UV1.Save(control));
        dictionary.Add("UV2", UV2.Save(control));
        dictionary.Add("UV3", UV3.Save(control));
        dictionary.Add("Color", Color.Save(control));
        dictionary.Add("Normal", Normal.Save(control));
        dictionary.Add("Tangent", Tangent.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        LoadMember(dictionary, "Position", Position, control);
        LoadMember(dictionary, "UV0", UV0, control);
        LoadMember(dictionary, "UV1", UV1, control);
        LoadMember(dictionary, "UV2", UV2, control);
        LoadMember(dictionary, "UV3", UV3, control);
        LoadMember(dictionary, "Color", Color, control);
        LoadMember(dictionary, "Normal", Normal, control);
        LoadMember(dictionary, "Tangent", Tangent, control);
    }

    public override object? GetValueAsObject() => Position.Value;

    private static void LoadMember(DataTreeDictionary dictionary, string name, SyncElement member, LoadControl control)
    {
        if (dictionary.TryGetNode(name) is { } child)
            member.Load(child, control);
    }
}
