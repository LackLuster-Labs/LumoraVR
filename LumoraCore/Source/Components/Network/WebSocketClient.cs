// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Components.Network;

// Uses ScriptWebSocket approval, address filtering and limits. Retries after ConnectRetryInterval on failures or closes,
// but stops on denied or unanswered approval. Events run on the world thread, connected first.
[ComponentCategory("Network")]
public sealed class WebSocketClient : HandledConnection
{
    public const float MinRetrySeconds = 1f;

    public readonly Sync<Uri> URL = new();

    // seconds, infinity means no retry. floored at 1 s so a world can't hammer a server
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> ConnectRetryInterval = new(10f);

    [NonPersistent]
    [DontCopy]
    public readonly Sync<bool> IsConnected = new();

    public event Action<WebSocketClient>? Connected;
    public event Action<WebSocketClient, string>? Closed;
    public event Action<WebSocketClient, string>? Error;
    public event Action<WebSocketClient, string>? TextMessageReceived;
    public event Action<WebSocketClient, byte[]>? BinaryMessageReceived;

    private CancellationTokenSource? _stop;
    private volatile ScriptWebSocket? _socket;
    private Uri? _url;
    private bool _handling;
    private float _retrySeconds;

    protected override bool IsConfigurationValid => URL.Value is { IsAbsoluteUri: true };

    public override string ToString() => $"{URL.Value} ({(IsConnected.Value ? "connected" : "not connected")})".TrimStart();

    protected override bool IsHandling => _handling;

    public override void OnChanges()
    {
        Volatile.Write(ref _retrySeconds, ConnectRetryInterval.Value);
        base.OnChanges();
    }

    protected override void StartHandling()
    {
        _handling = true;
        _url = URL.Value;
        var stop = new CancellationTokenSource();
        _stop = stop;
        _ = KeepConnectedAsync(_url, Requester, World.Name, AccessReason.Value, stop);
    }

    protected override void UpdateConfiguration()
    {
        if (URL.Value == _url)
            return;
        StopHandling();
        StartHandling();
    }

    protected override void StopHandling()
    {
        _handling = false;
        _url = null;
        _stop?.Cancel();
        _stop = null;
        bool wasOpen = _socket != null;
        _socket = null;
        SetStatus(IsConnected, false);
        if (wasOpen && !IsDestroyed)
            Closed?.Invoke(this, "the client stopped");
    }

    protected override void ClearStatus() => SetStatus(IsConnected, false);

    // null when sent, else the reason
    public Task<string?> SendAsync(string? text, CancellationToken cancel)
        => _socket is { } socket ? socket.SendAsync(text, cancel) : NotConnected();

    public Task<string?> SendAsync(byte[]? data, CancellationToken cancel)
        => _socket is { } socket ? socket.SendAsync(data, cancel) : NotConnected();

    private static Task<string?> NotConnected() => Task.FromResult<string?>("The client is not connected on this machine");

    private async Task KeepConnectedAsync(Uri url, string requester, string worldName, string? stated, CancellationTokenSource stop)
    {
        var token = stop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var closed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                var result = await ScriptWebSocket.ConnectAsync(url, null, null, 0f, requester, Asker, worldName,
                    (socket, text) => Post(token, () =>
                    {
                        Announce(socket, token);
                        TextMessageReceived?.Invoke(this, text);
                    }),
                    (_, reason) => closed.TrySetResult(reason),
                    token,
                    (socket, data) => Post(token, () =>
                    {
                        Announce(socket, token);
                        BinaryMessageReceived?.Invoke(this, data);
                    }),
                    stated).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                {
                    result.Socket?.Close();
                    return;
                }
                if (result.Socket is not { } socket)
                {
                    Post(token, () => Error?.Invoke(this, result.Error));
                    if (result.Outcome == WebOutcome.Denied)
                        return;
                }
                else
                {
                    Post(token, () => Announce(socket, token));
                    string reason = await closed.Task.ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        return;
                    Post(token, () =>
                    {
                        _socket = null;
                        SetStatus(IsConnected, false);
                        Closed?.Invoke(this, reason);
                        if (!socket.ClosedCleanly)
                            Error?.Invoke(this, reason);
                    });
                }

                float wait = Volatile.Read(ref _retrySeconds);
                if (float.IsNaN(wait) || wait >= float.MaxValue)
                    return;
                await Task.Delay(TimeSpan.FromSeconds(System.Math.Max(wait, MinRetrySeconds)), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // once per connection, before anything received on it, even if already closing. the closed event comes after
    private void Announce(ScriptWebSocket socket, CancellationToken token)
    {
        if (token.IsCancellationRequested || ReferenceEquals(_socket, socket))
            return;
        _socket = socket;
        SetStatus(IsConnected, true);
        Connected?.Invoke(this);
    }

    private void Post(CancellationToken token, Action action)
    {
        var world = World;
        if (world == null || world.IsDisposed)
            return;
        world.RunSynchronously(() =>
        {
            if (!token.IsCancellationRequested && !IsDestroyed)
                action();
        });
    }
}
