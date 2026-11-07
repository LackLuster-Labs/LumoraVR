// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Discovery;

// keep thumbnails out of the beacon so it stays one datagram, access points can drop the bloody fragmented broadcasts - xlinka
public sealed class LANThumbnailServer : IDisposable
{
    public const int MaxPictureBytes = 256 * 1024;
    private const int MaxSessionIdBytes = 128;
    private const int MaxClients = 4;
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(3);
    private static readonly byte[] Ask = Encoding.ASCII.GetBytes("LTH1");

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<string, byte[]?> _pictureFor;
    private int _clients;

    public int Port { get; }

    private LANThumbnailServer(TcpListener listener, Func<string, byte[]?> pictureFor)
    {
        _listener = listener;
        _pictureFor = pictureFor;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    // pictureFor gets the asked session id and gives the picture, null when its not ours or there is none yet
    public static LANThumbnailServer? TryStart(Func<string, byte[]?> pictureFor)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Any, 0);
            listener.Start(8);
            return new LANThumbnailServer(listener, pictureFor);
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"[lnl] LAN picture server could not start: {ex.Message}");
            return null;
        }
    }

    private async Task AcceptLoopAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested)
                    return;
                LumoraLogger.Debug($"[lnl] LAN picture accept failed: {ex.Message}");
                continue;
            }
            if (Interlocked.Increment(ref _clients) > MaxClients)
            {
                Interlocked.Decrement(ref _clients);
                client.Dispose();
                continue;
            }
            _ = Task.Run(() => AnswerAsync(client, token));
        }
    }

    private async Task AnswerAsync(TcpClient client, CancellationToken token)
    {
        try
        {
            using (client)
            using (var within = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                within.CancelAfter(AnswerWithin);
                client.NoDelay = true;
                var stream = client.GetStream();
                var head = new byte[Ask.Length + 1];
                await stream.ReadExactlyAsync(head, within.Token).ConfigureAwait(false);
                if (!head.AsSpan(0, Ask.Length).SequenceEqual(Ask) || head[Ask.Length] == 0 || head[Ask.Length] > MaxSessionIdBytes)
                    return;
                var id = new byte[head[Ask.Length]];
                await stream.ReadExactlyAsync(id, within.Token).ConfigureAwait(false);
                var picture = _pictureFor(Encoding.UTF8.GetString(id));
                if (picture != null && picture.Length > MaxPictureBytes)
                    picture = null;
                var length = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(length, picture?.Length ?? 0);
                await stream.WriteAsync(length, within.Token).ConfigureAwait(false);
                if (picture != null)
                    await stream.WriteAsync(picture, within.Token).ConfigureAwait(false);
                await stream.FlushAsync(within.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.IO.IOException or SocketException or ObjectDisposedException
                                       or System.IO.EndOfStreamException)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"[lnl] LAN picture answer failed: {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _clients);
        }
    }

    // null on any failure or when the host has no picture yet
    public static async Task<byte[]?> FetchAsync(IPAddress host, int port, string sessionId, CancellationToken token)
    {
        var id = Encoding.UTF8.GetBytes(sessionId ?? "");
        if (host == null || port is <= 0 or > 65535 || id.Length == 0 || id.Length > MaxSessionIdBytes)
            return null;
        try
        {
            using var within = CancellationTokenSource.CreateLinkedTokenSource(token);
            within.CancelAfter(AnswerWithin);
            using var client = new TcpClient(host.AddressFamily);
            client.NoDelay = true;
            await client.ConnectAsync(host, port, within.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            var ask = new byte[Ask.Length + 1 + id.Length];
            Buffer.BlockCopy(Ask, 0, ask, 0, Ask.Length);
            ask[Ask.Length] = (byte)id.Length;
            Buffer.BlockCopy(id, 0, ask, Ask.Length + 1, id.Length);
            await stream.WriteAsync(ask, within.Token).ConfigureAwait(false);
            var length = new byte[4];
            await stream.ReadExactlyAsync(length, within.Token).ConfigureAwait(false);
            int size = BinaryPrimitives.ReadInt32BigEndian(length);
            if (size <= 0 || size > MaxPictureBytes)
                return null;
            var picture = new byte[size];
            await stream.ReadExactlyAsync(picture, within.Token).ConfigureAwait(false);
            return picture;
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.IO.IOException or SocketException or ObjectDisposedException
                                       or System.IO.EndOfStreamException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }
}
