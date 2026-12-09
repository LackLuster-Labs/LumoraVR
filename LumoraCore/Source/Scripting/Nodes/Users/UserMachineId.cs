// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// machine id mixed with the session id, never raw, so it cant follow a guest from session to session -xlinka
[Node("Users/Details/Machine ID", Capability.UsersRead, Description = "The machine a user is on, as a key that stays the same for that machine all through this session, so a guest with no account id can still be told apart, and known again after a rejoin.",
    Keywords = "device id, guest id, machine key")]
public sealed class UserMachineId : ReadNode
{
    [return: Port("id")]
    public static string Run(ScriptContext ctx, User? user)
    {
        if (!ScriptReads.Visible(ctx, user) || user!.MachineID.Value is not { Length: > 0 } machine)
            return string.Empty;
        return KeyFor(ctx.World, machine);
    }

    internal static string KeyFor(World world, string machine)
    {
        if (string.IsNullOrEmpty(machine))
            return string.Empty;
        string session = world.SessionID?.Value ?? string.Empty;
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(session + "\n" + machine), hash);
        return "M-" + Convert.ToHexString(hash[..12]).ToLowerInvariant();
    }
}
