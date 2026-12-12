// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar/Face")]
public sealed class MouthExpressionDriver : Component, IFaceDriver
{
    public void FaceShapesChanged()
    {
        _resolved = false;
        _retry = 0f;
    }

    public readonly SyncRef<SkinnedMeshRenderer> ShapeMesh = new();
    public readonly SyncFieldList<string> ShapeNames = new();
    public readonly SyncFieldList<FaceExpression> ShapeExpressions = new();
    public readonly SyncFieldList<float2> ShapeRanges = new();
    public readonly Sync<bool> ExactShapes = new();
    public readonly Sync<float> StrengthMultiplier;
    // appended, older saves stop above here
    // one row per shape, mesh + name + the tracker channel moving it, claimed under the named rows. empty with
    // ExactShapes off, the wearer's machine guesses by name and writes the guess here, then the rows are the mapping.
    // channels past CheekPuff only take their shape while a tracker is live -xlinka
    public readonly SyncRefList<SkinnedMeshRenderer> ChannelMeshes = new();
    public readonly SyncFieldList<string> ChannelShapes = new();
    public readonly SyncFieldList<MouthShape> Channels = new();

    // indexed in MouthShape order, whole-segment matches (FaceShapes.HasToken)
    private static readonly string[][] Keywords =
    {
        new[] { "jawopen", "jaw_open", "mouthopen", "mouth_open" }, // JawOpen
        new[] { "jawleft", "jaw_left" },                            // JawLeft
        new[] { "jawright", "jaw_right" },                          // JawRight
        new[] { "jawforward", "jaw_forward" },                      // JawForward
        new[] { "pucker", "mouthpucker", "pout" },                  // MouthPucker
        // a bare "stretch" would grab any stretched body part like a belly or tail slider and pin it at rest
        new[] { "mouthwide", "mouthstretch", "mouth_stretch", "lipstretch", "lip_stretch" }, // MouthWide
        // vendor lip set uses Mouth_Upper_UpLeft and Mouth_Lower_DownLeft, the unified set's smile is MouthCornerPull
        // without these the tracker's lips and smile reach nothing on those avatars
        new[] { "smileleft", "mouthsmileleft", "smile_l", "cornerpullleft" },   // SmileLeft
        new[] { "smileright", "mouthsmileright", "smile_r", "cornerpullright" }, // SmileRight
        new[] { "frownleft", "mouthfrownleft", "sad_l", "sadleft" },             // FrownLeft
        new[] { "frownright", "mouthfrownright", "sad_r", "sadright" },          // FrownRight
        new[] { "upperup", "mouthupperup", "upperlipup", "upper_up" },           // UpperUp
        new[] { "lowerdown", "mouthlowerdown", "lowerlipdown", "lower_down" },   // LowerDown
        new[] { "cheekpuff", "cheek_puff" },                        // CheekPuff
        // tongue not claimed by name, pinned at weight 0 it fucking pops out on avatars not authored neutral at
        // morph-0
        // named tongue shapes go through the named list -xlinka
    };

