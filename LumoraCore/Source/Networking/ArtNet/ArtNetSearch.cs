// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

// send from the protocol port because devices reply there or to the source port
// share one paced search across callers - xlinka
internal sealed class ArtNetSearch : IUdpConsumer
{
    private static readonly object Lock = new();
    private static Task<ArtNetSearchResult>? _running;

    private readonly object _found = new();
    private readonly Dictionary<(IPAddress Address, byte Bind), ArtPollReplyPacket> _replies = new();

    public static async Task<ArtNetSearchResult> FindAsync(string asker, AccessWorld world, string? stated, CancellationToken cancel)
    {
        var target = AccessTarget.OnLocalNetwork(AccessScope.ArtNetFind, ArtNetProtocol.Port).In(world);
        var answer = await ScriptWebClient.Shared.Access.AskAsync(target, asker, world.Name, stated, cancel).ConfigureAwait(false);
        if (answer != WebAccessAnswer.Allowed)
        {
            return ArtNetSearchResult.Denied(answer == WebAccessAnswer.Denied
                ? "Searching the network was denied"
                : "Searching the network was not answered");
        }
        Task<ArtNetSearchResult> search;
        lock (Lock)
        {
            if (_running is not { IsCompleted: false })
                _running = Task.Run(() => new ArtNetSearch().RunAsync());
            search = _running;
        }
        return await search.WaitAsync(cancel).ConfigureAwait(false);
    }

    private async Task<ArtNetSearchResult> RunAsync()
    {
        using var lease = UdpPorts.Join(ArtNetProtocol.Port, this, out var error);
        if (lease == null)
            return ArtNetSearchResult.Failed(error ?? "The port could not be opened");

        var poll = ArtNetCodec.WritePoll();
        bool polled = false;
        foreach (var network in AttachedNetworks.Broadcasts())
            polled |= lease.TrySend(poll, new IPEndPoint(network, ArtNetProtocol.Port), broadcast: true);
        if (!polled)
            return ArtNetSearchResult.Failed("There is no local network to search");

        await Task.Delay(TimeSpan.FromSeconds(ArtNetLimits.SearchSeconds)).ConfigureAwait(false);
        return new ArtNetSearchResult(WebOutcome.Response, Rows(), string.Empty) { Replies = Replies() };
    }

    private List<ArtNetFoundNode> Replies()
    {
        lock (_found)
            return _replies.Select(pair => new ArtNetFoundNode(pair.Key.Address.ToString(), pair.Value)).ToList();
    }

    private List<ArtNetNodeInfo> Rows() => ArtNetNodeRows.From(Replies());

    // port's thread. a flood of fake replies costs nothing past the cap
    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!ArtNetCodec.TryReadOpCode(datagram, out ushort opCode) || opCode != ArtNetProtocol.OpPollReply)
            return;
        lock (_found)
        {
            if (_replies.Count >= ArtNetLimits.MaxFoundNodes)
                return;
        }
        if (!ArtNetCodec.TryReadPollReply(datagram, out var reply))
            return;
        lock (_found)
            _replies.TryAdd((from, reply.BindIndex), reply);
    }
}
