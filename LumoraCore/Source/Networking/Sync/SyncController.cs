// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;
using Lumora.Core.Networking.Streams;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Sync;

public class SyncController
{
<<<<<<< HEAD
	private RefIdMap<SyncElement> syncElements;
	private List<SyncElement> dirtySyncElements;
	private readonly object _dirtyLock = new object();

	// sync loop only, always one thread. cleared per use -xlinka
	private readonly List<SyncElement> _dirtyScratch = new List<SyncElement>();
	private readonly MemoryStream _streamScratch = new MemoryStream();
	private readonly BinaryWriter _streamScratchWriter;
	private readonly MemoryStream _entryScratch = new MemoryStream();
	private readonly BinaryWriter _entryWriter;

	public World Owner { get; private set; }

	public SyncController(World owner)
	{
		Owner = owner;
		syncElements = new RefIdMap<SyncElement>();
		dirtySyncElements = new List<SyncElement>();
		_streamScratchWriter = new BinaryWriter(_streamScratch);
		_entryWriter = new BinaryWriter(_entryScratch);
	}

	public void RegisterSyncElement(SyncElement element)
	{
		syncElements.Add(element.ReferenceID, element);

		// guard first, this runs for every sync member ever created and the type probes plus the interpolated string cost
		// real join time with debug off -xlinka
		if (LumoraLogger.EnableDebug && element.Parent is Slot parentSlot && element is SyncField<string> sf)
		{
			var memberName = ((ISyncMember)sf).Name;
			if (memberName == "Name")
			{
				LumoraLogger.Debug($"SyncController.RegisterSyncElement: Slot.Name RefID={element.ReferenceID}, Value='{sf.Value}', ParentSlot={parentSlot.ReferenceID}");
			}
		}
	}

	// for targeted resync, RefIDs off the wire to elements for EncodeFullBatch
	public bool TryGetElement(RefID id, out SyncElement element)
	{
		return syncElements.TryGetValue(id, out element!);
	}

	public void UnregisterSyncElement(SyncElement element)
	{
		syncElements.Remove(element.ReferenceID);
	}

	internal volatile bool DropFieldDeltas;

	public void AddDirtySyncElement(SyncElement element)
	{
		if (Owner.State != World.WorldState.Running && !Owner.IsAuthority)
		{
			throw new Exception("Pending changes are only handled while the sync runs");
		}
		lock (_dirtyLock)
		{
			dirtySyncElements.Add(element);
		}
	}

	public DeltaBatch? CollectDeltaMessages(bool anyReceiver = true)
	{
		var elementsToSend = _dirtyScratch;
		lock (_dirtyLock)
		{
			if (dirtySyncElements.Count == 0)
			{
				return null;
			}

			elementsToSend.Clear();
			elementsToSend.AddRange(dirtySyncElements);
			dirtySyncElements.Clear();
		}

		DeltaBatch deltaBatch = new DeltaBatch(Owner.StateVersion, Owner.SyncTick);
		if (anyReceiver)
			elementsToSend.Sort((SyncElement a, SyncElement b) => a.ReferenceID.CompareTo(b.ReferenceID));
		for (int i = 0; i < elementsToSend.Count; i++)
		{
			var dirtySyncElement = elementsToSend[i];

			if (!anyReceiver && dirtySyncElement.DeltaIsCurrentValue && dirtySyncElement.IsValid && !dirtySyncElement.IsDisposed)
			{
				dirtySyncElement.DropDelta();
				continue;
			}

			if (!dirtySyncElement.IsValid || dirtySyncElement.IsDisposed)
			{
				if (!dirtySyncElement.IsDisposed)
				{
					AddDirtySyncElement(dirtySyncElement);
				}
				continue;
			}

			BinaryWriter writer = deltaBatch.BeginNewDataRecord(dirtySyncElement.ReferenceID);
			try
			{
				dirtySyncElement.EncodeDelta(writer, deltaBatch);
				deltaBatch.FinishDataRecord(dirtySyncElement.ReferenceID);
				if (dirtySyncElement.DeltaIsCurrentValue && dirtySyncElement.StampDelta(Owner.SyncTick))
					deltaBatch.MarkLastRecordCoalescable();
			}
			catch (Exception ex)
			{
				deltaBatch.CancelDataRecord();
				LumoraLogger.Debug($"SyncController.CollectDeltaMessages: skipped {dirtySyncElement.GetType().Name} RefID={dirtySyncElement.ReferenceID} - {ex.Message}");
			}
		}

		elementsToSend.Clear();
		return deltaBatch;
	}

	public FullBatch EncodeFullBatch()
	{
		return EncodeFullBatch(syncElements.Values);
	}

	public FullBatch EncodeFullBatch(IEnumerable<SyncElement> elements)
	{
		FullBatch fullBatch = new FullBatch(Owner.StateVersion, Owner.SyncTick);
		var list = new List<SyncElement>(elements);
		list.Sort((SyncElement a, SyncElement b) => a.ReferenceID.CompareTo(b.ReferenceID));

		bool debugLog = LumoraLogger.EnableDebug;
		if (debugLog)
			LumoraLogger.Debug($"SyncController.EncodeFullBatch: Encoding {list.Count} sync elements");
		int slotFieldCount = 0, componentFieldCount = 0, otherCount = 0;

		foreach (SyncElement element in list)
		{
			// never in a full batch, a joiner cant resolve a Local RefID and the half-written record misaligns the stream
			// so the whole fucking world fails to decode -xlinka
			if (element.IsLocalElement)
				continue;

			if (element.Parent is Slot parentSlot)
			{
				slotFieldCount++;
				if (debugLog && element is SyncField<string> sf)
				{
					var memberName = ((ISyncMember)sf).Name;
					if (memberName == "Name")
					{
						LumoraLogger.Debug($"  Encoding Slot.Name: RefID={element.ReferenceID}, Value='{sf.Value}', ParentSlot={parentSlot.ReferenceID}");
					}
				}
			}
			else if (element.Parent is Component) componentFieldCount++;
			else otherCount++;

			EncodeFullRecord(element, fullBatch);
		}

		if (debugLog)
			LumoraLogger.Debug($"SyncController.EncodeFullBatch: Summary - SlotFields={slotFieldCount}, ComponentFields={componentFieldCount}, Other={otherCount}");

		return fullBatch;
	}

