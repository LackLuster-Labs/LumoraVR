// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

internal sealed class PackageNodeInput
{
    public readonly List<PackageNodeRecord> Nodes = new();
    public readonly Dictionary<string, PackageSlotRecord> Slots = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, PackageMemberRecord> Members = new(StringComparer.OrdinalIgnoreCase);

    // per package slot id = sibling position, active, and whether it was a node card
    public readonly Dictionary<string, PackageSlotFacts> SlotFacts = new(StringComparer.OrdinalIgnoreCase);

    public readonly Dictionary<string, string> Unattached = new(StringComparer.OrdinalIgnoreCase);

    public readonly Dictionary<string, (string Type, DataTreeDictionary Data)> UnattachedParts = new(StringComparer.OrdinalIgnoreCase);

    public void RecordUnattached(string type, DataTreeDictionary data)
    {
        if ((data.TryGetNode("ID") as DataTreeValue)?.Value is string own)
            UnattachedParts[own] = (type, data);
        foreach (var (name, value) in data.Children)
        {
            if (value is DataTreeDictionary member && (member.TryGetNode("ID") as DataTreeValue)?.Value is string id)
                Unattached[id] = $"{type}.{name}";
        }
    }

    // only recorded when the package has node graphs
    public bool Wanted { get; set; }

    // package type table, stored types are indices into it
    public IReadOnlyList<string> TypeNames { get; set; } = System.Array.Empty<string>();

    public void RecordMembers(IWorldElement owner, DataTreeDictionary data)
    {
        if (owner is Slot && (data.TryGetNode("ID") as DataTreeValue)?.Value is string slotId)
        {
            long order = Stored(data, "OrderOffset") is IConvertible offset and not string and not bool
                ? Convert.ToInt64(offset, System.Globalization.CultureInfo.InvariantCulture) : 0;
            SlotFacts[slotId] = new PackageSlotFacts(order, SlotFacts.Count, Stored(data, "Active") is not false,
                Stored(data, "Name") as string == "<NODE_UI>");
        }
        foreach (var (name, value) in data.Children)
        {
            if (value is not DataTreeDictionary member || (member.TryGetNode("ID") as DataTreeValue)?.Value is not string id)
                continue;
            Members[id] = new PackageMemberRecord(owner, name, -1);
            if (member.TryGetNode("Data") == null && owner is Component component)
                RecordNested(component, name, member);
            if (member.TryGetNode("Data") is not DataTreeList list)
                continue;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is DataTreeDictionary item && (item.TryGetNode("ID") as DataTreeValue)?.Value is string itemId)
                {
                    Members[itemId] = new PackageMemberRecord(owner, name, i);
                    RecordWithin(owner, name, i, item, string.Empty);
                }
            }
        }
    }

    // record list entries keep members beside their id, nested records the same
    // kept by entry and path in the entry, so a drive or driver finds the member of the right entry
    private void RecordWithin(IWorldElement owner, string list, int index, DataTreeDictionary record, string path)
    {
        foreach (var (name, value) in record.Children)
        {
            if (value is not DataTreeDictionary member || (member.TryGetNode("ID") as DataTreeValue)?.Value is not string id)
                continue;
            string within = path.Length == 0 ? name : path + "." + name;
            Members.TryAdd(id, new PackageMemberRecord(owner, list, index, within));
            if (member.TryGetNode("Data") == null && path.Length == 0)
                RecordWithin(owner, list, index, member, within);
        }
    }

    // flattened aliases still win but real records keep their child fields addressable too - xlinka
    private void RecordNested(Component owner, string record, DataTreeDictionary data, string path = "")
    {
        foreach (var (name, value) in data.Children)
        {
            if (value is not DataTreeDictionary member || (member.TryGetNode("ID") as DataTreeValue)?.Value is not string id)
                continue;
            string within = path.Length == 0 ? name : path + "." + name;
            string dotted = record + "." + within;
            if (PackageMemberMapper.ResolveMemberName(owner, dotted) != dotted)
                Members.TryAdd(id, new PackageMemberRecord(owner, dotted, -1));
            else if (PackageNodeIndex.MemberOf(owner, record, -1, within) != null)
                Members.TryAdd(id, new PackageMemberRecord(owner, record, -1, within));
            if (member.TryGetNode("Data") == null)
                RecordNested(owner, record, member, within);
        }
    }

    private static object? Stored(DataTreeDictionary data, string member)
        => ((data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value;
}

// Sequence counts slots in read order, keeps the package's sibling order
internal readonly record struct PackageSlotFacts(long OrderOffset, int Sequence, bool Active, bool NodeCard);

internal readonly record struct PackageNodeRecord(string SlotId, string Encoded, DataTreeDictionary Data);

internal sealed record PackageSlotRecord(string Id, string? ParentId, string Name, Slot Slot);

// Within = a field path inside the record, or inside its list entry when Index >= 0
internal readonly record struct PackageMemberRecord(IWorldElement Owner, string Member, int Index, string? Within = null);
