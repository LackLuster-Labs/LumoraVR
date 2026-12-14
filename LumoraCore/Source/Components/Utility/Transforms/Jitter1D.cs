// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

// session clock, so it's the same on every machine. a write to the driven field becomes the new base and the wander
// carries on from there -xlinka
[ComponentCategory("Utility/Transforms")]
[DefaultUpdateOrder(-100)]
public class Jitter1D : Component
{
    public readonly Sync<float> BaseValue;

    // max wander each way
    public readonly Sync<float> Magnitude;

    // wanders per second
    public readonly Sync<float> Speed;

    // offset into the pattern, for running several out of step
    public readonly Sync<float> Phase;

    public readonly HoldingFieldDrive<float> Target;

    public Jitter1D()
    {
        BaseValue = new Sync<float>(this, 0f);
        Magnitude = new Sync<float>(this, 1f);
        Speed = new Sync<float>(this, 1f);
        Phase = new Sync<float>(this, 0f);
        Target = new HoldingFieldDrive<float>(this) { LocalValueOnly = true, Holds = () => true };
        Target.SetupValueSetHook(Rebase);
    }

    public float Wander => WanderNoise.At(UtilityClock.Seconds(World) * Speed.Value + Phase.Value) * Magnitude.Value;

    private void Rebase(SyncField<float> field, float value)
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
