// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Persistence;

public sealed class TypeMigration
{
    // name as written in the file. matched verbatim before any rename alias so replace and rename don't fight
    public string SavedTypeName { get; }

    // inclusive. unstamped saves read as 0, ie every file from before the type declared [SaveTypeVersion]
    public int MinVersion { get; }
    public int MaxVersion { get; }

    // null keeps whatever SavedTypeName resolves to, data transform only
    public string? ReplacementTypeName { get; }

    // mustnt mutate the node, a cached graph loads many times. return the input unchanged when theres nothing to do -xlinka
    public Func<DataTreeNode, DataTreeNode>? TransformData { get; }

    public TypeMigration(string savedTypeName, string? replacementTypeName, int minVersion, int maxVersion,
                         Func<DataTreeNode, DataTreeNode>? transformData)
    {
        SavedTypeName = savedTypeName;
        ReplacementTypeName = replacementTypeName;
        MinVersion = minVersion;
        MaxVersion = maxVersion;
        TransformData = transformData;
    }

    public bool Covers(int savedVersion) => savedVersion >= MinVersion && savedVersion <= MaxVersion;

    public override string ToString()
        => $"{SavedTypeName} [{MinVersion}..{MaxVersion}] -> {ReplacementTypeName ?? "(same type)"}"
         + (TransformData != null ? " + transform" : "");
}

// migrate raw type/member data before Worker.Load discards unknown members
// match the stored type name and version - xlinka
public static class TypeMigrations
{
    private static readonly object _lock = new();
    private static Dictionary<string, TypeMigration[]> _entries = new(StringComparer.Ordinal);
    private static volatile bool _hasAny;

    public static bool HasAny => _hasAny;

    static TypeMigrations()
    {
        RegisterBuiltIns();
    }

    public static void Register(string savedTypeName, Type? replacement = null, int minVersion = 0,
                                int maxVersion = int.MaxValue, Func<DataTreeNode, DataTreeNode>? transformData = null)
        => Register(savedTypeName, replacement?.FullName, minVersion, maxVersion, transformData);

    // built-ins use the string overload, a migration has to survive its replacement type being renamed
    // a typeof() would quietly bind to the new name and stop matching the bloody file
    public static void Register(string savedTypeName, string? replacementTypeName, int minVersion = 0,
                                int maxVersion = int.MaxValue, Func<DataTreeNode, DataTreeNode>? transformData = null)
    {
        if (string.IsNullOrEmpty(savedTypeName))
            throw new ArgumentException("A migration needs the type name as it appears in the file.", nameof(savedTypeName));
        if (maxVersion < minVersion)
            throw new ArgumentOutOfRangeException(nameof(maxVersion), "Version range runs low to high.");
        if (replacementTypeName == null && transformData == null)
            throw new ArgumentException("A migration that neither replaces the type nor transforms its data does nothing.", nameof(replacementTypeName));

        var entry = new TypeMigration(savedTypeName, replacementTypeName, minVersion, maxVersion, transformData);

        lock (_lock)
        {
            // copy on write, loads read the table lock-free and registration only happens a few times at startup
            var next = new Dictionary<string, TypeMigration[]>(_entries, StringComparer.Ordinal);
            if (next.TryGetValue(savedTypeName, out var existing))
            {
                var grown = new TypeMigration[existing.Length + 1];
                Array.Copy(existing, grown, existing.Length);
                grown[existing.Length] = entry;
                next[savedTypeName] = grown;
            }
            else
            {
                next[savedTypeName] = new[] { entry };
            }
            _entries = next;
            _hasAny = true;
        }
    }

    // split from the version filter, every loaded worker pays this probe and almost all miss -xlinka
    public static bool TryGetEntries(string savedTypeName, out TypeMigration[] entries)
    {
        entries = null!;
        if (!_hasAny || string.IsNullOrEmpty(savedTypeName))
            return false;
        return _entries.TryGetValue(savedTypeName, out entries!);
    }