    // remaining tracker channels under the names avatars use, the camel case blend shape set, the unified set, the
    // vendor lip set
    // only claimed while a tracker is live, an untracked avatar keeps every shape as authored
    // checked first so a sided shape reaches its own channel not the average -xlinka
    private static readonly (MouthShape Shape, string[] Tokens)[] TrackedKeywords =
    {
        (MouthShape.UpperUpLeft, new[] { "mouthupperupleft", "upperlipupleft", "mouth_upper_upleft" }),
        (MouthShape.UpperUpRight, new[] { "mouthupperupright", "upperlipupright", "mouth_upper_upright" }),
        (MouthShape.LowerDownLeft, new[] { "mouthlowerdownleft", "lowerlipdownleft", "mouth_lower_downleft" }),
        (MouthShape.LowerDownRight, new[] { "mouthlowerdownright", "lowerlipdownright", "mouth_lower_downright" }),
        (MouthShape.CheekPuffLeft, new[] { "cheekpuffleft", "cheek_puff_left" }),
        (MouthShape.CheekPuffRight, new[] { "cheekpuffright", "cheek_puff_right" }),
        (MouthShape.CheekSuck, new[] { "cheeksuck", "cheek_suck" }),
        (MouthShape.UpperLipInside, new[] { "mouthrollupper", "lipsuckupper", "mouth_upper_inside" }),
        (MouthShape.LowerLipInside, new[] { "mouthrolllower", "lipsucklower", "mouth_lower_inside" }),
        (MouthShape.UpperLipOverturn, new[] { "mouthfunnel", "lipfunnelupper", "mouth_upper_overturn" }),
        (MouthShape.LowerLipOverturn, new[] { "lipfunnellower", "mouth_lower_overturn" }),
        (MouthShape.LowerLipOverlay, new[] { "mouthshruglower", "mouthraiserlower", "mouth_lower_overlay" }),
        (MouthShape.UpperLipShrug, new[] { "mouthshrugupper", "mouthraiserupper" }),
        (MouthShape.MouthClosed, new[] { "mouthclose", "mouthclosed", "mouth_close", "mouth_closed" }),
        (MouthShape.UpperLipLeft, new[] { "mouthleft", "mouthupperleft", "mouth_upper_left" }),
        (MouthShape.UpperLipRight, new[] { "mouthright", "mouthupperright", "mouth_upper_right" }),
        (MouthShape.LowerLipLeft, new[] { "mouthlowerleft", "mouth_lower_left" }),
        (MouthShape.LowerLipRight, new[] { "mouthlowerright", "mouth_lower_right" }),
        (MouthShape.DimpleLeft, new[] { "dimpleleft" }),
        (MouthShape.DimpleRight, new[] { "dimpleright" }),
        (MouthShape.PressLeft, new[] { "mouthpressleft" }),
        (MouthShape.PressRight, new[] { "mouthpressright" }),
        (MouthShape.NoseSneerLeft, new[] { "nosesneerleft" }),
        (MouthShape.NoseSneerRight, new[] { "nosesneerright" }),
        (MouthShape.TongueExtend, new[] { "tonguelongstep2", "tongue_longstep2" }),
        (MouthShape.TongueOut, new[] { "tongueout", "tongue_out", "tonguelongstep1", "tongue_longstep1" }),
        (MouthShape.TongueUpLeft, new[] { "tongueupleft", "tongue_upleft" }),
        (MouthShape.TongueUpRight, new[] { "tongueupright", "tongue_upright" }),
        (MouthShape.TongueDownLeft, new[] { "tonguedownleft", "tongue_downleft" }),
        (MouthShape.TongueDownRight, new[] { "tonguedownright", "tongue_downright" }),
        (MouthShape.TongueUp, new[] { "tongueup", "tongue_up" }),
        (MouthShape.TongueDown, new[] { "tonguedown", "tongue_down" }),
        (MouthShape.TongueLeft, new[] { "tongueleft", "tongue_left" }),
        (MouthShape.TongueRight, new[] { "tongueright", "tongue_right" }),
        (MouthShape.TongueRoll, new[] { "tongueroll", "tongue_roll" }),
    };

    // a tracker sends the plain channel and both sides together, per mesh use the pair or the plain one, never all three
    private static readonly (MouthShape Both, MouthShape Left, MouthShape Right)[] SidedShapes =
    {
        (MouthShape.CheekPuff, MouthShape.CheekPuffLeft, MouthShape.CheekPuffRight),
        (MouthShape.UpperUp, MouthShape.UpperUpLeft, MouthShape.UpperUpRight),
        (MouthShape.LowerDown, MouthShape.LowerDownLeft, MouthShape.LowerDownRight),
    };

    private static readonly string[] MouthWords = { "mouth", "lip", "jaw", "tongue", "cheek", "nose" };

    private readonly List<(SkinnedMeshRenderer Renderer, int Index, MouthShape Shape)> _targets = new();
    private readonly List<(SkinnedMeshRenderer Renderer, int Index, FaceExpression Expression, float2 Range)> _named = new();
    private bool _resolved;
    private float _retry;
    private MouthStreamManager? _mouth;
    private EyeStreamManager? _eyes;
    private bool _tracking;
    private bool _hasJaw;
    // the avatar has its own lips-together shape, so JawOpen can be the whole jaw
    private bool _hasClosed;
    private int _shapesSeen;
    private bool _fillWaits;
    private readonly AvatarFaceWearer _wearer = new();