	internal void EncodeFullRecord(SyncElement element, FullBatch fullBatch)
	{
		BinaryWriter writer = fullBatch.BeginNewDataRecord(element.ReferenceID);
		try
		{
			element.EncodeFull(writer, fullBatch, forFullBatch: true);
			fullBatch.FinishDataRecord(element.ReferenceID);
		}
		catch (Exception ex)
		{
			// one element throwing on encode mustnt kill the whole full state for every joiner. drop this record, which
			// rewinds
			// the stream, and carry on -xlinka
			fullBatch.CancelDataRecord();
			LumoraLogger.Error($"SyncController.EncodeFullBatch: skipped {element.GetType().Name} RefID={element.ReferenceID} - encode threw: {ex.Message}");
		}
	}

	// RefID order like a full batch goes out, owners ahead of what each owns. read off the paged map in that order, the
	// sync thread sorting every replicated id held the world lock for the joiner's first slice - xlinka
	internal (ulong[] Keys, SyncElement[] Elements) SnapshotReplicated()
		=> syncElements.InIdOrder(Replicated);

	internal static readonly Predicate<SyncElement> Replicated = static element => !element.IsLocalElement;

	// the same set and order as SnapshotReplicated, walked a slice at a time, see RefIdMap.View. only the page keys are
	// taken now -xlinka
	internal RefIdMap<SyncElement>.Cursor WalkReplicated() => syncElements.OpenView().Start();

	public void EncodeFull(RefID id, BinaryMessageBatch syncMessage)
	{
		BinaryWriter writer = syncMessage.BeginNewDataRecord(id);
		// forFullBatch lets dirty elements encode for corrections, the authority's current state is right even when dirty
		syncElements[id].EncodeFull(writer, syncMessage, forFullBatch: true);
		syncMessage.FinishDataRecord(id);
	}

	public void ValidateDeltaMessages(DeltaBatch batch)
		=> ValidateDeltaMessages(batch, new ValidationPass(), long.MaxValue);

	// validate the entire batch before any record decodes, then run group rules after the last validation slice - xlinka
	internal sealed class ValidationPass
	{
		internal int Next;
		internal List<ValidationGroup.Rule> Rules = new List<ValidationGroup.Rule>();
		internal readonly List<ValidationGroup> Groups = new List<ValidationGroup>();
	}

	// false while records are left to judge
	internal bool ValidateDeltaMessages(DeltaBatch batch, ValidationPass pass, long until)
	{
		// scoped to the pass, a pickups reparent has to see the holder claim in its batch, all judged before decode
		// cleared in a finally cos a stale batch lets the next pass read a disposed stream -xlinka
		Owner.ValidatingBatch = batch;
		try
		{
			if (!ValidateDeltaRecords(batch, pass, until))
				return false;
			ResolveValidationGroups(batch, pass.Groups);
			return true;
		}
		finally
		{
			Owner.ValidatingBatch = null;
		}
	}

	private bool ValidateDeltaRecords(DeltaBatch batch, ValidationPass pass, long until)
	{
		List<ValidationGroup.Rule> list = pass.Rules;
		List<ValidationGroup> list2 = pass.Groups;
		int judged = 0;
		while (pass.Next < batch.DataRecordCount)
		{
			int i = pass.Next++;
			if (until != long.MaxValue && (++judged & 15) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= until)
			{
				pass.Next--;
				pass.Rules = list;
				return false;
			}
			DataRecord dataRecord = batch.GetDataRecord(i);
			if (syncElements.TryGetValue(dataRecord.TargetID, out var value))
			{
				BinaryReader reader = batch.SeekDataRecord(i);
				MessageValidity messageValidity;
				try
				{
					messageValidity = value.Validate(batch, reader, list);
				}
				catch (Exception ex)
				{
					messageValidity = MessageValidity.Conflict;
					list.Clear();
					LumoraLogger.Debug($"SyncController.ValidateDeltaMessages: {value.GetType().Name} RefID={dataRecord.TargetID} validator threw, refusing record - {ex.Message}");
				}
				if (messageValidity != MessageValidity.Valid)
				{
					batch.InvalidateDataRecord(i, messageValidity == MessageValidity.Conflict);
				}
				batch.MarkDataRecordValidated(i);
				if (list.Count > 0)
				{
					ValidationGroup item = new ValidationGroup();
					item.Set(i, value, list, batch, Owner);
					list2.Add(item);
					list = new List<ValidationGroup.Rule>();
				}
			}
			else if (Owner.IsAuthority && !InSendersByte(batch, dataRecord.TargetID))
			{
				// sender only creates in its own byte, a write at an unminted id would pend and land unjudged once minted
				// Invalid not Conflict, theres no element to reply with -xlinka
				batch.InvalidateDataRecord(i, conflict: false);
			}
		}
		pass.Rules = list;
		return true;
	}

	private void ResolveValidationGroups(DeltaBatch batch, List<ValidationGroup> list2)
	{
		Dictionary<RefID, int> dictionary = new Dictionary<RefID, int>();
		foreach (ValidationGroup item2 in list2)
		{
			foreach (ValidationGroup.Rule validationRule in item2.ValidationRules)
			{
				RefID otherMessage = validationRule.OtherMessage;
				if (!dictionary.ContainsKey(otherMessage))
				{
					dictionary.Add(otherMessage, batch.FindDataRecordIndex(otherMessage));
				}
			}
		}
		foreach (ValidationGroup item3 in list2)
		{
			bool flag = batch.GetDataRecord(item3.RequestingRecordIndex).Validity == MessageValidity.Conflict;
			List<int> list3 = new List<int>();
			foreach (ValidationGroup.Rule validationRule2 in item3.ValidationRules)
			{
				int num = dictionary[validationRule2.OtherMessage];
				if (num < 0)
				{
					if (validationRule2.MustExist)
					{
						flag = true;
					}
					continue;
				}
				DataRecord dataRecord2 = batch.GetDataRecord(num);
				list3.Add(num);
				if (dataRecord2.Validity == MessageValidity.Conflict)
				{
					flag = true;
				}
				if (validationRule2.CustomValidation != null)
				{
					BinaryReader arg = batch.SeekDataRecord(num);
					if (!validationRule2.CustomValidation(arg))
					{
						flag = true;
					}
				}
			}
			if (!flag)
			{
				continue;
			}
			batch.InvalidateDataRecord(item3.RequestingRecordIndex, conflict: true);
			item3.RequestingSyncElement.Invalidate();
			foreach (int item4 in list3)
			{
				batch.InvalidateDataRecord(item4, conflict: true);
				DataRecord dataRecord3 = batch.GetDataRecord(item4);
				if (syncElements.TryGetValue(dataRecord3.TargetID, out var value2))
				{
					value2.Invalidate();
				}
			}
		}
	}

