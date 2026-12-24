// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// first RID access can compile on the calling thread, build off main and retain shaders while materials use them - xlinka
public static class CustomShaderCache
{
    private const int Capacity = 384;
    // cap shader warmups or physics spends longer waiting behind all the pipeline work in godots shared pool - xlinka
    private const int Builders = 1;
    private const int WornOnlyBuilders = 1;

    // small shaders get extra loading workers while a world builds or a surface still waits on its shader, toon-sized
    // sources retain the stricter concurrency cap - xlinka
    private const int LoadBuilders = 3;
    private const int SmallSourceChars = 64 * 1024;

    // main thread only
    private static readonly Dictionary<string, LinkedListNode<(string Source, Shader Shader)>> _bySource = new(StringComparer.Ordinal);
    private static readonly LinkedList<(string Source, Shader Shader)> _recent = new();
    private static readonly Dictionary<string, List<Action<Shader>>> _waiting = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _waitingFirst = new(StringComparer.Ordinal);
    private static bool _pumping;
    private static bool _buildersStarted;

    private static readonly BlockingCollection<string> _first = new(new ConcurrentQueue<string>());
    private static readonly BlockingCollection<string> _firstSmall = new(new ConcurrentQueue<string>());
    private static readonly BlockingCollection<string> _later = new(new ConcurrentQueue<string>());
    private static readonly BlockingCollection<string> _laterSmall = new(new ConcurrentQueue<string>());
    private static readonly BlockingCollection<string> _files = new(new ConcurrentQueue<string>());
    private static readonly BlockingCollection<string>[] _anyLane = { _first, _firstSmall, _later, _laterSmall };
    private static readonly BlockingCollection<string>[] _wornLanes = { _first, _firstSmall };
    private static readonly BlockingCollection<string>[] _fileLane = { _files };
    private static readonly BlockingCollection<string>[] _loadLanes = { _files, _firstSmall, _laterSmall };
    private static readonly ConcurrentDictionary<string, byte> _queued = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> _late = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Shader> _fileShaders = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<(string Source, Shader? Shader, long LandAt)> _built = new();
    // main thread only
    private static readonly Queue<Landing> _landing = new();
    private static Landing? _activeLanding;
    private static bool _inPump;
    private const double LandBudgetMs = 2.0;
    private static readonly ManualResetEventSlim _boosted = new(false);
    private static int _pending;

    private sealed class Landing(string source, Shader? shader, long landAt)
    {
        public readonly string Source = source;
        public readonly Shader? Shader = shader;
        public readonly long LandAt = landAt;
        public List<Action<Shader>>? Callbacks;
        public int NextCallback;
    }

    static CustomShaderCache()
    {
        Lumora.Core.Assets.ShaderBuildStatus.PendingProvider = () => Pending;
        Lumora.Core.Assets.ShaderBuildStatus.HeldProvider = () => _recent.Count + _retired.Count;
    }

    // leaves out card node previews, a world behind two hundred of those held the user out for every single one -xlinka
    public static int Pending => Volatile.Read(ref _pending);

    // a builder still inside the engine when it goes takes the process down on its way out. once quitting a builder
    // finishes the step it is on and starts no other, and the quit waits for that step. one warm takes about 1.5 s and
    // past 7 s while a big world loads, it needs nothing from the main thread, and the wait ends the moment the
    // builders are out -xlinka
    private static volatile bool _stopping;
    private static int _inEngine;
    private const int ShutdownWaitMs = 10000;

    // the runner calls this as the game shuts down, before the engine goes
    public static void Shutdown()
    {
        _stopping = true;
        // the flag has to land before the count is read, or a builder past its increment can miss it and still go in
        Interlocked.MemoryBarrier();
        long until = Stopwatch.GetTimestamp() + ShutdownWaitMs * Stopwatch.Frequency / 1000;
        while (Volatile.Read(ref _inEngine) > 0)
        {
            if (Stopwatch.GetTimestamp() >= until)
            {
                LumoraLogger.Warn($"CustomShaderCache: {Volatile.Read(ref _inEngine)} shader build(s) still in the engine after {ShutdownWaitMs / 1000} s of quitting, it goes anyway");
                break;
            }
            Thread.Sleep(1);
        }
    }

