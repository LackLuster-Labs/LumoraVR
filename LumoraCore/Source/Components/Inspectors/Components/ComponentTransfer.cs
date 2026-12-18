// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// a move retargets external and internal references, member references included, a copy only retargets
// self references
public static class ComponentTransfer
{
    public static readonly LocaleText CopyLabel = "Inspector.Component.Copy".AsLocale("Copy Component");
    public static readonly LocaleText MoveLabel = "Inspector.Component.Move".AsLocale("Move Component");
    public static readonly LocaleText CancelLabel = "Inspector.Component.TransferCancel".AsLocale("Cancel");
    public static readonly LocaleText Refused = "Inspector.Component.TransferRefused".AsLocale("not allowed to put that component here");

    private static readonly float[] CopyFill = { 0.14f, 0.30f, 0.20f, 0.92f };
    private static readonly float[] MoveFill = { 0.24f, 0.17f, 0.34f, 0.92f };
    private static readonly float[] CancelFill = { 0.30f, 0.30f, 0.32f, 0.92f };

    public static bool CanTransfer(Component? component, Slot? to)
        => component is { IsDestroyed: false, Slot: { IsDestroyed: false } from } && to is { IsDestroyed: false }
           && !ReferenceEquals(from, to) && ReferenceEquals(component.World, to.World)
           && !WorldConfigLock.IsConfigComponent(component) && !ImmutableComponent.IsProtected(component)
           && !ImmutableComponent.IsProtected(to)
           // a yes edits a protected thing in place, its components dont leave it -xlinka
           && !Security.ItemSeals.RefusesComponentOut(from, to, Security.ItemSeals.ActingAccount(to.World))
           // copying Avatar Protection counts as protecting, so owner only, onto the owners own thing with none on it -xlinka
           && !Security.ItemSeals.RefusesProtectionCopy(component, to, Security.ItemSeals.ActingAccount(to.World));

    public static bool Offer(Component near, Component component, Slot to)
    {
        var world = near.World;
        var menu = UI.ContextMenuSystem.Of(world?.LocalUser?.Root?.Slot);
        if (menu == null || !CanTransfer(component, to))
            return false;
        if (menu.IsShown)
            menu.Close();
        var page = new UI.ContextMenuPage(EditorRowBuilder.NiceTypeName(component.GetType()));
        page.AddItem(new UI.ContextMenuItem
        {
            Label = CopyLabel.Resolve(),
            Hint = UI.RingHints.CopyPart.Resolve(),
            IconPath = "copy",
            Colour = UI.RingColour.CopyPart,
            FillColor = CopyFill,
            OnPressed = _ => { menu.Close(); Act(near, () => CopyRecorded(near, component, to)); },
        });
        page.AddItem(new UI.ContextMenuItem
        {
            Label = MoveLabel.Resolve(),
            Hint = UI.RingHints.MovePart.Resolve(),
            IconPath = "move",
            Colour = UI.RingColour.MovePart,
            FillColor = MoveFill,
            OnPressed = _ => { menu.Close(); Act(near, () => MoveRecorded(near, component, to)); },
        });
        page.AddItem(new UI.ContextMenuItem { Label = CancelLabel.Resolve(), IconPath = "close", Colour = UI.RingColour.Cancel, FillColor = CancelFill, OnPressed = _ => menu.Close() });
        menu.OpenPage(page, MemberActionsRelay.BuildMenuContext(near, world!.LocalUser));
        return true;
    }

