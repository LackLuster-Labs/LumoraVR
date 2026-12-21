// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Lumora.Server.Logging;
using Lumora.Server.Stats;

namespace Lumora.Server.Terminal;

// one writer thread owns the terminal, everything else hands it lines. the frame never waits on the console: a full
// queue drops info and debug lines and says how many, warnings and errors wait a moment for room - xlinka
public sealed class ServerConsole : IDisposable
{
    private enum ItemKind
    {
        Log,
        Reply,
        Line,
        Redraw,
        EnterTop,
        LeaveTop,
        Echo,
    }

    private readonly record struct Item(ItemKind Kind, LogEntry Entry, string? Text, bool Problem);

    private const int QueueCap = 8192;
    private const int TopBacklogCap = 200;
    private static readonly TimeSpan SecondPress = TimeSpan.FromSeconds(3);

    private readonly BlockingCollection<Item> _items = new(new ConcurrentQueue<Item>(), QueueCap);
    private readonly TextWriter _out;
    private readonly TextReader _in;
    private readonly LineEditor _editor = new();
    private readonly object _editorGate = new();
    private readonly Queue<string> _topBacklog = new();
    private Thread? _writer;
    private Thread? _reader;
    private volatile bool _stopping;
    private volatile bool _inTop;
    private volatile int _topFocus = 1;
    private volatile TopPanel _panel = TopPanel.All;
    private List<string>? _shownTop;
    private int _topWarnings;
    private long _dropped;
    private DateTime _lastStopPress = DateTime.MinValue;

    public ConsoleKind Kind { get; private set; }
    public bool Colour { get; }

    public Func<string> PromptLabel { get; set; } = () => "lumora> ";
    public Action<string>? LineEntered { get; set; }
    public Func<IReadOnlyList<string>, string, IEnumerable<string>>? Completions { get; set; }
    public Func<ServerStats>? Stats { get; set; }
    // true = asked twice, stop now - xlinka
    public Action<bool>? StopAsked { get; set; }

    public bool InTop => _inTop;

    public ServerConsole(ConsoleKind kind, bool colour, TextWriter output, TextReader input)
    {
        Kind = kind;
        Colour = colour;
        _out = output;
        _in = input;
    }

    public void Start()
    {
        if (Kind == ConsoleKind.Prompt && !PrepareTerminal())
            Kind = ConsoleKind.Plain;
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Server console out" };
        _writer.Start();
        _reader = new Thread(Kind == ConsoleKind.Prompt ? KeyLoop : LineLoop) { IsBackground = true, Name = "Server console in" };
        _reader.Start();
        if (Kind == ConsoleKind.Prompt)
            Post(new Item(ItemKind.Redraw, default, null, false));
    }

    // any thread - xlinka
    public void Log(LogEntry entry)
    {
        var item = new Item(ItemKind.Log, entry, null, false);
        if (_items.IsAddingCompleted)
            return;
        bool added = entry.Level >= ServerLogLevel.Warn ? TryAdd(item, 50) : TryAdd(item, 0);
        if (!added)
            Interlocked.Increment(ref _dropped);
    }

    public void Reply(string text, bool problem = false) => Post(new Item(ItemKind.Reply, default, text, problem));

    // exactly this text on a line of its own, the ready line panels wait for - xlinka
    public void Line(string text) => Post(new Item(ItemKind.Line, default, text, false));

    public void EnterTop(int focusWorld)
    {
        if (Kind != ConsoleKind.Prompt)
            return;
        _topFocus = System.Math.Max(1, focusWorld);
        _panel = TopPanel.All;
        Post(new Item(ItemKind.EnterTop, default, null, false));
    }

    public void LeaveTop() => Post(new Item(ItemKind.LeaveTop, default, null, false));

    private void Post(Item item)
    {
        if (!TryAdd(item, 200))
            Interlocked.Increment(ref _dropped);
    }

