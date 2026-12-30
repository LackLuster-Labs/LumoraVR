// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarSocket : UserRootPart
{
    public readonly SyncRef<IAvatarEquippable> Equipped = null!;

    public readonly Sync<BodyNode> Node = new();

    public readonly Sync<bool> IsTracking = new();

    public readonly Sync<bool> IsActive = new();

    public readonly Sync<bool> DriveActive = new();

    public readonly Sync<bool> DriveScale = new();

    // higher priority first, equal ones in arrival order
    // per machine not synced, each machine lays the filters on from shared state -xlinka
    private readonly List<(IPoseFilter Filter, int Priority)> _filters = new();

    public int FilterCount => _filters.Count;

    public IEnumerable<IPoseFilter> Filters
    {
        get
        {
            for (int i = 0; i < _filters.Count; i++)
                yield return _filters[i].Filter;
        }
    }

    public void AddFilter(IPoseFilter filter, int priority = 0)
    {
        if (filter == null || IndexOfFilter(filter) >= 0)
            return;
        int at = _filters.Count;
        while (at > 0 && _filters[at - 1].Priority < priority)
            at--;
        _filters.Insert(at, (filter, priority));
    }

    public void RemoveFilter(IPoseFilter filter)
    {
        int index = IndexOfFilter(filter);
        if (index >= 0)
            _filters.RemoveAt(index);
    }

    private int IndexOfFilter(IPoseFilter filter)
    {
        for (int i = 0; i < _filters.Count; i++)
        {
            if (ReferenceEquals(_filters[i].Filter, filter))
                return i;
        }
        return -1;
    }

    public bool HasEquipped => Equipped?.Target != null;

    private UserRoot _userRoot = null!;

    private PoseSmoother _autoSmoothing = null!;

    public override void OnAwake()
    {
        base.OnAwake();
        Node.OnChanged += _ =>
        {
            QueueAutoSmoothing();
            OfferToWearer();
            QueueLateFill();
        };
        Equipped.OnTargetChange += _ =>
        {
            QueueReclaim();
            QueueEmptyFill();
        };
    }

    // an equip on a guests machine leaves the sockets it had no part for empty, a head with no hands, and only the
    // authority makes default pieces so fill a socket here when it arrives empty -xlinka
    private bool _emptyFillQueued;

    private void QueueEmptyFill()
    {
        if (_emptyFillQueued || World?.IsAuthority != true || Equipped.Target != null)
            return;
        _emptyFillQueued = true;
        World.RunSynchronously(() =>
        {
            _emptyFillQueued = false;
            if (IsDestroyed || HasEquipped || Node.Value == BodyNode.NONE)
                return;
            if (_userRoot == null)
                FindUserRoot();
            if (_userRoot == null || _userRoot.IsDestroyed || !_userRoot.GetRegisteredComponents<AvatarSocket>().Contains(this))
                return;
            _userRoot.GetRegisteredComponent<AvatarEquipManager>()?.FillEmptySockets(new List<AvatarSocket> { this });
        });
    }

    // authority and wearer can fill an empty socket at once, writes cross and of course the default lands last
    // wearer takes the socket back once the default has landed -xlinka
    private bool _reclaimQueued;

    private void QueueReclaim()
    {
        if (_reclaimQueued || World == null || Equipped.Target is not Component held || !AvatarEquipManager.IsDefaultPiece(held))
            return;
        _reclaimQueued = true;
        World.RunSynchronously(() =>
        {
            _reclaimQueued = false;
            if (!IsDestroyed)
                OfferToWearer();
        });
    }

    // a positioners head socket arrives after the body is dressed, the authority fills it when it turns up empty -xlinka
    private bool _lateFillQueued;

    private void QueueLateFill()
    {
        if (_lateFillQueued || World?.IsAuthority != true)
            return;
        _lateFillQueued = true;
        World.RunSynchronously(() =>
        {
            _lateFillQueued = false;
            if (IsDestroyed || HasEquipped || Node.Value == BodyNode.NONE)
                return;
            if (Slot?.Parent?.GetComponent<TrackedDeviceDriver>()?.Socket.Target != this)
                return;
            if (_userRoot == null)
                FindUserRoot();
            _userRoot?.GetRegisteredComponent<AvatarEquipManager>()?.FillEmptySockets(new List<AvatarSocket> { this });
        });
    }

    // a socket that appears after the avatar is on, like the bodys own head and controllers, a seat stand-in or a
    // late tracker, or one holding a default piece gets the worn avatars part
    // wearers machine only, equip state is the wearers to write
    internal void OfferToWearer()
    {
        if (IsDestroyed || Node.Value == BodyNode.NONE || !IsUnderLocalUser)
            return;
        _userRoot?.GetRegisteredComponent<AvatarEquipManager>()?.OfferSocket(this);
    }

    // hips and feet jitter like shit without smoothing on any IK or tracker setup, controller skew and network noise.
    // how much each part gets steadied is this machines setting, hands included, 0 is the raw pose. head stays direct
    // since smoothing it lags the view -xlinka
    private static float SmoothingFor(BodyNode node) => node switch
    {
        BodyNode.LeftHand or BodyNode.RightHand => EngineSettings.TrackerSmoothingHands,
        BodyNode.Hips => EngineSettings.TrackerSmoothingHips,
        BodyNode.LeftFoot or BodyNode.RightFoot => EngineSettings.TrackerSmoothingFeet,
        BodyNode.Chest or BodyNode.LeftLowerArm or BodyNode.RightLowerArm
            or BodyNode.LeftLowerLeg or BodyNode.RightLowerLeg => EngineSettings.TrackerSmoothingOther,
        _ => 0f,
    };

    private static bool ShouldAutoSmooth(BodyNode node) => SmoothingFor(node) > 0.001f;

    // rotation catch-up rate per second toward the tracker, 0.2 gives 20
    private static float RotationSpeedFor(float amount) => 4f / MathF.Max(amount, 0.01f);

    private float _smoothingFor = float.NaN;

    // smoothing lives on a local slot per machine, set up next update, nothing travels
    // a host-made smoothing slot under a seats stand-in makes the stand-in impossible to bloody remove -xlinka
    private bool _smoothingQueued;

    private void QueueAutoSmoothing()
    {
        if (_smoothingQueued || World == null)
            return;
        _smoothingQueued = true;
        World.RunSynchronously(() =>
        {
            _smoothingQueued = false;
            if (!IsDestroyed)
                RefreshAutoSmoothing();
        });
    }

    private void RefreshAutoSmoothing()
    {
        if (Slot == null || Slot.IsDestroyed)
            return;

        float amount = SmoothingFor(Node.Value);
        _smoothingFor = amount;
        if (ShouldAutoSmooth(Node.Value))
        {
            if (_autoSmoothing == null || _autoSmoothing.IsDestroyed)
            {
                var smoothSlot = Slot.AddLocalSlot("AutoSmoothing");
                smoothSlot.Persistent.Value = false;
                _autoSmoothing = smoothSlot.AttachComponent<PoseSmoother>();
                _autoSmoothing.PositionSmoothSpeed.Value = -1f;
                // the lowest priority runs last and thats GrabPoseHand. smoothing after it would make the hand trail the held item
                AddFilter(_autoSmoothing, int.MinValue + 1);
            }
            float speed = RotationSpeedFor(amount);
            if (_autoSmoothing.RotationSmoothSpeed.Value != speed)
                _autoSmoothing.RotationSmoothSpeed.Value = speed;
        }
        else if (_autoSmoothing != null)
        {
            RemoveFilter(_autoSmoothing);
            _autoSmoothing.Slot?.Destroy();
            _autoSmoothing = null!;
        }
    }

    public override void OnInit()
    {
        base.OnInit();
        // BodyNode.NONE is not enum value 0, set it explicitly
        Node.Value = BodyNode.NONE;
        IsTracking.Value = true;
        IsActive.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        FindUserRoot();
        if (ShouldAutoSmooth(Node.Value))
            QueueAutoSmoothing();
        QueueLateFill();
    }

    private void FindUserRoot()
    {
        _userRoot = Slot?.ActiveUserRoot!;
    }

    public new bool IsUnderLocalUser
    {
        get
        {
            if (_userRoot == null)
                FindUserRoot();
            return _userRoot?.ActiveUser == World?.LocalUser;
        }
    }

    public bool PreEquip(IAvatarEquippable avatarObject, HashSet<IAvatarEquippable> unequippedObjects)
    {
        if (avatarObject.Node == Node.Value)
        {
            Unequip(unequippedObjects);

            ForeachObjectComponent((avatarObject as Component)!, (c) =>
            {
                try
                {
                    c.OnPreEquip(this);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"Exception in OnPreEquip: {ex.Message}");
                }
            });

            return true;
        }
        return false;
    }

    public void Equip(IAvatarEquippable avatarObject)
    {
        Equipped.Target = avatarObject;
        avatarObject.Equip(this);

        ForeachObjectComponent((avatarObject as Component)!, (c) =>
        {
            try
            {
                c.OnEquip(this);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Exception in OnEquip: {ex.Message}");
            }
        });

        LumoraLogger.Debug($"AvatarSocket: Equipped {avatarObject.Node} to slot on '{Slot.SlotName.Value}'");
    }

    public void Unequip(HashSet<IAvatarEquippable> unequippedObjects)
    {
        var equipped = Equipped?.Target;
        if (equipped == null)
            return;

        unequippedObjects?.Add(equipped);

        ForeachObjectComponent((equipped as Component)!, (c) =>
        {
            try
            {
                c.OnUnequip(this);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Exception in OnUnequip: {ex.Message}");
            }
        });

        if (equipped is not Component component || !component.IsDestroyed)
            equipped.Unequip();
        Equipped!.Target = null!;
    }

    public void ForeachObjectComponent(Action<IAvatarEquipReceiver> action)
    {
        if (Equipped?.Target is Component comp)
        {
            ForeachObjectComponent(comp, action);
        }
    }

    public static void ForeachObjectComponent(Component component, Action<IAvatarEquipReceiver> action)
    {
        if (component?.Slot == null)
            return;

        var components = new List<IAvatarEquipReceiver>();
        CollectObjectComponents(component.Slot, components);

        foreach (var c in components)
        {
            action(c);
        }
    }

    private static void CollectObjectComponents(Slot slot, List<IAvatarEquipReceiver> objectComponents)
    {
        foreach (var comp in slot.Components)
        {
            if (comp is IAvatarEquipReceiver avatarComp)
            {
                objectComponents.Add(avatarComp);
            }
        }

        // stop at AvatarSocket boundaries and at users seated on the part
        foreach (var child in slot.Children)
        {
            if (child.GetComponent<AvatarSocket>() == null && !OwnParts.IsBody(child))
            {
                CollectObjectComponents(child, objectComponents);
            }
        }
    }

    public Slot GetFilteredPose(out float3 position, out floatQ rotation, out bool isTracking)
    {
        if (_userRoot == null)
            FindUserRoot();

        var space = _userRoot?.Slot;
        if (space == null)
        {
            position = float3.Zero;
            rotation = floatQ.Identity;
            isTracking = false;
            return Slot;
        }

        // a settings change lands on the next pose read, one compare a frame and no listener to leak
        if ((_autoSmoothing == null && ShouldAutoSmooth(Node.Value)) || SmoothingFor(Node.Value) != _smoothingFor)
            QueueAutoSmoothing();

        // global->local into UserRoot space handles any nesting depth (UserRoot > Body Nodes > Head > BodyNode)
        position   = space.GlobalPointToLocal(Slot.GlobalPosition);
        rotation   = space.GlobalRotation.Inverse * Slot.GlobalRotation;
        isTracking = IsTracking.Value;

        for (int i = 0; i < _filters.Count; i++)
        {
            var filter = _filters[i].Filter;
            if (filter is Component { IsDestroyed: true })
                continue;
            filter?.ProcessPose(this, space, ref position, ref rotation, ref isTracking);
        }

        return space;
    }
}
