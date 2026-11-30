// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// never writes the WorldEnvironment node, only SkyEnvironment installs one. inactive = withdraws its claim -xlinka
[ImplementableHook(typeof(Skybox))]
public sealed class SkyboxHook : ComponentHook<Skybox>
{
    private const string CubemapShaderPath = "res://Shaders/Sky_Cubemap.gdshader";
    private const string GradientShaderPath = "res://Shaders/GradientSkybox.gdshader";
    private const string PanoramaShaderPath = "res://Shaders/Sky_Panorama.gdshader";
    private const string AtmosphereShaderPath = "res://Shaders/Sky_Atmosphere.gdshader";

    private global::Godot.Environment _environment = null!;
    private Sky _sky = null!;
    private ShaderMaterial _cubemapMaterial = null!;
    private ShaderMaterial? _gradientMaterial;
    private ShaderMaterial? _panoramaMaterial;
    private ShaderMaterial? _atmosphereMaterial;
    private ShaderMaterial _showing = null!;
    private bool _claimed;
    private bool _shaderMissingLogged;

    public static IHook<Skybox> Constructor() => new SkyboxHook();

    private float RotationRadians => Owner.Rotation.Value * (System.MathF.PI / 180f);

    public override void Initialize()
    {
        base.Initialize();

        // start from the bootstrap environment so the projects fog, tonemapping and post settings survive, only sky
        // and ambient/reflection sources are ours
        var bootstrap = SkyEnvironment.Bootstrap(attachedNode);
        _environment = bootstrap?.Duplicate() as global::Godot.Environment ?? new global::Godot.Environment();

        _cubemapMaterial = CreateSkyMaterial(CubemapShaderPath);
        _showing = _cubemapMaterial;
        _sky = new Sky { SkyMaterial = _cubemapMaterial };

        // Automatic with a ShaderMaterial goes real-time, six faces plus mips every bloody frame, 270 ms GPU on a
        // Pico 4
        // Quality only re-renders on uniform change. 64 is enough for ambient, reflections from this sky get killed below -xlinka
        if (OS.HasFeature("android"))
        {
            _sky.ProcessMode = Sky.ProcessModeEnum.Quality;
            _sky.RadianceSize = Sky.RadianceSizeEnum.Size64;
        }
        _environment.BackgroundMode = global::Godot.Environment.BGMode.Sky;
        _environment.Sky = _sky;

        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (_environment == null || _cubemapMaterial == null)
            return;

        // sky material edits re-run this hook via Material since the materials update notifies its refs
        // a 360 material with no texture yet or anything that isnt a sky material leaves the cubemap showing
        var showing = Owner.SkyMaterial switch
        {
            GradientSkyMaterial gradient => ApplyGradient(gradient),
            AtmosphereSkyMaterial atmosphere => ApplyAtmosphere(atmosphere),
            Projection360Material picture when picture.Cubemap.Target != null
                => ApplyCubemap(picture.Cubemap.Asset, picture.Exposure.Value, picture.Tint.Value),
            Projection360Material picture when picture.Texture.Target != null => ApplyPanorama(picture),
            _ => ApplyCubemap(Owner.Cubemap.Asset, 1f, colorHDR.White),
        };
        Show(showing);

        // sky ambient reads the sky texture so it follows the cubemap for free. the flat fallback is a separate
        // source in godot, so a switch not a blend
        if (Owner.AmbientFromSky.Value)
        {
            _environment.AmbientLightSource = global::Godot.Environment.AmbientSource.Sky;
        }
        else
        {
            var ambient = Owner.AmbientColor.Value;
            _environment.AmbientLightSource = global::Godot.Environment.AmbientSource.Color;
            _environment.AmbientLightColor = new Color(ambient.r, ambient.g, ambient.b, ambient.a);
        }
        _environment.AmbientLightEnergy = Owner.AmbientEnergy.Value;

        // gradient sky is safe to reflect, its shader leaves the sun disc out of the cubemap pass
        _environment.ReflectedLightSource = Owner.ReflectionsFromSky.Value
            ? global::Godot.Environment.ReflectionSource.Sky
            : global::Godot.Environment.ReflectionSource.Disabled;

        ApplyFog();
        UpdateClaim();
    }