	// loading till the creating batch applies so init neither dirties members nor hits the gate
	// has to release then, a member with no record would stay loading and never replicate -xlinka
	private readonly List<SyncElement> _heldLoading = new();
	private readonly object _heldLoadingLock = new();

	internal void HoldLoading(SyncElement element)
	{
		element.IsLoading = true;
		lock (_heldLoadingLock)
			_heldLoading.Add(element);
	}

	// a batch that makes a whole body holds tens of thousands of members, room for them in one go instead of doubling up
	// to it. new members come with about a record each, so the batch's record count sizes it -xlinka
	internal void ReserveHeldLoading(int more)
	{
		lock (_heldLoadingLock)
		{
			int wanted = _heldLoading.Count + more;
			if (wanted > _heldLoading.Capacity)
				_heldLoading.Capacity = wanted;
		}
	}

	internal void ReleaseHeldLoading(Func<RefID, bool> isPending)
	{
		lock (_heldLoadingLock)
		{
			int kept = 0;
			for (int i = 0; i < _heldLoading.Count; i++)
			{
				var element = _heldLoading[i];
				if (element.IsDisposed || !element.IsLoading)
					continue;
				if (isPending(element.ReferenceID))
				{
					_heldLoading[kept++] = element;
					continue;
				}
				element.IsLoading = false;
			}
			_heldLoading.RemoveRange(kept, _heldLoading.Count - kept);
		}
	}

	// sender may only mint in its own byte, below that byte's script fence
	private bool InSendersByte(BinaryMessageBatch batch, in RefID id)
		=> batch.SenderUser != null && id.GetUserByte() == batch.SenderUser.AllocationID.Value
			&& Owner.ReferenceController?.BelowScriptFence(id) != false;

	// target created by the same batch, judged before decode. a failed rule refuses this record alone cos
	// what it points at might already be applied -xlinka
	// rules is a scratch list to reuse when judging many records in a row
	public MessageValidity ValidateLateRecord(DeltaBatch batch, int index, List<ValidationGroup.Rule>? rules = null)
	{
		var record = batch.GetDataRecord(index);
		if (!syncElements.TryGetValue(record.TargetID, out var element))
			return MessageValidity.Invalid;

		rules ??= new List<ValidationGroup.Rule>();
		rules.Clear();
		Owner.ValidatingBatch = batch;
		try
		{
			var validity = element.Validate(batch, batch.SeekDataRecord(index), rules);
			if (validity != MessageValidity.Valid)
				return validity;

			foreach (var rule in rules)
			{
				int other = batch.FindDataRecordIndex(rule.OtherMessage);
				if (other < 0)
				{
					if (rule.MustExist)
						return MessageValidity.Conflict;
					continue;
				}
				if (batch.GetDataRecord(other).Validity == MessageValidity.Conflict)
					return MessageValidity.Conflict;
				if (rule.CustomValidation != null && !rule.CustomValidation(batch.SeekDataRecord(other)))
					return MessageValidity.Conflict;
			}
			return MessageValidity.Valid;
		}
		catch (Exception ex)
		{
			LumoraLogger.Debug($"SyncController.ValidateLateRecord: {element.GetType().Name} RefID={record.TargetID} validator threw, refusing record - {ex.Message}");
			return MessageValidity.Conflict;
		}
		finally
		{
			Owner.ValidatingBatch = null;
		}
	}

	public void ApplyConfirmations(IEnumerable<RefID> ids, ulong confirmTime)
	{
		foreach (RefID id in ids)
		{
			if (syncElements.TryGetValue(id, out var value))
			{
				value.Confirm(confirmTime);
			}
		}
	}

	public bool DecodeDeltaMessage(int recordIndex, DeltaBatch batch)
	{
		return DecodeBinaryMessage(recordIndex, batch, isFull: false);
	}

	public bool DecodeFullMessage(int recordIndex, FullBatch batch)
	{
		return DecodeBinaryMessage(recordIndex, batch, isFull: true);
	}

	public bool DecodeCorrection(int recordIndex, ConfirmationMessage batch)
	{
		return DecodeBinaryMessage(recordIndex, batch, isFull: true);
	}

	private bool DecodeBinaryMessage(int recordIndex, BinaryMessageBatch message, bool isFull)
	{
		DataRecord dataRecord = message.GetDataRecord(recordIndex);
		if (syncElements.TryGetValue(dataRecord.TargetID, out var value))
		{
			BinaryReader reader = message.SeekDataRecord(recordIndex);
			if (!isFull)
			{
				value.DecodeDelta(reader, message);
			}
			else
			{
				value.DecodeFull(reader, message);

				if (LumoraLogger.EnableDebug && value.Parent is Slot parentSlot && value is SyncField<string> sf)
				{
					var memberName = ((ISyncMember)sf).Name;
					if (memberName == "Name")
					{
						LumoraLogger.Debug($"SyncController.DecodeFullMessage: Decoded Slot.Name RefID={value.ReferenceID}, Value='{sf.Value}', ParentSlot={parentSlot.ReferenceID}");
					}
				}
			}
			return true;
		}

		if (LumoraLogger.EnableDebug)
			LumoraLogger.Debug($"SyncController.DecodeBinaryMessage: Element not found for RefID={dataRecord.TargetID}");
		return false;
	}

	// STREAM TICKS
	// poses at the worlds network rate, not once a sync cycle. a busy session runs a cycle every frame so a 144 Hz
	// guest would send its body 144 times a bloody second to the host and the host on to everyone. audio goes as soon as
	// its ready -xlinka
	private ulong _streamTick;
	private long _nextStreamTick;

