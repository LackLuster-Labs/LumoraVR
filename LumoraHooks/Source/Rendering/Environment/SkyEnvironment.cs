// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

public static class SkyEnvironment
{
    // users post stack in one record so every environment gets the same write. AmbientOcclusion is 0..1 strength, 0 is off
    public struct PostSettings
    {
        public float Bloom;
        public float AmbientOcclusion;
        public bool ScreenSpaceReflections;
        public bool ScreenSpaceIndirectLighting;
        // the viewer turned world grades and effects off
        public bool WorldPostOff;
    }

    // a world's own grade, laid over the viewer's stack on whichever environment draws that world
    public struct WorldGrade
    {
        public global::Godot.Environment.ToneMapper Tonemap;
        public float Exposure;
        public float White;
        public float Brightness;
        public float Contrast;
        public float Saturation;
        // the grade after the curve, null when there is none
        public Texture3D? Lut;

        // the world's glow before the viewer's own Bloom scales it, see WriteBloom
        public float BloomIntensity;
        public float BloomThreshold;
        public float BloomSoftness;
        public float BloomClamp;
        public PostBloomLevels BloomLevels;
        public global::Godot.Environment.GlowBlendModeEnum BloomBlend;
        // the picture the glow is multiplied by, see PostGlowMap, and what that does to its intensity
        public Texture2D? BloomMap;
        public float BloomMapStrength;
        public float BloomGain;

        // times the viewer's own occlusion strength
        public float OcclusionScale;
        public float OcclusionRadius;

        // on the eye or the camera, never World3D. light as the renderer's sensitivity, ISO 100 times 2^EV
        public bool AutoExposure;
        public float ExposureMinSensitivity;
        public float ExposureMaxSensitivity;
        public float ExposureSpeed;
        public float ExposureScale;

        // on the desktop eye and on cameras, never in a headset, see WriteAttributes. metres
        public bool DepthOfField;
        public bool NearBlur;
        public bool FarBlur;
        public float FarBlurStart;
        public float FarBlurRamp;
        public float NearBlurStart;
        public float NearBlurRamp;
        public float BlurAmount;

        // drawn over the eye's view by ScreenEffectQuads, never on cameras
        public float VignetteReach;
        public float VignetteSoftness;
        public float VignetteRoundness;
        public bool VignetteRounded;
        public Vector2 VignetteCenter;
        public Vector3 VignetteColor;
        public Texture2D? VignetteMask;
        // how far the Mask's shade has faded in over the shape, and how much of it shows
        public float VignetteMasked;
        public float VignetteOpacity;
        public float GrainAmount;
        public float GrainSize;
        public bool GrainColored;
        public float Aberration;
    }

    private sealed class GradeClaim
    {
        public object Owner = null!;
        public World World = null!;
        public WorldGrade Grade;
    }

    private static readonly List<GradeClaim> _gradeClaims = new();
    private static global::Godot.Environment? _gradedOn;
    private static WorldGrade? _activeGrade;

    // false while the viewer has world post processing off, effects read it every frame
    public static bool WorldPostAllowed => !CurrentPost.WorldPostOff;

    // bumped whenever the environment the eyes draw with changes, a camera holding its own copy takes a new one
    public static int Version { get; private set; }

    // the environment drawing the focused world, null before the node exists
    public static global::Godot.Environment? EyeEnvironment
        => _node != null && GodotObject.IsInstanceValid(_node) && _node.Environment is { } environment
            && GodotObject.IsInstanceValid(environment) ? environment : null;

    // last ApplyPostSettings write so an environment built later, sky claim or camera, starts from the same stack and
    // not the scene files
    public static PostSettings CurrentPost { get; private set; } = new()
    {
        Bloom = 0.5f,
        AmbientOcclusion = 1f,
    };

    // loses to anything that carries a cubemap
    public const int GradientPriority = 0;

    // the core has already picked one per world
    public const int SkyboxPriority = 100;

    private sealed class Claim
    {
        public object Owner = null!;
        public World World = null!;
        public int Priority;
        public long Sequence;
        public global::Godot.Environment? Environment;
    }

    private static readonly List<Claim> _claims = new();
    private static readonly object _lock = new();

