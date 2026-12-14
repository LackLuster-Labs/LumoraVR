// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(GradientSkybox))]
public sealed class GradientSkyboxHook : ComponentHook<GradientSkybox>
{
    private const string ShaderPath = "res://Shaders/GradientSkybox.gdshader";

    private global::Godot.Environment _environment = null!;
    private Sky _sky = null!;
    private ShaderMaterial _skyMaterial = null!;
    private bool _claimed;

    public static IHook<GradientSkybox> Constructor() => new GradientSkyboxHook();

    public override void Initialize()
    {
        base.Initialize();

        // duplicate the bootstrap environment so the projects fog, tonemap and post settings survive, only sky and
        // ambient are ours
        var bootstrap = SkyEnvironment.Bootstrap(attachedNode);
        _environment = bootstrap?.Duplicate() as global::Godot.Environment ?? new global::Godot.Environment();

        _skyMaterial = new ShaderMaterial();
        if (ResourceLoader.Exists(ShaderPath))
        {
            _skyMaterial.Shader = GD.Load<Shader>(ShaderPath);
        }
        else
        {
            LumoraLogger.Warn($"GradientSkyboxHook: Sky shader not found at {ShaderPath}");
        }

        _sky = new Sky { SkyMaterial = _skyMaterial };

        // Automatic + custom ShaderMaterial falls to real-time radiance, six faces plus mips every bloody frame, 270
        // ms on Pico 4
        // Quality mode only re-renders on uniform change. 64 is plenty, reflections from this sky are killed below -xlinka
        if (OS.HasFeature("android"))
        {
            _sky.ProcessMode = Sky.ProcessModeEnum.Quality;
            _sky.RadianceSize = Sky.RadianceSizeEnum.Size64;
        }
        _environment.BackgroundMode = global::Godot.Environment.BGMode.Sky;
        _environment.Sky = _sky;
        _environment.AmbientLightSource = global::Godot.Environment.AmbientSource.Sky;
        _environment.ReflectedLightSource = global::Godot.Environment.ReflectionSource.Sky;

        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (_environment == null || _skyMaterial == null)
        {
            return;
        }

        SetColor("top_color", Owner.TopColor.Value);
        SetColor("horizon_color", Owner.HorizonColor.Value);
        SetColor("bottom_color", Owner.BottomColor.Value);
        SetColor("sun_color", Owner.SunColor.Value);

        var sunDirection = Owner.SunDirection.Value;
        _skyMaterial.SetShaderParameter("sun_direction", new Vector3(sunDirection.x, sunDirection.y, sunDirection.z));
        _skyMaterial.SetShaderParameter("sun_size", Owner.SunSize.Value);
        _skyMaterial.SetShaderParameter("sun_intensity", Owner.SunIntensity.Value);
        _skyMaterial.SetShaderParameter("sun_glow_power", Owner.SunGlowPower.Value);

        _environment.AmbientLightEnergy = Owner.AmbientEnergy.Value;

        UpdateClaim();
    }

    private void UpdateClaim()
    {
        if (Owner.Enabled)
        {
            _claimed = true;
            SkyEnvironment.Claimed(this, Owner.World, SkyEnvironment.GradientPriority, _environment, attachedNode);
        }
        else if (_claimed)
        {
            _claimed = false;
            SkyEnvironment.Released(this);
        }
    }

    private void SetColor(string uniform, color value)
    {
        _skyMaterial.SetShaderParameter(uniform, new Color(value.r, value.g, value.b, value.a));
    }

    public override void Destroy(bool destroyingWorld)
    {
        SkyEnvironment.Released(this);
        _claimed = false;

        _environment?.Dispose();
        _sky?.Dispose();
        _skyMaterial?.Dispose();

        _environment = null!;
        _sky = null!;
        _skyMaterial = null!;

        SkyEnvironment.ReleaseNodeIfUnused();
        base.Destroy(destroyingWorld);
    }
}
