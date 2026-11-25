// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Materials")]
[DefaultUpdateOrder(-100)]
public class UVPanner : Component
{
    // UV units per second, per axis
    public readonly Sync<float2> Speed;

    // added before the wrap, for running several panners out of step
    public readonly Sync<float2> StartOffset;

    // span the offset wraps over, 1 = a full tile
    public readonly Sync<float2> Repeat;

    public readonly Sync<bool> PingPong;

    // an outside write to the field moves StartOffset so the scroll carries on from there
    public readonly HoldingFieldDrive<float2> Offset;

    public UVPanner()
    {
        Speed = new Sync<float2>(this, new float2(0.1f, 0f));
        StartOffset = new Sync<float2>(this, float2.Zero);
        Repeat = new Sync<float2>(this, float2.One);
        PingPong = new Sync<bool>(this, false);
        Offset = new HoldingFieldDrive<float2>(this) { LocalValueOnly = true, Holds = () => true };
        Offset.SetupValueSetHook(Rebase);
    }

    private void Rebase(SyncField<float2> field, float2 value)
    {
        if (StartOffset.CanWrite)
            StartOffset.Value = StartOffset.Value + (value - Position);
        Offset.SetValue(value);
    }

    public float2 Position
    {
        get
        {
            double now = UtilityClock.Seconds(World);
            var speed = Speed.Value;
            var start = StartOffset.Value;
            var repeat = Repeat.Value;
            bool pingPong = PingPong.Value;
            return new float2(
                Advance(now, speed.x, start.x, repeat.x, pingPong),
                Advance(now, speed.y, start.y, repeat.y, pingPong));
        }
    }

    public override void OnUpdate(float delta)
    {
        if (!Offset.IsLinkValid)
            return;
        Offset.SetValue(Position);
    }

    // wall-clock anchored, raw scroll is in the tens of billions so float resolution cant separate frames, wrap in
    // double
    // span <= 0 or endless, the package stores the largest float ffs, wraps over a full tile -xlinka
    private static float Advance(double seconds, float speed, float start, float repeat, bool pingPong)
    {
        double span = repeat > 0f && repeat < float.MaxValue ? repeat : 1.0;
        double period = pingPong ? span * 2.0 : span;
        double wrapped = (seconds * speed + start) % period;
        if (wrapped < 0.0)
            wrapped += period;
        if (pingPong && wrapped > span)
            wrapped = period - wrapped;
        return (float)wrapped;
    }
}