    // a worlds own ambient light, laid over whichever environment wins for that world
    // the environments ambient is stashed while its applied and restored when it goes -xlinka
    private sealed class AmbientClaim
    {
        public object Owner = null!;
        public World World = null!;
        public Color Light;
    }

    private sealed class KeptAmbient
    {
        public global::Godot.Environment.AmbientSource Source;
        public Color Color;
        public float Energy;
        public float SkyContribution;
    }

    private static readonly List<AmbientClaim> _ambientClaims = new();
    private static global::Godot.Environment? _ambientOn;
    private static KeptAmbient? _keptAmbient;

    private static WorldEnvironment _node = null!;
    private static bool _ownsNode;
    private static global::Godot.Environment _bootstrap = null!;
    private static bool _bootstrapCaptured;
    private static FocusManager _focus = null!;
    private static long _sequence;

    // for anything rendering the same sky through its own Environment, like an offscreen camera clearing to skybox
    // null before the node exists or when the winning environment isnt sky-backed
    public static Sky? CurrentSky
    {
        get
        {
            if (_node == null || !GodotObject.IsInstanceValid(_node))
                return null;
            var environment = _node.Environment;
            if (environment == null || !GodotObject.IsInstanceValid(environment))
                return null;
            return environment.Sky;
        }
    }

    public static global::Godot.Environment Bootstrap(Node anyNodeInTree)
    {
        EnsureNode(anyNodeInTree);
        return _bootstrap;
    }

    // sky hooks duplicate the bootstrap and copies dont track it, so write a settings change to each
    // every claim not only the winner, switching worlds must not reveal a stale environment -xlinka
    private static bool _postApplied;

    public static void ApplyPostSettings(in PostSettings settings, Node anyNodeInTree)
    {
        EnsureNode(anyNodeInTree);
        bool worldPostFlipped = CurrentPost.WorldPostOff != settings.WorldPostOff;
        CurrentPost = settings;
        _postApplied = true;

        if (_bootstrap != null && GodotObject.IsInstanceValid(_bootstrap))
            WritePost(_bootstrap, in settings);

        lock (_lock)
        {
            foreach (var claim in _claims)
            {
                if (claim.Environment != null && GodotObject.IsInstanceValid(claim.Environment))
                    WritePost(claim.Environment, in settings);
            }
        }

        if (worldPostFlipped)
            Resolve();
        Version++;
    }

    // cameras and planar views with post on take the viewer's stack and the focused world's grade, a photo looks like
    // the world it was taken in
    public static void WritePost(global::Godot.Environment environment)
    {
        WritePost(environment, CurrentPost);
        if (_activeGrade is { } grade)
            WriteGrade(environment, in grade);
    }

    // a camera's own grade, its world's look where it stands, see WorldLook.GradeAt. null draws plain
    public static void WritePost(global::Godot.Environment environment, WorldGrade? grade)
    {
        WritePost(environment, CurrentPost);
        WriteGradeOrLinear(environment, grade);
    }

    public static void WriteGradeOrLinear(global::Godot.Environment environment, WorldGrade? grade)
    {
        if (grade is { } own)
            WriteGrade(environment, in own);
        else
            WriteLinear(environment);
    }

    private static void WritePost(global::Godot.Environment environment, in PostSettings settings)
    {
        // linear out, no curve and no adjustment pass, both cost every pixel of both eyes and a world sets its own
        // grade
        // a world environment with its own curve goes back to linear here too -xlinka
        WriteLinear(environment, in settings);
        bool screenEffects = GraphicsPolicy.AllowsScreenEffects;

        // SSIL at renderer defaults, 5 m radius and intensity 1, on/off only, godots docs treat it as a switch next
        // to the occlusion
        environment.SsilEnabled = screenEffects && settings.ScreenSpaceIndirectLighting;

        // SSR at renderer defaults, the setting is on/off
        environment.SsrEnabled = screenEffects && settings.ScreenSpaceReflections;

        // a graded world keeps its grade through a settings write
        if (_activeGrade is { } grade && ReferenceEquals(environment, _gradedOn))
            WriteGrade(environment, in grade);
    }

    private static void WriteLinear(global::Godot.Environment environment) => WriteLinear(environment, CurrentPost);

