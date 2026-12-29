// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security.Integrity;

public enum IntegrityMode
{
    // stamped build, every loaded managed assembly must be a file in the signed release list
    Release,
    // source tree build, only known patchers count since nothing lists what a dev build holds
    Development,
    // assemblies that arent files on disk like Android, only known patchers count
    Packaged,
}

// native libraries and Reflection.Emit assemblies are excluded from integrity checks
// do not compare method-entry bytes: tiered compilation rewrites runtime stubs - xlinka
public static class GameIntegrity
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(20);

    private static readonly string[] Patchers =
    {
        "0Harmony", "Harmony", "Lib.Harmony", "MonoMod", "Mono.Cecil", "BepInEx", "MelonLoader", "Doorstop",
        "Reloaded.Hooks", "EasyHook", "MinHook", "Dobby",
    };

    private static readonly object Gate = new();
    private static readonly ConditionalWeakTable<Assembly, object> Seen = new();
    private static readonly SortedSet<string> Findings = new(StringComparer.Ordinal);
    private static readonly SortedSet<string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> FileHashes = new(StringComparer.Ordinal);
    private static readonly ManualResetEventSlim ReadyEvent = new(false);

    private static bool _started;
    private static IntegrityMode _mode;
    private static ReleaseManifest? _manifest;
    private static string _manifestProblem = string.Empty;
    private static volatile bool _listRead;
    private static int _revision;
    private static int _checked;
    private static Timer? _sweep;

    // raised once, off the main thread, when the startup check is done
    public static event Action? Settled;

    // raised off the main thread whenever a later check finds something new
    public static event Action? Changed;

    public static IntegrityMode Mode { get { Start(); return _mode; } }

    public static bool IsReady => ReadyEvent.IsSet;

    // bumped on every new finding, so callers can detect a stale verdict
    public static int Revision { get { lock (Gate) return _revision; } }

    public static bool IsModified
    {
        get
        {
            WaitReady();
            lock (Gate) return Findings.Count > 0;
        }
    }

    // "clean", or "modified <sha-256 of every finding>". same changes give the same text, so those games can join
    public static string Verdict
    {
        get
        {
            WaitReady();
            lock (Gate)
            {
                if (Findings.Count == 0)
                    return "clean";
                var digest = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", Findings)));
                return "modified " + Convert.ToHexString(digest).ToLowerInvariant();
            }
        }
    }

    public static string Describe()
    {
        lock (Gate)
            return string.Join(", ", Names);
    }

    public static void Start()
    {
        lock (Gate)
        {
            if (_started)
                return;
            _started = true;
            _mode = PickMode(out var home);
            // hook before the first check so nothing loaded in between gets missed
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            _ = Task.Run(() => FirstLook(home));
        }
    }

    public static void WaitReady()
    {
        Start();
        if (!ReadyEvent.IsSet && !ReadyEvent.Wait(ReadyWait))
            LumoraLogger.Warn("[integrity] the startup check is still running; answering with what it has so far");
    }

    private static IntegrityMode PickMode(out string home)
    {
        home = string.Empty;
        try
        {
            home = Path.GetDirectoryName(typeof(GameIntegrity).Assembly.Location) ?? string.Empty;
        }
        catch
        {
            home = string.Empty;
        }
        if (OperatingSystem.IsAndroid() || home.Length == 0)
            return IntegrityMode.Packaged;
        return BuildIdentity.IsRelease ? IntegrityMode.Release : IntegrityMode.Development;
    }

    private static void FirstLook(string home)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            if (_mode == IntegrityMode.Release)
            {
                var manifest = ReleaseManifest.Load(Path.Combine(home, ReleaseManifest.FileName), BuildInfo.Version, out var problem);
                lock (Gate)
                {
                    _manifest = manifest;
                    _manifestProblem = problem;
                }
                if (manifest == null)
                    Add(ReleaseManifest.FileName, ReleaseManifest.FileName + "|" + problem, raise: false);
            }
            _listRead = true;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                Look(assembly, raise: false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"[integrity] startup check failed: {ex.Message}");
            if (_mode == IntegrityMode.Release && !_listRead)
                Add(ReleaseManifest.FileName, ReleaseManifest.FileName + "|check failed", raise: false);
        }
        finally
        {
            _listRead = true;
            ReadyEvent.Set();
        }

        string summary;
        lock (Gate)
        {
            summary = Findings.Count == 0
                ? "clean"
                : "MODIFIED: " + string.Join("; ", Findings);
        }
        string against = _mode switch
        {
            IntegrityMode.Release => _manifest != null
                ? $"against the signed list of release {_manifest.Version} ({_manifest.FileCount} files)"
                : $"with no usable release list ({_manifestProblem})",
            IntegrityMode.Development => "as a development build (patchers only)",
            _ => "as a packaged build (patchers only)",
        };
        LumoraLogger.Log($"[integrity] {_checked} assemblies checked {against} in {watch.ElapsedMilliseconds} ms: {summary}");

        _sweep = new Timer(_ => Sweep(), null, SweepInterval, SweepInterval);
        try { Settled?.Invoke(); }
        catch (Exception ex) { LumoraLogger.Warn($"[integrity] settled handler threw: {ex.Message}"); }
    }

    private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs args)
    {
        var assembly = args.LoadedAssembly;
        if (assembly == null || assembly.IsDynamic)
            return;
        // don't hash on whatever thread loaded it, push it to the pool
        ThreadPool.QueueUserWorkItem(_ => Look(assembly, raise: true));
    }

    private static void Sweep()
    {
        if (!ReadyEvent.IsSet)
            return;
        try
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                Look(assembly, raise: true);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[integrity] sweep failed: {ex.Message}");
        }
    }

    private static void Look(Assembly assembly, bool raise)
    {
        // loaded before the list was read, the first check's full pass runs after and covers it
        if (!_listRead)
            return;
        lock (Gate)
        {
            if (Seen.TryGetValue(assembly, out _))
                return;
            Seen.Add(assembly, Gate);
            _checked++;
        }

        string? finding;
        try
        {
            finding = Judge(assembly);
        }
        catch (Exception ex)
        {
            finding = $"{SafeName(assembly)}|unreadable {ex.GetType().Name}";
        }
        if (finding != null)
            Add(SafeName(assembly), finding, raise && ReadyEvent.IsSet);
    }

    // null when it's what this build ships, else "name|evidence" with the file hash, or "image" for one loaded from memory
    private static string? Judge(Assembly assembly)
    {
        if (assembly.IsDynamic)
            return null;

        string name = SafeName(assembly);
        bool patcher = IsPatcher(name);
        string location = string.Empty;
        try
        {
            location = assembly.Location;
        }
        catch
        {
            location = string.Empty;
        }

        switch (_mode)
        {
            case IntegrityMode.Release:
                {
                    ReleaseManifest? manifest;
                    lock (Gate)
                        manifest = _manifest;
                    // no usable list and the verdict already says so. listing files on top would make two copies of one
                    // build differ on assembly load order
                    if (manifest == null)
                        return patcher ? $"{name}|{Evidence(location)}" : null;
                    if (location.Length == 0)
                        return $"{name}|image";
                    var hash = HashFile(location);
                    if (hash == null)
                        return $"{name}|unreadable file";
                    return manifest.Allows(Path.GetFileName(location), hash) ? null : $"{name}|{hash}";
                }
            default:
                return patcher ? $"{name}|{Evidence(location)}" : null;
        }
    }

    private static void Add(string name, string finding, bool raise)
    {
        lock (Gate)
        {
            if (!Findings.Add(finding))
                return;
            Names.Add(name);
            _revision++;
        }
        LumoraLogger.Warn($"[integrity] not part of this build: {finding}");
        if (!raise)
            return;
        try { Changed?.Invoke(); }
        catch (Exception ex) { LumoraLogger.Warn($"[integrity] change handler threw: {ex.Message}"); }
    }

    private static bool IsPatcher(string name)
    {
        foreach (var patcher in Patchers)
        {
            if (name.StartsWith(patcher, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // hash assemblies loaded from files. Match generated in-memory modules by name because their IDs
    // change each run; the file-backed generator is hashed separately - xlinka
    private static string Evidence(string location)
        => (location.Length > 0 ? HashFile(location) : null) ?? "image";

    private static string SafeName(Assembly assembly)
    {
        try { return assembly.GetName().Name ?? "unnamed"; }
        catch { return "unnamed"; }
    }

    private static string? HashFile(string path)
    {
        lock (FileHashes)
        {
            if (FileHashes.TryGetValue(path, out var known))
                return known;
        }
        string? hash;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                1 << 16, FileOptions.SequentialScan);
            hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch
        {
            hash = null;
        }
        lock (FileHashes)
            FileHashes[path] = hash;
        return hash;
    }
}