	private bool StreamTickDue()
	{
		int rate = Owner.Session?.Sync?.SyncRate ?? WorldSettings.DefaultTickRate;
		long step = System.Diagnostics.Stopwatch.Frequency / System.Math.Max(1, rate);
		long now = System.Diagnostics.Stopwatch.GetTimestamp();
		// an eighth early still counts, frames land either side of the step
		if (now < _nextStreamTick - step / 8)
			return false;
		// the schedule keeps its place, cycles that come unevenly like 10 ms, 21 ms still send every one while they average
		// under the rate. only a real stall restarts it or the catch-up would go out as a burst
		_nextStreamTick = now - _nextStreamTick > 4 * step ? now + step : _nextStreamTick + step;
		_streamTick++;
		return true;
	}

	// called from the SessionSyncManager sync loop
	public void GatherStreams(List<StreamMessage> messages)
	{
		if (Owner == null)
			return;

		var localUser = Owner.LocalUser;
		if (localUser == null || !localUser.IsLocal)
			return;

		var syncTick = Owner.SyncTick;
		bool tick = StreamTickDue();

		foreach (var stream in localUser.Streams)
		{
			if (stream.Active && !localUser.StreamGroupManager.ContainsStream(stream))
			{
				localUser.StreamGroupManager.AssignToGroup(stream, null);
			}
		}

		foreach (var group in localUser.StreamGroupManager.Groups)
		{
			bool hasData = false;
			var dataStream = _streamScratch;
			var writer = _streamScratchWriter;
			dataStream.SetLength(0);
			dataStream.Position = 0;
			ulong previous = (ulong)localUser.ReferenceID;

			foreach (var stream in group.Streams)
			{
				if (!stream.Active)
					continue;

				// a periodic stream counts stream ticks, one forced between them waits for the next
				bool shouldSend = stream.IsImplicit
					? tick && (stream.IsImplicitUpdatePoint(_streamTick) || stream.IsExplicitUpdatePoint(_streamTick))
					: stream.IsExplicitUpdatePoint(syncTick);

				// HasValidData is for RECEIVING only, local streams send regardless
				if (shouldSend)
				{
					// each entry carries its length so a reader steps over one it cant place and reads on
					var entry = _entryScratch;
					entry.SetLength(0);
					stream.Encode(_entryWriter);
					_entryWriter.Flush();
					StreamEntryCodec.WriteId(writer, ref previous, (ulong)stream.ReferenceID);
					writer.Write7BitEncodedInt((int)entry.Length);
					writer.Write(entry.GetBuffer(), 0, (int)entry.Length);
					hasData = true;
				}
			}

			if (hasData)
			{
				var message = new StreamMessage(Owner.StateVersion, syncTick)
				{
					UserID = (ulong)localUser.ReferenceID,
					StreamStateVersion = localUser.StreamConfigurationVersion,
					StreamTime = Owner.TotalTime,
					StreamGroup = group.GroupIndex
				};

				writer.Flush();
				int length = (int)dataStream.Length;
				var msgData = message.GetData();
				if (dataStream.TryGetBuffer(out var buffer))
					msgData.Write(buffer.Array!, buffer.Offset, length);
				else
					msgData.Write(dataStream.ToArray(), 0, length);

				messages.Add(message);
			}
		}

		_streamScratch.SetLength(0);
	}

	public void ApplyStreams(StreamMessage message)
	{
		if (message == null || message.IsOutdated)
			return;

		var userElement = Owner?.ReferenceController?.GetObjectOrNull(new RefID(message.UserID));
		if (userElement is not User user)
		{
			LumoraLogger.Warn($"ApplyStreams: User not found for ID {message.UserID}");
			return;
		}

		if (user.IsLocal)
			return;

		if (message.StreamStateVersion < user.StreamConfigurationVersion)
		{
			return;
		}

		var data = message.GetData();
		using var reader = new BinaryReader(data);
		ulong previous = message.UserID;

		while (data.Position < data.Length)
		{
			try
			{
				if (!StreamEntryCodec.Next(reader, ref previous, out ulong id, out int length))
				{
					LumoraLogger.Warn($"ApplyStreams: malformed entry from {user.UserName?.Value}; dropping rest of message.");
					break;
				}
				long next = data.Position + length;
				var streamRefID = new RefID(id);

				var streamElement = Owner?.ReferenceController?.GetObjectOrNull(streamRefID);
				if (streamElement is IStream stream && stream.Active)
				{
					// sender check upstream only covers the claimed UserID, a peer could embed another users stream RefIDs
					if (stream.Owner != user)
					{
						LumoraLogger.Warn($"ApplyStreams: stream {streamRefID} is owned by {stream.Owner?.UserName?.Value} but message claims user {user.UserName?.Value} ({message.UserID}); dropping rest of message.");
						break;
					}

					message.EntryLength = length;
					stream.Decode(reader, message);
				}
				else
				{
					// sender's stream config is ahead of ours, the delta that adds or activates this stream is still in flight and
					// the next sample replaces this one anyway -xlinka
					if (message.StreamStateVersion > user.StreamConfigurationVersion)
						LumoraLogger.Debug($"ApplyStreams: Stream {streamRefID} not here yet");
					else
						LumoraLogger.Warn($"ApplyStreams: Stream {streamRefID} not found or inactive");
				}
				// next entry starts where this one's length puts it, whatever its reader took
				data.Position = next;
			}
			catch (EndOfStreamException)
			{
				break; // End of data
			}
			catch (Exception ex)
			{
				LumoraLogger.Error($"ApplyStreams: Error decoding stream data: {ex.Message}");
				break;
			}
		}
	}

	// reject known foreign streams and malformed data without throwing
	// receivers recheck unknown stream ownership after resolution - xlinka
	public bool EntriesOwnedBy(StreamMessage message, User user)
	{
		var data = message.GetData();
		if (!data.TryGetBuffer(out var buffer))
			return false;
		var bytes = buffer.AsSpan(0, (int)data.Length);
		ulong previous = message.UserID;
		int position = 0;
		while (position < bytes.Length)
		{
			if (!StreamEntryCodec.Next(bytes, ref position, ref previous, out ulong id, out int length))
				return false;
			if (Owner?.ReferenceController?.GetObjectOrNull(new RefID(id)) is IStream stream && stream.Owner != user)
				return false;
			position += length;
		}
		return true;
	}

