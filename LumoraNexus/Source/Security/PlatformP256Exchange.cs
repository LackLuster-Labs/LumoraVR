// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Security.Cryptography;

namespace Lumora.Nexus.Security;

internal sealed class PlatformP256Exchange : P256Exchange
{
    private readonly ECDiffieHellman _key;

    public PlatformP256Exchange()
    {
        _key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            PublicKey = _key.ExportSubjectPublicKeyInfo();
        }
        catch
        {
            _key.Dispose();
            throw;
        }
    }

    public override byte[] PublicKey { get; }

    public override byte[]? Derive(byte[] remoteSpki)
    {
        try
        {
            using var remote = ECDiffieHellman.Create();
            remote.ImportSubjectPublicKeyInfo(remoteSpki, out var read);
            if (read != remoteSpki.Length)
                return null;
            return _key.DeriveKeyMaterial(remote.PublicKey);
        }
        catch (CryptographicException ex) when (P256.IsMissing(ex))
        {
            // this link is lost either way, its key already went out. the next one gets managed code -xlinka
            if (P256.PlatformLacksCurve())
                P256.FallBack(ex);
            throw;
        }
    }

    public override void Dispose() => _key.Dispose();
}
