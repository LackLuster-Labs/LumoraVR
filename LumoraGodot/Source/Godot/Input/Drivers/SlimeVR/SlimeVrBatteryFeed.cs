// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// over the socket SlimeVR Servers own window uses, on a task of its own and only while trackers come in
// fails quietly, an old server or a shut firewall only costs the battery levels - xlinka
internal sealed class SlimeVrBatteryFeed
{
    public const int ServerPort = 21110;
    private const int AskEveryMs = 20_000;
    private const int RetryMs = 30_000;
    private const int AnswerWaitMs = 4_000;
    private const int MostBytes = 1 << 20;

    private const long GoodForMs = 60_000;

    private readonly object _gate = new();
    private readonly float[] _levels = new float[8];
    private readonly int _port;
    private CancellationTokenSource? _stop;
    private long _answeredAt = -1;
    private bool _told;

    public SlimeVrBatteryFeed(int port = ServerPort) => _port = port;

    public void Run(IPAddress server)
    {
        if (_stop != null)
            return;
        var stop = _stop = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(server, stop.Token));
    }

    public void Stop()
    {
        _stop?.Cancel();
        _stop = null;
        lock (_gate)
            _answeredAt = -1;
    }

    // 0..1 for one of the eight points SlimeVR sends, -1 when unknown
    public float Level(int point, long now)
    {
        lock (_gate)
            return _answeredAt >= 0 && now - _answeredAt <= GoodForMs ? _levels[point] : -1f;
    }

    private async Task LoopAsync(IPAddress server, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await TalkAsync(server, stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!_told && !stop.IsCancellationRequested)
                {
                    _told = true;
                    LumoraLogger.Log($"SlimeVR: no battery levels from the server ({ex.GetType().Name}), asking again now and then");
                }
            }
            try
            {
                await Task.Delay(RetryMs, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task TalkAsync(IPAddress server, CancellationToken stop)
    {
        using var socket = new ClientWebSocket();
        // always this machine or the local network, a proxy has no business in between
        socket.Options.Proxy = null;
        using (var wait = Within(stop))
            await socket.ConnectAsync(new Uri($"ws://{server}:{_port}"), wait.Token).ConfigureAwait(false);

        var buffer = new byte[16 * 1024];
        var levels = new float[8];
        while (socket.State == WebSocketState.Open)
        {
            using (var wait = Within(stop))
            {
                await socket.SendAsync(SlimeVrBatteryData.Request, WebSocketMessageType.Binary, true, wait.Token).ConfigureAwait(false);
                // the server sends a few text messages meant for other clients first, so skip to the binary answer
                while (true)
                {
                    int length = 0;
                    ValueWebSocketReceiveResult part;
                    do
                    {
                        if (length == buffer.Length)
                        {
                            if (buffer.Length >= MostBytes)
                                return;
                            Array.Resize(ref buffer, buffer.Length * 2);
                        }
                        part = await socket.ReceiveAsync(buffer.AsMemory(length), wait.Token).ConfigureAwait(false);
                        if (part.MessageType == WebSocketMessageType.Close)
                            return;
                        length += part.Count;
                    }
                    while (!part.EndOfMessage);
                    if (part.MessageType == WebSocketMessageType.Binary && SlimeVrBatteryData.TryRead(buffer.AsSpan(0, length), levels))
                        break;
                }
            }
            lock (_gate)
            {
                if (stop.IsCancellationRequested)
                    return;
                levels.CopyTo(_levels, 0);
                _answeredAt = Environment.TickCount64;
            }
            await Task.Delay(AskEveryMs, stop).ConfigureAwait(false);
        }
    }

    private static CancellationTokenSource Within(CancellationToken stop)
    {
        var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(AnswerWaitMs);
        return wait;
    }
}
