// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class VisemeWeightDriver : Component, IFaceDriver
{
    public void FaceShapesChanged()
    {
        _resolved = false;
        _retry = 0f;
    }

    public readonly SyncRef<LipSyncAnalyzer> Source = new();
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> StrengthMultiplier = new();

    // a row per name. with ShapeVisemes empty row i is viseme i on ShapeMesh, how older saves and imports lay it out
    public readonly SyncRef<SkinnedMeshRenderer> ShapeMesh = new();
    public readonly SyncFieldList<string> ShapeNames = new();
    public readonly Sync<bool> ExactShapes = new();
    // appended, older saves stop above here
    // a row's own mesh and viseme where these reach it, so any mesh and any number of shapes per viseme. empty with
    // ExactShapes off, the wearer's machine guesses by name and writes the guess into all three, then the rows are the
    // mapping -xlinka
    public readonly SyncRefList<SkinnedMeshRenderer> ShapeMeshes = new();
    public readonly SyncFieldList<Viseme> ShapeVisemes = new();

    // lowercase name tokens per viseme, a blendshape matches if any token is in its name via HasToken
    private static readonly Dictionary<Viseme, string[]> Keywords = new()
    {
        { Viseme.Silence, new[] { "sil", "viseme_sil" } },
        { Viseme.PP, new[] { "v_pp", "viseme_pp", "_pp", "vrc.v_pp" } },
        { Viseme.FF, new[] { "v_ff", "viseme_ff", "_ff", "_fv" } },
        { Viseme.TH, new[] { "v_th", "viseme_th", "_th" } },
        { Viseme.DD, new[] { "v_dd", "viseme_dd", "_dd", "_td" } },
        { Viseme.KK, new[] { "v_kk", "viseme_kk", "_kk" } },
        { Viseme.CH, new[] { "v_ch", "viseme_ch", "_ch", "_sh" } },
        { Viseme.SS, new[] { "v_ss", "viseme_ss", "_ss" } },
        { Viseme.NN, new[] { "v_nn", "viseme_nn", "_nn", "ん" } },
        { Viseme.RR, new[] { "v_rr", "viseme_rr", "_rr" } },
        { Viseme.AA, new[] { "v_aa", "viseme_aa", "_aa", "あ" } },
        { Viseme.E, new[] { "v_e", "viseme_e", "_ee", "え" } },
        { Viseme.IH, new[] { "v_ih", "viseme_ih", "_ih", "い" } },
        { Viseme.OH, new[] { "v_oh", "viseme_oh", "_oh", "_oo", "お" } },
        { Viseme.OU, new[] { "v_ou", "viseme_ou", "_ou", "う" } },
        { Viseme.Laughter, new[] { "laugh" } },
    };

    // bare viseme codes like "AA" "PP" "sil" slip past the tokens above
    // whole name only, two letters in a longer name arent a viseme -xlinka
    private static readonly Dictionary<string, Viseme> Codes = new(StringComparer.Ordinal)
    {
        ["sil"] = Viseme.Silence,
        ["pp"] = Viseme.PP,
        ["ff"] = Viseme.FF,
        ["th"] = Viseme.TH,
        ["dd"] = Viseme.DD,
        ["kk"] = Viseme.KK,
        ["ch"] = Viseme.CH,
        ["ss"] = Viseme.SS,
        ["nn"] = Viseme.NN,
        ["rr"] = Viseme.RR,
        ["aa"] = Viseme.AA,
        ["e"] = Viseme.E,
        ["ee"] = Viseme.E,
        ["ih"] = Viseme.IH,
        ["oh"] = Viseme.OH,
        ["ou"] = Viseme.OU,
    };

    private static readonly string[] VisemeWords = { "vrc.v_", "v_", "viseme_" };

    // how much speech overrides a tracker driving the viseme shapes
    private const float SpeechOverTracker = 0.9f;

    private readonly List<(SkinnedMeshRenderer Renderer, int Index, Viseme V)> _targets = new();
    private bool _resolved;
    private float _retry;
    private float _fillWait;
    private readonly AvatarFaceWearer _wearer = new();
    private MouthStreamManager? _mouth;
    private MouthExpressionDriver? _expressions;

    public VisemeWeightDriver()
    {
        Source.OnTargetChange += _ => FaceShapesChanged();
        ShapeMesh.OnTargetChange += _ => FaceShapesChanged();
        ExactShapes.Changed += _ => FaceShapesChanged();
        FaceMappingChanges.Watch(ShapeNames, FaceShapesChanged);
        ShapeMeshes.OnChanged += _ => FaceShapesChanged();
        FaceMappingChanges.Watch(ShapeVisemes, FaceShapesChanged);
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
        ShapeNames.Clear();
        ShapeMeshes.Clear();
        ShapeVisemes.Clear();
    }

    public override void OnInit()
    {
        base.OnInit();
        StrengthMultiplier.Value = 1f;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (_wearer.Update(Slot))
        {
            Release();
            _mouth = null;
            _expressions = null;
            _foundSource = null;
        }
        if (_wearer.Current == null)
            return;

        // an animation holding the mouth owns the shapes until every holder releases
        if (FaceHold.MouthHeld(Slot))
        {
            Release();
            EnsureSource();
            return;
        }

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

        if (_mouth != null && _mouth.IsDestroyed)
            _mouth = null;
        _mouth ??= _wearer.Current.GetRegisteredComponent<MouthStreamManager>();
        bool tracked = _mouth != null && _mouth.IsTracking;
        if (_expressions != null && _expressions.IsDestroyed)
            _expressions = null;
        if (tracked)
            _expressions ??= OwnParts.Above<MouthExpressionDriver>(Slot) ?? OwnParts.Component<MouthExpressionDriver>(Slot);
        Span<float> weights = stackalloc float[(int)Viseme.COUNT];
        Mix(VoiceSource, tracked, tracked && HasTrackedJaw(), weights);

        for (int i = 0; i < _targets.Count; i++)
        {
            var (renderer, index, viseme) = _targets[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false; // mesh gone or claim lost, rescan next frame
                _retry = 0f;
                return;
            }
            renderer.DriveBlendShapeWeight(index, weights[(int)viseme]);
        }
    }

    private void Mix(LipSyncAnalyzer? source, bool tracked, bool trackerJaw, Span<float> weights)
    {
        weights.Clear();
        float strength = StrengthMultiplier.Value;
        if (!float.IsFinite(strength) || strength <= 0f)
            return;

        // subtract the opening the jaw already shows once, across the whole syllable
        float speech = source?.Level ?? 0f;
        float gap = trackerJaw ? FaceExpressionValues.LipGap(_mouth) : 0f;
        if (!float.IsFinite(gap))
            gap = 0f;
        float voice = speech > gap ? (speech - gap) / speech : 0f;
        float follow = tracked && !trackerJaw ? 1f - speech * SpeechOverTracker : 0f;
        float sum = 0f;
        int seen = 0;
        foreach (var (_, _, viseme) in _targets)
        {
            // the same sound can drive the face, teeth and tongue. count it once
            int bit = 1 << (int)viseme;
            if (viseme == Viseme.Silence || (seen & bit) != 0)
                continue;
            seen |= bit;
            float weight = (source?[viseme] ?? 0f) * voice;
            if (follow > 0f)
                weight += TrackedViseme(_mouth!, viseme) * follow;
            weight = float.IsFinite(weight) ? MathF.Max(0f, weight) : 0f;
            weights[(int)viseme] = weight;
            sum += weight;
        }

        float scale = sum > 0f ? MathF.Min(strength, (1f - gap) / sum) : 0f;
        for (int i = 1; i < weights.Length; i++)
            weights[i] = System.Math.Clamp(weights[i] * scale, 0f, 1f);
        float rest = trackerJaw ? 0f : (source?[Viseme.Silence] ?? 0f) * strength;
        weights[(int)Viseme.Silence] = MathF.Min(rest, MathF.Max(0f, 1f - sum * scale));
    }

    private bool HasTrackedJaw()
    {
        if (_expressions is { TrackerOwnsMouth: true })
            return true;
        var form = OwnParts.Above<AvatarForm>(Slot);
        if (form == null)
            return false;
        foreach (var driver in OwnParts.Components<FaceTrackingDriver>(form.Slot))
        {
            if (!driver.IsDestroyed && ReferenceEquals(OwnParts.Above<AvatarForm>(driver.Slot), form)
                && driver.TrackerOwnsMouth)
                return true;
        }
        return false;
    }

    private static float TrackedViseme(MouthStreamManager m, Viseme viseme) => viseme switch
    {
        Viseme.AA => FaceExpressionValues.LipGap(m),
        Viseme.KK => (m.GetWeight(MouthShape.LowerDownLeft) + m.GetWeight(MouthShape.LowerDownRight)
            + m.GetWeight(MouthShape.UpperUpLeft) + m.GetWeight(MouthShape.UpperUpRight)) * 0.25f,
        Viseme.PP => System.Math.Clamp(LipsTucked(m), 0f, 1f),
        Viseme.FF => System.Math.Clamp(-LipsTucked(m), 0f, 1f),
        Viseme.OU => System.Math.Clamp(m.GetWeight(MouthShape.MouthPucker)
            + (m.GetWeight(MouthShape.LowerLipOverturn) + m.GetWeight(MouthShape.UpperLipOverturn)) * 0.5f, 0f, 1f),
        _ => 0f,
    };

    // both lips, rolled in above 0, turned out below
    private static float LipsTucked(MouthStreamManager m)
        => m.GetWeight(MouthShape.UpperLipInside) - m.GetWeight(MouthShape.UpperLipOverturn)
           + m.GetWeight(MouthShape.LowerLipInside) - m.GetWeight(MouthShape.LowerLipOverturn);

    private void Release()
    {
        foreach (var (renderer, index, _) in _targets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        _targets.Clear();
        _resolved = false;
        _retry = 0f;
        _fillWait = 0f;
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

    private LipSyncAnalyzer? _foundSource;

    // the voice this mouth follows, the synced pick or the one this machine found while nobody has set one
    public LipSyncAnalyzer? VoiceSource => Source.Target is { IsDestroyed: false } set ? set
        : _foundSource is { IsDestroyed: false } found ? found : null;

    // search the whole avatar but only the wearer may sync the chosen voice source - xlinka
    private void EnsureSource()
    {
        if (Source.Target != null && !Source.Target.IsDestroyed)
            return;
        var found = OwnParts.Component<LipSyncAnalyzer>(Slot)
            ?? OwnParts.Component<LipSyncAnalyzer>(OwnParts.Above<AvatarForm>(Slot)?.Slot);
        if (found == null)
            return;
        if (_wearer.Current is { IsLocalUserRoot: true })
            Source.Target = found;
        else
            _foundSource = found;
    }

    private void ResolveTargets()
    {
        Release();
        EnsureSource();

        // a named shape on a mesh that hasnt loaded its shapes yet gets retried shortly
        // settling on nothing leaves the mouth shut for good if its worn before the mesh arrives -xlinka
        bool missing = false;
        var named = new HashSet<Viseme>();
        var mesh = ShapeMesh.Target;
        for (int row = 0; row < ShapeNames.Count; row++)
        {
            var shape = ShapeNames[row];
            if (string.IsNullOrEmpty(shape))
                continue;
            var v = row < ShapeVisemes.Count ? ShapeVisemes[row] : (Viseme)row;
            if ((uint)v >= (uint)Viseme.COUNT)
                continue;
            var rowMesh = row < ShapeMeshes.Count && ShapeMeshes[row] is { } own ? own : mesh;
            if (rowMesh == null || rowMesh.IsDestroyed)
                continue;
            int index = rowMesh.GetBlendShapeIndex(shape);
            if (index < 0 && rowMesh.BlendShapeCount == 0)
                missing = true;
            if (index >= 0 && rowMesh.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityViseme))
            {
                _targets.Add((rowMesh, index, v));
                named.Add(v);
            }
        }
        _retry = 1f;
        _fillWait = 0f;

        if (ExactShapes.Value)
        {
            _resolved = !missing;
            return;
        }

        // only an empty driver fills, rows already there keep guessing around them like before
        var guessed = ShapeNames.Count == 0 && FaceShapeFill.Writes(_wearer.Current)
            ? new List<(SkinnedMeshRenderer Renderer, int Index, Viseme V)>() : null;

        var candidates = new Dictionary<Viseme, List<(int Index, string Lower, bool Listed)>>();
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            candidates.Clear();
            for (int i = 0; i < renderer.BlendShapeCount; i++)
            {
                var name = renderer.BlendShapeName(i);
                if (string.IsNullOrEmpty(name) || renderer.IsShapeDriven(i))
                    continue;
                // before the guess only named rows hold shapes here
                if (named.Count > 0 && renderer.OwnsBlendShape(i, this))
                    continue;
                var lower = name.ToLowerInvariant();

                // one viseme per blendshape, whole-name code first, else the first token match
                Viseme? found = Codes.TryGetValue(lower.Trim(), out var code) ? code : null;
                if (found == null)
                {
                    foreach (var kv in Keywords)
                    {
                        foreach (var token in kv.Value)
                        {
                            if (FaceShapes.HasToken(lower, token))
                            {
                                found = kv.Key;
                                break;
                            }
                        }
                        if (found != null)
                            break;
                    }
                }
                if (found is not { } viseme || named.Contains(viseme))
                    continue;
                if (!candidates.TryGetValue(viseme, out var shapes))
                    candidates[viseme] = shapes = new List<(int, string, bool)>();
                shapes.Add((i, lower, false));
            }

            // don't drive both vrc.v_aa and vrc.v_aa_small. a separate teeth mesh still gets its own pick
            foreach (var (viseme, shapes) in candidates)
            {
                foreach (int index in FaceShapes.KeepPlainest(shapes, VisemeWords))
                {
                    guessed?.Add((renderer, index, viseme));
                    if (renderer.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityViseme))
                        _targets.Add((renderer, index, viseme));
                }
            }
        }
        _resolved = !missing;
        if (guessed != null)
            Fill(guessed);
    }

    // the guess written as rows, each with its own mesh and viseme. ExactShapes on after so the rows are the mapping
    // from the next pass on -xlinka
    private void Fill(List<(SkinnedMeshRenderer Renderer, int Index, Viseme V)> guessed)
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
        foreach (var (renderer, index, viseme) in guessed)
        {
            ShapeNames.Add(renderer.BlendShapeName(index));
            ShapeMeshes.Add(renderer);
            ShapeVisemes.Add(viseme);
        }
        ExactShapes.Value = true;
        LumoraLogger.Debug($"VisemeWeightDriver: wrote {guessed.Count} guessed viseme shape(s) into its rows");
    }
}
