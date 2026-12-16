// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

public enum TextureTransferMatch { None, Path, Name, Mesh, Shape, Index, MaterialName, Picked, Skipped }

public sealed class TransferRenderer
{
    public Component Renderer = null!;
    public Slot Slot = null!;
    public Slot Root = null!;
    // names down from the avatar, #n for the nth sibling of a name, @n for the nth renderer on one slot
    public string Path = string.Empty;
    public string Name = string.Empty;
    public string? MeshName;
    public int Vertices;
    public int BlendShapes;
    public readonly List<TransferSlot> Slots = new();
    public TransferRenderer? Pair;
    public TextureTransferMatch PairBy;

    public bool Skinned => Renderer is SkinnedMeshRenderer;
}

// one material slot. index -1 is a skinned renderer's whole mesh material, no field is an empty list a write adds to
public sealed class TransferSlot
{
    public TransferRenderer Owner = null!;
    public int Index;
    public ISyncRef? Field;
    public IAssetProvider<MaterialAsset>? Material;
    public string Key = string.Empty;
}

public sealed class TransferRow
{
    public TransferSlot To = null!;
    public TransferSlot? From;
    public TextureTransferMatch RendererBy;
    public TextureTransferMatch SlotBy;

    public bool Picked => SlotBy == TextureTransferMatch.Picked;
    public bool Skipped => SlotBy == TextureTransferMatch.Skipped;
}

// renderers match by hierarchy, slot name, mesh name, then vertex and blendshape counts
// materials match by order when the counts are equal, else by name, and synced per slot picks or skips override
// all of it
public sealed class TextureTransferPlan
{
    public const string SkipPick = "-";

    public Slot? FromRoot;
    public Slot? ToRoot;
    public readonly List<TransferRenderer> From = new();
    public readonly List<TransferRenderer> To = new();
    public readonly List<TransferRow> Rows = new();
    public readonly Dictionary<string, TransferSlot> FromSlots = new(StringComparer.Ordinal);

    public bool Same => FromRoot != null && ReferenceEquals(FromRoot, ToRoot);

    public bool Nested => FromRoot != null && ToRoot != null && !Same
                          && (FromRoot.IsDescendantOf(ToRoot) || ToRoot.IsDescendantOf(FromRoot));

    public bool Ready => FromRoot != null && ToRoot != null && !Same && !Nested;

    public static TextureTransferPlan Build(Slot? from, Slot? to, string? picks)
    {
        var plan = new TextureTransferPlan
        {
            FromRoot = from is { IsDestroyed: false } ? from : null,
            ToRoot = to is { IsDestroyed: false } ? to : null,
        };
        if (plan.FromRoot != null)
            Scan(plan.FromRoot, plan.From);
        if (plan.ToRoot != null)
            Scan(plan.ToRoot, plan.To);
        foreach (var renderer in plan.From)
        {
            foreach (var slot in renderer.Slots)
                plan.FromSlots[slot.Key] = slot;
        }
        if (!plan.Ready)
            return plan;
        plan.PairRenderers();
        plan.PairSlots();
        plan.ApplyPicks(ReadPicks(picks));
        return plan;
    }

    // WALK

    private static void Scan(Slot root, List<TransferRenderer> into)
    {
        if (WizardReach.Hidden(root))
            return;
        var walk = new Stack<(Slot Slot, string Path)>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var next = new List<(Slot, string)>();
        walk.Push((root, string.Empty));
        while (walk.Count > 0)
        {
            var (slot, path) = walk.Pop();
            if (slot.IsDestroyed || slot.IsLocalElement || (slot.IsPanel && !slot.Persistent.Value) || UndoGraveyard.IsGraveyard(slot))
                continue;
            // a person sitting on it is no part of it, and a canvas draws its own UI
            if (!ReferenceEquals(slot, root) && slot.GetComponent<UserRoot>() != null)
                continue;
            if (slot.GetComponent<Canvas>() != null)
                continue;
            int nth = 0;
            foreach (var component in slot.Components)
            {
                if (component.IsDestroyed || !MeshSource.IsRenderer(component))
                    continue;
                into.Add(Describe(component, slot, root, nth == 0 ? path : path + "@" + nth.ToString(CultureInfo.InvariantCulture)));
                nth++;
            }
            var children = slot.Children;
            seen.Clear();
            next.Clear();
            for (int i = 0; i < children.Count; i++)
            {
                var child = children[i];
                string name = child.Name.Value ?? string.Empty;
                seen.TryGetValue(name, out int count);
                seen[name] = count + 1;
                string part = count == 0 ? name : name + "#" + count.ToString(CultureInfo.InvariantCulture);
                next.Add((child, path.Length == 0 ? part : path + "/" + part));
            }
            for (int i = next.Count - 1; i >= 0; i--)
                walk.Push(next[i]);
        }
    }

