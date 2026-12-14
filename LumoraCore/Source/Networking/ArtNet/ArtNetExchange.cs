// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Udp;

namespace Lumora.Core.Networking.ArtNet;

// bind the protocol port for the reply wait; allow one exchange per machine and refuse additional callers without queueing
// ignore other source addresses; callers obtain per-device consent first - xlinka
internal sealed class ArtNetExchange : IUdpConsumer
{
    // port's thread. return true when that was the last packet
    public delegate bool Reader(ReadOnlySpan<byte> datagram);

    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private readonly IPAddress _device;
    private readonly Reader _reader;
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ArtNetExchange(IPAddress device, Reader reader)
    {
        _device = device;
        _reader = reader;
    }

    // consent covers one device, a broadcast address isn't one whatever the graph calls it
    public static string? Refusal(IPAddress device)
        => AttachedNetworks.IsBroadcast(device) ? $"{device} is the broadcast address of a network" : null;

    public static bool TryEnter() => OneAtATime.Wait(0);

    public static void Leave() => OneAtATime.Release();

    // call between TryEnter and Leave. null when the reader got the last packet, else the error, "" on timeout
    public static async Task<string?> RunAsync(IPAddress device, byte[] packet, Reader reader, double seconds, CancellationToken cancel)
    {
        var exchange = new ArtNetExchange(device, reader);
        using var lease = UdpPorts.Join(ArtNetProtocol.Port, exchange, out var error);
        if (lease == null)
            return error ?? "The port could not be opened";
        if (!lease.TrySend(packet, new IPEndPoint(device, ArtNetProtocol.Port)))
            return "The packet could not be sent";
        var waited = Task.Delay(TimeSpan.FromSeconds(seconds), cancel);
        var first = await Task.WhenAny(exchange._done.Task, waited).ConfigureAwait(false);
        if (first == exchange._done.Task)
            return null;
        cancel.ThrowIfCancellationRequested();
        return string.Empty;
    }

    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (from.Equals(_device) && _reader(datagram))
            _done.TrySetResult();
    }
}
