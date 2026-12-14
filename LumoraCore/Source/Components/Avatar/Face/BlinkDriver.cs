// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class BlinkDriver : Component, IFaceDriver
{
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MinInterval = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MaxInterval = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> BlinkDuration = new();

    public readonly Sync<bool> ExactLids = new();
    public readonly SyncRef<SkinnedMeshRenderer> LidMesh = new();
    // a named pair wins, driving the both-eyes shape on top of it shuts the lids past closed -xlinka
    public readonly Sync<string> BlinkShape = new();
    public readonly Sync<string> LeftBlinkShape = new();
    public readonly Sync<string> RightBlinkShape = new();
    public readonly Sync<string> LookUpShape = new();
    public readonly Sync<string> LookDownShape = new();

    // upper left, upper right, lower left, lower right
    // each pose list is one rotation per lid in the lids parent, open, shut, and open looking up or down
    public readonly SyncRefList<Slot> LidBones = new();
    public readonly SyncFieldList<floatQ> LidOpen = new();
    public readonly SyncFieldList<floatQ> LidShut = new();
    public readonly SyncFieldList<floatQ> LidUp = new();
    public readonly SyncFieldList<floatQ> LidDown = new();

    private static readonly string[] BlinkKeywords =
        { "blink", "eyesclosed", "eyes_closed", "eyeclose", "eye_close", "eyeblink", "まばたき" };

    // side = -1 both, 0 left, 1 right. weight = x open, y shut
    public readonly SyncRefList<SkinnedMeshRenderer> LidShapeMeshes = new();
    public readonly SyncFieldList<string> LidShapeNames = new();
    public readonly SyncFieldList<int> LidShapeSides = new();
    public readonly SyncFieldList<float2> LidShapeStates = new();
    // appended, older saves stop above here
    // a mesh with a both-eyes row and a left and right row uses the pair while an eye tracker is live so it can wink,
    // the both-eyes shape otherwise, what the name guess picks. off drives every row. with no blink named anywhere and
    // ExactLids off the wearer's machine writes its guess into the lid rows and switches ExactLids on -xlinka
    public readonly Sync<bool> PairWhenTracked = new();

    private readonly List<(SkinnedMeshRenderer Renderer, int Index, int Side, float2 State)> _targets = new();
    private readonly List<(SkinnedMeshRenderer Renderer, int Index, bool Up)> _lookTargets = new();
    private readonly List<(Slot Bone, floatQ Home, int Lid)> _bones = new();
    private bool _resolved;
    private float _retry;
    private float _fillWait;
    private float _timer;
    private float _nextBlink = 3f;
    private float _blinkElapsed = -1f; // <0 = eyes open / not mid-blink
    private readonly Random _rng = new();
    private EyeStreamManager? _eyeTracking;
    private bool _lidsForTracker;
    private EyeGazeDriver? _gaze;
    private readonly AvatarFaceWearer _wearer = new();
    private float _away;
    private const float AwayEase = 4f;

    // 0 open to 1 shut, 0 while held
    public float LeftShut { get; private set; }
    public float RightShut { get; private set; }

    public BlinkDriver()
    {
        LidMesh.OnTargetChange += _ => FaceShapesChanged();
        ExactLids.Changed += _ => FaceShapesChanged();
        BlinkShape.Changed += _ => FaceShapesChanged();
        LeftBlinkShape.Changed += _ => FaceShapesChanged();
        RightBlinkShape.Changed += _ => FaceShapesChanged();
        LookUpShape.Changed += _ => FaceShapesChanged();
        LookDownShape.Changed += _ => FaceShapesChanged();
        LidBones.OnChanged += _ => FaceShapesChanged();
        LidShapeMeshes.OnChanged += _ => FaceShapesChanged();
        FaceMappingChanges.Watch(LidOpen, FaceShapesChanged);
        FaceMappingChanges.Watch(LidShut, FaceShapesChanged);
        FaceMappingChanges.Watch(LidUp, FaceShapesChanged);
        FaceMappingChanges.Watch(LidDown, FaceShapesChanged);
        FaceMappingChanges.Watch(LidShapeNames, FaceShapesChanged);
        FaceMappingChanges.Watch(LidShapeSides, FaceShapesChanged);
        FaceMappingChanges.Watch(LidShapeStates, FaceShapesChanged);
        PairWhenTracked.Changed += _ => FaceShapesChanged();
    }

    // clears the lid rows and the named blink shapes and switches ExactLids off, the wearer's machine guesses again on
    // its next pass and fills the rows. look shapes and lid bones stay
    [SyncMethod]
    public void GuessShapes()
    {
        BlinkShape.Value = "";
        LeftBlinkShape.Value = "";
        RightBlinkShape.Value = "";
        ClearRows();
        ExactLids.Value = false;
    }

    private void ClearRows()
    {
        LidShapeMeshes.Clear();
        LidShapeNames.Clear();
        LidShapeSides.Clear();
        LidShapeStates.Clear();
        PairWhenTracked.Value = false;
    }

    public override void OnInit()
    {
        base.OnInit();
        MinInterval.Value = 2.5f;
        MaxInterval.Value = 6f;
        BlinkDuration.Value = 0.12f;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (_wearer.Update(Slot))
            Release();
        var wearer = _wearer.Current;
        if (wearer == null)
            return;

        bool held = (_heldOpenFrame != NeverHeld && (World?.Time?.UpdateIndex ?? 0UL) <= _heldOpenFrame + 1UL)
            || FaceHold.BlinkingHeld(Slot);
        if (held)
        {
            LetGo();
            _blinkElapsed = -1f;
            LeftShut = RightShut = 0f;
            return;
        }

        if (_eyeTracking != null && _eyeTracking.IsDestroyed)
            _eyeTracking = null;
        _eyeTracking ??= wearer.GetRegisteredComponent<EyeStreamManager>();
        bool tracked = _eyeTracking != null && _eyeTracking.IsTracking;
        if (tracked != _lidsForTracker)
        {
            _lidsForTracker = tracked;
            _resolved = false;
            _retry = 0f;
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
        if (_targets.Count == 0 && _lookTargets.Count == 0 && _bones.Count == 0)
            return;

        // eye tracking drives the lids directly (blink = 1 - openness), else blink on a timer
        float weight;
        float leftWeight = 0f, rightWeight = 0f;
        if (tracked)
        {
            _blinkElapsed = -1f; // keep the procedural arc idle so it doesn't fight real data
            weight = 1f - System.Math.Clamp(_eyeTracking!.Openness, 0f, 1f);
            leftWeight = 1f - System.Math.Clamp(_eyeTracking.GetOpenness(Chirality.Left), 0f, 1f);
            rightWeight = 1f - System.Math.Clamp(_eyeTracking.GetOpenness(Chirality.Right), 0f, 1f);
        }
        else
        {
            if (_blinkElapsed < 0f)
            {
                _timer += delta;
                if (_timer >= _nextBlink)
                {
                    _blinkElapsed = 0f;
                    _timer = 0f;
                }
            }

            weight = 0f;
            if (_blinkElapsed >= 0f)
            {
                _blinkElapsed += delta;
                float dur = MathF.Max(BlinkDuration.Value, 0.02f);
                float t = _blinkElapsed / dur;
                if (t >= 1f)
                {
                    _blinkElapsed = -1f;
                    float span = MathF.Max(0f, MaxInterval.Value - MinInterval.Value);
                    _nextBlink = MinInterval.Value + (float)_rng.NextDouble() * span;
                }
                else
                {
                    weight = MathF.Sin(t * MathF.PI); // 0 -> 1 -> 0 close/open arc
                }
            }
            leftWeight = rightWeight = weight;
        }

        bool away = wearer.ActiveUser is { IsDestroyed: false } person && person.VRActive.Value && !person.PresentInHeadset.Value;
        _away = System.Math.Clamp(_away + (away ? delta : -delta) * AwayEase, 0f, 1f);
        if (_away > 0f)
        {
            weight = MathF.Max(weight, _away);
            leftWeight = MathF.Max(leftWeight, _away);
            rightWeight = MathF.Max(rightWeight, _away);
        }
        LeftShut = leftWeight;
        RightShut = rightWeight;

        for (int i = 0; i < _targets.Count; i++)
        {
            var (renderer, index, side, state) = _targets[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false; // mesh gone or claim lost, rescan next frame
                return;
            }
            float w = !tracked || side < 0 ? weight : side == 0 ? leftWeight : rightWeight;
            renderer.DriveBlendShapeWeight(index, state.x + (state.y - state.x) * w);
        }

        float look = Look();
        for (int i = 0; i < _lookTargets.Count; i++)
        {
            var (renderer, index, up) = _lookTargets[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false;
                return;
            }
            renderer.DriveBlendShapeWeight(index, up ? MathF.Max(look, 0f) : MathF.Max(-look, 0f));
        }

        for (int i = 0; i < _bones.Count; i++)
        {
            var (bone, rest, lid) = _bones[i];
            if (bone == null || bone.IsDestroyed)
            {
                _resolved = false;
                return;
            }
            float shut = (lid & 1) == 0 ? leftWeight : rightWeight;
            bone.LocalRotation.SetValueSilently(LidPose(lid, rest, look, shut), change: true);
        }
    }

    // -1 fully down to 1 fully up, from the gaze driver next to this one
    private float Look()
    {
        if (_lookTargets.Count == 0 && _bones.Count == 0)
            return 0f;
        if (_gaze == null || _gaze.IsDestroyed)
            _gaze = OwnParts.Component<EyeGazeDriver>(Slot);
        return _gaze is { Enabled.Value: true } gaze ? gaze.LookPitch : 0f;
    }

    private floatQ LidPose(int lid, floatQ rest, float look, float shut)
    {
        var open = Pose(LidOpen, lid, rest);
        var looked = look > 0f ? floatQ.Slerp(open, Pose(LidUp, lid, open), look)
            : look < 0f ? floatQ.Slerp(open, Pose(LidDown, lid, open), -look) : open;
        return shut > 0f ? floatQ.Slerp(looked, Pose(LidShut, lid, looked), shut) : looked;
    }

    // authored pose or fallback, a zero rotation means none
    private static floatQ Pose(SyncFieldList<floatQ> list, int lid, floatQ fallback)
    {
        if (lid >= list.Count)
            return fallback;
        var q = list[lid];
        return MathF.Abs(q.x) + MathF.Abs(q.y) + MathF.Abs(q.z) + MathF.Abs(q.w) < 1e-6f ? fallback : q;
    }

    public void FaceShapesChanged()
    {
        _resolved = false;
        _retry = 0f;
    }

    // lasts this frame and the next so call it every frame. FaceHold for holders that set and clear
    public void HoldOpen()
    {
        _heldOpenFrame = World?.Time?.UpdateIndex ?? 0UL;
    }

    private const ulong NeverHeld = ulong.MaxValue;
    private ulong _heldOpenFrame = NeverHeld;

    // claimed shapes back to their synced weight, lid bones back to rest. rescanned when driving restarts
    private void LetGo()
    {
        foreach (var (renderer, index, _, _) in _targets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        foreach (var (renderer, index, _) in _lookTargets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        foreach (var (bone, rest, _) in _bones)
        {
            if (bone != null && !bone.IsDestroyed)
                bone.LocalRotation.SetValueSilently(rest, change: true);
        }
        _targets.Clear();
        _lookTargets.Clear();
        _bones.Clear();
        _resolved = false;
        _retry = 0f;
        _fillWait = 0f;
    }

    // and drops everything from the last wearer
    private void Release()
    {
        LetGo();
        _eyeTracking = null;
        _gaze = null;
        _blinkElapsed = -1f;
        _timer = 0f;
        _away = 0f;
        LeftShut = RightShut = 0f;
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

    // named lids first, then per mesh one combined shape or the left+right pair, both at once stack lids past fully
    // closed
    // each shape is claimed so other face drivers skip it
    private void ResolveTargets()
    {
        LetGo();

        var mesh = LidMesh.Target;
        int named = FaceShapes.Find(mesh, BlinkShape.Value);
        int left = FaceShapes.Find(mesh, LeftBlinkShape.Value);
        int right = FaceShapes.Find(mesh, RightBlinkShape.Value);
        if (left >= 0 && right >= 0)
        {
            TryClaimTarget(mesh!, left, 0);
            TryClaimTarget(mesh!, right, 1);
        }
        else if (named >= 0)
            TryClaimTarget(mesh!, named, -1);
        else
        {
            if (left >= 0) TryClaimTarget(mesh!, left, 0);
            if (right >= 0) TryClaimTarget(mesh!, right, 1);
        }
        TryClaimLook(mesh, LookUpShape.Value, true);
        TryClaimLook(mesh, LookDownShape.Value, false);

        for (int lid = 0; lid < LidBones.Count && lid < 4; lid++)
        {
            var bone = LidBones[lid];
            if (bone != null && !bone.IsDestroyed)
                _bones.Add((bone, bone.LocalRotation.Value, lid));
        }

        bool listMissing = false;
        for (int i = 0; i < LidShapeNames.Count && i < LidShapeMeshes.Count; i++)
        {
            var lidMesh = LidShapeMeshes[i];
            if (lidMesh == null || lidMesh.IsDestroyed || string.IsNullOrEmpty(LidShapeNames[i]))
                continue;
            int index = FaceShapes.Find(lidMesh, LidShapeNames[i]);
            if (index < 0)
            {
                listMissing |= lidMesh.BlendShapeCount == 0;
                continue;
            }
            int side = i < LidShapeSides.Count ? LidShapeSides[i] : -1;
            if (PairWhenTracked.Value && RestsThisWay(lidMesh, side))
                continue;
            var state = i < LidShapeStates.Count ? LidShapeStates[i] : new float2(0f, 1f);
            TryClaimTarget(lidMesh, index, side, state);
        }

        // a shape that moves nothing doesnt survive the mesh bake, like a bloody divider in the shape list picked by
        // a stale index
        // the mesh has its shapes and that name isnt one so rescanning never finds it. fall back to names or the lids
        // never close, not even for an eye tracker -xlinka
        bool shapesIn = mesh is { IsDestroyed: false, BlendShapeCount: > 0 };
        bool blinkGone = shapesIn && _targets.Count == 0 && _bones.Count == 0
            && (!string.IsNullOrEmpty(BlinkShape.Value) || !string.IsNullOrEmpty(LeftBlinkShape.Value) || !string.IsNullOrEmpty(RightBlinkShape.Value));
        // an avatar set up with no blink closes its lids some other way when untracked
        // a live tracker can only reach them through this, released when tracking stops
        bool trackerNeedsLids = _lidsForTracker && _targets.Count == 0 && _bones.Count == 0;
        bool guessing = !ExactLids.Value && string.IsNullOrEmpty(BlinkShape.Value) && string.IsNullOrEmpty(LeftBlinkShape.Value)
            && string.IsNullOrEmpty(RightBlinkShape.Value) && LidShapeNames.Count == 0;
        // only the plain guess fills, the fallbacks for a vanished name or a tracker with no lids stay fallbacks
        var guessed = guessing && FaceShapeFill.Writes(_wearer.Current)
            ? new List<(SkinnedMeshRenderer Renderer, int Index, int Side)>() : null;
        bool pairWhenTracked = false;
        _fillWait = 0f;
        if (blinkGone || trackerNeedsLids || guessing)
            FindByName(guessed, ref pairWhenTracked);

        // named shape on a mesh whose shapes havent loaded yet, retry shortly
        bool missing = listMissing || (!shapesIn && ((!string.IsNullOrEmpty(BlinkShape.Value) && named < 0)
            || (!string.IsNullOrEmpty(LeftBlinkShape.Value) && left < 0)
            || (!string.IsNullOrEmpty(RightBlinkShape.Value) && right < 0)
            || (!string.IsNullOrEmpty(LookUpShape.Value) && !_lookTargets.Exists(static t => t.Up))
            || (!string.IsNullOrEmpty(LookDownShape.Value) && !_lookTargets.Exists(static t => !t.Up))));
        _resolved = !missing || (!listMissing && (mesh == null || mesh.IsDestroyed));
        _retry = 1f;
        if (_targets.Count + _lookTargets.Count + _bones.Count > 0)
            LumoraLogger.Debug($"BlinkDriver: resolved {_targets.Count} blink, {_lookTargets.Count} lid look shape(s), {_bones.Count} lid bone(s)");
        if (guessed != null)
            Fill(guessed, pairWhenTracked);
    }

    // the guess for both cases written as lid rows, open 0 shut 1. a mesh that blinks with the both-eyes shape but
    // winks with the pair for a tracker gets all three and PairWhenTracked -xlinka
    private void Fill(List<(SkinnedMeshRenderer Renderer, int Index, int Side)> guessed, bool pairWhenTracked)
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
        foreach (var (renderer, index, side) in guessed)
        {
            LidShapeMeshes.Add(renderer);
            LidShapeNames.Add(renderer.BlendShapeName(index));
            LidShapeSides.Add(side);
            LidShapeStates.Add(new float2(0f, 1f));
        }
        PairWhenTracked.Value = pairWhenTracked;
        ExactLids.Value = true;
        LumoraLogger.Debug($"BlinkDriver: wrote {guessed.Count} guessed lid shape(s) into its rows");
    }

    // PairWhenTracked, a mesh holding both kinds of row lets the kind this case doesnt use rest
    private bool RestsThisWay(SkinnedMeshRenderer mesh, int side)
    {
        bool both = false, left = false, right = false;
        for (int i = 0; i < LidShapeNames.Count && i < LidShapeMeshes.Count; i++)
        {
            if (!ReferenceEquals(LidShapeMeshes[i], mesh) || string.IsNullOrEmpty(LidShapeNames[i]))
                continue;
            int s = i < LidShapeSides.Count ? LidShapeSides[i] : -1;
            if (s == 0)
                left = true;
            else if (s == 1)
                right = true;
            else
                both = true;
        }
        if (!both || !left || !right)
            return false;
        bool isBoth = side != 0 && side != 1;
        return _lidsForTracker ? isBoth : !isBoth;
    }

    // per kind the plainest name, a mood variant like "Blink Happy" has no side and would count as both eyes
    // a combined shape still wins when as plain as the pair, except for a tracker since only the pair can wink -xlinka
    private void FindByName(List<(SkinnedMeshRenderer Renderer, int Index, int Side)>? guessed, ref bool pairWhenTracked)
    {
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            int combined = -1, left = -1, right = -1;
            int combinedExtra = int.MaxValue, leftExtra = int.MaxValue, rightExtra = int.MaxValue;
            string combinedName = "", leftName = "", rightName = "";
            for (int i = 0; i < renderer.BlendShapeCount; i++)
            {
                var name = renderer.BlendShapeName(i);
                // a shape a builder drives is theirs, a sleep pose on the combined shape leaves the pair to blink
                if (string.IsNullOrEmpty(name) || !IsBlinkName(name.ToLowerInvariant()) || renderer.IsShapeDriven(i))
                    continue;
                var lower = name.ToLowerInvariant();
                int extra = ExtraWords(lower);
                switch (FaceShapes.Side(lower))
                {
                    case 0: if (Plainer(extra, lower, leftExtra, leftName)) { left = i; leftExtra = extra; leftName = lower; } break;
                    case 1: if (Plainer(extra, lower, rightExtra, rightName)) { right = i; rightExtra = extra; rightName = lower; } break;
                    default: if (Plainer(extra, lower, combinedExtra, combinedName)) { combined = i; combinedExtra = extra; combinedName = lower; } break;
                }
            }

            bool pair = left >= 0 && right >= 0;
            bool combinedUntracked = combined >= 0 && (!pair || combinedExtra <= System.Math.Max(leftExtra, rightExtra));
            bool combinedTracked = combined >= 0 && !pair;
            if (_lidsForTracker ? combinedTracked : combinedUntracked)
            {
                TryClaimTarget(renderer, combined, -1);
            }
            else
            {
                if (left >= 0) TryClaimTarget(renderer, left, 0);
                if (right >= 0) TryClaimTarget(renderer, right, 1);
            }

            if (guessed == null)
                continue;
            if (combinedUntracked)
                guessed.Add((renderer, combined, -1));
            if (!combinedUntracked || !combinedTracked)
            {
                if (left >= 0) guessed.Add((renderer, left, 0));
                if (right >= 0) guessed.Add((renderer, right, 1));
            }
            pairWhenTracked |= combinedUntracked != combinedTracked;
        }
    }

    // shape order changes between imports, why not, ties go by name so both eyes land in the same set
    private static bool Plainer(int extra, string name, int than, string thanName)
        => extra != than ? extra < than : string.CompareOrdinal(name, thanName) < 0;

    private static readonly string[] BlinkWords =
        { "eyes_closed", "eyesclosed", "eye_closed", "eyeclosed", "eye_close", "eyeclose", "eyeblink", "blink", "まばたき" };

    private static readonly HashSet<string> PlainWords = new(StringComparer.Ordinal) { "l", "r", "eye", "eyes", "vrc", "both" };

    // letters left in a blink shape name after removing the blink word, side and usual prefixes
    private static int ExtraWords(string lower)
    {
        foreach (var word in BlinkWords)
        {
            int at = lower.IndexOf(word, StringComparison.Ordinal);
            if (at >= 0)
            {
                lower = lower.Remove(at, word.Length);
                break;
            }
        }
        lower = lower.Replace("left", " ").Replace("right", " ");
        int extra = 0, start = -1;
        for (int i = 0; i <= lower.Length; i++)
        {
            bool letter = i < lower.Length && char.IsLetter(lower[i]);
            if (letter && start < 0)
                start = i;
            else if (!letter && start >= 0)
            {
                if (!PlainWords.Contains(lower.Substring(start, i - start)))
                    extra += i - start;
                start = -1;
            }
        }
        return extra;
    }

    // whole segments only via FaceShapes.HasToken, "eye_close" isnt the start of "eye_closeup_glint"
    private static bool IsBlinkName(string lower) => FaceShapes.HasAnyToken(lower, BlinkKeywords);

    private void TryClaimTarget(SkinnedMeshRenderer renderer, int index, int side) => TryClaimTarget(renderer, index, side, new float2(0f, 1f));

    private void TryClaimTarget(SkinnedMeshRenderer renderer, int index, int side, float2 state)
    {
        if (renderer.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityBlink))
            _targets.Add((renderer, index, side, state));
    }

    private void TryClaimLook(SkinnedMeshRenderer? renderer, string? name, bool up)
    {
        int index = FaceShapes.Find(renderer, name);
        if (index >= 0 && renderer!.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityBlink))
            _lookTargets.Add((renderer, index, up));
    }
}