    private static TransferRenderer Describe(Component component, Slot slot, Slot root, string path)
    {
        var renderer = new TransferRenderer
        {
            Renderer = component,
            Slot = slot,
            Root = root,
            Path = path,
            Name = slot.Name.Value ?? string.Empty,
        };
        // a mesh on the renderer's own slot is named after the renderer, that tells nothing more
        if (MeshSource.MeshOf(component) is { Slot: { } meshSlot } && !ReferenceEquals(meshSlot, slot))
            renderer.MeshName = meshSlot.Name.Value;
        renderer.Vertices = MeshSource.Geometry(component)?.VertexCount ?? 0;
        switch (component)
        {
            case MeshRenderer drawn:
                if (drawn.Materials.Count == 0)
                    AddSlot(renderer, 0, null, null);
                for (int i = 0; i < drawn.Materials.Count; i++)
                {
                    var entry = drawn.Materials.GetElement(i);
                    AddSlot(renderer, i, entry, entry.Target);
                }
                break;
            case SkinnedMeshRenderer skinned:
                if (renderer.Vertices == 0)
                    renderer.Vertices = skinned.Vertices.Count;
                renderer.BlendShapes = skinned.BlendShapeCount;
                // an empty entry draws the whole mesh material, so that is what the slot shows
                for (int i = 0; i < skinned.Materials.Count; i++)
                {
                    var entry = skinned.Materials.GetElement(i);
                    AddSlot(renderer, i, entry, entry.Target ?? skinned.Material.Target);
                }
                if (skinned.Materials.Count == 0 || skinned.Material.Target != null)
                    AddSlot(renderer, -1, skinned.Material, skinned.Material.Target);
                break;
        }
        return renderer;
    }

    private static void AddSlot(TransferRenderer owner, int index, ISyncRef? field, IAssetProvider<MaterialAsset>? material)
    {
        owner.Slots.Add(new TransferSlot
        {
            Owner = owner,
            Index = index,
            Field = field,
            Material = material,
            Key = KeyOf(owner.Renderer, index),
        });
    }

    public static string KeyOf(Component renderer, int index)
        => renderer.ReferenceID.RawValue.ToString("X", CultureInfo.InvariantCulture) + "."
           + (index < 0 ? "w" : index.ToString(CultureInfo.InvariantCulture));

    // MATCHING

    private void PairRenderers()
    {
        Pass(TextureTransferMatch.Path, renderer => "/" + renderer.Path);
        Pass(TextureTransferMatch.Name, renderer => renderer.Name);
        Pass(TextureTransferMatch.Mesh, renderer => renderer.MeshName);
        Pass(TextureTransferMatch.Shape, renderer => renderer.Vertices > 0
            ? renderer.Vertices.ToString(CultureInfo.InvariantCulture) + "|" + renderer.BlendShapes.ToString(CultureInfo.InvariantCulture)
            : null);
    }

    // the first old renderer still free with the same key, in tree order, so a repeat run pairs the same way
    private void Pass(TextureTransferMatch how, Func<TransferRenderer, string?> key)
    {
        var free = new Dictionary<string, List<TransferRenderer>>(StringComparer.OrdinalIgnoreCase);
        foreach (var old in From)
        {
            if (old.Pair != null || key(old) is not { Length: > 0 } found)
                continue;
            if (!free.TryGetValue(found, out var list))
                free[found] = list = new List<TransferRenderer>();
            list.Add(old);
        }
        if (free.Count == 0)
            return;
        foreach (var fresh in To)
        {
            if (fresh.Pair != null || key(fresh) is not { Length: > 0 } wanted || !free.TryGetValue(wanted, out var list))
                continue;
            foreach (var old in list)
            {
                if (old.Pair != null)
                    continue;
                fresh.Pair = old;
                fresh.PairBy = how;
                old.Pair = fresh;
                old.PairBy = how;
                break;
            }
        }
    }

    private void PairSlots()
    {
        var used = new HashSet<TransferSlot>();
        foreach (var fresh in To)
        {
            var old = fresh.Pair;
            used.Clear();
            for (int i = 0; i < fresh.Slots.Count; i++)
            {
                var slot = fresh.Slots[i];
                var row = new TransferRow { To = slot, RendererBy = fresh.PairBy };
                if (old != null)
                {
                    if (old.Slots.Count == fresh.Slots.Count)
                    {
                        row.From = old.Slots[i];
                        row.SlotBy = TextureTransferMatch.Index;
                    }
                    else if (ByMaterialName(old, slot, used) is { } named)
                    {
                        row.From = named;
                        row.SlotBy = TextureTransferMatch.MaterialName;
                    }
                }
                if (row.From != null)
                    used.Add(row.From);
                Rows.Add(row);
            }
        }
    }

