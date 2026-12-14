// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// worlds can be packaged as prefabs without a scene - xlinka
public static class UnityWorldCandidates
{
    private const int MeshRendererClass = 23;
    private const int SkinnedRendererClass = 137;
    private const int TerrainClass = 218;
    private const int EnoughRenderers = 8;
    public const int PlainlyAWorld = 32;

    internal static void Find(UnityPrefabGraph graph, List<UnityImportCandidate> found)
    {
        var file = graph.File;
        int renderers = 0, skinned = 0, terrains = 0;
        bool descriptor = false;
        foreach (var obj in graph.Objects)
        {
            if (obj.InEditorOnly)
                continue;
            if (obj.IsPartRoot)
                renderers++;
            foreach (var d in obj.Components)
            {
                if (d.ClassId == MeshRendererClass)
                    renderers++;
                else if (d.ClassId == SkinnedRendererClass)
                    skinned++;
                else if (d.ClassId == TerrainClass)
                    terrains++;
                else if (UnityCandidateFinder.IsDescriptor(d))
                    return;
                else if (UnityWorldObjects.IsDescriptor(d))
                    descriptor = true;
            }
        }
        bool scene = file.Extension == ".unity";
        // skinned renderers count in a scene, in a prefab bones mean a character, not a place
        if (scene)
            renderers += skinned;
        if (!descriptor && terrains == 0 && !(scene && renderers > 0) && renderers < EnoughRenderers)
            return;
        var name = graph.Roots.Count == 1 && !scene && !string.IsNullOrWhiteSpace(graph.Roots[0].Name) ? graph.Roots[0].Name : file.Name;
        found.Add(new UnityImportCandidate
        {
            Name = name,
            SourcePath = file.Path,
            Section = UnityImportCandidate.Listing.World,
            IsWorld = true,
            WorldFile = file,
            Model = file,
            Renderers = renderers,
            WorldObjects = graph.Objects.Count,
            WorldHasGround = descriptor || terrains > 0,
            WorldWeight = (descriptor ? 2_000_000 : 0) + (terrains > 0 ? TerrainWeight : 0) + renderers + (scene ? 1 : 0) - (Bundled(file.Path) ? BundledWeight : 0),
        });
    }

    // terrain alone must not rank a small demo above the full world - xlinka
    private const int TerrainWeight = 500;
    private const int BundledWeight = 1_500_000;
    private static readonly HashSet<string> BundledWords = new(StringComparer.OrdinalIgnoreCase) { "example", "examples", "sample", "samples", "demo", "demos", "test", "tests" };

    // a scene or prefab a tool or asset ships to show itself off, by a word in its folder or file name
    private static bool Bundled(string path)
    {
        int start = 0;
        for (int i = 0; i <= path.Length; i++)
        {
            bool end = i == path.Length || !char.IsLetter(path[i]) || (i > start && char.IsUpper(path[i]) && char.IsLower(path[i - 1]));
            if (!end)
                continue;
            if (i > start && BundledWords.Contains(path[start..i]))
                return true;
            start = i < path.Length && char.IsLetter(path[i]) ? i : i + 1;
        }
        return false;
    }
}
