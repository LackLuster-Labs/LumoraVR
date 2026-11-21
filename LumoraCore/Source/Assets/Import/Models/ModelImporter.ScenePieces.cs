// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets;

public static partial class ModelImporter
{
    // mesh data stays in file units and no world objects are built here - xlinka
    internal sealed class ScenePieces
    {
        public PieceNode Root = null!;
        // metres per file unit, if the file states one
        public float? Unit;
        public readonly List<PhosMesh> Meshes = new();
    }

    internal sealed class PieceNode
    {
        public string Name = "";
        public float3 Position;
        public floatQ Rotation = floatQ.Identity;
        public float3 Scale = float3.One;
        public PieceNode? Parent;
        public readonly List<PieceNode> Children = new();
        // one per renderer the normal import would make, usually one with a submesh per material
        public readonly List<PieceMesh> Meshes = new();
    }

    internal sealed class PieceMesh
    {
        public PhosMesh Mesh = null!;
        // file's material name per submesh
        public string[] MaterialNames = Array.Empty<string>();
        public bool Skinned;
    }

    internal static async Task<ScenePieces?> ReadPiecesAsync(string filePath, CancellationToken cancel = default)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string hint = ext == ".vrm" ? ".glb" : ext;
        string modelDir = Path.GetDirectoryName(filePath) ?? "";
        await Assets.AssetManager.SourceParseGate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var bytes = File.ReadAllBytes(filePath);
                if (ext == ".fbx")
                    bytes = FbxImportLayers.Prepare(bytes);
                using var access = new ModelFileAccess(bytes, Path.GetFileNameWithoutExtension(filePath) + hint, modelDir);
                using var context = new Assimp.AssimpContext();
                context.SetIOSystem(access);
                var scene = context.ImportFile(access.MainName, MeshDecoder.GetAssimpPostProcessSteps(perMesh: true, hint));
                if (scene == null || !scene.HasMeshes)
                    return null;
                return PiecesOf(scene, hint, filePath);
            }, cancel).ConfigureAwait(false);
        }
        finally
        {
            Assets.AssetManager.SourceParseGate.Release();
        }
    }

    private static ScenePieces PiecesOf(Assimp.Scene scene, string hint, string filePath)
    {
        var parts = MeshGrouping.Capture(scene);
        var tree = CaptureNode(scene.RootNode);
        var units = new List<MeshGrouping.Unit>();
        GroupNodes(tree, parts, units, new Dictionary<string, int>(StringComparer.Ordinal), new SortedSet<int>(),
            mi => MeshGrouping.ExactBlendBytes(scene.Meshes[mi]));
        var nodeRest = MeshDecoder.BuildNodeRestMap(scene);

        var converted = new PieceMesh?[units.Count];
        PieceMesh? ConvertUnit(int u)
        {
            if (converted[u] != null)
                return converted[u];
            var unit = units[u];
            PhosMesh? mesh = null;
            int[] order = unit.Parts;
            try
            {
                if (unit.Parts.Length == 1)
                {
                    mesh = MeshDecoder.ConvertScene(scene, unit.Parts[0], hint, nodeRest);
                }
                else
                {
                    mesh = MeshDecoder.ConvertMeshGroup(scene, unit.Parts, hint, nodeRest, out var map);
                    order = map;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"ModelImporter: meshes {string.Join(", ", unit.Parts)} of '{Path.GetFileName(filePath)}' could not be read: {ex.Message}");
            }
            if (mesh == null || mesh.VertexCount == 0)
                return null;
            var names = new string[order.Length];
            for (int k = 0; k < order.Length; k++)
            {
                int material = parts[order[k]].MaterialIndex;
                names[k] = material >= 0 && material < scene.MaterialCount ? scene.Materials[material]?.Name ?? "" : "";
            }
            return converted[u] = new PieceMesh { Mesh = mesh, MaterialNames = names, Skinned = unit.Kind == MeshGrouping.Kind.Skinned };
        }

        var pieces = new ScenePieces { Unit = FileUnitScale(scene) };
        PieceNode Walk(NodeData data, PieceNode? parent)
        {
            var node = new PieceNode { Name = data.Name, Parent = parent };
            if (data.HasTransform)
            {
                node.Position = data.Position;
                node.Rotation = data.Rotation;
                node.Scale = data.Scale;
            }
            if (data.Units != null)
                foreach (int u in data.Units)
                    if (ConvertUnit(u) is { } mesh)
                    {
                        node.Meshes.Add(mesh);
                        if (!pieces.Meshes.Contains(mesh.Mesh))
                            pieces.Meshes.Add(mesh.Mesh);
                    }
            if (data.Children != null)
                foreach (var child in data.Children)
                    node.Children.Add(Walk(child, node));
            return node;
        }
        pieces.Root = Walk(tree!, null);
        return pieces;
    }
}
