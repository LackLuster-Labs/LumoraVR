// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Core;

// the renderer keeps a compiled copy of every shader it ever built and never lets one go. the copies sit in a folder
// per engine build and shader family, a new engine build starts new folders and the old ones stayed for good, 2.9 GB
// on one machine and most of it from builds gone months ago. a folder the newest build did not make, whose newest copy
// is three weeks older than the newest of its family, belongs to a build that is gone and goes whole. past the budget
// the least recently written copies go next, an engine that marks a copy each time it reads one makes that the least
// recently used. empty folders stay, the renderer makes its own each start. a copy the renderer holds open is
// skipped - xlinka
public static class ShaderCacheBudget
{
    public const long BudgetBytes = 2048L << 20;
    // trimmed down to this share of the budget so the next start does not trim again for a handful of new shaders
    private const double TrimTo = 0.85;
    private static readonly TimeSpan Quieter = TimeSpan.FromDays(21);
    private static readonly TimeSpan SameStart = TimeSpan.FromHours(1);

    public static void Trim(string root)
    {
        try
        {
            if (!Directory.Exists(root))
                return;
            var started = System.Diagnostics.Stopwatch.StartNew();
            var now = DateTime.UtcNow;
            int oldFolders = 0, oldFiles = 0, trimmedFiles = 0;
            long oldBytes = 0, trimmedBytes = 0, kept = 0;
            var live = new List<(string Path, long Bytes, DateTime Written)>();

            foreach (var family in Directory.GetDirectories(root))
            {
                var groups = new List<(string Path, DateTime Newest, DateTime Made, List<FileInfo> Files)>();
                DateTime familyNewest = DateTime.MinValue;
                DateTime familyMade = DateTime.MinValue;
                foreach (var group in Directory.GetDirectories(family))
                {
                    // the renderer makes every group's folder of a build at once on its first start, used or not
                    DateTime made = Directory.GetCreationTimeUtc(group);
                    if (made > familyMade)
                        familyMade = made;
                    var files = new List<FileInfo>();
                    DateTime newest = DateTime.MinValue;
                    foreach (var file in new DirectoryInfo(group).EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        files.Add(file);
                        if (file.LastWriteTimeUtc > newest)
                            newest = file.LastWriteTimeUtc;
                    }
                    if (files.Count == 0)
                        continue;
                    groups.Add((group, newest, made, files));
                    if (newest > familyNewest)
                        familyNewest = newest;
                }

                foreach (var (path, newest, made, files) in groups)
                {
                    // a group the newest build made with the rest of its folders is its own, however long it went
                    // unwritten, a stereo or lightmapped group can sit unused for weeks and still be wanted
                    bool newestBuild = made > familyMade - SameStart;
                    if (!newestBuild && newest < familyNewest - Quieter && newest < now - Quieter)
                    {
                        long bytes = 0;
                        foreach (var file in files)
                            bytes += file.Length;
                        try
                        {
                            Directory.Delete(path, true);
                            oldFolders++;
                            oldFiles += files.Count;
                            oldBytes += bytes;
                            continue;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                        }
                    }
                    foreach (var file in files)
                    {
                        live.Add((file.FullName, file.Length, file.LastWriteTimeUtc));
                        kept += file.Length;
                    }
                }
            }

            if (kept > BudgetBytes)
            {
                live.Sort((a, b) => a.Written.CompareTo(b.Written));
                long target = (long)(BudgetBytes * TrimTo);
                foreach (var (path, bytes, _) in live)
                {
                    if (kept <= target)
                        break;
                    try
                    {
                        File.Delete(path);
                        kept -= bytes;
                        trimmedFiles++;
                        trimmedBytes += bytes;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }

            if (oldFolders > 0 || trimmedFiles > 0)
                Logging.Logger.Log($"ShaderCache: let go of {oldFolders} folder(s) of old engine builds ({oldFiles} shaders, {oldBytes >> 20} MB) "
                    + $"and {trimmedFiles} least recently written ({trimmedBytes >> 20} MB), {kept >> 20} MB of {BudgetBytes >> 20} MB kept, "
                    + $"{started.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logging.Logger.Log($"ShaderCache: could not trim the shader cache: {ex.Message}");
        }
    }
}
