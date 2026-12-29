// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets;

// moves the cache folder by copying it while the game keeps using the old one read only, the switch happens at the
// next start before anything opens the folders (CacheLocation.Resolve). live re-pointing would race every open file,
// the Temp to Assets renames and every cache holding a path, for a setting people change once -xlinka
public static class CacheMover
{
    public enum Stage
    {
        Idle,
        Moving,
        Moved,
        Failed,
    }

    public enum Refusal
    {
        None,
        Same,
        Network,
        Inside,
        CantWrite,
        NoRoom,
        RanOut,
        CopyFailed,
    }

    // never fill a drive to the brim, the rest of the machine needs room too
    public const long Spare = 1L << 30;
    public const string SubFolder = "LumoraCache";

    // a move people asked for goes faster than sealing, loads still go first
    private const double BytesPerSecond = 64.0 * 1024 * 1024;
    private static readonly TimeSpan LongestYield = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ResumeAfter = TimeSpan.FromSeconds(60);
    private const long FreeCheckEvery = 256L << 20;
    private const int CopyBuffer = 1 << 20;

    private static volatile Stage _stage;
    private static volatile Refusal _why;
    private static volatile string _target = string.Empty;
    private static long _total, _copied, _freeThere;
    private static int _version;
    private static CancellationTokenSource? _stop;

    public static Stage Now => _stage;
    public static Refusal Why => _why;
    public static string Target => _target;
    public static long Total => Interlocked.Read(ref _total);
    public static long Copied => Interlocked.Read(ref _copied);
    public static long FreeThere => Interlocked.Read(ref _freeThere);

    // bumps on every change worth redrawing, progress included
    public static int Version => Volatile.Read(ref _version);

    private static void Bump() => Interlocked.Increment(ref _version);

    // MEASURING

    private readonly record struct Entry(string From, string Relative, long Size, DateTime Written);

    // everything that moves under root. partial downloads, half written temp files and the glyph cache stay
    private static List<Entry> List(string root)
    {
        var files = new List<Entry>();
        foreach (var part in CacheLocation.Parts)
        {
            string folder = CacheLocation.PartOf(root, part);
            if (!Directory.Exists(folder))
                continue;
            Walk(new DirectoryInfo(folder), part, files, part == CacheLocation.Downloads);
        }
        return files;
    }

