// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;

namespace Lumora.Core.Scripting;

internal static class ScriptInput
{
    public static InputInterface? Of(ScriptContext ctx) => InFront(ctx) ? Engine.Current?.InputInterface : null;

    public static bool InFront(ScriptContext ctx)
        => ctx.World.Focus == World.WorldFocus.Focused;

    public static bool KeysOpen(InputInterface input)
        => input.Keyboard != null && input.Actions?.TextFocusHeld != true && !input.IsDashboardOpen;
}
