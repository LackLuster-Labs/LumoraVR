// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Sync;

public class ControlMessage : SyncMessage
{
    public enum Message
    {
        JoinRequest,
        JoinGrant,
        JoinStartDelta,
        JoinReject,
        ServerClose,
        WorldSnapshot,
        RequestFullState,

        // Asset transfer protocol
        AssetRequest,
        // Job ID, URI, total byte count
        AssetTransmissionStart,
        // Job ID, byte offset, chunk bytes
        AssetChunk,
        AssetNextChunkRequest,
        AssetNotAvailable,

        // host to joiner, nonce the joiner has to sign with its machine key
        JoinChallenge,
        // joiner to host, the signed challenge nonce
        JoinAuthenticate,

        // session clock. append only never reorder, this enum goes on the wire as a byte, moving a value renames
        // every fucking message from a peer on the other build -xlinka
        // peer to authority, clock probe with the senders own stamp
        ClockRequest,
        // authority to peer, that stamp echoed plus the authoritys reading
        ClockReply,

        // peer -> authority. payload = 7-bit count then that many RefIDs. authority returns a full record for each
        ResyncElements,
        // peer -> authority, pushed full state applied. authority stops refusing deltas and rebases the link cursor
        // cant be inferred from the peers counter, it keeps running across the repair
        ResyncComplete,

        // peer -> authority, the claimed account as id + login session, or nothing for signed out
        AccountChange,
        // authority -> peer, nonce the claimed account has to sign
        AccountChallenge,
        // peer -> authority, that nonce signed with the account key
        AccountProof,
    }

    public override MessageType MessageType => MessageType.Control;
    public override bool Reliable => true;

    public bool IsAssetTransfer => ControlMessageType is Message.AssetRequest or Message.AssetTransmissionStart
        or Message.AssetChunk or Message.AssetNextChunkRequest or Message.AssetNotAvailable;

    // acks skip the background channel, stuck behind our own uploads the transfers in both directions stall each
    // other
    // starts and chunks keep their order on the background channel -xlinka
    public override bool Background => IsAssetTransfer && ControlMessageType != Message.AssetNextChunkRequest;

    public Message ControlMessageType { get; set; }
    public byte[] Payload { get; set; } = null!;

    public ControlMessage(Message type, IConnection sender = null!)
        : base(0, 0, sender)
    {
        ControlMessageType = type;
    }

    // straight into the encoders stream. going through Encode copies every 64 KB chunk three times, garbage at three
    // times the link rate, fuck that -xlinka
    public override int EncodeInto(MemoryStream output, BinaryWriter writer)
    {
        output.SetLength(0);
        Write(writer);
        writer.Flush();
        return (int)output.Length;
    }

    public override byte[] Encode()
    {
        using var output = new MemoryStream((Payload?.Length ?? 0) + 32);
        using var writer = new BinaryWriter(output);
        Write(writer);
        writer.Flush();
        return output.ToArray();
    }

    private void Write(BinaryWriter writer)
    {
        writer.Write((byte)MessageType);
        writer.Write7BitEncoded(SenderStateVersion);
        writer.Write7BitEncoded(SenderSyncTick);
        writer.Write((byte)ControlMessageType);

        if (Payload != null)
        {
            writer.Write7BitEncoded((ulong)Payload.Length);
            writer.Write(Payload);
        }
        else
        {
            writer.Write7BitEncoded(0UL);
        }
    }

    public static ControlMessage Decode(BinaryReader reader)
    {
        var type = (Message)reader.ReadByte();
        var msg = new ControlMessage(type);

        // bounded read, peer-declared length is capped before allocating
        msg.Payload = reader.ReadBoundedBytes7Bit(NetworkLimits.MaxControlMessagePayload);
        return msg;
    }
}
