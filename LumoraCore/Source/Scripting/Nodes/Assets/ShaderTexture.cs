// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// null when the material has no texture by that name, an Image Texture nodes only exists once its graph is the shader -xlinka
// a built-in material's texture is its own reference field, by member name or the name a material file gives it
[Node("Assets/Materials/Shader Texture", Capability.WorldRead, Description = "Finds a named texture property of a material as a reference: a shader material's Image Texture node by the name it was given, or a built-in material's own texture. Reference Target reads the texture it holds, Set Reference Target puts one in or empties it.",
    Keywords = "material texture, texture slot, texture property, image texture, shader parameter")]
public sealed class ShaderTexture : ReadNode
{
    [return: Port("reference")]
    public static ISyncRef? Run(ScriptContext ctx, IAssetProvider<MaterialAsset>? material, string? name)
    {
        if (!ScriptReads.Visible(ctx, material as Component))
            return null;
        if (material is not CustomShaderMaterial && material is Component builtIn)
        {
            int index = MaterialFieldNames.Find(builtIn, name);
            return index >= 0 && builtIn.GetSyncMember(index) is ISyncRef reference and not ConflictingSyncElement { IsHostOnly: true } ? reference : null;
        }
        return ShaderPropertyFields.Texture(material, name)?.Texture;
    }
}
