// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Lumora.Nexus.Storage;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Physics;

// key cached shapes by exact scaled geometry, build settings and engine build identity
// seal local cache files; the engine verifies its own format hash before consuming cached shape data
// never transfer this cache; deleting it only requires rebuilding - xlinka
public static class ShapeBuildCache
{
    public const string NameScope = "shape";

    private const uint Magic = 0x4853564C; // "LVSH" little-endian
    private const ushort Version = 1;
    private const int KeyLength = 32;
    // magic, version, kind, spare, key, engine byte count
    private const int HeaderLength = 4 + 2 + 1 + 1 + KeyLength + 4;

    private static string? Directory
    {
        get
        {
            try
            {
                return Engine.Current?.LocalDB?.GetShapeCachePath();
            }
            catch
            {
                return null;
            }
        }
    }

    public static string KeyOf(string tag, ShapeBuildData data)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> head = stackalloc byte[24];
        head.Clear();
        BitConverter.TryWriteBytes(head[0..4], (int)Version);
        BitConverter.TryWriteBytes(head[4..8], (int)data.Kind);
        BitConverter.TryWriteBytes(head[8..12], data.Count);
        BitConverter.TryWriteBytes(head[12..16], data.Width);
        BitConverter.TryWriteBytes(head[16..20], data.Depth);
        head[20] = data.BackFaces ? (byte)1 : (byte)0;
        hasher.AppendData(head);
        hasher.AppendData(Encoding.UTF8.GetBytes(tag ?? string.Empty));
        if (data.Kind == ShapeBuildKind.Field)
        {
            int count = System.Math.Clamp(data.Width * data.Depth, 0, data.Heights.Length);
            hasher.AppendData(MemoryMarshal.AsBytes(new ReadOnlySpan<float>(data.Heights, 0, count)));
        }
        else
        {
            int count = System.Math.Clamp(data.Count, 0, data.Points.Length);
            hasher.AppendData(MemoryMarshal.AsBytes(new ReadOnlySpan<Math.float3>(data.Points, 0, count)));
        }
        return Convert.ToHexString(hasher.GetHashAndReset(), 0, KeyLength / 2).ToLowerInvariant();
    }

    public static string? PathFor(string key)
    {
        var directory = Directory;
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(key))
            return null;
        Persistence.LocalEncryption.WireSealedStorage();
        return Path.Combine(directory, SealedKeys.NameFor(NameScope, key));
    }

    // the cache budget reads this much of an older file to see whether it still loads, see CacheFolder
    public static void RegisterFormat() => Assets.CacheFolder.SetFormat(Assets.CacheFolder.Shapes, "shape" + Version, IsCurrent);

    private static bool IsCurrent(ReadOnlySpan<byte> head, long length)
        => head.Length >= HeaderLength && BitConverter.ToUInt32(head) == Magic && BitConverter.ToUInt16(head[4..]) == Version
           && BitConverter.ToInt32(head[(8 + KeyLength)..]) == length - HeaderLength;

    // the engine's bytes, null on a miss or anything that doesn't check out, which also clears the file
    public static byte[]? Read(string key, ShapeBuildKind kind)
    {
        string? path = null;
        try
        {
            path = PathFor(key);
            Assets.CacheUse.Touch(path);
            if (path == null || !File.Exists(path))
                return null;
            var plain = SealedFile.ReadAllBytes(path);
            if (plain.Length < HeaderLength
                || BitConverter.ToUInt32(plain, 0) != Magic
                || BitConverter.ToUInt16(plain, 4) != Version
                || plain[6] != (byte)kind
                || !Encoding.ASCII.GetBytes(key).AsSpan().SequenceEqual(plain.AsSpan(8, KeyLength))
                || BitConverter.ToInt32(plain, 8 + KeyLength) != plain.Length - HeaderLength)
            {
                Forget(key);
                return null;
            }
            return plain.AsSpan(HeaderLength).ToArray();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LumoraLogger.Debug($"ShapeBuildCache: unreadable shape '{path}': {ex.Message}");
            Forget(key);
            return null;
        }
    }

    public static bool Write(string key, ShapeBuildKind kind, byte[] bytes)
    {
        var directory = Directory;
        var path = PathFor(key);
        if (directory == null || path == null || bytes.Length == 0 || key.Length != KeyLength)
            return false;
        Assets.CacheUse.Touch(path);
        string? temp = null;
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            SweepOnce(directory);
            if (File.Exists(path))
                return false;
            var header = new byte[HeaderLength];
            BitConverter.TryWriteBytes(header.AsSpan(0, 4), Magic);
            BitConverter.TryWriteBytes(header.AsSpan(4, 2), Version);
            header[6] = (byte)kind;
            Encoding.ASCII.GetBytes(key, header.AsSpan(8, KeyLength));
            BitConverter.TryWriteBytes(header.AsSpan(8 + KeyLength, 4), bytes.Length);
            // a temp file beside the target then a move, a crash mid write leaves no half shape a later run loads
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = SealedFile.Create(temp))
            {
                stream.Write(header, 0, header.Length);
                stream.Write(bytes, 0, bytes.Length);
            }
            File.Move(temp, path, true);
            temp = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
            // another collider with the same shape got there first, same bytes
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LumoraLogger.Warn($"ShapeBuildCache: could not keep a built shape: {ex.Message}");
            return false;
        }
        finally
        {
            if (temp != null)
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }

    public static void Forget(string key)
    {
        try
        {
            var path = PathFor(key);
            if (path != null && File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    private static int _swept;

    // temp files a killed run left half written, once a run and only old ones, another instance may be mid write
    private static void SweepOnce(string directory)
    {
        if (Interlocked.Exchange(ref _swept, 1) != 0)
            return;
        try
        {
            var cutoff = DateTime.UtcNow - TimeSpan.FromHours(1);
            foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*.tmp"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }
}
