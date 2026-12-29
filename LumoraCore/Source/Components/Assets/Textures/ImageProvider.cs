// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components;

namespace Lumora.Core.Assets;

// v1 = wrap modes always apply, old saves with UseWrapModes unticked load as Slot via TypeMigrations
[ComponentCategory("Assets")]
[Persistence.SaveTypeVersion(1)]
public class ImageProvider : StaticAssetProvider<TextureAsset>, ICustomInspectorUI, IInspectorNamed
{
    // affects compression/variant identity
    [OldName("IsNormalMap")]
    public readonly Sync<bool> TreatAsNormalMap;

    public readonly Sync<TextureWrapMode> WrapModeU;

    public readonly Sync<TextureWrapMode> WrapModeV;

    public readonly Sync<bool> GenerateMipmaps;

    // pixels. 0 = follow the quality setting, -1 = source resolution
    // neither goes past this machine's Max Texture Size, that's a memory ceiling, not a preference
    public readonly Sync<int> MaxSizeOverride;

    public readonly Sync<bool> AllowCompression;

    public readonly Sync<TextureProfile> Profile;

    public readonly Sync<TextureFilter> Filter;

    [NonPersistent, DontCopy]
    public readonly Sync<string> EditStatus = new("");

    [NonPersistent, DontCopy, HideInInspector]
    public readonly SyncRef<User> Editor = new();

    private readonly TextureSourceEdit _sourceEdit = new();

    // shrinks the stored image, keeps its aspect ratio, never upscales - xlinka
    [SyncMethod]
    public void Resize(int maxSize = 1024) => _sourceEdit.Start(this, URL, EditStatus, Editor, maxSize, TreatAsNormalMap);

