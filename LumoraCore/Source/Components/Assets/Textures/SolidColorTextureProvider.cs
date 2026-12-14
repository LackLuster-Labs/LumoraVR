// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Textures")]
public sealed class SolidColorTextureProvider : DynamicAssetProvider<TextureAsset>
{
    public readonly Sync<color> Color;
    public readonly Sync<int> Width;
    public readonly Sync<int> Height;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Slot);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Slot);

    public SolidColorTextureProvider()
    {
        Color = new Sync<color>(this, new color(0f, 0f, 0f, 1f));
        Width = new Sync<int>(this, 4);
        Height = new Sync<int>(this, 4);
    }

    protected override void OnAssetCreated(TextureAsset asset) { }

    protected override void UpdateAsset(TextureAsset asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        int width = System.Math.Clamp(Width.Value, 1, 256);
        int height = System.Math.Clamp(Height.Value, 1, 256);
        var pixels = new byte[width * height * 4];
        var c = Color.Value;
        byte r = TextureBytes.Of(c.r), g = TextureBytes.Of(c.g), b = TextureBytes.Of(c.b), a = TextureBytes.Of(c.a);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = r;
            pixels[i + 1] = g;
            pixels[i + 2] = b;
            pixels[i + 3] = a;
        }
        asset.SetImageData(pixels, width, height, false);
    }

    protected override void OnAssetCleared() { }
}
