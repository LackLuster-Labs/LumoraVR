// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// toggles are tri-state, an empty or half-filled entry reads as Inherit
// scale bounds inactive at zero or less
public sealed class PermissionRoleCapEntry : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<string> Role = new();
    public readonly Sync<DataModelPermissionToggle> Spawn = new();
    public readonly Sync<DataModelPermissionToggle> SaveCopy = new();
    public readonly Sync<DataModelPermissionToggle> Export = new();
    public readonly Sync<DataModelPermissionToggle> ToolUse = new();
    public readonly Sync<DataModelPermissionToggle> Touch = new();
    public readonly Sync<float> MinScale = new();
    public readonly Sync<float> MaxScale = new();
    public readonly Sync<DataModelPermissionToggle> Script = new();

    // per feature answers as words, "Kick+ Fly-", a word left out inherits. names not ordinals so a new feature
    // never shifts a saved answer
    public readonly Sync<string> Features = new();

    // loudest voice as the voice modes index plus one, zero inherits
    public readonly Sync<int> VoiceCeiling = new();

    // tool type names joined with commas, empty = any tool Use tools allows, "-" alone = none
    public readonly Sync<string> Tools = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
        WorldPermissionConfig.LockToHost(Role, Spawn, SaveCopy, Export, ToolUse, Touch, MinScale, MaxScale, Script,
            Features, VoiceCeiling, Tools);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Role", Role.Save(control));
        dictionary.Add("Spawn", Spawn.Save(control));
        dictionary.Add("SaveCopy", SaveCopy.Save(control));
        dictionary.Add("Export", Export.Save(control));
        dictionary.Add("ToolUse", ToolUse.Save(control));
        dictionary.Add("Touch", Touch.Save(control));
        dictionary.Add("MinScale", MinScale.Save(control));
        dictionary.Add("MaxScale", MaxScale.Save(control));
        dictionary.Add("Script", Script.Save(control));
        dictionary.Add("Features", Features.Save(control));
        dictionary.Add("VoiceCeiling", VoiceCeiling.Save(control));
        dictionary.Add("Tools", Tools.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        LoadMember(dictionary, "Role", Role, control);
        LoadMember(dictionary, "Spawn", Spawn, control);
        LoadMember(dictionary, "SaveCopy", SaveCopy, control);
        LoadMember(dictionary, "Export", Export, control);
        LoadMember(dictionary, "ToolUse", ToolUse, control);
        LoadMember(dictionary, "Touch", Touch, control);
        LoadMember(dictionary, "MinScale", MinScale, control);
        LoadMember(dictionary, "MaxScale", MaxScale, control);
        LoadMember(dictionary, "Script", Script, control);
        LoadMember(dictionary, "Features", Features, control);
        LoadMember(dictionary, "VoiceCeiling", VoiceCeiling, control);
        LoadMember(dictionary, "Tools", Tools, control);
    }

    internal static void LoadMember(DataTreeDictionary dictionary, string name, SyncElement member, LoadControl control)
    {
        if (dictionary.TryGetNode(name) is { } node)
            member.Load(node, control);
    }

    public override object? GetValueAsObject() => Role.Value;

    internal void OnAnyChange(Action handler)
        => WorldPermissionConfig.Subscribe(handler, Role, Spawn, SaveCopy, Export, ToolUse, Touch, MinScale, MaxScale, Script,
            Features, VoiceCeiling, Tools);

    // FEATURE WORDS
    public DataModelPermissionToggle FeatureState(Lumora.Warden.PermissionFeature feature)
    {
        string text = Features.Value ?? string.Empty;
        string name = feature.ToString();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length == name.Length + 1 && word.StartsWith(name, StringComparison.Ordinal))
                return word[^1] == '+' ? DataModelPermissionToggle.Grant : word[^1] == '-' ? DataModelPermissionToggle.Deny
                    : DataModelPermissionToggle.Inherit;
        }
        return DataModelPermissionToggle.Inherit;
    }

    // host side, inside a config edit
    public void SetFeature(Lumora.Warden.PermissionFeature feature, DataModelPermissionToggle state)
    {
        string name = feature.ToString();
        var words = new System.Collections.Generic.List<string>();
        foreach (var word in (Features.Value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!(word.Length == name.Length + 1 && word.StartsWith(name, StringComparison.Ordinal)))
                words.Add(word);
        }
        if (state == DataModelPermissionToggle.Grant)
            words.Add(name + "+");
        else if (state == DataModelPermissionToggle.Deny)
            words.Add(name + "-");
        string joined = string.Join(" ", words);
        if (Features.Value != joined)
            Features.Value = joined;
    }

    // every word read back into the gates table, an unknown name is a feature this build lacks and gets skipped
    internal void CopyFeaturesTo(System.Collections.Generic.Dictionary<Lumora.Warden.PermissionFeature, DataModelPermissionToggle> into)
    {
        into.Clear();
        foreach (var word in (Features.Value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length < 2 || (word[^1] != '+' && word[^1] != '-'))
                continue;
            if (!Enum.TryParse<Lumora.Warden.PermissionFeature>(word.AsSpan(0, word.Length - 1), out var feature)
                || !Enum.IsDefined(feature))
                continue;
            into[feature] = word[^1] == '+' ? DataModelPermissionToggle.Grant : DataModelPermissionToggle.Deny;
        }
    }

    public const string NoTools = "-";

    // null = no list
    public string[]? ToolList()
    {
        string text = Tools.Value ?? string.Empty;
        if (text.Length == 0)
            return null;
        var kinds = new System.Collections.Generic.List<string>();
        foreach (var kind in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (kind != NoTools && !kinds.Contains(kind))
                kinds.Add(kind);
        }
        return kinds.ToArray();
    }

    public void SetToolList(System.Collections.Generic.IReadOnlyCollection<string>? kinds)
    {
        string joined = kinds == null ? string.Empty : kinds.Count == 0 ? NoTools : string.Join(",", kinds);
        if (Tools.Value != joined)
            Tools.Value = joined;
    }
}
