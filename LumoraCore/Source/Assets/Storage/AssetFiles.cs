// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Persistence;
using Lumora.Nexus.Storage;

namespace Lumora.Core.Assets;

// no path here ever leads to a plaintext copy on disk -xlinka
public static class AssetFiles
{
    // a file address that names another machine. anyone can put an address in a synced field and windows answers a
    // share path by sending the signed-in persons login hash to that machine, so these never get touched - xlinka
    public static bool IsNetworkPath(Uri? address)
    {
        if (address == null || !address.IsAbsoluteUri || !address.IsFile)
            return false;
        return address.IsUnc || !string.IsNullOrEmpty(address.Host) || IsNetworkPath(address.LocalPath);
    }

    public static bool IsNetworkPath(string? path)
        => !string.IsNullOrEmpty(path) && path.Length >= 2
           && (path[0] == '\\' || path[0] == '/') && (path[1] == '\\' || path[1] == '/');

    public static Stream Open(string path, byte[]? key = null)
    {
        LocalEncryption.WireSealedStorage();
        key ??= Engine.Current?.LocalDB?.KeyForPath(path);
        var stream = SealedFile.OpenAny(path, key);
        if (stream is SealedReadStream || !IsWholeBlob(stream))
            return stream;
        using (stream)
        {
            var all = new byte[stream.Length];
            stream.ReadExactly(all);
            return new MemoryStream(LocalEncryption.Decrypt(all), writable: false);
        }
    }

    public static async Task<byte[]> ReadAllBytesAsync(string path, byte[]? key = null, CancellationToken ct = default)
    {
        LocalEncryption.WireSealedStorage();
        key ??= Engine.Current?.LocalDB?.KeyForPath(path);
        if (key != null)
        {
            try
            {
                return await SealedFile.ReadAllBytesAsync(path, key, ct).ConfigureAwait(false);
            }
            catch (InvalidDataException) when (!SealedFile.IsSealed(path))
            {
            }
        }
        else if (SealedFile.IsSealed(path))
        {
            return await SealedFile.ReadAllBytesAsync(path, null, ct).ConfigureAwait(false);
        }
        return LocalEncryption.Decrypt(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
    }

    public static byte[] ReadAllBytes(string path, byte[]? key = null)
    {
        LocalEncryption.WireSealedStorage();
        key ??= Engine.Current?.LocalDB?.KeyForPath(path);
        if (SealedFile.IsSealed(path))
            return SealedFile.ReadAllBytes(path, key);
        return LocalEncryption.Decrypt(File.ReadAllBytes(path));
    }

    // old at-rest format, one GCM seal over the whole file under the master key
    private static bool IsWholeBlob(Stream stream)
    {
        if (!stream.CanSeek || stream.Length < 4)
            return false;
        Span<byte> head = stackalloc byte[4];
        long at = stream.Position;
        int got = stream.Read(head);
        stream.Position = at;
        return got == 4 && LocalEncryption.IsEncrypted(head.ToArray());
    }
}
