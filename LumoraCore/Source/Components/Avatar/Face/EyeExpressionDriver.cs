// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Face")]
public sealed class EyeExpressionDriver : Component, IFaceDriver
{
    public void FaceShapesChanged()
    {
        _resolved = false;
        _retry = 0f;
    }

    // radians of noise phase per second
    public readonly Sync<float> PupilNoiseSpeed = new();
    // procedural drift dilation range, 0..1
    public readonly Sync<float> PupilNoiseMin = new();
    public readonly Sync<float> PupilNoiseMax = new();

    // channel = 0 pupil, 1 widen, 2 squeeze, 3 frown. side = -1 both eyes, 0 left, 1 right
    public readonly SyncRefList<SkinnedMeshRenderer> ShapeMeshes = new();
    public readonly SyncFieldList<string> ShapeNames = new();
    public readonly SyncFieldList<int> ShapeChannels = new();
    public readonly SyncFieldList<int> ShapeSides = new();
    public readonly SyncFieldList<float4> ShapeRemaps = new();
    public readonly Sync<bool> ExactShapes = new();

    private enum Channel { Pupil, Widen, Squeeze, Frown }

    // vendor eye shapes are Eye_Left_Wide and Eye_Frown, the unified set lowers the brow with BrowLowerer
    // a bare "wide" would grab a mouth's MouthWide at this driver's higher priority
    // pupil shrink isn't dilation and noses dilate too, both stay out of the pupil drift
    private static readonly (Channel Channel, string[] Keywords)[] ChannelKeywords =
    {
        (Channel.Pupil, new[] { "pupil", "dilat" }),
        (Channel.Widen, new[] { "widen", "eyewide", "eye_left_wide", "eye_right_wide" }),
        (Channel.Squeeze, new[] { "squint", "squeeze" }),
        (Channel.Frown, new[] { "browdown", "brow_down", "browlower", "eyefrown", "eye_frown" }),
    };

    // side = -1 combined, 0 left, 1 right
    private readonly List<(SkinnedMeshRenderer Renderer, int Index, Channel Channel, int Side, float4? Remap)> _targets = new();
    private bool _resolved;
    private float _retry;
    private float _time;
    private EyeStreamManager? _eye;
    private readonly AvatarFaceWearer _wearer = new();

    public EyeExpressionDriver()
    {
        ShapeMeshes.OnChanged += _ => FaceShapesChanged();
        ExactShapes.Changed += _ => FaceShapesChanged();
        FaceMappingChanges.Watch(ShapeNames, FaceShapesChanged);
        FaceMappingChanges.Watch(ShapeChannels, FaceShapesChanged);
        FaceMappingChanges.Watch(ShapeSides, FaceShapesChanged);
        FaceMappingChanges.Watch(ShapeRemaps, FaceShapesChanged);
    }

    public override void OnInit()
    {
        base.OnInit();
        PupilNoiseSpeed.Value = 0.25f;
        PupilNoiseMin.Value = 0.15f;
        PupilNoiseMax.Value = 0.45f;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _time += delta;

        if (_wearer.Update(Slot))
            Release();
        var wearer = _wearer.Current;
        if (wearer == null)
            return;

        if (!_resolved)
        {
            _retry -= delta;
            if (_retry <= 0f)
                ResolveTargets();
        }
        if (_targets.Count == 0)
            return;

        if (_eye != null && _eye.IsDestroyed)
            _eye = null;
        _eye ??= wearer.GetRegisteredComponent<EyeStreamManager>();
        bool tracking = _eye != null && _eye.IsTracking;
        float proceduralPupil = ProceduralPupil();

        for (int i = 0; i < _targets.Count; i++)
        {
            var (renderer, index, channel, side, remap) = _targets[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false; // mesh gone or claim lost, rescan next frame
                _retry = 0f;
                return;
            }

            float weight = channel switch
            {
                Channel.Pupil => tracking && _eye != null ? System.Math.Clamp(_eye.Pupil, 0f, 1f) : proceduralPupil,
                Channel.Widen => tracking ? EyeChannel(channel, side) : 0f,
                Channel.Squeeze => tracking ? EyeChannel(channel, side) : 0f,
                Channel.Frown => tracking ? EyeChannel(channel, side) : 0f,
                _ => 0f,
            };

            if (remap is { } r)
            {
                float span = r.y - r.x;
                float v = System.Math.Clamp(MathF.Abs(span) < 1e-6f ? (weight >= r.y ? 1f : 0f) : (weight - r.x) / span, 0f, 1f);
                renderer.DriveBlendShapeWeight(index, r.z + (r.w - r.z) * v);
            }
            else
                renderer.DriveBlendShapeWeight(index, System.Math.Clamp(weight, 0f, 1f));
        }
    }

    private float EyeChannel(Channel channel, int side)
    {
        if (_eye == null)
            return 0f;

        float left, right;
        switch (channel)
        {
            case Channel.Widen: left = _eye.GetWiden(Chirality.Left); right = _eye.GetWiden(Chirality.Right); break;
            case Channel.Squeeze: left = _eye.GetSqueeze(Chirality.Left); right = _eye.GetSqueeze(Chirality.Right); break;
            case Channel.Frown: left = _eye.GetFrown(Chirality.Left); right = _eye.GetFrown(Chirality.Right); break;
            default: return 0f;
        }

        return side == 0 ? left : side == 1 ? right : (left + right) * 0.5f;
    }

