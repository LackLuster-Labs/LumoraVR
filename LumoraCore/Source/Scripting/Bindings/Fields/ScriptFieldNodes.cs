// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// drives start holding the fields value, an open graph runs as is and an empty drive zeroes the field straight away -xlinka
public static class ScriptFieldNodes
{
    public static readonly LocaleText DriveLabel = LocaleText.Keyed("Loom.Tool.Drive", "Drive");
    public static readonly LocaleText WriteLabel = LocaleText.Keyed("Loom.Tool.Write", "Write");
    public static readonly LocaleText ReadLabel = LocaleText.Keyed("Loom.Tool.Read", "Read");
    public static readonly LocaleText ReferenceLabel = LocaleText.Keyed("Loom.Tool.Reference", "Reference");

    // metres at the card's own size, between a field card and the one it would have landed on
    private const float CardGap = 0.025f;

    private static readonly ScriptFieldNodeKind[] Order =
        { ScriptFieldNodeKind.Drive, ScriptFieldNodeKind.Write, ScriptFieldNodeKind.Read, ScriptFieldNodeKind.Reference };

    public static string Label(ScriptFieldNodeKind kind) => (kind switch
    {
        ScriptFieldNodeKind.Drive => DriveLabel,
        ScriptFieldNodeKind.Write => WriteLabel,
        ScriptFieldNodeKind.Read => ReadLabel,
        _ => ReferenceLabel,
    }).Resolve();

    // a shader property row hands over the property, a picture one is driven and read through its texture
    // reference like any other texture field
    public static IWorldElement? Backing(IWorldElement? member)
        => member is Components.Assets.ShaderUniformParam { IsDestroyed: false } param && param.ArraySize.Value <= 0
            ? param.Type.Value switch
            {
                Lumora.Core.Assets.ShaderUniformType.Texture2D => param.Texture,
                Lumora.Core.Assets.ShaderUniformType.TextureCube => param.Cubemap,
                _ => member,
            }
            : member;

    // the list a card stands for, a shader array or a bigger matrix is its entries as a list of float4
    public static ISyncList? ListOf(IWorldElement? member)
    {
        if (member is not Components.Assets.ShaderUniformParam { IsDestroyed: false } param)
            return member as ISyncList;
        var type = param.Type.Value;
        if (type == Lumora.Core.Assets.ShaderUniformType.Texture2D)
            return param.ArraySize.Value > 0 ? param.Textures : null;
        if (type == Lumora.Core.Assets.ShaderUniformType.TextureCube)
            return null;
        return param.ArraySize.Value > 0 || Lumora.Core.Assets.ShaderUniformShape.Columns(type) > 0 ? param.Elements : null;
    }

    public static List<ScriptFieldNodeKind> Offers(IWorldElement? member)
    {
        member = Backing(member);
        var offers = new List<ScriptFieldNodeKind>();
        if (member is Slot or Component)
        {
            if (member is Worker { IsDestroyed: false, IsLocalElement: false } && NodeFor(member, ScriptFieldNodeKind.Reference) is { } held
                && Resolves(held.Type, held.Signature))
                offers.Add(ScriptFieldNodeKind.Reference);
            return offers;
        }
        if (member is not SyncElement { IsDestroyed: false, IsLocalElement: false } || FieldOf(member) == null)
            return offers;
        foreach (var kind in Order)
        {
            if (NodeFor(member, kind) is { } made && Resolves(made.Type, made.Signature))
                offers.Add(kind);
        }
        return offers;
    }

    public static (string Type, string Signature)? NodeFor(IWorldElement member, ScriptFieldNodeKind kind)
    {
        member = Backing(member)!;
        if (member is Slot or Component)
            return kind == ScriptFieldNodeKind.Reference && HandleFor(member.GetType()) is { } own ? ("Constant", own.Name) : null;
        if (member is ISyncRef reference)
        {
            if (kind == ScriptFieldNodeKind.Reference)
                return ("Constant", "reference");
            if (TargetHandle(reference) is not { } handle)
                return null;
            return kind switch
            {
                ScriptFieldNodeKind.Drive => ("DriveReference", handle.Name),
                ScriptFieldNodeKind.Write => ("SetReferenceTarget", handle.Name),
                _ => ("ReferenceTarget", handle.Name),
            };
        }
        if (FieldOf(member) is not { } field)
            return null;
        if (!ScriptTypes.TryGet(field.ValueType, out var type))
            return kind == ScriptFieldNodeKind.Reference ? ("Constant", "anyfield") : null;
        return kind switch
        {
            ScriptFieldNodeKind.Drive => ("DriveField", type.Name),
            ScriptFieldNodeKind.Write => ("SetField", type.Name),
            ScriptFieldNodeKind.Read => ("GetField", type.Name),
            _ => ("Constant", $"field<{type.Name}>"),
        };
    }

