// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// off the moment the world stops letting them build, as Edit Mode Only things see it -xlinka
[Node("Users/Status/Edit Mode", Capability.UsersRead, Description = "Whether a person has edit mode on, the way things marked Edit Mode Only answer them. Off where the world does not let them build.",
    Keywords = "editing, building, builder")]
public sealed class UserEditing : ReadNode
{
    [return: Port("on")]
    public static bool Run(ScriptContext ctx, User? user)
        => ScriptReads.Visible(ctx, user) && UserEditMode.IsOn(user);
}
