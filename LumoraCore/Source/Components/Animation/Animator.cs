// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Assets.Animation;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// version 1 = Playback member. a file stamping nothing is the loose-member shape and TypeMigrations rewrites it
[SaveTypeVersion(1)]
[ComponentCategory("Animation")]
public class Animator : Component, ICustomInspectorUI, IPlayable, IInspectorActionContextHandler
{
    public readonly AssetRef<AnimationAsset> Clip;

    public readonly SyncPlayback Playback;

    // one entry per bound channel
    public readonly SyncList<AnimationBinding> Bindings;

    public readonly SyncRefList<IField<bool>> Switches;

    private readonly List<ITrackBinder> _binders = new();
    private bool _bindersValid;
    private int _boundCount;
    private int _unboundCount;

    // clip instance the binder table was built against
    // the asset behind Clip can be swapped without the REF changing on URL moves or asset reloads, a ref-change event
    // alone leaves binders on a dead clips tracks. sneaky shit
    private AnimationClip? _boundClip;

    // joining peer gets binding elements before target refs resolve so rebuild retries
    // not every frame though, a permanently gone target would rebuild the table and allocate forever -xlinka
    private int _retryCountdown;
    private const int RetryFrames = 30;

    public Animator()
    {
        Clip = new AssetRef<AnimationAsset>(this);
        Playback = new SyncPlayback();
        Bindings = new SyncList<AnimationBinding>();
        Switches = new SyncRefList<IField<bool>>(this);
    }

    public AnimationClip? CurrentClip => Clip.Asset?.Clip;

    // seconds, 0 with no clip
    public float Duration => CurrentClip?.Duration ?? 0f;

    public int BoundTrackCount => _boundCount;

    // target destroyed, or never bound
    public int UnboundTrackCount => _unboundCount;

    // wrapped into the clip
    public float Position
    {
        get => Playback.Position;
        set => Playback.Seek(value);
    }

    public float RawPosition => Playback.RawPosition;

    public bool IsFinished => Playback.IsFinished;

    public PlaybackLoopMode WrapMode
    {
        get => Playback.LoopMode;
        set => Playback.LoopMode = value;
    }

    // negative plays backwards
    public float Speed
    {
        get => Playback.Speed;
        set => Playback.Speed = value;
    }

    // TRANSPORT SEAM
    // explicit interface wins, public Play resumes and interface Play starts from the top like Restart -xlinka
    double IPlayable.ClipLength => Duration;

    bool IPlayable.IsStreaming => false;

    bool IPlayable.IsPlaying => Playback.IsPlaying;

    float IPlayable.NormalizedPosition
    {
        get => Playback.NormalizedPosition;
        set => Playback.NormalizedPosition = value;
    }

    bool IPlayable.Loop
    {
        get => Playback.LoopMode != PlaybackLoopMode.Once;
        set => Playback.LoopMode = value ? PlaybackLoopMode.Loop : PlaybackLoopMode.Once;
    }

    void IPlayable.Play() => Playback.Play();

    void IPlayable.Resume() => Playback.Resume();

    [SyncMethod]
    public void Play() => Playback.Resume();

    [SyncMethod]
    public void Pause() => Playback.Pause();

    [SyncMethod]
    public void Stop() => Playback.Stop();

    [SyncMethod]
    public void Restart() => Playback.Play();

    [SyncMethod]
    public void TogglePlayback() => Playback.TogglePlayback();

    public override void OnAwake()
    {
        base.OnAwake();

        // both binder table inputs replicate, every peer rebuilds the same table without sending it
        Clip.OnValueChange += _ => _bindersValid = false;
        Bindings.ElementsAdded += (_, _, _) => _bindersValid = false;
        Bindings.ElementsRemoved += (_, _, _) => _bindersValid = false;
    }

    // switched off it stops writing, held values are left for users to change
    private bool IsIdle() => !Enabled.Value || Slot == null || !Slot.IsActive;

    public override void OnChanges()
    {
        base.OnChanges();
        for (int i = 0; i < Bindings.Count; i++)
        {
            if (Bindings[i] is { } binding)
                binding.Target.Idle ??= IsIdle;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var clip = CurrentClip;
        if (clip == null || clip.TrackCount == 0)
        {
            Playback.Length = -1f;
            return;
        }

        // pushed every frame not on a clip-changed event, the asset can rebuild in place when an import finishes or
        // reloads without the ref moving
        // a stale length silently wraps every sample to the wrong frame, fun
        Playback.Length = clip.Duration;

        // new clip instance invalidates the table even if the ref didn't move
        if (!ReferenceEquals(clip, _boundClip))
        {
            _bindersValid = false;
        }

        if (!_bindersValid || (_unboundCount > 0 && --_retryCountdown <= 0))
        {
            RebuildBinders(clip);
        }
        if (_binders.Count == 0)
        {
            return;
        }

        if (Switches.Count > 0 && !AnySwitchOn())
        {
            for (int i = 0; i < _binders.Count; i++)
            {
                _binders[i].ApplyRest();
            }
            return;
        }

        float time = Playback.Position;
        for (int i = 0; i < _binders.Count; i++)
        {
            _binders[i].Apply(time);
        }
    }

    private bool AnySwitchOn()
    {
        for (int i = 0; i < Switches.Count; i++)
        {
            if (Switches[i] is { } field && field.Value)
            {
                return true;
            }
        }
        return false;
    }

    // LEGACY SAVES
    // saves may name five loose playback members and Worker.Load only walks existing members so read them here
    // the saved anchor isnt carried, its clock moved on while on disk and the clip would fast-forward -xlinka
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);

