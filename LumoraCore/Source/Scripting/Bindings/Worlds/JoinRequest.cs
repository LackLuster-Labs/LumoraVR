// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

public sealed class JoinRequest
{
    internal JoinRequest(World world, string accountId, string name, string machineKey, bool guest, bool friend, bool silenced)
    {
        World = world;
        AccountId = accountId;
        Name = name;
        MachineKey = machineKey;
        Guest = guest;
        Friend = friend;
        Silenced = silenced;
    }

    public World World { get; }

    // verified account id, empty for a guest
    public string AccountId { get; }
    public string Name { get; }

    // per-session machine id as Users/Machine ID gives it, never the machines real id
    public string MachineKey { get; }
    public bool Guest { get; }

    // on the host's friends list
    public bool Friend { get; }

    public bool Silenced { get; }

    public JoinAnswer Answer { get; private set; }
    public string? Reason { get; private set; }
    public string? Role { get; private set; }

    public override string ToString() => Guest ? $"{Name} (guest)" : Name;

    // final, nothing a check does after this counts
    public bool Settled { get; internal set; }

    // a refusal always stands, allow only stands if nothing refused
    internal bool Allow()
    {
        if (Settled)
            return false;
        if (Answer == JoinAnswer.None)
            Answer = JoinAnswer.Allowed;
        return true;
    }

    internal bool Refuse(string? reason)
    {
        if (Settled)
            return false;
        if (Answer != JoinAnswer.Refused)
        {
            Answer = JoinAnswer.Refused;
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason;
        }
        return true;
    }

    internal bool ChooseRole(string role)
    {
        if (Settled)
            return false;
        Role = role;
        return true;
    }
}
