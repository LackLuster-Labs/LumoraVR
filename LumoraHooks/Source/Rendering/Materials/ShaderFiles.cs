// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// keep shipped shaders loaded, freeing one makes main wait for its queued pipelines which is a fucking pain - xlinka
internal static class ShaderFiles
{
    private static readonly string[] Roots = { "res://Shaders", "res://Modules", "res://Assets" };
    private const int AdoptPerFrame = 8;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Shader> Kept = new(StringComparer.Ordinal);
    private static string[]? _shipped;
    private static Task? _listing;
    private static int _next;
    private static bool _adopting;

    // main thread only. files a builder drew off the main thread or that got used directly, their first draw already
    // compiled them so a later material has nothing to wait for
    private static readonly HashSet<string> Warm = new(StringComparer.Ordinal);

    // loaded once and kept, null when there's no such file. used as is so its first draw compiles on the main thread
    public static Shader? Load(string path)
    {
        var shader = Find(path);
        if (shader != null)
            Warm.Add(path);
        return shader;
    }

    // false for a file that doesnt exist. otherwise warm is the shader once a builder drew it off the main thread,
    // till then its null and ready gets the shader on the main thread later -xlinka
    public static bool TryLoadWarm(string path, out Shader? warm, Action<Shader> ready)
    {
        warm = null;
        var shader = Find(path);
        if (shader == null)
            return false;
        if (Warm.Contains(path))
        {
            warm = shader;
            return true;
        }
        CustomShaderCache.WarmFile(path, shader, warmed =>
        {
            Warm.Add(path);
            ready(warmed);
        });
        return true;
    }

    public static void PreWarm(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            TryLoadWarm(path, out _, _ => { });
    }

    private static Shader? Find(string path)
    {
        lock (Gate)
        {
            if (Kept.TryGetValue(path, out var kept) && GodotObject.IsInstanceValid(kept))
                return kept;
        }
        if (!ResourceLoader.Exists(path))
            return null;
        var shader = ResourceLoader.Load<Shader>(path);
        if (shader == null)
            return null;
        lock (Gate)
            Kept[path] = shader;
        StartAdopting();
        return shader;
    }

