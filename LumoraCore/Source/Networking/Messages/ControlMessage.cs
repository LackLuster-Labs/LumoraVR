// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking;
using Lumora.Nexus.Protocol;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Messages;

public enum ControlMessageType : byte
{
    JoinRequest = 0,

    // carries UserID, MaxUsers, WorldTime, StateVersion
    JoinGrant = 1,

    JoinStartDelta = 2,

    Leave = 3,

    Kick = 4,

    Ping = 5,

    Pong = 6
}

public class ControlMessage
{
    public ControlMessageType SubType;
    public byte[] Data = null!;

    public MessageType Type => MessageType.Control;
    public bool Reliable => true;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write((byte)Type);
        writer.Write((byte)SubType);

        if (Data != null && Data.Length > 0)
        {
            writer.Write(Data.Length);
            writer.Write(Data);
        }
        else
        {
            writer.Write(0);
        }

        return ms.ToArray();
    }

    public static ControlMessage Decode(BinaryReader reader)
    {
        var message = new ControlMessage
        {
            SubType = (ControlMessageType)reader.ReadByte()
        };

        // bounded so a peer cant make us allocate past MaxControlMessagePayload with a huge length. empty payload, 0, is fine
        message.Data = reader.ReadBoundedBytesInt32(NetworkLimits.MaxControlMessagePayload);
        return message;
    }
}

public struct JoinRequestData
{
    public string UserName;
    public string MachineID;
    public string UserID;
    public byte HeadDevice;

    // DER SubjectPublicKeyInfo of the machine key. MachineID must hash to this
    // the joiner signs the host's challenge nonce with the matching private key to get in, that's what makes
    // MachineID more than free text -xlinka
    public byte[] MachinePublicKey;

    // empty = guest, machine key only
    // account public key never sent, host fetches the trusted one from the cloud so a joiner cant pick its own -xlinka
    public string AccountUserId;
    public string AccountSessionId;

    // random nonce from the joiner so the HOST proves ITS identity back
    // host signs it in JoinChallenge, joiner verifies before trusting the host -xlinka
    public byte[] HostVerificationToken;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(UserName ?? "");
        writer.Write(MachineID ?? "");
        writer.Write(UserID ?? "");
        writer.Write(HeadDevice);
        writer.Write(MachinePublicKey?.Length ?? 0);
        if (MachinePublicKey != null && MachinePublicKey.Length > 0)
            writer.Write(MachinePublicKey);
        writer.Write(AccountUserId ?? "");
        writer.Write(AccountSessionId ?? "");
        writer.Write(HostVerificationToken?.Length ?? 0);
        if (HostVerificationToken != null && HostVerificationToken.Length > 0)
            writer.Write(HostVerificationToken);

        return ms.ToArray();
    }

    public static JoinRequestData Decode(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        var result = new JoinRequestData
        {
            UserName = reader.ReadString(),
            MachineID = reader.ReadString(),
            UserID = reader.ReadString(),
            HeadDevice = reader.ReadByte(),
            MachinePublicKey = Array.Empty<byte>(),
            AccountUserId = "",
            AccountSessionId = "",
            HostVerificationToken = Array.Empty<byte>()
        };

        // everything past HeadDevice is appended, read tolerantly so short/legacy payloads still decode
        // lengths bounded so a hostile peer can't make us allocate off a declared size -xlinka
        if (ms.Position < ms.Length)
        {
            int keyLen = reader.ReadInt32();
            if (keyLen > 0 && keyLen <= 8192)
                result.MachinePublicKey = reader.ReadBytes(keyLen);
        }
        if (ms.Position < ms.Length)
            result.AccountUserId = reader.ReadString();
        if (ms.Position < ms.Length)
            result.AccountSessionId = reader.ReadString();
        if (ms.Position < ms.Length)
        {
            int tokLen = reader.ReadInt32();
            if (tokLen > 0 && tokLen <= 1024)
                result.HostVerificationToken = reader.ReadBytes(tokLen);
        }

        return result;
    }
}

public struct JoinGrantData
{
    public ulong AssignedUserID;
    public ulong AllocationIDStart;
    public ulong AllocationIDEnd;
    public int MaxUsers;
    public double WorldTime;
    public ulong StateVersion;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(AssignedUserID);
        writer.Write(AllocationIDStart);
        writer.Write(AllocationIDEnd);
        writer.Write(MaxUsers);
        writer.Write(WorldTime);
        writer.Write(StateVersion);

        return ms.ToArray();
    }

    public static JoinGrantData Decode(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        return new JoinGrantData
        {
            AssignedUserID = reader.ReadUInt64(),
            AllocationIDStart = reader.ReadUInt64(),
            AllocationIDEnd = reader.ReadUInt64(),
            MaxUsers = reader.ReadInt32(),
            WorldTime = reader.ReadDouble(),
            StateVersion = reader.ReadUInt64()
        };
    }
}

public struct JoinRejectData
{
    public string Reason;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(Reason ?? "Join rejected");

        return ms.ToArray();
    }

    public static JoinRejectData Decode(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        return new JoinRejectData
        {
            Reason = reader.ReadString()
        };
    }
}

// host -> joiner, random nonce the joiner signs with its machine private key to prove it holds the key behind its
// MachineID
// fresh per join so a captured signature cant be replayed -xlinka
public struct JoinChallengeData
{
    public byte[] Nonce;