	public void Dispose()
	{
		syncElements.Clear();
		lock (_dirtyLock)
		{
			dirtySyncElements.Clear();
		}
		_dirtyScratch.Clear();
		// left undisposed on purpose, the sync thread can still be mid-GatherStreams at teardown and an
		// ObjectDisposedException there is worse than GC eating a MemoryStream
		_streamScratch.SetLength(0);
	}
=======
    private RefIdMap<SyncElement> syncElements;
    private List<SyncElement> dirtySyncElements;
    private readonly object _dirtyLock = new object();

    // sync loop only, always one thread. cleared per use -xlinka
    private readonly List<SyncElement> _dirtyScratch = new List<SyncElement>();
    private readonly MemoryStream _streamScratch = new MemoryStream();
    private readonly BinaryWriter _streamScratchWriter;
    private readonly MemoryStream _entryScratch = new MemoryStream();
    private readonly BinaryWriter _entryWriter;

    public World Owner { get; private set; }

    public SyncController(World owner)
    {
        Owner = owner;
        syncElements = new RefIdMap<SyncElement>();
        dirtySyncElements = new List<SyncElement>();
        _streamScratchWriter = new BinaryWriter(_streamScratch);
        _entryWriter = new BinaryWriter(_entryScratch);
    }

    public void RegisterSyncElement(SyncElement element)
    {
        syncElements.Add(element.ReferenceID, element);

        // guard first, this runs for every sync member ever created and the type probes plus the interpolated string cost
        // real join time with debug off -xlinka
        if (LumoraLogger.EnableDebug && element.Parent is Slot parentSlot && element is SyncField<string> sf)
        {
            var memberName = ((ISyncMember)sf).Name;
            if (memberName == "Name")
            {
                LumoraLogger.Debug($"SyncController.RegisterSyncElement: Slot.Name RefID={element.ReferenceID}, Value='{sf.Value}', ParentSlot={parentSlot.ReferenceID}");
            }
        }
    }

    // for targeted resync, RefIDs off the wire to elements for EncodeFullBatch
    public bool TryGetElement(RefID id, out SyncElement element)
    {
        return syncElements.TryGetValue(id, out element!);
    }

    public void UnregisterSyncElement(SyncElement element)
    {
        syncElements.Remove(element.ReferenceID);
    }

    internal volatile bool DropFieldDeltas;

    public void AddDirtySyncElement(SyncElement element)
    {
        if (Owner.State != World.WorldState.Running && !Owner.IsAuthority)
        {
            throw new Exception("Pending changes are only handled while the sync runs");
        }
        lock (_dirtyLock)
        {
            dirtySyncElements.Add(element);
        }
    }

    public DeltaBatch? CollectDeltaMessages(bool anyReceiver = true)
    {
        var elementsToSend = _dirtyScratch;
        lock (_dirtyLock)
        {
            if (dirtySyncElements.Count == 0)
            {
                return null;
            }

            elementsToSend.Clear();
            elementsToSend.AddRange(dirtySyncElements);
            dirtySyncElements.Clear();
        }

        DeltaBatch deltaBatch = new DeltaBatch(Owner.StateVersion, Owner.SyncTick);
        if (anyReceiver)
            elementsToSend.Sort((SyncElement a, SyncElement b) => a.ReferenceID.CompareTo(b.ReferenceID));
        for (int i = 0; i < elementsToSend.Count; i++)
        {
            var dirtySyncElement = elementsToSend[i];

            if (!anyReceiver && dirtySyncElement.DeltaIsCurrentValue && dirtySyncElement.IsValid && !dirtySyncElement.IsDisposed)
            {
                dirtySyncElement.DropDelta();
                continue;
            }

            if (!dirtySyncElement.IsValid || dirtySyncElement.IsDisposed)
            {
                if (!dirtySyncElement.IsDisposed)
                {
                    AddDirtySyncElement(dirtySyncElement);
                }
                continue;
            }

            BinaryWriter writer = deltaBatch.BeginNewDataRecord(dirtySyncElement.ReferenceID);
            try
            {
                dirtySyncElement.EncodeDelta(writer, deltaBatch);
                deltaBatch.FinishDataRecord(dirtySyncElement.ReferenceID);
                if (dirtySyncElement.DeltaIsCurrentValue && dirtySyncElement.StampDelta(Owner.SyncTick))
                    deltaBatch.MarkLastRecordCoalescable();
            }
            catch (Exception ex)
            {
                deltaBatch.CancelDataRecord();
                LumoraLogger.Debug($"SyncController.CollectDeltaMessages: skipped {dirtySyncElement.GetType().Name} RefID={dirtySyncElement.ReferenceID} - {ex.Message}");
            }
        }

        elementsToSend.Clear();
        return deltaBatch;
    }

    public FullBatch EncodeFullBatch()
    {
        return EncodeFullBatch(syncElements.Values);
    }

    public FullBatch EncodeFullBatch(IEnumerable<SyncElement> elements)
    {
        FullBatch fullBatch = new FullBatch(Owner.StateVersion, Owner.SyncTick);
        var list = new List<SyncElement>(elements);
        list.Sort((SyncElement a, SyncElement b) => a.ReferenceID.CompareTo(b.ReferenceID));

        bool debugLog = LumoraLogger.EnableDebug;
        if (debugLog)
            LumoraLogger.Debug($"SyncController.EncodeFullBatch: Encoding {list.Count} sync elements");
        int slotFieldCount = 0, componentFieldCount = 0, otherCount = 0;

        foreach (SyncElement element in list)
        {
            // never in a full batch, a joiner cant resolve a Local RefID and the half-written record misaligns the stream
            // so the whole fucking world fails to decode -xlinka
            if (element.IsLocalElement)
                continue;

            if (element.Parent is Slot parentSlot)
            {
                slotFieldCount++;
                if (debugLog && element is SyncField<string> sf)
                {
                    var memberName = ((ISyncMember)sf).Name;
                    if (memberName == "Name")
                    {
                        LumoraLogger.Debug($"  Encoding Slot.Name: RefID={element.ReferenceID}, Value='{sf.Value}', ParentSlot={parentSlot.ReferenceID}");
                    }
                }
            }
            else if (element.Parent is Component) componentFieldCount++;
            else otherCount++;

            EncodeFullRecord(element, fullBatch);
        }

        if (debugLog)
            LumoraLogger.Debug($"SyncController.EncodeFullBatch: Summary - SlotFields={slotFieldCount}, ComponentFields={componentFieldCount}, Other={otherCount}");

        return fullBatch;
    }

