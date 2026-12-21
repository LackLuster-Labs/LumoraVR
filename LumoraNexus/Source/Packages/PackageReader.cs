// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using Lumora.Nexus.Storage;

namespace Lumora.Nexus.Packages;

public sealed class PackageReader : IDisposable
{
    // a card is a few lines and one small picture, anything past this is not one of ours
    private const int CardLimit = 4 * 1024 * 1024;

    private readonly FileStream _file;
    private readonly long _bodyLength;
    private byte[]? _key;

    public PackageCard Card { get; }

    public bool Unlocked => _key != null;

    private PackageReader(FileStream file, long bodyLength, PackageCard card)
    {
        _file = file;
        _bodyLength = bodyLength;
        Card = card;
        if (card.OpenKey is { Length: SealedFile.KeySize } open)
            _key = open;
    }

    public static bool IsPackage(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            Span<byte> head = stackalloc byte[6];
            return file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && head.SequenceEqual(PackageWriter.Magic);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // InvalidDataException when it isn't a whole package this build reads
    public static PackageReader Open(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.RandomAccess);
        try
        {
            var head = new byte[PackageWriter.HeadLength];
            if (file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) != head.Length || !head.AsSpan(0, 6).SequenceEqual(PackageWriter.Magic))
                throw new InvalidDataException("Not a Lumora package.");
            if (head[6] != PackageWriter.Version)
                throw new PackageVersionException(head[6]);
            long bodyLength = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(8));
            int cardLength = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(16));
            if (bodyLength <= 0 || cardLength is <= 0 or > CardLimit || bodyLength != file.Length - PackageWriter.HeadLength - cardLength)
                throw new InvalidDataException("The package is cut short or damaged.");

            var json = new byte[cardLength];
            file.Position = PackageWriter.HeadLength + bodyLength;
            file.ReadExactly(json);
            PackageCard? card;
            try
            {
                card = JsonSerializer.Deserialize<PackageCard>(json);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The package's card can't be read.", ex);
            }
            if (card == null || (card.OpenKey == null && (card.Salt == null || card.Locks is not { Count: > 0 })))
                throw new InvalidDataException("The package's card can't be read.");
            return new PackageReader(file, bodyLength, card);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    // false = not one of its keys
    public bool TryUnlock(string? typedKey)
    {
        if (_key != null)
            return true;
        if (!PackageKey.TryRead(typedKey, out var typed) || Card.Locks == null || Card.Salt == null)
            return false;
        foreach (var wrapped in Card.Locks)
        {
            if (wrapped != null && PackageLock.Unwrap(wrapped, typed, Card.Salt) is { } key)
            {
                _key = key;
                return true;
            }
        }
        return false;
    }

    // one body stream at a time, they share the file
    public Stream OpenBody()
    {
        if (_key == null)
            throw new InvalidOperationException("The package is locked.");
        var window = new WindowStream(_file, PackageWriter.HeadLength, _bodyLength);
        return new SealedReadStream(window, SealedHeader.Read(window, _key), leaveOpen: true);
    }

    public void Dispose() => _file.Dispose();
}
