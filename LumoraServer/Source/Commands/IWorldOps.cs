// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Server.Config;
using Lumora.Server.Host;

namespace Lumora.Server.Commands;

// what commands do inside a running world. main thread in, the work itself goes into the world's own update and the
// reply comes back from there - xlinka
public interface IWorldOps
{
    void Users(HostedWorld slot, Action<string, bool> reply);
    void Moderate(HostedWorld slot, string verb, string who, string? role, Action<string, bool> reply);
    void Unban(HostedWorld slot, string who, Action<string, bool> reply);
    void Bans(HostedWorld slot, Action<string, bool> reply);
    void Roles(HostedWorld slot, Action<string, bool> reply);
    void Access(HostedWorld slot, AccessChoice access, Action<string, bool> reply);
    void MaxUsers(HostedWorld slot, int max, Action<string, bool> reply);
    void Name(HostedWorld slot, string name, Action<string, bool> reply);
    void Description(HostedWorld slot, string text, Action<string, bool> reply);
    void Hidden(HostedWorld slot, bool hidden, Action<string, bool> reply);
    void Invite(HostedWorld slot, string accountId, Action<string, bool> reply);
    void Say(HostedWorld slot, string text, Action<string, bool> reply);
}