    internal void EncodeFullRecord(SyncElement element, FullBatch fullBatch)
    {
        BinaryWriter writer = fullBatch.BeginNewDataRecord(element.ReferenceID);
        try
        {
            element.EncodeFull(writer, fullBatch, forFullBatch: true);
            fullBatch.FinishDataRecord(element.ReferenceID);
        }
        catch (Exception ex)
        {
            // one element throwing on encode mustnt kill the whole full state for every joiner. drop this record, which
            // rewinds
            // the stream, and carry on -xlinka
            fullBatch.CancelDataRecord();
            LumoraLogger.Error($"SyncController.EncodeFullBatch: skipped {element.GetType().Name} RefID={element.ReferenceID} - encode threw: {ex.Message}");
        }
    }

    // RefID order like a full batch goes out, owners ahead of what each owns. read off the paged map in that order, the
    // sync thread sorting every replicated id held the world lock for the joiner's first slice - xlinka
    internal (ulong[] Keys, SyncElement[] Elements) SnapshotReplicated()
        => syncElements.InIdOrder(static element => !element.IsLocalElement);

    public void EncodeFull(RefID id, BinaryMessageBatch syncMessage)
    {
        BinaryWriter writer = syncMessage.BeginNewDataRecord(id);
        // forFullBatch lets dirty elements encode for corrections, the authority's current state is right even when dirty
        syncElements[id].EncodeFull(writer, syncMessage, forFullBatch: true);
        syncMessage.FinishDataRecord(id);
    }

    public void ValidateDeltaMessages(DeltaBatch batch)
        => ValidateDeltaMessages(batch, new ValidationPass(), long.MaxValue);

    // validate the entire batch before any record decodes, then run group rules after the last validation slice - xlinka
    internal sealed class ValidationPass
    {
        internal int Next;
        internal List<ValidationGroup.Rule> Rules = new List<ValidationGroup.Rule>();
        internal readonly List<ValidationGroup> Groups = new List<ValidationGroup>();
    }

    // false while records are left to judge
    internal bool ValidateDeltaMessages(DeltaBatch batch, ValidationPass pass, long until)
    {
        // scoped to the pass, a pickups reparent has to see the holder claim in its batch, all judged before decode
        // cleared in a finally cos a stale batch lets the next pass read a disposed stream -xlinka
        Owner.ValidatingBatch = batch;
        try
        {
            if (!ValidateDeltaRecords(batch, pass, until))
                return false;
            ResolveValidationGroups(batch, pass.Groups);
            return true;
        }
        finally
        {
            Owner.ValidatingBatch = null;
        }
    }

    private bool ValidateDeltaRecords(DeltaBatch batch, ValidationPass pass, long until)
    {
        List<ValidationGroup.Rule> list = pass.Rules;
        List<ValidationGroup> list2 = pass.Groups;
        int judged = 0;
        while (pass.Next < batch.DataRecordCount)
        {
            int i = pass.Next++;
            if (until != long.MaxValue && (++judged & 15) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= until)
            {
                pass.Next--;
                pass.Rules = list;
                return false;
            }
            DataRecord dataRecord = batch.GetDataRecord(i);
            if (syncElements.TryGetValue(dataRecord.TargetID, out var value))
            {
                BinaryReader reader = batch.SeekDataRecord(i);
                MessageValidity messageValidity;
                try
                {
                    messageValidity = value.Validate(batch, reader, list);
                }
                catch (Exception ex)
                {
                    messageValidity = MessageValidity.Conflict;
                    list.Clear();
                    LumoraLogger.Debug($"SyncController.ValidateDeltaMessages: {value.GetType().Name} RefID={dataRecord.TargetID} validator threw, refusing record - {ex.Message}");
                }
                if (messageValidity != MessageValidity.Valid)
                {
                    batch.InvalidateDataRecord(i, messageValidity == MessageValidity.Conflict);
                }
                batch.MarkDataRecordValidated(i);
                if (list.Count > 0)
                {
                    ValidationGroup item = new ValidationGroup();
                    item.Set(i, value, list, batch, Owner);
                    list2.Add(item);
                    list = new List<ValidationGroup.Rule>();
                }
            }
            else if (Owner.IsAuthority && !InSendersByte(batch, dataRecord.TargetID))
            {
                // sender only creates in its own byte, a write at an unminted id would pend and land unjudged once minted
                // Invalid not Conflict, theres no element to reply with -xlinka
                batch.InvalidateDataRecord(i, conflict: false);
            }
        }
        pass.Rules = list;
        return true;
    }

    private void ResolveValidationGroups(DeltaBatch batch, List<ValidationGroup> list2)
    {
        Dictionary<RefID, int> dictionary = new Dictionary<RefID, int>();
        foreach (ValidationGroup item2 in list2)
        {
            foreach (ValidationGroup.Rule validationRule in item2.ValidationRules)
            {
                RefID otherMessage = validationRule.OtherMessage;
                if (!dictionary.ContainsKey(otherMessage))
                {
                    dictionary.Add(otherMessage, batch.FindDataRecordIndex(otherMessage));
                }
            }
        }
        foreach (ValidationGroup item3 in list2)
        {
            bool flag = batch.GetDataRecord(item3.RequestingRecordIndex).Validity == MessageValidity.Conflict;
            List<int> list3 = new List<int>();
            foreach (ValidationGroup.Rule validationRule2 in item3.ValidationRules)
            {
                int num = dictionary[validationRule2.OtherMessage];
                if (num < 0)
                {
                    if (validationRule2.MustExist)
                    {
                        flag = true;
                    }
                    continue;
                }
                DataRecord dataRecord2 = batch.GetDataRecord(num);
                list3.Add(num);
                if (dataRecord2.Validity == MessageValidity.Conflict)
                {
                    flag = true;
                }
                if (validationRule2.CustomValidation != null)
                {
                    BinaryReader arg = batch.SeekDataRecord(num);
                    if (!validationRule2.CustomValidation(arg))
                    {
                        flag = true;
                    }
                }
            }
            if (!flag)
            {
                continue;
            }
            batch.InvalidateDataRecord(item3.RequestingRecordIndex, conflict: true);
            item3.RequestingSyncElement.Invalidate();
            foreach (int item4 in list3)
            {
                batch.InvalidateDataRecord(item4, conflict: true);
                DataRecord dataRecord3 = batch.GetDataRecord(item4);
                if (syncElements.TryGetValue(dataRecord3.TargetID, out var value2))
                {
                    value2.Invalidate();
                }
            }
        }
    }

