// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;
using Lumora.Core.Networking;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Sync;

public abstract class BinaryMessageBatch : SyncMessage
{
    private MemoryStream _stream;
    private BinaryWriter _writer;
    private BinaryReader? _reader;
    private List<DataRecord> _dataRecords = new();
    private int _currentRecordIndex = -1;

    // Encode() sizing, a RefID plus 7-bit length per record and the fixed batch header
    // slack on purpose, overshooting costs nothing, undershooting costs a grow-and-copy
    private const int RecordHeaderAllowance = 16;
    private const int BatchHeaderAllowance = 48;

    public int DataRecordCount => _dataRecords.Count;

    public override abstract MessageType MessageType { get; }

    public override bool Reliable => true;
    public override bool Background => false;

    // Delta = position in the senders stream, only applied when exactly next. FULL-WORLD = supersedes every delta
    // up to and including N. PARTIAL full, drive corrections or single-element resync = 0, cursor stays behind
    // in-flight deltas for other elements. Confirmation = sequence of the relay not echoed, keeps the run unbroken -xlinka
    public ulong LinkSequence { get; set; }

    public int PayloadByteSize => _stream != null ? (int)_stream.Length : 0;

    // the records' bytes as they came, read only, for the sync thread before an apply
    internal ReadOnlySpan<byte> Payload => _stream != null && _stream.TryGetBuffer(out var bytes)
        ? bytes.AsSpan(0, (int)_stream.Length)
        : ReadOnlySpan<byte>.Empty;

    // the sync thread readied the component types this batch names, see BatchTypeNames
    internal bool TypesWarmed;

    public override int CompressionThreshold => 150;

    public BinaryMessageBatch(ulong stateVersion, ulong syncTick, IConnection sender = null!)
        : base(stateVersion, syncTick, sender)
    {
        _stream = new MemoryStream();
        _writer = new BinaryWriter(_stream);
    }

    // DATA RECORD MANAGEMENT

    public BinaryWriter BeginNewDataRecord(RefID targetID)
    {
        if (_currentRecordIndex >= 0)
            throw new InvalidOperationException("Previous data record not finished!");

        var record = new DataRecord
        {
            TargetID = targetID,
            StartOffset = (int)_stream.Position,
            Validity = MessageValidity.Valid
        };

        _dataRecords.Add(record);
        _currentRecordIndex = _dataRecords.Count - 1;
        _index?.TryAdd(targetID, _currentRecordIndex);

        // track the start, the header goes in FinishDataRecord
        return _writer;
    }

    public void FinishDataRecord(RefID targetID)
    {
        if (_currentRecordIndex < 0)
            throw new InvalidOperationException("No data record in progress!");

        var record = _dataRecords[_currentRecordIndex];
        if (record.TargetID != targetID)
            throw new InvalidOperationException("TargetID mismatch!");

        record.EndOffset = (int)_stream.Position;
        record.IsProcessed = false;
        _dataRecords[_currentRecordIndex] = record;
        _currentRecordIndex = -1;
    }

    // for a failed encode, drops the record and rewinds the stream
    public void CancelDataRecord()
    {
        if (_currentRecordIndex < 0)
            return; // Nothing to cancel

        var record = _dataRecords[_currentRecordIndex];
        _stream.Position = record.StartOffset;
        _dataRecords.RemoveAt(_currentRecordIndex);
        _currentRecordIndex = -1;
        _index = null;
    }

    public DataRecord GetDataRecord(int index)
    {
        return _dataRecords[index];
    }

    public int FindDataRecordIndex(RefID targetID)
    {
        if (_dataRecords.Count >= IndexFrom)
        {
            var index = _index ??= BuildIndex();
            return index.TryGetValue(targetID, out int at) ? at : -1;
        }
        for (int i = 0; i < _dataRecords.Count; i++)
        {
            if (_dataRecords[i].TargetID == targetID)
                return i;
        }
        return -1;
    }

    // record by target for a big batch, validating one looks up the parent record of every slot it makes and the
    // partner of every rule and without this that's a scan each. built on the decode thread for a received batch,
    // dropped when records go -xlinka
    private Dictionary<RefID, int>? _index;
    private const int IndexFrom = 32;

    private Dictionary<RefID, int> BuildIndex()
    {
        var index = new Dictionary<RefID, int>(_dataRecords.Count);
        for (int i = 0; i < _dataRecords.Count; i++)
            index.TryAdd(_dataRecords[i].TargetID, i);
        return index;
    }

    public BinaryReader SeekDataRecord(int index)
    {
        if (_reader == null)
        {
            _stream.Position = 0;
            _reader = new BinaryReader(_stream);
        }

        var record = _dataRecords[index];
        _stream.Position = record.StartOffset;

        // stored data has no RefID/length headers, they get parsed during Decode()
        return _reader;
    }

