// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Warden;

namespace Lumora.Fluids;

// host only, except the minter by RefID byte for 2 s on the host until the host writes a ledger value
// no MarkHostOnly, a guest's loaded copy of a host-only member never gets sent so a spawned Epoch stays on the guest
// SyncArray.Load replicates as Clear and Add, refused outside the creation batch at the highest denial weight
// host writes go inside the system bypass which never runs a rule -xlinka
public sealed class FluidLedgerRule : IPermissionRule
{
    public const double CreationWindowSeconds = 2.0;

    private readonly World _world;
    private readonly Dictionary<FluidSystem, double> _firstSeen = new();
    private readonly HashSet<FluidSystem> _closed = new();

    public FluidLedgerRule(World world)
    {
        _world = world;
    }

    public int Refused { get; private set; }

    public int LetThrough { get; private set; }

    public void Note(FluidSystem system)
    {
        if (system != null && !_firstSeen.ContainsKey(system))
            _firstSeen[system] = _world.Time.TotalTime;
    }

    // host wrote the system's ledger, closes the creator's window
    public void Close(FluidSystem system)
    {
        if (system != null)
            _closed.Add(system);
    }

    public void Forget(FluidSystem system)
    {
        _firstSeen.Remove(system);
        _closed.Remove(system);
    }

    public static bool IsGuarded(FluidSystem system, object? member)
        => member != null
            && (ReferenceEquals(member, system.Cells) || ReferenceEquals(member, system.CellTint)
                || ReferenceEquals(member, system.AnchorSlots) || ReferenceEquals(member, system.Stains)
                || ReferenceEquals(member, system.StainTint) || ReferenceEquals(member, system.Epoch)
                || ReferenceEquals(member, system.LedgerVersion));

    public PermissionResult Evaluate(in PermissionRequest request, IPermissionActor actor, out string? reason)
    {
        reason = null;
        if (!request.IsNetwork || !_world.IsAuthority || actor == null || actor.IsHost)
            return PermissionResult.Abstain;
        if (request.Parent is not FluidSystem system || system.World != _world)
            return PermissionResult.Abstain;
        if (!IsGuarded(system, request.Member ?? request.Target))
            return PermissionResult.Abstain;

        if (InCreationWindow(system, actor))
        {
            LetThrough++;
            return PermissionResult.Abstain;
        }

        Refused++;
        reason = "only the host writes a fluid system's ledger";
        return PermissionResult.Deny;
    }

    public bool InCreationWindow(FluidSystem system, IPermissionActor actor)
    {
        if (actor.AllocationByte == RefIDConstants.AUTHORITY_BYTE || actor.AllocationByte != system.ReferenceID.GetUserByte())
            return false;
        Note(system);
        if (_closed.Contains(system) || _world.Time.TotalTime - _firstSeen[system] > CreationWindowSeconds)
            return false;
        if (HostWrote(system))
        {
            _closed.Add(system);
            return false;
        }
        return true;
    }

    // true once the host wrote any saved ledger member
    // last writer per member is recorded as the host encodes it
    private bool HostWrote(FluidSystem system)
    {
        var host = _world.LocalUser;
        return host != null
            && (ReferenceEquals(system.Cells.LastModifyingUser, host) || ReferenceEquals(system.CellTint.LastModifyingUser, host)
                || ReferenceEquals(system.AnchorSlots.LastModifyingUser, host) || ReferenceEquals(system.Stains.LastModifyingUser, host)
                || ReferenceEquals(system.StainTint.LastModifyingUser, host) || ReferenceEquals(system.Epoch.LastModifyingUser, host)
                || ReferenceEquals(system.LedgerVersion.LastModifyingUser, host));
    }
}
