// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// only what sits on the object counts not whats under it, a panel keeps its themes sprite just under it
// mesh exception = no mesh of its own and exactly one renderer inside -xlinka
public static class HeldAsset
{
    public static bool IsAssetField(ISyncRef? reference)
        => reference != null && typeof(IAssetProvider).IsAssignableFrom(reference.TargetType);

    public static bool IsMaterialField(ISyncRef? reference)
        => reference != null && typeof(IAssetProvider<MaterialAsset>).IsAssignableFrom(reference.TargetType);

    // mesh fields take any component so theyre found by name, MeshSource.IsMeshField
    // a held object gives the mesh its own renderer draws, a field that keeps renderers like soft body gets the
    // renderer, skinned first
    public static bool IsMeshField(ISyncRef? reference) => MeshSource.IsMeshField(reference);

    public static IWorldElement? CarriedBy(Slot? slot, ISyncRef reference)
    {
        if (slot == null || slot.IsDestroyed)
            return null;
        if (IsMaterialField(reference))
            return MaterialOrb.CarriedBy(slot);
        if (slot.GetComponent<MaterialOrb>() != null)
            return null;
        if (IsMeshField(reference))
        {
            bool keeps = MeshSource.KeepsRenderers(reference);
            return MeshSource.OnSlot(slot, keeps) ?? OnlyMeshInside(slot, keeps);
        }
        return IsAssetField(reference) ? OnSlot(slot, reference) : null;
    }

    // same for a node input matched by type, an orb dropped on a sound or material input gives what it carries -xlinka
    public static IWorldElement? CarriedBy(Slot? slot, System.Type wanted)
    {
        if (slot == null || slot.IsDestroyed || !typeof(IAssetProvider).IsAssignableFrom(wanted))
            return null;
        if (typeof(IAssetProvider<MaterialAsset>).IsAssignableFrom(wanted))
            return MaterialOrb.CarriedBy(slot);
        if (slot.GetComponent<MaterialOrb>() != null)
            return null;
        foreach (var component in slot.Components)
        {
            if (component is IAssetProvider && !component.IsDestroyed && wanted.IsInstanceOfType(component))
                return component;
        }
        return null;
    }

    // display word: "material", "texture", "sound"
    public static string KindName(ISyncRef reference) => KindName(reference.TargetType);

    public static string KindName(System.Type type)
    {
        var asset = type.IsGenericType && type.GetGenericArguments() is { Length: 1 } args ? args[0] : null;
        return asset?.Name switch
        {
            null => "asset",
            "AudioClip" => "sound",
            "Texture2D" or "TextureAsset" => "texture",
            var name when name.EndsWith("Asset") => name[..^5].ToLowerInvariant(),
            var name => name.ToLowerInvariant(),
        };
    }

    // the refusal for an object that has none of what the field wants, one line per kind so each language words it whole
    public static LocaleText CarriesNo(string name, ISyncRef reference) => CarriesNo(name, reference.TargetType);

    public static LocaleText CarriesNo(string name, System.Type type) => KindName(type) switch
    {
        "sound" => InspectorPartsLocale.NoSound(name),
        "texture" => InspectorPartsLocale.NoTexture(name),
        "material" => InspectorPartsLocale.NoMaterial(name),
        "mesh" => InspectorPartsLocale.NoMesh(name),
        "asset" => InspectorPartsLocale.NoAsset(name),
        var kind => InspectorPartsLocale.NoKind(name, kind),
    };

    public static LocaleText MeshRefusal(Slot? slot, ISyncRef reference)
    {
        if (slot == null || slot.IsDestroyed)
            return InspectorPartsLocale.HeldNothing;
        if (slot.GetComponent<MaterialOrb>() != null)
            return InspectorPartsLocale.HeldOrb;
        int renderers = 0;
        foreach (var child in slot.Children)
        {
            foreach (var _ in child.GetComponentsInChildren<MeshRenderer>())
                renderers++;
            foreach (var _ in child.GetComponentsInChildren<SkinnedMeshRenderer>())
                renderers++;
        }
        if (renderers > 1)
            return InspectorPartsLocale.HeldMeshes(slot.SlotName.Value, renderers);
        return InspectorPartsLocale.NoMesh(slot.SlotName.Value);
    }

    // null when there are no renderers or more than one
    private static IWorldElement? OnlyMeshInside(Slot slot, bool keepsRenderers)
    {
        Component? found = null;
        foreach (var child in slot.Children)
        {
            foreach (var renderer in child.GetComponentsInChildren<MeshRenderer>())
            {
                if (found != null)
                    return null;
                found = renderer;
            }
            foreach (var skinned in child.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (found != null)
                    return null;
                found = skinned;
            }
        }
        return MeshSource.Accepted(found, keepsRenderers);
    }

    // first match in component order
    internal static IWorldElement? OnSlot(Slot slot, ISyncRef reference)
    {
        var type = reference.TargetType;
        foreach (var component in slot.Components)
        {
            if (component is IAssetProvider && !component.IsDestroyed && type.IsInstanceOfType(component))
                return component;
        }
        return null;
    }
}