    // live tracker plus the avatars own jaw shape, voice shapes on top would open the mouth twice
    public bool TrackerOwnsMouth => _tracking && _hasJaw;

    public MouthExpressionDriver()
    {
        StrengthMultiplier = new Sync<float>(this, 1f);
        ShapeMesh.OnTargetChange += _ => FaceShapesChanged();
        ExactShapes.Changed += _ => FaceShapesChanged();
        FaceMappingChanges.Watch(ShapeNames, FaceShapesChanged);
        FaceMappingChanges.Watch(ShapeExpressions, FaceShapesChanged);
        FaceMappingChanges.Watch(ShapeRanges, FaceShapesChanged);
        ChannelMeshes.OnChanged += _ => FaceShapesChanged();
        FaceMappingChanges.Watch(ChannelShapes, FaceShapesChanged);
        FaceMappingChanges.Watch(Channels, FaceShapesChanged);
    }

    // clears the channel rows and switches ExactShapes off, the wearer's machine guesses again on its next pass and
    // fills them. named rows are kept, guesses go around them
    [SyncMethod]
    public void GuessShapes()
    {
        ClearChannelRows();
        ExactShapes.Value = false;
    }

    private void ClearChannelRows()
    {
        ChannelMeshes.Clear();
        ChannelShapes.Clear();
        Channels.Clear();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (_wearer.Update(Slot))
            Release();
        var wearer = _wearer.Current;
        if (wearer == null)
            return;

        if (_mouth != null && _mouth.IsDestroyed)
            _mouth = null;
        _mouth ??= wearer.GetRegisteredComponent<MouthStreamManager>();
        bool tracking = _mouth != null && _mouth.IsTracking;
        if (tracking != _tracking)
        {
            var mouth = _mouth;
            Release();
            _mouth = mouth;
            _tracking = tracking;
        }
        if (_eyes != null && _eyes.IsDestroyed)
            _eyes = null;
        _eyes ??= wearer.GetRegisteredComponent<EyeStreamManager>();

        // shapes come with the mesh, on another user's avatar the mesh lands after the first scan
        _retry -= delta;
        if (_retry <= 0f)
        {
            _retry = 1f;
            if (!_resolved || CountShapes() != _shapesSeen || (_fillWaits && FaceShapeFill.ShapesIn(Slot)))
                ResolveTargets();
        }
        if (_targets.Count == 0 && _named.Count == 0)
            return;

        float strength = StrengthMultiplier.Value;

        for (int i = 0; i < _named.Count; i++)
        {
            var (renderer, index, expression, range) = _named[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false;
                _retry = 0f;
                return;
            }
            // untracked, every named shape rests at 0, even one whose range puts a sideways expressions middle elsewhere
            bool trackedExpression = FaceExpressionValues.IsEye(expression) ? _eyes is { IsTracking: true } : _tracking;
            float value = expression == FaceExpression.MouthClosed && !_hasJaw ? 0f : System.Math.Clamp(Evaluate(expression), 0f, 1f);
            renderer.DriveBlendShapeWeight(index, trackedExpression ? (range.x + (range.y - range.x) * value) * strength : 0f);
        }

        for (int i = 0; i < _targets.Count; i++)
        {
            var (renderer, index, shape) = _targets[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false; // mesh gone or a higher-priority driver took the shape, rescan
                _retry = 0f;
                return;
            }

            renderer.DriveBlendShapeWeight(index, Channel(shape) * strength);
        }
    }

    // 0..1, 0 while untracked
    private float Channel(MouthShape shape)
    {
        if (!_tracking)
            return 0f;
        return shape switch
        {
            MouthShape.JawOpen when !_hasClosed => FaceExpressionValues.LipGap(_mouth),
            // a closing shape alone with no open shape to close over just pulls the lips in
            MouthShape.MouthClosed => _hasJaw ? FaceExpressionValues.Mouth(_mouth, FaceExpression.MouthClosed, true) : 0f,
            _ => System.Math.Clamp(_mouth!.GetWeight(shape), 0f, 1f),
        };
    }

