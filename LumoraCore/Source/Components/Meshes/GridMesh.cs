// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Phos;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// faces -Z with mean RGB displacement along +Z and texture top mapped to sheet top
// LegacyLayout preserves older winding and V direction - xlinka
[SaveTypeVersion(1)]
[ComponentCategory("Assets/Procedural Meshes")]
public class GridMesh : ProceduralMesh
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> Size;
    public readonly Sync<int> SegmentsX;
    public readonly Sync<int> SegmentsY;
    public readonly Sync<floatQ> Rotation;
    public readonly Sync<bool> FlatShading;
    public readonly Sync<float2> UVScale;
    public readonly Sync<float2> UVOffset;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DisplacementMagnitude;
    public readonly AssetRef<TextureAsset> DisplacementTexture;

    // drawn from the +Z side with V counting up, how grids were saved before
    public readonly Sync<bool> LegacyLayout;

    private PhosGrid? _grid;
    private float2 _size;
    private int _segX;
    private int _segY;
    private floatQ _rotation;
    private bool _flatShading;
    private float2 _uvScale;
    private float2 _uvOffset;
    private float _magnitude;
    private bool _legacy;
    private TexturePixels? _pixels;

    private TextureAsset? _seenTexture;
    private int _seenVersion;
    private TextureAsset? _awaitedTexture;

    public GridMesh()
    {
        Size = new Sync<float2>(this, new float2(1f, 1f));
        SegmentsX = new Sync<int>(this, 12);
        SegmentsY = new Sync<int>(this, 12);
        Rotation = new Sync<floatQ>(this, floatQ.Identity);
        FlatShading = new Sync<bool>(this, false);
        UVScale = new Sync<float2>(this, new float2(1f, 1f));
        UVOffset = new Sync<float2>(this, float2.Zero);
        DisplacementMagnitude = new Sync<float>(this, 1f);
        DisplacementTexture = new AssetRef<TextureAsset>(this);
        LegacyLayout = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Size);
        SubscribeToChanges(SegmentsX);
        SubscribeToChanges(SegmentsY);
        SubscribeToChanges(Rotation);
        SubscribeToChanges(FlatShading);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(UVOffset);
        SubscribeToChanges(DisplacementMagnitude);
        SubscribeToChanges(LegacyLayout);
        DisplacementTexture.OnChanged += _ => MeshChanged();
    }

    // the texture's asset arriving or reloading shows up here as a change, not as a field write
    public override void OnChanges()
    {
        var texture = DisplacementTexture.Asset;
        int version = texture?.Version ?? 0;
        if (!ReferenceEquals(texture, _seenTexture) || version != _seenVersion)
        {
            _seenTexture = texture;
            _seenVersion = version;
            MeshChanged();
        }
        base.OnChanges();
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _size = Size.Value;
        _segX = System.Math.Clamp(SegmentsX.Value, 1, 128);
        _segY = System.Math.Clamp(SegmentsY.Value, 1, 128);
        _rotation = Rotation.Value;
        _flatShading = FlatShading.Value;
        _legacy = LegacyLayout.Value;
        _uvScale = UVScale.Value;
        _uvOffset = UVOffset.Value;
        float magnitude = DisplacementMagnitude.Value;
        _magnitude = float.IsFinite(magnitude) ? magnitude : 0f;
        _pixels = ReadPixels(DisplacementTexture.Asset);
    }

    // textures keep no pixels until requested, the first request decodes on the pool and then this rebuilds
    private TexturePixels? ReadPixels(TextureAsset? texture)
    {
        if (texture == null)
            return null;
        var pixels = texture.TryGetPixels();
        if (pixels != null || ReferenceEquals(_awaitedTexture, texture))
            return pixels;
        _awaitedTexture = texture;
        var world = World;
        texture.GetPixelsAsync().ContinueWith(_ => world?.RunSynchronously(() =>
        {
            _awaitedTexture = null;
            if (!IsDestroyed && ReferenceEquals(DisplacementTexture.Asset, texture))
                MeshChanged();
        }));
        return null;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool rebuild = _grid != null && (_grid.SegmentsX != _segX || _grid.SegmentsY != _segY || _grid.FlatShading != _flatShading
            || _grid.LegacyLayout != _legacy);
        uploadHint[MeshUploadHint.Flag.Geometry] = _grid == null || rebuild;

        if (_grid == null || rebuild)
        {
            if (_grid != null)
                mesh.Clear();
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            _grid = new PhosGrid(submesh, _segX, _segY, _flatShading, _legacy);
        }

        _grid.Size = _size;
        _grid.Rotation = _rotation;
        _grid.UVScale = _uvScale;
        _grid.UVOffset = _uvOffset;
        _grid.PointDisplacement = Displacement();
        _grid.Update();
    }

    private System.Func<int, int, float3>? Displacement()
    {
        var pixels = _pixels;
        if (pixels == null || pixels.Levels.Length == 0 || pixels.Levels[0] is not { } bytes
            || bytes.LongLength != (long)pixels.Width * pixels.Height * (pixels.IsHalf ? 8 : 4))
            return null;
        var level = new ScriptAssets.Level(bytes, pixels.Width, pixels.Height, pixels.IsHalf);
        float magnitude = _magnitude;
        float columns = _segX + 1;
        float rows = _segY + 1;
        int top = _segY;
        return (x, y) =>
        {
            var c = level.Sample(new float2(x / columns, (top - y) / rows), TextureWrapMode.Clamp);
            return new float3(0f, 0f, (c.r + c.g + c.b / 3f) * magnitude);
        };
    }

    protected override void ClearMeshData()
    {
        _grid = null;
    }
}