    // two new slots can share one old material, a free one is still taken first
    private static TransferSlot? ByMaterialName(TransferRenderer old, TransferSlot slot, HashSet<TransferSlot> used)
    {
        if (MaterialName(slot.Material) is not { Length: > 0 } name)
            return null;
        TransferSlot? taken = null;
        foreach (var candidate in old.Slots)
        {
            if (!string.Equals(MaterialName(candidate.Material), name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!used.Contains(candidate))
                return candidate;
            taken ??= candidate;
        }
        return taken;
    }

    // PICKS: a line per new slot, "key=old key" or "key=-" to leave it as it is

    public static Dictionary<string, string> ReadPicks(string? text)
    {
        var picks = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(text))
            return picks;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = line.IndexOf('=');
            if (at <= 0 || at == line.Length - 1)
                continue;
            picks[line[..at]] = line[(at + 1)..];
        }
        return picks;
    }

    public static string WritePicks(Dictionary<string, string> picks)
    {
        var text = new StringBuilder();
        var keys = new List<string>(picks.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (var key in keys)
            text.Append(key).Append('=').Append(picks[key]).Append('\n');
        return text.ToString();
    }

    private void ApplyPicks(Dictionary<string, string> picks)
    {
        if (picks.Count == 0)
            return;
        foreach (var row in Rows)
        {
            if (!picks.TryGetValue(row.To.Key, out var pick))
                continue;
            if (pick == SkipPick)
            {
                row.From = null;
                row.SlotBy = TextureTransferMatch.Skipped;
            }
            else if (FromSlots.TryGetValue(pick, out var chosen))
            {
                row.From = chosen;
                row.SlotBy = TextureTransferMatch.Picked;
            }
        }
    }

    // WHAT IT ADDS UP TO

    public TransferRow? RowOf(string key)
    {
        foreach (var row in Rows)
        {
            if (row.To.Key == key)
                return row;
        }
        return null;
    }

    public int Matched
    {
        get
        {
            int count = 0;
            foreach (var row in Rows)
            {
                if (row.From != null)
                    count++;
            }
            return count;
        }
    }

    public int Unmatched
    {
        get
        {
            int count = 0;
            foreach (var row in Rows)
            {
                if (row.From == null && !row.Skipped)
                    count++;
            }
            return count;
        }
    }

    public int SkippedCount
    {
        get
        {
            int count = 0;
            foreach (var row in Rows)
            {
                if (row.Skipped)
                    count++;
            }
            return count;
        }
    }

    // old renderers nothing on the new avatar takes from
    public List<TransferRenderer> LeftOver()
    {
        var used = new HashSet<TransferRenderer>();
        foreach (var row in Rows)
        {
            if (row.From != null)
                used.Add(row.From.Owner);
        }
        var left = new List<TransferRenderer>();
        foreach (var old in From)
        {
            if (!used.Contains(old))
                left.Add(old);
        }
        return left;
    }

    // NAMES AND LOOKS

    public static string MaterialName(IAssetProvider<MaterialAsset>? material)
        => material is Component { Slot: { } slot } ? slot.Name.Value ?? string.Empty : string.Empty;

    // LitMaterial -> "PBS Metallic", CustomShaderMaterial -> "Custom Shader"
    public static string KindName(object? material)
    {
        if (material == null)
            return string.Empty;
        var name = ComponentLabels.Of(material.GetType());
        if (name.EndsWith("Material", StringComparison.Ordinal) && name.Length > "Material".Length)
            name = name[..^"Material".Length];
        name = name.Replace('_', ' ');
        return Regex.Replace(name, "(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ").Replace("  ", " ").Trim();
    }

    // main texture first, then every other picture the material points at, each once
    public static List<IAssetProvider<TextureAsset>> TexturesOf(IAssetProvider<MaterialAsset>? material)
    {
        var found = new List<IAssetProvider<TextureAsset>>();
        if (material is not Worker worker)
            return found;
        if (material is ICommonMaterial { MainTexture: { } main })
            found.Add(main);
        foreach (var reference in TextureTransferCopy.RefsOf(worker))
        {
            if (reference.Target is IAssetProvider<TextureAsset> picture && !found.Contains(picture))
                found.Add(picture);
        }
        return found;
    }

    public static bool TryColor(IAssetProvider<MaterialAsset>? material, out Lumora.Core.Math.colorHDR color)
    {
        if (material is IPrimaryColorSource source)
            return source.TryGetPrimaryColor(out color);
        color = Lumora.Core.Math.colorHDR.White;
        return false;
    }
}
