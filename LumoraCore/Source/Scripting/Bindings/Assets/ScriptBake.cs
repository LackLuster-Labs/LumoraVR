// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;
using Lumora.Warden;

namespace Lumora.Core.Scripting;

internal static class ScriptBake
{
    public const int WarnVertices = 1_000_000;

    public static void Start(ScriptContext ctx, AwaitTicket<MeshesBaked> ticket, Slot? root, bool hidden)
    {
        if (!ScriptReads.Visible(ctx, root))
        {
            ticket.Answer("failed", new MeshesBaked(null, 0, 0, "there is no slot the script can see to bake"));
            return;
        }
        try
        {
            ScriptAttach.CheckPlace(ctx, root!);
        }
        catch (UnauthorizedAccessException refused)
        {
            ticket.Answer("failed", new MeshesBaked(null, 0, 0, refused.Message));
            throw;
        }
        catch
        {
            ticket.Abandon();
            throw;
        }

        var pieces = new List<MeshBake.Piece>();
        var renderers = new List<MeshRenderer>();
        int left = 0;
        Gather(ctx, root!, root!, hidden, pieces, renderers, ref left);
        if (pieces.Count == 0)
        {
            ticket.Answer("failed", new MeshesBaked(null, 0, left, "nothing under the slot is a loaded mesh the script may bake"));
            return;
        }
        var store = Engine.Current?.LocalDB;
        if (store == null)
        {
            ticket.Answer("failed", new MeshesBaked(null, 0, left, "this machine has no asset store to keep the baked mesh in"));
            return;
        }
        long vertices = 0;
        foreach (var piece in pieces)
            vertices += piece.Positions.Length;
        if (vertices > WarnVertices)
            ctx.Warn(ScriptWarning.Bakes, $"one bake of {vertices:N0} vertices");

        var baking = Task.Run(() => MeshBake.SaveAsync(pieces, store));
        ctx.World.StartCoroutine(AfterBake(ctx, ticket, root!, renderers, pieces.Count, left, baking));
    }

    private static void Gather(ScriptContext ctx, Slot root, Slot slot, bool hidden, List<MeshBake.Piece> pieces, List<MeshRenderer> renderers,
        ref int left)
    {
        if (slot.IsDestroyed || (!hidden && !slot.IsActive))
            return;
        foreach (var component in slot.Components)
        {
            if (component.IsDestroyed || (!hidden && !component.Enabled.Value))
                continue;
            if (component is SkinnedMeshRenderer)
            {
                left++;
                continue;
            }
            if (component is not MeshRenderer renderer)
                continue;
            var mesh = renderer.Mesh.Target switch
            {
                ProceduralMesh procedural => procedural.PhosMesh,
                IAssetProvider<MeshDataAsset> provider => provider.Asset?.MeshData,
                _ => null,
            };
            var piece = mesh != null && mesh.VertexCount > 0 && Switchable(ctx, renderer) ? MeshBake.Copy(mesh, renderer, slot.GetLocalToSpaceMatrix(root)) : null;
            if (piece == null)
            {
                left++;
                continue;
            }
            pieces.Add(piece);
            renderers.Add(renderer);
        }
        foreach (var child in slot.Children)
            Gather(ctx, root, child, hidden, pieces, renderers, ref left);
    }

    private static bool Switchable(ScriptContext ctx, MeshRenderer renderer)
    {
        try
        {
            ScriptWrites.Check(ctx, renderer.Enabled);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerator AfterBake(ScriptContext ctx, AwaitTicket<MeshesBaked> ticket, Slot root, List<MeshRenderer> renderers,
        int meshes, int left, Task<MeshBake.Result> baking)
    {
        yield return baking;
        if (ticket.Cancelled.IsCancellationRequested)
        {
            ticket.Abandon();
            yield break;
        }
        if (baking.IsFaulted || baking.IsCanceled || baking.Result.Url == null)
        {
            string why = baking.IsFaulted ? "the bake could not run: " + baking.Exception?.GetBaseException().Message
                : baking.IsCanceled ? "the bake was cancelled" : baking.Result.Error;
            ticket.Answer("failed", new MeshesBaked(null, 0, left, why));
            yield break;
        }
        var world = ctx.World;
        if (world.IsDisposed || world.IsDestroyed || PermissionEngine.IsGateOpenOnThisThread || WorldConfigEdit.IsOpen)
        {
            ticket.Abandon();
            yield break;
        }
        Finish(ctx, ticket, root, renderers, meshes, left, baking.Result);
    }

    private static void Finish(ScriptContext ctx, AwaitTicket<MeshesBaked> ticket, Slot root, List<MeshRenderer> renderers, int meshes,
        int left, MeshBake.Result result)
    {
        using (ctx.World.DataModelPermissions?.EnterActor(ctx.Actor))
        {
            try
            {
                if (!ScriptReads.Visible(ctx, root))
                    throw new UnauthorizedAccessException("the slot is gone");
                ScriptAttach.CheckPlace(ctx, root);
                var address = new Uri(result.Url!);
                var baked = ScriptWrites.MakeUnder(ctx, root, 1, () => root.AddSlot("Baked Meshes"));
                var provider = baked.AttachComponent<MeshProvider>();
                provider.URL.Value = address;
                var renderer = baked.AttachComponent<MeshRenderer>();
                renderer.Mesh.Target = provider;
                foreach (var material in result.Materials)
                    renderer.Materials.Add(material!);
                foreach (var original in renderers)
                {
                    if (original.IsDestroyed)
                        continue;
                    try
                    {
                        ScriptWrites.Write(ctx, original.Enabled, false);
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
                ticket.Answer("baked", new MeshesBaked(baked, meshes, left, string.Empty));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or UriFormatException)
            {
                ticket.Answer("failed", new MeshesBaked(null, 0, left, ex.Message));
            }
        }
    }
}