    private static void WriteLinear(global::Godot.Environment environment, in PostSettings settings)
    {
        environment.TonemapMode = global::Godot.Environment.ToneMapper.Linear;
        environment.TonemapExposure = 1f;
        environment.TonemapWhite = 1f;
        environment.AdjustmentEnabled = false;
        environment.AdjustmentColorCorrection = null;
        WriteBloom(environment, in settings, null);
        WriteOcclusion(environment, in settings, null);
    }

    // the viewer's Bloom scales whatever the world asks for and at 0 turns it off everywhere. a world without a
    // BloomEffect glows at the viewer's strength with the plain settings every world had before - xlinka
    private static void WriteBloom(global::Godot.Environment environment, in PostSettings settings, in WorldGrade? grade)
    {
        float intensity = settings.Bloom;
        float threshold = 1f, softness = 2f, clamp = 12f;
        var levels = PostBloomLevels.Plain;
        var blend = global::Godot.Environment.GlowBlendModeEnum.Screen;
        Texture2D? map = null;
        float mapStrength = 0.8f;
        if (grade is { } world)
        {
            intensity = world.BloomIntensity * (settings.Bloom / PostLook.PlainBloomIntensity) * world.BloomGain;
            threshold = world.BloomThreshold;
            softness = world.BloomSoftness;
            clamp = world.BloomClamp;
            levels = world.BloomLevels;
            blend = world.BloomBlend;
            if (world.BloomMap is { } picture)
            {
                map = picture;
                mapStrength = world.BloomMapStrength;
            }
        }

        // zero turns the pass off, glow costs its blur chain whether or not anything feeds it
        // standalone always off, 270 ms GPU a frame at 1504x1504 on a Pico 4 with the bloom chain on, christ -xlinka
        bool on = GraphicsPolicy.AllowsScreenEffects && intensity > 0.001f;
        if (environment.GlowEnabled != on)
            environment.GlowEnabled = on;
        intensity = float.IsFinite(intensity) ? System.Math.Clamp(intensity, 0f, 16f) : 0f;
        if (environment.GlowIntensity != intensity)
            environment.GlowIntensity = intensity;
        // GlowBloom is the share of the WHOLE frame fed into glow, not only what clears the threshold, daft
        // the scenes 0.05 lays a soft copy of every frame over itself, panel text and all
        if (environment.GlowBloom != 0f)
            environment.GlowBloom = 0f;
        // the glow ramps in from threshold to threshold + softness
        if (environment.GlowHdrThreshold != threshold)
            environment.GlowHdrThreshold = threshold;
        if (environment.GlowHdrScale != softness)
            environment.GlowHdrScale = softness;
        if (environment.GlowHdrLuminanceCap != clamp)
            environment.GlowHdrLuminanceCap = clamp;
        for (int i = 0; i < PostBloomLevels.Count; i++)
        {
            if (environment.GetGlowLevel(i) != levels[i])
                environment.SetGlowLevel(i, levels[i]);
        }
        if (environment.GlowBlendMode != blend)
            environment.GlowBlendMode = blend;
        if (!ReferenceEquals(environment.GlowMap, map))
            environment.GlowMap = map;
        if (environment.GlowMapStrength != mapStrength)
            environment.GlowMapStrength = mapStrength;
    }

    // the viewer decides whether there is any occlusion and how strong, a world only scales it and sets its reach
    private static void WriteOcclusion(global::Godot.Environment environment, in PostSettings settings, in WorldGrade? grade)
    {
        float scale = 1f, radius = 1f;
        if (grade is { } world)
        {
            scale = world.OcclusionScale;
            radius = world.OcclusionRadius;
        }

        // occlusion only darkens AMBIENT without LightAffect and a sunlit floor has almost none, default pass is
        // invisible, useless
        // Forward+ only, inert on the mobile renderer -xlinka
        bool ao = GraphicsPolicy.AllowsScreenEffects && settings.AmbientOcclusion > 0.001f && scale > 0.001f;
        if (environment.SsaoEnabled != ao)
            environment.SsaoEnabled = ao;
        if (!ao)
            return;
        float strength = System.Math.Clamp(settings.AmbientOcclusion, 0f, 1f);
        float intensity = System.Math.Clamp(strength * 3f * scale, 0f, 16f);
        if (environment.SsaoRadius != radius)
            environment.SsaoRadius = radius;
        if (environment.SsaoIntensity != intensity)
            environment.SsaoIntensity = intensity;
        if (environment.SsaoPower != 1.5f)
            environment.SsaoPower = 1.5f;
        if (environment.SsaoDetail != 0.5f)
            environment.SsaoDetail = 0.5f;
        if (environment.SsaoHorizon != 0.06f)
            environment.SsaoHorizon = 0.06f;
        if (environment.SsaoSharpness != 0.98f)
            environment.SsaoSharpness = 0.98f;
        if (environment.SsaoLightAffect != strength)
            environment.SsaoLightAffect = strength;
        if (environment.SsaoAOChannelAffect != strength)
            environment.SsaoAOChannelAffect = strength;
    }

