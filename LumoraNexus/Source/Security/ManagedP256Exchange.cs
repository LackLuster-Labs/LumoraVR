// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;

namespace Lumora.Nexus.Security;

internal sealed class ManagedP256Exchange : P256Exchange
{
    private ECPrivateKeyParameters? _key;

    public ManagedP256Exchange()
    {
        var generator = new ECKeyPairGenerator();
        generator.Init(new ECKeyGenerationParameters(ManagedP256.Domain, ManagedP256.Random));
        var pair = generator.GenerateKeyPair();
        _key = (ECPrivateKeyParameters)pair.Private;
        PublicKey = ManagedP256.WriteSpki((ECPublicKeyParameters)pair.Public);
    }

    public override byte[] PublicKey { get; }

    public override byte[]? Derive(byte[] remoteSpki)
    {
        var key = _key ?? throw new ObjectDisposedException(nameof(P256Exchange));
        var remote = ManagedP256.ReadSpki(remoteSpki);
        // the fixed comb, same as key generation. the curves default multiplier takes steps that follow the private
        // scalars digits, the comb does the same work for every scalar -xlinka
        var shared = new FixedPointCombMultiplier().Multiply(remote.Q, key.D).Normalize();
        if (shared.IsInfinity)
            throw new CryptographicException("P-256 exchange gave the point at infinity.");
        var x = shared.AffineXCoord.GetEncoded();
        try
        {
            return SHA256.HashData(x);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(x);
        }
    }

    public override void Dispose() => _key = null;
}
