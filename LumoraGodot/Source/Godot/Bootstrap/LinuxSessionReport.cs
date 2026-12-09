// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// one line at start on a Linux desktop. the session the window lives in, and every Vulkan layer or present hook
// loaded into the process with the switches that turn them on or off. those sit between the game and the screen and
// can hold a frame, and a player log said nothing about them - xlinka
internal static class LinuxSessionReport
{
    private static readonly string[] HookNames = { "VkLayer", "overlay", "capture", "MangoHud", "vkbasalt" };
    private static readonly string[] SwitchPrefixes = { "VK_LOADER_LAYERS_", "VK_INSTANCE_LAYERS", "ENABLE_VK_LAYER_", "DISABLE_VK_LAYER_" };

    public static void Log()
    {
        if (!OperatingSystem.IsLinux())
            return;
        try
        {
            string session = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") is { Length: > 0 } type ? type : "unknown";
            string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") is { Length: > 0 } name ? name : "unknown desktop";
            string display = Environment.GetEnvironmentVariable("DISPLAY") is { Length: > 0 } x ? "X display " + x : "no X display";
            string wayland = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ? "no Wayland socket" : "a Wayland socket";
            var hooks = MappedHooks();
            var switches = Switches();
            LumoraLogger.Log($"Linux session: {session} ({desktop}), {display}, {wayland}; "
                + (hooks.Count == 0 ? "no Vulkan layer or present hook in the process" : "in the process " + string.Join(", ", hooks))
                + (switches.Count == 0 ? string.Empty : "; layer switches " + string.Join(", ", switches)));
        }
        catch (Exception ex)
        {
            LumoraLogger.Log($"Linux session: unavailable ({ex.GetType().Name})");
        }
    }

    private static List<string> MappedHooks()
    {
        var found = new List<string>();
        var mapped = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in File.ReadAllText("/proc/self/maps").Split('\n'))
        {
            int slash = line.IndexOf('/');
            if (slash < 0)
                continue;
            string file = Path.GetFileName(line[slash..].Trim());
            if (!mapped.Add(file))
                continue;
            foreach (string hook in HookNames)
            {
                if (file.Contains(hook, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(file);
                    break;
                }
            }
        }
        foreach (string preload in (Environment.GetEnvironmentVariable("LD_PRELOAD") ?? string.Empty).Split(':', ' '))
        {
            string file = Path.GetFileName(preload.Trim());
            if (file.Length == 0 || found.Exists(entry => entry.StartsWith(file, StringComparison.Ordinal)))
                continue;
            found.Add(file + (mapped.Contains(file) ? " (preloaded)" : " (preloaded, not mapped)"));
        }
        return found;
    }

    private static List<string> Switches()
    {
        var found = new List<string>();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            string key = entry.Key as string ?? string.Empty;
            foreach (string prefix in SwitchPrefixes)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    found.Add($"{key}={entry.Value}");
                    break;
                }
            }
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }
}