    // the adjustment pass costs every pixel of both eyes, so it only runs when it changes something - xlinka
    private static void WriteGrade(global::Godot.Environment environment, in WorldGrade grade)
    {
        environment.TonemapMode = grade.Tonemap;
        environment.TonemapExposure = grade.Exposure;
        environment.TonemapWhite = grade.White;
        // the table rides the same pass, the renderer only reads it with the adjustments on
        bool adjust = grade.Brightness != 1f || grade.Contrast != 1f || grade.Saturation != 1f || grade.Lut != null;
        environment.AdjustmentEnabled = adjust;
        if (adjust)
        {
            environment.AdjustmentBrightness = grade.Brightness;
            environment.AdjustmentContrast = grade.Contrast;
            environment.AdjustmentSaturation = grade.Saturation;
        }
        if (!ReferenceEquals(environment.AdjustmentColorCorrection, grade.Lut))
            environment.AdjustmentColorCorrection = grade.Lut;
        WriteBloom(environment, CurrentPost, grade);
        WriteOcclusion(environment, CurrentPost, grade);
    }

    private static global::Godot.CameraAttributesPractical? _eyeAttributes;
    private static Camera3D? _attributedEye;

    // the focused world's AutoExposure and DepthOfField on the camera the eyes draw from, never World3D, and never over
    // attributes something else put on it, then its screen effects over the view. once a frame from WorldLook's ticker,
    // the eye moves between the desktop and headset cameras without telling anyone
    public static void TendEye()
    {
        var viewer = Helpers.RenderHelper.ViewerCamera?.Invoke();
        if (viewer != null && (!GodotObject.IsInstanceValid(viewer) || !viewer.IsInsideTree()))
            viewer = null;
        // in a headset the eyes focus for themselves, a fixed focus there is uncomfortable
        bool blurs = viewer != null && !OnHeadset(viewer);
        Camera3D? eye = null;
        if (viewer != null && GraphicsPolicy.AllowsScreenEffects
            && (_activeGrade is { AutoExposure: true } || (blurs && _activeGrade is { DepthOfField: true }))
            && (viewer.Attributes == null || ReferenceEquals(viewer.Attributes, _eyeAttributes)))
            eye = viewer;
        if (_attributedEye != null && !ReferenceEquals(_attributedEye, eye))
        {
            if (GodotObject.IsInstanceValid(_attributedEye) && ReferenceEquals(_attributedEye.Attributes, _eyeAttributes))
                _attributedEye.Attributes = null;
            _attributedEye = null;
        }
        if (eye != null)
        {
            WriteAttributes(eye, ref _eyeAttributes, _activeGrade, blurs);
            _attributedEye = eye;
        }
        ScreenEffectQuads.Tend(_activeGrade, viewer);
    }

    private static bool OnHeadset(Camera3D camera) => camera is XRCamera3D && camera.GetViewport() is { UseXR: true };

