// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Casting;

// saved by name in the account settings, append only
public enum ScreenCastQuality
{
    Hd720p30,
    Hd1080p30,
    Hd1080p60,
}

// bitrate is bits per second and starts below the cap to avoid saturating unknown uplinks - xlinka
public readonly struct ScreenCastPreset
{
    public const int FloorBitrate = 400_000;

    public readonly int Width;
    public readonly int Height;
    public readonly int FrameRate;
    public readonly int StartBitrate;
    public readonly int MaxBitrate;

    public ScreenCastPreset(int width, int height, int frameRate, int startBitrate, int maxBitrate)
    {
        Width = width;
        Height = height;
        FrameRate = frameRate;
        StartBitrate = startBitrate;
        MaxBitrate = maxBitrate;
    }

    public static ScreenCastPreset For(ScreenCastQuality quality) => quality switch
    {
        ScreenCastQuality.Hd720p30 => new ScreenCastPreset(1280, 720, 30, 2_000_000, 4_000_000),
        ScreenCastQuality.Hd1080p60 => new ScreenCastPreset(1920, 1080, 60, 4_500_000, 12_000_000),
        _ => new ScreenCastPreset(1920, 1080, 30, 3_000_000, 8_000_000),
    };

    public static string Label(ScreenCastQuality quality) => quality switch
    {
        ScreenCastQuality.Hd720p30 => "720p30",
        ScreenCastQuality.Hd1080p60 => "1080p60",
        _ => "1080p30",
    };

    // fits inside the preset box at the picture's own aspect, never bigger than the picture, even sides for 4:2:0
    public void Fit(int width, int height, out int outWidth, out int outHeight)
    {
        outWidth = width;
        outHeight = height;
        if (width <= 0 || height <= 0)
            return;
        double scale = System.Math.Min(1.0, System.Math.Min((double)Width / width, (double)Height / height));
        outWidth = System.Math.Max(16, (int)(width * scale) & ~1);
        outHeight = System.Math.Max(16, (int)(height * scale) & ~1);
    }
}
