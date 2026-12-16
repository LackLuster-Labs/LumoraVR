// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// the hand poses of an item, on the same slot as its Grabbable. nothing here is written while its held - xlinka
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class GrabPoses : Component, ILiveInspectorBody, IInspectorActionHandler
{
    public readonly SyncList<GrabPose> Poses = new();

    // how far off a pose the hand may be and still snap onto it, metres at normal size
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Reach = new(0.25f);

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxTurn = new(110f);

    // off = an item on the laser only gets the posed hand once its close. on = the hand reaches out for it
    public readonly Sync<bool> WithLaser = new();

    private List<GrabPoseGroup> _groups = new();
    private int _groupsAt = -1;

    public GrabPose? PoseAt(int index)
        => Poses != null && index >= 0 && index < Poses.Count ? Poses[index] : null;

    // sorted so every machine applies them in the same order
    public IReadOnlyList<GrabPoseGroup> Groups
    {
        get
        {
            int structure = Slot.StructureEpoch;
            if (structure != _groupsAt)
            {
                _groupsAt = structure;
                var found = new List<GrabPoseGroup>(_groups.Count);
                foreach (var component in Slot.Components)
                {
                    if (component is GrabPoseGroup { IsDestroyed: false } group)
                        found.Add(group);
                }
                found.Sort(static (a, b) => a.UpdateOrder != b.UpdateOrder
                    ? a.UpdateOrder.CompareTo(b.UpdateOrder) : a.ReferenceID.CompareTo(b.ReferenceID));
                _groups = found;
            }
            return _groups;
        }
    }

    public void BuildInspectorBody(UIBuilder ui) => GrabPosesInspector.Build(ui, this);

    public bool InspectorBodyFirst => true;

    public string InspectorState() => GrabPosesInspector.State(this);

    public void HandleInspectorAction(string argument) => GrabPosesInspector.Act(this, argument);
}
