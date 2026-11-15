// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Load State", Capability.WorldRead, Description = "Reports whether an asset is ready on this machine, its loading state, available progress and any load error.",
    Keywords = "is loaded, loading progress, download progress, asset ready, load failed")]
public sealed class AssetLoadInfo : ReadNode
{
    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, IAssetProvider<TextureAsset>? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);

    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, Components.Meshes.IMeshSource? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);

    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, IAssetProvider<MaterialAsset>? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);

    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, IAssetProvider<AudioClip>? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);

    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, IAssetProvider<FontSet>? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);

    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, IAssetProvider<AnimationAsset>? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);

    [return: Port("loaded")]
    public static bool Run(ScriptContext ctx, IAssetProvider<CubemapAsset>? asset, out AssetLoadState state, out float progress, out string error)
        => ScriptAssetLoads.Read(ctx, asset, out state, out progress, out error);
}
