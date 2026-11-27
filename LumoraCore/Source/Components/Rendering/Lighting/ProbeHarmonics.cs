// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class ProbeHarmonics : Component, ICustomInspectorUI
{
    public readonly SyncRef<ReflectionProbe> Probe;

    // point a CopyValue from here at an AmbientLight
    public readonly Sync<SphericalHarmonicsL2> Harmonics;

    [Range(0.1f, 4f, "0.00")]
    public readonly Sync<float> Band0Scale;

    [Range(0.1f, 4f, "0.00")]
    public readonly Sync<float> Band1Scale;

    [Range(0.1f, 4f, "0.00")]
    public readonly Sync<float> Band2Scale;

    private LocaleText _source = RenderingLocale.HarmonicsNone;
    private float _recheck;

    public ProbeHarmonics()
    {
        Probe = new SyncRef<ReflectionProbe>(this);
        Harmonics = new Sync<SphericalHarmonicsL2>(this, default);
        Band0Scale = new Sync<float>(this, 1f);
        Band1Scale = new Sync<float>(this, 1f);
        Band2Scale = new Sync<float>(this, 1f);
    }

    public override void OnAttach()
    {
        base.OnAttach();
        Probe.Target ??= Slot.GetComponent<ReflectionProbe>();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Refresh();
    }

    // sky image and probe cubemap load with no notification here, so poll. a read is a few dozen multiplies
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _recheck -= delta;
        if (_recheck > 0f)
            return;
        _recheck = 1f;
        Refresh();
    }

    private void Refresh()
    {
        if (World?.IsAuthority != true)
            return;
        if (Read() is not { } radiance)
            return;
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
        {
            float scale = i == 0 ? Band0Scale.Value : i < 4 ? Band1Scale.Value : Band2Scale.Value;
            radiance[i] = radiance[i] * scale;
        }
        if (!radiance.Equals(Harmonics.Value))
            Harmonics.Value = radiance;
    }

    // a probe that films the scene is read from what it filmed, the sky only stands in till that capture is in or
    // when nothing renders here
    private SphericalHarmonicsL2? Read()
    {
        var probe = Probe.Target;
        if (probe != null && probe.UpdateMode.Value == ProbeUpdateMode.FromCubemap && probe.Cubemap.Asset?.Radiance is { } stored)
        {
            _source = RenderingLocale.HarmonicsCubemap;
            return Scaled(stored, probe.Intensity.Value);
        }
        if (probe != null && !probe.SkyOnly.Value)
        {
            probe.AskForCapturedLight();
            if (probe.CapturedRadiance is { } captured)
            {
                _source = "ProbeHarmonics.Source.Capture".AsLocale("the probe's capture");
                return Scaled(captured, probe.Intensity.Value);
            }
        }
        if (Skybox.ActiveIn(World)?.Radiance() is { } sky)
        {
            _source = probe == null ? RenderingLocale.HarmonicsSky
                : probe.SkyOnly.Value ? RenderingLocale.HarmonicsSkyOnly
                : "ProbeHarmonics.Source.SkyUntilCapture".AsLocale("the sky, until the probe's capture comes in");
            return sky;
        }
        _source = "ProbeHarmonics.Source.Nothing".AsLocale("nothing yet: no capture, no stored cubemap and no sky picture loaded");
        return null;
    }

    private static SphericalHarmonicsL2 Scaled(SphericalHarmonicsL2 radiance, float intensity)
    {
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
            radiance[i] = radiance[i] * intensity;
        return radiance;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var average = CubemapHarmonics.Average(Harmonics.Value);
        InspectorStats.AddRow(ui, RenderingLocale.HarmonicsRow, _source);
        InspectorStats.AddRow(ui, RenderingLocale.AverageLight,
            RenderingLocale.Linear(average.x.ToString("0.000"), average.y.ToString("0.000"), average.z.ToString("0.000")));
    }
}
