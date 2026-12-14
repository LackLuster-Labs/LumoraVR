// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Helpers;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// QR quiet zone is four modules. Text is synced; Show overrides it in local memory.
// Secrets must use Show because synced fields are readable by world content.
[ComponentCategory("Assets/Textures")]
public sealed class QrTextureProvider : DynamicAssetProvider<TextureAsset>
{
    private const int QuietZone = 4;
    private const int TargetPixels = 512;

    public readonly Sync<string> Text;
    public readonly Sync<QrErrorLevel> ErrorCorrection;
    public readonly Sync<color> Dark;
    public readonly Sync<color> Light;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Slot);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Slot);

    private string? _shown;

    // modules across incl. quiet zone, 0 while there's nothing to encode or it's too long for a code
    public int Modules { get; private set; }

    public QrTextureProvider()
    {
        Text = new Sync<string>(this, string.Empty);
        ErrorCorrection = new Sync<QrErrorLevel>(this, QrErrorLevel.M);
        Dark = new Sync<color>(this, color.Black);
        Light = new Sync<color>(this, color.White);
    }

    // world thread only. field changes stop applying from here on, the shown text is what this one is for
    public void Show(string text)
    {
        _shown = text ?? string.Empty;
        LocalManualUpdate = true;
        RunManualUpdate();
    }

    protected override void OnAssetCreated(TextureAsset asset) { }

    protected override void UpdateAsset(TextureAsset asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        var text = _shown ?? Text.Value ?? string.Empty;
        var level = Enum.IsDefined(ErrorCorrection.Value) ? ErrorCorrection.Value : QrErrorLevel.M;
        var modules = text.Length == 0 ? null : QrCode.Encode(text, level);
        int count = modules?.GetLength(0) ?? 0;
        int across = count + QuietZone * 2;
        int scale = System.Math.Max(2, TargetPixels / across);
        int size = across * scale;
        var light = Light.Value;
        var dark = Dark.Value;
        byte lr = TextureBytes.Of(light.r), lg = TextureBytes.Of(light.g), lb = TextureBytes.Of(light.b), la = TextureBytes.Of(light.a);
        byte dr = TextureBytes.Of(dark.r), dg = TextureBytes.Of(dark.g), db = TextureBytes.Of(dark.b), da = TextureBytes.Of(dark.a);
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = lr;
            pixels[i + 1] = lg;
            pixels[i + 2] = lb;
            pixels[i + 3] = la;
        }
        if (modules != null)
        {
            for (int row = 0; row < count; row++)
            {
                for (int column = 0; column < count; column++)
                {
                    if (!modules[row, column])
                        continue;
                    int top = (row + QuietZone) * scale;
                    int left = (column + QuietZone) * scale;
                    for (int y = top; y < top + scale; y++)
                    {
                        int at = (y * size + left) * 4;
                        for (int x = 0; x < scale; x++, at += 4)
                        {
                            pixels[at] = dr;
                            pixels[at + 1] = dg;
                            pixels[at + 2] = db;
                            pixels[at + 3] = da;
                        }
                    }
                }
            }
        }
        Modules = modules == null ? 0 : across;
        asset.SetImageData(pixels, size, size, mipmaps: true);
    }

    // the shown text goes with the asset, whatever uses the texture next draws from Text again
    protected override void OnAssetCleared()
    {
        _shown = null;
        LocalManualUpdate = false;
        Modules = 0;
    }
}
