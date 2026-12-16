// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Scripting;

public static class ScriptEnvironment
{
    private const int MaxCachedCompiles = 256;

    private static readonly object _lock = new();
    private static readonly object _registryLock = new();
    private static readonly Dictionary<string, CompileResult> _compiled = new();
    private static readonly Dictionary<string, ScriptCompileRecord> _records = new();
    private static readonly Queue<string> _order = new();
    private static readonly Dictionary<string, Task<CompileResult>> _running = new();
    private static readonly List<Assembly> _nodeAssemblies = new();
    private static volatile NodeRegistry? _registry;
    private static int _warming;
    private static double _registryScanMs;
    private static int _compiles;
    private static int _hits;
    private static double _compileMs;
    private static double _slowestMs;
    private static ScriptCompileRecord _last;

    // built once and never changed after, so worker compiles and the world thread editor share it
    public static NodeRegistry Registry
    {
        get
        {
            var registry = _registry;
            if (registry != null)
                return registry;
            lock (_registryLock)
            {
                if (_registry != null)
                    return _registry;

                long start = Stopwatch.GetTimestamp();
                RegisterTypes();
                var assemblies = new List<Assembly> { typeof(ScriptNode).Assembly, typeof(ScriptEnvironment).Assembly };
                assemblies.AddRange(_nodeAssemblies);
                var scanned = NodeRegistry.Scan(assemblies);
                _registryScanMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                foreach (var problem in scanned.Problems)
                    LumoraLogger.Warn($"Loom: node left out: {problem}");
                _registry = scanned;
                return scanned;
            }
        }
    }

