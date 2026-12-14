// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

// Text uses the standard indexed placeholders and plural forms.
public sealed class PhrasebookEntry : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<string> Key = new(string.Empty);

    // en, de, pt-BR
    public readonly Sync<string> Language = new(LocaleManager.BaseLocale);

    public readonly Sync<string> Text = new(string.Empty);

    internal Phrasebook? Owner;

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
        Key.Changed += OnFieldChanged;
        Language.Changed += OnFieldChanged;
        Text.Changed += OnFieldChanged;
    }

    private void OnFieldChanged(IChangeable member) => Owner?.EntryChanged();

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not PhrasebookEntry other || ReferenceEquals(other, this))
            return;
        copyChild(other.Key, Key);
        copyChild(other.Language, Language);
        copyChild(other.Text, Text);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Key", Key.Save(control));
        dictionary.Add("Language", Language.Save(control));
        dictionary.Add("Text", Text.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Key") is { } keyNode)
            Key.Load(keyNode, control);
        if (dictionary.TryGetNode("Language") is { } languageNode)
            Language.Load(languageNode, control);
        if (dictionary.TryGetNode("Text") is { } textNode)
            Text.Load(textNode, control);
    }

    public override object? GetValueAsObject() => Text.Value;
}
