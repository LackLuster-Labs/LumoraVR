// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Utility;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private abstract record Variable;
    private sealed record FieldVar(IWorldElement Field) : Variable;
    private sealed record FieldFrom(PackageNode Node, string Input) : Variable;
    private sealed record ReferenceVar(IWorldElement Reference) : Variable;
    private sealed record ReferenceFrom(PackageNode Node, string Input) : Variable;
    private sealed record StoredVar(string OurNode) : Variable;

    private const string MenuHand = "contextMenuHand";

    // a menu pin's side is a hand here, Either Left Right, numbered as our chirality None Left Right. the package
    // drives it with a side, so the side goes over by its number and the package's empty side lands on Either - xlinka
    private static void HandInto(PackageNodeScope s, string input, string node, string port)
    {
        string number = s.Add("EnumToNumber", "chirality");
        s.In(input, number, "value");
        string hand = s.Add("NumberToEnum", MenuHand);
        s.Wire(number, "number", hand, "number");
        s.Wire(hand, "value", node, port);
    }

    private static void Fields()
    {
        Same(s =>
        {
            var proxy = s.Helper("FieldDriveBase+Proxy");
            var field = proxy == null ? null : s.Index.World(proxy.Ref("Drive")) ?? InGraphHolder(s, proxy.Ref("Drive"));
            // aimed at nothing in the package, drives nothing here either
            if (proxy != null && proxy.Ref("Drive") == null)
                return;
            if (field == null)
            {
                s.Problem($"drives {s.Index.Describe(proxy?.Ref("Drive"))}; the drive is left out");
                return;
            }
            // an id field is a ref here, so driving one aims the ref at the element fed in
            if (field is ISyncRef reference && s.Node.Args.Count > 0 && s.Node.Args[0] == "RefID")
            {
                if (!ScriptTypes.TryGet(reference.TargetType, out var held) || !held.IsHandle)
                {
                    s.Fail("drives a reference whose type has no counterpart here");
                    return;
                }
                string aim = s.Add("DriveReference", held.Name);
                s.Bind(aim, "reference", field, "reference");
                s.In("Value", aim, "target");
                return;
            }
            if ((FieldType(field) ?? s.Arg(0)) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            // package resolves a drives target by id AND type, so a stale id on another shape like a colour drive on
            // a float
            // drives fuck all here either
            if (s.Arg(0) is { } carried && carried != type && ScriptTypes.TryGet(carried, out var from)
                && ScriptTypes.TryGet(type, out var to) && from.LaneCount > 0 && to.LaneCount > 0 && from.LaneCount != to.LaneCount)
            {
                s.Problem($"drives {s.Index.Describe(proxy!.Ref("Drive"))}, a {type} where it carries a {carried}; the drive is left out");
                return;
            }
            string drive = s.Add("DriveField", type);
            s.Bind(drive, "field", field, $"field<{type}>");
            if (UvPair(field) is { } uv)
            {
                UvInto(s, uv, "Value", drive, "value");
                if (!uv.IsOffset)
                    KeepOffset(s, uv, "Value");
                return;
            }
            if (type == MenuHand)
            {
                HandInto(s, "Value", drive, "value");
                return;
            }
            s.In("Value", drive, "value");
        }, "ValueFieldDrive", "ObjectFieldDrive");

        // a ref drive aimed at a global reference in the graph is just that references value, the global reads it
        // only one aimed at the world becomes a drive
        On("ReferenceDrive", s =>
        {
            var proxy = s.Helper("ReferenceDrive+Proxy");
            string? target = proxy?.Ref("Drive");
            if (target == null || s.Index.TryNode(target, out _, out _))
                return;
            var reference = s.Index.World(target);
            if (reference == null)
            {
                s.Problem("drives a reference that did not come across; the drive is left out");
                return;
            }
            if (ReferencedType(s) is not { } type)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            string drive = s.Add("DriveReference", type);
            s.Bind(drive, "reference", reference, "reference");
            s.In("Target", drive, "target");
        });

        // hold state on the script's slot so every machine's drive matches
        On("ValueFieldHook", s =>
        {
            var field = Hooked(s);
            string? type = field != null ? FieldType(field) : null;
            if (field == null || type == null)
            {
                s.Fail("hooks a field that did not come across");
                return;
            }
            var holding = s.Home.AttachComponent<Components.Utility.ValueHolder<bool>>();
            var state = PackageNodeIndex.MemberOf(holding, "Value", -1)!;
            IWorldElement? heard = null;
            try
            {
                var tried = s.Home.AttachComponent(typeof(Components.Utility.ValueHolder<>).MakeGenericType(ScriptTypes.Get(type).ClrType));
                heard = PackageNodeIndex.MemberOf(tried, "Value", -1);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
            }
            var tries = PackageNodeIndex.MemberOf(s.Home.AttachComponent<Components.Utility.ValueHolder<int>>(), "Value", -1)!;
            string on = s.Add("GetField", "bool");
            s.Bind(on, "field", state, "field<bool>");
            string drive = s.Add("DriveField", type);
            s.Bind(drive, "field", field, $"field<{type}>");
            s.In("Source", drive, "value");
            s.Wire(on, "result", drive, "on");
            s.Out("IsDriving", on, "result");
            if (heard != null)
            {
                s.Bind(drive, "heard", heard, $"field<{type}>");
                s.Bind(drive, "heardCount", tries, "field<int>");
                string last = s.Add("GetField", type);
                s.Bind(last, "field", heard, $"field<{type}>");
                s.Out("HookedValue", last, "result");
                if (s.Wired("OnHook"))
                {
                    string tick = s.Add("OnFrame");
                    string count = s.Add("GetField", "int");
                    s.Bind(count, "field", tries, "field<int>");
                    string watch = s.Add("Watch", "int");
                    s.Flow(tick, "next", watch);
                    s.Wire(count, "result", watch, "value");
                    s.Exit("OnHook", watch, "changed");
                }
            }
            else
                s.OutConstant("HookedValue", null);
            foreach (var (operation, after, value) in new[] { ("StartDrive", "OnStartDrive", true), ("StopDrive", "OnStopDrive", false) })
            {
                string write = s.Add("SetField", "bool");
                s.Bind(write, "field", state, "field<bool>");
                s.Set(write, "value", value);
                s.Op(operation, write);
                s.Exit(after, write, "next");
            }
        });

        Same(s =>
        {
            if (s.Arg(0) is not { } type || Holder(s, s.Node) is not { } field)
            {
                s.Fail("its value's type cannot be kept in a field here");
                return;
            }
            string read = s.Add("GetField", type);
            s.Bind(read, "field", field, $"field<{type}>");
            s.Out("", read, "result");
        }, "DataModelValueFieldStore", "DataModelObjectFieldStore");

        On("DataModelObjectRefStore", s =>
        {
            // a list isn't a world object a synced ref can hold, the graph keeps it itself
            if (KeepsList(s.Node) is { } list)
            {
                string kept = s.Add("StoredValue", list);
                s.Out("", kept, "value");
                return;
            }
            if (ReferencedType(s) is not { } type || Holder(s, s.Node) is not { } reference)
            {
                s.Fail("its reference's type cannot be kept here");
                return;
            }
            string read = s.Add("ReferenceTarget", type);
            s.Bind(read, "reference", reference, "reference");
            s.Out("", read, "target");
        });

        // synced switch with set, reset and toggle, each writes the holder and exits by on set or on reset
        On("DataModelBooleanToggle", s =>
        {
            if (Holder(s, s.Node) is not { } field)
            {
                s.Fail("its value could not be kept");
                return;
            }
            string read = s.Add("GetField", "bool");
            s.Bind(read, "field", field, "field<bool>");
            s.Out("", read, "result");

            string WriteBool(bool value, string after)
            {
                string write = s.Add("SetField", "bool");
                s.Bind(write, "field", field, "field<bool>");
                s.Set(write, "value", value);
                s.Exit(after, write, "next");
                return write;
            }
            s.Op("Set", WriteBool(true, "OnSet"));
            s.Op("Reset", WriteBool(false, "OnReset"));
            string flip = s.Add("If");
            string current = s.Add("GetField", "bool");
            s.Bind(current, "field", field, "field<bool>");
            s.Wire(current, "result", flip, "condition");
            s.Op("Toggle", flip);
            s.Flow(flip, "true", WriteBool(false, "OnReset"));
            s.Flow(flip, "false", WriteBool(true, "OnSet"));
        });

        Same(s =>
        {
            var type = s.Node.Class == "StoredObject" ? ObjectType(s.Node.Args.Count > 0 ? s.Node.Args[0] : null) : s.Arg(0);
            if (type == null)
            {
                s.Fail("its value's type has no counterpart here");
                return;
            }
            string kept = s.Add("StoredValue", type);
            s.Out("", kept, "value");
        }, "StoredValue", "StoredObject");

        // only ever a write's target, the write reads through them
        Same(_ => { }, "FieldAsVariable", "ReferenceAsVariable");

        Same(s =>
        {
            var target = VariableOf(s, "Variable");
            var type = WrittenType(s);
            if ((target == null || type == null) && s.Lost("Variable"))
            {
                s.Problem("writes into something the package had already lost, so it always fails");
                s.OpThrough("", "OnFail");
                return;
            }
            if (target == null || type == null)
            {
                s.Fail("writes into something that did not come across");
                return;
            }
            var (write, reports) = Write(s, target, "Value", type);
            s.Op("", write);
            AfterWrite(s, write, reports, "OnWritten", "OnFail");
        }, "ValueWrite", "ObjectWrite", "ValueIndirectWrite", "ObjectIndirectWrite");

        Same(s =>
        {
            var target = VariableOf(s, "Variable");
            var type = WrittenType(s);
            if (target == null || type == null)
            {
                s.Fail("writes into something that did not come across");
                return;
            }
            var (set, setReports) = Write(s, target, "SetValue", type);
            s.Op("Set", set);
            AfterWrite(s, set, setReports, "OnSet", "OnFail");
            var (reset, resetReports) = Write(s, target, "ResetValue", type);
            s.Op("Reset", reset);
            AfterWrite(s, reset, resetReports, "OnReset", "OnFail");
        }, "ValueWriteLatch", "ObjectWriteLatch", "ValueIndirectWriteLatch", "ObjectIndirectWriteLatch");
    }

    // hooks field, its target input through sources and globals, else what its link held when saved
    private static IWorldElement? Hooked(PackageNodeScope s)
    {
        string? id = s.Node.Ref("Target");
        for (int depth = 0; depth < 16 && id != null; depth++)
        {
            if (!s.Index.TryNode(id, out var node, out _))
                return s.Index.World(id);
            id = node.Class switch
            {
                "GlobalReference" => node.Ref("Reference"),
                "ElementSource" or "ObjectRelay" => node.Ref(node.Class == "ObjectRelay" ? "Input" : "Source"),
                _ => null,
            };
        }
        return s.Index.World(s.Helper("+Proxy")?.Ref("Drive"));
    }

    // synced stores field, a holder on the scripts slot seeded with the packages stored value, made once per store
    private static IWorldElement? Holder(PackageNodeScope s, PackageNode store)
    {
        if (s.Writer.Holders.TryGetValue(store, out var made))
            return made;
        var proxy = s.Index.Helper(store, "+Store");
        bool reference = store.Class == "DataModelObjectRefStore";
        string? type = store.Class == "DataModelBooleanToggle" ? "bool"
            : reference ? ObjectType(store.Args.Count > 0 ? store.Args[0] : null)
            : store.Arg(0);
        if (type == null || !ScriptTypes.TryGet(type, out var scriptType))
            return null;

        Component holder;
        try
        {
            var open = reference ? typeof(ReferenceHolder<>) : typeof(ValueHolder<>);
            holder = s.Home.AttachComponent(open.MakeGenericType(scriptType.ClrType));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
        IWorldElement? member;
        if (reference)
        {
            member = PackageNodeIndex.MemberOf(holder, "Reference", -1);
            if (member is ISyncRef syncRef && proxy != null && s.Index.World(proxy.Ref("Target")) is { } target)
                syncRef.TrySet(type == "slot" && target is Component component ? component.Slot : target);
        }
        else
        {
            if (proxy != null)
                PackageMemberMapper.Apply(holder, proxy.Data, (_, _) => { }, (_, _, _) => { }, _ => null);
            member = PackageNodeIndex.MemberOf(holder, "Value", -1);
        }
        if (member != null)
            s.Writer.Holders[store] = member;
        return member;
    }

    private static string? FieldType(IWorldElement element)
    {
        foreach (var face in element.GetType().GetInterfaces())
        {
            if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IField<>)
                && ScriptTypes.TryGet(face.GetGenericArguments()[0], out var type))
                return type.Name;
        }
        return null;
    }

    // write target, from the member that names it
    private static Variable? VariableOf(PackageNodeScope s, string member)
    {
        if (!s.Index.TryNode(s.Node.Ref(member), out var target, out _))
            return s.WorldOf(member) is { } world ? world is ISyncRef ? new ReferenceVar(world) : new FieldVar(world) : null;
        switch (target.Class)
        {
            case "DataModelValueFieldStore":
            case "DataModelObjectFieldStore":
            case "DataModelBooleanToggle":
                return Holder(s, target) is { } field ? new FieldVar(field) : null;
            case "DataModelObjectRefStore":
                if (KeepsList(target) != null)
                    return s.Writer.Main.TryGetValue(target, out var list) ? new StoredVar(list) : null;
                return Holder(s, target) is { } reference ? new ReferenceVar(reference) : null;
            case "StoredValue":
            case "StoredObject":
                return s.Writer.Main.TryGetValue(target, out var kept) ? new StoredVar(kept) : null;
            case "ValueSource":
            case "ObjectValueSource":
                return (WorldOf(s.Index, target, "Source") ?? InGraphHolder(s, GlobalTarget(s.Index, target, "Source"))) is { } source
                    ? new FieldVar(source) : null;
            case "ReferenceSource":
                return (WorldOf(s.Index, target, "Source") ?? InGraphHolder(s, GlobalTarget(s.Index, target, "Source"))) is { } held
                    ? new ReferenceVar(held) : null;
            case "FieldAsVariable":
                return new FieldFrom(target, "Field");
            case "ReferenceAsVariable":
                return new ReferenceFrom(target, "Reference");
        }
        return null;
    }

    // world object another node's member points at, through a global reference node if it names one
    private static IWorldElement? WorldOf(PackageNodeIndex index, PackageNode node, string member)
    {
        string? id = node.Ref(member);
        if (index.TryNode(id, out var global, out _))
            return global.Class.StartsWith("GlobalReference", StringComparison.Ordinal) ? index.World(global.Ref("Reference")) : null;
        return index.World(id);
    }

    // id a node member names, through the global reference holding it
    private static string? GlobalTarget(PackageNodeIndex index, PackageNode node, string member)
    {
        string? id = node.Ref(member);
        if (index.TryNode(id, out var global, out _) && global.Class.StartsWith("GlobalReference", StringComparison.Ordinal))
            return global.Ref("Reference");
        return id;
    }

    // in-graph member named as a field. a stores value is the stores holder, a constants value written into or
    // read as a field is a holder seeded with the constant
    public static IWorldElement? InGraphHolder(PackageNodeScope s, string? id)
    {
        if (!s.Index.TryNode(id, out var node, out var member))
            return null;
        if (node.Class.EndsWith("+Store", StringComparison.Ordinal) && node.Ref("Node") is { } served
            && s.Index.Nodes.TryGetValue(served, out var store))
            return Holder(s, store);
        if (node.Class is "ValueInput" or "ValueObjectInput" && member == "Value")
            return ConstantHolder(s, node);
        return null;
    }

    // made once per constant
    private static IWorldElement? ConstantHolder(PackageNodeScope s, PackageNode constant)
    {
        if (s.Writer.Holders.TryGetValue(constant, out var made))
            return made;
        if (constant.Arg(0) is not { } type || !ScriptTypes.TryGet(type, out var scriptType))
            return null;
        Component holder;
        try
        {
            holder = s.Home.AttachComponent(typeof(ValueHolder<>).MakeGenericType(scriptType.ClrType));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
        PackageMemberMapper.Apply(holder, constant.Data, (_, _) => { }, (_, _, _) => { }, _ => null);
        var member = PackageNodeIndex.MemberOf(holder, "Value", -1);
        if (member != null)
            s.Writer.Holders[constant] = member;
        return member;
    }

    // true if something in the graph names a constant's value as a field, to write or read live
    private static bool NamedAsField(PackageNodeScope s, PackageNode constant)
        => constant.Data.TryGetNode("Value") is Persistence.DataTreeDictionary member
            && (member.TryGetNode("ID") as Persistence.DataTreeValue)?.Value is string id && s.Index.Read.Contains(id);

    // write value type = last generic arg, the first is the context when there are two
    private static string? WrittenType(PackageNodeScope s)
    {
        if (s.Node.Args.Count == 0)
            return null;
        string arg = s.Node.Args[^1];
        return s.Node.Class.StartsWith("Object", StringComparison.Ordinal) ? ObjectType(arg) : PackageNode.OurType(arg);
    }

    // list type a ref store keeps, null for a world object store
    private static string? KeepsList(PackageNode store)
        => store.Class == "DataModelObjectRefStore" && store.Args.Count > 0 && ObjectType(store.Args[^1]) is { } type
            && type.StartsWith("list<", StringComparison.Ordinal) ? type : null;

    // our handle type for a package object type, where a script can hold one
    private static string? ObjectType(string? their) => their switch
    {
        null => null,
        "IGrabbable" or "IPlayable" or "IAvatarAnchor" or "AvatarAnchor" => "slot",
        _ => PackageNode.OurType(their),
    };

    private static (string Node, bool Reports) Write(PackageNodeScope s, Variable target, string valueInput, string type)
    {
        switch (target)
        {
            case FieldVar field:
                {
                    type = FieldType(field.Field) ?? type;
                    string write = s.Add("SetField", type);
                    s.Bind(write, "field", field.Field, $"field<{type}>");
                    if (UvPair(field.Field) is { } uv)
                        UvInto(s, uv, valueInput, write, "value");
                    else
                        s.In(valueInput, write, "value");
                    return (write, true);
                }
            case FieldFrom from:
                {
                    string write = s.Add("SetField", type);
                    s.InFrom(from.Node, from.Input, write, "field");
                    s.In(valueInput, write, "value");
                    return (write, true);
                }
            case ReferenceVar reference:
                {
                    string write = s.Add("SetReferenceTarget", type);
                    s.Bind(write, "reference", reference.Reference, "reference");
                    s.In(valueInput, write, "target");
                    return (write, true);
                }
            case ReferenceFrom from:
                {
                    string write = s.Add("SetReferenceTarget", type);
                    s.InFrom(from.Node, from.Input, write, "reference");
                    s.In(valueInput, write, "target");
                    return (write, true);
                }
            case StoredVar stored:
                {
                    string write = s.Add("WriteValue", type);
                    s.Set(write, "var", stored.OurNode);
                    s.In(valueInput, write, "value");
                    return (write, false);
                }
        }
        throw new InvalidOperationException("no write for " + target);
    }

    // V offsets use 1 - scale - offset so scale drives must update the converted offset too - xlinka
    private sealed record UvTarget(bool IsOffset, IWorldElement Scale, IWorldElement Offset);

    private static UvTarget? UvPair(IWorldElement field)
    {
        if (field is not Sync<Lumora.Core.Math.float2> || field is not Networking.Sync.SyncElement { Parent: Component owner })
            return null;
        string? name = null;
        for (int i = 0; i < owner.SyncMemberCount && name == null; i++)
        {
            if (ReferenceEquals(owner.GetSyncMember(i), field))
                name = owner.GetSyncMemberName(i);
        }
        // a fan-out passing the value through, if everything it drives is a flipped offset flip the value first
        // against the first targets scale. the package fans one value out to transforms of one size
        if (name == "Value" && owner is ValueFanOut<Lumora.Core.Math.float2> fan)
        {
            UvTarget? first = null;
            foreach (var drive in fan.Targets)
            {
                if (drive?.Field is not IWorldElement target)
                    continue;
                if (UvPair(target) is not { IsOffset: true } turned)
                    return null;
                first ??= turned;
            }
            return first == null ? null : new UvTarget(true, first.Scale, field);
        }
        if (name == null || !PackageMemberMapper.FlippedUvPair(owner, name, out var scaleName, out var offsetName))
            return null;
        IWorldElement? scale = null, offset = null;
        for (int i = 0; i < owner.SyncMemberCount; i++)
        {
            string member = owner.GetSyncMemberName(i);
            if (member == scaleName)
                scale = owner.GetSyncMember(i) as IWorldElement;
            else if (member == offsetName)
                offset = owner.GetSyncMember(i) as IWorldElement;
        }
        return scale is Sync<Lumora.Core.Math.float2> && offset is Sync<Lumora.Core.Math.float2> ? new UvTarget(name == offsetName, scale, offset) : null;
    }

    // package input into our port, flipped when it's an offset
    private static void UvInto(PackageNodeScope s, UvTarget uv, string theirInput, string node, string port)
    {
        if (!uv.IsOffset)
        {
            s.In(theirInput, node, port);
            return;
        }
        string value = s.Add("SplitVector", "float2");
        s.In(theirInput, value, "vector");
        string scale = s.Add("GetField", "float2");
        s.Bind(scale, "field", uv.Scale, "field<float2>");
        string scaleParts = s.Add("SplitVector", "float2");
        s.Wire(scale, "result", scaleParts, "vector");
        string rest = s.Add("Subtract", "float,float");
        s.Set(rest, "a", 1d);
        s.Wire(scaleParts, "y", rest, "b");
        string y = s.Add("Subtract", "float,float");
        s.Wire(rest, "result", y, "a");
        s.Wire(value, "y", y, "b");
        string made = s.Add("MakeVector", "float,float");
        s.Wire(value, "x", made, "x");
        s.Wire(y, "result", made, "y");
        s.Wire(made, "vector", node, port);
    }

    // scale-only drive, keep the packages stored offset as the scale moves unless the package drives that offset itself
    private static void KeepOffset(PackageNodeScope s, UvTarget uv, string theirInput)
    {
        if (uv.Offset is not Sync<Lumora.Core.Math.float2> offset || uv.Scale is not Sync<Lumora.Core.Math.float2> scaleNow || offset.IsDriven)
            return;
        foreach (var helpers in s.Index.Helpers.Values)
        {
            foreach (var helper in helpers)
            {
                if (ReferenceEquals(s.Index.World(helper.Ref("Drive")), uv.Offset))
                    return;
            }
        }
        // package's original offset, from the flipped one and the scale it was flipped against
        float stored = 1f - scaleNow.Value.y - offset.Value.y;
        string drive = s.Add("DriveField", "float2");
        s.Bind(drive, "field", uv.Offset, "field<float2>");
        string scale = s.Add("SplitVector", "float2");
        s.In(theirInput, scale, "vector");
        string rest = s.Add("Subtract", "float,float");
        s.Set(rest, "a", 1d);
        s.Wire(scale, "y", rest, "b");
        string y = s.Add("Subtract", "float,float");
        s.Wire(rest, "result", y, "a");
        s.Set(y, "b", (double)stored);
        string made = s.Add("MakeVector", "float,float");
        s.Set(made, "x", (double)offset.Value.x);
        s.Wire(y, "result", made, "y");
        s.Wire(made, "vector", drive, "value");
    }

    // exits by done, or by fail when the write failed. a field or ref write fails exactly when it isn't taken
    // a stored value write can't fail, so fail never fires there
    private static void AfterWrite(PackageNodeScope s, string write, bool reports, string done, string fail)
    {
        s.Exit(done, write, ActionNode.NextExit);
        if (reports && s.Wired(fail))
            s.Exit(fail, write, ActionNode.FailedExit);
    }
}
