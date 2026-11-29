// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Scripting;

public static class ScriptCardOverview
{
    public const string Key = "Loom.Overview";

    private static int _state = -1;

    static ScriptCardOverview()
    {
        Settings.Changed += (key, _) =>
        {
            if (key == Key)
                _state = -1;
        };
    }

    public static bool Follows(string key) => key == Key;

    public static bool On
    {
        get
        {
            int state = _state;
            if (state < 0)
            {
                state = bool.TryParse(Settings.ReadValue(Key, string.Empty), out var on) && on ? 1 : 0;
                _state = state;
            }
            return state == 1;
        }
        set
        {
            if (value == On)
                return;
            // the key only exists while it differs from the default
            if (value)
                Settings.WriteValue(Key, bool.TrueString);
            else
                Settings.DeleteValue(Key);
            _state = value ? 1 : 0;
        }
    }

    // script nodes only, a material's graph keeps its previews
    public static bool Shows(ScriptGraphNode node) => On && node.ShaderSpace == null;
}
