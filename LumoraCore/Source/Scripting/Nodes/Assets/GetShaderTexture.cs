// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// null when it holds none or the material has no texture by that name
[Node("Assets/Materials/Get Shader Texture", Capability.WorldRead, Hidden = true, Description = "Retired: Shader Texture into Reference Target reads the same. The texture a shader material's texture property holds: an Image Texture node's, by the name the node was given.")]
public sealed class GetShaderTexture : ReadNode
{
    [return: Port("texture")]
    public static IAssetProvider<TextureAsset>? Run(ScriptContext ctx, IAssetProvider<MaterialAsset>? material, string? name)
    {
        if (!ScriptReads.Visible(ctx, material as Component))
            return null;
        return ShaderPropertyFields.Texture(material, name)?.Texture.Target is { IsDestroyed: false } texture
            && ScriptReads.VisibleElement(ctx, texture) ? texture : null;
    }
}
