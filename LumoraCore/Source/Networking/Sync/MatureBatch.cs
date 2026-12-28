// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Sync;

// HOST. new slots carrying an Item Info marked 18+ are refused in a session that isn't, before any of it is made. a
// normal game cuts those parts before sending, only a modified one gets here
// the Item Info doesn't exist yet when the batch is judged, so Mature is read where every receiver will mint it, a
// fixed id count past the component's own. making it first to look would be the exact thing this stops
// fails OPEN, anything unreadable counts as not 18+ -xlinka
internal static class MatureBatch
{
    private static long _offset = -1;
    private static bool _offsetWrong;

    // ids from an Item Info's own to its Mature field. only holds while every member before Mature is a plain field, one
    // id each, else 0 and the check stays off. Confirm turns it off if a live one disagrees
    internal static long MatureOffset
    {
        get
        {
            if (_offsetWrong)
                return 0;
            if (_offset < 0)
                _offset = Count();
            return _offset;
        }
    }

    private static long Count()
    {
        try
        {
            var fields = WorkerInitializer.GetInitInfo(typeof(ItemInfo)).SyncMemberFields;
            for (int i = 0; i < fields.Length; i++)
            {
                if (!IsPlainField(fields[i].FieldType))
                    return 0;
                if (fields[i].Name == nameof(ItemInfo.Mature))
                    return i + 1;
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"18+: couldn't read the Item Info layout, the host check is off: {ex.Message}");
        }
        return 0;
    }

    private static bool IsPlainField(Type type)
    {
        for (var at = type; at != null; at = at.BaseType)
        {
            if (at.IsGenericType && at.GetGenericTypeDefinition() == typeof(SyncField<>))
                return true;
        }
        return false;
    }

    // called from every ItemInfo.OnAwake, a mismatch turns the host check off
    internal static void Confirm(ItemInfo info)
    {
        if (_offsetWrong || info.IsLocalElement || info.ReferenceID.IsNull || info.Mature.ReferenceID.IsNull)
            return;
        long offset = MatureOffset;
        long real = info.ReferenceID.DistanceTo(info.Mature.ReferenceID);
        if (offset == 0 || offset == real)
            return;
        _offsetWrong = true;
        LumoraLogger.Error($"18+: an Item Info's Mature field sits {real} ids on, not {offset}. the host check is off till a restart");
    }

    // moves the batch's shared reader, the caller restores its position
    internal static bool Brings(World world, BinaryMessageBatch batch, HashSet<RefID> added)
    {
        try
        {
            long offset = MatureOffset;
            var root = world.RootSlot;
            var workers = world.Workers;
            if (offset <= 0 || root == null || workers == null || added.Count == 0)
                return false;
            long components = root.ReferenceID.DistanceTo(root.ComponentsID);
            foreach (var slot in added)
            {
                if (Marked(batch, workers, slot.Offset(components), offset) is { } info)
                {
                    LumoraLogger.Log($"18+: refused new slots from {batch.SenderUser?.UserName.Value ?? "a guest"}, Item Info {info} on {slot} says 18+ and this session isn't");
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"18+: reading a batch for 18+ parts failed, let through: {ex.Message}");
        }
        return false;
    }

    private static RefID? Marked(BinaryMessageBatch batch, WorkerManager workers, RefID componentsRecord, long offset)
    {
        int index = batch.FindDataRecordIndex(componentsRecord);
        if (index < 0)
            return null;
        var reader = batch.SeekDataRecord(index);
        uint adds = (uint)reader.Read7BitEncoded();
        var infos = new List<RefID>();
        try
        {
            for (int i = 0; i < adds; i++)
            {
                _ = reader.ReadBoolean();
                var key = new RefID(reader.Read7BitEncoded());
                if (workers.DecodeType(reader) == typeof(ItemInfo))
                    infos.Add(key);
            }
        }
        catch (Exception)
        {
            // a type the table doesn't have yet ends the read, what came before it still counts
        }
        foreach (var key in infos)
        {
            int field = batch.FindDataRecordIndex(key.Offset(offset));
            if (field >= 0 && SyncCoder.Decode<bool>(batch.SeekDataRecord(field)))
                return key;
        }
        return null;
    }
}
