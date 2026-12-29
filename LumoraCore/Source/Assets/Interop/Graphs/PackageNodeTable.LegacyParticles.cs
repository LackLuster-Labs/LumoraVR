// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// the package's legacy particle adapters don't come across, each fed one module field from an old style setting, so a
// write into an adapter goes onto that module here the way the adapter would have set it -xlinka
internal static partial class PackageNodeTable
{
    private static readonly ConditionalWeakTable<PackageNodeIndex, Dictionary<string, string>> AdapterMembers = new();

    // gravity v is a down force of 9.81 v, velocity scale v stretches by speed as (0, |v|, 0), nothing at all when the
    // system draws a mesh, the adapter leaves the stretch off then
    private static bool LegacyAdapterWrite(PackageNodeScope s, string? memberId)
    {
        if (memberId == null || !AdapterMembers.GetValue(s.Index, MembersOf).TryGetValue(memberId, out var adapterId)
            || s.Index.UnattachedPart(adapterId) is not { } adapter)
            return false;
        switch (adapter.Type)
        {
            case "LegacyGravityAdapter" when StoredId(adapter.Data, "Target") is { } aimed
                && s.Index.OwnerOf(aimed, out _) is ParticleForce force:
                {
                    string scale = s.Add("Multiply", "float,float");
                    s.In("Value", scale, "a", 0d);
                    s.Set(scale, "b", -9.81d);
                    string down = s.Add("MakeVector", "float,float,float");
                    s.Set(down, "x", 0d);
                    s.Wire(scale, "result", down, "y");
                    s.Set(down, "z", 0d);
                    WriteModule(s, force.Force, down);
                    return true;
                }
            case "LegacyAlignmentSizingAdapter" when StoredId(adapter.Data, "VelocitySizeMultiplier") is { } aimed
                && s.Index.OwnerOf(aimed, out _) is ParticleSizeOffsetBySpeed stretch:
                {
                    if (DrawsMesh(s.Index, StoredId(adapter.Data, "ParticleMesh")))
                    {
                        s.OpThrough("", "OnWritten");
                        return true;
                    }
                    string size = s.Add("Abs", "float");
                    s.In("Value", size, "value", 0d);
                    string along = s.Add("MakeVector", "float,float,float");
                    s.Set(along, "x", 0d);
                    s.Wire(size, "result", along, "y");
                    s.Set(along, "z", 0d);
                    WriteModule(s, stretch.VelocityMultiplier, along);
                    return true;
                }
        }
        return false;
    }

    private static void WriteModule(PackageNodeScope s, IWorldElement field, string value)
    {
        string write = s.Add("SetField", "float3");
        s.Bind(write, "field", field, "field<float3>");
        s.Wire(value, "vector", write, "value");
        s.Op("", write);
        AfterWrite(s, write, true, "OnWritten", "OnFail");
    }

    // the renderer's mesh field the adapter watches, set = a mesh is drawn
    private static bool DrawsMesh(PackageNodeIndex index, string? meshField)
    {
        if (meshField == null)
            return false;
        if (AdapterMembers.GetValue(index, MembersOf).TryGetValue(meshField, out var rendererId)
            && index.UnattachedPart(rendererId) is { } renderer)
            return StoredId(renderer.Data, "Mesh") != null;
        return index.World(meshField) is ISyncRef { Target: not null };
    }

    private static string? StoredId(DataTreeDictionary data, string member) => Stored(data, member) as string is { Length: > 0 } id ? id : null;

    // member id to the id of the component that didn't come across holding it
    private static Dictionary<string, string> MembersOf(PackageNodeIndex index)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, part) in index.UnattachedParts)
        {
            foreach (var (_, value) in part.Data.Children)
            {
                if (value is DataTreeDictionary member && (member.TryGetNode("ID") as DataTreeValue)?.Value is string memberId)
                    map[memberId] = id;
            }
        }
        return map;
    }
}