    // port the spawned node takes the member on
    public static string TargetPort(IWorldElement member, ScriptFieldNodeKind kind)
        => kind == ScriptFieldNodeKind.Reference ? "value" : Backing(member) is ISyncRef ? "reference" : "field";

    public static ScriptGraphNode? Spawn(World world, IWorldElement member, ScriptFieldNodeKind kind, Math.float3 point, Math.float3 facing,
        NodeBoard? near, out string? error, float size = 1f, Math.floatQ? turn = null)
    {
        error = null;
        member = Backing(member)!;
        if (member == null || member.IsDestroyed)
        {
            error = "that field is gone";
            return null;
        }
        if (NodeFor(member, kind) is not { } made)
        {
            error = "nothing to make from that field";
            return null;
        }
        if (kind is ScriptFieldNodeKind.Drive or ScriptFieldNodeKind.Write && member is SyncElement element && !element.IsWriteAllowed())
        {
            error = "you may not change that field";
            return null;
        }

        var placed = ScriptGraphEditing.PlaceNode(world, made.Type, made.Signature, point, facing, out error, GraphKind.Script, near, size, turn: turn);
        if (placed == null)
            return null;
        Point(placed, member, kind);
        if (near is { IsDestroyed: false })
            StandClear(near, placed);
        return placed;
    }

    // METHOD CARDS
    // a card off a method row makes one Call Method bound to the component with the method typed in, its ports the
    // method's own, one typed input per box named like it -xlinka

    public static string CallLabel(string method) => LocaleText.Keyed("Loom.Tool.Call", "Call {0}", method).Resolve();

    private static readonly LocaleText CallGone = LocaleText.Keyed("Loom.Tool.CallGone", "That component is gone");
    private static readonly LocaleText CallNone = LocaleText.Keyed("Loom.Tool.CallNone", "Nothing there a graph can call");

    // the component and method a method card stands for, null for any other card
    public static (Component Component, string Method)? CallOf(ReferenceGrip? card)
    {
        if (card is not { IsDestroyed: false } || string.IsNullOrEmpty(card.Method.Value)
            || card.Target.Target is not Component { IsDestroyed: false, IsLocalElement: false } component)
            return null;
        return ScriptComponents.Methods(component, card.Method.Value).Length > 0 ? (component, card.Method.Value) : null;
    }

    public static ScriptGraphNode? SpawnCall(World world, Component component, string method, Math.float3 point, Math.float3 facing,
        NodeBoard? near, out string? error, float size = 1f, Math.floatQ? turn = null)
    {
        error = null;
        if (component == null || component.IsDestroyed)
        {
            error = CallGone.Resolve();
            return null;
        }
        var overloads = ScriptComponents.Methods(component, method);
        if (overloads.Length == 0)
        {
            error = CallNone.Resolve();
            return null;
        }
        var parameters = overloads[0].GetParameters();
        var names = new string[parameters.Length];
        var ports = new System.Text.StringBuilder();
        var taken = new HashSet<string>(StringComparer.Ordinal) { NodeRegistry.MethodComponentPort, NodeRegistry.MethodNamePort };
        for (int i = 0; i < parameters.Length; i++)
        {
            if (ScriptMethodCalls.PortType(parameters[i].ParameterType) is not { } type)
            {
                error = CallNone.Resolve();
                return null;
            }
            names[i] = PortName(parameters[i].Name, i, taken);
            ports.Append(i > 0 ? "," : "").Append(names[i]).Append(':').Append(type);
        }
        var placed = ScriptGraphEditing.PlaceNode(world, nameof(CallComponentMethod), ports.ToString(), point, facing, out error, GraphKind.Script, near, size,
            turn: turn);
        if (placed == null)
            return null;
        placed.SetReference(NodeRegistry.MethodComponentPort, component);
        placed.SetValue(NodeRegistry.MethodNamePort, GraphValue.Of(method));
        for (int i = 0; i < parameters.Length; i++)
        {
            if (ArgumentDefault(parameters[i]) is { } value)
                placed.SetValue(names[i], value);
        }
        if (near is { IsDestroyed: false })
            StandClear(near, placed);
        return placed;
    }

    // a parameter's own name where it is a usable port name, else arg and its place
    private static string PortName(string? name, int index, HashSet<string> taken)
    {
        string port = name != null && NodePort.IsValidName(name) && !FunctionSignature.IsReserved(name) && !taken.Contains(name)
            ? name : "arg" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        while (!taken.Add(port))
            port += "_";
        return port;
    }

