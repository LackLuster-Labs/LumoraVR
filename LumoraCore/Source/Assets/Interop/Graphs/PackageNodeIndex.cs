// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

internal sealed partial class PackageNodeIndex
{
    public readonly Dictionary<string, PackageNode> Nodes = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, (PackageNode Node, string Member)> MemberOwners = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<PackageNode, List<PackageNode>> Helpers = new();
    public readonly List<List<PackageNode>> Groups = new();

    // every id held by some node member, read, called or written somewhere
    public readonly HashSet<string> Read = new(StringComparer.OrdinalIgnoreCase);

    public bool CreateCloudVariables { get; }

    private readonly PackageNodeInput _input;
    private readonly IReadOnlyDictionary<string, IWorldElement> _byId;

    public PackageNodeIndex(PackageNodeInput input, IReadOnlyDictionary<string, IWorldElement> byId, bool createCloudVariables)
    {
        CreateCloudVariables = createCloudVariables;
        _input = input;
        _byId = byId;
        foreach (var record in input.Nodes)
        {
            if ((record.Data.TryGetNode("ID") as DataTreeValue)?.Value is not string id)
                continue;
            var node = new PackageNode(id, record.Encoded, record.Data, record.SlotId);
            Nodes[id] = node;
            _stored[node] = _stored.Count;
            foreach (var (name, value) in record.Data.Children)
            {
                if (value is not DataTreeDictionary member || (member.TryGetNode("ID") as DataTreeValue)?.Value is not string memberId)
                    continue;
                MemberOwners[memberId] = (node, name);
                if (member.TryGetNode("Data") is not DataTreeList list)
                    continue;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is DataTreeDictionary item && (item.TryGetNode("ID") as DataTreeValue)?.Value is string itemId)
                        MemberOwners[itemId] = (node, $"{name}[{i}]");
                }
            }
        }

        foreach (var node in Nodes.Values)
        {
            foreach (var id in References(node))
                Read.Add(id);
        }

        foreach (var node in Nodes.Values)
        {
            if (!node.Class.Contains('+') || node.Ref("Node") is not { } servedId || !Nodes.TryGetValue(servedId, out var served))
                continue;
            if (!Helpers.TryGetValue(served, out var list))
                Helpers[served] = list = new List<PackageNode>();
            list.Add(node);
        }
        Group();
    }

    private Dictionary<PackageNode, List<(PackageNode Reader, string Member)>>? _readers;

    // nodes reading this node, each with the member of its own that holds the node or one of its outputs
    public IReadOnlyList<(PackageNode Reader, string Member)> Readers(PackageNode node)
    {
        if (_readers == null)
        {
            var readers = new Dictionary<PackageNode, List<(PackageNode Reader, string Member)>>();
            void Note(PackageNode reader, string member, string id)
            {
                if (id.Length == 0 || !TryNode(id, out var target, out _) || ReferenceEquals(target, reader))
                    return;
                if (!readers.TryGetValue(target, out var list))
                    readers[target] = list = new List<(PackageNode Reader, string Member)>();
                list.Add((reader, member));
            }
            foreach (var reader in Nodes.Values)
            {
                foreach (var (name, value) in reader.Data.Children)
                {
                    if (value is not DataTreeDictionary member)
                        continue;
                    switch (member.TryGetNode("Data"))
                    {
                        case DataTreeValue { Value: string id }:
                            Note(reader, name, id);
                            break;
                        case DataTreeList entries:
                            for (int i = 0; i < entries.Count; i++)
                            {
                                if (((entries[i] as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value is string itemId)
                                    Note(reader, $"{name}[{i}]", itemId);
                            }
                            break;
                    }
                }
            }
            _readers = readers;
        }
        return _readers.TryGetValue(node, out var found) ? found : Array.Empty<(PackageNode Reader, string Member)>();
    }

    public PackageNode? DriverOf(string id)
    {
        foreach (var list in Helpers.Values)
        {
            foreach (var helper in list)
            {
                if (string.Equals(helper.Ref("Drive"), id, StringComparison.OrdinalIgnoreCase))
                    return helper;
            }
        }
        return null;
    }

    // null class selects the first helper beside the node - xlinka
    public PackageNode? Helper(PackageNode node, string? cls = null)
    {
        if (!Helpers.TryGetValue(node, out var list))
            return null;
        foreach (var helper in list)
        {
            if (cls == null || helper.Class == cls || helper.Class.EndsWith(cls, StringComparison.Ordinal))
                return helper;
        }
        return null;
    }

    // node, or node plus member, for an id that names one
    public bool TryNode(string? id, out PackageNode node, out string member)
    {
        member = string.Empty;
        node = null!;
        if (id == null)
            return false;
        if (Nodes.TryGetValue(id, out node!))
            return true;
        if (MemberOwners.TryGetValue(id, out var owned))
        {
            (node, member) = owned;
            return true;
        }
        return false;
    }

    // true if the package has anything under the id, node, built element, member, slot or a non-imported part
    // an id with nothing under it points at something the package already lost
    public bool Holds(string id)
        => Nodes.ContainsKey(id) || MemberOwners.ContainsKey(id) || _byId.ContainsKey(id) || _input.Members.ContainsKey(id)
            || _input.Unattached.ContainsKey(id) || _input.Slots.ContainsKey(id);

    // short type name for a stored type table index
    public string? TypeName(object? stored)
    {
        if (stored == null)
            return null;
        int index;
        try { index = System.Convert.ToInt32(stored, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return null; }
        return index >= 0 && index < _input.TypeNames.Count ? PackageNode.ShortType(_input.TypeNames[index]) : null;
    }

    public IWorldElement? World(string? id)
    {
        if (id == null)
            return null;
        if (_byId.TryGetValue(id, out var element))
        {
            // package clock is read straight off the component, ours keeps it in a field
            if (element is Components.Utility.TimeCounter clock)
                element = clock.Value;
            return element is { IsDestroyed: false } ? element : null;
        }
        if (!_input.Members.TryGetValue(id, out var record) || record.Owner.IsDestroyed)
            return null;
        var found = MemberOf(record.Owner, record.Member, record.Index, record.Within);
        if (found != null)
            _fieldNames[found] = record.Member;
        return found;
    }

    public string? FieldName(IWorldElement element) => _fieldNames.TryGetValue(element, out var name) ? name : null;

    // the field each field variable of the package points at, by its name with and without the scope
    // a name pointing at fields of different names says nothing - xlinka
    public string? VariableField(string path)
    {
        if (_variableFields == null)
        {
            _variableFields = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var element in _byId.Values)
            {
                if (element is not Components.Variables.IVariableParticipant { VariablePath: { Length: > 0 } name } variable
                    || variable.GetType() is not { IsGenericType: true } type
                    || type.GetGenericTypeDefinition() != typeof(Components.Variables.ReferenceVariable<>)
                    || type.GetGenericArguments()[0] is not { IsGenericType: true } held
                    || held.GetGenericTypeDefinition() != typeof(IField<>)
                    || (element as Worker)?.SyncMembers.FirstOrDefault(m => m.Name == "Reference") is not ISyncRef { Target: { } target })
                    continue;
                string field = FieldName(target) ?? (target as ISyncMember)?.Name ?? string.Empty;
                int cut = name.LastIndexOf('/');
                foreach (var key in cut >= 0 ? new[] { name, name[(cut + 1)..] } : new[] { name })
                    _variableFields[key] = _variableFields.TryGetValue(key, out var was) && was != field ? null : field;
            }
        }
        int slash = path.LastIndexOf('/');
        if (_variableFields.TryGetValue(path, out var found) || (slash >= 0 && _variableFields.TryGetValue(path[(slash + 1)..], out found)))
            return found;
        return null;
    }

    private Dictionary<string, string?>? _variableFields;

    private readonly Dictionary<IWorldElement, string> _fieldNames = new(ReferenceEqualityComparer.Instance);

    // slot or component owning a member id, plus the package's member name, even where ours has no such member
    public IWorldElement? OwnerOf(string? id, out string member)
    {
        member = string.Empty;
        if (id == null || !_input.Members.TryGetValue(id, out var record) || record.Owner.IsDestroyed)
            return null;
        member = record.Member;
        return record.Owner;
    }

    public string Describe(string? id)
    {
        if (id == null)
            return "nothing";
        if (_input.Members.TryGetValue(id, out var record))
            return record.Owner.IsDestroyed ? $"{record.Member} on a pruned {record.Owner.GetType().Name}"
                : $"{record.Owner.GetType().Name}.{record.Member}{(record.Index >= 0 ? $"[{record.Index}]" : "")}{(record.Within != null ? "." + record.Within : "")}, which ours has under no such name";
        if (_byId.TryGetValue(id, out var element))
            return element.GetType().Name + (element.IsDestroyed ? " (pruned)" : "");
        if (_input.Unattached.TryGetValue(id, out var unattached))
            return unattached + ", whose component did not come across";
        return "something that was not imported";
    }

    public PackageSlotRecord? SlotRecord(string? id) => id != null && _input.Slots.TryGetValue(id, out var record) ? record : null;

    // non-imported component and its stored data, by id
    public (string Type, DataTreeDictionary Data)? UnattachedPart(string? id)
        => id != null && _input.UnattachedParts.TryGetValue(id, out var part) ? part : null;

    public IEnumerable<KeyValuePair<string, (string Type, DataTreeDictionary Data)>> UnattachedParts => _input.UnattachedParts;

    public IEnumerable<IWorldElement> Built => _byId.Values;

    // member id naming a package palette entry, gives its colour as hex and whether the entry is that code as text
    public bool PaletteEntry(string? id, out string code, out bool hex) => WorldUi.TryPaletteEntry(_input, id, out code, out hex);

    // our member for a package member name, slots name their members differently
    public static IWorldElement? MemberOf(IWorldElement owner, string name, int index, string? within = null)
    {
        ISyncMember? member = null;
        if (owner is Slot slot)
        {
            member = name switch
            {
                "Name" => slot.Name,
                "Active" => slot.ActiveSelf,
                "Position" => slot.LocalPosition,
                "Rotation" => slot.LocalRotation,
                "Scale" => slot.LocalScale,
                "Tag" => slot.Tag,
                "OrderOffset" => slot.OrderOffset,
                "Persistent" => slot.Persistent,
                _ => null,
            };
        }
        else if (owner is Worker worker)
        {
            // a press element's tint drivers come in as StateTint components beside it, entry i is the i-th one made
            // for it and a field inside the entry is that driver's own - xlinka
            if (worker is Helio.UI.PointerElement element && name == "ColorDrivers" && index >= 0)
            {
                var driver = element.StateTints.Where(d => ReferenceEquals(d.Interaction.Target, element)).ElementAtOrDefault(index);
                if (driver == null || within == null)
                    return driver;
                return Within(driver, within switch
                {
                    "NormalColor" => "RestColor",
                    "HighlightColor" => "HoverColor",
                    "PressColor" => "PushedColor",
                    "TintColorMode" => "Blend",
                    "ColorDrive" => "Target",
                    _ => within,
                });
            }
            if (worker is Component component)
            {
                // members the importer fills by hand are hidden from the plain copy under a mark, a graph still sees
                // the member of that name
                string resolved = PackageMemberMapper.ResolveMemberName(component, name);
                if (resolved.Length == 0 || resolved[0] != '\0')
                    name = resolved;
            }
            for (int i = 0; i < worker.SyncMemberCount; i++)
            {
                if (worker.GetSyncMemberName(i) == name)
                {
                    member = worker.GetSyncMember(i);
                    break;
                }
            }
        }
        if (member == null)
            return null;
        if (index < 0)
            return within == null ? member as IWorldElement : Within(member as IWorldElement, within);
        var entry = member is ISyncList list && index < list.Count ? list.GetElement(index) as IWorldElement : null;
        return within == null ? entry : Within(entry, within);
    }

    // a user the package keeps as a record of user + lookup ids is one reference here
    // so a step naming that reference stays
    private static IWorldElement? Within(IWorldElement? entry, string path)
    {
        var at = entry;
        string? last = null;
        foreach (var step in path.Split('.'))
        {
            if (at == null)
                return null;
            var next = NamedMember(at, step);
            if (next == null && step == last && at is ISyncRef)
                continue;
            at = next;
            last = step;
        }
        return at;
    }

    private static IWorldElement? NamedMember(IWorldElement owner, string name)
    {
        // a record inside a list goes by our member names too, a caption case's Tint for the package's Color - xlinka
        string resolved = PackageMemberMapper.ResolveMemberName(owner.GetType(), name);
        if (resolved.Length == 0 || resolved[0] != '\0')
            name = resolved;
        if (owner is Worker worker)
        {
            for (int i = 0; i < worker.SyncMemberCount; i++)
            {
                if (worker.GetSyncMemberName(i) == name)
                    return worker.GetSyncMember(i) as IWorldElement;
            }
            return null;
        }
        var field = owner.GetType().GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        return field != null && typeof(ISyncMember).IsAssignableFrom(field.FieldType) ? field.GetValue(owner) as IWorldElement : null;
    }

    private void Group()
    {
        var parent = new Dictionary<PackageNode, PackageNode>();
        foreach (var node in Nodes.Values)
            parent[node] = node;
        PackageNode Find(PackageNode x)
        {
            while (!ReferenceEquals(parent[x], x))
                x = parent[x] = parent[parent[x]];
            return x;
        }
        void Union(PackageNode a, PackageNode b)
        {
            a = Find(a);
            b = Find(b);
            if (!ReferenceEquals(a, b))
                parent[a] = b;
        }

        foreach (var node in Nodes.Values)
        {
            foreach (var id in References(node))
            {
                if (TryNode(id, out var other, out _))
                    Union(node, other);
            }
        }

        foreach (var node in Nodes.Values)
        {
            foreach (var receiver in Reached(node))
                Union(node, receiver);
        }

        foreach (var group in Nodes.Values.GroupBy(Find))
            Groups.Add(group.OrderBy(n => n.Id, StringComparer.Ordinal).ToList());
    }

    public static IEnumerable<string> References(PackageNode node)
    {
        foreach (var (name, value) in node.Data.Children)
        {
            if (value is not DataTreeDictionary member)
                continue;
            switch (member.TryGetNode("Data"))
            {
                case DataTreeValue { Value: string id } when id.Length == 36:
                    yield return id;
                    break;
                case DataTreeList list:
                    foreach (var item in list)
                    {
                        if (((item as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value is string itemId && itemId.Length == 36)
                            yield return itemId;
                    }
                    break;
            }
        }
    }

    // text a constant node or global value holds, for tags needed before converting
    public string? ConstantText(string? id)
    {
        if (!TryNode(id, out var node, out _))
            return null;
        if (node.Class.StartsWith("ValueObjectInput", StringComparison.Ordinal) || node.Class.StartsWith("GlobalValue", StringComparison.Ordinal))
            return node.Value("Value") as string;
        return null;
    }
}
