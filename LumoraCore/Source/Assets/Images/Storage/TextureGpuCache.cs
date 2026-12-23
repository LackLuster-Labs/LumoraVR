// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Core.Assets;

// dimensions are in the key because a procedural resize reuses the same address -xlinka
public static class TextureGpuCache
{
    // sealed blobs = keyed hash of the key, no extension. legacy files = plain key + this extension, still read,
    // sealed by the background pass
    public const string LegacyExtension = ".lvgpu";
    public const string NameScope = "gpu";

    public static string FileFor(string directory, string key)
    {
        Persistence.LocalEncryption.WireSealedStorage();
        return Path.Combine(directory, Lumora.Nexus.Storage.SealedKeys.NameFor(NameScope, key));
    }

    public static string LegacyFileFor(string directory, string key) => Path.Combine(directory, key + LegacyExtension);

    // set once at startup by the render layer. part of the key so BPTC and ASTC blobs of one picture cant collide -xlinka
    public static string CompressionTag { get; set; } = string.Empty;

    public delegate bool BlockChainWriter(string path, int width, int height, TextureFormatKind format, bool mipmaps, byte[] blocks);

    public static BlockChainWriter? BlockWriter { get; set; }

    // the format rule this machine's own upload follows, set with the tag. None = it never takes a ready copy
    public static BlockFamily Family { get; set; } = BlockFamily.None;

    // an address ending in the contents hash names the same pixels for ever
    // any other like a shipped file, disk path or web can change under its name so those keys also carry a byte token
    public static bool NamesItsContent(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
            return false;
        int end = uri.Length;
        int query = uri.IndexOfAny(new[] { '?', '#' });
        if (query >= 0)
            end = query;
        int slash = uri.LastIndexOf('/', end - 1);
        int start = slash + 1;
        int dot = uri.IndexOf('.', start);
        if (dot >= 0 && dot < end)
            end = dot;
        if (end - start != 64)
            return false;
        for (int i = start; i < end; i++)
        {
            char c = uri[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }
        return true;
    }

    // small sources hash whole, big ones by length, both ends and an even spread of slices
    // any real image edit moves those, and load doesn't push megabytes through a hash
    private const int WholeHashLimit = 1 << 20;
    private const int EdgeBytes = 256 * 1024;
    private const int SliceBytes = 4096;
    private const int Slices = 64;

    public static string SourceToken(byte[] source)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        if (source.Length <= WholeHashLimit)
            return Convert.ToHexString(sha.ComputeHash(source), 0, 8).ToLowerInvariant();
        sha.TransformBlock(BitConverter.GetBytes(source.LongLength), 0, 8, null, 0);
        sha.TransformBlock(source, 0, EdgeBytes, null, 0);
        sha.TransformBlock(source, source.Length - EdgeBytes, EdgeBytes, null, 0);
        long stride = (source.Length - SliceBytes) / Slices;
        for (int i = 0; i < Slices; i++)
            sha.TransformBlock(source, (int)(i * stride), SliceBytes, null, 0);
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!, 0, 8).ToLowerInvariant();
    }

    public static string Intent(bool hasAlpha, bool isNormalMap, bool isHdr) =>
        string.Concat(hasAlpha ? "a1" : "a0", isNormalMap ? "n1" : "n0", isHdr ? "h1" : "h0");

    public static string BuildKey(string uri, TextureVariantId? variant, int width, int height, int mipCount, string? intent = null)
    {
        string identity = $"{uri}|{variant?.Identifier ?? "src"}|{width}x{height}|{mipCount}|{CompressionTag}|{intent ?? string.Empty}";
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    public static string? GetPath(LocalDB? db, string? key)
    {
        if (db == null || string.IsNullOrEmpty(key))
            return null;
        var directory = db.GetGpuCachePath();
        return string.IsNullOrEmpty(directory) ? null : FileFor(directory, key!);
    }

    public static bool IsCached(LocalDB? db, string uri, TextureVariantId? variant, int width, int height, int mipCount, string? intent = null)
    {
        if (db == null || string.IsNullOrEmpty(uri) || width <= 0 || height <= 0)
            return false;
        var key = BuildKey(uri, variant, width, height, mipCount, intent);
        var path = GetPath(db, key);
        if (path == null)
            return false;
        // a load that finds it here reads it a moment later, the cache budget must not take it in between
        CacheUse.Touch(path);
        try
        {
            if (File.Exists(path))
                return true;
            var legacy = LegacyFileFor(Path.GetDirectoryName(path)!, key);
            CacheUse.Touch(legacy);
            return File.Exists(legacy);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
