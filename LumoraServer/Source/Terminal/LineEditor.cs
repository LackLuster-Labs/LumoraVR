// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Server.Commands;

namespace Lumora.Server.Terminal;

// the input line on its own, no terminal in here so it can be driven key by key from anywhere. history stays in
// memory only, commands carry names and moderation text that have no business in a file - xlinka
public sealed class LineEditor
{
    public const int HistoryDepth = 200;

    private readonly StringBuilder _buffer = new();
    private readonly List<string> _history = new();
    private int _historyAt = -1;
    private string _draft = string.Empty;

    public string Text => _buffer.ToString();
    public int Cursor { get; private set; }
    public IReadOnlyList<string> History => _history;

    public void Insert(char c)
    {
        if (c < ' ')
            return;
        _buffer.Insert(Cursor, c);
        Cursor++;
    }

    public void Insert(string text)
    {
        foreach (char c in text)
            Insert(c);
    }

    public void Backspace()
    {
        if (Cursor == 0)
            return;
        _buffer.Remove(Cursor - 1, 1);
        Cursor--;
    }

    public void Delete()
    {
        if (Cursor < _buffer.Length)
            _buffer.Remove(Cursor, 1);
    }

    public void Left() => Cursor = System.Math.Max(0, Cursor - 1);

    public void Right() => Cursor = System.Math.Min(_buffer.Length, Cursor + 1);

    public void Home() => Cursor = 0;

    public void End() => Cursor = _buffer.Length;

    public void KillToStart()
    {
        _buffer.Remove(0, Cursor);
        Cursor = 0;
    }

    public void KillToEnd() => _buffer.Remove(Cursor, _buffer.Length - Cursor);

    public void DeleteWordBack()
    {
        int start = Cursor;
        while (start > 0 && _buffer[start - 1] == ' ')
            start--;
        while (start > 0 && _buffer[start - 1] != ' ')
            start--;
        _buffer.Remove(start, Cursor - start);
        Cursor = start;
    }

    public void Clear()
    {
        _buffer.Clear();
        Cursor = 0;
        _historyAt = -1;
    }

    // the line as typed, into history unless blank or the same as the last one - xlinka
    public string Submit()
    {
        string line = _buffer.ToString();
        if (line.Trim().Length > 0 && (_history.Count == 0 || _history[^1] != line))
        {
            _history.Add(line);
            if (_history.Count > HistoryDepth)
                _history.RemoveAt(0);
        }
        Clear();
        return line;
    }

    public void Up()
    {
        if (_history.Count == 0)
            return;
        if (_historyAt < 0)
        {
            _draft = _buffer.ToString();
            _historyAt = _history.Count - 1;
        }
        else if (_historyAt > 0)
        {
            _historyAt--;
        }
        Set(_history[_historyAt]);
    }

    public void Down()
    {
        if (_historyAt < 0)
            return;
        if (_historyAt < _history.Count - 1)
        {
            _historyAt++;
            Set(_history[_historyAt]);
            return;
        }
        _historyAt = -1;
        Set(_draft);
    }

    private void Set(string text)
    {
        _buffer.Clear();
        _buffer.Append(text);
        Cursor = _buffer.Length;
    }

    // completes the word under the cursor. null when it did it alone, else the choices to show - xlinka
    public IReadOnlyList<string>? Complete(Func<IReadOnlyList<string>, string, IEnumerable<string>> candidates)
    {
        string before = _buffer.ToString(0, Cursor);
        int start = 0;
        bool quoted = false;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i] == '"')
                quoted = !quoted;
            else if (before[i] == ' ' && !quoted)
                start = i + 1;
        }
        string partial = before.Substring(start).Trim('"');
        var done = CommandText.Split(before.Substring(0, start));

        var matches = new List<string>();
        foreach (var candidate in candidates(done, partial))
        {
            if (candidate.StartsWith(partial, StringComparison.OrdinalIgnoreCase) && !matches.Contains(candidate))
                matches.Add(candidate);
        }
        if (matches.Count == 0)
            return Array.Empty<string>();

        string common = matches[0];
        foreach (var match in matches)
            common = Common(common, match);
        string replacement = matches.Count == 1 ? Quote(matches[0]) + " " : (common.Contains(' ') ? "\"" + common : common);
        if (common.Length >= partial.Length)
        {
            _buffer.Remove(start, Cursor - start);
            _buffer.Insert(start, replacement);
            Cursor = start + replacement.Length;
        }
        if (matches.Count == 1 || common.Length > partial.Length)
            return null;
        matches.Sort(StringComparer.OrdinalIgnoreCase);
        return matches;
    }

    private static string Quote(string word) => word.Contains(' ') ? "\"" + word + "\"" : word;

    private static string Common(string a, string b)
    {
        int n = 0;
        while (n < a.Length && n < b.Length && char.ToLowerInvariant(a[n]) == char.ToLowerInvariant(b[n]))
            n++;
        return a.Substring(0, n);
    }
}
