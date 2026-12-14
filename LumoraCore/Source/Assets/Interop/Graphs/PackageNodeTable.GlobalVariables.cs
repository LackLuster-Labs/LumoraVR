// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Utility;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// each global gets one synchronized holder on the script slot seeded from its saved value - xlinka
internal static partial class PackageNodeTable
{
    private sealed record HeldGlobal(IWorldElement Member, string Type, bool Reference);

    private static void DataGlobals()
    {
        Same(s =>
        {
            if (!s.Wired("Global"))
            {
                s.OutConstant("", null);
                return;
            }
            if (GlobalHolder(s) is not { } held)
            {
                s.Fail("reads a global whose type has no counterpart here");
                return;
            }
            if (held.Reference)
            {
                string read = s.Add("ReferenceTarget", held.Type);
                s.Bind(read, "reference", held.Member, "reference");
                s.Out("", read, "target");
                return;
            }
            string get = s.Add("GetField", held.Type);
            s.Bind(get, "field", held.Member, $"field<{held.Type}>");
            s.Out("", get, "result");
        }, "GlobalToObjectOutput", "GlobalToValueOutput");

        Same(s =>
        {
            // no global wired, the packages write fails so ours goes to OnFail
            if (!s.Wired("Global"))
            {
                s.OpThrough("", "OnFail");
                return;
            }
            if (GlobalHolder(s) is not { } held)
            {
                s.Fail("writes a global whose type has no counterpart here");
                return;
            }
            var target = held.Reference ? (Variable)new ReferenceVar(held.Member) : new FieldVar(held.Member);
            var (write, reports) = Write(s, target, "Value", held.Type);
            s.Op("", write);
            AfterWrite(s, write, reports, "OnWritten", "OnFail");
        }, "WriteObjectToGlobal", "WriteValueToGlobal");
    }

    // one holder per global, shared by every node naming it
    private static HeldGlobal? GlobalHolder(PackageNodeScope s)
    {
        if (!s.Index.TryNode(s.Node.Ref("Global"), out var global, out _))
            return null;
        bool reference = global.Class.StartsWith("GlobalReference", StringComparison.Ordinal);
        if (!reference && !global.Class.StartsWith("GlobalValue", StringComparison.Ordinal))
            return null;
        string? type = reference ? ObjectType(global.Args.Count > 0 ? global.Args[0] : null) : global.Arg(0);
        if (type == null || !ScriptTypes.TryGet(type, out var scriptType) || (reference && !scriptType.IsHandle))
            return null;
        if (s.Writer.Holders.TryGetValue(global, out var made))
            return new HeldGlobal(made, type, reference);
        IWorldElement? member;
        try
        {
            if (reference)
            {
                var holder = s.Home.AttachComponent(typeof(ReferenceHolder<>).MakeGenericType(scriptType.ClrType));
                member = PackageNodeIndex.MemberOf(holder, "Reference", -1);
                if (member is ISyncRef syncRef && s.Index.World(global.Ref("Reference")) is { } target)
                    syncRef.TrySet(type == "slot" && target is Component component ? component.Slot : target);
            }
            else
            {
                var holder = s.Home.AttachComponent(typeof(ValueHolder<>).MakeGenericType(scriptType.ClrType));
                PackageMemberMapper.Apply(holder, global.Data, (_, _) => { }, (_, _, _) => { }, _ => null);
                member = PackageNodeIndex.MemberOf(holder, "Value", -1);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
        if (member == null)
            return null;
        s.Writer.Holders[global] = member;
        return new HeldGlobal(member, type, reference);
    }
}
