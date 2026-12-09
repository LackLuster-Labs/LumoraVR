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
// headsets follow the setting too, the VR frame paths are fine on main with the draw on its own thread, see
// ViewFrameClock - xlinka
internal static class RenderThreadModel
{
    public const string OverridePath = "user://render_thread.cfg";
    private const string OverrideKey = "application/config/project_settings_override";
    private const string SeparateBody = "[rendering]\n\ndriver/threads/thread_model=2\n";
    private const string BlockOption = "--block-xr-layers=";
    // set by the csharp-binding-race engine patch. without it a handle the renderer lets go of can be freed twice and
    // the game dies within minutes on its own thread, so builds on older templates keep the main thread - xlinka
    private const string HandleFixKey = "dotnet/runtime/binding_race_fixed";

    private static string? _written;
    private static bool _reported;

    // main thread only, true while the renderer draws on a thread of its own
    public static bool Separate => !RenderingServer.IsOnRenderThread();

    // standalone builds keep the main thread whatever the setting is, their row is hidden
    private static bool Applies => !Lumora.Core.Engine.IsMobilePlatform && !Lumora.Core.Engine.IsStandaloneHeadset;

    private static bool EngineFixed => ProjectSettings.HasSetting(HandleFixKey);

    public static void Follow()
    {
        bool want = EngineSettings.SeparateRenderThread && Applies && EngineFixed;
        if (!_reported)
        {
            _reported = true;
            Report(want);
            ReportLayers();
        }
        string body = want ? SeparateBody : string.Empty;
        if (_written == body)
            return;
        _written = body;
        Write(body);
    }

    // every implicit OpenXR layer loads like it does in any other app. --block-xr-layers=<pattern> is the emergency
    // switch, the engine reads it before or after -- and keeps the layers it names out of that one start - xlinka
    private static void ReportLayers()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var blocked = new System.Collections.Generic.List<string>();
        foreach (var arg in OS.GetCmdlineArgs())
        {
            if (arg.StartsWith(BlockOption, StringComparison.Ordinal))
                blocked.Add(arg.Substring(BlockOption.Length));
        }
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith(BlockOption, StringComparison.Ordinal))
                blocked.Add(arg.Substring(BlockOption.Length));
        }
        LumoraLogger.Log(blocked.Count == 0
            ? "OpenXR layers: every installed layer loads, nothing is blocked"
            : $"OpenXR layers: {BlockOption}{string.Join(",", blocked)} keeps the layers it names out of this start");
    }

    private static void Report(bool want)
    {
        bool separate = Separate;
        string now = separate ? "its own thread" : "the main thread";
        string pending = separate == want ? string.Empty : $", the setting says {(want ? "its own thread" : "the main thread")} from the next start";
        LumoraLogger.Log($"Render thread: drawing on {now}{pending}");
        if (EngineSettings.SeparateRenderThread && Applies && !EngineFixed)
            LumoraLogger.Log("Render thread: this engine build lacks the handle fixes, the setting leaves the next start on the main thread");
        if (want && ProjectSettings.GetSetting(OverrideKey).AsString() != OverridePath)
            LumoraLogger.Warn($"Render thread: project settings do not read {OverridePath} ({OverrideKey}), so the setting cannot reach the next start");
    }

    private static void Write(string body)
    {
        string path = ProjectSettings.GlobalizePath(OverridePath);
        bool separate = body.Length > 0;
        try
        {
            if (separate)
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllText(path, body);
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
