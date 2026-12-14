// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

// ColorRangeMap for high range fields, emissive and anything else past 1 comes out as is, nothing clamped
[ComponentCategory("Utility/Mapping")]
[DefaultUpdateOrder(-50)]
public class ColorHdrRangeMap : RangeMapBase
{
    public readonly Sync<colorHDR> TargetMin;

    public readonly Sync<colorHDR> TargetMax;

    public readonly HoldingFieldDrive<colorHDR> Target;

    // a write to the output gets mapped back into the source
    public readonly Sync<bool> ReverseMapping;

    public ColorHdrRangeMap()
    {
        TargetMin = new Sync<colorHDR>(this, colorHDR.Black);
        TargetMax = new Sync<colorHDR>(this, colorHDR.White);
        Target = new HoldingFieldDrive<colorHDR>(this) { LocalValueOnly = true };
        ReverseMapping = new Sync<bool>(this, false);
        Target.Holds = () => ReverseMapping.Value && Source.Target != null;
        Target.SetupValueSetHook((_, value) => WriteSource(UnitAlong(Four(TargetMin.Value), Four(TargetMax.Value), Four(value))));
    }

    private static float4 Four(in colorHDR c) => new(c.r, c.g, c.b, c.a);

    public override void OnUpdate(float delta)
    {
        if (!Target.IsLinkValid)
            return;
        Target.SetValue(colorHDR.Lerp(TargetMin.Value, TargetMax.Value, Progress));
    }
}