        if (node is not DataTreeDictionary dictionary || dictionary.TryGetNode("Playback") != null)
        {
            return;
        }

        var positionNode = dictionary.TryGetNode("AnchorPosition");
        var playingNode = dictionary.TryGetNode("Playing");
        if (positionNode == null && playingNode == null)
        {
            return;
        }

        Playback.SetLoadedState(
            dictionary.ExtractOrDefault("Playing", false),
            SyncPlayback.ParseLoopMode(dictionary.TryGetNode("WrapMode"), PlaybackLoopMode.Loop),
            dictionary.ExtractOrDefault("AnchorPosition", 0f),
            dictionary.ExtractOrDefault("Speed", 1f));
    }

    // RIGGED AVATARS

    // on a rigged avatar the IK and hand poser own the bones. an Animator holding one, paused or playing, freezes the
    // fingers
    // and stamps its clip frame over every bone it names, ffs. switched off its drives go idle and the clip stays for
    // the next enable -xlinka
    public static int StandDownOnRig(Slot avatarRoot)
    {
        if (avatarRoot == null || avatarRoot.IsDestroyed)
            return 0;
        if (OwnParts.Component<Avatar.AvatarIK>(avatarRoot) == null && OwnParts.Component<Avatar.QuadrupedIK>(avatarRoot) == null)
            return 0;
        var rig = OwnParts.Component<Avatar.HumanoidRig>(avatarRoot);
        if (rig == null)
            return 0;

        var fields = new HashSet<IField>();
        foreach (var entry in rig.Bones)
        {
            var bone = entry.Value?.Target;
            if (bone == null || bone.IsDestroyed)
                continue;
            fields.Add(bone.LocalRotation);
            fields.Add(bone.LocalPosition);
            fields.Add(bone.LocalScale);
        }
        if (fields.Count == 0)
            return 0;

        int off = 0;
        foreach (var animator in OwnParts.Components<Animator>(avatarRoot))
        {
            if (animator == null || animator.IsDestroyed || !animator.Enabled.Value || !animator.Holds(fields))
                continue;
            animator.Enabled.Value = false;
            off++;
            LumoraLogger.Log($"Animator: switched off on '{animator.Slot.SlotName.Value}', it held bones of the rig on '{rig.Slot.SlotName.Value}'");
        }
        return off;
    }

    private bool Holds(HashSet<IField> fields)
    {
        for (int i = 0; i < Bindings.Count; i++)
        {
            if (Bindings[i]?.Target.Target is { } field && fields.Contains(field))
                return true;
        }
        return false;
    }

    // BINDING

    public int AutoBind(Slot root)
    {
        var clip = CurrentClip;
        if (clip == null)
        {
            LumoraLogger.Warn("Animator.AutoBind: clip is not loaded yet; nothing to bind");
            return 0;
        }
        return AutoBind(root, clip);
    }

    // bindings are track-index based, so still match once the clip arrives via Clip
    public int AutoBind(Slot root, AnimationClip clip)
    {
        if (root == null)
        {
            LumoraLogger.Warn("Animator.AutoBind: null root");
            return 0;
        }
        if (clip == null)
        {
            LumoraLogger.Warn("Animator.AutoBind: null clip");
            return 0;
        }

        Bindings.Clear();

        // one name sweep for every track. per-track FindChild is O(tracks * slots), tens of thousands of walks on a full-body clip
        var byName = new Dictionary<string, Slot>(StringComparer.Ordinal);
        IndexSubtree(root, byName);

        int bound = 0;
        for (int i = 0; i < clip.TrackCount; i++)
        {
            var track = clip[i];
            if (!byName.TryGetValue(track.Node, out var slot))
            {
                continue;
            }

            var field = ResolveProperty(slot, track.Property);
            if (field == null || field.ValueType != track.ValueType)
            {
                continue;
            }

            if (field.IsDriven)
            {
                continue;
            }

            var binding = Bindings.Add();
            binding.TrackIndex.Value = i;
            binding.Target.DriveTarget(field);
            bound++;
        }

        _bindersValid = false;
        LumoraLogger.Debug($"Animator.AutoBind: bound {bound}/{clip.TrackCount} tracks under '{root.SlotName.Value}'");
        return bound;
    }

    private static void IndexSubtree(Slot slot, Dictionary<string, Slot> byName)
    {
        if (slot == null)
        {
            return;
        }
        // first wins, same as the model importer with duplicate node names
        var name = slot.SlotName.Value;
        if (!string.IsNullOrEmpty(name) && !byName.ContainsKey(name))
        {
            byName[name] = slot;
        }
        foreach (var child in slot.Children)
        {
            IndexSubtree(child, byName);
        }
    }

    // recognized forms = Position/Rotation/Scale for transform, BlendShape.<name> for skinned renderer weight,
    // <Component>.<Member>, or a bare slot member name
    public static IField? ResolveProperty(Slot slot, string property)
    {
        if (slot == null || string.IsNullOrEmpty(property))
        {
            return null;
        }

        switch (property)
        {
            case "Position":
                return slot.LocalPosition;
            case "Rotation":
                return slot.LocalRotation;
            case "Scale":
                return slot.LocalScale;
        }

        int dot = property.IndexOf('.');
        if (dot <= 0 || dot >= property.Length - 1)
        {
            return slot.TryGetField(property);
        }

        string head = property.Substring(0, dot);
        string tail = property.Substring(dot + 1);

        if (head == "BlendShape")
        {
            var renderer = slot.GetComponent<SkinnedMeshRenderer>();
            if (renderer == null)
            {
                return null;
            }
            int index = renderer.GetBlendShapeIndex(tail);
            if (index < 0 || index >= renderer.BlendShapeWeights.Count)
            {
                return null;
            }
            return renderer.BlendShapeWeights.GetElement(index);
        }

        foreach (var component in slot.Components)
        {
            if (component != null && component.GetType().Name == head)
            {
                return component.TryGetField(tail);
            }
        }
        // a clip saved before a component was renamed still names it the old way, its members answer to their old
        // names through TryGetField -xlinka
        foreach (var component in slot.Components)
        {
            if (component != null && WasNamed(component.GetType(), head))
            {
                return component.TryGetField(tail);
            }
        }
        return null;
    }

    private static readonly ConcurrentDictionary<Type, string[]> _oldNames = new();

    private static bool WasNamed(Type type, string name)
    {
        foreach (var old in _oldNames.GetOrAdd(type, OldSimpleNames))
        {
            if (old == name)
            {
                return true;
            }
        }
        return false;
    }

    private static string[] OldSimpleNames(Type type)
    {
        var found = WorkerManager.OldNamesOf(type);
        var names = new string[found.Count];
        for (int i = 0; i < found.Count; i++)
        {
            names[i] = found[i][(found[i].LastIndexOfAny(new[] { '.', '+' }) + 1)..];
        }
        return names;
    }

    private void RebuildBinders(AnimationClip clip)
    {
        _binders.Clear();
        _boundCount = 0;
        _unboundCount = 0;

        for (int i = 0; i < Bindings.Count; i++)
        {
            var binding = Bindings[i];
            if (binding == null)
            {
                continue;
            }

            int trackIndex = binding.TrackIndex.Value;
            if (trackIndex < 0 || trackIndex >= clip.TrackCount)
            {
                _unboundCount++;
                continue;
            }

            var field = binding.Target.Field;
            if (field == null)
            {
                // not granted yet, ref might still be resolving on this peer, or the target is gone
                _unboundCount++;
                continue;
            }

            var binder = CreateBinder(field.ValueType);
            if (binder == null || !binder.Setup(binding, field, clip[trackIndex]))
            {
                _unboundCount++;
                continue;
            }

            _binders.Add(binder);
            _boundCount++;
        }

        _bindersValid = true;
        _boundClip = clip;
        _retryCountdown = RetryFrames;
    }

    // TYPED WRITE PATH
    // per-type binder built once and cached, keeps sampling and writing allocation-free per frame

    private interface ITrackBinder
    {
        bool Setup(AnimationBinding binding, IField field, AnimationTrack track);
        void Apply(float time);
        void ApplyRest();
    }

    private sealed class TrackBinder<T> : ITrackBinder
    {
        private AnyFieldDrive _drive = null!;
        private SyncField<T> _field = null!;
        private IAnimationTrack<T> _track = null!;
        private T _rest = default!;

        public bool Setup(AnimationBinding binding, IField field, AnimationTrack track)
        {
            if (field is not SyncField<T> typedField || track is not IAnimationTrack<T> typedTrack)
            {
                return false;
            }
            _drive = binding.Target;
            _field = typedField;
            _track = typedTrack;
            if (binding.Rest is not T rest)
            {
                rest = typedField.Value;
                binding.Rest = rest;
            }
            _rest = rest;
            return true;
        }

        public void ApplyRest()
        {
            if (_drive.IsLinkValid && !_field.IsDestroyed)
            {
                _field.SetDrivenValueLocal(_rest);
            }
        }

        public void Apply(float time)
        {
            // IsLinkValid stops writes through a refused or released link
            if (!_drive.IsLinkValid || _field.IsDestroyed)
            {
                return;
            }
            if (_track.Evaluate(time, out var value))
            {
                // local only, clip anchor and bindings replicate so every peer computes this itself
                // broadcasting doubles traffic and fights the remote peers own value
                _field.SetDrivenValueLocal(value);
            }
        }
    }

    private static readonly Dictionary<Type, Func<ITrackBinder>> _binderFactories = new();

    private static ITrackBinder? CreateBinder(Type valueType)
    {
        if (valueType == null)
        {
            return null;
        }

        Func<ITrackBinder>? factory;
        lock (_binderFactories)
        {
            if (!_binderFactories.TryGetValue(valueType, out factory))
            {
                if (!AnimationCodecs.IsSupported(valueType))
                {
                    return null;
                }
                var closed = typeof(TrackBinder<>).MakeGenericType(valueType);
                factory = () => (ITrackBinder)Activator.CreateInstance(closed)!;
                _binderFactories[valueType] = factory;
            }
        }
        return factory();
    }

    // INSPECTOR

    public void BuildInspectorBody(UIBuilder ui)
    {
        var clip = CurrentClip;
        if (clip == null)
        {
            AddStatRow(ui, "Inspector.Animator.Clip".AsLocale("Clip"), Clip.Target == null
                ? "Inspector.Animator.NoClip".AsLocale("none assigned")
                : "Inspector.Animator.Loading".AsLocale("loading..."));
            return;
        }

        AddStatRow(ui, "Inspector.Animator.Clip".AsLocale("Clip"),
            string.IsNullOrEmpty(clip.Name) ? "Inspector.Animator.Unnamed".AsLocale("(unnamed)") : clip.Name);
        AddStatRow(ui, "Inspector.Animator.Duration".AsLocale("Duration"), $"{clip.Duration:0.###} s");
        if (clip.Framerate > 0f)
        {
            AddStatRow(ui, "Inspector.Animator.SourceRate".AsLocale("Source rate"), $"{clip.Framerate:0.##} fps");
        }
        AddStatRow(ui, "Inspector.Animator.Tracks".AsLocale("Tracks"), clip.TrackCount.ToString());
        AddStatRow(ui, "Inspector.Animator.Bound".AsLocale("Bound"), "Inspector.Animator.Driving".AsLocale("{0} driving", _boundCount));
        if (_unboundCount > 0)
        {
            AddStatRow(ui, "Inspector.Animator.Unbound".AsLocale("Unbound"),
                "Inspector.Animator.NotResolved".AsLocale("{0} not resolved", _unboundCount));
        }
        AddStatRow(ui, "Inspector.Animator.Position".AsLocale("Position"), $"{Playback.Position:0.###} s");
        AddStatRow(ui, "Inspector.Animator.Loop".AsLocale("Loop"), LoopLabel(Playback.LoopMode));
        AddStatRow(ui, "Inspector.Animator.State".AsLocale("State"), Playback.IsPlaying
            ? "Inspector.Animator.Playing".AsLocale("playing x{0}", Playback.Speed.ToString("0.##"))
            : "Inspector.Animator.Paused".AsLocale("paused"));

        if (Clip.Target is Assets.AnimationProvider)
        {
            InspectorUI.FixedRow(ui.Root, "Curves", InspectorUI.RowHeight, out var row, ui.Root);
            InspectorUI.RelayButton(row, this, "curves", "Inspector.Animator.EditCurves".AsLocale("Edit curves"), 0f);
        }
    }

    private static LocaleText LoopLabel(PlaybackLoopMode mode) => mode switch
    {
        PlaybackLoopMode.Once => "Inspector.Playback.Once".AsLocale("Once"),
        PlaybackLoopMode.Loop => "Inspector.Playback.Loop".AsLocale("Loop"),
        PlaybackLoopMode.PingPong => "Inspector.Playback.PingPong".AsLocale("Ping-pong"),
        _ => mode.ToString(),
    };

    public void HandleInspectorAction(string argument, UIInteractionContext context)
    {
        if (argument == "curves" && Clip.Target is Assets.AnimationProvider provider)
            CurveStudioPanel.Open(provider, null);
    }

    private static void AddStatRow(UIBuilder ui, in LocaleText label, in LocaleText value)
        => InspectorStats.AddRow(ui, label, value);
}
