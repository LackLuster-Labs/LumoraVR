// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Warden;

namespace Lumora.Core;

// in locked worlds the host-assigned simulator may write body pose and velocity only
// validate locally and on the host; grab, avatar and guest ownership rules still apply
// open worlds do not use this restriction - xlinka
internal sealed class SimulatedBodyRule : IDataModelPermissionRule
{
    private readonly World _world;

    public SimulatedBodyRule(World world) => _world = world;

    public DataModelPermissionResult Evaluate(in DataModelPermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;
        if ((request.Action & PermissionAction.Mutation) == 0 || actor.IsWorldContent || actor is not User user
            || user.IsHost || _world.DataModelPermissions?.SocialLock != true)
            return DataModelPermissionResult.Abstain;

        var owner = request.Parent;
        var slot = owner as Slot ?? (owner as Component)?.Slot;
        if (slot == null || slot.IsDestroyed || slot.ActiveUserRoot != null || user.HoldsByte(slot.ReferenceID.GetUserByte()))
            return DataModelPermissionResult.Abstain;
        var named = NamedOn(slot, out var body);
        if (body == null)
            return DataModelPermissionResult.Abstain;

        var member = request.Member ?? request.Target;
        if (owner is IPermissionGrabSurface surface && member != null && surface.ClassifyGrabWrite(member) != GrabWriteKind.None
            && (ReferenceEquals(surface.CurrentHolder, user) || ReferenceEquals(surface.Placer, user)
                || (request.IsNetwork && ((IPermissionWorldFacts)_world).BatchClaimsGrab(surface, user))))
            return DataModelPermissionResult.Abstain;

        // a grab also takes the body out of its simulation space, so the holder may write those pose fields too
        if (body is RigidBody taken && IsSpacePose(taken, member) && slot.GrabSurface is { } hold
            && (ReferenceEquals(hold.CurrentHolder, user) || ReferenceEquals(hold.Placer, user)
                || (request.IsNetwork && ((IPermissionWorldFacts)_world).BatchClaimsGrab(slot, user))))
            return DataModelPermissionResult.Allow;

        bool motion = ReferenceEquals(member, slot.LocalPosition) || ReferenceEquals(member, slot.LocalRotation)
            || (body is RigidBody rigid && (ReferenceEquals(member, rigid.LinearVelocity) || ReferenceEquals(member, rigid.AngularVelocity)
                || IsSpacePose(rigid, member)));
        if (motion && ReferenceEquals(named, user))
            return DataModelPermissionResult.Allow;

        // a game that plays fair never sends these, the social floor stops them where theyre written
        if (!request.IsNetwork || !_world.IsAuthority)
            return DataModelPermissionResult.Abstain;
        reason = motion
            ? "only the user the host named on this body moves it"
            : "running a body moves it, nothing else of it";
        return DataModelPermissionResult.Deny;
    }

    private static bool IsSpacePose(RigidBody body, IPermissionTarget? member)
        => ReferenceEquals(member, body.SpaceNow) || ReferenceEquals(member, body.SpaceNowParts) || ReferenceEquals(member, body.PositionInSpace)
            || ReferenceEquals(member, body.RotationInSpace) || ReferenceEquals(member, body.ScaleInSpace);

    private static User? NamedOn(Slot slot, out Component? body)
    {
        if (slot.GetComponent<RigidBody>() is { IsDestroyed: false } rigid)
        {
            body = rigid;
            return rigid.SimulatingUser.Target;
        }
        if (slot.GetComponent<SquishyBody>() is { IsDestroyed: false } soft)
        {
            body = soft;
            return soft.SimulatingUser.Target;
        }
        body = null;
        return null;
    }
}
