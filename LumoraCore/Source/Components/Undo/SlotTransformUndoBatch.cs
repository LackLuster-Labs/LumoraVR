// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

public sealed class SlotTransformUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private struct Pose
    {
        public Slot? Parent;
        public float3 Position;
        public floatQ Rotation;
        public float3 Scale;
    }

    private Slot _slot;
    private Pose _before;
    private Pose _after;

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private SlotTransformUndoBatch(Slot slot, LocaleText description)
    {
        _slot = slot;
        LocalizedDescription = description;
        _before = Capture(slot);
    }

    public static SlotTransformUndoBatch? Begin(Slot? slot, LocaleText description)
    {
        if (slot == null || slot.IsDestroyed)
            return null;
        return new SlotTransformUndoBatch(slot, description);
    }

    // null when nothing actually changed, so a no-op action never lands in the history
    public SlotTransformUndoBatch? Commit() => Commit(0f);

    internal SlotTransformUndoBatch? Commit(float tolerance)
    {
        if (_slot.IsDestroyed)
            return null;
        _after = Capture(_slot);
        return PoseEquals(_before, _after, tolerance) ? null : this;
    }

    public bool Undo() => Apply(_before);

    public bool Redo() => Apply(_after);

    public void OnEvicted()
    {
    }

    public bool ReferencesElement(IWorldElement element)
    {
        if (element is not Slot slot)
            return false;
        return UndoTargets.Touches(_slot, slot)
            || UndoTargets.Touches(_before.Parent, slot)
            || UndoTargets.Touches(_after.Parent, slot);
    }

    public void Retarget(UndoForward forward)
    {
        _slot = forward.Live(_slot)!;
        _before.Parent = forward.Live(_before.Parent);
        _after.Parent = forward.Live(_after.Parent);
    }

    private static Pose Capture(Slot slot)
    {
        // A drop can still be waiting for the host to detach it. Redo must never recreate the grip.
        if (Interaction.Grabber.IsHolderSlot(slot.Parent) && slot.World?.RootSlot is { } root)
            return new Pose
            {
                Parent = root,
                Position = root.GlobalPointToLocal(slot.GlobalPosition),
                Rotation = root.GlobalRotationToLocal(slot.GlobalRotation),
                Scale = root.GlobalScaleToLocal(slot.GlobalScale),
            };

        return new Pose
        {
            Parent = slot.Parent,
            Position = slot.LocalPosition.Value,
            Rotation = slot.LocalRotation.Value,
            Scale = slot.LocalScale.Value,
        };
    }

    private static bool PoseEquals(in Pose a, in Pose b, float tolerance)
    {
        if (!ReferenceEquals(a.Parent, b.Parent))
            return false;
        if (tolerance <= 0f)
            return a.Position.Equals(b.Position) && a.Rotation.Equals(b.Rotation) && a.Scale.Equals(b.Scale);

        // reparenting through a rotated/scaled holder adds bloody roundoff even if the hand never moves
        float squared = tolerance * tolerance;
        float sign = floatQ.Dot(a.Rotation, b.Rotation) < 0f ? -1f : 1f;
        var rotationDelta = new float4(a.Rotation.x - sign * b.Rotation.x, a.Rotation.y - sign * b.Rotation.y,
            a.Rotation.z - sign * b.Rotation.z, a.Rotation.w - sign * b.Rotation.w);
        return (a.Position - b.Position).LengthSquared <= squared
            && (a.Scale - b.Scale).LengthSquared <= squared
            && rotationDelta.LengthSquared <= squared;
    }

    private bool Apply(in Pose pose)
    {
        if (_slot == null || _slot.IsDestroyed || UndoTargets.ContainsWornAvatar(_slot))
            return false;
        // root pose and parent are locked, every write below gets swallowed and the step would still report success,
        // moving the cursor past a no-op -xlinka
        if (_slot.IsRootSlot)
            return false;
        if (!UndoTargets.CanRestoreUnder(pose.Parent))
            return false;

        // restore the parent first, local values mean nothing under the wrong one
        if (pose.Parent != null && !ReferenceEquals(_slot.Parent, pose.Parent))
        {
            if (_slot.GrabSurface?.CurrentHolder != null)
                return false;
            _slot.SetParent(pose.Parent);
            if (!ReferenceEquals(_slot.Parent, pose.Parent))
                return false;
        }

        _slot.LocalPosition.Value = pose.Position;
        _slot.LocalRotation.Value = pose.Rotation;
        _slot.LocalScale.Value = pose.Scale;
        return true;
    }
}