    // a camera's AutoExposure and, where it may blur, DepthOfField from its grade. a grade with neither takes the
    // attributes off. held is that camera's own
    public static void WriteAttributes(Camera3D lens, ref global::Godot.CameraAttributesPractical? held, WorldGrade? grade,
        bool depthOfField)
    {
        bool screenEffects = GraphicsPolicy.AllowsScreenEffects;
        bool adapts = screenEffects && grade is { AutoExposure: true };
        bool blurs = screenEffects && depthOfField && grade is { DepthOfField: true };
        if (!adapts && !blurs)
        {
            if (held != null && ReferenceEquals(lens.Attributes, held))
                lens.Attributes = null;
            return;
        }
        var own = grade.GetValueOrDefault();
        var attributes = held ??= new global::Godot.CameraAttributesPractical();
        if (lens.Attributes != null && !ReferenceEquals(lens.Attributes, attributes))
            return;
        bool fresh = !ReferenceEquals(lens.Attributes, attributes);

        if (adapts)
        {
            if (attributes.AutoExposureMinSensitivity != own.ExposureMinSensitivity)
                attributes.AutoExposureMinSensitivity = own.ExposureMinSensitivity;
            if (attributes.AutoExposureMaxSensitivity != own.ExposureMaxSensitivity)
                attributes.AutoExposureMaxSensitivity = own.ExposureMaxSensitivity;
            if (attributes.AutoExposureSpeed != own.ExposureSpeed)
                attributes.AutoExposureSpeed = own.ExposureSpeed;
            if (attributes.AutoExposureScale != own.ExposureScale)
                attributes.AutoExposureScale = own.ExposureScale;
            // off and on again so the renderer measures this view afresh, not easing from wherever it was left
            if (fresh && attributes.AutoExposureEnabled)
                attributes.AutoExposureEnabled = false;
            if (!attributes.AutoExposureEnabled)
                attributes.AutoExposureEnabled = true;
        }
        else if (attributes.AutoExposureEnabled)
        {
            attributes.AutoExposureEnabled = false;
        }

        bool far = blurs && own.FarBlur;
        bool near = blurs && own.NearBlur;
        if (attributes.DofBlurFarEnabled != far)
            attributes.DofBlurFarEnabled = far;
        if (attributes.DofBlurNearEnabled != near)
            attributes.DofBlurNearEnabled = near;
        if (blurs)
        {
            // a ramp of 0 or less is the renderer's physical blur, a hard edge is the shortest ramp instead
            float farRamp = System.Math.Max(own.FarBlurRamp, 0.001f);
            float nearRamp = System.Math.Max(own.NearBlurRamp, 0.001f);
            if (attributes.DofBlurFarDistance != own.FarBlurStart)
                attributes.DofBlurFarDistance = own.FarBlurStart;
            if (attributes.DofBlurFarTransition != farRamp)
                attributes.DofBlurFarTransition = farRamp;
            if (attributes.DofBlurNearDistance != own.NearBlurStart)
                attributes.DofBlurNearDistance = own.NearBlurStart;
            if (attributes.DofBlurNearTransition != nearRamp)
                attributes.DofBlurNearTransition = nearRamp;
            if (attributes.DofBlurAmount != own.BlurAmount)
                attributes.DofBlurAmount = own.BlurAmount;
        }

        if (fresh)
            lens.Attributes = attributes;
    }

    public static string DescribeRendering(Node anyNodeInTree)
    {
        var root = anyNodeInTree?.GetTree()?.Root;
        var rendering = root?.World3D?.Environment;
        var installed = _node != null && GodotObject.IsInstanceValid(_node) ? _node.Environment : null;
        if (rendering == null)
            return "rendering env=none";
        string match = installed == null ? "no WorldEnvironment node"
            : ReferenceEquals(rendering, installed) ? "matches WorldEnvironment"
            : "DIFFERS from WorldEnvironment";
        return $"rendering env={rendering.GetRid().Id} ({match}) tonemap={rendering.TonemapMode} "
             + $"ssao={rendering.SsaoEnabled} (intensity {rendering.SsaoIntensity:0.##}, light {rendering.SsaoLightAffect:0.##}) "
             + $"ssil={rendering.SsilEnabled} ssr={rendering.SsrEnabled} glow={rendering.GlowEnabled} adjust={rendering.AdjustmentEnabled} "
             + $"method={RenderingServer.GetCurrentRenderingMethod()}";
    }