    // the methods own default where it has one, so an unwired argument does what the empty button box would
    private static GraphValue? ArgumentDefault(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        object? value = parameter.HasDefaultValue ? parameter.DefaultValue : null;
        if (type.IsEnum)
            return GraphValue.Of((value ?? (Enum.GetValues(type) is { Length: > 0 } all ? all.GetValue(0) : null))?.ToString() ?? "");
        if (value == null)
            return null;
        if (value is bool flag)
            return GraphValue.Of(flag);
        if (value is string text)
            return GraphValue.Of(text);
        return Number(value) is double number && double.IsFinite(number) ? GraphValue.Of(number) : null;
    }

    // LIST CARDS
    // a card off a list rows dot makes the World/Lists nodes bound to that list, typed by what its entries hold.
    // a list of entries made of several fields only gets the counting ones -xlinka

    private static readonly ScriptListNodeKind[] ListOrder =
    {
        ScriptListNodeKind.Write, ScriptListNodeKind.Read, ScriptListNodeKind.Add, ScriptListNodeKind.InsertAt, ScriptListNodeKind.SetAt,
        ScriptListNodeKind.RemoveAt, ScriptListNodeKind.Remove, ScriptListNodeKind.RemoveAll, ScriptListNodeKind.Clear, ScriptListNodeKind.GetAt,
        ScriptListNodeKind.IndexOf, ScriptListNodeKind.Contains, ScriptListNodeKind.Count, ScriptListNodeKind.IsEmpty, ScriptListNodeKind.Reference,
    };

    private static readonly LocaleText ListGone = "Loom.Tool.List.Gone".AsLocale("that list is gone");
    private static readonly LocaleText ListNothing = "Loom.Tool.List.Nothing".AsLocale("nothing to make from that list");
    private static readonly LocaleText ListLocked = "Loom.Tool.List.Locked".AsLocale("you may not change that list");

    public static string ListLabel(ScriptListNodeKind kind) => (kind switch
    {
        ScriptListNodeKind.Write => "Loom.Tool.List.Write".AsLocale("Write List"),
        ScriptListNodeKind.Read => "Loom.Tool.List.Read".AsLocale("Read List"),
        ScriptListNodeKind.Add => "Loom.Tool.List.Add".AsLocale("Add"),
        ScriptListNodeKind.InsertAt => "Loom.Tool.List.InsertAt".AsLocale("Insert At"),
        ScriptListNodeKind.SetAt => "Loom.Tool.List.SetAt".AsLocale("Set At"),
        ScriptListNodeKind.RemoveAt => "Loom.Tool.List.RemoveAt".AsLocale("Remove At"),
        ScriptListNodeKind.Remove => "Loom.Tool.List.Remove".AsLocale("Remove"),
        ScriptListNodeKind.RemoveAll => "Loom.Tool.List.RemoveAll".AsLocale("Remove All"),
        ScriptListNodeKind.Clear => "Loom.Tool.List.Clear".AsLocale("Clear"),
        ScriptListNodeKind.GetAt => "Loom.Tool.List.GetAt".AsLocale("Get At"),
        ScriptListNodeKind.IndexOf => "Loom.Tool.List.IndexOf".AsLocale("Index Of"),
        ScriptListNodeKind.Contains => "Loom.Tool.List.Contains".AsLocale("Contains"),
        ScriptListNodeKind.Count => "Loom.Tool.List.Count".AsLocale("Count"),
        ScriptListNodeKind.IsEmpty => "Loom.Tool.List.IsEmpty".AsLocale("Is Empty"),
        _ => ReferenceLabel,
    }).Resolve();

    public static string ListChangeLabel => "Loom.Tool.List.Change".AsLocale("Change").Resolve();

    public static string ListLookUpLabel => "Loom.Tool.List.LookUp".AsLocale("Look Up").Resolve();

    public static bool ListChanges(ScriptListNodeKind kind)
        => kind is ScriptListNodeKind.Add or ScriptListNodeKind.InsertAt or ScriptListNodeKind.SetAt or ScriptListNodeKind.RemoveAt
            or ScriptListNodeKind.Remove or ScriptListNodeKind.RemoveAll or ScriptListNodeKind.Clear;

    public static bool ListLooksUp(ScriptListNodeKind kind)
        => kind is ScriptListNodeKind.GetAt or ScriptListNodeKind.IndexOf or ScriptListNodeKind.Contains or ScriptListNodeKind.Count
            or ScriptListNodeKind.IsEmpty;

