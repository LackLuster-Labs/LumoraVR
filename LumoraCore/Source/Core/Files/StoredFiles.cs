// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Networking;
using Lumora.Core.Persistence;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Files;

// carried file bytes, into the asset store on the importers machine, through the session or cloud on request, out to
// a folder only on a press
// nothing here runs or opens a file
public static class StoredFiles
{
    // the store seals a copy of everything brought in, so this much also has to fit on the importer's disk
    public const long MaxFileBytes = 4L * 1024 * 1024 * 1024;

    // a host holds a file this small as soon as it lands so it outlives its importer and a save has it. sealed in the
    // cache like every texture, bigger ones only move on request
    public const long HostKeepBytes = 256L * 1024 * 1024;

    private const string SaveFolderKey = "Files.SaveFolder";
    private const string PartSuffix = ".part";
    private const int CopyBuffer = 1 << 20;

    public static readonly LocaleText OwnerGone = "Files.Fetch.OwnerGone".AsLocale("The person who brought this in has left, and nobody here holds a copy.");
    public static readonly LocaleText NotHere = "Files.Fetch.NotHere".AsLocale("This file couldn't be fetched. Try again in a moment.");
    public static readonly LocaleText BadAddress = "Files.Fetch.BadAddress".AsLocale("This object doesn't point at a stored file.");
    public static readonly LocaleText Mismatch = "Files.Fetch.Mismatch".AsLocale("What arrived isn't the file this card names, so it was thrown away.");
    public static readonly LocaleText TooLarge = "Files.Fetch.TooLarge".AsLocale("This is too big to copy that way.");

    public enum SaveState
    {
        Fetching,
        Writing,
    }

    public readonly struct SaveProgress
    {
        public readonly SaveState State;
        public readonly long Done;
        public readonly long Total;

        public SaveProgress(SaveState state, long done, long total)
        {
            State = state;
            Done = done;
            Total = total;
        }
    }

    public readonly struct SaveOutcome
    {
        public readonly bool Saved;
        public readonly bool AlreadyThere;
        public readonly string Message;

        public SaveOutcome(bool saved, bool alreadyThere, string message)
        {
            Saved = saved;
            AlreadyThere = alreadyThere;
            Message = message;
        }
    }

    // store addresses only. a file: link reads this machines disk from a peers card and leaks credentials to a UNC
    // host
    // a plain web link tells a random server who looked
    public static bool IsStoreAddress(Uri? url)
        => url != null && url.IsAbsoluteUri && url.Scheme is "local" or CloudAssetPacker.CloudScheme or "lumdb";

    public static string DefaultFolder
    {
        get
        {
            var chosen = Settings.ReadValue(SaveFolderKey, string.Empty);
            if (!string.IsNullOrEmpty(chosen))
                return chosen;
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return string.IsNullOrEmpty(documents) ? string.Empty : Path.Combine(documents, "Lumora");
        }
    }