    public static bool TryResolve(string savedTypeName, int savedVersion, out TypeMigration migration)
    {
        migration = null!;
        if (!TryGetEntries(savedTypeName, out var candidates))
            return false;
        return TryPick(candidates, savedVersion, out migration);
    }

    public static bool TryPick(TypeMigration[] candidates, int savedVersion, out TypeMigration migration)
    {
        foreach (var candidate in candidates)
        {
            if (candidate.Covers(savedVersion))
            {
                migration = candidate;
                return true;
            }
        }
        migration = null!;
        return false;
    }

    public static IEnumerable<TypeMigration> Registered
    {
        get
        {
            foreach (var entries in _entries.Values)
                foreach (var entry in entries)
                    yield return entry;
        }
    }

    // BUILT-IN MIGRATIONS

    private static void RegisterBuiltIns()
    {
        // PLAYBACK CONSOLIDATION
        // anchor dropped on purpose, it names an instant on a clock that moved on and honouring it fast-forwards the clip
        Register(
            "Lumora.Core.Components.Animator",
            replacementTypeName: null,
            minVersion: 0,
            maxVersion: 0,
            transformData: MigrateLoosePlayback);

        // CAPSULE HEIGHT. Height runs tip to tip, an older save measured the straight part only and gets two radii added
        Register(
            "Lumora.Core.Components.Meshes.CapsuleMesh",
            replacementTypeName: null,
            minVersion: 0,
            maxVersion: 0,
            transformData: MigrateCapsuleHeight);

        // UNLIT CULLING. older saves drew every unlit surface from both sides whatever Culling said
        // blended ones keep that, an imported see-through surface stored Back to mean both sides when see-through -xlinka
        Register(
            "Lumora.Core.Assets.UnlitMaterial",
            replacementTypeName: null,
            minVersion: 0,
            maxVersion: 0,
            transformData: MigrateUnlitCulling);

        // PICTURE WRAP. older saves only used their wrap modes with UseWrapModes ticked, unticked the material slot
        // wrapped the picture, which is what Slot means -xlinka
        Register(
            "Lumora.Core.Assets.ImageProvider",
            replacementTypeName: null,
            minVersion: 0,
            maxVersion: 0,
            transformData: MigratePictureWrap);

        // GRID AND CONE LAYOUT. older grids were wound to face +Z against their -Z normals with V counting up,
        // older cones ran the seam from +X with V counting up. those saves keep drawing that way -xlinka
        Register(
            "Lumora.Core.Components.Meshes.GridMesh",
            replacementTypeName: null,
            minVersion: 0,
            maxVersion: 0,
            transformData: KeepLegacyLayout);
        Register(
            "Lumora.Core.Components.Meshes.ConeMesh",
            replacementTypeName: null,
            minVersion: 0,
            maxVersion: 0,
            transformData: KeepLegacyLayout);
    }

    private static DataTreeNode KeepLegacyLayout(DataTreeNode node)
    {
        if (node is not DataTreeDictionary dictionary)
            return node;

        var migrated = new DataTreeDictionary();
        foreach (var (key, child) in dictionary.Children)
        {
            if (key != "LegacyLayout")
                migrated.Add(key, child);
        }
        migrated.Add("LegacyLayout", new DataTreeValue(true));
        return migrated;
    }

    private static DataTreeNode MigratePictureWrap(DataTreeNode node)
    {
        if (node is not DataTreeDictionary dictionary)
            return node;

        bool used = dictionary.TryGetNode("UseWrapModes") is DataTreeValue { IsNull: false } u && u.Extract<bool>();
        var migrated = new DataTreeDictionary();
        foreach (var (key, child) in dictionary.Children)
        {
            if (key == "UseWrapModes" || (!used && key is "WrapModeU" or "WrapModeV"))
                continue;
            migrated.Add(key, child);
        }
        if (!used)
        {
            migrated.Add("WrapModeU", DataTreeValue.RawString("Slot"));
            migrated.Add("WrapModeV", DataTreeValue.RawString("Slot"));
        }
        else
        {
            // a ticked save that left a wrap out had the old default
            if (!migrated.ContainsKey("WrapModeU"))
                migrated.Add("WrapModeU", DataTreeValue.RawString("Repeat"));
            if (!migrated.ContainsKey("WrapModeV"))
                migrated.Add("WrapModeV", DataTreeValue.RawString("Repeat"));
        }
        return migrated;
    }

