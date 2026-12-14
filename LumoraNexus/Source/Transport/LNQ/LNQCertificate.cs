// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Lumora.Nexus.Transport.LNQ;

// QUIC wont run without TLS and a host has no name a public CA would sign, so each run makes its own short-lived cert
// nothing trusts it up front, its hash goes into the crypto handshake inside the link and the signed join covers
// that, so only the cert the real host showed gets a joiner in -xlinka
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
internal static class LNQCertificate
{
    private static readonly object Gate = new();
    private static X509Certificate2? _current;

    public static X509Certificate2 Current
    {
        get
        {
            lock (Gate)
            {
                if (_current != null && _current.NotAfter > DateTime.Now.AddDays(1))
                    return _current;
                _current = Make();
                return _current;
            }
        }
    }

    public static byte[] HashOf(X509Certificate certificate) => SHA256.HashData(certificate.GetRawCertData());

    private static X509Certificate2 Make()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=lumora-session", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
        var now = DateTimeOffset.UtcNow;
        using var made = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(30));
        // the windows TLS stack refuses a key that only lives in memory for fucks sake, so round trip it through a PFX
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }
}