    // extra node assembly, scanned after the two fixed ones
    // the registry is built once for every compile so this only counts before that. a later call is ignored and logged
    public static void AddNodeAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (_registryLock)
        {
            if (_registry != null)
            {
                LumoraLogger.Warn($"Loom: nodes of {assembly.GetName().Name} came after the registry was built and are left out");
                return;
            }
            if (!_nodeAssemblies.Contains(assembly))
                _nodeAssemblies.Add(assembly);
        }
    }

    // node scan on a worker so the first graph check or run doesn't wait for it on the world thread
    public static void WarmUp()
    {
        if (_registry == null && Interlocked.Exchange(ref _warming, 1) == 0)
            Task.Run(() => _ = Registry);
    }

    public static ScriptCompileStats CompileStats
    {
        get
        {
            lock (_lock)
                return new ScriptCompileStats(_compiles, _hits, _compiled.Count, _compileMs, _slowestMs, _last, _registryScanMs);
        }
    }

    public static int Compiling
    {
        get
        {
            lock (_lock)
                return _running.Count;
        }
    }

    // has to run before the first registry scan, node ports use these types
    public static void RegisterTypes()
    {
        ScriptTypes.RegisterHandle("slot", typeof(Slot));
        ScriptTypes.RegisterHandle("user", typeof(User));
        ScriptTypes.RegisterHandle("component", typeof(Component));
        ScriptTypes.RegisterGenericHandle("field", typeof(IField<>));
        ScriptTypes.RegisterHandle("anyfield", typeof(IField));
        ScriptTypes.RegisterHandle("audioclip", typeof(IAssetProvider<AudioClip>));
        ScriptTypes.RegisterHandle("texture", typeof(IAssetProvider<TextureAsset>));
        ScriptTypes.RegisterHandle("material", typeof(IAssetProvider<MaterialAsset>));
        // procedural meshes aren't asset providers but are still meshes
        // a reference that only takes a loaded asset still reads as this type and refuses the rest on write
        ScriptTypes.RegisterHandle("mesh", typeof(Components.Meshes.IMeshSource));
        ScriptTypes.RegisterStandIn(typeof(IAssetProvider<MeshDataAsset>), "mesh");
        ScriptTypes.RegisterHandle("font", typeof(IAssetProvider<FontSet>));
        ScriptTypes.RegisterHandle("animation", typeof(IAssetProvider<AnimationAsset>));
        ScriptTypes.RegisterHandle("cubemap", typeof(IAssetProvider<CubemapAsset>));
        ScriptTypes.RegisterHandle("volumeTexture", typeof(IAssetProvider<VolumeTextureAsset>));
        ScriptTypes.RegisterHandle("camera", typeof(Camera));
        ScriptTypes.RegisterHandle("probe", typeof(ReflectionProbe));
        // an equippable tool, what a tool variable or a tool list entry reads as
        ScriptTypes.RegisterHandle("tool", typeof(Components.Interaction.ToolItem));
        ScriptTypes.RegisterHandle("playback", typeof(SyncPlayback));
        ScriptTypes.RegisterHandle("reference", typeof(ISyncRef));
        // a components synced list, the World/Lists nodes check what its entries hold when they run
        ScriptTypes.RegisterHandle("syncList", typeof(Networking.Sync.ISyncList));
        ScriptTypes.RegisterHandle("joinrequest", typeof(JoinRequest));
        // a world open on this machine, and the orb or portal that names one
        ScriptTypes.RegisterHandle("world", typeof(ScriptWorld));
        ScriptTypes.RegisterHandle("worldLink", typeof(WorldLink));
        ScriptTypes.RegisterEnum("httpmethod", typeof(Lumora.Core.Networking.Web.WebMethod));
        ScriptTypes.RegisterEnum("slotAxis", typeof(SlotAxis));
        ScriptTypes.RegisterEnum("actionButton", typeof(ActionButton));
        ScriptTypes.RegisterEnum("bodyPart", typeof(BodyPart));
        ScriptTypes.RegisterEnum("userPoint", typeof(UserPoint));
        // enums the user and body nodes read that no component field registers. a name already registered is left alone
        foreach (var (name, type) in new[]
        {
            ("fingerSegmentType", typeof(Lumora.Core.Input.FingerSegmentType)),
            ("headOutputDevice", typeof(HeadOutputDevice)),
            ("platform", typeof(Platform)),
            ("desktopViewMode", typeof(DesktopViewMode)),
        })
        {
            try
            {
                ScriptTypes.RegisterEnum(name, type);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
            }
        }
        // no component field has it, the scan below wouldn't find it
        ScriptTypes.RegisterEnum("locomotionKind", typeof(LocomotionKind));
        // the face read nodes take these and no component field would register them otherwise
        ScriptTypes.RegisterEnum("viseme", typeof(Components.Avatar.Viseme));
        ScriptTypes.RegisterEnum("mouthShape", typeof(Lumora.Core.Input.MouthShape));
        // live connection a script opened, a handle like any other, kept in a Stored Value to send through
        ScriptTypes.RegisterHandle("websocket", typeof(Lumora.Core.Networking.Web.ScriptWebSocket));
        ScriptTypes.RegisterHandle("websocketClient", typeof(Components.Network.WebSocketClient));
        // OSC, the two components nodes bind to plus a received message
        ScriptTypes.RegisterHandle("oscReceiver", typeof(Components.Network.OscReceiver));
        ScriptTypes.RegisterHandle("oscSender", typeof(Components.Network.OscSender));
        ScriptTypes.RegisterHandle("oscMessage", typeof(Lumora.Core.Networking.Osc.OscMessage));
        // DMX nodes take any transport, only Find Nodes is protocol-specific
        ScriptTypes.RegisterHandle("dmxSender", typeof(Components.Network.DmxSender));
        ScriptTypes.RegisterHandle("dmxReceiver", typeof(Components.Network.DmxReceiver));
        ScriptTypes.RegisterHandle("artNetSender", typeof(Components.Network.ArtNetSender));
        ScriptTypes.RegisterHandle("artNetReceiver", typeof(Components.Network.ArtNetReceiver));
        ScriptTypes.RegisterHandle("sacnSender", typeof(Components.Network.SacnSender));
        ScriptTypes.RegisterHandle("sacnReceiver", typeof(Components.Network.SacnReceiver));
        ScriptTypes.RegisterStruct("reverbSettings", typeof(Lumora.Audio.ReverbSettings));
        ScriptTypes.RegisterHandle("reverbEffect", typeof(Components.Audio.ReverbEffect));
        ScriptTypes.RegisterHandle("reverbZone", typeof(Components.Audio.ReverbZone));
        ScriptTypes.RegisterHandle("audioAnalyzer", typeof(Components.Audio.AudioAnalyzer));
        ScriptTypes.RegisterHandle("phrasebook", typeof(Components.Utility.Phrasebook));
        ScriptTypes.RegisterEnum("windowShape", typeof(Lumora.Audio.WindowShape));
        ScriptTypes.RegisterEnum("frequencyScale", typeof(Lumora.Audio.FrequencyScale));

        // every enum used in a component field, named with the first letter lowercased so Get Field and Set Field
        // reach those fields
        // two enums with one name, first one wins
        foreach (var type in GenericComponentTypes.EnumTypes)
        {
            var name = char.ToLowerInvariant(type.Name[0]) + type.Name[1..];
            try
            {
                ScriptTypes.RegisterEnum(name, type);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
            }
        }
        ScriptAssetEnums.Register();

        // renamed types answer to their old script names, renamed enum values to their old spelling - xlinka
        foreach (var (former, current) in WorkerManager.RenamedTypeNames())
        {
            if (!WorkerManager.TryGetType(current, out var renamed) || renamed == null)
                continue;
            string simple = former[(former.LastIndexOf('.') + 1)..];
            int tick = simple.IndexOf('`');
            if (tick > 0)
                simple = simple[..tick];
            if (simple.Length > 0)
                ScriptTypes.RegisterFormerName(char.ToLowerInvariant(simple[0]) + simple[1..], renamed);
        }
        ScriptCodecs.FormerEnumValue = FormerEnumValue;
    }

    private static object? FormerEnumValue(Type type, string name)
    {
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            foreach (OldNameAttribute old in field.GetCustomAttributes(typeof(OldNameAttribute), false))
            {
                foreach (var oldName in old.OldNames)
                {
                    if (string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase))
                        return field.GetValue(null);
                }
            }
        }
        return null;
    }

    public static CompileResult Compile(ScriptGraph graph) => Compile(graph, out _, out _);

    // runs on the calling thread. record is the compile that made the result, cached or not
    public static CompileResult Compile(ScriptGraph graph, out ScriptCompileRecord record, out bool cached)
    {
        var hash = graph.ComputeHash();
        if (TryGetCached(hash, out var hit, out record))
        {
            cached = true;
            return hit;
        }
        cached = false;
        return CompileFresh(graph, hash, out record);
    }

    public static bool TryGetCached(string hash, out CompileResult result) => TryGetCached(hash, out result, out _);

    public static bool TryGetCached(string hash, out CompileResult result, out ScriptCompileRecord record)
    {
        lock (_lock)
        {
            if (_compiled.TryGetValue(hash, out result!))
            {
                _hits++;
                record = _records.GetValueOrDefault(hash);
                return true;
            }
        }
        record = default;
        return false;
    }

    // runs on a worker. task never faults, result is cached before completion so awaiters find it there
    public static Task<CompileResult> CompileAsync(ScriptGraph graph, string? hash = null)
    {
        hash ??= graph.ComputeHash();
        lock (_lock)
        {
            if (_compiled.TryGetValue(hash, out var hit))
            {
                _hits++;
                return Task.FromResult(hit);
            }
            if (_running.TryGetValue(hash, out var running))
                return running;
            var key = hash;
            var task = Task.Run(() => CompileOnWorker(graph, key));
            _running[hash] = task;
            return task;
        }
    }

    private static CompileResult CompileOnWorker(ScriptGraph graph, string hash)
    {
        try
        {
            var result = CompileFresh(graph, hash, out _);
            // prepares link imports and native code here so the world thread doesn't
            foreach (var overload in result.Imports)
                _ = overload.Invoker;
            foreach (var entry in result.NodeCalls)
                _ = entry.Overload.Invoker;
            foreach (var entry in result.Events)
                ScriptContext.WarmCause(entry.PayloadType);
            result.PrepareNative();
            return result;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Loom: a compile could not run: {ex}");
            return CompileResult.Unrun(hash, "the compiler could not run: " + ex.Message);
        }
        finally
        {
            lock (_lock)
                _running.Remove(hash);
        }
    }

    private static CompileResult CompileFresh(ScriptGraph graph, string hash, out ScriptCompileRecord record)
    {
        var registry = Registry;
        long start = Stopwatch.GetTimestamp();
        var result = ScriptCompiler.Compile(graph, registry);
        record = new ScriptCompileRecord(hash, Stopwatch.GetElapsedTime(start).TotalMilliseconds, result.Module?.Length ?? 0,
            graph.Nodes.Count, result.Success, Thread.CurrentThread.IsThreadPoolThread);
        lock (_lock)
        {
            if (!_compiled.ContainsKey(hash))
            {
                while (_compiled.Count >= MaxCachedCompiles && _order.Count > 0)
                {
                    var oldest = _order.Dequeue();
                    _compiled.Remove(oldest);
                    _records.Remove(oldest);
                }
                _order.Enqueue(hash);
            }
            _compiled[hash] = result;
            _records[hash] = record;
            _compiles++;
            _compileMs += record.Milliseconds;
            if (record.Milliseconds > _slowestMs)
                _slowestMs = record.Milliseconds;
            _last = record;
        }
        return result;
    }

    public static bool TryGetCompileRecord(string hash, out ScriptCompileRecord record)
    {
        lock (_lock)
            return _records.TryGetValue(hash, out record);
    }
}