    public ImageProvider()
    {
        TreatAsNormalMap = new Sync<bool>(this, false);
        WrapModeU = new Sync<TextureWrapMode>(this, TextureWrapMode.Slot);
        WrapModeV = new Sync<TextureWrapMode>(this, TextureWrapMode.Slot);
        GenerateMipmaps = new Sync<bool>(this, true);
        MaxSizeOverride = new Sync<int>(this, 0);
        AllowCompression = new Sync<bool>(this, true);
        Profile = new Sync<TextureProfile>(this, TextureProfile.Slot);
        Filter = new Sync<TextureFilter>(this, TextureFilter.Slot);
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

    // the settings screen writes from ITS world's thread, maybe not ours, so bounce the re-resolve through our own
    // world
    // never re-request the asset from under it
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

    public int EffectiveMaxSize
    {
        get
        {
            int ceiling = EngineSettings.MaxTextureSize;
            // another user's avatar past the local full detail budget loads its small textures
            int budget = Components.Avatar.AvatarBudget.TextureCapFor(Slot);
            if (budget > 0 && (ceiling <= 0 || budget < ceiling))
                ceiling = budget;
            int over = MaxSizeOverride.Value;
            if (over < 0)
                return ceiling;                             // pinned to source resolution, up to the ceiling
            if (over == 0)
                return ceiling;
            int asked = EngineSettings.SnapTextureSize(over);
            return ceiling > 0 && (asked <= 0 || asked > ceiling) ? ceiling : asked;
        }
    }

    protected override bool ParkedOnArrival => Components.Avatar.AvatarBudget.ParkedFor(Slot);

    private bool IsBundledIcon()
    {
        var url = URL.Value;
        if (url == null)
            return false;
        string? path = url.OriginalString;
        if (url.IsAbsoluteUri && url.Scheme == Persistence.CloudAssetPacker.CloudScheme && CloudVariants.HashOf(url) is { } hash)
            path = BuiltinAssetRegistry.ResUriFor(hash);
        if (path == null || !path.EndsWith(".svg", System.StringComparison.OrdinalIgnoreCase))
            return false;
        return path.StartsWith("res://Assets/Textures/Icons/", System.StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("lumres://Assets/Textures/Icons/", System.StringComparison.OrdinalIgnoreCase)
            || path.Equals("res://Assets/Textures/lumoravricon.svg", System.StringComparison.OrdinalIgnoreCase);
    }

    protected override IAssetVariantDescriptor? GetVariantDescriptor()
    {
        bool icon = IsBundledIcon();
        return new TextureVariantDescriptor(
            GenerateMipmaps.Value,
            WrapModeU.Value,
            WrapModeV.Value,
            TreatAsNormalMap.Value,
            EffectiveMaxSize,
            AllowCompression.Value && !icon ? TextureCompressionKind.Block : TextureCompressionKind.None,
            Profile.Value,
            Filter.Value)
        { BundledIcon = icon };
    }

    // lumora and local addresses stay the key unresolved, variants, sidecar and ladder are filed under those
    // resolved to a file a texture loads at source size with no ladder. hashes the build ships stay build-served -xlinka
    protected override System.Uri ProcessURL(System.Uri assetURL)
    {
        if (assetURL?.Scheme == Persistence.CloudAssetPacker.CloudScheme && CloudVariants.HashOf(assetURL) is { } hash
            && BuiltinAssetRegistry.ResUriFor(hash) == null)
            return new System.Uri($"{Persistence.CloudAssetPacker.CloudScheme}:///{hash}");
        if (assetURL?.Scheme == "local")
            return assetURL;
        return base.ProcessURL(assetURL!);
    }

    public string InspectorName => TexturePreview.HeaderName(this);

    // DIAGNOSTICS -xlinka
    public void BuildInspectorBody(UIBuilder ui)
    {
        var asset = Asset;
        if (asset == null)
        {
            InspectorStats.AddRow(ui, AssetStatsLocale.Texture, URL.Value == null ? AssetStatsLocale.NoUrl : AssetStatsLocale.NotLoaded);
            return;
        }

        var metadata = asset.Metadata;
        var variant = asset.LoadedVariant;

        InspectorStats.AddRow(ui, AssetStatsLocale.Variant, variant is { IsOriginal: false }
            ? AssetStatsLocale.VariantCap(variant.Value.MaxSize)
            : AssetStatsLocale.SourceResolution);
        var cap = EngineSettings.TextureSizeText(EffectiveMaxSize);
        InspectorStats.AddRow(ui, AssetStatsLocale.QualityCap, MaxSizeOverride.Value != 0 ? AssetStatsLocale.Override(cap) : cap);
        InspectorStats.AddRow(ui, AssetStatsLocale.Size, $"{asset.Width}x{asset.Height}");

        if (metadata == null)
        {
            InspectorStats.AddRow(ui, AssetStatsLocale.Format, AssetStatsLocale.NotAnalyzed);
            return;
        }

        InspectorStats.AddRow(ui, AssetStatsLocale.Format, metadata.DescribeFormat());
        InspectorStats.AddRow(ui, AssetStatsLocale.Alpha, metadata.HasAlpha ? AssetStatsLocale.AlphaPresent : AssetStatsLocale.AlphaNone);
        InspectorStats.AddRow(ui, AssetStatsLocale.Mips, metadata.MipCount.ToString());
        InspectorStats.AddRow(ui, AssetStatsLocale.ColorSpace, metadata.SRgb switch
        {
            true => AssetStatsLocale.SrgbDeclared,
            false => AssetStatsLocale.LinearDeclared,
            _ => AssetStatsLocale.NotDeclared,
        });
        if (metadata.IsNormalMap)
            InspectorStats.AddRow(ui, AssetStatsLocale.Marked, AssetStatsLocale.NormalMap);
        if (metadata.IsHdr)
            InspectorStats.AddRow(ui, AssetStatsLocale.Range, AssetStatsLocale.Hdr);

        InspectorStats.AddRow(ui, AssetStatsLocale.Stored, InspectorStats.Bytes(metadata.SourceBytes));
        InspectorStats.AddRow(ui, AssetStatsLocale.Decoded, InspectorStats.Bytes(metadata.DecodedBytes));
        InspectorStats.AddRow(ui, "VRAM", metadata.GpuBytes is { } vram
            ? $"{InspectorStats.OnCard(vram, metadata.CardBytes)} ({metadata.GpuFormat!.Value.Label()})"
            : AssetStatsLocale.NoFormat);

        var db = Engine.Current?.LocalDB;
        var url = URL.Value;
        if (db != null && url != null && url.Scheme == "local")
        {
            var cached = TextureVariantStore.ListCachedVariants(db, url.OriginalString);
            InspectorStats.AddRow(ui, AssetStatsLocale.CachedVariants, cached.Count == 0
                ? AssetStatsLocale.NoneGenerated
                : string.Join(", ", cached.ConvertAll(v => v.MaxSize + "px")));
        }
    }
}