    // every shader holds the graphics driver's copy of each pipeline built for it, most of a megabyte each, for as long as
    // the shader lives. one no material has held for five minutes, a closed world's, goes back to the retire queue, a
    // material asking for it again builds it from the disk cache and its pipelines in the background - xlinka
    private const double IdleSeconds = 300.0;
    private const double SweepEverySeconds = 30.0;
    private static long _nextSweep;
    private static readonly Dictionary<string, long> _unheldSince = new(StringComparer.Ordinal);

    private static void SweepIdle()
    {
        long now = Stopwatch.GetTimestamp();
        if (now < _nextSweep)
            return;
        _nextSweep = now + (long)(SweepEverySeconds * Stopwatch.Frequency);
        int dropped = 0;
        var node = _recent.Last;
        while (node != null)
        {
            var previous = node.Previous;
            var (source, shader) = node.Value;
            // the cache's own wrapper is the one reference left when no material holds the shader
            bool unheld = !GodotObject.IsInstanceValid(shader) || shader.GetReferenceCount() <= 1;
            if (!unheld)
                _unheldSince.Remove(source);
            else if (!_unheldSince.TryGetValue(source, out long since))
                _unheldSince[source] = now;
            else if (Stopwatch.GetElapsedTime(since, now).TotalSeconds >= IdleSeconds)
            {
                _recent.Remove(node);
                _bySource.Remove(source);
                _unheldSince.Remove(source);
                if (GodotObject.IsInstanceValid(shader))
                    Retire(shader);
                dropped++;
            }
            node = previous;
        }
        if (dropped > 0)
            LumoraLogger.Log($"CustomShaderCache: let go of {dropped} shader(s) no material held for {IdleSeconds / 60:0} minutes, {_recent.Count} kept");
    }

    // null till compiled, then ready fires on a later frame. late = a cards node preview, builds once no material is waiting
    public static Shader? Get(string source, Action<Shader> ready, bool late = false)
    {
        SweepIdle();
        if (TryCached(source, out var shader))
        {
            _unheldSince.Remove(source);
            return shader;
        }

        bool small = source.Length <= SmallSourceChars;
        if (!_waiting.TryGetValue(source, out var callbacks))
        {
            callbacks = new List<Action<Shader>>();
            _waiting[source] = callbacks;
            StartBuilders();
            _queued[source] = 0;
            if (late)
            {
                _late[source] = 0;
                (small ? _laterSmall : _later).Add(source);
            }
            else
            {
                if (_waitingFirst.Add(source))
                    Interlocked.Increment(ref _pending);
                (small ? _firstSmall : _first).Add(source);
            }
        }
        else if (!late && _waitingFirst.Add(source))
        {
            Interlocked.Increment(ref _pending);
            _late.TryRemove(source, out _);
            if (_queued.ContainsKey(source))
                (small ? _firstSmall : _first).Add(source);
        }
        callbacks.Add(ready);
        StartPumping();
        return null;
    }

    // false for a failed build too, nothings coming
    public static bool IsBuilding(string source) => _waiting.ContainsKey(source);

    // a shipped files shader drawn once off main like Warm does for a source so its first real draw doesnt compile on
    // the main thread, 1.2 to 1.7 s a shader with cold caches ffs
    // own builder since a toon source can hold the others up for minutes. ready runs on the main thread -xlinka
    private const string FileKey = "\u0001file:";

