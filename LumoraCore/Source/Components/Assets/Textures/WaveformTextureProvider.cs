// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// a streamed clip is never read for this, a long one would hold the frame, so it only shows the middle line -xlinka
[ComponentCategory("Assets/Textures")]
public sealed class WaveformTextureProvider : DynamicAssetProvider<TextureAsset>
{
    public readonly AssetRef<AudioClip> Clip;
    public readonly Sync<int> Width;
    public readonly Sync<int> Height;
    public readonly Sync<color> ForegroundColor;
    public readonly Sync<color> BackgroundColor;

    public readonly Sync<TextureFilter> Filter = new(TextureFilter.Slot);
    public readonly Sync<TextureWrapMode> WrapModeU = new(TextureWrapMode.Clamp);
    public readonly Sync<TextureWrapMode> WrapModeV = new(TextureWrapMode.Clamp);

    private AudioClip? _waiting;

    public WaveformTextureProvider()
    {
        Clip = new AssetRef<AudioClip>(this);
        Width = new Sync<int>(this, 1024);
        Height = new Sync<int>(this, 128);
        ForegroundColor = new Sync<color>(this, new color(1f, 1f, 1f, 1f));
        BackgroundColor = new Sync<color>(this, new color(0f, 0f, 0f, 1f));
    }

    protected override void OnAssetCreated(TextureAsset asset) { }

    protected override void UpdateAsset(TextureAsset asset)
    {
        asset.SetSampling(Filter.Value, WrapModeU.Value, WrapModeV.Value);
        int width = System.Math.Clamp(Width.Value, 1, 4096);
        int height = System.Math.Clamp(Height.Value, 1, 1024);
        var clip = Clip.Asset;
        WaitFor(clip is { IsReady: false } ? clip : null);
        var data = clip is { IsReady: true } ? clip.Data : null;
        var peaks = new float[width];
        if (data != null && !data.IsStreamed && data.FrameCount > 0 && data.Channels > 0)
            Measure(data.Samples, data.Channels, data.FrameCount, peaks);

        var pixels = new byte[width * height * 4];
        var fg = ForegroundColor.Value;
        var bg = BackgroundColor.Value;
        float middle = (height - 1) * 0.5f;
        for (int x = 0; x < width; x++)
        {
            // at least the middle line so a silent stretch still reads as part of the clip
            float reach = System.Math.Max(0.5f, peaks[x] * height * 0.5f);
            for (int y = 0; y < height; y++)
            {
                bool on = System.Math.Abs(y - middle) <= reach;
                Write(pixels, (y * width + x) * 4, on ? fg : bg);
            }
        }
        asset.SetImageData(pixels, width, height, false);
    }

    private static void Measure(float[] samples, int channels, int frames, float[] peaks)
    {
        int columns = peaks.Length;
        for (int column = 0; column < columns; column++)
        {
            long first = (long)frames * column / columns;
            long last = System.Math.Max(first + 1, (long)frames * (column + 1) / columns);
            float peak = 0f;
            for (long frame = first; frame < last && frame < frames; frame++)
            {
                long at = frame * channels;
                for (int c = 0; c < channels; c++)
                {
                    float value = System.Math.Abs(samples[at + c]);
                    if (value > peak)
                        peak = value;
                }
            }
            peaks[column] = System.Math.Min(1f, peak);
        }
    }

    // a clip still loading redraws once it lands, nothing else triggers the redraw
    private void WaitFor(AudioClip? clip)
    {
        if (ReferenceEquals(clip, _waiting))
            return;
        if (_waiting != null)
            _waiting.Ready -= OnClipReady;
        _waiting = clip;
        if (clip != null)
            clip.Ready += OnClipReady;
    }

    private void OnClipReady(AudioClip clip)
    {
        clip.Ready -= OnClipReady;
        if (ReferenceEquals(_waiting, clip))
            _waiting = null;
        if (!IsDestroyed)
            MarkChangeDirty();
    }

    private static void Write(byte[] pixels, int index, in color value)
    {
        pixels[index] = TextureBytes.Of(value.r);
        pixels[index + 1] = TextureBytes.Of(value.g);
        pixels[index + 2] = TextureBytes.Of(value.b);
        pixels[index + 3] = TextureBytes.Of(value.a);
    }

    protected override void OnAssetCleared() => WaitFor(null);
}
