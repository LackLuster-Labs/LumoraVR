// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Effects")]
public sealed class AvatarArrivalMaterial : MaterialProvider
{
    public readonly Sync<colorHDR> CoreColor;
    public readonly Sync<colorHDR> GlowColor;
    public readonly Sync<colorHDR> FailColor;

    // metres between contour lines, climb in metres a second
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BandSpacing;
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> BandSpeed;
    public readonly Sync<float> TimeScale;

    protected override MaterialType MaterialType => MaterialType.AvatarArrival;

    public override bool UseLoadingPlaceholder => false;

    public AvatarArrivalMaterial()
    {
        var accent = DashTheme.Accent;
        var fail = DashTheme.Warning;
        CoreColor = new Sync<colorHDR>(this, new colorHDR(accent.r * 0.12f, accent.g * 0.12f, accent.b * 0.2f, 1f));
        GlowColor = new Sync<colorHDR>(this, new colorHDR(accent.r, accent.g, accent.b, 1f));
        FailColor = new Sync<colorHDR>(this, new colorHDR(fail.r, fail.g, fail.b, 1f));
        BandSpacing = new Sync<float>(this, 0.06f);
        BandSpeed = new Sync<float>(this, 0.035f);
        TimeScale = new Sync<float>(this, 1f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetColor("CoreColor", CoreColor.Value);
        asset.SetColor("GlowColor", GlowColor.Value);
        asset.SetColor("FailColor", FailColor.Value);
        asset.SetFloat("BandSpacing", BandSpacing.Value);
        asset.SetFloat("BandSpeed", BandSpeed.Value);
        asset.SetFloat("TimeScale", TimeScale.Value);
    }

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = GlowColor.Value;
        return true;
    }
}
