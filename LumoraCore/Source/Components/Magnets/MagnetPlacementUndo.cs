// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Magnets;

// before-pose from the grabbables pre-grab parent, by the grabbed event the item is already under the hand -xlinka
public sealed class MagnetPlacementUndo : IUndoBatch, IUndoTargetQuery
{
    private struct Pose
    {
        public Slot? Parent;
        public float3 Position;
        public floatQ Rotation;
        public float3 Scale;
    }

    private readonly Slot _slot;
    private readonly Magnet _magnet;
    private readonly Pose _before;
    private readonly MagnetSocket? _socketBefore;
    private Pose _after;
    private MagnetSocket? _socketAfter;

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private MagnetPlacementUndo(Slot slot, Magnet magnet, in Pose before, MagnetSocket? socketBefore, LocaleText description)
    {
        _slot = slot;
        _magnet = magnet;
        _before = before;
        _socketBefore = socketBefore;
        LocalizedDescription = description;
    }

    // null when theres nothing to track
    public static MagnetPlacementUndo? Begin(
        Magnet magnet,
        Slot? parent,
        in float3 position,
        in floatQ rotation,
        in float3 scale,
        MagnetSocket? socketBefore,
        LocaleText description)
    {
        var slot = magnet?.Slot;
        if (magnet == null || slot == null || slot.IsDestroyed)
            return null;

        var pose = new Pose { Parent = parent, Position = position, Rotation = rotation, Scale = scale };
        return new MagnetPlacementUndo(slot, magnet, in pose, socketBefore, description);
    }

    // end pose is passed in, the settle glide is still running so the live values are mid-flight
    // null when nothing moved so an aborted carry never lands in history
    public MagnetPlacementUndo? Commit(
        MagnetSocket? socketAfter,
        Slot? parent,
        in float3 position,
        in floatQ rotation,
        in float3 scale)
    {
        if (_slot.IsDestroyed)
            return null;

        _socketAfter = socketAfter;
        _after = new Pose { Parent = parent, Position = position, Rotation = rotation, Scale = scale };

        if (ReferenceEquals(_socketBefore, _socketAfter) && PoseEquals(in _before, in _after))
            return null;
        return this;
    }

    public bool Undo() => Apply(in _before, _socketAfter, _socketBefore);

    public bool Redo() => Apply(in _after, _socketBefore, _socketAfter);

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

    private static bool PoseEquals(in Pose a, in Pose b)
        => ReferenceEquals(a.Parent, b.Parent)
        && a.Position.Equals(b.Position)
        && a.Rotation.Equals(b.Rotation)
        && a.Scale.Equals(b.Scale);

    private bool Apply(in Pose pose, MagnetSocket? vacate, MagnetSocket? claim)
    {
        if (_slot.IsDestroyed || _magnet.IsDestroyed)
            return false;
        // recorded parent gone, drop the whole step. writing the local pose under the current parent misplaces the item
        if (!UndoTargets.CanRestoreUnder(pose.Parent))
            return false;

        // free the old socket before reparenting or the new one sees two occupants for an instant and refuses the claim
        if (vacate != null && !vacate.IsDestroyed)
            vacate.ReleaseItem(_magnet);

        // parent first, local values mean nothing under the wrong parent
        if (pose.Parent != null && !ReferenceEquals(_slot.Parent, pose.Parent))
            _slot.SetParent(pose.Parent);

        _slot.LocalPosition.Value = pose.Position;
        _slot.LocalRotation.Value = pose.Rotation;
        _slot.LocalScale.Value = pose.Scale;

        if (claim != null && !claim.IsDestroyed)
            claim.Claim(_magnet);
        return true;
    }
}