    // re-claiming with the same owner replaces its environment
    public static void Claimed(object owner, World world, int priority, global::Godot.Environment environment, Node anyNodeInTree)
    {
        EnsureNode(anyNodeInTree);

        // a claim from a bootstrap duplicate taken before settings ran carries the scene files stack, so stamp the
        // live one on the way in, a few property writes
        if (_postApplied && environment != null && GodotObject.IsInstanceValid(environment))
            WritePost(environment, CurrentPost);

        lock (_lock)
        {
            // the claimer just wrote its environment's ambient itself, so stash that
            if (environment != null && ReferenceEquals(environment, _ambientOn))
            {
                _ambientOn = null;
                _keptAmbient = null;
            }

            var existing = Find(owner);
            if (existing != null)
            {
                existing.World = world;
                existing.Priority = priority;
                existing.Environment = environment;
            }
            else
            {
                _claims.Add(new Claim
                {
                    Owner = owner,
                    World = world,
                    Priority = priority,
                    Environment = environment,
                    Sequence = ++_sequence,
                });
            }
        }

        Resolve();
    }

    // safe to call for an owner that never claimed
    public static void Released(object owner)
    {
        lock (_lock)
        {
            var existing = Find(owner);
            if (existing == null)
                return;
            _claims.Remove(existing);
        }

        Resolve();
    }

    // called after any claim change and on every focus switch
    public static void Resolve()
    {
        if (_node == null || !GodotObject.IsInstanceValid(_node))
            return;

        var focused = _focus?.FocusedWorld;
        Claim? winner = null;

        lock (_lock)
        {
            foreach (var claim in _claims)
            {
                if (claim.Environment == null || !GodotObject.IsInstanceValid(claim.Environment))
                    continue;
                if (focused != null && claim.World != focused)
                    continue;
                if (winner == null || Outranks(claim, winner))
                    winner = claim;
            }
        }

        var target = winner?.Environment ?? _bootstrap;
        if (_node.Environment != target)
            _node.Environment = target;
        ApplyAmbient(target, focused);
        ApplyGrade(target, focused);
        Version++;
    }

    // re-claiming with the same owner replaces its grade
    public static void GradeClaimed(object owner, World world, in WorldGrade grade, Node anyNodeInTree)
    {
        EnsureNode(anyNodeInTree);
        lock (_lock)
        {
            GradeClaim? existing = null;
            foreach (var claim in _gradeClaims)
            {
                if (ReferenceEquals(claim.Owner, owner))
                    existing = claim;
            }
            if (existing == null)
                _gradeClaims.Add(existing = new GradeClaim { Owner = owner });
            existing.World = world;
            existing.Grade = grade;
        }
        Regrade();
    }

    public static void GradeReleased(object owner)
    {
        lock (_lock)
        {
            if (_gradeClaims.RemoveAll(claim => ReferenceEquals(claim.Owner, owner)) == 0)
                return;
        }
        Regrade();
    }

    // a grade moving changes nothing else the eyes draw with, so no full resolve and no Version bump. a zone being
    // walked through regrades every frame and every camera would copy the eye environment again each time - xlinka
    private static void Regrade()
    {
        if (_node == null || !GodotObject.IsInstanceValid(_node))
            return;
        ApplyGrade(_node.Environment, _focus?.FocusedWorld);
    }

    // the focused world's grade on the environment that draws it, the one graded before goes back to plain linear
    private static void ApplyGrade(global::Godot.Environment? target, World? focused)
    {
        WorldGrade? grade = null;
        if (!CurrentPost.WorldPostOff)
        {
            lock (_lock)
            {
                foreach (var claim in _gradeClaims)
                {
                    if (focused == null || claim.World == focused)
                        grade = claim.Grade;
                }
            }
        }

        if (_gradedOn != null && (!ReferenceEquals(_gradedOn, target) || grade == null))
        {
            if (GodotObject.IsInstanceValid(_gradedOn))
                WriteLinear(_gradedOn);
            _gradedOn = null;
        }

        _activeGrade = grade;
        if (grade is not { } active || target == null || !GodotObject.IsInstanceValid(target))
            return;
        WriteGrade(target, in active);
        _gradedOn = target;
    }

    // re-claiming with the same owner replaces its light, linear RGB
    public static void AmbientClaimed(object owner, World world, in Color linearLight, Node anyNodeInTree)
    {
        EnsureNode(anyNodeInTree);
        lock (_lock)
        {
            AmbientClaim? existing = null;
            foreach (var claim in _ambientClaims)
            {
                if (ReferenceEquals(claim.Owner, owner))
                    existing = claim;
            }
            if (existing == null)
                _ambientClaims.Add(existing = new AmbientClaim { Owner = owner });
            existing.World = world;
            existing.Light = linearLight;
        }
        Resolve();
    }

