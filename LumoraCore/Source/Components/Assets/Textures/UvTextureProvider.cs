// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Textures")]
public sealed class UvTextureProvider : DynamicAssetProvider<TextureAsset>
{
    public readonly Sync<int> Width;
    public readonly Sync<int> Height;
    public readonly Sync<bool> GenerateMipmaps;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Slot);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Slot);

    public UvTextureProvider()
    {
        Width = new Sync<int>(this, 256);
        Height = new Sync<int>(this, 256);
        GenerateMipmaps = new Sync<bool>(this, true);
    }

    protected override void OnAssetCreated(TextureAsset asset) { }

    protected override void UpdateAsset(TextureAsset asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        int width = System.Math.Clamp(Width.Value, 1, 2048);
        int height = System.Math.Clamp(Height.Value, 1, 2048);
        var pixels = new byte[width * height * 4];
        // row 0 is v = 0, that's how our meshes read textures
        for (int y = 0; y < height; y++)
        {
            byte green = TextureBytes.Of((float)y / height);
            int row = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int at = row + x * 4;
                pixels[at] = TextureBytes.Of((float)x / width);
                pixels[at + 1] = green;
                pixels[at + 2] = 0;
                pixels[at + 3] = 255;
            }
        }
        asset.SetImageData(pixels, width, height, GenerateMipmaps.Value);
    }

    protected override void OnAssetCleared() { }
}
