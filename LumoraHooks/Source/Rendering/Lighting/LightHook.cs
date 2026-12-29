// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// Light -> godot Light3D. every light type is its own godot subclass, cheers, so the node gets rebuilt via
// ReplacePlatformNode when Owner.Type changes -xlinka
[ImplementableHook(typeof(Light))]
public class LightHook : NodeBackedComponentHook<Light, Light3D>
{
    private static bool Standalone => GraphicsPolicy.UsesMobileShadows;

    public static IHook<Light> Constructor() => new LightHook();

    public Light3D GodotLight => PlatformNode;

    protected override Light3D CreatePlatformNode() => BuildLight(Owner.Type.Value);

    protected override bool NamesItsNode => true;

    protected override void OnAfterAttach()
    {
        base.OnAfterAttach();
        Listen(this);
        Owner.LocalShadow = ShadowHere;
    }

    public override void Destroy(bool destroyingWorld)
    {
        StopFading();
        Unlisten(this);
        if (Owner != null)
            Owner.LocalShadow = null;
        ShadowBudget.Remove(_budget);
        Suns.Remove(this);
        _isSun = false;
        base.Destroy(destroyingWorld);
    }

    // SUNS FOLLOW THE VIEWER
    // the cascades are planned off the viewers size and whether its a headset, neither dirties a light so the suns
    // get looked at a few times a second and re-planned when either moved -xlinka
    private const int ViewerFrames = 15;
    private const float ViewScaleTolerance = 0.03f;
    private static readonly System.Collections.Generic.List<LightHook> Suns = new();
    private static bool _watchingSuns;
    private static int _sunsIn;
    private bool _isSun;
    private float _plannedScale = float.NaN;
    private bool _plannedHeadset;

    private static void WatchSuns()
    {
        if (_watchingSuns || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _watchingSuns = true;
        tree.ProcessFrame += LookAtViewer;
    }

    private static void LookAtViewer()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("LightHook.LookAtViewer");
        if (Suns.Count == 0 || --_sunsIn > 0)
            return;
        _sunsIn = ViewerFrames;
        bool headset = ViewerOnHeadset();
        for (int i = Suns.Count - 1; i >= 0; i--)
        {
            if (i >= Suns.Count)
                continue;
            var sun = Suns[i];
            var owner = sun.Owner;
            if (owner == null || owner.IsDestroyed)
                continue;
            float scale = SunShadowPlanner.ViewScale(ViewerScale(owner));
            float was = sun._plannedScale;
            if (headset != sun._plannedHeadset || !(MathF.Abs(scale - was) <= ViewScaleTolerance * was))
                owner.MarkChangeDirty();
        }
    }

    private static bool ViewerOnHeadset() => Helpers.RenderHelper.ViewerCamera?.Invoke() is XRCamera3D xr
        && GodotObject.IsInstanceValid(xr) && xr.IsInsideTree();

