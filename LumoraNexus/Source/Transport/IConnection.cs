// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;

namespace Lumora.Nexus.Transport;

public interface IConnection : IDisposable
{
    bool IsOpen { get; }

    string FailReason { get; }

    IPAddress IP { get; }

    Uri Address { get; }

    string Identifier { get; }

    ulong ReceivedBytes { get; }
    // bytes sent on the wire, measured the same way as ReceivedBytes
    ulong SentBytes { get; }

    // ms, -1 if unknown (not connected yet). diagnostics only
    int Ping { get; }

    // reliable packets only, lost over sent is the link's loss. data dropped unsent behind a backlog isn't loss
    // zero where the transport can't see it (a stream resends below us). diagnostics only
    long PacketsSent => 0;

    long PacketsLost => 0;

    // queued data not on the wire yet, in packets, held by pacing or the transport. diagnostics only
    int QueuedPackets => 0;

    // all channels, zero where unknown. the sync loop paces on this
    long PendingSendBytes => 0;

    // diagnostics and telemetry only
    bool IsEncrypted { get; }

    // short name for diagnostics, e.g. "LNL", "Steam"
    string TransportName { get; }

    // via a relay node, so the address is the node's and shared with every other relayed peer
    bool ViaRelay => false;

    // same 32 bytes at both ends of one link and different on each leg of anything sitting in the middle, the join
    // signs it so a relay that reads traffic cant pass the handshake through. null until the link is up
    byte[]? LinkBinding => null;

    event Action<IConnection> Closed;

    event Action<IConnection> Connected;

    event Action<IConnection> ConnectionFailed;

    event Action<byte[], int> DataReceived;

    // DataReceived lends its array, a pooled one longer than the message. the receiver keeps nothing of it and gives
    // it back to ArrayPool<byte>.Shared once the message is read
    bool LendsReceived => false;

    void Connect(Action<string> statusCallback);

    void Close();

    void Send(byte[] data, int length, bool reliable, bool background);

    // reliable, can arrive out of order with other bulk sends, for self-addressed data like asset chunks
    void SendBulk(byte[] data, int length) => Send(data, length, reliable: true, background: true);

    // live media like a shared screen, unreliable. a transport that can should send it only with what its sync traffic
    // leaves and drop it first on a slow link, sync never waits behind it - xlinka
    void SendMedia(byte[] data, int length) => Send(data, length, reliable: false, background: false);

    // media this link dropped unsent for a slow link, zero where unknown. diagnostics only
    long DroppedMedia => 0;

    // file bytes this link holds back unsent waiting for its share of the upload, zero where unknown
    long BulkBacklogBytes => 0;

    // largest piece of file data worth handing over at once. a piece leaves as one burst at the slowest point of the
    // path and a voice frame landing behind it waits for all of it, so a thin link wants them small. where the
    // transport cuts and orders pieces itself it can take the most a sender cuts -xlinka
    int BulkPieceBytes => int.MaxValue;

    // file data this peer still has coming. where links share one upload the least goes first, the rest get what it
    // leaves. nothing where the transport shares nothing -xlinka
    void RankBulk(long bytesLeft) { }

    // no-op for transports whose manager polls centrally like Steam. called from the session managers per-frame poll loop -xlinka
    void Poll();
}
