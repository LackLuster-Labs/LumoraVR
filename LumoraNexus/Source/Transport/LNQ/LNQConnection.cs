// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace Lumora.Nexus.Transport.LNQ;

// joining end of a QUIC link, lnq://<host>:<port>/<sessionId>, direct to the host
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macos")]
public sealed class LNQConnection : LNQLink
{
    private static readonly TimeSpan HandshakeWithin = TimeSpan.FromSeconds(8);

    public LNQConnection(Uri address)
        : base(isClient: true, address, $"QUIC:{address.Host}:{address.Port}")
    {
    }

    public override void Connect(Action<string> statusCallback)
    {
        statusCallback?.Invoke($"Connecting over QUIC to {Address.Host}:{Address.Port}");
        _ = Task.Run(ConnectAsync);
    }

    private async Task ConnectAsync()
    {
        QuicConnection? connection = null;
        byte[]? presented = null;
        try
        {
            string host = Address.DnsSafeHost;
            EndPoint remote = IPAddress.TryParse(host, out var literal)
                ? new IPEndPoint(literal, Address.Port)
                : new DnsEndPoint(host, Address.Port);
            var options = new QuicClientConnectionOptions
            {
                RemoteEndPoint = remote,
                DefaultStreamErrorCode = StreamErrorCode,
                DefaultCloseErrorCode = CloseErrorCode,
                MaxInboundUnidirectionalStreams = LegCount,
                MaxInboundBidirectionalStreams = 0,
                IdleTimeout = TimeSpan.FromMilliseconds(Framed.FramedLink.SilenceTimeoutMs + 5000),
                KeepAliveInterval = TimeSpan.FromSeconds(5),
                HandshakeTimeout = HandshakeWithin,
                InitialReceiveWindowSizes = Windows,
                ClientAuthenticationOptions = new SslClientAuthenticationOptions
                {
                    ApplicationProtocols = new List<SslApplicationProtocol> { Protocol },
                    TargetHost = "lumora-session",
                    // no CA can vouch for a host so any cert gets in, but its hash goes into the crypto handshake
                    // inside and the join signs that, so a stranger's cert breaks the join instead of reading it
                    RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    {
                        if (certificate == null)
                            return false;
                        presented = LNQCertificate.HashOf(certificate);
                        return true;
                    },
                },
            };
            connection = await QuicConnection.ConnectAsync(options, Token).ConfigureAwait(false);
            if (IsClosed)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                return;
            }
            if (presented == null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                Fail($"QUIC to {Address.Host}:{Address.Port}: no certificate");
                return;
            }
            BindOuter(presented);
            await RunAsync(connection).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (connection != null)
                await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (connection != null)
                await connection.DisposeAsync().ConfigureAwait(false);
            Fail($"QUIC to {Address.Host}:{Address.Port}: {ex.Message}");
        }
    }
}