    private float Evaluate(FaceExpression expression) => FaceExpressionValues.IsEye(expression)
        ? FaceExpressionValues.Eye(_eyes, expression) : FaceExpressionValues.Mouth(_mouth, expression, _hasClosed);

    private void Release()
    {
        ReleaseClaims();
        _resolved = false;
        _retry = 0f;
        _mouth = null;
        _eyes = null;
    }

    private void ReleaseClaims()
    {
        foreach (var (renderer, index, _) in _targets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        foreach (var (renderer, index, _, _) in _named)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        _targets.Clear();
        _named.Clear();
        _hasJaw = false;
        _hasClosed = false;
    }

    private int CountShapes()
    {
        int shapes = 0;
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
            shapes += renderer.BlendShapeCount;
        return shapes;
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
        // release last pass's guesses first, or they read as taken by a name and get lost
        ReleaseClaims();

        // named shape on a mesh whose shapes havent loaded yet, retry shortly
        bool missing = false;
        var mesh = ShapeMesh.Target;
        if (mesh != null && !mesh.IsDestroyed)
        {
            for (int i = 0; i < ShapeNames.Count && i < ShapeExpressions.Count; i++)
            {
                var shape = ShapeNames[i];
                if (string.IsNullOrEmpty(shape))
                    continue;
                int index = mesh.GetBlendShapeIndex(shape);
                if (index < 0 && mesh.BlendShapeCount == 0)
                    missing = true;
                var range = i < ShapeRanges.Count ? ShapeRanges[i] : new float2(0f, 1f);
                if (index >= 0 && mesh.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityNamedExpression))
                {
                    _named.Add((mesh, index, ShapeExpressions[i], range));
                    _hasJaw |= ShapeExpressions[i] == FaceExpression.JawOpen;
                    _hasClosed |= ShapeExpressions[i] == FaceExpression.MouthClosed;
                }
            }
        }

        // channel rows, the same claim, priority and weight a guess for that channel gets
        for (int i = 0; i < ChannelShapes.Count && i < ChannelMeshes.Count && i < Channels.Count; i++)
        {
            var rowMesh = ChannelMeshes[i];
            var shape = ChannelShapes[i];
            var channel = Channels[i];
            if (rowMesh == null || rowMesh.IsDestroyed || string.IsNullOrEmpty(shape) || (uint)channel >= (uint)MouthDevice.ShapeCount)
                continue;
            // the guess only reads these names with a tracker live, untracked the avatar keeps those shapes as authored
            if (!_tracking && !IsBaseChannel(channel))
                continue;
            int index = rowMesh.GetBlendShapeIndex(shape);
            if (index < 0)
            {
                missing |= rowMesh.BlendShapeCount == 0;
                continue;
            }
            Claim(rowMesh, index, channel);
        }
        _retry = 1f;
        _fillWaits = false;

        // only a driver with no channel rows fills, named rows dont stop it since the guess goes around them
        List<(SkinnedMeshRenderer Renderer, int Index, MouthShape Channel)>? guessed = null;
        if (!ExactShapes.Value)
        {
            if (ChannelShapes.Count == 0 && FaceShapeFill.Writes(_wearer.Current))
                guessed = new List<(SkinnedMeshRenderer, int, MouthShape)>();
            FindByName(guessed);
        }
        _shapesSeen = CountShapes();
        _resolved = !missing;
        if (_targets.Count + _named.Count > 0)
            LumoraLogger.Debug($"MouthExpressionDriver: resolved {_named.Count} named and {_targets.Count} guessed mouth blendshape target(s)");
        if (guessed != null)
            Fill(guessed);
    }

    // written from the tracker guess whatever this machine is doing now. untracked the base channels still take their
    // shapes and the rest wait for a tracker, so tracked or not the face moves as the guess did -xlinka
    private void Fill(List<(SkinnedMeshRenderer Renderer, int Index, MouthShape Channel)> guessed)
    {
        if (!FaceShapeFill.ShapesIn(Slot))
        {
            _fillWaits = true;
            return;
        }
        if (guessed.Count == 0)
            return;
        foreach (var shape in guessed)
        {
            if (!FaceShapeFill.Nameable(shape.Renderer, shape.Index))
                return;
        }

        ClearChannelRows();
        foreach (var (renderer, index, channel) in guessed)
        {
            ChannelMeshes.Add(renderer);
            ChannelShapes.Add(renderer.BlendShapeName(index));
            Channels.Add(channel);
        }
        ExactShapes.Value = true;
        LumoraLogger.Debug($"MouthExpressionDriver: wrote {guessed.Count} guessed mouth shape(s) into its channel rows");
    }