    // by distance is godot's depth fog, a straight ramp from start to end. density is its exponential one,
    // 1 - e^(-density * distance). the sky stays out of it, fog thickens over what stands in the world and never over
    // the sky behind it -xlinka
    private void ApplyFog()
    {
        _environment.FogEnabled = Owner.Fog.Value;
        if (!Owner.Fog.Value)
            return;
        var tint = Owner.FogColor.Value;
        _environment.FogLightColor = new Color(tint.r, tint.g, tint.b, 1f);
        _environment.FogSkyAffect = 0f;
        if (Owner.FogByDistance.Value)
        {
            float start = System.MathF.Max(0f, Owner.FogStart.Value);
            _environment.FogMode = global::Godot.Environment.FogModeEnum.Depth;
            _environment.FogDensity = 1f;
            _environment.FogDepthCurve = 1f;
            _environment.FogDepthBegin = start;
            _environment.FogDepthEnd = System.MathF.Max(start + 0.01f, Owner.FogEnd.Value);
        }
        else
        {
            _environment.FogMode = global::Godot.Environment.FogModeEnum.Exponential;
            _environment.FogDensity = System.MathF.Max(0f, Owner.FogDensity.Value);
        }
    }

    private ShaderMaterial ApplyCubemap(CubemapAsset? asset, float exposure, in colorHDR tint)
    {
        var texture = (asset?.Hook as CubemapAssetHook)?.GodotCubemap;

        _cubemapMaterial.SetShaderParameter("sky_cubemap", texture!);
        _cubemapMaterial.SetShaderParameter("sky_rotation", RotationRadians);
        _cubemapMaterial.SetShaderParameter("sky_exposure", Owner.Exposure.Value * exposure);
        SetColor(_cubemapMaterial, "sky_tint", tint);
        return _cubemapMaterial;
    }

    // colours go over raw, this shader and the materials surface shader both take sRGB and linearise
    private ShaderMaterial ApplyAtmosphere(AtmosphereSkyMaterial sky)
    {
        var material = _atmosphereMaterial ??= CreateSkyMaterial(AtmosphereShaderPath);
        sky.ResolveSun(out var towardSun, out var sunColor, out var intensity);
        material.SetShaderParameter("atmosphere_thickness", sky.AtmosphereThickness.Value);
        SetColor(material, "sky_tint", sky.SkyTint.Value);
        SetColor(material, "ground_color", sky.GroundColor.Value);
        material.SetShaderParameter("exposure", sky.Exposure.Value);
        material.SetShaderParameter("sun_direction", new Vector3(towardSun.x, towardSun.y, towardSun.z));
        SetColor(material, "sun_color", sunColor);
        material.SetShaderParameter("sun_intensity", intensity);
        material.SetShaderParameter("sun_size", sky.SunSize.Value);
        material.SetShaderParameter("sun_disc", (int)sky.SunQuality.Value);
        return material;
    }

    private ShaderMaterial ApplyGradient(GradientSkyMaterial gradient)
    {
        var material = _gradientMaterial ??= CreateSkyMaterial(GradientShaderPath);
        SetColor(material, "top_color", gradient.TopColor.Value);
        SetColor(material, "horizon_color", gradient.HorizonColor.Value);
        SetColor(material, "bottom_color", gradient.BottomColor.Value);
        SetColor(material, "sun_color", gradient.SunColor.Value);

        var sun = gradient.SunDirection.Value;
        material.SetShaderParameter("sun_direction", new Vector3(sun.x, sun.y, sun.z));
        // size 0 puts both smoothstep edges at 1 which is undefined. the materials surface shader floors it the same way
        material.SetShaderParameter("sun_size", System.MathF.Max(gradient.SunSize.Value, 0.001f));
        material.SetShaderParameter("sun_intensity", gradient.SunIntensity.Value);
        material.SetShaderParameter("sun_glow_power", gradient.SunGlowPower.Value);
        return material;
    }

