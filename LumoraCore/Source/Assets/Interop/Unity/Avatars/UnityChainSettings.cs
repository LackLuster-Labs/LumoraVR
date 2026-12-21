// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;

namespace Lumora.Core.Assets.Interop.Unity;

// bone chain settings an animation changes, package units turned into the chain's with the import's own sums - xlinka
public static partial class UnityAvatarBuilder
{
    // the chain field a saved setting lands on, null where the chain has none or the setting does nothing there - xlinka
    internal static Sync<float>? ChainSettingField(SpringChain chain, UnityComponentRef part, string attribute)
    {
        var doc = part.Doc;
        if (part.Type == UnityComponentRef.Kind.PhysBone)
        {
            bool squishy = (doc["version"]?.Int() ?? 0) >= 1;
            bool advanced = (doc["integrationType"]?.Int() ?? 0) == 1;
            bool limited = (doc["limitType"]?.Int() ?? 0) is 1 or 2 or 3;
            return attribute switch
            {
                "pull" => chain.Elasticity,
                "spring" => chain.Damping,
                "stiffness" when advanced => chain.Stiffness,
                "immobile" => chain.Inertia,
                "gravity" when squishy => chain.Sag,
                "gravityFalloff" when squishy => chain.SagFalloff,
                "radius" => chain.BoneRadius,
                "maxAngleX" when limited => chain.LimitAngle,
                "maxAngleZ" when limited => chain.LimitAngleSide,
                "maxStretch" => chain.MaxStretch,
                "maxSquish" when squishy => chain.MaxSquish,
                "stretchMotion" when squishy => chain.StretchMotion,
                "grabMovement" => chain.GrabFollow,
                _ => null,
            };
        }
        if (part.Type == UnityComponentRef.Kind.DynamicBone)
            return attribute switch
            {
                "m_Damping" => chain.Damping,
                "m_Elasticity" => chain.Elasticity,
                "m_Stiffness" => chain.Stiffness,
                "m_Inert" => chain.Inertia,
                "m_Radius" => chain.BoneRadius,
                _ => null,
            };
        return null;
    }

    // a setting's package value as the chain field holds it, unit = our local lengths per package length - xlinka
    internal static float ChainSettingValue(string attribute, float value, float unit) => attribute switch
    {
        "pull" => Clamp01(value) * 3600f,
        "spring" => MathF.Max(Decay(Clamp01(value)), 0.01f),
        "stiffness" or "immobile" or "gravityFalloff" or "maxSquish" or "stretchMotion" or "grabMovement" => Clamp01(value),
        "gravity" => System.Math.Clamp(value, -1f, 1f),
        "radius" or "m_Radius" => value / MathF.Max(1e-6f, unit),
        "maxAngleX" or "maxAngleZ" => MathF.Max(value, 0f),
        "maxStretch" => float.IsFinite(value) ? System.Math.Clamp(value, 0f, MaxStretchShare) : (value > 0f ? MaxStretchShare : 0f),
        "m_Damping" => -MathF.Log(1f - System.Math.Clamp(value, 0f, 0.99f)) * 60f,
        "m_Elasticity" => MathF.Max(1f, value * 3600f),
        "m_Stiffness" or "m_Inert" => Clamp01(value),
        _ => value,
    };
}
