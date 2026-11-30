// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

internal static class LoadingPlaceholderMaterial
{
    private const int TextureSize = 64;
    private const int CellSize = 8;

    private static StandardMaterial3D? _material;

    public static Material Get()
    {
        if (_material != null && GodotObject.IsInstanceValid(_material))
            return _material;

        var image = Image.CreateEmpty(TextureSize, TextureSize, false, Image.Format.Rgba8);
        var dark = new Color(0.105f, 0.105f, 0.125f);
        var light = new Color(0.185f, 0.185f, 0.215f);
        for (int y = 0; y < TextureSize; y++)
        {
            for (int x = 0; x < TextureSize; x++)
            {
                bool cell = ((x / CellSize) + (y / CellSize)) % 2 == 0;
                image.SetPixel(x, y, cell ? dark : light);
            }
        }

        var texture = ImageTexture.CreateFromImage(image);

        _material = new StandardMaterial3D
        {
            ResourceName = "LumoraLoadingPlaceholder",
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoTexture = texture,
            // the mesh might have no UVs at all, raw import or procedural surface, so triplanar projects the checker
            // in world space and it reads either way
            Uv1Triplanar = true,
            Uv1Scale = new Vector3(2f, 2f, 2f),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.NearestWithMipmaps,
            // both sides, an inside-out import would show fuck all otherwise which is what this replaces
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        return _material;
    }
}
