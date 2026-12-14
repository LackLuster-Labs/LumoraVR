// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;

namespace Lumora.Core.Components.Avatar;

// every machine applies the filter from replicated equip state like a seat does, each machine solves the pose itself -xlinka
[ComponentCategory("Users/Avatar")]
public class WornPoseFilter : Component, IAvatarEquipReceiver
{
    public readonly SyncRef<IPoseFilter> Filter = new();

    // higher runs first on the socket
    public readonly Sync<int> Priority = new();

    // NONE = the socket of the part it sits under, any other node = the wearer's socket for that node
    public readonly Sync<BodyNode> Node = new(BodyNode.NONE);

    private AvatarSocket? _laidOn;
    private IPoseFilter? _laid;
    private IAvatarEquippable? _part;
    private int _partEpoch = -1;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        Lay();
    }

    void IAvatarEquipReceiver.OnPreEquip(AvatarSocket slot) { }

    void IAvatarEquipReceiver.OnEquip(AvatarSocket slot) => Lay();

    void IAvatarEquipReceiver.OnUnequip(AvatarSocket slot)
    {
        if (ReferenceEquals(slot.Equipped.Target, PartAbove()))
            Lift();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Lift();
    }

    public override void OnDestroy()
    {
        Lift();
        base.OnDestroy();
    }

    private void Lay()
    {
        var want = Enabled.Value && Slot is { IsDestroyed: false, IsActive: true } ? SocketFor() : null;
        var filter = want != null ? Filter.Target : null;
        if (filter is Component { IsDestroyed: true })
            filter = null;
        if (ReferenceEquals(want, _laidOn) && ReferenceEquals(filter, _laid))
            return;
        Lift();
        if (want == null || filter == null)
            return;
        want.AddFilter(filter, Priority.Value);
        _laidOn = want;
        _laid = filter;
    }

    private void Lift()
    {
        if (_laidOn != null && _laid != null && !_laidOn.IsDestroyed)
            _laidOn.RemoveFilter(_laid);
        _laidOn = null;
        _laid = null;
    }

    private AvatarSocket? SocketFor()
    {
        var part = PartAbove();
        if (part?.CurrentSocket is not { IsDestroyed: false } socket || !ReferenceEquals(socket.Equipped.Target, part))
            return null;
        var node = Node.Value;
        if (node == BodyNode.NONE || node == socket.Node.Value)
            return socket;
        if (socket.Slot?.ActiveUserRoot is not { } wearer)
            return null;
        foreach (var other in wearer.GetRegisteredComponents<AvatarSocket>())
            if (other is { IsDestroyed: false } && other.Node.Value == node)
                return other;
        return null;
    }

    private IAvatarEquippable? PartAbove()
    {
        int epoch = Slot.StructureEpoch;
        if (epoch == _partEpoch && _part is not Component { IsDestroyed: true })
            return _part;
        _partEpoch = epoch;
        _part = null;
        for (var at = Slot; at != null && _part == null; at = at.Parent)
        {
            foreach (var component in at.Components)
            {
                if (component is IAvatarEquippable part && !component.IsDestroyed)
                {
                    _part = part;
                    break;
                }
            }
        }
        return _part;
    }
}
