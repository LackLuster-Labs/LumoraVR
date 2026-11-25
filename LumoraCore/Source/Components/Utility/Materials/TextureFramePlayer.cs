// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

// grid and frame times come from the loaded texture not synced fields, a lower size cap holds smaller frames
// session clock not World.Time which is zero at each machines start, so a late joiner lands mid-loop. drives are local -xlinka
[ComponentCategory("Utility/Materials")]
[DefaultUpdateOrder(-100)]
public class TextureFramePlayer : Component
{
    public readonly AssetRef<TextureAsset> Texture;

    // 1 = file speed, 2 = twice as fast, 0 holds the first frame
    public readonly Sync<float> Speed;

    public readonly FieldDrive<float2> Scale;

    public readonly FieldDrive<float2> Offset;

    private TextureAsset? _shownOn;
    private int _shownFrame = -1;
    private int _shownWidth;
    private int _shownFrames;

    public TextureFramePlayer()
    {
        Texture = new AssetRef<TextureAsset>(this);
        Speed = new Sync<float>(this, 1f);
        Scale = new FieldDrive<float2>(this) { LocalValueOnly = true };
        Offset = new FieldDrive<float2>(this) { LocalValueOnly = true };
    }

    public int CurrentFrame
    {
        get
        {
            var asset = Texture.Asset;
            float speed = Speed.Value;
            if (asset == null || asset.AnimationFrames <= 1 || speed == 0f || !float.IsFinite(speed))
                return 0;
            return asset.AnimationFrameAt(UtilityClock.Seconds(World) * speed);
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var asset = Texture.Asset;
        int frame = CurrentFrame;
        int frames = asset?.AnimationFrames ?? 1;
        int width = asset?.Width ?? 0;
        if (ReferenceEquals(asset, _shownOn) && frame == _shownFrame && frames == _shownFrames && width == _shownWidth)
            return;
        _shownOn = asset;
        _shownFrame = frame;
        _shownFrames = frames;
        _shownWidth = width;
        Apply(asset, frame);
    }

    private void Apply(TextureAsset? asset, int frame)
    {
        if (asset == null || asset.AnimationFrames <= 1 || asset.Width <= 0 || asset.Height <= 0)
        {
            Scale.SetValue(float2.One);
            Offset.SetValue(float2.Zero);
            return;
        }

        // half a texel in from each cell edge so filtering never bleeds into the next frame
        var cell = asset.AnimationFrameRect(frame);
        float insetU = 0.5f / asset.Width;
        float insetV = 0.5f / asset.Height;
        Scale.SetValue(new float2(cell.width - 2f * insetU, cell.height - 2f * insetV));
        Offset.SetValue(new float2(cell.x + insetU, cell.y + insetV));
    }
}
