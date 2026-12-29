// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

public static class MeshSource
{
    public static bool IsMesh(Component? component)
        => component is ProceduralMesh || component is IAssetProvider<MeshDataAsset>;

    public static bool IsRenderer(Component? component)
        => component is MeshRenderer || component is SkinnedMeshRenderer;

    // the component itself if it's a mesh, else the renderer's mesh, else null
    public static Component? MeshOf(Component? component) => component switch
    {
        null => null,
        { IsDestroyed: true } => null,
        MeshRenderer renderer => IsMesh(renderer.Mesh.Target) ? renderer.Mesh.Target : null,
        SkinnedMeshRenderer skinned => skinned.MeshAsset.Target as Component,
        _ => IsMesh(component) ? component : null,
    };

    // null until it exists, a provider decodes after it first gets referenced and a procedural mesh builds on its first update
    public static PhosMesh? Geometry(Component? component) => MeshOf(component) switch
    {
        ProceduralMesh procedural => procedural.PhosMesh,
        IAssetProvider<MeshDataAsset> provider => provider.Asset?.MeshData,
        _ => null,
    };

    public static IAssetProvider? Provider(Component? component) => MeshOf(component) as IAssetProvider;

    public static bool IsMeshField(ISyncRef? reference)
        => reference is ISyncMember { Name: "Mesh" or "SourceMesh" or "ParticleMesh" } && reference.TargetType == typeof(Component);

    // true for a mesh field that stores the renderer, not the mesh it draws
    public static bool KeepsRenderers(ISyncRef? reference)
    {
        if (reference is not ISyncMember { Name: "SourceMesh" })
            return false;
        IWorldElement? walk = reference as IWorldElement;
        for (int depth = 0; walk != null && depth < 8; depth++)
        {
            if (walk is Component component)
                return component is IMeshSourceReader;
            walk = (walk as SyncElement)?.Parent;
        }
        return false;
    }

    public static string? Refusal(Component? component, bool keepsRenderers)
        => RefusalText(component, keepsRenderers)?.Resolve();

    public static LocaleText? RefusalText(Component? component, bool keepsRenderers)
    {
        switch (component)
        {
            case null:
                return null;
            case { IsDestroyed: true }:
                return "Inspector.Mesh.Refused.Gone".AsLocale("that is gone");
            case SkinnedMeshRenderer skinned:
                if (skinned.MeshAsset.Target != null)
                    return null;
                return skinned.Vertices.Count > 0
                    ? "Inspector.Mesh.Refused.NoBindPoses".AsLocale("an old import with no bind poses; import it again")
                    : "Inspector.Mesh.Refused.SkinnedEmpty".AsLocale("this skinned renderer has no mesh yet");
            case MeshRenderer renderer:
                if (IsMesh(renderer.Mesh.Target))
                    return null;
                return renderer.Mesh.Target == null
                    ? "Inspector.Mesh.Refused.RendererEmpty".AsLocale("this renderer has no mesh yet")
                    : "Inspector.Mesh.Refused.Draws".AsLocale("its renderer draws a {0}", renderer.Mesh.Target.GetType().Name);
        }
        if (IsMesh(component))
            return null;
        return "Inspector.Mesh.Refused.NotMesh".AsLocale("{0} is not a mesh", component.GetType().Name);
    }

    // candidate that would feed the component its own output, like a deformable mesh built from itself or a soft body
    // bending the copy it draws
    public static LocaleText? FeedsBack(ISyncRef reference, Component candidate)
    {
        IWorldElement? walk = reference as IWorldElement;
        Component? owner = null;
        for (int depth = 0; walk != null && depth < 8 && owner == null; depth++)
        {
            owner = walk as Component;
            walk = (walk as SyncElement)?.Parent;
        }
        switch (owner)
        {
            case DeformableMesh deformable:
                {
                    var mesh = MeshOf(candidate);
                    for (int depth = 0; mesh != null && depth < 16; depth++)
                    {
                        if (ReferenceEquals(mesh, deformable))
                            return "Inspector.Mesh.Refused.Itself".AsLocale("a mesh cannot be built from itself");
                        mesh = mesh is DeformableMesh next ? MeshOf(next.Mesh.Target) : null;
                    }
                    return null;
                }
            case SquishyBody body:
                return body.IsOwnOutput(candidate) ? "Inspector.Mesh.Refused.OwnOutput".AsLocale("that is this body's own output") : (LocaleText?)null;
        }
        return null;
    }

    public static Component? Accepted(Component? component, bool keepsRenderers)
    {
        if (component == null || component.IsDestroyed || RefusalText(component, keepsRenderers) != null)
            return null;
        if (keepsRenderers || IsMesh(component))
            return component;
        return MeshOf(component);
    }

    public static Component? OnSlot(Slot? slot, bool keepsRenderers)
    {
        if (slot == null || slot.IsDestroyed)
            return null;
        Component? bare = null;
        Component? drawn = null;
        Component? skinned = null;
        foreach (var component in slot.Components)
        {
            if (component == null || component.IsDestroyed)
                continue;
            if (component is SkinnedMeshRenderer s && RefusalText(s, keepsRenderers) == null)
                skinned ??= s;
            else if (component is MeshRenderer r && RefusalText(r, keepsRenderers) == null)
                drawn ??= r;
            else if (IsMesh(component))
                bare ??= component;
        }
        if (keepsRenderers)
            return skinned ?? drawn ?? bare;
        return MeshOf(drawn) ?? bare ?? MeshOf(skinned);
    }
}

public interface IMeshSource : IWorldElement
{
}

// marks a component whose mesh field stores the renderer itself, it needs more than the mesh
public interface IMeshSourceReader
{
}
