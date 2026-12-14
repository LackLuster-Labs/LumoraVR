// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// allocation byte plus one, shared by all peers. Zero means the allocation is not known yet - xlinka
[Node("Users/Details/Session Number", Capability.UsersRead, Description = "A number for the user that every machine agrees on. Their number is reserved for them for this session, including when they leave and rejoin; 0 when unknown.",
    Keywords = "player number, user number, session id, join number, user index")]
public sealed class UserSessionNumber : ReadNode
{
    [return: Port("number")]
    public static int Run(ScriptContext ctx, User? user) => ScriptReads.Visible(ctx, user) && Known(user!) ? user!.AllocationID.Value + 1 : 0;

    // a share is known once its range has come, the host's own always
    internal static bool Known(User user) => user.IsHost || user.AllocationIDEnd.Value != 0;
}