    public static void AmbientReleased(object owner)
    {
        lock (_lock)
        {
            if (_ambientClaims.RemoveAll(claim => ReferenceEquals(claim.Owner, owner)) == 0)
                return;
        }
        Resolve();
    }

    private static void ApplyAmbient(global::Godot.Environment? target, World? focused)
    {
        AmbientClaim? light = null;
        lock (_lock)
        {
            foreach (var claim in _ambientClaims)
            {
                if (focused == null || claim.World == focused)
                    light = claim;
            }
        }

        // restore the ambient laid on another environment first
        if (_ambientOn != null && (!ReferenceEquals(_ambientOn, target) || light == null))
        {
            if (GodotObject.IsInstanceValid(_ambientOn) && _keptAmbient != null)
            {
                _ambientOn.AmbientLightSource = _keptAmbient.Source;
                _ambientOn.AmbientLightColor = _keptAmbient.Color;
                _ambientOn.AmbientLightEnergy = _keptAmbient.Energy;
                _ambientOn.AmbientLightSkyContribution = _keptAmbient.SkyContribution;
            }
            _ambientOn = null;
            _keptAmbient = null;
        }

        if (light == null || target == null || !GodotObject.IsInstanceValid(target))
            return;
        if (_ambientOn == null)
        {
            _keptAmbient = new KeptAmbient
            {
                Source = target.AmbientLightSource,
                Color = target.AmbientLightColor,
                Energy = target.AmbientLightEnergy,
                SkyContribution = target.AmbientLightSkyContribution,
            };
            _ambientOn = target;
        }
        // the colour property is read as sRGB but the light arrives linear, anything above 1 goes in energy
        var linear = light.Light;
        float peak = System.Math.Max(1f, System.Math.Max(linear.R, System.Math.Max(linear.G, linear.B)));
        target.AmbientLightSource = global::Godot.Environment.AmbientSource.Color;
        target.AmbientLightColor = new Color(linear.R / peak, linear.G / peak, linear.B / peak).LinearToSrgb();
        target.AmbientLightEnergy = peak;
    }

    private static bool Outranks(Claim candidate, Claim current)
    {
        if (candidate.Priority != current.Priority)
            return candidate.Priority > current.Priority;
        // equal priority means two hooks of one kind in a world, the core should have resolved that already. newest
        // wins so it settles, no oscillating
        return candidate.Sequence > current.Sequence;
    }

    private static Claim? Find(object owner)
    {
        foreach (var claim in _claims)
        {
            if (ReferenceEquals(claim.Owner, owner))
                return claim;
        }
        return null;
    }

    private static void EnsureNode(Node anyNodeInTree)
    {
        if (_node != null && GodotObject.IsInstanceValid(_node))
        {
            EnsureFocusHook();
            return;
        }

        var tree = anyNodeInTree?.GetTree();
        var root = tree?.Root;
        if (root == null)
            return;

        _node = (root.FindChild("WorldEnvironment", true, false) as WorldEnvironment)!;
        if (_node == null)
        {
            _node = new WorldEnvironment { Name = "WorldEnvironment" };
            root.AddChild(_node);
            _ownsNode = true;
        }

        if (!_bootstrapCaptured)
        {
            _bootstrapCaptured = true;
            _bootstrap = _node.Environment;
        }

        EnsureFocusHook();
    }

    private static void EnsureFocusHook()
    {
        if (_focus != null)
            return;
        _focus = Lumora.Core.Engine.Current?.FocusManager!;
        if (_focus != null)
            _focus.OnFocusedWorldChanged += (_, _) => Resolve();
    }

    // freed here with the claim list, the creating hook cant see whether another hook still uses the node
    public static void ReleaseNodeIfUnused()
    {
        lock (_lock)
        {
            if (_claims.Count > 0)
                return;
        }

        if (!_ownsNode || _node == null || !GodotObject.IsInstanceValid(_node))
            return;

        _node.QueueFree();
        _node = null!;
        _ownsNode = false;
        _bootstrapCaptured = false;
        _bootstrap = null!;
    }
}