    // loading till the creating batch applies so init neither dirties members nor hits the gate
    // has to release then, a member with no record would stay loading and never replicate -xlinka
    private readonly List<SyncElement> _heldLoading = new();
    private readonly object _heldLoadingLock = new();

    internal void HoldLoading(SyncElement element)
    {
        element.IsLoading = true;
        lock (_heldLoadingLock)
            _heldLoading.Add(element);
    }

    internal void ReleaseHeldLoading(Func<RefID, bool> isPending)
    {
        lock (_heldLoadingLock)
        {
            int kept = 0;
            for (int i = 0; i < _heldLoading.Count; i++)
            {
                var element = _heldLoading[i];
                if (element.IsDisposed || !element.IsLoading)
                    continue;
                if (isPending(element.ReferenceID))
                {
                    _heldLoading[kept++] = element;
                    continue;
                }
                element.IsLoading = false;
            }
            _heldLoading.RemoveRange(kept, _heldLoading.Count - kept);
        }
    }

    // sender may only mint in its own byte, below that byte's script fence
    private bool InSendersByte(BinaryMessageBatch batch, in RefID id)
        => batch.SenderUser != null && id.GetUserByte() == batch.SenderUser.AllocationID.Value
            && Owner.ReferenceController?.BelowScriptFence(id) != false;

