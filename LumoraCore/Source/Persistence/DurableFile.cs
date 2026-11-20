// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core.Persistence;

// flush a sibling temporary file before replacement and retain the old file as .bak
// recover in order from the main file, backup, then a completed temporary left by a crash - xlinka
public static class DurableFile
{
    private const int SwapAttempts = 4;
    private const int SwapRetryMs = 50;
    private const FileAttributes Sticky = FileAttributes.Hidden | FileAttributes.ReadOnly | FileAttributes.System;

    public static string BackupOf(string path) => path + ".bak";
    public static string TempOf(string path) => path + ".tmp";

    public static bool Exists(string path)
        => File.Exists(path) || File.Exists(BackupOf(path)) || File.Exists(TempOf(path));

    // takes no lock, a caller keeps to one writer per path
    public static void Write(string path, byte[] bytes)
    {
        var temp = TempOf(path);
        WriteTemp(temp, bytes);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Swap(temp, path);
                return;
            }
            catch (IOException) when (attempt < SwapAttempts)
            {
                // a scanner or backup tool can hold the old copy open for a moment
                Thread.Sleep(SwapRetryMs);
            }
        }
    }

    public static async Task WriteAsync(string path, byte[] bytes)
    {
        var temp = TempOf(path);
        PrepareTemp(temp);
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
        {
            await stream.WriteAsync(bytes).ConfigureAwait(false);
            // FlushAsync stops at the OS cache, only the sync overload asks the disk
            stream.Flush(flushToDisk: true);
        }
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                Swap(temp, path);
                return;
            }
            catch (IOException) when (attempt < SwapAttempts)
            {
                await Task.Delay(SwapRetryMs).ConfigureAwait(false);
            }
        }
    }

    // first copy accept takes, null when none does. accept may throw, that counts as no
    // a copy read off the .bak or a temp is put back as the file so the next swap keeps a good .bak
    public static byte[]? Read(string path, Func<byte[], bool> accept) => Read(path, accept, out _);

    public static byte[]? Read(string path, Func<byte[], bool> accept, out string? from)
    {
        from = null;
        foreach (var candidate in new[] { path, BackupOf(path), TempOf(path) })
        {
            byte[] bytes;
            try
            {
                if (!File.Exists(candidate))
                    continue;
                bytes = File.ReadAllBytes(candidate);
                if (bytes.Length == 0 || !accept(bytes))
                    continue;
            }
            catch (Exception)
            {
                continue;
            }
            from = candidate;
            if (!ReferenceEquals(candidate, path))
                Restore(path, bytes);
            return bytes;
        }
        return null;
    }

    private static void PrepareTemp(string temp)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(temp))!);
        if (File.Exists(temp))
            File.SetAttributes(temp, FileAttributes.Normal);
    }

    private static void WriteTemp(string temp, byte[] bytes)
    {
        PrepareTemp(temp);
        using var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.None);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush(flushToDisk: true);
    }

    // windows refuses to open a hidden file for overwrite, so sticky attributes come off for the swap and go back on
    private static void Swap(string temp, string path)
    {
        if (!File.Exists(path))
        {
            File.Move(temp, path);
            return;
        }
        var backup = BackupOf(path);
        var attributes = File.GetAttributes(path);
        var sticky = attributes & Sticky;
        if (sticky != 0)
            File.SetAttributes(path, attributes & ~Sticky);
        if (File.Exists(backup))
            File.SetAttributes(backup, FileAttributes.Normal);
        try
        {
            File.Replace(temp, path, backup, ignoreMetadataErrors: true);
        }
        finally
        {
            if (sticky != 0)
            {
                TryAddAttributes(path, sticky);
                TryAddAttributes(backup, sticky);
            }
        }
    }

    private static void Restore(string path, byte[] bytes)
    {
        try
        {
            var temp = TempOf(path);
            if (File.Exists(path))
            {
                var attributes = File.GetAttributes(path);
                WriteTemp(temp, bytes);
                File.SetAttributes(path, FileAttributes.Normal);
                File.Move(temp, path, overwrite: true);
                TryAddAttributes(path, attributes & Sticky);
            }
            else
            {
                WriteTemp(temp, bytes);
                File.Move(temp, path);
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"DurableFile: could not put '{Path.GetFileName(path)}' back from its copy: {ex.Message}");
        }
    }

    private static void TryAddAttributes(string path, FileAttributes add)
    {
        if (add == 0)
            return;
        try
        {
            if (File.Exists(path))
                File.SetAttributes(path, File.GetAttributes(path) | add);
        }
        catch (Exception)
        {
            // cosmetic, the bytes are what matter
        }
    }
}
