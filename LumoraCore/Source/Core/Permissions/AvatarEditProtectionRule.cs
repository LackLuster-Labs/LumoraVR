// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core;

internal sealed class AvatarEditProtectionRule : IDataModelPermissionRule
{
    private readonly World _world;

    public AvatarEditProtectionRule(World world) => _world = world;

    public DataModelPermissionResult Evaluate(in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;
        if ((request.Action & PermissionAction.Mutation) == 0 || ItemSeals.CountIn(_world) == 0)
            return DataModelPermissionResult.Abstain;
        if (request.Member is { IsUiState: true } && request.Parent is UIComponent)
            return DataModelPermissionResult.Abstain;

        var input = request.IsNetwork ? null : PermissionEngine.CurrentControlUserFor(_world) as User;
        if (input == null && (request.IsNetwork || PermissionEngine.CurrentActor == null)
            && (PermissionEngine.IsAllowedGrabWrite(in request, actor, _world) || IsSimulation(in request, actor)))
            return DataModelPermissionResult.Abstain;

        var reached = request.Target ?? request.Parent;
        if ((request.Action & (PermissionAction.Destroy | PermissionAction.CollectionRemove)) != 0
            && request.Key is RefID id)
            reached = ((IPermissionWorldFacts)_world).FindTarget(id.RawValue) ?? reached;
        var slot = ObjectBoundary.SlotOf(reached as IWorldElement);
        bool below = reached is Slot && (request.Action & (PermissionAction.Destroy | PermissionAction.CollectionRemove)) != 0;
        // world graphs set values on what the wearer wears, on the wearer's machine, so game worlds can colour and hide bits
        // of people. judged as the wearer's own change, nothing structural or copied out, every other machine still refuses -xlinka
        if (input == null && WorldSetsValue(in request, actor) && slot?.ActiveUserRoot?.ActiveUser is { } wearer
            && ReferenceEquals(wearer, _world.LocalUser))
            input = wearer;
        return ItemSeals.JudgeEdit(slot, actor, input, below, out reason) == SealVerdict.Refused
            ? DataModelPermissionResult.Deny : DataModelPermissionResult.Abstain;
    }

    private static bool WorldSetsValue(in DataModelPermissionRequest request, IPermissionActor actor)
        => PermissionEngine.OwnContent && !request.IsNetwork && actor.IsWorldContent && (!actor.IsPersonMade || actor.Maker is { IsHost: true })
           && request.Member is not { IsSlotPlacement: true } && request.Target is not { IsSlotPlacement: true }
           && (request.Action & ~PermissionAction.Replicate & ~(PermissionAction.Write | PermissionAction.ReferenceWrite | PermissionAction.CollectionSet)) == 0;

    private static bool IsSimulation(in DataModelPermissionRequest request, IPermissionActor actor)
    {
        if ((request.Action & ~PermissionAction.Replicate) != PermissionAction.Write || actor is not User user)
            return false;
        var owner = request.Parent;
        var slot = owner as Slot ?? (owner as Component)?.Slot;
        if (slot == null || slot.IsDestroyed || slot.ActiveUserRoot != null)
            return false;
        var member = request.Member ?? request.Target;
        bool pose = ReferenceEquals(member, slot.LocalPosition) || ReferenceEquals(member, slot.LocalRotation);
        if (slot.GetComponent<RigidBody>() is { IsDestroyed: false } body)
            return ReferenceEquals(body.SimulatingUser.Target, user)
                && (pose || ReferenceEquals(member, body.LinearVelocity) || ReferenceEquals(member, body.AngularVelocity));
        return pose && slot.GetComponent<SquishyBody>() is { IsDestroyed: false } soft && ReferenceEquals(soft.SimulatingUser.Target, user);
    }
}