    public static List<ScriptListNodeKind> ListOffers(IWorldElement? member)
    {
        var offers = new List<ScriptListNodeKind>();
        if (member is not ISyncList list || member is not SyncElement { IsDestroyed: false, IsLocalElement: false })
            return offers;
        foreach (var kind in ListOrder)
        {
            if (ListNodeFor(list, kind) is { } made && Resolves(made.Type, made.Signature))
                offers.Add(kind);
        }
        return offers;
    }

    public static (string Type, string? Signature)? ListNodeFor(ISyncList list, ScriptListNodeKind kind)
    {
        switch (kind)
        {
            case ScriptListNodeKind.Reference:
                return ("Constant", "syncList");
            case ScriptListNodeKind.Count:
                return (nameof(SyncListCount), null);
            case ScriptListNodeKind.IsEmpty:
                return (nameof(SyncListIsEmpty), null);
        }
        if (!ScriptSyncLists.Takes(list))
            return null;
        if (kind == ScriptListNodeKind.RemoveAt)
            return (nameof(SyncListRemoveAt), null);
        if (kind == ScriptListNodeKind.Clear)
            return (nameof(SyncListClear), null);
        if (ScriptSyncLists.ItemType(list) is not { } item)
            return null;
        string? type = kind switch
        {
            ScriptListNodeKind.Write => "WriteSyncList",
            ScriptListNodeKind.Read => "ReadSyncList",
            ScriptListNodeKind.Add => "SyncListAdd",
            ScriptListNodeKind.InsertAt => "SyncListInsertAt",
            ScriptListNodeKind.SetAt => "SyncListSetAt",
            ScriptListNodeKind.Remove => "SyncListRemove",
            ScriptListNodeKind.RemoveAll => "SyncListRemoveAll",
            ScriptListNodeKind.GetAt => "SyncListGetAt",
            ScriptListNodeKind.IndexOf => "SyncListIndexOf",
            ScriptListNodeKind.Contains => "SyncListContains",
            _ => null,
        };
        return type == null ? null : (type, item.Name);
    }

    // near nodes being worked on it joins them, like a field node
    public static ScriptGraphNode? SpawnList(World world, ISyncList list, ScriptListNodeKind kind, Math.float3 point, Math.float3 facing,
        NodeBoard? near, out string? error, float size = 1f, Math.floatQ? turn = null)
    {
        error = null;
        if (list is not SyncElement { IsDestroyed: false } element)
        {
            error = ListGone.Resolve();
            return null;
        }
        if (ListNodeFor(list, kind) is not { } made)
        {
            error = ListNothing.Resolve();
            return null;
        }
        if ((kind == ScriptListNodeKind.Write || ListChanges(kind)) && !element.IsWriteAllowed())
        {
            error = ListLocked.Resolve();
            return null;
        }
        var placed = ScriptGraphEditing.PlaceNode(world, made.Type, made.Signature, point, facing, out error, GraphKind.Script, near, size, turn: turn);
        if (placed == null)
            return null;
        placed.SetReference(kind == ScriptListNodeKind.Reference ? "value" : "list", element);
        if (near is { IsDestroyed: false })
            StandClear(near, placed);
        return placed;
    }

    // a card spawned on top of another goes below it, so several from one spot stack in a column, not a pile
    private static void StandClear(NodeBoard near, ScriptGraphNode node)
    {
        var slot = node.Slot;
        foreach (var other in near.NodeList)
        {
            if (!ReferenceEquals(other, node) && other.Slot is { IsDestroyed: false } first)
            {
                slot.GlobalRotation = first.GlobalRotation;
                break;
            }
        }
        var layout = ScriptCardLayout.For(node, 0);
        float width = layout.Width * ScriptEditorStyle.CardScale;
        float height = layout.Height * ScriptEditorStyle.CardScale;
        float gap = CardGap;
        for (int tries = 0; tries < 32; tries++)
        {
            bool moved = false;
            foreach (var other in near.NodeList)
            {
                if (ReferenceEquals(other, node) || other.Slot is not { IsDestroyed: false } at)
                    continue;
                var corner = slot.GlobalPointToLocal(at.GlobalPosition);
                var size = near.View?.CardOf(other)?.Layout ?? ScriptCardLayout.For(other, 0);
                float otherWidth = size.Width * ScriptEditorStyle.CardScale;
                float otherHeight = size.Height * ScriptEditorStyle.CardScale;
                if (0f < corner.x + otherWidth && width > corner.x && 0f > corner.y - otherHeight && -height < corner.y)
                {
                    slot.GlobalPosition = slot.LocalPointToGlobal(new Math.float3(0f, corner.y - otherHeight - gap, 0f));
                    moved = true;
                }
            }
            if (!moved)
                break;
        }
    }

