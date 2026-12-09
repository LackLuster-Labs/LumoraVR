// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Users/Details/Messages", Capability.UsersRead, Description = "Reads the host's recent message rates, queued reliable packets and lag status for a user.")]
public sealed class UserTraffic : ReadNode
{
    [return: Port("lagging")]
    public static bool Run(ScriptContext ctx, User? user, out int deltas, out int streams, out int controls, out int queued)
    {
        deltas = streams = controls = queued = 0;
        if (!ScriptReads.Visible(ctx, user))
            return false;
        deltas = user!.DeltaMessages.Value;
        streams = user.StreamMessages.Value;
        controls = user.ControlMessages.Value;
        queued = user.QueuedMessages.Value;
        return user.IsLagging.Value;
    }
}
