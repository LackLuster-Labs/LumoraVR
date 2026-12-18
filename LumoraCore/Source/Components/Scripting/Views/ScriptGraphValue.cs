// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Scripting;

// plain value = the JSON a packed graph holds, goes through pack and unpack untouched
// bound object, "var" and "fn" = a reference not a binding number so duplicate and save remap it -xlinka
public sealed class ScriptGraphValue : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<string> Port = new();
    public readonly Sync<string> Json = new();
    public readonly SyncRef<IWorldElement> Reference = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Port", Port.Save(control));
        dictionary.Add("Json", Json.Save(control));
        dictionary.Add("Reference", Reference.Save(control));
        return dictionary;
    }

    // true for ports that tell a lost binding from none, [TellsUnwired] inputs or a sourced events source
    // unset listens on the nodes own slot
    internal static bool TellsLost(ScriptGraphNode node, string? port)
    {
        if (node.Overload is not { } overload || port == null)
            return false;
        if (port == "source" && overload.Definition.TakesSource)
            return true;
        int input = overload.InputIndex(port);
        return input >= 0 && overload.Inputs[input].TellsUnwired;
    }

    // the bound target didn't come back, left empty it would read as never bound
    private void KeepLostBinding()
    {
        if (IsDestroyed || !Reference.Value.IsNull || !string.IsNullOrEmpty(Json.Value))
            return;
        for (IWorldElement? owner = Parent; owner != null; owner = (owner as SyncElement)?.Parent)
        {
            if (owner is not ScriptGraphNode node)
                continue;
            if (TellsLost(node, Port.Value))
                Json.Value = "null";
            return;
        }
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Port") is { } portNode)
            Port.Load(portNode, control);
        if (dictionary.TryGetNode("Json") is { } jsonNode)
            Json.Load(jsonNode, control);
        if (dictionary.TryGetNode("Reference") is { } referenceNode)
        {
            Reference.Load(referenceNode, control);
            if (referenceNode is DataTreeValue { IsNull: false })
                control.OnLoaded(KeepLostBinding);
        }
    }

    public override object? GetValueAsObject() => Json.Value;

    // the last text read and what it read as. every check of a graph read every constant again, a json document a
    // value, a third of a 3000 node check and most of its garbage. kept as one object so a reader on another thread
    // never pairs a text with another text's value - xlinka
    private sealed record ParsedText(string Text, Lumora.Script.GraphValue Value);

    private ParsedText? _parsed;

    internal Lumora.Script.GraphValue ParseJson(string json)
    {
        if (_parsed is { } parsed && string.Equals(parsed.Text, json, System.StringComparison.Ordinal))
            return parsed.Value;
        var value = Lumora.Script.GraphValue.ParseJson(json);
        _parsed = new ParsedText(json, value);
        return value;
    }
}
