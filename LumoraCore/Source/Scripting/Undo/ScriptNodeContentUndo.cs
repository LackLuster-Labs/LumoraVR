// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;

namespace Lumora.Core.Scripting;

// entries are append-only: undo restores old entries by index and clears appended ones - xlinka
internal sealed class ScriptNodeContentUndo : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    internal readonly record struct Entry(string Port, string Json, RefID Reference);

    internal readonly record struct Link(string Port, RefID Node, string NodePort);

    internal sealed class Content
    {
        public string Type = string.Empty;
        public string Signature = string.Empty;
        public int Version;
        public string Note = string.Empty;
        public Entry[] Values = Array.Empty<Entry>();
        public Link[] Inputs = Array.Empty<Link>();
        public Link[] Exits = Array.Empty<Link>();
    }

    private ScriptGraphNode _node;
    private readonly Content _before;
    private readonly Content _after;
    private readonly LocaleText _step;

    public ScriptNodeContentUndo(ScriptGraphNode node, Content before, Content after, LocaleText step)
    {
        _node = node;
        _before = before;
        _after = after;
        _step = step;
    }

    public string Description => _step.Resolve();

    public LocaleText LocalizedDescription => _step;

    public static Content Capture(ScriptGraphNode node)
    {
        var content = new Content
        {
            Type = node.NodeType.Value ?? string.Empty,
            Signature = node.Signature.Value ?? string.Empty,
            Version = node.Version.Value,
            Note = node.Note.Value ?? string.Empty,
            Values = new Entry[node.Values.Count],
            Inputs = new Link[node.Inputs.Count],
            Exits = new Link[node.Exits.Count],
        };
        for (int i = 0; i < content.Values.Length; i++)
        {
            var value = node.Values[i];
            content.Values[i] = new Entry(value.Port.Value ?? string.Empty, value.Json.Value ?? string.Empty, value.Reference.Value);
        }
        for (int i = 0; i < content.Inputs.Length; i++)
            content.Inputs[i] = LinkOf(node.Inputs[i]);
        for (int i = 0; i < content.Exits.Length; i++)
            content.Exits[i] = LinkOf(node.Exits[i]);
        return content;
    }

    private static Link LinkOf(ScriptGraphWire wire) => new(wire.Port.Value ?? string.Empty, wire.Node.Value, wire.NodePort.Value ?? string.Empty);

    public bool Undo() => Put(_before);

    public bool Redo() => Put(_after);

    private bool Put(Content content)
    {
        var node = _node;
        if (node == null || node.IsDestroyed)
            return false;
        try
        {
            bool header = node.NodeType.Value != content.Type || node.Signature.Value != content.Signature || node.Version.Value != content.Version;
            if (node.NodeType.Value != content.Type)
                node.NodeType.Value = content.Type;
            if (node.Signature.Value != content.Signature)
                node.Signature.Value = content.Signature;
            if (node.Version.Value != content.Version)
                node.Version.Value = content.Version;
            if ((node.Note.Value ?? string.Empty) != content.Note)
                node.Note.Value = content.Note;

            for (int i = 0; i < content.Values.Length; i++)
            {
                var entry = i < node.Values.Count ? node.Values[i] : node.Values.Add();
                var want = content.Values[i];
                if (entry.Port.Value != want.Port)
                    entry.Port.Value = want.Port;
                if (entry.Json.Value != want.Json)
                    entry.Json.Value = want.Json;
                if (entry.Reference.Value != want.Reference)
                    entry.Reference.Value = want.Reference;
            }
            for (int i = content.Values.Length; i < node.Values.Count; i++)
            {
                var spare = node.Values[i];
                if (!string.IsNullOrEmpty(spare.Json.Value))
                    spare.Json.Value = string.Empty;
                if (!spare.Reference.Value.IsNull)
                    spare.Reference.Value = RefID.Null;
            }
            PutLinks(node.Inputs, content.Inputs);
            PutLinks(node.Exits, content.Exits);

            if (header)
            {
                node.Slot.Name.Value = node.Title;
                ScriptGraphEditing.FitNodeBody(node);
            }
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void PutLinks(SyncList<ScriptGraphWire> list, Link[] links)
    {
        for (int i = 0; i < links.Length; i++)
        {
            var wire = i < list.Count ? list[i] : list.Add();
            var want = links[i];
            if (wire.Port.Value != want.Port)
                wire.Port.Value = want.Port;
            if (wire.Node.Value != want.Node)
                wire.Node.Value = want.Node;
            if (wire.NodePort.Value != want.NodePort)
                wire.NodePort.Value = want.NodePort;
        }
        for (int i = links.Length; i < list.Count; i++)
        {
            var spare = list[i];
            if (!spare.Node.Value.IsNull)
                spare.Node.Value = RefID.Null;
            if (!string.IsNullOrEmpty(spare.NodePort.Value))
                spare.NodePort.Value = string.Empty;
        }
    }

    public void OnEvicted()
    {
    }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && _node?.Slot is { } own && UndoTargets.Touches(own, slot);

    // an undo elsewhere rebuilt this node or one it pointed at under fresh ids
    public void Retarget(UndoForward forward)
    {
        _node = forward.Live(_node)!;
        Follow(_before, forward);
        Follow(_after, forward);
    }

    private static void Follow(Content content, UndoForward forward)
    {
        for (int i = 0; i < content.Values.Length; i++)
        {
            var entry = content.Values[i];
            if (!entry.Reference.IsNull)
                content.Values[i] = entry with { Reference = forward.Follow(entry.Reference) };
        }
        for (int i = 0; i < content.Inputs.Length; i++)
            content.Inputs[i] = Followed(content.Inputs[i], forward);
        for (int i = 0; i < content.Exits.Length; i++)
            content.Exits[i] = Followed(content.Exits[i], forward);
    }

    private static Link Followed(Link link, UndoForward forward)
        => link.Node.IsNull ? link : link with { Node = forward.Follow(link.Node) };
}