    // placed the way Projection360 places it on a sphere around the viewer. a texture not on the GPU yet draws black,
    // the material keeps updating till it is and each update re-runs this
    private ShaderMaterial ApplyPanorama(Projection360Material picture)
    {
        const float radians = System.MathF.PI / 180f;
        var material = _panoramaMaterial ??= CreateSkyMaterial(PanoramaShaderPath);

        var texture = picture.Texture.Asset?.Hook is IGodotTexture { IsValid: true } hook ? hook.GodotTexture2D : null;
        material.SetShaderParameter("sky_panorama", texture!);
        material.SetShaderParameter("sky_rotation", RotationRadians);
        material.SetShaderParameter("sky_exposure", Owner.Exposure.Value);
        material.SetShaderParameter("picture_exposure", picture.Exposure.Value);
        SetColor(material, "picture_tint", picture.Tint.Value);

        var fov = picture.FieldOfView.Value;
        var angle = picture.AngleOffset.Value;
        material.SetShaderParameter("field_of_view", new Vector4(fov.x, fov.y, angle.x, angle.y) * radians);
        var scale = picture.TextureScale.Value;
        var offset = picture.TextureOffset.Value;
        material.SetShaderParameter("texture_transform", new Vector4(scale.x, scale.y, offset.x, offset.y));
        material.SetShaderParameter("outside_mode", (int)picture.OutsideMode.Value);
        SetColor(material, "outside_color", picture.OutsideColor.Value);
        return material;
    }

    // the replaced sky releases its texture so a removed sky isn't kept on the GPU
    private void Show(ShaderMaterial showing)
    {
        if (!ReferenceEquals(_showing, showing))
        {
            if (ReferenceEquals(_showing, _cubemapMaterial))
                _cubemapMaterial.SetShaderParameter("sky_cubemap", default(Variant));
            else if (_panoramaMaterial != null && ReferenceEquals(_showing, _panoramaMaterial))
                _panoramaMaterial.SetShaderParameter("sky_panorama", default(Variant));
            _showing = showing;
            _sky.SkyMaterial = showing;
        }

        if (_shaderMissingLogged || showing.Shader != null)
            return;
        _shaderMissingLogged = true;
        LumoraLogger.Warn("SkyboxHook: no sky shader loaded; the sky will not render");
    }

    private static ShaderMaterial CreateSkyMaterial(string shaderPath)
    {
        var material = new ShaderMaterial();
        if (ResourceLoader.Exists(shaderPath))
            material.Shader = GD.Load<Shader>(shaderPath);
        else
            LumoraLogger.Warn($"SkyboxHook: sky shader not found at {shaderPath}");
        return material;
    }

    private static void SetColor(ShaderMaterial material, string uniform, in colorHDR value)
    {
        material.SetShaderParameter(uniform, new Color(value.r, value.g, value.b, value.a));
    }

    private void UpdateClaim()
    {
        bool wants = Owner.IsActiveSkybox && Owner.Enabled;
        if (wants)
        {
            _claimed = true;
            SkyEnvironment.Claimed(this, Owner.World, SkyEnvironment.SkyboxPriority, _environment, attachedNode);
        }
        else if (_claimed)
        {
            _claimed = false;
            SkyEnvironment.Released(this);
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        SkyEnvironment.Released(this);
        _claimed = false;

        _environment?.Dispose();
        _sky?.Dispose();
        _cubemapMaterial?.Dispose();
        _gradientMaterial?.Dispose();
        _panoramaMaterial?.Dispose();
        _atmosphereMaterial?.Dispose();
        _environment = null!;
        _sky = null!;
        _cubemapMaterial = null!;
        _gradientMaterial = null;
        _panoramaMaterial = null;
        _atmosphereMaterial = null;
        _showing = null!;

        SkyEnvironment.ReleaseNodeIfUnused();
        base.Destroy(destroyingWorld);
    }
}
