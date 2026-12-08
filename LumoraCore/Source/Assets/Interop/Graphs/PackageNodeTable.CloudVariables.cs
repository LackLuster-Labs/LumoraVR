// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop;

// cloud paths move under the importers account
// retain the last successful read and fail if a wired owner resolves empty - xlinka
internal static partial class PackageNodeTable
{
    private static void TailCloud()
    {
        Same(s => CloudRequest(s, write: false), "ReadValueCloudVariable", "ReadObjectCloudVariable");
        Same(s => CloudRequest(s, write: true), "WriteValueCloudVariable", "WriteObjectCloudVariable");
    }

    private static void CloudRequest(PackageNodeScope s, bool write)
    {
        string? type = s.Arg(0);
        if (!PackageCloudPaths.Holds(type))
        {
            CloudFails(s, write, "keeps a cloud variable of a type that has no counterpart here; it goes on as failed");
            return;
        }
        if (PackageCloudPaths.Importer is not { } importer)
        {
            CloudFails(s, write, "a cloud variable needs the importer's account, and this was imported signed out; it goes on as failed");
            return;
        }
        string ours = write ? s.Add("WriteCloudVariable", type) : s.Add("ReadCloudVariable");
        string? pathOwner = CloudPath(s, ours, importer, type!);
        CloudOwner(s, ours, importer, pathOwner);
        if (write)
            s.In("Value", ours, "value");
        s.Op("", ours);
        s.Exit("OnRequest", ours, "next");
        s.Exit("OnFail", ours, "failed");
        if (write || !s.IsRead("Value"))
        {
            s.Exit("OnDone", ours, "done");
            return;
        }
        string kept = s.Add("StoredValue", type);
        string value = s.Add("CloudVariableValue", type);
        s.Wire(ours, "readPath", value, "path");
        s.Wire(ours, "readOwner", value, "owner");
        string keep = s.Add("WriteValue", type);
        s.Set(keep, "var", kept);
        s.Wire(value, "value", keep, "value");
        s.Flow(ours, "done", keep);
        s.Exit("OnDone", keep, "next");
        s.Out("Value", kept, "value");
    }

    // left out but the rest of its group still runs, flow goes straight to OnFail and a reads value stays its default
    private static void CloudFails(PackageNodeScope s, bool write, string why)
    {
        s.Problem(why);
        if (!write)
            s.OutConstant("Value", null);
        s.OpThrough("", "OnFail");
    }

    // the owner the package's constant path named, when it had one
    private static string? CloudPath(PackageNodeScope s, string ours, string importer, string type)
    {
        if (!s.Wired("Path"))
            return null;
        if (CloudConstant(s, "Path") is { } text)
        {
            string? moved = PackageCloudPaths.Moved(text, importer);
            if (moved == null)
            {
                // not a path in the package either, fails at run time like it did there
                s.Set(ours, "path", text);
                return null;
            }
            s.Set(ours, "path", moved);
            PackageCloudPaths.Need(s.Index, importer, moved, PackageCloudPaths.DefinitionType(type), s.Index.CreateCloudVariables);
            return PackageCloudPaths.OwnerOf(text);
        }
        string starts = s.Add("StartsWith");
        s.In("Path", starts, "text");
        s.Set(starts, "start", "U-");
        string cut = s.Add("Substring");
        s.In("Path", cut, "text");
        s.Set(cut, "start", 2d);
        string pick = s.Add("Conditional", "string");
        s.Wire(starts, "result", pick, "condition");
        s.Wire(cut, "result", pick, "whenTrue");
        s.In("Path", pick, "whenFalse");
        string join = s.Add("Concat");
        s.Set(join, "a", importer + ".");
        s.Wire(pick, "result", join, "b");
        s.Wire(join, "result", ours, "path");
        s.Problem("builds its cloud variable path as it runs: it is moved under the importer's account then, and works once that definition exists");
        return null;
    }

    private static void CloudOwner(PackageNodeScope s, string ours, string importer, string? pathOwner)
    {
        if (!s.Wired("VariableOwnerId"))
            return;
        if (CloudConstant(s, "VariableOwnerId") is { } constant)
        {
            // the account the path named is the importer here, nothing at all is no owner which fails
            s.Set(ours, "owner", constant.Length == 0 ? "-" : constant == pathOwner ? importer : constant);
            return;
        }
        string empty = s.Add("IsSame", "string");
        s.In("VariableOwnerId", empty, "a");
        s.Set(empty, "b", string.Empty);
        string pick = s.Add("Conditional", "string");
        s.Wire(empty, "same", pick, "condition");
        s.Set(pick, "whenTrue", "-");
        s.In("VariableOwnerId", pick, "whenFalse");
        s.Wire(pick, "result", ours, "owner");
    }

    // a text constant behind the input, through relays
    private static string? CloudConstant(PackageNodeScope s, string member)
    {
        var feeder = s.Feeder(member);
        if (feeder == null)
            return null;
        if (feeder.Class.StartsWith("ValueObjectInput", StringComparison.Ordinal) || feeder.Class.StartsWith("GlobalValue", StringComparison.Ordinal))
            return feeder.Value("Value") as string ?? string.Empty;
        return null;
    }
}