    private static void Point(ScriptGraphNode node, IWorldElement member, ScriptFieldNodeKind kind)
    {
        node.SetReference(TargetPort(member, kind), member);
        if (kind is not (ScriptFieldNodeKind.Drive or ScriptFieldNodeKind.Write))
            return;
        if (member is ISyncRef reference)
        {
            if (reference.Target is { IsDestroyed: false } target && TargetHandle(reference) is { } handle && handle.ClrType.IsInstanceOfType(target))
                node.SetReference("target", target);
            return;
        }
        if (FieldOf(member) is { } field && ScriptTypes.TryGet(field.ValueType, out var type) && ConstantOf(type, field.BoxedValue) is { } value)
            node.SetValue("value", value);
    }

    // value field, or a shader property as a field of its natural type off a material panel row
    private static IField? FieldOf(IWorldElement member)
        => member as IField ?? (member is Components.Assets.ShaderUniformParam param ? ShaderPropertyFields.Natural(param) : null);

    // handle type for a refs target, its held type or the nearest type scripts know
    public static ScriptType? TargetHandle(ISyncRef reference)
    {
        var held = reference.GetType().GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISyncRef<>))?.GetGenericArguments()[0];
        return held == null ? null : HandleFor(held);
    }

    // the type itself or the nearest type scripts know
    public static ScriptType? HandleFor(Type held)
    {
        if (ScriptTypes.TryGet(held, out var exact) && exact.IsHandle && exact != ScriptTypes.String)
            return exact;
        ScriptType? best = null;
        foreach (var known in ScriptTypes.Known)
        {
            if (!known.IsHandle || known == ScriptTypes.String || known.Family != null || !typeof(IWorldElement).IsAssignableFrom(known.ClrType)
                || !known.ClrType.IsAssignableFrom(held))
                continue;
            if (best == null || best.ClrType.IsAssignableFrom(known.ClrType))
                best = known;
        }
        return best;
    }

    // numbers, flags, text, enums by name, structs by their numbers in declaration order
    // null for anything else, the input stays at its default
    public static GraphValue? ConstantOf(ScriptType type, object? value)
    {
        if (value == null)
            return null;
        var clr = type.ClrType;
        if (clr.IsEnum)
            return clr.IsDefined(typeof(FlagsAttribute), false) ? null : GraphValue.Of(value.ToString() ?? string.Empty);
        switch (type.Kind)
        {
            case ScriptTypeKind.Bool:
                return value is bool flag ? GraphValue.Of(flag) : null;
            case ScriptTypeKind.Int:
            case ScriptTypeKind.Long:
            case ScriptTypeKind.Float:
            case ScriptTypeKind.Double:
                return Number(value) is double number && double.IsFinite(number) ? GraphValue.Of(number) : null;
            case ScriptTypeKind.Vector:
                var numbers = new List<double>();
                return Flatten(value, clr, numbers, 0) && numbers.All(double.IsFinite) ? GraphValue.Of(numbers.ToArray()) : null;
            case ScriptTypeKind.Coded:
                return clr.IsPrimitive && clr != typeof(char) && Number(value) is double coded ? GraphValue.Of(coded) : null;
        }
        return value is string text && type == ScriptTypes.String ? GraphValue.Of(text) : null;
    }

    // shortest float form so the card shows 0.2896, not the widened tail
    private static double? Number(object value)
    {
        try
        {
            if (value is float single)
                return double.Parse(single.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return value is bool flag ? (flag ? 1.0 : 0.0) : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            return null;
        }
    }

    // nested structs walked in declaration order, matching the lane layout
    private static bool Flatten(object value, Type type, List<double> into, int depth)
    {
        if (depth > 4)
            return false;
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(f => f.MetadataToken))
        {
            var inner = field.GetValue(value);
            if (inner == null)
                return false;
            if (field.FieldType.IsPrimitive)
            {
                if (Number(inner) is not double number)
                    return false;
                into.Add(number);
            }
            else if (field.FieldType.IsValueType && !field.FieldType.IsEnum)
            {
                if (!Flatten(inner, field.FieldType, into, depth + 1))
                    return false;
            }
            else
            {
                return false;
            }
        }
        return true;
    }

    private static bool Resolves(string type, string? signature)
    {
        var registry = ScriptEnvironment.Registry;
        // a retired node is never offered on a field or list -xlinka
        return registry.TryGetOffered(type, out var definition) && registry.TryResolve(definition, signature, out _, out _);
    }
}
