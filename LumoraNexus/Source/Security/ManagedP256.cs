// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;

namespace Lumora.Nexus.Security;

// keys cross in the one shape every platform writes for a P-256 key, SubjectPublicKeyInfo, named curve prime256v1,
// uncompressed point, 91 bytes. anything else gets refused, bytes past the end included -xlinka
internal static class ManagedP256
{
    private const int SpkiLength = 91;

    private static readonly byte[] SpkiHeader =
    {
        0x30, 0x59, 0x30, 0x13, 0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01,
        0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x03, 0x01, 0x07, 0x03, 0x42, 0x00,
    };

    // the curve's own field code, whose lookup tables read every entry under a mask -xlinka
    internal static readonly ECDomainParameters Domain = new(CustomNamedCurves.GetByName("secp256r1"));

    internal static readonly SecureRandom Random = new(new CryptoApiRandomGenerator());

    public static byte[] WriteSpki(ECPublicKeyParameters key)
    {
        var spki = new byte[SpkiLength];
        SpkiHeader.CopyTo(spki, 0);
        key.Q.GetEncoded(false).CopyTo(spki, SpkiHeader.Length);
        return spki;
    }

    public static ECPublicKeyParameters ReadSpki(ReadOnlySpan<byte> spki)
    {
        if (spki.Length != SpkiLength || !spki.StartsWith(SpkiHeader))
            throw new CryptographicException("Not a P-256 public key.");
        try
        {
            return new ECPublicKeyParameters(Domain.Curve.DecodePoint(spki.Slice(SpkiHeader.Length)), Domain);
        }
        catch (ArgumentException)
        {
            throw new CryptographicException("Not a point on P-256.");
        }
    }

    public static bool Verify(ReadOnlySpan<byte> spki, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature,
        DSASignatureFormat format)
    {
        var key = ReadSpki(spki);
        var signer = SignerUtilities.GetSigner(format switch
        {
            DSASignatureFormat.Rfc3279DerSequence => "SHA-256withECDSA",
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation => "SHA-256withPLAIN-ECDSA",
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        });
        signer.Init(false, key);
        signer.BlockUpdate(data);
        return signer.VerifySignature(signature.ToArray());
    }
}
