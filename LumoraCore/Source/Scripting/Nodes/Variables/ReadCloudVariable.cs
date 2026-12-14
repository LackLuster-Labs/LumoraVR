// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// the value comes through Cloud Variable Value, an await's answer can't change type with the variable
[Node("Variables/Cloud/Read Cloud Variable", Capability.Web, Description = "Fetches a value kept with an account, this machine's account when owner is empty. Done once it has arrived and may be read here; read it with Cloud Variable Value.",
    Keywords = "cloud variable, account variable, saved value, persistent value, fetch, load, refresh")]
[Answers("done", "failed")]
public sealed class ReadCloudVariable : AwaitNode<CloudVariableRead>
{
    public static void Start(ScriptContext ctx, AwaitTicket<CloudVariableRead> ticket, string? path, string? owner = null)
    {
        var entry = ScriptCloudVariables.Open(path, owner, out var why);
        if (entry == null)
        {
            ticket.Answer("failed", new CloudVariableRead(path ?? string.Empty, owner ?? string.Empty, why));
            return;
        }
        bool own = CloudVariables.PrivateSpace(ctx.World);
        ScriptCloudVariables.Answer(ticket, entry, view => ScriptCloudVariables.ReadRefusal(view, own),
            error => new CloudVariableRead(entry.Path, entry.Owner, error));
    }
}
