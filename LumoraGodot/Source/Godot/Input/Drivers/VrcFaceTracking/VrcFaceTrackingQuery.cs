// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Osc;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class VrcFaceTrackingQuery : IDisposable
{
    private readonly Dictionary<string, byte[]> _documents = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly string _id = Guid.NewGuid().ToString("N")[..8];
    private Task? _run;
    private string? _peer;
    private int _peerPort;
    private bool _refreshAvatar = true;
    private long _lastSuccess;
    private int _httpPort;
    private int _senderAlive;
    private int _senderGeneration;
    private bool _disposed;

    public bool SenderAlive => Volatile.Read(ref _senderAlive) != 0;
    public int SenderGeneration => Volatile.Read(ref _senderGeneration);
    public bool IsListening => Volatile.Read(ref _httpPort) != 0;
    public int HttpPort => Volatile.Read(ref _httpPort);

    public VrcFaceTrackingQuery(int oscPort, IReadOnlyList<string> parameterNames)
    {
        if (oscPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(oscPort));
        ArgumentNullException.ThrowIfNull(parameterNames);
        if (parameterNames.Count > 512)
            throw new ArgumentException("Too many tracking parameters.", nameof(parameterNames));

        var root = Branch("/");
        var avatar = Branch("/avatar");
        root["CONTENTS"]!["avatar"] = avatar;
        avatar["CONTENTS"]!["change"] = Value("/avatar/change", "s", JsonValue.Create("lumora-face-tracking"), 1);
        avatar["CONTENTS"]!["name"] = Value("/avatar/name", "s", JsonValue.Create("Lumora"), 1);
        // packed mode hides tracker status too and its default eye bytes cant prove the eye hardware is live - xlinka
        avatar["CONTENTS"]!["avatarfullfacetracking"] = Value("/avatar/avatarfullfacetracking", "F", JsonValue.Create(false), 1);
        var parameters = Branch("/avatar/parameters");
        avatar["CONTENTS"]!["parameters"] = parameters;
        foreach (string name in parameterNames)
            AddParameter(parameters, name);
        AddParameter(parameters, "EyeTrackingActive");
        AddParameter(parameters, "ExpressionTrackingActive");
        AddParameter(parameters, "LipTrackingActive");
        Cache(root);
        _documents["?HOST_INFO"] = JsonSerializer.SerializeToUtf8Bytes(new
        {
            NAME = "Lumora Face Tracking",
            OSC_IP = "127.0.0.1",
            OSC_PORT = oscPort,
            OSC_TRANSPORT = "UDP",
            EXTENSIONS = new { ACCESS = true, TYPE = true, VALUE = true },
        });
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _run ??= Task.Run(Run);
        }
    }

    private async Task Run()
    {
        var stop = _stop.Token;
        bool warned = false;
        while (!stop.IsCancellationRequested)
        {
            TcpListener? listener = null;
            VrcFaceTrackingDiscovery? discovery = null;
            using var session = CancellationTokenSource.CreateLinkedTokenSource(stop);
            Task? http = null, dns = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start(8);
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                discovery = new VrcFaceTrackingDiscovery(_id, port, Found);
                Volatile.Write(ref _httpPort, port);
                warned = false;
                http = Accept(listener, session.Token);
                dns = discovery.Listen(session.Token);
                using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(800), MaxResponseContentBufferSize = 8192 };
                long nextAnnouncement = 0;
                while (!stop.IsCancellationRequested)
                {
                    if (http.IsCompleted)
                        await http.ConfigureAwait(false);
                    if (dns.IsCompleted)
                        await dns.ConfigureAwait(false);
                    if (Environment.TickCount64 >= nextAnnouncement)
                    {
                        await discovery.Announce(session.Token).ConfigureAwait(false);
                        nextAnnouncement = Environment.TickCount64 + 2000;
                    }
                    await Probe(client, session.Token).ConfigureAwait(false);
                    await Task.Delay(1000, session.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) when (ex is SocketException or IOException or HttpRequestException or NetworkInformationException)
            {
                if (!warned && !stop.IsCancellationRequested)
                {
                    LumoraLogger.Warn($"VRCFaceTracking: local discovery unavailable ({ex.GetType().Name}); retrying");
                    warned = true;
                }
            }
            finally
            {
                Volatile.Write(ref _httpPort, 0);
                session.Cancel();
                listener?.Stop();
                if (discovery != null)
                {
                    using var goodbye = new CancellationTokenSource(200);
                    try { await discovery.Goodbye(goodbye.Token).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { }
                    discovery.Dispose();
                }
                await Finish(http).ConfigureAwait(false);
                await Finish(dns).ConfigureAwait(false);
                lock (_gate)
                {
                    _peer = null;
                    _peerPort = 0;
                    SetAlive(false);
                }
            }
            if (!stop.IsCancellationRequested)
            {
                try { await Task.Delay(3000, stop).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
        }
    }

    private static async Task Finish(Task? task)
    {
        if (task == null)
            return;
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or IOException) { }
    }

    private void Found(string name, int port, bool goodbye)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            if (goodbye)
            {
                if (name == _peer)
                {
                    _peer = null;
                    _peerPort = 0;
                    SetAlive(false);
                }
                return;
            }
            if (port == 0 || (_peer != name && SenderAlive))
                return;
            if (_peer != name || _peerPort != port)
            {
                SetAlive(false);
                _lastSuccess = 0;
                _refreshAvatar = true;
            }
            _peer = name;
            _peerPort = port;
        }
    }

    private async Task Probe(HttpClient client, CancellationToken stop)
    {
        string? peer;
        int port;
        lock (_gate) { peer = _peer; port = _peerPort; }
        if (peer == null || port == 0)
            return;
        bool success = false;
        int oscPort = 0;
        try
        {
            // VRCFT only sends changed values so a still eye isnt a disconnected tracker - xlinka
            string json = await client.GetStringAsync($"http://127.0.0.1:{port}/?HOST_INFO", stop).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            success = document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("NAME", out var name) && name.ValueKind == JsonValueKind.String
                && name.GetString()?.StartsWith("VRCFT", StringComparison.Ordinal) == true;
            if (success && document.RootElement.TryGetProperty("OSC_PORT", out var output)
                && output.ValueKind == JsonValueKind.Number && output.TryGetInt32(out int advertised)
                && advertised is > 0 and <= 65535)
                oscPort = advertised;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { }
        bool refresh;
        lock (_gate)
        {
            if (_disposed || _peer != peer || _peerPort != port)
                return;
            if (success)
                _lastSuccess = Environment.TickCount64;
            SetAlive(success || (_lastSuccess != 0 && Environment.TickCount64 - _lastSuccess < 3000));
            refresh = success && oscPort != 0 && _refreshAvatar;
        }
        if (refresh)
        {
            try
            {
                // VRCFT only reparses by itself on its first discovery, a reconnect needs avatar/change - xlinka
                using var sender = new UdpClient(AddressFamily.InterNetwork);
                byte[] message = new OscMessage("/avatar/change", OscArgument.String("lumora-face-tracking")).ToBytes();
                await sender.SendAsync(message, new IPEndPoint(IPAddress.Loopback, oscPort), stop).ConfigureAwait(false);
                lock (_gate)
                    if (_peer == peer && _peerPort == port)
                        _refreshAvatar = false;
            }
            catch (SocketException) { }
        }
    }

    private void SetAlive(bool alive)
    {
        int next = alive ? 1 : 0;
        if (Interlocked.Exchange(ref _senderAlive, next) != next)
        {
            if (!alive)
            {
                Interlocked.Increment(ref _senderGeneration);
                _refreshAvatar = true;
            }
        }
    }

    private async Task Accept(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            using var connection = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
            try { await Serve(connection, stop).ConfigureAwait(false); }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { }
        }
    }

    private async Task Serve(TcpClient connection, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(1500);
        var stream = connection.GetStream();
        byte[] request = new byte[4096];
        int length = 0, end = -1;
        while (length < request.Length && end < 0)
        {
            int read = await stream.ReadAsync(request.AsMemory(length), timeout.Token).ConfigureAwait(false);
            if (read == 0)
                return;
            length += read;
            end = request.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
        }
        if (end < 0)
            return;
        int lineEnd = request.AsSpan(0, end + 2).IndexOf("\r\n"u8);
        string[] line = Encoding.ASCII.GetString(request, 0, lineEnd).Split(' ');
        if (line.Length != 3 || line[0] != "GET")
            return;
        string path = line[1];
        if (path == "/?HOST_INFO")
            path = "?HOST_INFO";
        else if (path.Length > 1)
            path = path.TrimEnd('/');
        bool found = _documents.TryGetValue(path, out byte[]? body);
        body ??= "{}"u8.ToArray();
        byte[] headers = Encoding.ASCII.GetBytes($"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, timeout.Token).ConfigureAwait(false);
        await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
    }

    private static JsonObject Branch(string path) => new() { ["FULL_PATH"] = path, ["CONTENTS"] = new JsonObject() };

    private static JsonObject Value(string path, string type, JsonNode? value, int access = 2) => new()
    {
        ["FULL_PATH"] = path,
        ["TYPE"] = type,
        ["ACCESS"] = access,
        ["VALUE"] = new JsonArray(value),
    };

    private static void AddParameter(JsonObject parameters, string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 160)
            throw new ArgumentException("Invalid tracking parameter name.", nameof(name));
        foreach (char c in name)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '/'))
                throw new ArgumentException("Invalid tracking parameter name.", nameof(name));
        JsonObject parent = parameters;
        string path = "/avatar/parameters";
        string[] parts = name.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0)
                throw new ArgumentException("Invalid tracking parameter name.", nameof(name));
            path += "/" + parts[i];
            var contents = (JsonObject)parent["CONTENTS"]!;
            if (i < parts.Length - 1)
            {
                contents[parts[i]] ??= Branch(path);
                parent = (JsonObject)contents[parts[i]]!;
            }
            else
            {
                bool status = name is "EyeTrackingActive" or "ExpressionTrackingActive" or "LipTrackingActive";
                contents[parts[i]] = Value(path, status ? "F" : "f", status ? JsonValue.Create(false) : JsonValue.Create(0f));
            }
        }
    }

    private void Cache(JsonObject node)
    {
        _documents[node["FULL_PATH"]!.GetValue<string>()] = JsonSerializer.SerializeToUtf8Bytes(node);
        if (node["CONTENTS"] is JsonObject children)
            foreach (var child in children)
                Cache((JsonObject)child.Value!);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            SetAlive(false);
            _stop.Cancel();
        }
    }
}
