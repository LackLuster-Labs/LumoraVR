// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Assets;

public sealed class ShaderUniformParam : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;
    public new readonly Sync<string> Name = new();
    public readonly Sync<ShaderUniformType> Type = new();
    public readonly Sync<float4> Value = new();
    public readonly Sync<float2> Range = new();
    public readonly Sync<bool> HasRange = new();
    public readonly Sync<bool> IsColor = new();
    public readonly AssetRef<TextureAsset> Texture = new();
    public readonly AssetRef<CubemapAsset> Cubemap = new();
    // 0 is a single value. an array keeps its entries in Elements or, for pictures, Textures
    public readonly Sync<int> ArraySize = new();
    // Mat3 and Mat4 columns, or the array entries one after another, see ShaderUniformShape
    public readonly SyncFieldList<float4> Elements = new();
    public readonly SyncAssetList<TextureAsset> Textures = new();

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
        // container element, no payload
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        // container element, no payload
    }

    protected override void InternalClearDirty()
    {
    }

    // saved like other composite entries so values and textures survive a save, the host's rebuild after load only
    // carries over what the list holds
    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Name", Name.Save(control));
        dictionary.Add("Type", Type.Save(control));
        dictionary.Add("Value", Value.Save(control));
        dictionary.Add("Range", Range.Save(control));
        dictionary.Add("HasRange", HasRange.Save(control));
        dictionary.Add("IsColor", IsColor.Save(control));
        dictionary.Add("Texture", Texture.Save(control));
        dictionary.Add("Cubemap", Cubemap.Save(control));
        // only when used, every toon property is one of these too and most never are
        if (ArraySize.Value != 0)
            dictionary.Add("ArraySize", ArraySize.Save(control));
        if (Elements.Count > 0)
            dictionary.Add("Elements", Elements.Save(control));
        if (Textures.Count > 0)
            dictionary.Add("Textures", Textures.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Name") is { } nameNode)
            Name.Load(nameNode, control);
        if (dictionary.TryGetNode("Type") is { } typeNode)
            Type.Load(typeNode, control);
        if (dictionary.TryGetNode("Value") is { } valueNode)
            Value.Load(valueNode, control);
        if (dictionary.TryGetNode("Range") is { } rangeNode)
            Range.Load(rangeNode, control);
        if (dictionary.TryGetNode("HasRange") is { } hasRangeNode)
            HasRange.Load(hasRangeNode, control);
        if (dictionary.TryGetNode("IsColor") is { } isColorNode)
            IsColor.Load(isColorNode, control);
        if (dictionary.TryGetNode("Texture") is { } textureNode)
            Texture.Load(textureNode, control);
        if (dictionary.TryGetNode("Cubemap") is { } cubemapNode)
            Cubemap.Load(cubemapNode, control);
        if (dictionary.TryGetNode("ArraySize") is { } arrayNode)
            ArraySize.Load(arrayNode, control);
        if (dictionary.TryGetNode("Elements") is { } elementsNode)
            Elements.Load(elementsNode, control);
        if (dictionary.TryGetNode("Textures") is { } texturesNode)
            Textures.Load(texturesNode, control);
    }

    // type and shape from the shader. a changed type or size starts the values over from the shaders defaults,
    // a kept one keeps what was set on it
    public void Shape(ShaderUniformParser.Definition def, bool fresh = false)
    {
        fresh |= Type.Value != def.Type || ArraySize.Value != def.ArraySize;
        if (fresh)
        {
            Type.Value = def.Type;
            ArraySize.Value = def.ArraySize;
            Value.Value = def.HasDefault ? def.DefaultValue : default;
            if (Texture.Target != null && (def.Type != ShaderUniformType.Texture2D || def.ArraySize > 0))
                Texture.Target = null!;
            if (Cubemap.Target != null && def.Type != ShaderUniformType.TextureCube)
                Cubemap.Target = null!;
        }
        IsColor.Value = def.IsColor;
        HasRange.Value = def.HasRange;
        Range.Value = def.Range;

        int elements = def.Type.ElementCount(def.ArraySize);
        if (fresh || Elements.Count != elements)
        {
            Elements.EnsureExactCount(elements);
            var defaults = def.HasDefault ? def.DefaultElements : null;
            for (int i = 0; i < elements; i++)
            {
                var wanted = defaults != null && i < defaults.Count ? defaults[i] : float4.Zero;
                if (Elements[i] != wanted)
                    Elements[i] = wanted;
            }
        }
        int textures = def.Type.TextureCount(def.ArraySize);
        if (fresh && Textures.Count > 0 || Textures.Count != textures)
        {
            if (fresh)
                Textures.Clear();
            Textures.EnsureExactCount(textures);
        }
    }

    // the matrix as 16 numbers column by column, Mat2 from the lanes, Mat3 and Mat4 from the entry's columns
    public float4x4 Matrix(int entry = 0)
    {
        var type = Type.Value;
        if (type == ShaderUniformType.Mat2 && ArraySize.Value <= 0)
        {
            var v = Value.Value;
            return new float4x4(new float4(v.x, v.y, 0f, 0f), new float4(v.z, v.w, 0f, 0f), float4.Zero, float4.Zero);
        }
        if (type == ShaderUniformType.Mat2)
        {
            var v = entry < Elements.Count ? Elements[entry] : float4.Zero;
            return new float4x4(new float4(v.x, v.y, 0f, 0f), new float4(v.z, v.w, 0f, 0f), float4.Zero, float4.Zero);
        }
        int columns = type.Columns();
        var m = float4x4.Zero;
        for (int c = 0; c < columns; c++)
        {
            int at = entry * columns + c;
            var column = at < Elements.Count ? Elements[at] : float4.Zero;
            switch (c)
            {
                case 0: m.c0 = column; break;
                case 1: m.c1 = column; break;
                case 2: m.c2 = column; break;
                default: m.c3 = column; break;
            }
        }
        return m;
    }

    public override object? GetValueAsObject() => Name.Value;
}
