// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Cubemaps")]
public class StaticCubemap : StaticAssetProvider<CubemapAsset>, ICustomInspectorUI
{
    // pixels, 0 uses the source image size - xlinka
    public readonly Sync<int> FaceSize;

    // off gives a hard, aliased sky at grazing angles
    public readonly Sync<bool> GenerateMipmaps;

    // face layout in the source image, Auto detects it on load
    public readonly Sync<CubemapLayout> Layout;

    [NonPersistent, DontCopy]
    public readonly Sync<string> EditStatus = new("");

    [NonPersistent, DontCopy, HideInInspector]
    public readonly SyncRef<User> Editor = new();

    private readonly TextureSourceEdit _sourceEdit = new();

    [SyncMethod]
    public void Resize(int maxSize = 1024) => _sourceEdit.Start(this, URL, EditStatus, Editor, maxSize, cubemap: true);

    public StaticCubemap()
    {
        FaceSize = new Sync<int>(this, 0);
        GenerateMipmaps = new Sync<bool>(this, true);
        Layout = new Sync<CubemapLayout>(this, CubemapLayout.Panorama);
    }

    public override void OnStart()
    {
        base.OnStart();
        EngineSettings.Changed += OnQualitySettingChanged;
    }

    public override void OnDestroy()
    {
        EngineSettings.Changed -= OnQualitySettingChanged;
        base.OnDestroy();
    }

    // fires on the settings world's thread, so bounce the re-resolve through our own world, don't re-request the
    // asset from under it
    private void OnQualitySettingChanged()
    {
        var world = World;
        if (world == null || IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                MarkChangeDirty();
        });
    }

    public int EffectiveFaceSize
    {
        get
        {
            int cap = EngineSettings.MaxTextureSize;
            int requested = FaceSize.Value;
            if (requested <= 0)
                return cap > 0 ? cap : 0;
            return cap > 0 ? System.Math.Min(requested, cap) : requested;
        }
    }

    protected override IAssetVariantDescriptor? GetVariantDescriptor() =>
        new CubemapVariantDescriptor(EffectiveFaceSize, GenerateMipmaps.Value, Layout.Value);

    // read off the loaded asset not the fields, so projected size, source, resident bytes the renderer reported
    public void BuildInspectorBody(UIBuilder ui)
    {
        var asset = Asset;
        if (asset == null)
        {
            InspectorStats.AddRow(ui, AssetStatsLocale.Cubemap, URL.Value == null ? AssetStatsLocale.NoUrl : AssetStatsLocale.NotLoaded);
            return;
        }

        InspectorStats.AddRow(ui, AssetStatsLocale.FaceSize, $"{asset.FaceSize} px");
        InspectorStats.AddRow(ui, AssetStatsLocale.Requested, EffectiveFaceSize > 0 ? $"{EffectiveFaceSize} px" : AssetStatsLocale.FromSource);
        InspectorStats.AddRow(ui, AssetStatsLocale.Source, asset.SourceSize is { } size && asset.SourceLayout is { } layout
            ? Layout.Value == CubemapLayout.Auto
                ? AssetStatsLocale.PictureAuto(size.Width, size.Height, CubemapPicture.Describe(layout))
                : AssetStatsLocale.Picture(size.Width, size.Height, CubemapPicture.Describe(layout))
            : AssetStatsLocale.NotFromPicture);
        InspectorStats.AddRow(ui, AssetStatsLocale.Mips, asset.HasMipmaps ? AssetStatsLocale.Generated : AssetStatsLocale.None);
        InspectorStats.AddRow(ui, AssetStatsLocale.Faces, asset.MemorySize > 0 ? InspectorStats.Bytes(asset.MemorySize) : AssetStatsLocale.CardOnly);
        InspectorStats.AddRow(ui, "VRAM", asset.GpuBytes is { } vram
            ? InspectorStats.Bytes(vram)
            : AssetStatsLocale.NoReport);
    }
}
