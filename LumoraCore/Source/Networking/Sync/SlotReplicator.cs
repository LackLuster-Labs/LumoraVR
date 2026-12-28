// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;

namespace Lumora.Core.Networking.Sync;

public class ReplicatedSlotCollection : ReplicatedObjectCollection<Slot>
{
    public ReplicatedSlotCollection()
    {
        OnElementAdded += HandleSlotAdded;
        OnElementRemoved += HandleSlotRemoved;
    }

    private void HandleSlotRemoved(ReplicatedDictionary<RefID, Slot> dict, RefID key, Slot slot)
    {
        if (!IsLoading || World == null || slot == null || slot.IsDestroyed)
            return;
        var remover = RemovalSender;
        World.RunSynchronously(() => slot.DestroyFromReplication(remover));
    }

    protected override void EncodeElement(BinaryWriter writer, Slot element)
    {
        // empty on purpose, slot structure is the key list and slot VALUES like name, position etc sync as separate SyncElements
    }

    protected override Slot DecodeElement(BinaryReader reader)
    {
        // initialized in HandleSlotAdded
        return new Slot();
    }

    private void HandleSlotAdded(ReplicatedDictionary<RefID, Slot> dict, RefID key, Slot slot, bool isNew)
    {
        if (World == null) return;

        if (slot.World == null)
        {
            Lumora.Core.Logging.Logger.Debug($"SlotCollection.HandleSlotAdded: Creating slot RefID={key}, isNew={isNew}");

            slot.InitializeFromReplicator(World, key);

            // members stay loading until FullBatch decodes their values, or they go dirty if the world hits Running first
            foreach (var member in slot.SyncMembers)
            {
                if (member is SyncElement syncElement)
                {
                    World.SyncController.HoldLoading(syncElement);
                }
            }

            Lumora.Core.Logging.Logger.Debug($"SlotCollection.HandleSlotAdded: Slot initialized - Name='{slot.Name?.Value}', NameRefID={slot.Name?.ReferenceID}");

            World.RegisterSlot(slot);
        }
    }

    // SPAWN. client checks before spawning, host re-checks the sender, without Spawn only under own things
    // parent is the ParentSlotRef record in the same batch at a fixed offset from the slot id
    // parent new in this batch, follow up to the first existing slot -xlinka
    public override MessageValidity Validate(BinaryMessageBatch syncMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var validity = base.Validate(syncMessage, reader, rules);
        if (validity != MessageValidity.Valid || World?.IsAuthority != true)
            return validity;

        // refused here the removals in the record stay too, same as a refusal in the base - xlinka
        validity = JudgeOnHost(syncMessage, reader);
        if (validity != MessageValidity.Valid)
            NoteKeptRemovals(syncMessage, reader);
        return validity;
    }

    // a slot kept here takes everything above it that the record asked to remove too, else it hangs off a dead parent
    protected override void KeepAboveKept(List<RefID> asked, HashSet<RefID> kept)
    {
        var above = new HashSet<Slot>();
        foreach (var id in kept)
        {
            if (!_elements.TryGetValue(id, out var slot))
                continue;
            var parent = slot.Parent;
            while (parent != null && above.Add(parent))
                parent = parent.Parent;
        }
        foreach (var id in asked)
        {
            if (_elements.TryGetValue(id, out var slot) && above.Contains(slot))
                kept.Add(id);
        }
    }

    private MessageValidity JudgeOnHost(BinaryMessageBatch syncMessage, BinaryReader reader)
    {
        var sender = syncMessage.SenderUser;
        var permissions = World.DataModelPermissions;

        long position = reader.BaseStream.CanSeek ? reader.BaseStream.Position : -1;
        try
        {
            uint addCount = (uint)reader.Read7BitEncoded();
            var added = new HashSet<RefID>();
            for (int i = 0; i < addCount; i++)
            {
                _ = reader.ReadBoolean();
                added.Add(DecodeKey(reader));
                SkipElement(reader);
            }

            // protected slots never leave the registry from the wire, a remote destroy would take the entry and leave the slot
            uint removeCount = (uint)reader.Read7BitEncoded();
            for (int i = 0; i < removeCount; i++)
            {
                var id = DecodeKey(reader);
                if (World.ReferenceController?.GetObjectOrNull(in id) is Slot { IsProtected: true })
                {
                    return MessageValidity.Conflict;
                }
            }

            if (added.Count == 0 || permissions == null)
                return MessageValidity.Valid;

            // a subtree can't be cut here, so the whole message goes and nobody else gets any of it
            if (!MatureContent.Allows(World, ask: false) && MatureBatch.Brings(World, syncMessage, added))
                return MessageValidity.Conflict;

            bool spawns = permissions.AllowsDomain(sender, DataModelPermissionDomain.Spawn);
            var landings = new Dictionary<RefID, Slot?>();
            foreach (var id in added)
            {
                var landing = LandingParent(id, added, syncMessage, landings);
                if (landing != null && !permissions.AllowsPlacingUnder(null, landing, sender))
                {
                    return MessageValidity.Conflict;
                }
                if (!spawns && !LandsUnderSendersOwn(landing, sender))
                {
                    return MessageValidity.Conflict;
                }
            }
            return MessageValidity.Valid;
        }
        catch
        {
            return MessageValidity.Conflict;
        }
        finally
        {
            if (position >= 0)
                reader.BaseStream.Position = position;
        }
    }

    // seeks the batchs shared reader, caller puts it back. new slots walked land here too so each branch gets walked once
    private Slot? LandingParent(RefID slotId, HashSet<RefID> added, BinaryMessageBatch batch, Dictionary<RefID, Slot?> landings)
    {
        var root = World?.RootSlot;
        if (root == null)
            return null;

        long parentOffset = root.ReferenceID.DistanceTo(root.ParentSlotRef.ReferenceID);
        var walked = new List<RefID>();
        var current = slotId;
        Slot? landing = null;
        for (int depth = 0; depth < 64; depth++)
        {
            if (landings.TryGetValue(current, out landing))
                break;
            walked.Add(current);
            int index = batch.FindDataRecordIndex(current.Offset(parentOffset));
            if (index < 0)
                break;

            var parentId = SyncCoder.Decode<RefID>(batch.SeekDataRecord(index));
            if (added.Contains(parentId))
            {
                current = parentId;
                continue;
            }
            landing = World!.ReferenceController?.GetObjectOrNull(in parentId) as Slot;
            break;
        }
        foreach (var id in walked)
            landings[id] = landing;
        return landing;
    }

    private static bool LandsUnderSendersOwn(Slot? parent, User? sender)
    {
        if (parent == null || sender == null)
            return false;

        if (parent.ReferenceID.GetUserByte() == sender.AllocationID.Value)
            return true;

        Lumora.Warden.IPermissionTarget gateParent = parent;
        return gateParent.IsUnderActorRoot(sender);
    }

    public override void Dispose()
    {
        OnElementAdded -= HandleSlotAdded;
        OnElementRemoved -= HandleSlotRemoved;
        base.Dispose();
    }
}
