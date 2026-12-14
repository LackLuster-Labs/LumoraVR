// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;

namespace Lumora.Source.Godot.Bootstrap;

// godot splits the command line at "--", engine args before and user args after. a flag can land on either side so
// every lookup walks both, bloody annoying
// read from godot once, the command line doesnt change and some lookups run every frame -xlinka
public static class LaunchArgs
{
    public const string DebugFlag = "--Lumora-Debug";

    private static string[]? _all;

    public static IEnumerable<string> All() => Args();

    private static string[] Args()
    {
        if (_all != null)
            return _all;
        var engine = OS.GetCmdlineArgs();
        var user = OS.GetCmdlineUserArgs();
        var all = new string[engine.Length + user.Length];
        engine.CopyTo(all, 0);
        user.CopyTo(all, engine.Length);
        _all = all;
        return all;
    }

    public static bool HasFlag(string flag)
    {
        foreach (var arg in Args())
        {
            if (arg.Trim().Equals(flag, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // --flag=value, null when absent, quotes around the value stripped
    public static string? ReadValue(string flag)
    {
        var prefix = flag + "=";
        foreach (var raw in Args())
        {
            var arg = raw.Trim();
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return arg.Substring(prefix.Length).Trim('"');
        }
        return null;
    }
}
