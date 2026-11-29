// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Godot;
using Lumora.Core;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// Godot fixes render-thread mode before startup, write OverridePath for the next run - xlinka
// settings own the choice and disabling it removes the override file - xlinka
// --render-thread takes precedence - xlinka
internal static class RenderThreadModel
{
    public const string OverridePath = "user://render_thread.cfg";
    private const string OverrideKey = "application/config/project_settings_override";
    private const string SeparateBody = "[rendering]\n\ndriver/threads/thread_model=2\n";

    private static bool? _written;
    private static bool _reported;

    // main thread only, true while the renderer draws on a thread of its own
    public static bool Separate => !RenderingServer.IsOnRenderThread();

    // standalone builds keep the main thread whatever the setting is, their row is hidden
    private static bool Applies => !Lumora.Core.Engine.IsMobilePlatform && !Lumora.Core.Engine.IsStandaloneHeadset;

    public static void Follow()
    {
        bool want = EngineSettings.SeparateRenderThread && Applies;
        if (!_reported)
        {
            _reported = true;
            Report(want);
        }
        if (_written == want)
            return;
        _written = want;
        Write(want);
    }

    private static void Report(bool want)
    {
        bool separate = Separate;
        string now = separate ? "its own thread" : "the main thread";
        string pending = separate == want ? string.Empty : $", the setting says {(want ? "its own thread" : "the main thread")} from the next start";
        LumoraLogger.Log($"Render thread: drawing on {now}{pending}");
        if (want && ProjectSettings.GetSetting(OverrideKey).AsString() != OverridePath)
            LumoraLogger.Warn($"Render thread: project settings do not read {OverridePath} ({OverrideKey}), so the setting cannot reach the next start");
    }

    private static void Write(bool separate)
    {
        string path = ProjectSettings.GlobalizePath(OverridePath);
        try
        {
            if (separate)
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllText(path, SeparateBody);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Render thread: could not {(separate ? "write" : "remove")} {path}: {ex.Message}");
        }
    }
}
