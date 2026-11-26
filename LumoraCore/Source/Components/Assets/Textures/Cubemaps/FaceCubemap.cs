// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Localization;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Cubemaps")]
public class FaceCubemap : DynamicAssetProvider<CubemapAsset>, ICustomInspectorUI
{
    public readonly AssetRef<TextureAsset> PositiveX;
    public readonly AssetRef<TextureAsset> NegativeX;
    public readonly AssetRef<TextureAsset> PositiveY;
    public readonly AssetRef<TextureAsset> NegativeY;
    public readonly AssetRef<TextureAsset> PositiveZ;
    public readonly AssetRef<TextureAsset> NegativeZ;

    public readonly Sync<bool> GenerateMipmaps;

    // empty when the last assembly succeeded
    private LocaleText _status = AssetStatsLocale.NoFaces;

    // loaded faces drop pixels once the renderer has the face so reread from file
    // kept here till the cube is built, six large faces can outgrow the pixel read cache
    private TexturePixels?[]? _read;
    private Task? _reading;

    public FaceCubemap()
    {
        PositiveX = new AssetRef<TextureAsset>(this);
        NegativeX = new AssetRef<TextureAsset>(this);
        PositiveY = new AssetRef<TextureAsset>(this);
        NegativeY = new AssetRef<TextureAsset>(this);
        PositiveZ = new AssetRef<TextureAsset>(this);
        NegativeZ = new AssetRef<TextureAsset>(this);
        GenerateMipmaps = new Sync<bool>(this, true);
    }

    private AssetRef<TextureAsset>[] Faces() => new[]
    {
        PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ,
    };

    protected override void OnAssetCreated(CubemapAsset asset) { }

    protected override void UpdateAsset(CubemapAsset asset)
    {
        var refs = Faces();
        var sources = new TextureAsset[6];
        for (int i = 0; i < 6; i++)
        {
            var texture = refs[i].Asset;
            if (texture == null || !texture.CanReadPixels || texture.Width <= 0)
            {
                _status = AssetStatsLocale.WaitingFor(((CubemapFace)i).ToString());
                return;
            }
            if (texture.PixelFormat != TextureFormatKind.RGBA8)
            {
                _status = AssetStatsLocale.Not8Bit(((CubemapFace)i).ToString(), texture.PixelFormat.Label());
                return;
            }
            sources[i] = texture;
        }

        int size = sources[0].Width;
        for (int i = 0; i < 6; i++)
        {
            if (sources[i].Width != size || sources[i].Height != size)
            {
                _status = AssetStatsLocale.WrongSize(((CubemapFace)i).ToString(), sources[i].Width, sources[i].Height, size);
                return;
            }
        }

        if (size < CubemapAsset.MinFaceSize || size > CubemapAsset.MaxFaceSize)
        {
            _status = AssetStatsLocale.SizeOutside(size, CubemapAsset.MinFaceSize, CubemapAsset.MaxFaceSize);
            return;
        }

        // decoded rows are top-down same as cube face upload, no flip
        var faces = new byte[6][];
        bool missing = false;
        for (int i = 0; i < 6; i++)
        {
            var pixels = sources[i].TryGetPixels();
            if (pixels == null && _read?[i] is { } kept && kept.Version == sources[i].Version)
                pixels = kept;
            if (pixels == null || pixels.Levels.Length == 0)
                missing = true;
            else
                faces[i] = pixels.Levels[0];
        }
        if (missing)
        {
            _status = AssetStatsLocale.Reading;
            ReadFaces(sources);
            return;
        }

        _read = null;
        _status = LocaleText.Empty;
        asset.SetFaces(faces, size, GenerateMipmaps.Value);
    }

    private void ReadFaces(TextureAsset[] sources)
    {
        if (_reading is { IsCompleted: false })
            return;
        var reads = new Task<TexturePixels?>[6];
        for (int i = 0; i < 6; i++)
            reads[i] = sources[i].GetPixelsAsync();
        _reading = Task.WhenAll(reads).ContinueWith(done =>
        {
            if (done.Status != TaskStatus.RanToCompletion || IsDestroyed)
                return;
            _read = done.Result;
            if (Array.TrueForAll(done.Result, pixels => pixels != null))
                MarkChangeDirty();
            else
                _status = AssetStatsLocale.ReadFailed;
        }, TaskScheduler.Default);
    }

    protected override void OnAssetCleared() { }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var asset = Asset;
        InspectorStats.AddRow(ui, AssetStatsLocale.FaceSize, asset is { FaceSize: > 0 } ? $"{asset.FaceSize} px" : AssetStatsLocale.NotAssembled);
        var status = _status;
        InspectorStats.AddRow(ui, AssetStatsLocale.Status, status.IsEmpty ? AssetStatsLocale.Assembled : status);
        if (asset != null && asset.FaceSize > 0)
        {
            InspectorStats.AddRow(ui, AssetStatsLocale.Faces, asset.MemorySize > 0 ? InspectorStats.Bytes(asset.MemorySize) : AssetStatsLocale.CardOnly);
            InspectorStats.AddRow(ui, "VRAM", asset.GpuBytes is { } vram
                ? InspectorStats.Bytes(vram)
                : AssetStatsLocale.NoReport);
        }
    }
}
