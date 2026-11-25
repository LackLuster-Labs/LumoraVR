// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// read off the ground a body last stood on. TractionForce and SlidingForce load but do sod all, traction is instant
// and sliding steers at a set pull -xlinka
[ComponentCategory("Users/Locomotion/Modifiers")]
public abstract class CharacterControllerModifier : Component
{
    public enum Mode
    {
        Override,
        Add,
        Multiply
    }

    public readonly Sync<CharacterControllerParameter> Parameter;
    public readonly Sync<Mode> ModificationMode;

    protected CharacterControllerModifier()
    {
        Parameter = new Sync<CharacterControllerParameter>(this, CharacterControllerParameter.TractionSpeed);
        ModificationMode = new Sync<Mode>(this, Mode.Multiply);
    }

    public void ComputeParameter(ref float value, in float3 contactPosition, in float3 contactNormal)
    {
        float baseValue = ComputeBaseParameter(in contactPosition, in contactNormal);
        switch (ModificationMode.Value)
        {
            case Mode.Override:
                value = baseValue;
                break;
            case Mode.Add:
                value += baseValue;
                break;
            case Mode.Multiply:
                value *= baseValue;
                break;
        }
        if (!float.IsFinite(value))
            value = 0f;
    }

    protected abstract float ComputeBaseParameter(in float3 contactPosition, in float3 contactNormal);
}
