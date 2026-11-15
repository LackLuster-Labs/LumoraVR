// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// never waits, the first read asks for it and reads nothing till its here
[Node("Variables/Cloud/Cloud Variable Value", Capability.Web, Description = "The value a cloud variable has on this machine, as last fetched or set here; ready once it may be read here. While it is read it is fetched again every five minutes.",
    Keywords = "cloud variable, account variable, saved value, persistent value, read")]
public sealed class CloudVariableValue<T> : ReadNode
{
    public static bool IsValidGenericType => CloudVariableValues.Supports(typeof(T));

    [return: Port("value")]
    public static T Run(ScriptContext ctx, string? path, string? owner, out bool ready)
    {
        ready = false;
        var entry = ScriptCloudVariables.Open(path, owner, out _);
        if (entry == null)
            return default!;
        var view = CloudVariables.Cache!.View(entry);
        if (!CloudVariables.CanRead(view, CloudVariables.PrivateSpace(ctx.World)))
            return default!;
        ready = true;
        return CloudVariableValues.Read<T>(view.Definition!.VariableType, view.Text);
    }
}
