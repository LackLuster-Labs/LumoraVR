// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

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

    // one row per shape, mesh + name + ShapeRoles + ShapeEyes + remap. empty with ExactShapes off, the wearer's
    // machine guesses by name and writes the guess here, then the rows are the mapping. drop a row and that shape is
    // left alone for good
    public readonly SyncRefList<SkinnedMeshRenderer> ShapeMeshes = new();
    public readonly SyncFieldList<string> ShapeNames = new();
    // old int rows, 0 pupil 1 widen 2 squeeze 3 frown and -1 both 0 left 1 right. moved to ShapeRoles and ShapeEyes
    // when a save loads, still read for a row those lists dont reach
    [HideInInspector]
    public readonly SyncFieldList<int> ShapeChannels = new();
    [HideInInspector]
    public readonly SyncFieldList<int> ShapeSides = new();
    public readonly SyncFieldList<float4> ShapeRemaps = new();
    public readonly Sync<bool> ExactShapes = new();
    // appended, older saves stop above here
    public readonly SyncFieldList<EyeShapeRole> ShapeRoles = new();
    public readonly SyncFieldList<FaceSide> ShapeEyes = new();

    // vendor eye shapes are Eye_Left_Wide and Eye_Frown, the unified set lowers the brow with BrowLowerer
    // a bare "wide" would grab a mouth's MouthWide at this driver's higher priority
    // pupil shrink isn't dilation and noses dilate too, both stay out of the pupil drift
    private static readonly (EyeShapeRole Channel, string[] Keywords)[] ChannelKeywords =
    {
        (EyeShapeRole.Pupil, new[] { "pupil", "dilat" }),
        (EyeShapeRole.Widen, new[] { "widen", "eyewide", "eye_left_wide", "eye_right_wide" }),
        (EyeShapeRole.Squeeze, new[] { "squint", "squeeze" }),
        (EyeShapeRole.Frown, new[] { "browdown", "brow_down", "browlower", "eyefrown", "eye_frown" }),
    };

    // side = -1 combined, 0 left, 1 right
    private readonly List<(SkinnedMeshRenderer Renderer, int Index, EyeShapeRole Channel, int Side, float4? Remap)> _targets = new();
    private bool _resolved;
    private float _retry;
    private float _time;
    private float _fillWait;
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
        FaceMappingChanges.Watch(ShapeRoles, FaceShapesChanged);
        FaceMappingChanges.Watch(ShapeEyes, FaceShapesChanged);
    }

    // int rows from older saves move to the readable lists once, on the machine loading the save. a channel out of
    // range left its row dead, those stay ints so they stay dead
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (ShapeRoles.Count > 0 || ShapeEyes.Count > 0 || ShapeChannels.Count == 0)
            return;
        for (int n = 0; n < ShapeChannels.Count; n++)
        {
            if ((uint)ShapeChannels[n] > (uint)EyeShapeRole.Frown)
                return;
        }
        for (int n = 0; n < ShapeChannels.Count; n++)
        {
            int side = n < ShapeSides.Count ? ShapeSides[n] : -1;
            ShapeRoles.Add((EyeShapeRole)ShapeChannels[n]);
            ShapeEyes.Add(side == 0 ? FaceSide.Left : side == 1 ? FaceSide.Right : FaceSide.Both);
        }
        ShapeChannels.Clear();
        ShapeSides.Clear();
    }

    // clears every row and switches ExactShapes off, the wearer's machine guesses again on its next pass and fills them
    [SyncMethod]
    public void GuessShapes()
    {
        ClearRows();
        ExactShapes.Value = false;
    }

    private void ClearRows()
    {
        ShapeMeshes.Clear();
        ShapeNames.Clear();
        ShapeChannels.Clear();
        ShapeSides.Clear();
        ShapeRemaps.Clear();
        ShapeRoles.Clear();
        ShapeEyes.Clear();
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

        if (_fillWait > 0f && (_fillWait -= delta) <= 0f)
        {
            if (FaceShapeFill.ShapesIn(Slot))
                FaceShapesChanged();
            else
                _fillWait = 1f;
        }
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
                EyeShapeRole.Pupil => tracking && _eye != null ? System.Math.Clamp(_eye.Pupil, 0f, 1f) : proceduralPupil,
                EyeShapeRole.Widen => tracking ? EyeChannel(channel, side) : 0f,
                EyeShapeRole.Squeeze => tracking ? EyeChannel(channel, side) : 0f,
                EyeShapeRole.Frown => tracking ? EyeChannel(channel, side) : 0f,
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

    private float EyeChannel(EyeShapeRole channel, int side)
    {
        if (_eye == null)
            return 0f;

        float left, right;
        switch (channel)
        {
            case EyeShapeRole.Widen: left = _eye.GetWiden(Chirality.Left); right = _eye.GetWiden(Chirality.Right); break;
            case EyeShapeRole.Squeeze: left = _eye.GetSqueeze(Chirality.Left); right = _eye.GetSqueeze(Chirality.Right); break;
            case EyeShapeRole.Frown: left = _eye.GetFrown(Chirality.Left); right = _eye.GetFrown(Chirality.Right); break;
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
        _fillWait = 0f;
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
        for (int n = 0; n < ShapeNames.Count && n < ShapeMeshes.Count; n++)
        {
            var mesh = ShapeMeshes[n];
            if (mesh == null || mesh.IsDestroyed || string.IsNullOrEmpty(ShapeNames[n]) || !RowRole(n, out var role))
                continue;
            int index = FaceShapes.Find(mesh, ShapeNames[n]);
            if (index < 0)
            {
                missing |= mesh.BlendShapeCount == 0;
                continue;
            }
            var remap = n < ShapeRemaps.Count ? ShapeRemaps[n] : new float4(0f, 1f, 0f, 1f);
            // a row added by hand starts with an all zero remap, which pinned the shape shut. zero means none
            float4? kept = remap.x == 0f && remap.y == 0f && remap.z == 0f && remap.w == 0f ? null : remap;
            if (mesh.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityEye))
                _targets.Add((mesh, index, role, RowSide(n), kept));
        }
        _retry = 1f;
        _resolved = !missing;
        _fillWait = 0f;
        if (ExactShapes.Value)
            return;

        // only an empty driver fills, rows already there keep guessing around them like before
        var guessed = ShapeNames.Count == 0 && FaceShapeFill.Writes(_wearer.Current)
            ? new List<(SkinnedMeshRenderer Renderer, int Index, EyeShapeRole Channel, int Side)>() : null;

        // one shape per movement per mesh, a squint plus its left and right sides squeezes the lid twice
        var found = new Dictionary<(EyeShapeRole Channel, int Side), List<(int Index, string Lower, bool Listed)>>();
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
                    if (ChannelKeywords[c].Channel == EyeShapeRole.Pupil && !GrowsPupil(lower))
                        break;
                    // Hood Squeeze and Breast_Squeeze are not fucking eyes
                    if (ChannelKeywords[c].Channel == EyeShapeRole.Squeeze && lower.Contains("squeeze") && !lower.Contains("eye"))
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
                    guessed?.Add((renderer, index, channel, side));
                    if (renderer.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityEye))
                        _targets.Add((renderer, index, channel, side, null));
                }
            }
        }

        if (guessed != null)
            Fill(guessed);
    }

    // the guess written as rows, same shapes, movement and side, a remap that changes nothing. ExactShapes on after so
    // the rows are the mapping from the next pass on -xlinka
    private void Fill(List<(SkinnedMeshRenderer Renderer, int Index, EyeShapeRole Channel, int Side)> guessed)
    {
        if (!FaceShapeFill.ShapesIn(Slot))
        {
            _fillWait = 1f;
            return;
        }
        if (guessed.Count == 0)
            return;
        foreach (var shape in guessed)
        {
            if (!FaceShapeFill.Nameable(shape.Renderer, shape.Index))
                return;
        }

        ClearRows();
        foreach (var (renderer, index, channel, side) in guessed)
        {
            ShapeMeshes.Add(renderer);
            ShapeNames.Add(renderer.BlendShapeName(index));
            ShapeRoles.Add(channel);
            ShapeEyes.Add(side == 0 ? FaceSide.Left : side == 1 ? FaceSide.Right : FaceSide.Both);
            ShapeRemaps.Add(new float4(0f, 1f, 0f, 1f));
        }
        ExactShapes.Value = true;
        LumoraLogger.Debug($"EyeExpressionDriver: wrote {guessed.Count} guessed eye shape(s) into its rows");
    }

    private bool RowRole(int n, out EyeShapeRole role)
    {
        if (n < ShapeRoles.Count)
        {
            role = ShapeRoles[n];
            return (uint)role <= (uint)EyeShapeRole.Frown;
        }
        int channel = n < ShapeChannels.Count ? ShapeChannels[n] : -1;
        role = (EyeShapeRole)channel;
        return (uint)channel <= (uint)EyeShapeRole.Frown;
    }

    // -1 both, 0 left, 1 right
    private int RowSide(int n)
    {
        if (n < ShapeEyes.Count)
            return ShapeEyes[n] switch { FaceSide.Left => 0, FaceSide.Right => 1, _ => -1 };
        return n < ShapeSides.Count ? ShapeSides[n] : -1;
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
