// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Script.LoomSharp;

// Attach statement comments to its first node without changing node order. Statements with no node pass comments forward; trailing comments belong to the file. - xlinka
// Stored line tags: / above, > end-of-line, ^ file header, $ file footer, = text alias. - xlinka
public static class LoomNotes
{
    public readonly record struct Kept(string? Note, string? EndNote, string? Header, string? Footer, string? Name)
    {
        public bool IsEmpty => Note == null && EndNote == null && Header == null && Footer == null && Name == null;
    }

    public readonly record struct Placed(LoomSyntax Site, string? Note, string? EndNote);

    // the node making site of every statement or item that carries a comment, in text order, with what it carries
    public static List<Placed> Collect(LoomUnit unit, out string? footer)
    {
        var walk = new Walk();
        foreach (var item in unit.Items)
            walk.Item(item);
        footer = Join(unit.Footer, walk.TakePending());
        return walk.Placed;
    }

    // the node a statement or item makes first, null when it makes none
    public static LoomSyntax? OwnerOf(LoomSyntax syntax) => syntax switch
    {
        LoomDeclarationItem declaration => declaration,
        LoomLetItem let => let.Value is LoomCall or LoomOperator ? let.Value : null,
        LoomEventItem on => on.Call,
        LoomFunctionItem function => function,
        LoomChainItem chain => chain.Body.Statements.Count > 0 ? OwnerOf(chain.Body.Statements[0]) : null,
        LoomRawItem raw => raw,
        LoomTopItem top => top.Value is LoomCall or LoomOperator ? top.Value : null,
        LoomNodeStatement { Keyword: null } node => node.Call,
        LoomNodeStatement node => node,
        LoomAssignStatement assign => assign,
        LoomReturnStatement back => back,
        _ => null,
    };

    private sealed class Walk
    {
        public readonly List<Placed> Placed = new();
        private readonly Dictionary<LoomSyntax, int> _at = new(ReferenceEqualityComparer.Instance);
        private string? _pending;

        public string? TakePending()
        {
            var pending = _pending;
            _pending = null;
            return pending;
        }

        public void Item(LoomItem item)
        {
            Take(item);
            switch (item)
            {
                case LoomEventItem on:
                    Block(on.Body);
                    break;
                case LoomFunctionItem function:
                    Block(function.Body);
                    break;
                case LoomChainItem chain:
                    Block(chain.Body);
                    break;
            }
        }

        private void Block(LoomBlock block)
        {
            LoomSyntaxException.Room(block.Span);
            foreach (var statement in block.Statements)
            {
                Take(statement);
                if (statement is not LoomNodeStatement node)
                    continue;
                foreach (var exit in node.Exits)
                    Block(exit.Block);
                if (node.Main != null)
                    Block(node.Main);
                if (node.Else != null)
                    Block(node.Else);
                foreach (var step in node.Steps)
                    Block(step);
            }
        }

        private void Take(LoomSyntax syntax)
        {
            if (syntax.Note == null && syntax.EndNote == null)
                return;
            var owner = OwnerOf(syntax);
            if (owner == null)
            {
                _pending = Join(_pending, Join(syntax.Note, syntax.EndNote));
                return;
            }
            string? note = Join(TakePending(), syntax.Note);
            if (_at.TryGetValue(owner, out int index))
            {
                var was = Placed[index];
                Placed[index] = new Placed(owner, Join(was.Note, note), JoinEnd(was.EndNote, syntax.EndNote));
                return;
            }
            _at[owner] = Placed.Count;
            Placed.Add(new Placed(owner, note, syntax.EndNote));
        }
    }

    public static string? Join(string? a, string? b) => a == null ? b : b == null ? a : a + "\n" + b;

    public static string? JoinEnd(string? a, string? b) => a == null ? b : b == null ? a : a + " //" + b;

    // what a comment reads back as once printed: lines without returns or trailing space, an end note on one line
    public static string? Clean(string? note)
    {
        if (note == null)
            return null;
        var lines = note.Replace("\r", string.Empty).Split('\n');
        for (int i = 0; i < lines.Length; i++)
            lines[i] = lines[i].TrimEnd();
        return string.Join("\n", lines);
    }

    public static string? CleanEnd(string? note) => note?.Replace("\r", string.Empty).Replace('\n', ' ').TrimEnd();

    public static string Pack(in Kept kept)
    {
        if (kept.IsEmpty)
            return string.Empty;
        var text = new StringBuilder();
        if (kept.Name != null)
            Lines(text, '=', kept.Name);
        if (kept.Header != null)
            Lines(text, '^', kept.Header);
        if (kept.Note != null)
            Lines(text, '/', kept.Note);
        if (kept.EndNote != null)
            Lines(text, '>', kept.EndNote);
        if (kept.Footer != null)
            Lines(text, '$', kept.Footer);
        return text.ToString();
    }

    private static void Lines(StringBuilder text, char tag, string value)
    {
        foreach (var line in value.Replace("\r", string.Empty).Split('\n'))
        {
            if (text.Length > 0)
                text.Append('\n');
            text.Append(tag).Append(line);
        }
    }

    // a line with no tag reads as one above the node, so plain words typed in by hand still show
    public static Kept Unpack(string? packed)
    {
        if (string.IsNullOrEmpty(packed))
            return default;
        string? note = null, end = null, header = null, footer = null, name = null;
        foreach (var raw in packed.Replace("\r", string.Empty).Split('\n'))
        {
            char tag = raw.Length > 0 ? raw[0] : '\0';
            string rest = raw.Length > 0 ? raw[1..] : string.Empty;
            switch (tag)
            {
                case '/':
                    note = Join(note, rest);
                    break;
                case '>':
                    end = JoinEnd(end, rest);
                    break;
                case '^':
                    header = Join(header, rest);
                    break;
                case '$':
                    footer = Join(footer, rest);
                    break;
                case '=':
                    if (LoomSpelling.IsSymbol(rest))
                        name = rest;
                    break;
                default:
                    note = Join(note, raw.Length > 0 && raw[0] != ' ' ? " " + raw : raw);
                    break;
            }
        }
        return new Kept(note, end, header, footer, name);
    }

    // what a card shows, the words without the slashes, first lines first
    public static string Shown(in Kept kept)
    {
        var text = new StringBuilder();
        foreach (var part in new[] { kept.Note, kept.EndNote })
        {
            if (part == null)
                continue;
            foreach (var line in part.Split('\n'))
            {
                var words = line.Trim();
                if (words.Length == 0)
                    continue;
                if (text.Length > 0)
                    text.Append(' ');
                text.Append(words);
            }
        }
        return text.ToString();
    }
}
