// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
[DefaultUpdateOrder(-100)]
public class Jitter2D : Component
{
    public readonly Sync<float2> BaseValue;

    // max wander each way, per part
    public readonly Sync<float2> Magnitude;

    // wanders per second, per part
    public readonly Sync<float2> Speed;

    // offset into the pattern, per part
    public readonly Sync<float2> Phase;

    public readonly HoldingFieldDrive<float2> Target;

    public Jitter2D()
    {
        BaseValue = new Sync<float2>(this, float2.Zero);
        Magnitude = new Sync<float2>(this, float2.One);
        Speed = new Sync<float2>(this, float2.One);
        Phase = new Sync<float2>(this, float2.Zero);
        Target = new HoldingFieldDrive<float2>(this) { LocalValueOnly = true, Holds = () => true };
        Target.SetupValueSetHook(Rebase);
    }

    public float2 Wander
    {
        get
        {
            double now = UtilityClock.Seconds(World);
            var speed = Speed.Value;
            var phase = Phase.Value;
            var magnitude = Magnitude.Value;
            return new float2(
                WanderNoise.At(now * speed.x + phase.x) * magnitude.x,
                WanderNoise.At(now * speed.y + phase.y) * magnitude.y);
        }
    }

    private void Rebase(SyncField<float2> field, float2 value)
    {
        if (BaseValue.CanWrite)
            BaseValue.Value = value;
        Target.SetValue(value);
    }

    public override void OnUpdate(float delta)
    {
        if (Target.IsLinkValid)
            Target.SetValue(BaseValue.Value + Wander);
    }
}
