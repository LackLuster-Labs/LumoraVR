// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void Values()
    {
        // a constant the graph treats as a field gets a real field, so writes into it are what gets read
        Same(s =>
        {
            if (s.Node.Class != "GlobalValue" && NamedAsField(s, s.Node) && ConstantHolder(s, s.Node) is { } field
                && FieldType(field) is { } type)
            {
                string read = s.Add("GetField", type);
                s.Bind(read, "field", field, $"field<{type}>");
                s.Out("", read, "result");
                return;
            }
            s.OutConstant("", s.Node.Stored("Value"));
        }, "ValueInput", "ValueObjectInput", "GlobalValue");
        On("RefObjectInput", s => s.OutWorld("", s.Index.World(s.Node.Ref("Target"))));

        // global reference = the object it holds, unless a reference drive in the graph targets it, then it's the
        // drive's value, resolved at the read
        On("GlobalReference", s =>
        {
            if (s.Node.Has("Reference") && s.Node.Data.TryGetNode("Reference") is Persistence.DataTreeDictionary member
                && (member.TryGetNode("ID") as Persistence.DataTreeValue)?.Value is string memberId
                && s.Index.DriverOf(memberId) is { } proxy && proxy.Ref("Node") is { } driveId
                && s.Index.Nodes.TryGetValue(driveId, out var drive))
            {
                s.OutFrom("", drive, "Target");
                return;
            }
            s.OutWorld("", s.Index.World(s.Node.Ref("Reference")) ?? InGraphHolder(s, s.Node.Ref("Reference")));
        });

        Same(s => s.OutThrough("", "Input"), "ValueRelay", "ObjectRelay", "ContinuouslyChangingValueRelay",
            "ContinuouslyChangingObjectRelay", "ValueToObjectCast", "ObjectCast");
        On("ContinuationRelay", s => s.OpThrough("", "Next"));

        // display cards, nothing to carry
        Same(_ => { }, "ValueDisplay", "ObjectDisplay");

        // no-op, the node next to it reads what these hold
        Same(_ => { }, "FieldDriveBase+Proxy", "ReferenceDrive+Proxy", "GetActiveUserSelf+Proxy", "OnLoaded+Proxy",
            "DataModelValueFieldStore+Store", "DataModelObjectFieldStore+Store", "DataModelObjectRefStore+Store", "DynamicImpulseReceiver+Proxy",
            "DynamicImpulseReceiverWithObject+Proxy", "ElapsedTime+Proxy", "OnDuplicate+Proxy", "FieldHookBase+Proxy",
            "AsyncDynamicImpulseReceiver+Proxy", "AsyncDynamicImpulseReceiverWithObject+Proxy", "AsyncDynamicImpulseReceiverWithValue+Proxy");

        Same(s =>
        {
            var field = s.WorldOf("Source");
            // a type is its name here and no field of ours holds one, so a type field reads nothing
            if (field != null && s.Node.Args.Count > 0 && s.Node.Args[0] == "Type" && FieldType(field) != "string")
                field = null;
            var type = (field == null ? null : FieldType(field)) ?? s.Arg(0);
            if (type == null)
            {
                s.Fail("its type has no counterpart here");
                return;
            }
            // a package UI palette entry is a fixed colour, read as that constant
            if (field == null && s.Index.PaletteEntry(GlobalTarget(s.Index, s.Node, "Source"), out var code, out bool hex))
            {
                if (hex)
                    s.OutConstant("", code);
                else
                {
                    var paint = colorHDR.FromHex(code);
                    s.OutConstant("", new double[] { paint.r, paint.g, paint.b, paint.a });
                }
                return;
            }
            if (field == null)
            {
                s.OutConstant("", null);
                return;
            }
            string get = s.Add("GetField", type);
            s.Bind(get, "field", field, $"field<{type}>");
            s.Out("", get, "result");
        }, "ValueSource", "ObjectValueSource");

        Same(s => s.OutWorld("", s.WorldOf("Source")), "ElementSource", "SlotSource");

        On("ReferenceSource", s =>
        {
            var type = ReferencedType(s);
            var reference = s.WorldOf("Source");
            if (type == null || reference == null)
            {
                s.OutConstant("", null);
                return;
            }
            // a saved target that is a plain field loads empty in the package, so it reads nothing here too - xlinka
            if (reference is not ISyncRef)
            {
                s.Problem($"reads a reference whose saved target is a {reference.GetType().Name}, empty in the package too");
                s.OutConstant("", null);
                return;
            }
            string read = s.Add("ReferenceTarget", type);
            s.Bind(read, "reference", reference, "reference");
            s.Out("", read, "target");
        });

        On("GetActiveUserSelf", s =>
        {
            string self = s.Add("SelfSlot");
            string user = s.Add("UserOf", "slot");
            s.Wire(self, "slot", user, "slot");
            s.Out("", user, "user");
        });
    }

    // our handle type for T from a SyncRef<T> type arg
    private static string? ReferencedType(PackageNodeScope s)
    {
        if (s.Node.Args.Count == 0)
            return null;
        string arg = s.Node.Args[0];
        if (arg.StartsWith("SyncRef<", StringComparison.Ordinal))
            arg = arg[8..^1];
        return PackageNode.OurType(arg);
    }
}
