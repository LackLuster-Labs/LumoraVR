// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

// endless span climbs from Origin, the session second at start, since the clocks zero is billions of seconds back
// an outside write to the driven field moves Offset so the run carries on from the written value -xlinka
[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
public class ValuePanner : Component
{
    // units per second
    public readonly Sync<float> Speed;

    // added before the wrap, for running several out of step
    public readonly Sync<float> StartOffset;

    // span the value wraps over. <= 0 wraps over 1, float.MaxValue means no end and never wraps
    public readonly Sync<float> Repeat;

    public readonly Sync<bool> PingPong;

    // added after the wrap
    public readonly Sync<float> Offset;

    // session second the run counts from
    public readonly Sync<double> Origin;

    public readonly HoldingFieldDrive<float> Target;

    public ValuePanner()
    {
        Speed = new Sync<float>(this, 1f);
        StartOffset = new Sync<float>(this, 0f);
        Repeat = new Sync<float>(this, 1f);
        PingPong = new Sync<bool>(this, false);
        Offset = new Sync<float>(this, 0f);
        Origin = new Sync<double>(this, 0d);
        Target = new HoldingFieldDrive<float>(this) { LocalValueOnly = true, Holds = () => true };
        Target.SetupValueSetHook(Rebase);
    }

    public override void OnAttach()
    {
        base.OnAttach();
        Origin.Value = UtilityClock.Seconds(World);
    }

    public bool Wraps => Repeat.Value < float.MaxValue;

    // after the wrap, before Offset
    public float Wrapped
    {
        get
        {
            double run = (UtilityClock.Seconds(World) - Origin.Value) * Speed.Value + StartOffset.Value;
            if (!Wraps)
                return (float)run;
            // wrap in double before narrowing, the run since the clock's zero is huge
            double span = Repeat.Value > 0f ? Repeat.Value : 1.0;
            bool pingPong = PingPong.Value;
            double period = pingPong ? span * 2.0 : span;
            double wrapped = run % period;
            if (wrapped < 0.0)
                wrapped += period;
            if (pingPong && wrapped > span)
                wrapped = period - wrapped;
            return (float)wrapped;
        }
    }

    public float Value => Wrapped + Offset.Value;

    private void Rebase(SyncField<float> field, float value)
    {
        if (Offset.CanWrite)
            Offset.Value = value - Wrapped;
        Target.SetValue(value);
    }

    public override void OnUpdate(float delta)
    {
        if (Target.IsLinkValid)
            Target.SetValue(Value);
    }
}
