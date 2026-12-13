// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// a package type value goes about as our name for the type: a component's as the browser shows it, a controller's as
// its profile calls it. type names the package wrote into the graph as text turn into ours where one is compared with
// a type's name, else the comparison could never match -xlinka
internal static partial class PackageNodeTable
{
    // their controller kinds by our profile's name for the same controller
    private static readonly Dictionary<string, string> ControllerKinds = new(StringComparer.Ordinal)
    {
        ["IndexController"] = "index_controller",
        ["TouchController"] = "touch_controller",
        ["ViveController"] = "vive_controller",
        ["CosmosController"] = "vive_cosmos_controller",
        ["HPReverbController"] = "mixed_reality_controller",
        ["WindowsMRController"] = "motion_controller",
    };

    private static void TypeNames()
    {
        On("TypeObjectInput", s => s.OutConstant("", OurTypeName(s.Index.TypeName(s.Node.Value("Type")))));

        // a locomotion or view is only asked about through the kind checks, which look through this
        On("GetType", s =>
        {
            if (KindSubject(Underneath(s, s.Node.Ref("Object"))))
                return;
            if (Carried(s, "Object") is { } carried && ScriptTypes.TryGet(carried, out var type) && type.IsHandle
                && typeof(Component).IsAssignableFrom(type.ClrType))
            {
                string name = s.Add("ComponentTypeName");
                s.In("Object", name, "component");
                s.Out("", name, "type");
                return;
            }
            if (s.IsRead(""))
                s.Fail("reads the type of something that has no type name here");
        });

        // our names already read the way this shows them, ValueVariable<float>, other brackets swap in
        On("NiceTypeName", s =>
        {
            if (!s.Wired("OpenSymbol") && !s.Wired("CloseSymbol"))
            {
                s.OutThrough("", "Type");
                return;
            }
            string open = s.Add("Replace");
            s.In("Type", open, "text");
            s.Set(open, "find", "<");
            s.In("OpenSymbol", open, "with", "<");
            string close = s.Add("Replace");
            s.Wire(open, "result", close, "text");
            s.Set(close, "find", ">");
            s.In("CloseSymbol", close, "with", ">");
            s.Out("", close, "result");
        });

        if (TryGet("ValueObjectInput", out var constant))
        {
            On("ValueObjectInput", s =>
            {
                if (s.Node.Value("Value") is string text && ComparedWithTypeName(s.Index, s.Node.Id))
                    s.OutConstant("", OurTypeName(text));
                else
                    constant(s);
            });
        }
    }

    // "Name.Space.ViveController" or "ViveController" to ours, a name with no counterpart stays its short self
    private static string? OurTypeName(string? their)
    {
        if (string.IsNullOrEmpty(their))
            return their;
        int generic = their.IndexOfAny(new[] { '<', '`', '[' });
        int dot = (generic >= 0 ? their[..generic] : their).LastIndexOf('.');
        string name = dot >= 0 ? their[(dot + 1)..] : their;
        if (ControllerKinds.TryGetValue(name, out var controller))
            return controller;
        if (generic < 0 && PackageTypeMap.Resolve(name).Target is { ContainsGenericParameters: false } target
            && typeof(Component).IsAssignableFrom(target))
            return ComponentLibrary.DisplayName(target);
        return name;
    }

    // what the cast in front of an object input carried, as our type
    private static string? Carried(PackageNodeScope s, string input)
    {
        var feeder = s.Feeder(input);
        if (feeder?.Class is not ("ObjectCast" or "ValueToObjectCast") || feeder.Args.Count == 0)
            return null;
        return feeder.Class == "ValueToObjectCast" ? PackageNode.OurType(feeder.Args[0]) : ObjectType(feeder.Args[0]);
    }

    // true for a text constant matched against a type's name, the constant then names the type their way
    private static bool ComparedWithTypeName(PackageNodeIndex index, string constant)
    {
        foreach (var reader in ReadersOf(index, constant))
        {
            if (reader.Class is not ("IndexOfFirstObjectMatch" or "ObjectEquals" or "ObjectNotEquals"))
                continue;
            foreach (var other in PackageNodeIndex.References(reader))
            {
                if (!string.Equals(other, constant, StringComparison.OrdinalIgnoreCase) && TypeText(index, other))
                    return true;
            }
        }
        return false;
    }

    // a type turned into text, through relays and casts
    private static bool TypeText(PackageNodeIndex index, string? id)
    {
        for (int depth = 0; depth < 16 && index.TryNode(id, out var node, out _); depth++)
        {
            switch (node.Class)
            {
                case "NiceTypeName":
                    return true;
                case "ToString_object":
                    return index.TryNode(node.Ref("Object"), out var cast, out _) && cast.Class == "ObjectCast"
                        && cast.Args.Count > 0 && cast.Args[0] == "Type";
                case "ObjectRelay" or "ObjectCast":
                    id = node.Ref("Input");
                    break;
                default:
                    return false;
            }
        }
        return false;
    }
}
