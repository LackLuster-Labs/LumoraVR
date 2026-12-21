// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Storage;

namespace Lumora.Nexus.Packages;

// PACKAGE FILES
// [head 20][body, a sealed stream][card, json]. the head says where the card starts and goes in last, so a file cut off
// halfway never reads as a package
// the body is sealed either way, an open packages key just sits on its card -xlinka
public sealed class PackageWriter : IAsyncDisposable
{
    public const int HeadLength = 20;
    public const byte Version = 1;
    internal static ReadOnlySpan<byte> Magic => "LUMPKG"u8;

    private readonly FileStream _file;
    private readonly SealedWriteStream _body;
    private readonly byte[] _key;
    private readonly byte[]? _salt;
    private readonly List<byte[]>? _locks;
    private bool _finished;

    public Stream Body => _body;

    // no keys = anyone can open it
    public PackageWriter(string path, IReadOnlyList<string>? keys)
    {
        _key = RandomNumberGenerator.GetBytes(SealedFile.KeySize);
        if (keys is { Count: > 0 })
        {
            _salt = RandomNumberGenerator.GetBytes(PackageLock.SaltSize);
            _locks = new List<byte[]>(keys.Count);
            foreach (var key in keys)
            {
                if (!PackageKey.TryRead(key, out var typed))
                    throw new ArgumentException("Not a package key.", nameof(keys));
                _locks.Add(PackageLock.Wrap(_key, typed, _salt));
            }
        }
        _file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
        try
        {
            _file.Write(new byte[HeadLength]);
            _body = new SealedWriteStream(_file, _key, leaveOpen: true);
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public async Task FinishAsync(PackageCard card, CancellationToken ct = default)
    {
        await _body.CompleteAsync(ct).ConfigureAwait(false);
        long bodyLength = _file.Position - HeadLength;
        card.OpenKey = _locks == null ? _key : null;
        card.Salt = _salt;
        card.Locks = _locks;
        var json = JsonSerializer.SerializeToUtf8Bytes(card);
        await _file.WriteAsync(json, ct).ConfigureAwait(false);

        var head = new byte[HeadLength];
        Magic.CopyTo(head);
        head[6] = Version;
        BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(8), bodyLength);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(16), json.Length);
        _file.Position = 0;
        await _file.WriteAsync(head, ct).ConfigureAwait(false);
        await _file.FlushAsync(ct).ConfigureAwait(false);
        _finished = true;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_finished)
                await _body.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await _file.DisposeAsync().ConfigureAwait(false);
            CryptographicOperations.ZeroMemory(_key);
        }
    }
}
