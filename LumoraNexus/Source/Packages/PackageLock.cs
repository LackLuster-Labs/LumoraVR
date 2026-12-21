// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using Lumora.Nexus.Storage;

namespace Lumora.Nexus.Packages;

// the files own random key, wrapped once under each typed key. any one of them opens it
// typed keys carry 120 random bits so a plain hash derivation does, no slow one needed
internal static class PackageLock
{
    public const int SaltSize = 16;
    private const int NonceSize = 12;
    public const int LockSize = NonceSize + SealedFile.KeySize + SealedFile.TagSize;

    private static ReadOnlySpan<byte> Purpose => "lumora package v1"u8;

    public static byte[] Wrap(byte[] contentKey, ReadOnlySpan<byte> typed, ReadOnlySpan<byte> salt)
    {
        var made = new byte[LockSize];
        var nonce = made.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        Span<byte> under = stackalloc byte[SealedFile.KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, typed, under, salt, Purpose);
        using var gcm = new AesGcm(under, SealedFile.TagSize);
        gcm.Encrypt(nonce, contentKey, made.AsSpan(NonceSize, SealedFile.KeySize), made.AsSpan(NonceSize + SealedFile.KeySize), salt);
        CryptographicOperations.ZeroMemory(under);
        return made;
    }

    public static byte[]? Unwrap(ReadOnlySpan<byte> wrapped, ReadOnlySpan<byte> typed, ReadOnlySpan<byte> salt)
    {
        if (wrapped.Length != LockSize)
            return null;
        Span<byte> under = stackalloc byte[SealedFile.KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, typed, under, salt, Purpose);
        var key = new byte[SealedFile.KeySize];
        try
        {
            using var gcm = new AesGcm(under, SealedFile.TagSize);
            gcm.Decrypt(wrapped[..NonceSize], wrapped.Slice(NonceSize, SealedFile.KeySize), wrapped[(NonceSize + SealedFile.KeySize)..], key, salt);
            return key;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(under);
        }
    }
}
