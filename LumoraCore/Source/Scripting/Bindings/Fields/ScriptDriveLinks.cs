// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal static class ScriptDriveLinks
{
    // only the wearer's machine creates links from their own worn nodes. The host creates other links,
    // subject to permission checks. One maker per link prevents competing drivers - xlinka
    public static bool MakesLink(ScriptNodeGroup group, object? target)
    {
        if (group.World is not { } world)
            return false;
        if (SlotOf(target)?.ActiveUser is { IsDestroyed: false } wearer && group.AllMadeBy(wearer.HoldsByte))
            return ReferenceEquals(wearer, world.LocalUser);
        return world.IsAuthority;
    }

    private static Slot? SlotOf(object? target)
    {
        if (target is IFieldView view)
            target = view.Member;
        for (int depth = 0; depth < 16; depth++)
        {
            switch (target)
            {
                case Slot slot:
                    return slot;
                case Component component:
                    return component.Slot;
                case Networking.Sync.SyncElement element:
                    target = element.Parent;
                    break;
                default:
                    return null;
            }
        }
        return null;
    }

    public static string? Reconcile(ScriptNodeGroup group, CompileResult compiled, IReadOnlyList<object?> bindings, ScriptContext context)
    {
        var world = group.World;
        if (world == null)
            return null;
        var existing = Owned(group);
        if (compiled.Drives.Count == 0)
        {
            Release(group);
            return null;
        }
        if (!context.MayUse(Capability.WorldWrite))
        {
            Release(group);
            return "these nodes may not drive fields";
        }

        var kept = new HashSet<IScriptDrive>(ReferenceEqualityComparer.Instance);
        string? refused = null;
        using (world.DataModelPermissions?.EnterActor(context.Actor))
        {
            foreach (var entry in compiled.Drives)
            {
                var target = entry.Binding >= 0 && entry.Binding < bindings.Count ? bindings[entry.Binding] as IWorldElement : null;
                bool isReference = entry.FieldType == ScriptTypes.Get(typeof(ISyncRef));
                // a ref no script may set can't be driven by one either
                if (isReference && ScriptWrites.HasOwnRules(target as ISyncRef))
                {
                    if (MakesLink(group, target))
                        refused ??= $"drive {entry.NodeId} could not be linked: scripts do not hold a drive, a hook, an action or a reference with rules of its own";
                    continue;
                }
                // a reference link is typed by the refs target type not by what feeds the node, a mesh fits a
                // renderers Mesh which takes any component
                // a shader property gets its own link through its float4, an array one link per entry
                var type = isReference
                    ? typeof(ScriptReferenceDrive<>).MakeGenericType((target as ISyncRef)?.TargetType ?? entry.ValueType.ClrType)
                    : target is IFieldView
                        ? ShaderPropertyLanes.EntryOf(entry.ValueType.ClrType) is { } arrayEntry
                            ? typeof(ScriptShaderArrayDrive<>).MakeGenericType(arrayEntry)
                            : typeof(ScriptShaderPropertyDrive<>).MakeGenericType(entry.ValueType.ClrType)
                        : typeof(ScriptFieldDrive<>).MakeGenericType(entry.ValueType.ClrType);
                IScriptDrive? drive = null;
                foreach (var candidate in existing)
                {
                    if (!kept.Contains(candidate) && candidate.GetType() == type && candidate.NodeId == entry.NodeId)
                    {
                        drive = candidate;
                        break;
                    }
                }
                if (drive != null)
                    kept.Add(drive);
                if (!MakesLink(group, target))
                    continue;
                try
                {
                    if (drive == null)
                    {
                        if (group.LastBuild?.Nodes.TryGetValue(entry.NodeId, out var node) != true || node!.Slot is not { IsDestroyed: false } slot)
                            continue;
                        var made = slot.AttachComponent(type);
                        drive = (IScriptDrive)made;
                        drive.Owner = node;
                        drive.NodeId = entry.NodeId;
                    }
                    drive.Aim(target);
                    drive.Report(Bound(bindings, entry.HeardBinding), Bound(bindings, entry.HeardCountBinding));
                    kept.Add(drive);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
                {
                    refused ??= $"drive {entry.NodeId} could not be linked: {ex.Message}";
                }
            }
        }

        if (!world.IsAuthority)
            return refused;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            foreach (var drive in existing)
            {
                if (!kept.Contains(drive))
                    ((Component)drive).Destroy();
            }
        }
        return refused;
    }

    private static IWorldElement? Bound(IReadOnlyList<object?> bindings, int index)
        => index >= 0 && index < bindings.Count ? bindings[index] as IWorldElement : null;

    public static void Release(ScriptNodeGroup group)
    {
        var world = group.World;
        if (world == null || !world.IsAuthority)
            return;
        var owned = Owned(group);
        if (owned.Count == 0)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            foreach (var drive in owned)
                ((Component)drive).Destroy();
        }
    }

    // the node's own binding to a field its drive holds. the drive is made again from it every build and every load
    public static SyncRef<IWorldElement>? BindingOf(IScriptDrive drive, IWorldElement held)
    {
        if (drive.Owner is not { IsDestroyed: false } node)
            return null;
        foreach (var value in node.Values)
        {
            var target = value.Reference.Target;
            if (target != null && (ReferenceEquals(target, held) || ParamOf(held) is { } param && ReferenceEquals(target, param)))
                return value.Reference;
        }
        return null;
    }

    // the property a held value lives in, its float4 or one entry of its array
    private static Components.Assets.ShaderUniformParam? ParamOf(IWorldElement held)
        => (held as Networking.Sync.SyncElement)?.Parent switch
        {
            Components.Assets.ShaderUniformParam param => param,
            Networking.Sync.SyncElement { Parent: Components.Assets.ShaderUniformParam param } => param,
            _ => null,
        };

    public static List<IScriptDrive> Owned(ScriptNodeGroup group)
    {
        var owned = new List<IScriptDrive>();
        foreach (var node in group.Members)
        {
            if (node.Slot is not { IsDestroyed: false } slot)
                continue;
            foreach (var component in slot.Components)
            {
                if (component is IScriptDrive drive && !drive.IsGone)
                    owned.Add(drive);
            }
        }
        return owned;
    }
}