    private static void Act(Component near, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            ToolNotice.Say(near.World, ValueCardConversion.NotTaken.Resolve(), Refused.Resolve());
        }
    }

    private static void CopyRecorded(Component near, Component component, Slot to)
    {
        if (!CanTransfer(component, to))
            return;
        var copy = Copy(component, to);
        if (copy != null)
            ComponentUndo.RecordAttach(near, copy);
    }

    private static void MoveRecorded(Component near, Component component, Slot to)
    {
        if (!CanTransfer(component, to))
            return;
        var from = component.Slot;
        var moved = Move(component, to);
        if (moved != null)
            InspectorUndo.Record(near, new ComponentMoveUndo(moved, from, to));
    }

    public static Component? Copy(Component source, Slot to)
    {
        if (source.World is not { } world)
            return null;
        ComponentExecutionPolicy.Demand(source.GetType(), world);
        var copy = to.AttachComponent(source.GetType(), runOnAttachBehavior: false);
        copy.CopyValues(source);
        var map = new Dictionary<RefID, IWorldElement>();
        Map(source, copy, map);
        foreach (var reference in References(copy))
        {
            if (!reference.Value.IsNull && map.TryGetValue(reference.Value, out var inside) && !(reference is SyncElement { IsBlockedByDrive: true }))
                reference.TrySet(inside);
        }
        try
        {
            copy.OnDuplicate();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"ComponentTransfer: OnDuplicate failed for {copy.GetType().Name}: {ex.Message}");
        }
        return copy;
    }

    public static Component? Move(Component source, Slot to)
    {
        if (source.World is not { } world)
            return null;
        ComponentExecutionPolicy.Demand(source.GetType(), world);
        var moved = to.AttachComponent(source.GetType(), runOnAttachBehavior: false);
        moved.CopyValues(source);
        var map = new Dictionary<RefID, IWorldElement>();
        Map(source, moved, map);
        world.ReplaceReferenceTargets(map, clearIfIncompatible: false);
        source.Destroy();
        return moved;
    }

    private static void Map(IWorldElement from, IWorldElement to, Dictionary<RefID, IWorldElement> map)
    {
        if (from.GetType() != to.GetType())
            return;
        map[from.ReferenceID] = to;
        if (from is Worker fromWorker && to is Worker toWorker)
        {
            for (int i = 0; i < fromWorker.SyncMemberCount && i < toWorker.SyncMemberCount; i++)
            {
                if (fromWorker.GetSyncMember(i) is IWorldElement fm && toWorker.GetSyncMember(i) is IWorldElement tm)
                    Map(fm, tm, map);
            }
            return;
        }
        if (from is ISyncList fromList && to is ISyncList toList)
        {
            for (int i = 0; i < fromList.Count && i < toList.Count; i++)
            {
                if (fromList.GetElement(i) is IWorldElement fe && toList.GetElement(i) is IWorldElement te)
                    Map(fe, te, map);
            }
            return;
        }
        foreach (var field in MemberFields(from.GetType()))
        {
            if (field.GetValue(from) is IWorldElement fm && field.GetValue(to) is IWorldElement tm)
                Map(fm, tm, map);
        }
    }

    private static IEnumerable<ISyncRef> References(object member)
    {
        if (member is ISyncRef reference)
            yield return reference;
        if (member is Worker worker)
        {
            for (int i = 0; i < worker.SyncMemberCount; i++)
            {
                if (worker.GetSyncMember(i) is { } inner)
                {
                    foreach (var found in References(inner))
                        yield return found;
                }
            }
            yield break;
        }
        if (member is ISyncList list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list.GetElement(i) is { } entry)
                {
                    foreach (var found in References(entry))
                        yield return found;
                }
            }
            yield break;
        }
        foreach (var field in MemberFields(member.GetType()))
        {
            if (field.GetValue(member) is { } inner)
            {
                foreach (var found in References(inner))
                    yield return found;
            }
        }
    }

    private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new();

    private static FieldInfo[] MemberFields(Type type) => Fields.GetOrAdd(type, static t =>
        typeof(Worker).IsAssignableFrom(t) || typeof(ISyncList).IsAssignableFrom(t) || typeof(ISyncRef).IsAssignableFrom(t)
        || typeof(IField).IsAssignableFrom(t)
            ? Array.Empty<FieldInfo>()
            : t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => typeof(ISyncMember).IsAssignableFrom(f.FieldType)).ToArray());
}
