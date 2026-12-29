// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;

namespace Lumora.Fluids;

// after creation sparse records only with indices in range, full snapshot or append refused before any decode
// only growth allowed, empty to exactly the length
// put the reader back, SyncArray.Validate rereads the header after base.Validate without seeking, cheers for that -xlinka
public class WearerArray<T> : SyncArray<T>
{
    private const byte ModeFullSnapshot = 0;
    private const byte ModeSparseValues = 1;
    private const byte ModeAppended = 2;

    // max first sizing when no length is given
    public const int MaxUnsizedLength = 256;

    public WearerArray()
        : this(0)
    {
    }

    public WearerArray(int fixedLength)
    {
        FixedLength = Math.Max(0, fixedLength);
        MarkNonDrivable();
        MarkInboundRules();
    }

    // 0 = whatever the wearer first sized it to
    // a copy made from the wire gets nothing here, it judges against its own count set at creation
    public int FixedLength { get; private set; }

    public bool IsSized => FixedLength > 0 ? Count == FixedLength : Count > 0;

    public bool EnsureLength(int length)
    {
        if (FixedLength == 0 && length > 0)
            FixedLength = length;
        return EnsureLength();
    }

    // fills an empty array to its length with defaults
    // wearer calls it the frame it attaches the record, after the attach, so the append goes out in the creation
    // batch the host doesn't judge
    // never from the member's own init, those writes are never sent
    public bool EnsureLength()
    {
        if (FixedLength <= 0 || Count != 0)
            return IsSized;
        AddRange(new T[FixedLength]);
        return IsSized;
    }

    protected override MessageValidity ValidateInboundWrite(
        BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var validity = base.ValidateInboundWrite(inboundMessage, reader, rules);
        if (validity != MessageValidity.Valid)
            return validity;
        var sender = inboundMessage?.SenderUser;
        validity = WearerRule.CheckSender(this, sender);
        if (validity != MessageValidity.Valid)
            return validity;
        return CheckShape(reader, sender);
    }

    private MessageValidity CheckShape(BinaryReader reader, User? sender)
    {
        var stream = reader.BaseStream;
        if (!stream.CanSeek)
            return MessageValidity.Conflict;
        long start = stream.Position;
        try
        {
            int count = Count;
            int limit = FixedLength > 0 ? FixedLength : count;
            byte mode = reader.ReadByte();
            switch (mode)
            {
                case ModeSparseValues:
                    {
                        reader.Read7BitEncoded();
                        ulong changed = reader.Read7BitEncoded();
                        if (count == 0 || count != limit || changed > (ulong)limit)
                            return WearerRule.Reshaped(this, sender, "written before it was sized");
                        for (ulong i = 0; i < changed; i++)
                        {
                            ulong index = reader.Read7BitEncoded();
                            if (index >= (ulong)limit)
                                return WearerRule.Reshaped(this, sender, "index past its length");
                            SyncCoder.Decode<T>(reader);
                        }
                        return MessageValidity.Valid;
                    }
                case ModeFullSnapshot:
                    {
                        ulong size = reader.Read7BitEncoded();
                        return count == 0 && IsSizing(size) ? MessageValidity.Valid : WearerRule.Reshaped(this, sender, "replaced whole");
                    }
                case ModeAppended:
                    {
                        ulong from = reader.Read7BitEncoded();
                        ulong added = reader.Read7BitEncoded();
                        return count == 0 && from == 0 && IsSizing(added) ? MessageValidity.Valid : WearerRule.Reshaped(this, sender, "grown");
                    }
                default:
                    return WearerRule.Reshaped(this, sender, "record of unknown shape");
            }
        }
        catch (Exception)
        {
            return MessageValidity.Conflict;
        }
        finally
        {
            stream.Position = start;
        }
    }

    private bool IsSizing(ulong size)
        => FixedLength > 0 ? size == (ulong)FixedLength : size > 0 && size <= MaxUnsizedLength;
}