    private static void StartAdopting()
    {
        if (_adopting || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _adopting = true;
        _listing = Task.Run(List);
        tree.ProcessFrame += Adopt;
        StartPreload(_listing);
    }

    // a file's first load read it and its includes on main, up to a second under load the first time a toon or ui file
    // came up. from the first use on, every shipped file is read once on a low thread of its own, 150 to 220 ms and a
    // few MB for all of them, so a material finds the file loaded. only the sky files get their renderer code there too:
    // a sky shader builds every variant the moment it gets its code and a skybox asked for that on main, behind every
    // compile a join had queued, 10 to 14 s for the atmosphere sky in a harness and 60 ms for all four at startup. a
    // surface shader's code starts its variant compiles, 2.8 MB a file, so that waits for its first use.
    // LUMORA_SHADER_PRELOAD=0 leaves each file to its first use - xlinka
    private static readonly string[] HotFirst =
    {
        "res://Shaders/Sky_Cubemap", "res://Shaders/GradientSkybox", "res://Shaders/Sky_", "res://Shaders/Mat_Toon",
        "res://Shaders/Mat_Xiexe", "res://Shaders/Mat_FlatToon", "res://Shaders/UI_", "res://Shaders/Text_",
        "res://Shaders/Mat_PBS", "res://Shaders/Mat_Unlit",
    };

    private static bool _preloadStarted;
    private static volatile bool _preloading;
    private static readonly StringName LoadMethod = "load";
    private static Variant _heldAtQuit;

    private static void StartPreload(Task listing)
    {
        if (_preloadStarted)
            return;
        _preloadStarted = true;
        if (System.Environment.GetEnvironmentVariable("LUMORA_SHADER_PRELOAD") == "0" || DisplayServer.GetName() == "headless")
            return;
        _preloading = true;
        new System.Threading.Thread(() => Preload(listing))
        {
            IsBackground = true,
            Priority = System.Threading.ThreadPriority.BelowNormal,
            Name = "Shader file preload",
        }.Start();
    }

    private static void Preload(Task listing)
    {
        try
        {
            listing.Wait();
            var shipped = _shipped;
            if (shipped == null || shipped.Length == 0)
                return;
            var order = new List<string>(shipped.Length);
            var queued = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prefix in HotFirst)
            {
                foreach (var path in shipped)
                {
                    if (path.StartsWith(prefix, StringComparison.Ordinal) && queued.Add(path))
                        order.Add(path);
                }
            }
            foreach (var path in shipped)
            {
                if (queued.Add(path))
                    order.Add(path);
            }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            int loaded = 0;
            int skies = 0;
            foreach (var path in order)
            {
                lock (Gate)
                {
                    if (Kept.TryGetValue(path, out var kept) && GodotObject.IsInstanceValid(kept))
                        continue;
                }
                // a quit in the first seconds killed the game on its way out: this thread sat in a load, the load hands
                // a file's include hookups to main and waits a frame for them, main let it go only in its last clean-up
                // and the shader came back to a script side that was gone. the load comes back as a plain value here,
                // and turns into a shader only inside the gate, never once the game is quitting -xlinka
                var file = ResourceLoader.Singleton.Call(LoadMethod, path, string.Empty, (int)ResourceLoader.CacheMode.Reuse);
                if (!QuitGate.TryEnter())
                {
                    // kept to the end, letting it go now would free the shader while the engine is going
                    _heldAtQuit = file;
                    return;
                }
                try
                {
                    using (file)
                    {
                        if (file.AsGodotObject() is not Shader shader)
                            continue;
                        if (shader.GetMode() == Shader.Mode.Sky)
                        {
                            shader.GetRid();
                            skies++;
                        }
                        lock (Gate)
                        {
                            if (!Kept.TryGetValue(path, out var kept) || !GodotObject.IsInstanceValid(kept))
                                Kept[path] = shader;
                        }
                        loaded++;
                    }
                }
                finally
                {
                    QuitGate.Leave();
                }
            }
            LumoraLogger.Log($"ShaderFiles: {loaded} shipped shader files read ahead on a low thread, {skies} sky shaders "
                + $"built there too, in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ShaderFiles: loading shader files ahead stopped, the rest load on first use: {ex.Message}");
        }
        finally
        {
            _preloading = false;
        }
    }

    private static void List()
    {
        var found = new List<string>();
        foreach (var root in Roots)
            Collect(root, found, 0);
        _shipped = found.ToArray();
    }

    private static void Collect(string folder, List<string> found, int depth)
    {
        if (depth > 12)
            return;
        string[] entries;
        if (!QuitGate.TryEnter())
            return;
        try
        {
            entries = ResourceLoader.ListDirectory(folder);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"ShaderFiles: could not list {folder}: {ex.Message}");
            return;
        }
        finally
        {
            QuitGate.Leave();
        }
        foreach (var entry in entries)
        {
            if (entry.EndsWith('/'))
                Collect(folder + "/" + entry.TrimEnd('/'), found, depth + 1);
            else if (entry.EndsWith(".gdshader", StringComparison.OrdinalIgnoreCase))
                found.Add(folder + "/" + entry);
        }
    }

    private static void Adopt()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ShaderFiles");
        // the read-ahead thread keeps every file it loads. adopting beside it had main fetch a shader from the cache
        // while that thread was still wrapping the same one, and the game died at start in GetCachedRef -xlinka
        if (_listing is { IsCompleted: false } || _preloading)
            return;
        var shipped = _shipped;
        if (shipped == null || shipped.Length == 0)
            return;
        for (int i = 0; i < AdoptPerFrame && i < shipped.Length; i++)
        {
            _next = (_next + 1) % shipped.Length;
            string path = shipped[_next];
            lock (Gate)
            {
                if (Kept.TryGetValue(path, out var kept) && GodotObject.IsInstanceValid(kept))
                    continue;
            }
            if (!ResourceLoader.HasCached(path) || ResourceLoader.GetCachedRef(path) is not Shader loaded)
                continue;
            lock (Gate)
                Kept[path] = loaded;
        }
    }
}