    private static void Walk(DirectoryInfo folder, string relative, List<Entry> files, bool downloads)
    {
        try
        {
            foreach (var file in folder.EnumerateFiles())
            {
                if (file.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || file.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                    continue;
                files.Add(new Entry(file.FullName, Path.Combine(relative, file.Name), file.Length, file.LastWriteTimeUtc));
            }
            foreach (var sub in folder.EnumerateDirectories())
            {
                if (downloads && sub.Name is ".partial" or "fonts")
                    continue;
                Walk(sub, Path.Combine(relative, sub.Name), files, downloads);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn($"Cache folder: could not read '{folder.FullName}': {ex.Message}");
        }
    }

    // bytes that would move, walks the disk so never on the main thread
    public static long Measure(string root) => List(root).Sum(entry => entry.Size);

    // the drive or mount a path lands on, the longest root that holds it so a Linux mount point beats /
    public static string? MountOf(string path, IEnumerable<string> roots)
    {
        string? best = null;
        foreach (var root in roots)
        {
            if (CacheLocation.Within(path, root) && (best == null || CacheLocation.Normal(root).Length > CacheLocation.Normal(best).Length))
                best = root;
        }
        return best;
    }

    private static DriveInfo? DriveFor(string path)
    {
        try
        {
            var drives = DriveInfo.GetDrives();
            string? root = MountOf(path, drives.Select(drive => drive.RootDirectory.FullName));
            return root == null ? null : drives.First(drive => drive.RootDirectory.FullName == root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // -1 when it can't be told
    public static long FreeOn(string path)
    {
        try
        {
            return DriveFor(path) is { IsReady: true } drive ? drive.AvailableFreeSpace : -1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    // C: on Windows, the mount point anywhere else
    public static string DriveName(string path)
    {
        string root = DriveFor(path)?.RootDirectory.FullName ?? Path.GetPathRoot(CacheLocation.Normal(path)) ?? path;
        return root.Length > 1 ? root.TrimEnd('\\', '/') : root;
    }

    // the typed folder starts on a removable card or stick when one is in (a Steam Deck's SD card), the folder in use
    // otherwise
    public static string Suggest()
    {
        if (!OperatingSystem.IsLinux())
            return CacheLocation.Root;
        try
        {
            return Suggest(DriveInfo.GetDrives().Where(drive => drive.IsReady).Select(drive => drive.RootDirectory.FullName), CacheLocation.Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CacheLocation.Root;
        }
    }

    public static string Suggest(IEnumerable<string> mounts, string fallback)
    {
        foreach (var mount in mounts)
        {
            if (mount.StartsWith("/run/media/", StringComparison.Ordinal) || mount.StartsWith("/media/", StringComparison.Ordinal))
                return mount.TrimEnd('/') + "/" + SubFolder;
        }
        return fallback;
    }

    public static string Size(long bytes)
        => bytes >= 100_000_000_000 ? $"{bytes / 1e9:0} GB" : bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.0} GB" : $"{System.Math.Max(0, bytes) / 1e6:0} MB";

    // CHECKING

    // an empty folder or one of ours is taken as it is, anything else gets its own LumoraCache inside so picking E:\
    // never sprays folders across the drive
    public static string Settle(string picked)
    {
        string folder = CacheLocation.Normal(picked.Trim().Trim('"'));
        if (CacheLocation.Same(folder, CacheLocation.DefaultRoot) || !Directory.Exists(folder) || CacheLocation.Whole(folder)
            || string.Equals(Path.GetFileName(folder), SubFolder, StringComparison.OrdinalIgnoreCase))
            return folder;
        try
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any())
                return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return Path.Combine(folder, SubFolder);
    }

    public static Refusal Check(string target, long need, out long free)
    {
        free = -1;
        if (target.StartsWith(@"\\", StringComparison.Ordinal) || target.StartsWith("//", StringComparison.Ordinal))
            return Refusal.Network;
        if (!Path.IsPathFullyQualified(target))
            return Refusal.CantWrite;
        string root = CacheLocation.Root;
        if (CacheLocation.Same(target, root))
            return Refusal.Same;
        // inside the folder in use or holding it, or anywhere in the data folder bar its own LocalDB
        if (CacheLocation.Within(target, root) || CacheLocation.Within(root, target)
            || !CacheLocation.Same(target, CacheLocation.DefaultRoot) && CacheLocation.Within(target, PathResolver.Root))
            return Refusal.Inside;
        string? made = TopMissing(target);
        bool writable = CacheLocation.Writable(target);
        // the probe makes the whole path, a check alone leaves none of it behind
        for (string? folder = made == null ? null : target; folder != null; folder = Path.GetDirectoryName(folder))
        {
            DeleteIfEmpty(folder);
            if (CacheLocation.Same(folder, made!))
                break;
        }
        if (!writable)
            return Refusal.CantWrite;
        free = FreeOn(target);
        return free >= 0 && free < need + Spare ? Refusal.NoRoom : Refusal.None;
    }

    // the highest folder of the path that isn't there yet, null when it all is
    private static string? TopMissing(string path)
    {
        string? top = null;
        for (string? folder = CacheLocation.Normal(path); folder != null && !Directory.Exists(folder); folder = Path.GetDirectoryName(folder))
            top = folder;
        return top;
    }

    // a pick that didn't pass, shown on the settings row till the next one
    public static void Refuse(string target, Refusal why, long free, long need = 0)
    {
        if (_stage == Stage.Moving)
            return;
        _target = target;
        Interlocked.Exchange(ref _freeThere, free);
        Interlocked.Exchange(ref _total, need);
        _why = why;
        _stage = Stage.Failed;
        Bump();
    }

    public static void Clear()
    {
        if (_stage is Stage.Failed)
        {
            _stage = Stage.Idle;
            _why = Refusal.None;
            Bump();
        }
    }

    // COPYING

    public static void Start(string target, long free)
    {
        if (_stage == Stage.Moving)
            return;
        // a marker left from an old copy would make this one look finished before it is
        TryDelete(Path.Combine(target, CacheLocation.MarkerName));
        Settings.WriteValue(CacheLocation.NextKey, target);
        Interlocked.Exchange(ref _freeThere, free);
        Begin(CacheLocation.Root, target);
    }

    private static void Begin(string from, string target)
    {
        var stop = new CancellationTokenSource();
        Interlocked.Exchange(ref _stop, stop)?.Dispose();
        _target = target;
        Interlocked.Exchange(ref _total, 0);
        Interlocked.Exchange(ref _copied, 0);
        _why = Refusal.None;
        _stage = Stage.Moving;
        Bump();
        // nothing resealed or trimmed under the copy, whatever still changes goes across at the switch
        CacheSealing.Stop();
        AssetCacheBudget.Stop();
        Logger.Log($"Cache folder: copying '{from}' to '{target}'");
        _ = Task.Run(() => CopyAsync(from, target, stop.Token));
    }

    private static async Task CopyAsync(string from, string target, CancellationToken token)
    {
        var why = Refusal.None;
        bool stopped = false;
        try
        {
            var files = List(from);
            Interlocked.Exchange(ref _total, files.Sum(entry => entry.Size));
            Bump();
            long sinceCheck = 0;
            foreach (var entry in files)
            {
                token.ThrowIfCancellationRequested();
                if (sinceCheck >= FreeCheckEvery)
                {
                    sinceCheck = 0;
                    long free = FreeOn(target);
                    if (free >= 0 && free < Spare)
                    {
                        why = Refusal.RanOut;
                        break;
                    }
                }
                long wrote = await CopyOneAsync(entry, Where(target, entry.Relative), token).ConfigureAwait(false);
                Interlocked.Add(ref _copied, entry.Size);
                sinceCheck += wrote;
                Bump();
                if (wrote > 0)
                    await Pace(wrote, token).ConfigureAwait(false);
            }
            if (why == Refusal.None)
                File.WriteAllText(Path.Combine(target, CacheLocation.MarkerName), "lumora cache folder\n");
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }
        catch (IOException ex) when (Full(ex))
        {
            why = Refusal.RanOut;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn($"Cache folder: copy to '{target}' failed: {ex.Message}");
            why = Refusal.CopyFailed;
        }
        finally
        {
            CacheSealing.Start();
            AssetCacheBudget.Start();
        }

        if (!stopped && why == Refusal.None)
        {
            Logger.Log($"Cache folder: copied {Size(Copied)} to '{target}', it switches at the next start");
            _stage = Stage.Moved;
            Bump();
            return;
        }
        // stopped or failed: what was copied goes and nothing changes
        Remove(target);
        Settings.DeleteValue(CacheLocation.NextKey);
        if (stopped)
        {
            Logger.Log($"Cache folder: copy to '{target}' stopped");
            _stage = Stage.Idle;
        }
        else
        {
            Interlocked.Exchange(ref _freeThere, FreeOn(target));
            _why = why;
            _stage = Stage.Failed;
        }
        Bump();
    }

    // bytes written, 0 when it was there already or went missing under the copy (trimmed, nothing to carry)
    private static async Task<long> CopyOneAsync(Entry entry, string to, CancellationToken token)
    {
        var there = new FileInfo(to);
        if (there.Exists && there.Length == entry.Size && there.LastWriteTimeUtc >= entry.Written)
            return 0;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        string temp = to + ".tmp";
        try
        {
            await using (var source = new FileStream(entry.From, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, CopyBuffer, useAsync: true))
            await using (var copy = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, CopyBuffer, useAsync: true))
                await source.CopyToAsync(copy, CopyBuffer, token).ConfigureAwait(false);
            File.Move(temp, to, overwrite: true);
            File.SetLastWriteTimeUtc(to, entry.Written);
            return entry.Size;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            TryDelete(temp);
            return 0;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    // 0x70 and 0x27, disk full and handle disk full. ENOSPC is 28 elsewhere
    private static bool Full(IOException ex)
        => (ex.HResult & 0xFFFF) is 0x70 or 0x27 || !OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == 28;

    private static async Task Pace(long bytes, CancellationToken token)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(bytes / BytesPerSecond * 1000.0), token).ConfigureAwait(false);
        var until = DateTime.UtcNow + LongestYield;
        while (Networking.AssetFetcher.InFlight > 0 && DateTime.UtcNow < until)
            await Task.Delay(250, token).ConfigureAwait(false);
    }

    public static void Stop() => _stop?.Cancel();

    // a finished copy waiting for the next start is dropped again, the folder stays where it is
    public static void Undo()
    {
        if (_stage != Stage.Moved)
            return;
        string target = _target;
        Settings.DeleteValue(CacheLocation.NextKey);
        _stage = Stage.Idle;
        Bump();
        _ = Task.Run(() => Remove(target));
    }

    // AT START

    // from to, before anything opens either. onlyMissing for a fallback run's files, everything newer otherwise
    public static bool CatchUp(string from, string to, bool onlyMissing)
    {
        int copied = 0, failed = 0;
        foreach (var entry in List(from))
        {
            string dest = Where(to, entry.Relative);
            if (onlyMissing && File.Exists(dest))
                continue;
            try
            {
                if (CopyOneAsync(entry, dest, CancellationToken.None).GetAwaiter().GetResult() > 0)
                    copied++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }
        if (copied > 0 || failed > 0)
            Logger.Log($"Cache folder: carried {copied} newer file(s) from '{from}' to '{to}'" + (failed > 0 ? $", {failed} couldn't be copied" : ""));
        return failed == 0;
    }

    // the same file under another root, the downloads part sits elsewhere for the default
    private static string Where(string root, string relative)
    {
        string part = Part(relative);
        string rest = relative.Length > part.Length ? relative[(part.Length + 1)..] : string.Empty;
        return rest.Length == 0 ? CacheLocation.PartOf(root, part) : Path.Combine(CacheLocation.PartOf(root, part), rest);
    }

    private static string Part(string relative)
    {
        int cut = relative.IndexOfAny(new[] { '\\', '/' });
        return cut < 0 ? relative : relative[..cut];
    }

    // a copy the last run started and didn't finish carries on, the folder a switch left behind gets cleared. both
    // wait a minute so start up and the first world load go first
    public static void AfterStart()
    {
        if (!CacheLocation.Offered)
            return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(ResumeAfter).ConfigureAwait(false);
            Resume();
        });
    }

    private static void Resume()
    {
        ClearOld();
        string next = Settings.ReadValue(CacheLocation.NextKey, string.Empty);
        if (next.Length == 0 || _stage == Stage.Moving)
            return;
        if (CacheLocation.Whole(next))
        {
            _target = next;
            _stage = Stage.Moved;
            Bump();
            return;
        }
        var why = Check(next, Measure(CacheLocation.Root), out long free);
        if (why != Refusal.None)
        {
            // the drive went or filled up since, the half copy goes and the settings row shows why
            Settings.DeleteValue(CacheLocation.NextKey);
            Remove(next);
            if (why != Refusal.Same)
                Refuse(next, why, free);
            return;
        }
        Interlocked.Exchange(ref _freeThere, free);
        Begin(CacheLocation.Root, next);
    }

    private static void ClearOld()
    {
        string old = Settings.ReadValue(CacheLocation.OldKey, string.Empty);
        if (old.Length == 0)
            return;
        string root = CacheLocation.Root;
        // the one in use or one holding it, nothing of it to clear
        if (CacheLocation.Within(old, root) || CacheLocation.Within(root, old))
        {
            Settings.DeleteValue(CacheLocation.OldKey);
            return;
        }
        // its drive is away, it gets cleared once it's back
        if (!CacheLocation.Same(old, CacheLocation.DefaultRoot) && !Directory.Exists(old))
            return;
        if (Remove(old))
        {
            Settings.DeleteValue(CacheLocation.OldKey);
            Logger.Log($"Cache folder: cleared the old one at '{old}'");
        }
    }

    // only our own folders under root and the marker, never the root of the data folder's LocalDB (the index lives
    // there) and never the glyph cache under the downloads. true when nothing was left behind
    private static bool Remove(string root)
    {
        if (CacheLocation.Within(CacheLocation.Root, root) || CacheLocation.Within(root, CacheLocation.Root))
            return false;
        bool all = true;
        bool isDefault = CacheLocation.Same(root, CacheLocation.DefaultRoot);
        foreach (var part in CacheLocation.Parts.Append("Temp"))
        {
            string folder = CacheLocation.PartOf(root, part);
            if (!Directory.Exists(folder))
                continue;
            if (part == CacheLocation.Downloads && isDefault)
            {
                foreach (var sub in SafeDirectories(folder))
                {
                    if (Path.GetFileName(sub) != "fonts")
                        all &= DeleteTree(sub);
                }
                foreach (var file in SafeFiles(folder))
                    all &= TryDelete(file);
                continue;
            }
            all &= DeleteTree(folder);
        }
        all &= TryDelete(Path.Combine(root, CacheLocation.MarkerName));
        if (!isDefault)
            DeleteIfEmpty(root);
        return all;
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeFiles(string folder)
    {
        try
        {
            return Directory.GetFiles(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static bool DeleteTree(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn($"Cache folder: could not clear '{folder}': {ex.Message}");
            return false;
        }
    }

    private static bool TryDelete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DeleteIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
