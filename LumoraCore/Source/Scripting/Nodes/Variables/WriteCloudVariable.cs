// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// runs on the flow's machine as that machine's account. a flow every machine runs sets each machine's own value when
// owner is empty
// for any other owner only machines whose account can write it pass the check, so one write per allowed account, not
// per machine -xlinka
[Node("Variables/Cloud/Write Cloud Variable", Capability.Web, Description = "Sets a value kept with an account, this machine's account when owner is empty. Done once this machine holds it; it is stored within half a minute, the newest value winning.",
    Keywords = "cloud variable, account variable, save value, persistent value, store, set")]
[Answers("done", "failed")]
public sealed class WriteCloudVariable<T> : AwaitNode<CloudVariableWritten>
{
    public static bool IsValidGenericType => CloudVariableValues.Supports(typeof(T));

    public static void Start(ScriptContext ctx, AwaitTicket<CloudVariableWritten> ticket, string? path, T value, string? owner = null)
    {
        var entry = ScriptCloudVariables.Open(path, owner, out var why);
        if (entry == null)
        {
            ticket.Answer("failed", new CloudVariableWritten(why));
            return;
        }
        bool own = CloudVariables.PrivateSpace(ctx.World);
        string? text = CloudVariableValues.Format(value);
        ScriptCloudVariables.Answer(ticket, entry, view =>
        {
            if (ScriptCloudVariables.WriteRefusal(view, own) is { } refusal)
                return refusal;
            if (!CloudVariableValues.Accepts(view.Definition!.VariableType, text))
                return $"a {CloudVariableValues.TypeOf(typeof(T))} does not fit a {view.Definition.VariableType} variable";
            return CloudVariables.Cache!.Set(entry, text) ? null : "signed out before it was set";
        }, error => new CloudVariableWritten(error));
    }
}