    // the local users size in this lights world, what the eyes and their near plane are scaled by
    private static float ViewerScale(Light owner)
    {
        var root = owner.World?.LocalUser?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null)
            return 1f;
        float scale = root.Slot.GlobalScale.x;
        return scale > 0f && float.IsFinite(scale) ? scale : 1f;
    }

    // share one settings listener to avoid quadratic teardown and repeated event-list copies - xlinka
    // only shadow distance and the hard preset dirty light settings - xlinka
    private static readonly object ListenersLock = new();
    private static readonly System.Collections.Generic.HashSet<LightHook> Listeners = new();
    private static bool _listening;
    private static bool _heardHard;
    private static float _heardDistance;

    private static int Preset => Helpers.ShadowFilter.Drawn >= 0 ? Helpers.ShadowFilter.Drawn : EngineSettings.ShadowQuality;

    private static void Listen(LightHook hook)
    {
        lock (ListenersLock)
        {
            if (!_listening)
            {
                _listening = true;
                _heardHard = Preset == 0;
                _heardDistance = EngineSettings.ShadowDistanceScale;
                EngineSettings.Changed += OnQualityChanged;
                Helpers.ShadowFilter.Changed += OnQualityChanged;
            }
            Listeners.Add(hook);
        }
    }

    private static void Unlisten(LightHook hook)
    {
        lock (ListenersLock)
            Listeners.Remove(hook);
    }

    // the preset picks the point light shadow mode and sun split blending, the distance only reaches suns
    private static void OnQualityChanged()
    {
        lock (ListenersLock)
        {
            bool hard = Preset == 0;
            float distance = EngineSettings.ShadowDistanceScale;
            bool hardMoved = hard != _heardHard;
            bool distanceMoved = !distance.Equals(_heardDistance);
            _heardHard = hard;
            _heardDistance = distance;
            if (!hardMoved && !distanceMoved)
                return;
            foreach (var hook in Listeners)
            {
                if (hardMoved || hook._isSun)
                    hook.OnSettingsChanged();
            }
        }
    }

    // quality settings are global, re-dirty the owner so SyncProperties runs on main instead of poking the node from
    // whatever thread wrote the setting
    private void OnSettingsChanged()
    {
        var owner = Owner;
        var world = owner?.World;
        if (owner == null || world == null || owner.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!owner.IsDestroyed)
                owner.MarkChangeDirty();
        });
    }

    // RANGE HAS TO MEAN RANGE
    // Godot falloff is window(d / range) * pow(d, -attenuation), attenuation 0 leaves only the window -xlinka
    private const float NormalizedFalloff = 0f;

    // WHAT THIS HOOK LAST WROTE
    // same-value writes arent free cheers godot, shadow range angle bias re-render the shadow map, a projector
    // re-pairs
    // record starts over when the node is rebuilt -xlinka
    private Light3D? _appliedNode;
    private LightNodeWrites.Counter _writes = null!;
    private Color _appliedColor;
    private float _appliedEnergy, _appliedRange, _appliedAttenuation, _appliedSpotAngle, _appliedMaxDistance;
    private float _appliedBias, _appliedNormalBias, _appliedBlur, _appliedOpacity;
    private float _appliedFadeBegin, _appliedFadeLength, _appliedFadeShadow;
    private float _appliedSplit1, _appliedSplit2, _appliedSplit3, _appliedSunFade;
    private int _appliedFadeEnabled, _appliedVisible, _appliedShadow, _appliedSplits, _appliedOmniMode, _appliedBlend;
    private bool _appliedSunBand;
    private int _appliedBakeMode = -1;
    private Texture2D? _appliedProjector;
    private Vector2 _appliedFrame;
    private bool _appliedRound;
    private Quaternion _appliedTurn;

    // this light's slot in the point and spot shadow budget
    private readonly ShadowBudget.Entry _budget = new();

    private (LightShadowState, int) ShadowHere()
    {
        var owner = Owner;
        if (owner == null || owner.IsDestroyed)
            return (LightShadowState.Unknown, 0);
        if (!owner.Enabled.Value || owner.Slot is not { IsActive: true })
            return (LightShadowState.Hidden, 0);
        bool wants = owner.Shadows.Value != ShadowType.None && owner.ShadowStrength.Value > 0.001f;
        if (!wants)
            return (LightShadowState.Off, 0);
        if (owner.Type.Value == LightType.Directional)
            return (LightShadowState.Sun, 0);
        if (Standalone)
            return (LightShadowState.Standalone, 0);
        return (_budget.Granted ? LightShadowState.Drawn : LightShadowState.Dropped, ShadowBudget.Budget);
    }

    // fresh nodes already have the renderer defaults so only write what differs - xlinka
    // leave size and angular distance at zero, PCSS with MSAA and no temporal accumulation turns into bloody dots - xlinka
    private void ForgetApplied(Light3D light)
    {
        _appliedNode = light;
        _writes = LightNodeWrites.For(light);
        _appliedColor = new Color(1f, 1f, 1f, 1f);
        _appliedEnergy = 1f;
        _appliedRange = 5f;
        _appliedAttenuation = 1f;
        _appliedSpotAngle = 45f;
        _appliedMaxDistance = float.NaN;
        _appliedBias = _appliedNormalBias = _appliedBlur = _appliedOpacity = float.NaN;
        _appliedFadeBegin = _appliedFadeLength = _appliedFadeShadow = float.NaN;
        _appliedSplit1 = _appliedSplit2 = _appliedSplit3 = _appliedSunFade = float.NaN;
        _appliedFadeEnabled = 0;
        _appliedVisible = 1;
        _appliedOmniMode = (int)OmniLight3D.ShadowMode.Cube;
        _appliedShadow = _appliedSplits = _appliedBlend = -1;
        _appliedBakeMode = -1;
        _appliedSunBand = false;
        _appliedProjector = null;
        _appliedFrame = Vector2.One;
        _appliedRound = true;
        _appliedTurn = Quaternion.Identity;
    }

    private static bool Changed(ref float last, float value)
    {
        if (last.Equals(value))
            return false;
        last = value;
        return true;
    }

    private static bool Changed(ref int last, int value)
    {
        if (last == value)
            return false;
        last = value;
        return true;
    }

    protected override void SyncProperties()
    {
        // a guest decodes every field as changed, the same type too, and rebuilding on that built every light it got
        // twice. only a different type needs a different node -xlinka
        if (Owner.Type.GetWasChangedAndClear() && !BuiltAs(PlatformNode, Owner.Type.Value))
            ReplacePlatformNode(BuildLight(Owner.Type.Value));

        var light = PlatformNode;
        if (light == null) return;
        bool fresh = !ReferenceEquals(_appliedNode, light);
        if (fresh)
        {
            StopFading();
            ForgetApplied(light);
        }
        _writes.Bump();

        // zero turn = a light saved before the offset existed, straight along the slot
        var q = Owner.RotationOffset.Value;
        var turn = q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f ? Quaternion.Identity : new Quaternion(q.x, q.y, q.z, q.w).Normalized();
        if (_appliedTurn != turn)
        {
            _appliedTurn = turn;
            light.Quaternion = turn;
        }

        var c = Owner.LightColor.Value;
        var color = new Color(c.r, c.g, c.b, c.a);
        // godot fades as window(d / range) * d^-decay. with decay 1 and energy scaled by 0.08 * range it stays within
        // a few percent of 1 / (1 + 25 x^2) from a tenth of the range out, x = d / range, only brighter right beside
        // the lamp -xlinka
        bool inverse = Owner.Falloff.Value == LightFalloff.Inverse && light is not DirectionalLight3D;
        float energy = inverse
            ? Owner.Intensity.Value * 0.08f * System.Math.Max(Owner.Range.Value, 0f)
            : Owner.Intensity.Value;
        SetLighting(light, color, energy, Owner.Enabled.Value, fresh);
        float falloff = inverse ? 1f : NormalizedFalloff;

        bool sun = light is DirectionalLight3D;
        if (sun != _isSun)
        {
            _isSun = sun;
            if (sun)
                Suns.Add(this);
            else
                Suns.Remove(this);
            WatchSuns();
        }

        if (light is DirectionalLight3D directional)
        {
            // standalone gets one cascade over a short range whatever the world authored
            // four splits = four scene passes at 2048 each, the Pico 4 spent most of its 100 shadow draws there for
            // six visible ones, fucking hell -xlinka
            _plannedScale = SunShadowPlanner.ViewScale(ViewerScale(Owner));
            _plannedHeadset = ViewerOnHeadset();
            int preset = Preset;
            var plan = SunShadowPlanner.Plan(Owner.ShadowMaxDistance.Value, Owner.ShadowSplits.Value,
                EngineSettings.ShadowDistanceScale, _plannedScale, _plannedHeadset, Standalone, preset == 0);
            var splits = plan.Cascades switch
            {
                1 => DirectionalLight3D.ShadowMode.Orthogonal,
                2 => DirectionalLight3D.ShadowMode.Parallel2Splits,
                _ => DirectionalLight3D.ShadowMode.Parallel4Splits
            };

            if (Changed(ref _appliedMaxDistance, plan.MaxDistance))
                directional.DirectionalShadowMaxDistance = plan.MaxDistance;
            if (Changed(ref _appliedSplits, (int)splits))
                directional.DirectionalShadowMode = splits;
            if (Changed(ref _appliedSplit1, plan.Split1))
                directional.DirectionalShadowSplit1 = plan.Split1;
            if (Changed(ref _appliedSplit2, plan.Split2))
                directional.DirectionalShadowSplit2 = plan.Split2;
            if (Changed(ref _appliedSplit3, plan.Split3))
                directional.DirectionalShadowSplit3 = plan.Split3;
            if (Changed(ref _appliedSunFade, plan.FadeStart))
                directional.DirectionalShadowFadeStart = plan.FadeStart;
            if (Changed(ref _appliedBlend, plan.BlendSplits ? 1 : 0))
                directional.DirectionalShadowBlendSplits = plan.BlendSplits;
        }
        else if (light is OmniLight3D omni)
        {
            if (Changed(ref _appliedRange, Owner.Range.Value))
                omni.OmniRange = Owner.Range.Value;
            if (Changed(ref _appliedAttenuation, falloff))
                omni.OmniAttenuation = falloff;

            // The cheapest preset uses two shadow hemispheres instead of six cube faces, trading fewer passes for distortion on large nearby flat casters. Other presets keep cube shadows. - xlinka
            // Use the preset currently drawn by ShadowFilter, which waits for the shadow pool to settle. - xlinka
            int preset = Preset;
            var omniMode = preset == 0
                ? OmniLight3D.ShadowMode.DualParaboloid
                : OmniLight3D.ShadowMode.Cube;
            if (Changed(ref _appliedOmniMode, (int)omniMode))
                omni.OmniShadowMode = omniMode;
        }
        else if (light is SpotLight3D spot)
        {
            if (Changed(ref _appliedRange, Owner.Range.Value))
                spot.SpotRange = Owner.Range.Value;
            if (Changed(ref _appliedAttenuation, falloff))
                spot.SpotAttenuation = falloff;

            // HALF OF IT. Godots spot_angle is from the cones axis, max 90, SpotAngle is the FULL cone, max 179 ffs -xlinka
            float angle = System.Math.Clamp(Owner.SpotAngle.Value * 0.5f, 0.01f, 90f);
            if (Changed(ref _appliedSpotAngle, angle))
                spot.SpotAngle = angle;
        }

        ApplyFades(light);
        ApplyCookie(light);
        if (light is SpotLight3D)
            ApplyFrame(light);

        float shadowOpacity = System.Math.Clamp(Owner.ShadowStrength.Value, 0f, 1f);
        bool wantsShadow = Owner.Shadows.Value != ShadowType.None && shadowOpacity > 0.001f;
        var bakedLight = BakedLight.For(Owner);
        bool hasBake = bakedLight is { IsDestroyed: false, HasBake: true }
            && (bakedLight.Light.Target == null || bakedLight.Light.Target == Owner);
        var bakeMode = hasBake ? bakedLight!.Mode.Value switch
        {
            BakedLightMode.Static => Light3D.BakeMode.Static,
            BakedLightMode.Indirect => Light3D.BakeMode.Dynamic,
            _ => Light3D.BakeMode.Disabled,
        } : Light3D.BakeMode.Disabled;
        if (Changed(ref _appliedBakeMode, (int)bakeMode)) light.LightBakeMode = bakeMode;
        if (hasBake && bakedLight!.AllMapsReady && bakedLight.Mode.Value == BakedLightMode.Static && !bakedLight.DynamicShadows.Value)
            wantsShadow = false;

        // positional shadows on standalone = six cubemap faces per omni, each a full scene pass, fuck that
        // the one directional light keeps its single cascade, everything else goes unshadowed -xlinka
        if (Standalone && light is not DirectionalLight3D)
            wantsShadow = false;

        if (light is DirectionalLight3D)
        {
            ShadowBudget.Remove(_budget);
            if (Changed(ref _appliedShadow, wantsShadow ? 1 : 0))
                light.ShadowEnabled = wantsShadow;
            if (Changed(ref _appliedOpacity, shadowOpacity))
                light.ShadowOpacity = shadowOpacity;
            // a moving objects shadow stand-in comes in two bands via MovingShadowCasters, the sun takes one or it
            // draws that shadow twice
            if (!_appliedSunBand)
            {
                _appliedSunBand = true;
                light.ShadowCasterMask = ~(uint)Helpers.RenderHelper.SHADOW_BAND_1;
            }
        }
        else
        {
            // point and spot shadows go through the budget, which writes them
            float brightness = Owner.Intensity.Value * System.Math.Max(c.r, System.Math.Max(c.g, c.b));
            ShadowBudget.Update(_budget, light, wantsShadow, Owner.Enabled.Value, shadowOpacity,
                Owner.Range.Value, brightness);
        }

        if (Changed(ref _appliedBlur, Owner.Shadows.Value == ShadowType.Soft ? 1f : 0f))
            light.ShadowBlur = _appliedBlur;
        if (Changed(ref _appliedBias, Owner.ShadowBias.Value))
            light.ShadowBias = Owner.ShadowBias.Value;
        if (Changed(ref _appliedNormalBias, Owner.ShadowNormalBias.Value))
            light.ShadowNormalBias = Owner.ShadowNormalBias.Value;
    }

    // Only animated lights need per-frame work. Keep authored values untouched, including on a host.
    private static readonly System.Collections.Generic.List<LightHook> Fading = new();
    private int _fadeIndex = -1;
    private Color _targetColor;
    private float _targetEnergy;
    private bool _targetVisible;

    private void SetLighting(Light3D light, Color color, float energy, bool visible, bool fresh)
    {
        _targetColor = color;
        _targetEnergy = energy;
        _targetVisible = visible;
        if (!EngineSettings.ReduceFlashing)
        {
            StopFading();
            WriteLighting(light, color, energy, visible);
            return;
        }

        // Start new and re-enabled lights dark, even if the inactive node retained full energy.
        if (fresh || _appliedVisible == 0)
            WriteLighting(light, color, 0f, visible);
        if (_fadeIndex >= 0 || (_appliedColor == color && _appliedEnergy == energy && _appliedVisible == (visible ? 1 : 0)))
            return;
        _fadeIndex = Fading.Count;
        Fading.Add(this);
    }

    private void WriteLighting(Light3D light, Color color, float energy, bool visible)
    {
        if (_appliedColor != color)
        {
            _appliedColor = color;
            light.LightColor = color;
        }
        if (Changed(ref _appliedEnergy, energy))
            light.LightEnergy = energy;
        if (Changed(ref _appliedVisible, visible ? 1 : 0))
            light.Visible = visible;
    }

    private void StopFading()
    {
        if (_fadeIndex < 0) return;
        var last = Fading[^1];
        Fading[_fadeIndex] = last;
        last._fadeIndex = _fadeIndex;
        Fading.RemoveAt(Fading.Count - 1);
        _fadeIndex = -1;
    }

    public static void AdvanceLightFades(double delta)
    {
        if (Fading.Count == 0) return;
        // Limit the step after stalls so a single slow frame cannot skip a transition.
        float dt = (float)System.Math.Clamp(delta, 0.0, 0.05);
        float blend = 1f - MathF.Exp(-dt / 0.18f);
        float rise = MathF.Exp(dt * 8f) - 1f;
        for (int i = Fading.Count - 1; i >= 0; --i)
        {
            var hook = Fading[i];
            if (!GodotObject.IsInstanceValid(hook._appliedNode) || hook.AdvanceFade(blend, rise))
                hook.StopFading();
        }
    }

    private bool AdvanceFade(float blend, float rise)
    {
        if (EngineSettings.ReduceFlashing)
        {
            float goal = _targetVisible ? _targetEnergy : 0f;
            float change = (goal - _appliedEnergy) * blend;
            // A single frame at extreme HDR intensity should not punch through the low-pass filter.
            float limit = (MathF.Abs(_appliedEnergy) + 0.25f) * rise;
            float energy = _appliedEnergy + System.Math.Clamp(change, -limit, limit);
            var color = _appliedColor.Lerp(_targetColor, blend);
            if (MathF.Abs(goal - energy) > 0.001f * MathF.Max(1f, MathF.Abs(goal))
                || !color.IsEqualApprox(_targetColor))
            {
                WriteLighting(_appliedNode!, color, energy, true);
                return false;
            }
        }
        WriteLighting(_appliedNode!, _targetColor, _targetEnergy, _targetVisible);
        return true;
    }

    // zero fade length is off but godot needs light fading on just to fade the shadow, so shove the light fade start out of reach - xlinka
    // check our configured length not the nodes default or this shit turns itself on - xlinka
    private const float NeverFades = 1e9f;

    private void ApplyFades(Light3D light)
    {
        float length = light is DirectionalLight3D ? 0f : System.Math.Max(0f, Owner.DistanceFadeLength.Value);
        float begin = System.Math.Max(0f, Owner.DistanceFadeBegin.Value);
        float shadow = System.Math.Max(0f, Owner.ShadowFadeDistance.Value);
        bool enabled = length > 0f || shadow > 0f;
        if (shadow > 0f && length <= 0f)
        {
            begin = NeverFades;
            length = shadow;
        }

        if (Changed(ref _appliedFadeEnabled, enabled ? 1 : 0))
            light.DistanceFadeEnabled = enabled;
        if (!enabled)
            return;
        if (Changed(ref _appliedFadeBegin, begin))
            light.DistanceFadeBegin = begin;
        if (Changed(ref _appliedFadeLength, length))
            light.DistanceFadeLength = length;
        if (shadow > 0f && Changed(ref _appliedFadeShadow, shadow))
            light.DistanceFadeShadow = shadow;
    }

    private bool _warnedDirectionalCookie;

    private void ApplyCookie(Light3D light)
    {
        Texture2D? projector = null;
        if (Owner.Cookie.Target?.Asset?.Hook is IGodotTexture textureHook && textureHook.IsValid)
            projector = textureHook.GodotTexture2D;

        if (light is DirectionalLight3D)
        {
            if (projector != null && !_warnedDirectionalCookie)
            {
                _warnedDirectionalCookie = true;
                LumoraLogger.Warn(
                    $"Light '{Owner.Slot.SlotName.Value}': cookies are point/spot only, the renderer has no " +
                    "directional projector. Ignoring it.");
            }
            if (_appliedProjector != null)
            {
                _appliedProjector = null;
                light.LightProjector = null;
            }
            return;
        }

        if (!ReferenceEquals(_appliedProjector, projector))
        {
            _appliedProjector = projector;
            light.LightProjector = projector;
        }
    }

    private static readonly StringName FrameSize = "light_projector_size";
    private static readonly StringName FrameRound = "light_projector_round_edge";
    private static readonly StringName FrameCheck = "set_projector_round_edge";
    private static int _engineFrames = -1;

    // the picture sits inside the square round the cone, long side edge to edge, so its corners are still in the shadow
    // map and nothing costs more than the round light did -xlinka
    private void ApplyFrame(Light3D light)
    {
        bool round = Owner.CookieShape.Value == LightCookieShape.Round;
        var shape = Owner.CookieFrame;
        var frame = round && _appliedProjector == null ? Vector2.One : new Vector2(shape.x, shape.y);
        if (frame == _appliedFrame && round == _appliedRound)
            return;
        if (_engineFrames < 0)
        {
            _engineFrames = light.HasMethod(FrameCheck) ? 1 : 0;
            if (_engineFrames == 0)
                LumoraLogger.Warn("This engine build has no projector frames, spot light cookies stay round and square.");
        }
        if (_engineFrames == 1)
        {
            // on the node, captures read a lights stored properties off it
            if (frame != _appliedFrame)
                light.Set(FrameSize, frame);
            if (round != _appliedRound)
                light.Set(FrameRound, round);
        }
        _appliedFrame = frame;
        _appliedRound = round;
    }

    // cameras filming the hidden band need the worlds lights or avatars come out sky-lit, darker and horizon colour
    // those lights touch nothing else on that band, whatever lives there draws unshaded -xlinka
    private const uint LightLayers = (uint)(Helpers.RenderHelper.PUBLIC_LAYER | Helpers.RenderHelper.HIDDEN_LAYER);

    // one name each, a string made a fresh native name for every light
    private static readonly StringName DirectionalName = "DirectionalLight";
    private static readonly StringName PointName = "PointLight";
    private static readonly StringName SpotName = "SpotLight";

    private static Light3D BuildLight(LightType type)
    {
        return type switch
        {
            LightType.Directional => new DirectionalLight3D { Name = DirectionalName, Layers = LightLayers },
            LightType.Point => new OmniLight3D { Name = PointName, Layers = LightLayers },
            LightType.Spot => new SpotLight3D { Name = SpotName, Layers = LightLayers },
            _ => throw new ArgumentException($"Unknown light type: {type}")
        };
    }

    private static bool BuiltAs(Light3D? node, LightType type) => type switch
    {
        LightType.Directional => node is DirectionalLight3D,
        LightType.Point => node is OmniLight3D,
        LightType.Spot => node is SpotLight3D,
        _ => false,
    };
}