    // copies one record as-is into another batch, straight from this buffer
    public void CopyDataRecordTo(int index, BinaryMessageBatch target)
    {
        var record = _dataRecords[index];
        var writer = target.BeginNewDataRecord(record.TargetID);
        int length = record.EndOffset - record.StartOffset;
        if (length > 0)
        {
            if (_stream.TryGetBuffer(out var buffer))
                writer.Write(buffer.Array!, buffer.Offset + record.StartOffset, length);
            else
                writer.Write(_stream.ToArray(), record.StartOffset, length);
        }
        target.FinishDataRecord(record.TargetID);
        if (record.Coalescable)
            target.MarkLastRecordCoalescable();
    }

    // HOST. the record starting at that offset goes on with new bytes, put on the end of the buffer so offsets a
    // validator still holds on the old ones stay good
    internal bool ReplaceDataRecord(long startOffset, RefID targetID, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < _dataRecords.Count; i++)
        {
            var record = _dataRecords[i];
            if (record.StartOffset != startOffset || record.TargetID != targetID)
                continue;
            long position = _stream.Position;
            _stream.Position = _stream.Length;
            record.StartOffset = (int)_stream.Position;
            _stream.Write(data);
            record.EndOffset = (int)_stream.Position;
            _dataRecords[i] = record;
            _stream.Position = position;
            return true;
        }
        return false;
    }

    public void MarkLastRecordCoalescable() => MarkCoalescable(_dataRecords.Count - 1);

    public void MarkCoalescable(int index)
    {
        var record = _dataRecords[index];
        record.Coalescable = true;
        _dataRecords[index] = record;
    }

    public void MarkDataRecordAsProcessed(int index)
    {
        var record = _dataRecords[index];
        record.IsProcessed = true;
        _dataRecords[index] = record;
    }

    public bool IsProcessed(int index)
    {
        return _dataRecords[index].IsProcessed;
    }

    public void MarkDataRecordValidated(int index)
    {
        var record = _dataRecords[index];
        record.Validated = true;
        _dataRecords[index] = record;
    }

    public void InvalidateDataRecord(int index, bool conflict)
    {
        var record = _dataRecords[index];
        record.Validity = conflict ? MessageValidity.Conflict : MessageValidity.Invalid;
        _dataRecords[index] = record;
    }

    public void RemoveInvalidRecords()
    {
        if (_dataRecords.RemoveAll(r => r.Validity != MessageValidity.Valid) > 0)
            _index = null;
    }

    public void GetConflictingDataRecords(List<RefID> output)
    {
        foreach (var record in _dataRecords)
        {
            if (record.Validity == MessageValidity.Conflict)
                output.Add(record.TargetID);
        }
    }

    // ENCODING/DECODING

    // Header: [type][stateVersion:7bit][syncTick:7bit][senderTime:f64][linkSequence:7bit]
    // [confirmTime:7bit, Confirmation only][expectedRecords:7bit, Full only][writer:u8 part:u8, Delta only][recordCount:7bit], then
    // [RefID][len:7bit][data] per record.
    // header change: bump ProtocolCompatibility's protocol version, the join handshake refuses the mismatch -xlinka
    public override byte[] Encode()
    {
        // sized up front from payload plus a per-record header allowance so a big batch doesnt grow-and-copy
        // record bytes go straight from this batchs buffer, no byte[] per record -xlinka
        int payloadSize = 0;
        for (int i = 0; i < _dataRecords.Count; i++)
        {
            payloadSize += _dataRecords[i].EndOffset - _dataRecords[i].StartOffset;
        }

        using var output = new MemoryStream(payloadSize + _dataRecords.Count * RecordHeaderAllowance + BatchHeaderAllowance);
        using var writer = new BinaryWriter(output);
        WriteFrame(writer);
        return output.ToArray();
    }

    public override int EncodeInto(MemoryStream output, BinaryWriter writer)
    {
        output.SetLength(0);
        WriteFrame(writer);
        writer.Flush();
        return (int)output.Length;
    }

    private void WriteFrame(BinaryWriter writer)
    {
        writer.Write((byte)MessageType);
        writer.Write7BitEncoded(SenderStateVersion);
        writer.Write7BitEncoded(SenderSyncTick);
        writer.Write(SenderTime);
        writer.Write7BitEncoded(LinkSequence);
        if (this is ConfirmationMessage confirmation)
        {
            writer.Write7BitEncoded(confirmation.ConfirmTime);
        }
        else if (this is FullBatch full)
        {
            writer.Write7BitEncoded((ulong)full.ExpectedRecords);
        }
        else if (this is DeltaBatch delta)
        {
            writer.Write(delta.WriterByte);
            writer.Write(delta.Part);
        }

        writer.Write7BitEncoded((ulong)_dataRecords.Count);

        // Write each record: [RefID][DataLength][Data]
        if (!_stream.TryGetBuffer(out var source))
            source = new ArraySegment<byte>(_stream.ToArray());

        for (int i = 0; i < _dataRecords.Count; i++)
        {
            var record = _dataRecords[i];
            var dataSize = record.EndOffset - record.StartOffset;

            writer.WriteRefID(record.TargetID);
            writer.Write7BitEncoded((ulong)dataSize);
            writer.Write(source.Array!, source.Offset + record.StartOffset, dataSize);
        }
    }

    public static BinaryMessageBatch Decode(byte[] data) => Decode(data, 0, data.Length);

    // decodes data[offset .. offset + length) through the decoding thread's own reader
    internal static BinaryMessageBatch Decode(byte[] data, int offset, int length)
    {
        var reader = SyncMessage.ReaderOver(data, offset, length);
        var input = reader.BaseStream;

        // mask the compression bit anyway, callers pass an unwrapped frame but a stray 0x80 mustnt fuck up the enum -xlinka
        var messageType = (MessageType)(reader.ReadByte() & 0x7F);
        var stateVersion = reader.Read7BitEncoded();
        var syncTick = reader.Read7BitEncoded();
        var senderTime = reader.ReadDouble();
        var linkSequence = reader.Read7BitEncoded();
        var confirmTime = 0UL;
        var expectedRecords = 0UL;
        var writerByte = RefIDConstants.RESERVED_BYTE;
        byte part = DeltaBatch.Whole;
        if (messageType == MessageType.Confirmation)
        {
            confirmTime = reader.Read7BitEncoded();
        }
        else if (messageType == MessageType.Full)
        {
            expectedRecords = reader.Read7BitEncoded();
        }
        else if (messageType == MessageType.Delta)
        {
            writerByte = reader.ReadByte();
            part = reader.ReadByte();
            if (part > DeltaBatch.PartLast)
                throw new InvalidDataException($"Delta part {part} is not a part");
        }
        var recordCount = (int)reader.Read7BitEncoded();
        if (recordCount < 0)
            throw new InvalidDataException($"Record count {recordCount} is not a count");

        BinaryMessageBatch batch = messageType switch
        {
            MessageType.Delta => new DeltaBatch(stateVersion, syncTick) { WriterByte = writerByte, Part = part },
            MessageType.Full => new FullBatch(stateVersion, syncTick) { ExpectedRecords = (int)System.Math.Min(expectedRecords, int.MaxValue) },
            MessageType.Confirmation => new ConfirmationMessage(confirmTime, stateVersion, syncTick),
            _ => throw new InvalidOperationException($"Unknown message type: {messageType}")
        };

        batch.SenderTime = senderTime;
        batch.LinkSequence = linkSequence;

        // sized to the frame and filled straight from it. a full world is tens of thousands of records,
        // a byte[] per record plus a doubling stream is most of what a join allocates before applying anything -xlinka
        int remaining = System.Math.Max(0, length - (int)input.Position);
        batch._stream = new MemoryStream(remaining);
        batch._writer = new BinaryWriter(batch._stream);
        // a record is at least two bytes, cap the reserve at what the frame can actually hold
        batch._dataRecords.Capacity = System.Math.Min(recordCount, remaining / 2);

        for (int i = 0; i < recordCount; i++)
        {
            var targetID = reader.ReadRefID();
            var dataLength = (int)reader.Read7BitEncoded();
            int from = (int)input.Position;
            if (dataLength < 0 || from + dataLength > length)
                throw new EndOfStreamException($"Record {i} of {recordCount} runs past the end of the frame");

            var record = new DataRecord
            {
                TargetID = targetID,
                StartOffset = (int)batch._stream.Position,
                EndOffset = (int)batch._stream.Position + dataLength,
                Validity = MessageValidity.Valid,
                IsProcessed = false
            };

            batch._dataRecords.Add(record);
            batch._stream.Write(data, offset + from, dataLength);
            input.Position = from + dataLength;
        }

        // here on the decode thread, not later under the data model lock
        if (recordCount >= IndexFrom)
            batch._index = batch.BuildIndex();

        batch._reader = new BinaryReader(batch._stream);
        return batch;
    }

    protected virtual void ParseDataRecords(int expectedCount)
    {
    }

    public override void Dispose()
    {
        base.Dispose();
        _writer?.Dispose();
        _reader?.Dispose();
        _stream?.Dispose();
        _dataRecords.Clear();
        _index = null;
    }
}

public struct DataRecord
{
    public RefID TargetID;
    public int StartOffset;
    public int EndOffset;
    public MessageValidity Validity;
    public bool IsProcessed;
    // unresolved targets remain unvalidated and must be checked before decoding - xlinka
    public bool Validated;
    // never on the wire. the record is only an element's current value that changes every few cycles, a peer behind on
    // its link may skip it for a newer one
    public bool Coalescable;
}

public enum MessageType : byte
{
    Delta = 1,
    Full = 2,
    Confirmation = 3,
    Control = 4,
    Stream = 5,
    AsyncStream = 6,
    Ping = 7,
    Disconnect = 8,
    RawFrame = 9,
    // every stream group due for one receiver in a sync cycle, from everyone, in one message
    StreamBundle = 10
}

