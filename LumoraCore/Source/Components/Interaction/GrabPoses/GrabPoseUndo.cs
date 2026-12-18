// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

// one undo step of the pose editor, tagged with its editor so the editors Undo button stops at its
// own steps. a restored pose is a new object, so steps keep a PoseKey and whatever restores it
// points the key at the new one - xlinka
internal sealed class GrabPoseUndo : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    public sealed class PoseKey
    {
        public GrabPose? Pose;
        // saved values while the pose is deleted, null while it exists
        public object?[]? Kept;
    }

    public sealed class GroupKey
    {
        public GrabPoseGroup? Group;
        public float Blend;
        public GrabPoseFollow Follows;
        public bool Enabled = true;
        public List<PoseKey> Kept = new();
    }

    private static readonly ConditionalWeakTable<GrabPose, PoseKey> Poses = new();
    private static readonly ConditionalWeakTable<GrabPoseGroup, GroupKey> Groups = new();

    private GrabPoses _item;
    private readonly GroupKey? _group;
    private readonly PoseKey? _pose;
    private readonly Func<bool> _undo;
    private readonly Func<bool> _redo;

    public GrabPoseEditor Editor { get; }

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private GrabPoseUndo(GrabPoseEditor editor, LocaleText what, GroupKey? group, PoseKey? pose, Func<bool> undo, Func<bool> redo)
    {
        Editor = editor;
        LocalizedDescription = what;
        _item = editor.Item!;
        _group = group;
        _pose = pose;
        _undo = undo;
        _redo = redo;
    }

    public bool Undo() => _undo();

    public bool Redo() => _redo();

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && _item.Slot is { } own && UndoTargets.Touches(own, slot);

    // called after the whole item was deleted and restored
    public void Retarget(UndoForward forward)
    {
        _item = forward.Live(_item)!;
        if (_pose != null && forward.Live(_pose.Pose) is { } pose && !ReferenceEquals(pose, _pose.Pose))
            Now(_pose, pose);
        if (_group != null && forward.Live(_group.Group) is { } group && !ReferenceEquals(group, _group.Group))
            Now(_group, group);
    }

    public static PoseKey KeyOf(GrabPose pose) => Poses.GetValue(pose, static p => new PoseKey { Pose = p });

    public static GroupKey KeyOf(GrabPoseGroup group) => Groups.GetValue(group, static g => new GroupKey { Group = g });

    private static void Now(PoseKey key, GrabPose pose)
    {
        key.Pose = pose;
        Poses.AddOrUpdate(pose, key);
    }

    private static void Now(GroupKey key, GrabPoseGroup group)
    {
        key.Group = group;
        Groups.AddOrUpdate(group, key);
    }

    public static object?[] Read(GrabPose pose)
    {
        var values = new List<object?>();
        foreach (var field in pose.Fields())
            values.Add(field.BoxedValue);
        return values.ToArray();
    }

    private static void Write(GrabPose pose, object?[] values)
    {
        int i = 0;
        foreach (var field in pose.Fields())
        {
            if (i >= values.Length)
                return;
            if (!Equals(field.BoxedValue, values[i]))
                field.BoxedValue = values[i]!;
            i++;
        }
    }

    // only restores values that changed, so two users editing one pose dont undo each other

    public static GrabPoseUndo? Values(GrabPoseEditor editor, LocaleText what, GrabPose pose, object?[] before)
    {
        var after = Read(pose);
        bool changed = false;
        for (int i = 0; i < before.Length && !changed; i++)
            changed = !Equals(before[i], after[i]);
        if (!changed)
            return null;
        var key = KeyOf(pose);
        return new GrabPoseUndo(editor, what, null, key, () => Put(key, after, before), () => Put(key, before, after));
    }

    private static bool Put(PoseKey key, object?[] from, object?[] to)
    {
        if (key.Pose is not { IsDestroyed: false } pose)
            return false;
        int i = 0;
        foreach (var field in pose.Fields())
        {
            if (!Equals(from[i], to[i]))
                field.BoxedValue = to[i]!;
            i++;
        }
        return true;
    }

    public static GrabPoseUndo Added(GrabPoseEditor editor, LocaleText what, GrabPose pose)
    {
        var key = KeyOf(pose);
        var group = editor.Group is { } open ? KeyOf(open) : null;
        int at = editor.Listed()!.IndexOf(pose);
        GrabPoseUndo step = null!;
        step = new GrabPoseUndo(editor, what, group, key, () => Remove(step, key), () => Insert(step, key, at));
        return step;
    }

    // copies made in one press come and go in one step - xlinka
    public static GrabPoseUndo AddedMany(GrabPoseEditor editor, LocaleText what, List<GrabPose> poses)
    {
        var group = editor.Group is { } open ? KeyOf(open) : null;
        var list = editor.Listed()!;
        var made = new List<(PoseKey Key, int At)>();
        foreach (var pose in poses)
            made.Add((KeyOf(pose), list.IndexOf(pose)));
        GrabPoseUndo step = null!;
        step = new GrabPoseUndo(editor, what, group, made.Count > 0 ? made[0].Key : null, () =>
        {
            bool any = false;
            for (int i = made.Count - 1; i >= 0; i--)
                any |= Remove(step, made[i].Key);
            return any;
        }, () =>
        {
            bool any = false;
            foreach (var (key, at) in made)
                any |= Insert(step, key, at);
            return any;
        });
        return step;
    }

    public static GrabPoseUndo? Removed(GrabPoseEditor editor, LocaleText what, GrabPose pose)
    {
        var key = KeyOf(pose);
        var group = editor.Group is { } open ? KeyOf(open) : null;
        int at = editor.Listed()!.IndexOf(pose);
        GrabPoseUndo step = null!;
        step = new GrabPoseUndo(editor, what, group, key, () => Insert(step, key, at), () => Remove(step, key));
        return Remove(step, key) ? step : null;
    }

    private SyncList<GrabPose>? Home
        => _group != null ? _group.Group is { IsDestroyed: false } group ? group.Steps : null : _item is { IsDestroyed: false } ? _item.Poses : null;

    private static bool Remove(GrabPoseUndo step, PoseKey key)
    {
        if (step.Home is not { } list || key.Pose is not { IsDestroyed: false } pose)
            return false;
        int at = list.IndexOf(pose);
        if (at < 0)
            return false;
        key.Kept = Read(pose);
        list.RemoveAt(at);
        key.Pose = null;
        return true;
    }

    private static bool Insert(GrabPoseUndo step, PoseKey key, int at)
    {
        if (step.Home is not { } list || key.Kept is not { } values)
            return false;
        var pose = at < list.Count ? list.Insert(System.Math.Max(at, 0)) : list.Add();
        Write(pose, values);
        Now(key, pose);
        key.Kept = null;
        return true;
    }

    public static GrabPoseUndo Followed(GrabPoseEditor editor, LocaleText what, GrabPoseGroup group, GrabPoseFollow before)
    {
        var key = KeyOf(group);
        var after = group.Follows.Value;
        return new GrabPoseUndo(editor, what, key, null, () => Put(key, before), () => Put(key, after));
    }

    private static bool Put(GroupKey key, GrabPoseFollow follow)
    {
        if (key.Group is not { IsDestroyed: false } group)
            return false;
        group.Follows.Value = follow;
        return true;
    }

    public static GrabPoseUndo Added(GrabPoseEditor editor, LocaleText what, GrabPoseGroup group)
    {
        var key = KeyOf(group);
        GrabPoseUndo step = null!;
        step = new GrabPoseUndo(editor, what, key, null, () => Remove(key), () => Attach(step, key));
        return step;
    }

    public static GrabPoseUndo? Removed(GrabPoseEditor editor, LocaleText what, GrabPoseGroup group)
    {
        var key = KeyOf(group);
        GrabPoseUndo step = null!;
        step = new GrabPoseUndo(editor, what, key, null, () => Attach(step, key), () => Remove(key));
        return Remove(key) ? step : null;
    }

    private static bool Remove(GroupKey key)
    {
        if (key.Group is not { IsDestroyed: false } group)
            return false;
        key.Blend = group.Blend.Value;
        key.Follows = group.Follows.Value;
        key.Enabled = group.Enabled.Value;
        key.Kept.Clear();
        foreach (var pose in group.Steps)
        {
            var kept = KeyOf(pose);
            kept.Kept = Read(pose);
            kept.Pose = null;
            key.Kept.Add(kept);
        }
        group.Destroy();
        key.Group = null;
        return true;
    }

    private static bool Attach(GrabPoseUndo step, GroupKey key)
    {
        if (step._item is not { IsDestroyed: false } item)
            return false;
        var group = item.Slot.AttachComponent<GrabPoseGroup>();
        group.Blend.Value = key.Blend;
        group.Follows.Value = key.Follows;
        group.Enabled.Value = key.Enabled;
        foreach (var kept in key.Kept)
        {
            var pose = group.Steps.Add();
            if (kept.Kept is { } values)
                Write(pose, values);
            Now(kept, pose);
            kept.Kept = null;
        }
        key.Kept.Clear();
        Now(key, group);
        return true;
    }
}