    // the channels Keywords covers, guessed tracked or not
    private static bool IsBaseChannel(MouthShape channel) => (uint)channel < (uint)Keywords.Length;

    private void FindByName(List<(SkinnedMeshRenderer Renderer, int Index, MouthShape Channel)>? guessed)
    {
        // per mesh, so a teeth mesh's own JawOpen still moves with the body's
        var found = new Dictionary<MouthShape, List<(int Index, string Lower, bool Listed)>>();
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            // the rows get the tracker guess, worked out before this mesh's claims so a guess here never reads as listed
            if (guessed != null && !_tracking)
            {
                Candidates(renderer, true, found);
                foreach (var (channel, shapes) in found)
                    foreach (int index in FaceShapes.KeepPlainest(shapes, MouthWords))
                        guessed.Add((renderer, index, channel));
            }

            Candidates(renderer, _tracking, found);
            foreach (var (channel, shapes) in found)
            {
                foreach (int index in FaceShapes.KeepPlainest(shapes, MouthWords))
                {
                    if (_tracking)
                        guessed?.Add((renderer, index, channel));
                    Claim(renderer, index, channel);
                }
            }
        }
    }

    private void Candidates(SkinnedMeshRenderer renderer, bool tracked, Dictionary<MouthShape, List<(int Index, string Lower, bool Listed)>> found)
    {
        found.Clear();
        for (int i = 0; i < renderer.BlendShapeCount; i++)
        {
            var name = renderer.BlendShapeName(i);
            if (string.IsNullOrEmpty(name) || renderer.IsShapeDriven(i))
                continue;
            var lower = name.ToLowerInvariant();
            if (!TryChannel(lower, tracked, out var channel))
                continue;
            if (!found.TryGetValue(channel, out var shapes))
                found[channel] = shapes = new List<(int, string, bool)>();
            shapes.Add((i, lower, renderer.OwnsBlendShape(i, this)));
        }

        foreach (var (both, left, right) in SidedShapes)
        {
            if (found.ContainsKey(left) && found.ContainsKey(right))
                found.Remove(both);
            else if (found.ContainsKey(both))
            {
                found.Remove(left);
                found.Remove(right);
            }
        }

        // MouthLeft moves the whole mouth, the upper lip channel prefers a shape for the upper lip itself
        foreach (var channel in new[] { MouthShape.UpperLipLeft, MouthShape.UpperLipRight })
        {
            if (found.TryGetValue(channel, out var lips) && lips.Exists(static s => s.Lower.Contains("upper")))
                lips.RemoveAll(static s => !s.Lower.Contains("upper"));
        }
    }

    private static bool TryChannel(string lower, bool tracked, out MouthShape channel)
    {
        channel = default;
        // eyeLowerDown and EyeSmileLeft contain mouth words but belong to the lids ffs
        if (lower.Contains("eye") || lower.Contains("brow"))
            return false;
        if (tracked)
        {
            foreach (var (shape, tokens) in TrackedKeywords)
            {
                if (!FaceShapes.HasAnyToken(lower, tokens))
                    continue;
                channel = shape;
                return true;
            }
        }
        for (int s = 0; s < Keywords.Length; s++)
        {
            if (!FaceShapes.HasAnyToken(lower, Keywords[s]))
                continue;
            channel = (MouthShape)s;
            return true;
        }
        return false;
    }

    // lowest priority, only take shapes blink/viseme havent claimed so the catch-all mapping never fights a specific driver
    private void Claim(SkinnedMeshRenderer renderer, int index, MouthShape shape)
    {
        if (!renderer.ClaimBlendShape(index, this, SkinnedMeshRenderer.BlendShapePriorityExpression))
            return;
        _targets.Add((renderer, index, shape));
        _hasJaw |= shape == MouthShape.JawOpen;
        _hasClosed |= shape == MouthShape.MouthClosed;
    }
}