    private bool TryAdd(Item item, int waitMs)
    {
        try
        {
            return _items.TryAdd(item, waitMs);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose() => Stop(TimeSpan.FromSeconds(2));

    // what's queued goes out, the screen comes back the way it was - xlinka
    public void Stop(TimeSpan wait)
    {
        if (_stopping)
            return;
        _stopping = true;
        _items.CompleteAdding();
        _writer?.Join(wait);
        try
        {
            if (_inTop)
                _out.Write(Ansi.AltScreenOff + Ansi.ShowCursor);
            if (Kind == ConsoleKind.Prompt)
                _out.Write("\r" + Ansi.ClearLine);
            _out.Flush();
        }
        catch (IOException)
        {
        }
    }

    // OUTPUT - xlinka

    private void WriteLoop()
    {
        var batch = new StringBuilder(4096);
        while (true)
        {
            Item item;
            bool got;
            try
            {
                got = _items.TryTake(out item, _inTop ? 500 : 1000);
            }
            catch (InvalidOperationException)
            {
                break;
            }
            if (!got)
            {
                if (_items.IsCompleted)
                    break;
                if (_inTop)
                {
                    try
                    {
                        DrawTop(batch);
                        Flush(batch);
                    }
                    catch (IOException)
                    {
                        batch.Clear();
                    }
                }
                continue;
            }
            try
            {
                Handle(item, batch);
                for (int more = 0; more < 256 && _items.TryTake(out var next); more++)
                    Handle(next, batch);
                long dropped = Interlocked.Exchange(ref _dropped, 0);
                if (dropped > 0)
                    Above(batch, Format(new LogEntry(DateTime.Now, ServerLogLevel.Warn, LogCategories.Server,
                        $"{dropped} console lines dropped while the console was behind, the log file has them", Note: true)));
                Flush(batch);
            }
            catch (IOException)
            {
                // the terminal went away, a service keeps running without one - xlinka
            }
        }
        try
        {
            Flush(batch);
        }
        catch (IOException)
        {
        }
    }

    private void Handle(Item item, StringBuilder batch)
    {
        switch (item.Kind)
        {
            case ItemKind.Log:
                var line = Format(item.Entry);
                if (_inTop)
                    KeepForLater(line, item.Entry.Level);
                else
                    Above(batch, line);
                break;
            case ItemKind.Reply:
                string reply = ReplyText(item.Text ?? string.Empty, item.Problem);
                if (_inTop)
                    KeepForLater(reply, item.Problem ? ServerLogLevel.Warn : ServerLogLevel.Info);
                else
                    Above(batch, reply);
                break;
            case ItemKind.Line:
                Above(batch, item.Text ?? string.Empty);
                break;
            case ItemKind.Echo:
                Above(batch, item.Text ?? string.Empty);
                break;
            case ItemKind.Redraw:
                if (_inTop)
                    DrawTop(batch);
                else if (Kind == ConsoleKind.Prompt)
                    batch.Append('\r').Append(Ansi.ClearLine).Append(PromptLine());
                break;
            case ItemKind.EnterTop:
                if (!_inTop)
                {
                    batch.Append("\r").Append(Ansi.ClearLine).Append(Ansi.AltScreenOn).Append(Ansi.HideCursor).Append(Ansi.Home).Append(Ansi.ClearBelow);
                    _shownTop = null;
                    _topWarnings = 0;
                    _inTop = true;
                    DrawTop(batch);
                }
                break;
            case ItemKind.LeaveTop:
                if (_inTop)
                {
                    _inTop = false;
                    batch.Append(Ansi.AltScreenOff).Append(Ansi.ShowCursor);
                    int kept = _topBacklog.Count;
                    while (_topBacklog.Count > 0)
                        batch.Append(_topBacklog.Dequeue()).Append('\n');
                    if (kept >= TopBacklogCap)
                        batch.Append(Ansi.Render(Dim("(older lines from while the live view was up are in the log file)"), Colour)).Append('\n');
                    if (Kind == ConsoleKind.Prompt)
                        batch.Append(PromptLine());
                }
                break;
        }
    }

    private void KeepForLater(string line, ServerLogLevel level)
    {
        if (level >= ServerLogLevel.Warn)
            _topWarnings++;
        _topBacklog.Enqueue(line);
        while (_topBacklog.Count > TopBacklogCap)
            _topBacklog.Dequeue();
    }

    // a line over the pinned prompt, which comes back under it - xlinka
    private void Above(StringBuilder batch, string line)
    {
        if (Kind == ConsoleKind.Prompt)
        {
            if (batch.Length == 0)
                batch.Append(Ansi.SyncOn);
            batch.Append('\r').Append(Ansi.ClearLine);
        }
        batch.Append(line).Append('\n');
    }

    private void Flush(StringBuilder batch)
    {
        if (batch.Length == 0)
            return;
        if (Kind == ConsoleKind.Prompt && !_inTop)
        {
            if (batch[^1] == '\n')
                batch.Append(PromptLine());
            batch.Append(Ansi.SyncOff);
        }
        _out.Write(batch.ToString());
        _out.Flush();
        batch.Clear();
    }

    public string Format(LogEntry entry)
    {
        string time = entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string level = ServerLogLevels.Word(entry.Level).PadRight(5);
        string category = entry.Category.PadRight(6);
        string text = entry.Text;
        if (!Colour)
            return $"{time} {level} {category} {Ansi.Render(text, false)}";
        string tint = entry.Level switch
        {
            ServerLogLevel.Warn => Ansi.Yellow,
            ServerLogLevel.Error => Ansi.Red,
            ServerLogLevel.Debug => Ansi.Dim,
            _ => string.Empty,
        };
        var built = new StringBuilder(text.Length + 48);
        built.Append(Ansi.Dim).Append(time).Append(Ansi.Reset).Append(' ');
        built.Append(tint).Append(level).Append(tint.Length > 0 ? Ansi.Reset : string.Empty).Append(' ');
        built.Append(Ansi.Cyan).Append(category).Append(Ansi.Reset).Append(' ');
        if (tint.Length > 0)
            built.Append(tint).Append(Ansi.Render(text.Replace(Ansi.BoldClose.ToString(), Ansi.BoldClose + tint), true)).Append(Ansi.Reset);
        else
            built.Append(Ansi.Render(text, true));
        return built.ToString();
    }

    private string ReplyText(string text, bool problem)
    {
        string safe = Ansi.Render(text, Colour);
        return problem && Colour ? Ansi.Yellow + safe + Ansi.Reset : safe;
    }

    private string Dim(string text) => Colour ? Ansi.Dim + text + Ansi.Reset : text;

    private string PromptLine()
    {
        string label = PromptLabel();
        string text;
        int cursor;
        lock (_editorGate)
        {
            text = _editor.Text;
            cursor = _editor.Cursor;
        }
        int room = System.Math.Max(10, Width() - label.Length - 1);
        int start = 0;
        if (text.Length > room)
            start = System.Math.Clamp(cursor - room + 1, 0, text.Length - room);
        string shown = text.Substring(start, System.Math.Min(room, text.Length - start));
        string styled = Colour ? Ansi.Bold + label + Ansi.Reset : label;
        return styled + shown + "\r" + Ansi.Right(label.Length + cursor - start);
    }

    private void DrawTop(StringBuilder batch)
    {
        var stats = Stats?.Invoke() ?? ServerStats.Empty;
        int width = Width(), height = Height();
        var rows = TopRenderer.Render(stats, _topFocus, _panel, width, height, DateTime.Now);
        if (_topWarnings > 0 && rows.Count > 0)
            rows[^1] = TopRenderer.Clip(rows[^1] + $"  {_topWarnings} new warning{(_topWarnings == 1 ? string.Empty : "s")}", width);
        bool sizeChanged = _shownTop == null || _shownTop.Count != rows.Count;
        batch.Append(Ansi.SyncOn);
        if (sizeChanged)
            batch.Append(Ansi.Home).Append(Ansi.ClearBelow);
        for (int i = 0; i < rows.Count; i++)
        {
            if (!sizeChanged && _shownTop![i] == rows[i])
                continue;
            batch.Append(Ansi.MoveTo(i + 1, 1)).Append(Ansi.Render(rows[i], Colour)).Append(Ansi.ClearToEnd);
        }
        batch.Append(Ansi.SyncOff);
        _shownTop = rows;
    }

    private static int Width()
    {
        try
        {
            int width = System.Console.WindowWidth;
            return width > 0 ? width : 120;
        }
        catch (Exception)
        {
            return 120;
        }
    }

    private static int Height()
    {
        try
        {
            int height = System.Console.WindowHeight;
            return height > 0 ? height : 40;
        }
        catch (Exception)
        {
            return 40;
        }
    }

    // INPUT - xlinka

    // no terminal: a line at a time, a panel or a pipe sends commands this way. end of input just stops reading -
    // xlinka
    private void LineLoop()
    {
        while (!_stopping)
        {
            string? line;
            try
            {
                line = _in.ReadLine();
            }
            catch (Exception)
            {
                return;
            }
            if (line == null)
                return;
            if (line.Length > Commands.CommandText.MaxLine)
                line = line.Substring(0, Commands.CommandText.MaxLine);
            if (line.Trim().Length > 0)
                LineEntered?.Invoke(line);
        }
    }

    private void KeyLoop()
    {
        try
        {
            System.Console.TreatControlCAsInput = true;
        }
        catch (Exception)
        {
        }
        while (!_stopping)
        {
            ConsoleKeyInfo key;
            try
            {
                key = System.Console.ReadKey(intercept: true);
            }
            catch (Exception)
            {
                // input went away under us, a line at a time is all that's left - xlinka
                LineLoop();
                return;
            }
            if (_inTop)
                TopKey(key);
            else
                EditKey(key);
        }
    }

    private void TopKey(ConsoleKeyInfo key)
    {
        if (IsStopPress(key))
        {
            LeaveTop();
            return;
        }
        switch (key.Key)
        {
            case ConsoleKey.Q:
            case ConsoleKey.Escape:
                LeaveTop();
                return;
            case ConsoleKey.C:
                _panel = _panel == TopPanel.Components ? TopPanel.All : TopPanel.Components;
                break;
            case ConsoleKey.N:
                _panel = _panel == TopPanel.Network ? TopPanel.All : TopPanel.Network;
                break;
            case ConsoleKey.U:
                _panel = _panel == TopPanel.Users ? TopPanel.All : TopPanel.Users;
                break;
            default:
                if (key.KeyChar is >= '1' and <= '9')
                    _topFocus = key.KeyChar - '0';
                else
                    return;
                break;
        }
        Post(new Item(ItemKind.Redraw, default, null, false));
    }

    private static bool IsStopPress(ConsoleKeyInfo key) => key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0;

    private void EditKey(ConsoleKeyInfo key)
    {
        bool control = (key.Modifiers & ConsoleModifiers.Control) != 0;
        string? submitted = null;
        IReadOnlyList<string>? choices = null;
        string label = PromptLabel();
        lock (_editorGate)
        {
            if (IsStopPress(key))
            {
                if (_editor.Text.Length > 0)
                    _editor.Clear();
                else
                {
                    var now = DateTime.UtcNow;
                    bool second = now - _lastStopPress <= SecondPress;
                    _lastStopPress = now;
                    StopAsked?.Invoke(second);
                }
            }
            else if (control && key.Key == ConsoleKey.A)
                _editor.Home();
            else if (control && key.Key == ConsoleKey.E)
                _editor.End();
            else if (control && key.Key == ConsoleKey.U)
                _editor.KillToStart();
            else if (control && key.Key == ConsoleKey.K)
                _editor.KillToEnd();
            else if (control && key.Key == ConsoleKey.W)
                _editor.DeleteWordBack();
            else
            {
                switch (key.Key)
                {
                    case ConsoleKey.Enter:
                        submitted = _editor.Submit();
                        break;
                    case ConsoleKey.Backspace:
                        _editor.Backspace();
                        break;
                    case ConsoleKey.Delete:
                        _editor.Delete();
                        break;
                    case ConsoleKey.LeftArrow:
                        _editor.Left();
                        break;
                    case ConsoleKey.RightArrow:
                        _editor.Right();
                        break;
                    case ConsoleKey.Home:
                        _editor.Home();
                        break;
                    case ConsoleKey.End:
                        _editor.End();
                        break;
                    case ConsoleKey.UpArrow:
                        _editor.Up();
                        break;
                    case ConsoleKey.DownArrow:
                        _editor.Down();
                        break;
                    case ConsoleKey.Escape:
                        _editor.Clear();
                        break;
                    case ConsoleKey.Tab:
                        if (Completions != null)
                            choices = _editor.Complete(Completions);
                        break;
                    default:
                        if (!control && key.KeyChar >= ' ' && _editor.Text.Length < Commands.CommandText.MaxLine)
                            _editor.Insert(key.KeyChar);
                        break;
                }
            }
        }
        if (submitted != null)
        {
            Post(new Item(ItemKind.Echo, default, (Colour ? Ansi.Dim + label + Ansi.Reset : label) + Ansi.Safe(submitted), false));
            if (submitted.Trim().Length > 0)
                LineEntered?.Invoke(submitted);
        }
        else if (choices is { Count: > 0 })
        {
            Post(new Item(ItemKind.Echo, default, "  " + string.Join("  ", choices), false));
        }
        else
        {
            Post(new Item(ItemKind.Redraw, default, null, false));
        }
    }

    // TERMINAL SETUP - xlinka

    private bool PrepareTerminal()
    {
        if (!OperatingSystem.IsWindows())
            return true;
        try
        {
            var handle = GetStdHandle(-11);
            if (!GetConsoleMode(handle, out uint mode))
                return false;
            const uint VirtualTerminal = 0x0004;
            return (mode & VirtualTerminal) != 0 || SetConsoleMode(handle, mode | VirtualTerminal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int which);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleMode(IntPtr handle, out uint mode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleMode(IntPtr handle, uint mode);
}