    private static DataTreeNode MigrateUnlitCulling(DataTreeNode node)
    {
        if (node is not DataTreeDictionary dictionary)
            return node;

        string blend = dictionary.TryGetNode("BlendMode") is DataTreeValue { IsNull: false } b ? b.Extract<string>() : "Opaque";
        if (blend is not ("Alpha" or "Transparent" or "Additive" or "Multiply"))
            return node;
        string culling = dictionary.TryGetNode("Culling") is DataTreeValue { IsNull: false } c ? c.Extract<string>() : "Back";
        if (culling != "Back")
            return node;

        var migrated = new DataTreeDictionary();
        foreach (var (key, child) in dictionary.Children)
        {
            if (key != "Culling")
                migrated.Add(key, child);
        }
        migrated.Add("Culling", DataTreeValue.RawString("None"));
        return migrated;
    }

    private static DataTreeNode MigrateCapsuleHeight(DataTreeNode node)
    {
        if (node is not DataTreeDictionary dictionary)
            return node;

        // old defaults 0.25 radius, 0.5 height for a save that left either out
        float radius = dictionary.TryGetNode("Radius") is DataTreeValue { IsNull: false } r ? r.Extract<float>() : 0.25f;
        float straight = dictionary.TryGetNode("Height") is DataTreeValue { IsNull: false } h ? h.Extract<float>() : 0.5f;
        float tipToTip = System.MathF.Max(0f, straight) + 2f * System.MathF.Max(0f, radius);

        var migrated = new DataTreeDictionary();
        foreach (var (key, child) in dictionary.Children)
        {
            if (key != "Height")
                migrated.Add(key, child);
        }
        migrated.Add("Height", tipToTip);
        return migrated;
    }

    private const string PlaybackMember = "Playback";

    private static DataTreeNode MigrateLoosePlayback(DataTreeNode node)
    {
        if (node is not DataTreeDictionary dictionary)
            return node;

        // already current shape, or nothing old to carry
        if (dictionary.ContainsKey(PlaybackMember))
            return node;
        if (!dictionary.ContainsKey("AnchorPosition") && !dictionary.ContainsKey("Playing"))
            return node;

        var playback = new DataTreeDictionary();
        playback.Add("Playing", dictionary.ExtractOrDefault("Playing", false));
        // the loose form defaulted to looping, the consolidated member to a single play. carry it explicitly or every
        // old clip comes back one-shot
        playback.Add("Loop", DataTreeValue.RawString(LoopModeName(dictionary)));
        playback.Add("Position", dictionary.ExtractOrDefault("AnchorPosition", 0f));
        playback.Add("Speed", dictionary.ExtractOrDefault("Speed", 1f));

        var migrated = new DataTreeDictionary();
        foreach (var (key, child) in dictionary.Children)
        {
            if (key is "Playing" or "Speed" or "WrapMode" or "AnchorPosition" or "AnchorTicks")
                continue;
            migrated.Add(key, child);
        }
        migrated.Add(PlaybackMember, playback);
        return migrated;
    }

    private static string LoopModeName(DataTreeDictionary dictionary)
    {
        if (dictionary.TryGetNode("WrapMode") is DataTreeValue { IsNull: false } value)
        {
            var name = value.Extract<string>();
            if (!string.IsNullOrEmpty(name) && Enum.TryParse<PlaybackLoopMode>(name, out var parsed))
                return parsed.ToString();
        }
        return PlaybackLoopMode.Loop.ToString();
    }
}