    public static void WarmFile(string path, Shader shader, Action<Shader> ready)
    {
        string key = FileKey + path;
        if (!_waiting.TryGetValue(key, out var callbacks))
        {
            callbacks = new List<Action<Shader>>();
            _waiting[key] = callbacks;
            StartBuilders();
            if (_waitingFirst.Add(key))
                Interlocked.Increment(ref _pending);
            _fileShaders[key] = shader;
            _files.Add(key);
        }
        callbacks.Add(ready);
        StartPumping();
    }

    private static void BuildFile(string key, Shader shader)
    {
        long landAt = 0;
        try
        {
            shader.GetRid();
            if (_stopping)
                return;
            long warmed = Stopwatch.GetTimestamp();
            Warm(shader);
            landAt = LandAfter(warmed);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"CustomShaderCache: warming {key.Substring(FileKey.Length)} failed, its first draw compiles: {ex.Message}");
        }
        _built.Enqueue((key, shader, landAt));
    }

    // Warmup returns before Godot's queued pipelines finish. Delay material exposure by the warmup duration, capped below, to reduce first-visible stalls. - xlinka
    private const double LandWaitMaxSeconds = 2.0;

    private static long LandAfter(long warmStarted)
    {
        long now = Stopwatch.GetTimestamp();
        return now + Math.Min(now - warmStarted, (long)(LandWaitMaxSeconds * Stopwatch.Frequency));
    }

    private static bool TryCached(string source, out Shader shader)
    {
        shader = null!;
        if (!_bySource.TryGetValue(source, out var known))
            return false;
        _recent.Remove(known);
        if (!GodotObject.IsInstanceValid(known.Value.Shader))
        {
            _bySource.Remove(source);
            return false;
        }
        _recent.AddFirst(known);
        shader = known.Value.Shader;
        return true;
    }

    private static void Keep(string source, Shader shader)
    {
        if (_bySource.Remove(source, out var stale))
            _recent.Remove(stale);
        _bySource[source] = _recent.AddFirst((source, shader));
        while (_recent.Count > Capacity)
        {
            var oldest = _recent.Last!;
            _recent.RemoveLast();
            _bySource.Remove(oldest.Value.Source);
            Retire(oldest.Value.Shader);
        }
    }

    // freeing a shader waits on the main thread for every pipeline Godot queued for it, lovely, hold before freeing -xlinka
    private const double RetireSeconds = 120.0;
    private static readonly Queue<(Shader Shader, long At)> _retired = new();

    private static void Retire(Shader shader)
    {
        long now = Stopwatch.GetTimestamp();
        while (_retired.Count > 0 && Stopwatch.GetElapsedTime(_retired.Peek().At, now).TotalSeconds >= RetireSeconds)
            _retired.Dequeue();
        _retired.Enqueue((shader, now));
    }

    private static void StartBuilders()
    {
        if (_buildersStarted)
            return;
        _buildersStarted = true;
        PrepareWarmSurface();
        for (int i = 0; i < Builders + WornOnlyBuilders; i++)
        {
            var lanes = i >= Builders ? _wornLanes : _anyLane;
            new Thread(() => Build(lanes, false)) { IsBackground = true, Name = $"Shader build {i + 1}" }.Start();
        }
        new Thread(() => Build(_fileLane, false)) { IsBackground = true, Name = "Shader file warm" }.Start();
        for (int i = 0; i < LoadBuilders; i++)
            new Thread(() => Build(_loadLanes, true)) { IsBackground = true, Name = $"Shader load build {i + 1}" }.Start();
    }

    private static void Build(BlockingCollection<string>[] lanes, bool whileBoosted)
    {
        while (true)
        {
            string key;
            if (whileBoosted)
            {
                _boosted.Wait();
                if (BlockingCollection<string>.TryTakeFromAny(lanes, out key, 200) < 0)
                    continue;
            }
            else
            {
                BlockingCollection<string>.TakeFromAny(lanes, out key);
            }
            if (key == null)
                continue;
            // counted before the check so a shutdown that has just set the flag waits for this one
            Interlocked.Increment(ref _inEngine);
            try
            {
                if (_stopping)
                    return;
                BuildOne(key);
            }
            finally
            {
                Interlocked.Decrement(ref _inEngine);
            }
        }
    }

    private static void BuildOne(string key)
    {
        if (_fileShaders.TryRemove(key, out var file))
        {
            BuildFile(key, file);
            return;
        }
        if (!_queued.TryRemove(key, out _))
            return;
        bool late = _late.ContainsKey(key);
        Shader? shader = null;
        long landAt = 0;
        try
        {
            // a quit waits for the step a builder is in, not the rest of its build, so it looks again before each step
            // that calls into the engine -xlinka
            shader = ToonSourceFiles.Make(key);
            if (_stopping)
                return;
            shader.GetRid();
            if (late)
                HeadStart();
            if (_stopping)
                return;
            long warmed = Stopwatch.GetTimestamp();
            Warm(shader);
            landAt = LandAfter(warmed);
            if (late)
                NoteLateWarm(Stopwatch.GetElapsedTime(warmed).TotalMilliseconds);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"CustomShaderCache: building a shader failed: {ex.Message}");
            shader = null;
        }
        _built.Enqueue((key, shader, landAt));
    }

    private const double HeadStartMaxMs = 250.0;
    private static readonly object LateTiming = new();
    private static double _lateWarmMs;

    private static void HeadStart()
    {
        double ms;
        lock (LateTiming)
            ms = Math.Min(_lateWarmMs, HeadStartMaxMs);
        if (ms >= 1.0)
            Thread.Sleep(TimeSpan.FromMilliseconds(ms));
    }

    private static void NoteLateWarm(double ms)
    {
        lock (LateTiming)
            _lateWarmMs = _lateWarmMs <= 0.0 ? ms : _lateWarmMs * 0.75 + ms * 0.25;
    }

    // one triangle surface in godots own layout made once on main, positions normals tangents colors and one UV set,
    // the channels a procedural mesh carries
    private static global::Godot.Collections.Dictionary? _warmSurface;

    private static void PrepareWarmSurface()
    {
        try
        {
            var arrays = new global::Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f) };
            arrays[(int)Mesh.ArrayType.Normal] = new[] { Vector3.Back, Vector3.Back, Vector3.Back };
            arrays[(int)Mesh.ArrayType.Tangent] = new[] { 1f, 0f, 0f, 1f, 1f, 0f, 0f, 1f, 1f, 0f, 0f, 1f };
            arrays[(int)Mesh.ArrayType.Color] = new[] { Colors.White, Colors.White, Colors.White };
            arrays[(int)Mesh.ArrayType.TexUV] = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f) };
            arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2 };
            var mesh = new ArrayMesh();
            // the binding stands a fresh container in for each one left out and holds none of them during the native
            // call, a collection then can free one under the engine. ours, kept alive past it like MeshLodCache -xlinka
            var noShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();
            var noLods = new global::Godot.Collections.Dictionary();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, noShapes, noLods);
            System.GC.KeepAlive(arrays);
            System.GC.KeepAlive(noShapes);
            System.GC.KeepAlive(noLods);
            var surfaces = mesh.Get("_surfaces").AsGodotArray();
            if (surfaces.Count > 0)
                _warmSurface = surfaces[0].AsGodotDictionary();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"CustomShaderCache: no warm-up surface, first draws will compile: {ex.Message}");
        }
    }

    // off-render-thread mesh makes Godot wait here for variants and pipelines instead of on the first frame that
    // draws it
    // also keeps only two shaders variants in godots worker pool at a time outside a world load -xlinka
    private static void Warm(Shader shader)
    {
        if (_warmSurface == null)
            return;
        var material = new ShaderMaterial { Shader = shader };
        var surface = _warmSurface.Duplicate();
        surface["material"] = material;
        var mesh = new ArrayMesh();
        mesh.Set("_surfaces", new global::Godot.Collections.Array { surface });
        mesh.Dispose();
        material.Dispose();
    }
    private static void StartPumping()
    {
        if (_pumping || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _pumping = true;
        tree.ProcessFrame += Pump;
    }

    // The current world still has to draw both eyes while the next one builds.
    private static bool CanBoostShaderBuilds()
    {
        if (ViewLatch.On && !Lumora.Core.Engine.UseConstrainedResources)
            return false;
        var manager = Lumora.Core.Engine.Current?.WorldManager;
        return manager?.PendingFocusWorld is { IsDestroyed: false } pending && !ReferenceEquals(pending, manager.FocusedWorld);
    }

    // a surface on its loading look is waiting for exactly these builds. the load builders stopped at the reveal and two
    // builders carried the rest, a heavy world's last surfaces came off the look 44 to 50 s in. they keep going now till
    // the last waiting shader lands, 30 to 34 s. not with a headset on, where the frame comes first, and not while a
    // world loads, where they held its start back a second - xlinka
    private static bool SkinUp()
        => Pending > 0 && !ViewLatch.On && Lumora.Core.Engine.Current?.WorldManager is { } manager && !manager.AnyWorldLoading();

    private static void Pump()
    {
        if (_inPump)
            return;
        _inPump = true;
        try
        {
            PumpReady();
        }
        finally
        {
            _inPump = false;
        }
    }

    private static void PumpReady()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("CustomShaderCache");
        long started = Stopwatch.GetTimestamp();
        long until = started + (long)(LandBudgetMs * Stopwatch.Frequency / 1000.0);
        bool building = CanBoostShaderBuilds();
        bool boost = building || SkinUp();
        if (boost != _boosted.IsSet)
        {
            if (boost)
                _boosted.Set();
            else
                _boosted.Reset();
        }

        while (Stopwatch.GetTimestamp() < until && _built.TryDequeue(out var done))
            _landing.Enqueue(new Landing(done.Source, done.Shader, done.LandAt));
        // nothing of a world held out of view draws before its reveal, and its last pipelines finish behind the hold
        long now = building ? long.MaxValue : started;
        int candidates = _landing.Count;
        while (Stopwatch.GetTimestamp() < until)
        {
            if (_activeLanding == null)
            {
                if (candidates-- <= 0)
                    break;
                var next = _landing.Dequeue();
                if (next.LandAt > now && next.Shader != null)
                {
                    _landing.Enqueue(next);
                    continue;
                }
                _activeLanding = next;
                _waiting.TryGetValue(next.Source, out next.Callbacks);
                // a file's shader is kept by ShaderFiles, not by this cache's own LRU
                if (next.Shader != null && !next.Source.StartsWith(FileKey, StringComparison.Ordinal))
                    Keep(next.Source, next.Shader);
            }

            var landing = _activeLanding;
            if (landing.Shader != null && landing.Callbacks is { } callbacks && landing.NextCallback < callbacks.Count)
            {
                var ready = callbacks[landing.NextCallback++];
                try
                {
                    ready(landing.Shader);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"CustomShaderCache: a material callback failed: {ex.Message}");
                }
                if (landing.NextCallback < callbacks.Count)
                    continue;
            }

            // keep IsBuilding and the loading count until every material has landed, not just the first - xlinka
            _waiting.Remove(landing.Source);
            _late.TryRemove(landing.Source, out _);
            if (_waitingFirst.Remove(landing.Source))
                Interlocked.Decrement(ref _pending);
            _activeLanding = null;
        }

        if (_waiting.Count == 0 && _landing.Count == 0 && _activeLanding == null && _built.IsEmpty
            && global::Godot.Engine.GetMainLoop() is SceneTree tree)
        {
            tree.ProcessFrame -= Pump;
            _pumping = false;
            _boosted.Reset();
        }
    }
}