    // target created by the same batch, judged before decode. a failed rule refuses this record alone cos
    // what it points at might already be applied -xlinka
    // rules is a scratch list to reuse when judging many records in a row
    public MessageValidity ValidateLateRecord(DeltaBatch batch, int index, List<ValidationGroup.Rule>? rules = null)
    {
        var record = batch.GetDataRecord(index);
        if (!syncElements.TryGetValue(record.TargetID, out var element))
            return MessageValidity.Invalid;

        rules ??= new List<ValidationGroup.Rule>();
        rules.Clear();
        Owner.ValidatingBatch = batch;
        try
        {
            var validity = element.Validate(batch, batch.SeekDataRecord(index), rules);
            if (validity != MessageValidity.Valid)
                return validity;

            foreach (var rule in rules)
            {
                int other = batch.FindDataRecordIndex(rule.OtherMessage);
                if (other < 0)
                {
                    if (rule.MustExist)
                        return MessageValidity.Conflict;
                    continue;
                }
                if (batch.GetDataRecord(other).Validity == MessageValidity.Conflict)
                    return MessageValidity.Conflict;
                if (rule.CustomValidation != null && !rule.CustomValidation(batch.SeekDataRecord(other)))
                    return MessageValidity.Conflict;
            }
            return MessageValidity.Valid;
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"SyncController.ValidateLateRecord: {element.GetType().Name} RefID={record.TargetID} validator threw, refusing record - {ex.Message}");
            return MessageValidity.Conflict;
        }
        finally
        {
            Owner.ValidatingBatch = null;
        }
    }

    public void ApplyConfirmations(IEnumerable<RefID> ids, ulong confirmTime)
    {
        foreach (RefID id in ids)
        {
            if (syncElements.TryGetValue(id, out var value))
            {
                value.Confirm(confirmTime);
            }
        }
    }

    public bool DecodeDeltaMessage(int recordIndex, DeltaBatch batch)
    {
        return DecodeBinaryMessage(recordIndex, batch, isFull: false);
    }

    public bool DecodeFullMessage(int recordIndex, FullBatch batch)
    {
        return DecodeBinaryMessage(recordIndex, batch, isFull: true);
    }

    public bool DecodeCorrection(int recordIndex, ConfirmationMessage batch)
    {
        return DecodeBinaryMessage(recordIndex, batch, isFull: true);
    }

    private bool DecodeBinaryMessage(int recordIndex, BinaryMessageBatch message, bool isFull)
    {
        DataRecord dataRecord = message.GetDataRecord(recordIndex);
        if (syncElements.TryGetValue(dataRecord.TargetID, out var value))
        {
            BinaryReader reader = message.SeekDataRecord(recordIndex);
            if (!isFull)
            {
                value.DecodeDelta(reader, message);
            }
            else
            {
                value.DecodeFull(reader, message);

                if (LumoraLogger.EnableDebug && value.Parent is Slot parentSlot && value is SyncField<string> sf)
                {
                    var memberName = ((ISyncMember)sf).Name;
                    if (memberName == "Name")
                    {
                        LumoraLogger.Debug($"SyncController.DecodeFullMessage: Decoded Slot.Name RefID={value.ReferenceID}, Value='{sf.Value}', ParentSlot={parentSlot.ReferenceID}");
                    }
                }
            }
            return true;
        }

        if (LumoraLogger.EnableDebug)
            LumoraLogger.Debug($"SyncController.DecodeBinaryMessage: Element not found for RefID={dataRecord.TargetID}");
        return false;
    }

    // STREAM TICKS
    // poses at the worlds network rate, not once a sync cycle. a busy session runs a cycle every frame so a 144 Hz
    // guest would send its body 144 times a bloody second to the host and the host on to everyone. audio goes as soon as
    // its ready -xlinka
    private ulong _streamTick;
    private long _nextStreamTick;

    private bool StreamTickDue()
    {
        int rate = Owner.Session?.Sync?.SyncRate ?? WorldSettings.DefaultTickRate;
        long step = System.Diagnostics.Stopwatch.Frequency / System.Math.Max(1, rate);
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        // an eighth early still counts, frames land either side of the step
        if (now < _nextStreamTick - step / 8)
            return false;
        // the schedule keeps its place, cycles that come unevenly like 10 ms, 21 ms still send every one while they average
        // under the rate. only a real stall restarts it or the catch-up would go out as a burst
        _nextStreamTick = now - _nextStreamTick > 4 * step ? now + step : _nextStreamTick + step;
        _streamTick++;
        return true;
    }

    // called from the SessionSyncManager sync loop
    public void GatherStreams(List<StreamMessage> messages)
    {
        if (Owner == null)
            return;

        var localUser = Owner.LocalUser;
        if (localUser == null || !localUser.IsLocal)
            return;

        var syncTick = Owner.SyncTick;
        bool tick = StreamTickDue();

        foreach (var stream in localUser.Streams)
        {
            if (stream.Active && !localUser.StreamGroupManager.ContainsStream(stream))
            {
                localUser.StreamGroupManager.AssignToGroup(stream, null);
            }
        }

        foreach (var group in localUser.StreamGroupManager.Groups)
        {
            bool hasData = false;
            var dataStream = _streamScratch;
            var writer = _streamScratchWriter;
            dataStream.SetLength(0);
            dataStream.Position = 0;
            ulong previous = (ulong)localUser.ReferenceID;

            foreach (var stream in group.Streams)
            {
                if (!stream.Active)
                    continue;

                // a periodic stream counts stream ticks, one forced between them waits for the next
                bool shouldSend = stream.IsImplicit
                    ? tick && (stream.IsImplicitUpdatePoint(_streamTick) || stream.IsExplicitUpdatePoint(_streamTick))
                    : stream.IsExplicitUpdatePoint(syncTick);

                // HasValidData is for RECEIVING only, local streams send regardless
                if (shouldSend)
                {
                    // each entry carries its length so a reader steps over one it cant place and reads on
                    var entry = _entryScratch;
                    entry.SetLength(0);
                    stream.Encode(_entryWriter);
                    _entryWriter.Flush();
                    StreamEntryCodec.WriteId(writer, ref previous, (ulong)stream.ReferenceID);
                    writer.Write7BitEncodedInt((int)entry.Length);
                    writer.Write(entry.GetBuffer(), 0, (int)entry.Length);
                    hasData = true;
                }
            }

            if (hasData)
            {
                var message = new StreamMessage(Owner.StateVersion, syncTick)
                {
                    UserID = (ulong)localUser.ReferenceID,
                    StreamStateVersion = localUser.StreamConfigurationVersion,
                    StreamTime = Owner.TotalTime,
                    StreamGroup = group.GroupIndex
                };

                writer.Flush();
                int length = (int)dataStream.Length;
                var msgData = message.GetData();
                if (dataStream.TryGetBuffer(out var buffer))
                    msgData.Write(buffer.Array!, buffer.Offset, length);
                else
                    msgData.Write(dataStream.ToArray(), 0, length);

                messages.Add(message);
            }
        }

        _streamScratch.SetLength(0);
    }

    public void ApplyStreams(StreamMessage message)
    {
        if (message == null || message.IsOutdated)
            return;

        var userElement = Owner?.ReferenceController?.GetObjectOrNull(new RefID(message.UserID));
        if (userElement is not User user)
        {
            LumoraLogger.Warn($"ApplyStreams: User not found for ID {message.UserID}");
            return;
        }

        if (user.IsLocal)
            return;

        if (message.StreamStateVersion < user.StreamConfigurationVersion)
        {
            return;
        }

        var data = message.GetData();
        using var reader = new BinaryReader(data);
        ulong previous = message.UserID;

        while (data.Position < data.Length)
        {
            try
            {
                if (!StreamEntryCodec.Next(reader, ref previous, out ulong id, out int length))
                {
                    LumoraLogger.Warn($"ApplyStreams: malformed entry from {user.UserName?.Value}; dropping rest of message.");
                    break;
                }
                long next = data.Position + length;
                var streamRefID = new RefID(id);

                var streamElement = Owner?.ReferenceController?.GetObjectOrNull(streamRefID);
                if (streamElement is IStream stream && stream.Active)
                {
                    // sender check upstream only covers the claimed UserID, a peer could embed another users stream RefIDs
                    if (stream.Owner != user)
                    {
                        LumoraLogger.Warn($"ApplyStreams: stream {streamRefID} is owned by {stream.Owner?.UserName?.Value} but message claims user {user.UserName?.Value} ({message.UserID}); dropping rest of message.");
                        break;
                    }

                    message.EntryLength = length;
                    stream.Decode(reader, message);
                }
                else
                {
                    // sender's stream config is ahead of ours, the delta that adds or activates this stream is still in flight and
                    // the next sample replaces this one anyway -xlinka
                    if (message.StreamStateVersion > user.StreamConfigurationVersion)
                        LumoraLogger.Debug($"ApplyStreams: Stream {streamRefID} not here yet");
                    else
                        LumoraLogger.Warn($"ApplyStreams: Stream {streamRefID} not found or inactive");
                }
                // next entry starts where this one's length puts it, whatever its reader took
                data.Position = next;
            }
            catch (EndOfStreamException)
            {
                break; // End of data
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"ApplyStreams: Error decoding stream data: {ex.Message}");
                break;
            }
        }
    }

    // reject known foreign streams and malformed data without throwing
    // receivers recheck unknown stream ownership after resolution - xlinka
    public bool EntriesOwnedBy(StreamMessage message, User user)
    {
        var data = message.GetData();
        if (!data.TryGetBuffer(out var buffer))
            return false;
        var bytes = buffer.AsSpan(0, (int)data.Length);
        ulong previous = message.UserID;
        int position = 0;
        while (position < bytes.Length)
        {
            if (!StreamEntryCodec.Next(bytes, ref position, ref previous, out ulong id, out int length))
                return false;
            if (Owner?.ReferenceController?.GetObjectOrNull(new RefID(id)) is IStream stream && stream.Owner != user)
                return false;
            position += length;
        }
        return true;
    }

    public void Dispose()
    {
        syncElements.Clear();
        lock (_dirtyLock)
        {
            dirtySyncElements.Clear();
        }
        _dirtyScratch.Clear();
        // left undisposed on purpose, the sync thread can still be mid-GatherStreams at teardown and an
        // ObjectDisposedException there is worse than GC eating a MemoryStream
        _streamScratch.SetLength(0);
    }
>>>>>>> 9e938f44 (Accessibility Menu)
}

