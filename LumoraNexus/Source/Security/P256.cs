// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Threading;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Security;

// Use platform P-256 unless the host requests managed crypto or the platform returns 0x80090029. Both paths share key encoding and secrets for peer compatibility. - xlinka
public static class P256
{
    private const int NotSupported = unchecked((int)0x80090029);
    private const int ToldPlatform = 1;
    private const int ToldManaged = 2;

    // the curve's generator as a public key: any platform with P-256 imports it -xlinka
    private static readonly byte[] ProbeKey = Convert.FromHexString(
        "3059301306072A8648CE3D020106082A8648CE3D03010703420004" +
        "6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296" +
        "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5");

    private static volatile bool _useManaged;
    private static int _told;

    public static bool UseManaged
    {
        get => _useManaged;
        set => _useManaged = value;
    }

    // ECDSA over SHA-256 against a SubjectPublicKeyInfo, throws CryptographicException when the key can't be read -xlinka
    public static bool Verify(ReadOnlySpan<byte> spki, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature,
        DSASignatureFormat format, bool managed = false)
    {
        if (!managed && !_useManaged)
        {
            try
            {
                bool valid = VerifyOnPlatform(spki, data, signature, format);
                Tell(ToldPlatform);
                return valid;
            }
            catch (CryptographicException ex) when (IsMissing(ex))
            {
                if (!PlatformLacksCurve())
                    throw;
                FallBack(ex);
            }
        }
        Tell(ToldManaged);
        return ManagedP256.Verify(spki, data, signature, format);
    }

    public static P256Exchange NewExchange()
    {
        if (!_useManaged)
        {
            try
            {
                var exchange = new PlatformP256Exchange();
                Tell(ToldPlatform);
                return exchange;
            }
            catch (CryptographicException ex) when (IsMissing(ex))
            {
                FallBack(ex);
            }
        }
        Tell(ToldManaged);
        return new ManagedP256Exchange();
    }

    internal static bool IsMissing(CryptographicException ex) => ex.HResult == NotSupported;

    // a key from outside that fails to import says nothing about the platform, a plain P-256 key that fails does
    // without this a peer could shove a real system onto managed code with one odd key -xlinka
    internal static bool PlatformLacksCurve()
    {
        try
        {
            using (var dsa = ECDsa.Create())
                dsa.ImportSubjectPublicKeyInfo(ProbeKey, out _);
            using (var dh = ECDiffieHellman.Create())
                dh.ImportSubjectPublicKeyInfo(ProbeKey, out _);
            return false;
        }
        catch (CryptographicException ex)
        {
            return IsMissing(ex);
        }
    }

    internal static void FallBack(CryptographicException ex)
    {
        _useManaged = true;
        if (Interlocked.Exchange(ref _told, ToldManaged) != ToldManaged)
            LumoraLogger.Log($"[crypto] P-256 in managed code, the platform has none ({ex.Message})");
    }

    private static bool VerifyOnPlatform(ReadOnlySpan<byte> spki, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature,
        DSASignatureFormat format)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(spki, out _);
        if (key.KeySize != 256)
            return false;
        return key.VerifyData(data, signature, HashAlgorithmName.SHA256, format);
    }

    private static void Tell(int backend)
    {
        if (Volatile.Read(ref _told) == backend || Interlocked.Exchange(ref _told, backend) == backend)
            return;
        LumoraLogger.Log(backend == ToldManaged ? "[crypto] P-256 in managed code" : "[crypto] P-256 on the platform");
    }
}
