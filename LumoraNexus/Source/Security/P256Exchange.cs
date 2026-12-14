// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Security;

public abstract class P256Exchange : IDisposable
{
    // SubjectPublicKeyInfo DER: named curve, uncompressed point -xlinka
    public abstract byte[] PublicKey { get; }

    // SHA-256 of the shared x coordinate, 32 bytes big endian, same bytes DeriveKeyMaterial gives
    // null when the remote key has bytes past its end, throws CryptographicException when it isnt a P-256 key -xlinka
    public abstract byte[]? Derive(byte[] remoteSpki);

    public abstract void Dispose();
}
