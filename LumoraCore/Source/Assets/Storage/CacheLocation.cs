// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Logging;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets;

// where this machine keeps what it can fetch or rebuild: the asset blobs, the gpu, lod and shape caches and the
// downloads. records.json and the machine id never leave the data folder. machine keys only, a path means nothing on
// another computer and Device.* rides no account sync or settings export -xlinka
public static class CacheLocation
{
    public const string FolderKey = "Device.CacheFolder";
    // a copy under way or finished, switched to at the next start once its marker is there
    public const string NextKey = "Device.CacheFolder.Next";
    // the folder left behind by a switch, cleared after start
    public const string OldKey = "Device.CacheFolder.Old";
    // a run fell back to the default folder, what it wrote goes across when the folder is back
    public const string FallbackKey = "Device.CacheFolder.Fallback";
    // written last, with it there the copy in that folder is whole and the folder is ours
    public const string MarkerName = ".lumora-cache";
    public const string Downloads = "Cache";

    // Temp isn't one, it's made fresh next to Assets cos adopted files rename from one to the other, same volume only
    public static readonly string[] Parts = { "Assets", "GpuCache", "MeshLod", "Shapes", Downloads };

    private static string? _root;

    public static string DefaultRoot => PathResolver.Resolve("LocalDB");

    public static string Root => _root ?? DefaultRoot;

    // the chosen folder that wasn't there at start, this run uses the default instead
    public static string? Missing { get; private set; }

    public static bool Custom => !Same(Root, DefaultRoot);

    // phones keep it where the system put it
    public static bool Offered => !Engine.IsMobilePlatform;

    public static string Chosen => Settings.ReadValue(FolderKey, string.Empty) is { Length: > 0 } chosen ? chosen : DefaultRoot;

    public static string DownloadsFolder => PartOf(Root, Downloads);

    // the downloads sit beside LocalDB in the data folder, everywhere else they're one more folder in the root
    public static string PartOf(string root, string part)
        => part == Downloads && Same(root, DefaultRoot) ? PathResolver.Resolve(Downloads) : Path.Combine(root, part);

    public static bool Whole(string root) => File.Exists(Path.Combine(root, MarkerName));

    public static bool Usable(string root) => Same(root, DefaultRoot) || Directory.Exists(root) && Whole(root) && Writable(root);

    // before LocalDB or the downloads cache open anything: a finished copy is switched to, a chosen folder that isn't
    // there falls back to the default for this run. the keys stay so the drive coming back puts it all back
    public static string Resolve()
    {
        Missing = null;
        _root = DefaultRoot;
        if (!Offered)
            return _root;
        string current = Chosen;
        string next = Settings.ReadValue(NextKey, string.Empty);
        if (next.Length > 0 && Whole(next) && Usable(next) && !Same(next, current))
        {
            bool reached = Directory.Exists(current);
            // whatever was written after the copy finished, nothing has the folders open yet so it's a plain copy
            if (reached)
                CacheMover.CatchUp(current, next, onlyMissing: false);
            Settings.WriteValue(FolderKey, Same(next, DefaultRoot) ? string.Empty : next);
            if (reached)
                Settings.WriteValue(OldKey, current);
            Settings.DeleteValue(NextKey);
            Settings.DeleteValue(FallbackKey);
            Logger.Log($"Cache folder: switched to '{next}'");
            current = next;
        }
        else if (next.Length > 0 && Same(next, current))
            Settings.DeleteValue(NextKey);

        if (Same(current, DefaultRoot))
            return _root;
        if (!Usable(current))
        {
            Missing = current;
            Settings.WriteValue(FallbackKey, "1");
            Logger.Warn($"Cache folder: '{current}' isn't there or can't be written, this run uses '{DefaultRoot}'");
            return _root;
        }
        if (Settings.HasValue(FallbackKey))
        {
            // the run that fell back wrote into the default folder, that goes across and the default gets cleared after
            CacheMover.CatchUp(DefaultRoot, current, onlyMissing: true);
            Settings.DeleteValue(FallbackKey);
            if (!Settings.HasValue(OldKey))
                Settings.WriteValue(OldKey, DefaultRoot);
        }
        _root = current;
        return _root;
    }

    // keep the default for good, the missing folder is forgotten
    public static void KeepDefault()
    {
        Settings.DeleteValue(FolderKey);
        Settings.DeleteValue(FallbackKey);
        Missing = null;
    }

    public static bool Writable(string folder)
    {
        string probe = Path.Combine(folder, ".lumora-write-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(probe, Array.Empty<byte>());
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    public static bool Same(string a, string b)
        => string.Equals(Normal(a), Normal(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // a inside b, or the same folder
    public static bool Within(string a, string b)
    {
        string inner = Normal(a), outer = Normal(b);
        var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string under = outer.EndsWith(Path.DirectorySeparatorChar) ? outer : outer + Path.DirectorySeparatorChar;
        return string.Equals(inner, outer, how) || inner.StartsWith(under, how);
    }

    public static string Normal(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full) ?? string.Empty;
            return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
