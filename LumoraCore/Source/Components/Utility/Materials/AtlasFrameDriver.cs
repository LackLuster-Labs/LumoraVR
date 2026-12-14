// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Materials")]
[DefaultUpdateOrder(-100)]
public class AtlasFrameDriver : Component
{
    public readonly Sync<int> Columns;

    public readonly Sync<int> Rows;

    // 0 = whole grid, set it when the last row is only part full
    public readonly Sync<int> FrameCount;

    // 0 holds on Frame
    public readonly Sync<float> FramesPerSecond;

    // shown while the rate is 0, wraps
    public readonly Sync<int> Frame;

    // sheets are almost always left to right from the TOP row while V counts up from the bottom. clear this for a
    // bottom-up sheet
    public readonly Sync<bool> TopDownRows;

    public readonly FieldDrive<float2> Scale;

    public readonly FieldDrive<float2> Offset;

    public AtlasFrameDriver()
    {
        Columns = new Sync<int>(this, 1);
        Rows = new Sync<int>(this, 1);
        FrameCount = new Sync<int>(this, 0);
        FramesPerSecond = new Sync<float>(this, 12f);
        Frame = new Sync<int>(this, 0);
        TopDownRows = new Sync<bool>(this, true);
        Scale = new FieldDrive<float2>(this) { LocalValueOnly = true };
        Offset = new FieldDrive<float2>(this) { LocalValueOnly = true };
    }

    public int Columns_Clamped => System.Math.Max(1, Columns.Value);

    public int Rows_Clamped => System.Math.Max(1, Rows.Value);

    public int Frames
    {
        get
        {
            int declared = FrameCount.Value;
            return declared > 0 ? declared : Columns_Clamped * Rows_Clamped;
        }
    }

    public int CurrentFrame
    {
        get
        {
            int frames = Frames;
            float rate = FramesPerSecond.Value;
            if (rate == 0f)
                return SelectionIndex.Wrap(Frame.Value, frames);

            // wall-clock anchored, the raw frame count is in the tens of billions and overflows int. wrap in long, then narrow
            long raw = (long)System.Math.Floor(UtilityClock.Seconds(World) * rate);
            return (int)(((raw % frames) + frames) % frames);
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // a held sheet (0 fps) skips the update, so re-apply its cell when the grid is edited
        if (FramesPerSecond.Value == 0f)
            Apply(CurrentFrame);
    }

    public override void OnUpdate(float delta)
    {
        if (FramesPerSecond.Value == 0f)
            return;
        Apply(CurrentFrame);
    }

    private void Apply(int frame)
    {
        int columns = Columns_Clamped;
        int rows = Rows_Clamped;
        int column = frame % columns;
        int row = frame / columns;
        if (row >= rows)
            row %= rows;

        var scale = new float2(1f / columns, 1f / rows);
        float v = TopDownRows.Value ? (rows - row - 1) * scale.y : row * scale.y;
        Scale.SetValue(scale);
        Offset.SetValue(new float2(column * scale.x, v));
    }
}