    // slow multi-frequency noise in [PupilNoiseMin, PupilNoiseMax], pupils drift without a tracker
    private float ProceduralPupil()
    {
        float t = _time * PupilNoiseSpeed.Value;
        float n = MathF.Sin(t) * 0.5f + MathF.Sin(t * 2.3f + 1.7f) * 0.3f + MathF.Sin(t * 0.6f + 0.5f) * 0.2f;
        n = n * 0.5f + 0.5f; // -> 0..1
        return PupilNoiseMin.Value + (PupilNoiseMax.Value - PupilNoiseMin.Value) * n;
    }

    private void Release()
    {
        foreach (var (renderer, index, _, _, _) in _targets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        _targets.Clear();
        _resolved = false;
        _retry = 0f;
        _eye = null;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (Slot != null)
            Slot.ActiveChanged += OnSlotActiveChanged;
    }

    // switched off = no more updates, so release here
    private void OnSlotActiveChanged(Slot slot)
    {
        if (Slot != null && !Slot.IsActive)
            Release();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Release();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveChanged -= OnSlotActiveChanged;
        Release();
        base.OnDestroy();
    }

    private void ResolveTargets()
    {
        Release();

        // named shape on a mesh whose shapes havent loaded yet, retry shortly
        bool missing = false;
        for (int n = 0; n < ShapeNames.Count && n < ShapeMeshes.Count && n < ShapeChannels.Count; n++)
        {
            var mesh = ShapeMeshes[n];
            if (mesh == null || mesh.IsDestroyed || string.IsNullOrEmpty(ShapeNames[n]) || (uint)ShapeChannels[n] > (uint)Channel.Frown)
                continue;
            int index = FaceShapes.Find(mesh, ShapeNames[n]);
            if (index < 0)
            {
                missing |= mesh.BlendShapeCount == 0;
                continue;
            }
            int side = n < ShapeSides.Count ? ShapeSides[n] : -1;
            var remap = n < ShapeRemaps.Count ? ShapeRemaps[n] : new float4(0f, 1f, 0f, 1f);
            if (mesh.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityEye))
                _targets.Add((mesh, index, (Channel)ShapeChannels[n], side, remap));
        }
        _retry = 1f;
        _resolved = !missing;
        if (ExactShapes.Value)
            return;

        // one shape per movement per mesh, a squint plus its left and right sides squeezes the lid twice
        var found = new Dictionary<(Channel Channel, int Side), List<(int Index, string Lower, bool Listed)>>();
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            found.Clear();
            for (int i = 0; i < renderer.BlendShapeCount; i++)
            {
                var name = renderer.BlendShapeName(i);
                if (string.IsNullOrEmpty(name) || renderer.IsShapeDriven(i))
                    continue;
                var lower = name.ToLowerInvariant();

                for (int c = 0; c < ChannelKeywords.Length; c++)
                {
                    if (!ContainsAny(lower, ChannelKeywords[c].Keywords))
                        continue;
                    if (ChannelKeywords[c].Channel == Channel.Pupil && !GrowsPupil(lower))
                        break;
                    // Hood Squeeze and Breast_Squeeze are not fucking eyes
                    if (ChannelKeywords[c].Channel == Channel.Squeeze && lower.Contains("squeeze") && !lower.Contains("eye"))
                        break;
                    var key = (ChannelKeywords[c].Channel, FaceShapes.Side(lower));
                    if (!found.TryGetValue(key, out var shapes))
                        found[key] = shapes = new List<(int, string, bool)>();
                    shapes.Add((i, lower, renderer.OwnsBlendShape(i, this)));
                    break; // one channel per blendshape
                }
            }

            foreach (var ((channel, side), shapes) in found)
            {
                bool pair = found.ContainsKey((channel, 0)) && found.ContainsKey((channel, 1));
                if (side < 0 ? pair : !pair && found.ContainsKey((channel, -1)))
                    continue;
                foreach (int index in FaceShapes.KeepPlainest(shapes, EyeWords))
                {
                    if (renderer.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityEye))
                        _targets.Add((renderer, index, channel, side, null));
                }
            }
        }
    }

    private static readonly string[] EyeWords = { "eye", "brow", "pupil" };
    private static readonly string[] NotDilation = { "small", "constrict", "shrink", "contract", "nasal", "nose", "nostril" };
    private static readonly string[] PupilGrowth = { "big", "large", "wide", "size" };

    // "pupil" also names pupil styles like Pupils_Goat, Pupil Heart, Pupil Hide and the idle drift would leave those
    // half on forever
    // only names that say they grow the pupil, or say nothing else -xlinka
    private static bool GrowsPupil(string lower)
    {
        if (ContainsAny(lower, NotDilation))
            return false;
        if (lower.Contains("dilat"))
            return true;
        if (!lower.Contains("pupil"))
            return false;
        foreach (var word in PupilGrowth)
        {
            if (lower.Contains(word))
                return true;
        }
        return lower.Replace("pupils", "").Replace("pupil", "").Trim('_', '.', '-', ' ', 'l', 'r').Length == 0;
    }

    // whole segments only (FaceShapes.HasToken), same as the other face drivers
    private static bool ContainsAny(string lower, string[] keywords) => FaceShapes.HasAnyToken(lower, keywords);

}