    public static string StandardFolder
    {
        get
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return string.IsNullOrEmpty(documents) ? string.Empty : Path.Combine(documents, "Lumora");
        }
    }

    public static void RememberFolder(string folder)
    {
        if (Settings.ReadValue(SaveFolderKey, string.Empty) != folder)
            Settings.WriteValue(SaveFolderKey, folder);
    }

    // off the main thread, the path can be on a network drive
    public static (long Size, byte[] Head) ReadHead(string path, int bytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[System.Math.Min(bytes, stream.Length)];
        stream.ReadExactly(head);
        return (stream.Length, head);
    }

    public static async Task<bool> EnsureHeldAsync(Uri url, Action<long, long>? progress, CancellationToken ct)
    {
        var db = Engine.Current?.LocalDB;
        if (db == null || !IsStoreAddress(url))
            return false;

        if (url.Scheme == "local")
            return await AssetFetcher.EnsureLocalAsync(url.OriginalString, progress).WaitAsync(ct).ConfigureAwait(false);

        var hash = CloudAssetPacker.HashOf(url.OriginalString);
        if (string.IsNullOrEmpty(hash))
            return false;
        if (db.Exists($"local://cloud/{hash}"))
            return true;
        var cache = Engine.Current?.ContentCache;
        if (cache == null)
            return false;

        void Report(string key, TransferProgress state)
        {
            if (string.Equals(key, hash, StringComparison.OrdinalIgnoreCase))
                progress?.Invoke(state.TransferredBytes, state.TotalBytes);
        }
        cache.TransferUpdated += Report;
        try
        {
            return await cache.GetFile(hash, ct).ConfigureAwait(false) != null;
        }
        finally
        {
            cache.TransferUpdated -= Report;
        }
    }

    public static async Task<Stream?> OpenHeldAsync(Uri url)
    {
        var db = Engine.Current?.LocalDB;
        if (db == null || !IsStoreAddress(url))
            return null;
        if (url.Scheme == "local")
            return db.OpenRead(url.OriginalString);

        var hash = CloudAssetPacker.HashOf(url.OriginalString);
        if (string.IsNullOrEmpty(hash))
            return null;
        var held = $"local://cloud/{hash}";
        if (db.Exists(held))
            return db.OpenRead(held);
        var cache = Engine.Current?.ContentCache;
        var file = cache == null ? null : await cache.GetFile(hash).ConfigureAwait(false);
        return file == null ? null : AssetFiles.Open(file);
    }

    // written beside the target and moved in whole, so a failed save leaves no half file under the real name
    // without replace an existing file is never touched
    public static async Task<SaveOutcome> SaveCopyAsync(Uri url, string target, bool replace, Action<SaveProgress>? progress, CancellationToken ct)
    {
        if (!IsStoreAddress(url))
            return new SaveOutcome(false, false, BadAddress.Resolve());

        await Task.Yield();
        if (!replace && File.Exists(target))
            return new SaveOutcome(false, true, string.Empty);

        bool held;
        try
        {
            held = await EnsureHeldAsync(url, (done, total) => progress?.Invoke(new SaveProgress(SaveState.Fetching, done, total)), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new SaveOutcome(false, false, ex.Message);
        }
        if (!held)
            return new SaveOutcome(false, false, (url.Scheme == "local" && Networking.Session.SessionAssetTransferer.OwnerLeft(url.OriginalString) ? OwnerGone : NotHere).Resolve());

        string part = target + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + PartSuffix;
        try
        {
            await using var source = await OpenHeldAsync(url).ConfigureAwait(false);
            if (source == null)
                return new SaveOutcome(false, false, NotHere.Resolve());

            string? expected = ContentHash(url);
            long total = source.CanSeek ? source.Length : -1;
            using var hash = expected != null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
            var buffer = new byte[CopyBuffer];
            long done = 0;
            await using (var sink = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBuffer, useAsync: true))
            {
                while (true)
                {
                    int got = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (got <= 0)
                        break;
                    hash?.AppendData(buffer, 0, got);
                    await sink.WriteAsync(buffer.AsMemory(0, got), ct).ConfigureAwait(false);
                    done += got;
                    progress?.Invoke(new SaveProgress(SaveState.Writing, done, total));
                }
            }

            if (expected != null && !string.Equals(Convert.ToHexString(hash!.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(part);
                return new SaveOutcome(false, false, Mismatch.Resolve());
            }

            File.Move(part, target, overwrite: replace);
            File.SetAttributes(target, FileAttributes.Normal);
            MarkFromElsewhere(target);
            return new SaveOutcome(true, false, target);
        }
        catch (OperationCanceledException)
        {
            TryDelete(part);
            throw;
        }
        catch (IOException) when (!replace && File.Exists(target))
        {
            TryDelete(part);
            return new SaveOutcome(false, true, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or NotSupportedException)
        {
            TryDelete(part);
            return new SaveOutcome(false, false, ex.Message);
        }
    }

    // whole file into memory, checked against its address like a saved copy. Problem is set whenever Bytes is null
    public static async Task<(byte[]? Bytes, string? Problem)> ReadAllAsync(Uri url, long maxBytes, CancellationToken ct)
    {
        if (!IsStoreAddress(url))
            return (null, BadAddress.Resolve());

        bool held;
        try
        {
            held = await EnsureHeldAsync(url, null, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
        if (!held)
            return (null, (url.Scheme == "local" && Networking.Session.SessionAssetTransferer.OwnerLeft(url.OriginalString) ? OwnerGone : NotHere).Resolve());

        try
        {
            await using var source = await OpenHeldAsync(url).ConfigureAwait(false);
            if (source == null)
                return (null, NotHere.Resolve());
            if (source.CanSeek && source.Length > maxBytes)
                return (null, TooLarge.Resolve());
            using var whole = new MemoryStream();
            var buffer = new byte[CopyBuffer];
            while (true)
            {
                int got = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (got <= 0)
                    break;
                if (whole.Length + got > maxBytes)
                    return (null, TooLarge.Resolve());
                whole.Write(buffer, 0, got);
            }
            var bytes = whole.ToArray();
            if (ContentHash(url) is { } expected && !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), expected, StringComparison.OrdinalIgnoreCase))
                return (null, Mismatch.Resolve());
            return (bytes, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or NotSupportedException)
        {
            return (null, ex.Message);
        }
    }

    // last segment of a store address when it's a content hash, derived addresses have none
    private static string? ContentHash(Uri url)
    {
        var key = url.Scheme == "local"
            ? url.OriginalString.Substring(url.OriginalString.LastIndexOf('/') + 1)
            : CloudAssetPacker.HashOf(url.OriginalString);
        if (key == null || key.Length != 64)
            return null;
        foreach (char c in key)
        {
            if (!Uri.IsHexDigit(c))
                return null;
        }
        return key;
    }

    // sets windows' own run warning on files saved this way
    internal static void MarkFromElsewhere(string path)
    {
        if (!OperatingSystem.IsWindows() || WinePlatform.IsWine)
            return;
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