    // HostMachineId must hash to HostMachinePublicKey
    // HostMachineSignature = host signs the joiners HostVerificationToken with its machine key -xlinka
    public string HostMachineId;
    public byte[] HostMachinePublicKey;
    public byte[] HostMachineSignature;

    public string HostBuild;
    public bool HostModified;

    // signed-in host only, the same token signed with its account key, the joiner checks it against the key the
    // accounts service published for that login. empty = guest host
    public string HostAccountUserId;
    public string HostAccountSessionId;
    public byte[] HostAccountSignature;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(Nonce?.Length ?? 0);
        if (Nonce != null && Nonce.Length > 0)
            writer.Write(Nonce);
        writer.Write(HostMachineId ?? "");
        writer.Write(HostMachinePublicKey?.Length ?? 0);
        if (HostMachinePublicKey != null && HostMachinePublicKey.Length > 0)
            writer.Write(HostMachinePublicKey);
        writer.Write(HostMachineSignature?.Length ?? 0);
        if (HostMachineSignature != null && HostMachineSignature.Length > 0)
            writer.Write(HostMachineSignature);
        writer.Write(HostBuild ?? "");
        writer.Write(HostModified);
        writer.Write(HostAccountUserId ?? "");
        writer.Write(HostAccountSessionId ?? "");
        writer.Write(HostAccountSignature?.Length ?? 0);
        if (HostAccountSignature != null && HostAccountSignature.Length > 0)
            writer.Write(HostAccountSignature);

        return ms.ToArray();
    }

    public static JoinChallengeData Decode(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        var result = new JoinChallengeData
        {
            Nonce = Array.Empty<byte>(),
            HostMachineId = "",
            HostMachinePublicKey = Array.Empty<byte>(),
            HostMachineSignature = Array.Empty<byte>(),
            HostBuild = "",
            HostAccountUserId = "",
            HostAccountSessionId = "",
            HostAccountSignature = Array.Empty<byte>()
        };
        int len = reader.ReadInt32();
        if (len > 0 && len <= 1024)
            result.Nonce = reader.ReadBytes(len);
        // host identity fields are appended, may be missing on short/legacy payloads -xlinka
        if (ms.Position < ms.Length)
            result.HostMachineId = reader.ReadString();
        if (ms.Position < ms.Length)
        {
            int keyLen = reader.ReadInt32();
            if (keyLen > 0 && keyLen <= 8192)
                result.HostMachinePublicKey = reader.ReadBytes(keyLen);
        }
        if (ms.Position < ms.Length)
        {
            int sigLen = reader.ReadInt32();
            if (sigLen > 0 && sigLen <= 4096)
                result.HostMachineSignature = reader.ReadBytes(sigLen);
        }
        if (ms.Position < ms.Length)
            result.HostBuild = reader.ReadString();
        if (ms.Position < ms.Length)
            result.HostModified = reader.ReadBoolean();
        if (ms.Position < ms.Length)
            result.HostAccountUserId = reader.ReadString();
        if (ms.Position < ms.Length)
            result.HostAccountSessionId = reader.ReadString();
        if (ms.Position < ms.Length)
        {
            int accountLen = reader.ReadInt32();
            if (accountLen > 0 && accountLen <= 4096)
                result.HostAccountSignature = reader.ReadBytes(accountLen);
        }
        return result;
    }
}

// joiner -> host, signature over the challenge nonce with the machine private key
// host checks it against the public key from the JoinRequest -xlinka
public struct JoinAuthenticateData
{
    public byte[] Signature;          // machine-key signature over the challenge nonce
    public byte[] AccountSignature;   // optional account-key signature over the same nonce, when signed in
    public byte[] CompatHash;         // salted build proof = hash(build identity || challenge nonce)
    public bool Modified;

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(Signature?.Length ?? 0);
        if (Signature != null && Signature.Length > 0)
            writer.Write(Signature);
        writer.Write(AccountSignature?.Length ?? 0);
        if (AccountSignature != null && AccountSignature.Length > 0)
            writer.Write(AccountSignature);
        writer.Write(CompatHash?.Length ?? 0);
        if (CompatHash != null && CompatHash.Length > 0)
            writer.Write(CompatHash);
        writer.Write(Modified);

        return ms.ToArray();
    }

    public static JoinAuthenticateData Decode(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        var result = new JoinAuthenticateData
        {
            Signature = Array.Empty<byte>(),
            AccountSignature = Array.Empty<byte>(),
            CompatHash = Array.Empty<byte>()
        };
        int len = reader.ReadInt32();
        if (len > 0 && len <= 4096)
            result.Signature = reader.ReadBytes(len);
        // account signature appended, absent for guest/legacy -xlinka
        if (ms.Position < ms.Length)
        {
            int accLen = reader.ReadInt32();
            if (accLen > 0 && accLen <= 4096)
                result.AccountSignature = reader.ReadBytes(accLen);
        }
        // compat hash appended last, may be absent, the host decides fail-closed itself -xlinka
        if (ms.Position < ms.Length)
        {
            int hashLen = reader.ReadInt32();
            if (hashLen > 0 && hashLen <= 4096)
                result.CompatHash = reader.ReadBytes(hashLen);
        }
        if (ms.Position < ms.Length)
            result.Modified = reader.ReadBoolean();
        return result;
    }
}
