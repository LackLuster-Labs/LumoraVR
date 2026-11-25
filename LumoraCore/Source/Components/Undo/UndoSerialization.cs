// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// one ReferenceTranslator for the records life. GUIDs of elements about to die still resolve to dead RefIDs, fun
// so collect them first and forget before the restore and requests queue until the rebuilt elements Associate -xlinka
internal static class UndoSerialization
{
    // every RefID inside a worker, the worker itself, its members and nested collection
    // elements. collect BEFORE the destroy, feed to Forget before the restore
    public static void CollectIdentities(Worker worker, List<RefID> into)
    {
        if (worker == null)
            return;
        into.Add(worker.ReferenceID);
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            var member = worker.GetSyncMember(i);
            if (member != null)
                CollectIdentities(member, into);
        }
    }

    public static void CollectIdentities(ISyncMember member, List<RefID> into)
    {
        if (member == null)
            return;
        into.Add(member.ReferenceID);
        switch (member)
        {
            case ISyncList list:
                foreach (var element in list.Elements)
                {
                    if (element is ISyncMember child)
                        CollectIdentities(child, into);
                }
                break;
            case ISyncObject syncObject:
                foreach (var child in syncObject.SyncMembers)
                    CollectIdentities(child, into);
                break;
        }
    }

    // release the collected identities so their GUIDs resolve against the REBUILT elements
    public static void Forget(ReferenceTranslator translator, List<RefID> ids)
    {
        foreach (var id in ids)
            translator.Forget(id);
    }

    public static DataTreeNode? SaveComponent(Component component, ReferenceTranslator translator)
    {
        try
        {
            var control = new SaveControl(component.Slot, translator) { SaveNonPersistent = true };
            control.ReserveWorkerIdentities(component);
            return component.Save(control);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Undo: snapshot of {component.GetType().Name} failed: {ex.Message}");
            return null;
        }
    }

    public static DataTreeNode? SaveMember(ISyncMember member, IWorldElement? saveRoot, ReferenceTranslator translator)
    {
        var root = saveRoot ?? member as IWorldElement;
        if (root == null)
            return null;
        try
        {
            var control = new SaveControl(root, translator) { SaveNonPersistent = true };
            control.ReserveMemberIdentities(member);
            return member.Save(control);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Undo: snapshot of member '{member.Name}' failed: {ex.Message}");
            return null;
        }
    }
}
