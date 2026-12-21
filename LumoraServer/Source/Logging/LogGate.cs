// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lumora.Server.Logging;

// what reaches the console, in this order: the category's level, the filter, the same line again (counted, not shown),
// then a budget per kind of line so one retry loop can't bury the rest. the log file still gets every line - xlinka
public sealed class LogGate
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    public const int InfoBudget = 3;
    public const int WarnBudget = 3;
    // errors get a bigger budget and a summary that always prints, never just gone - xlinka
    public const int ErrorBudget = 20;
    private const int TableCap = 2048;

    private sealed class Budget
    {
        public DateTime Start;
        public int Count;
        public int Suppressed;
        public string Sample = string.Empty;
        public ServerLogLevel Level;
        public string Category = string.Empty;
    }

    private readonly object _gate = new();
    private readonly Func<DateTime> _clock;
    private readonly Action<LogEntry> _output;
    private readonly Dictionary<string, ServerLogLevel> _levels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Budget> _budgets = new(StringComparer.Ordinal);

    private string? _lastCategory, _lastText;
    private ServerLogLevel _lastLevel;
    private int _run;
    private DateTime _runStart;
    private string? _filter;
    private long _suppressed;

    public LogGate(Func<DateTime> clock, Action<LogEntry> output)
    {
        _clock = clock;
        _output = output;
    }

    public ServerLogLevel DefaultLevel { get; set; } = ServerLogLevel.Info;

    // the engine's own chatter shows from warn up unless its category or "all" says otherwise, the file keeps every
    // line - xlinka
    public ServerLogLevel? EngineLevel { get; set; }

    public ServerLogLevel EngineFloor => EngineLevel ?? ServerLogLevels.Max(DefaultLevel, ServerLogLevel.Warn);

    // lines hidden by the budgets and repeats since start, for the status line - xlinka
    public long Suppressed => System.Threading.Interlocked.Read(ref _suppressed);

    public string? Filter
    {
        get { lock (_gate) return _filter; }
        set { lock (_gate) _filter = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); }
    }

    public void SetLevel(string category, ServerLogLevel? level)
    {
        lock (_gate)
        {
            if (level is { } set)
                _levels[LogCategories.Canonical(category)] = set;
            else
                _levels.Remove(LogCategories.Canonical(category));
        }
    }

    public ServerLogLevel LevelOf(string category, bool engine = false)
    {
        lock (_gate)
            return _levels.TryGetValue(category, out var level) ? level : engine ? EngineFloor : DefaultLevel;
    }

    public IReadOnlyDictionary<string, ServerLogLevel> Levels
    {
        get { lock (_gate) return new Dictionary<string, ServerLogLevel>(_levels); }
    }

    public void Offer(ServerLogLevel level, string category, string text) => Offer(level, category, text, engine: false);

    public void Offer(ServerLogLevel level, string category, string text, bool engine)
    {
        var pending = new List<LogEntry>(2);
        lock (_gate)
        {
            var now = _clock();
            if ((int)level < (int)(_levels.TryGetValue(category, out var floor) ? floor : engine ? EngineFloor : DefaultLevel))
                return;
            if (_filter != null && text.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0
                && category.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0)
                return;

            if (_lastText != null && level == _lastLevel && string.Equals(category, _lastCategory, StringComparison.Ordinal)
                && string.Equals(text, _lastText, StringComparison.Ordinal))
            {
                _run++;
                _suppressed++;
                if (now - _runStart >= Window)
                {
                    pending.Add(RunNote(now));
                    _run = 0;
                    _runStart = now;
                }
                Emit(pending);
                return;
            }
            EndRun(now, pending);
            _lastText = text;
            _lastCategory = category;
            _lastLevel = level;
            _run = 0;
            _runStart = now;

            if (Spend(level, category, text, now, pending))
                pending.Add(new LogEntry(now, level, category, text));
        }
        Emit(pending);
    }

    // once a second from anywhere: a repeat run or a budget that went quiet still owes its count - xlinka
    public void Sweep()
    {
        var pending = new List<LogEntry>();
        lock (_gate)
        {
            var now = _clock();
            if (_run > 0 && now - _runStart >= Window)
            {
                pending.Add(RunNote(now));
                _run = 0;
                _runStart = now;
            }
            SweepBudgets(now, pending, all: false);
        }
        Emit(pending);
    }

    // shutdown, every count still owed comes out - xlinka
    public void Flush()
    {
        var pending = new List<LogEntry>();
        lock (_gate)
        {
            var now = _clock();
            EndRun(now, pending);
            SweepBudgets(now, pending, all: true);
        }
        Emit(pending);
    }

    private void Emit(List<LogEntry> pending)
    {
        foreach (var entry in pending)
            _output(entry);
    }

    // a run of two or more gets its own count line, a single repeat goes into its kind's count so a line that keeps
    // coming back between others doesn't get a note every time - xlinka
    private void EndRun(DateTime now, List<LogEntry> pending)
    {
        if (_run >= 2)
            pending.Add(RunNote(now));
        else if (_run == 1 && _lastText != null)
        {
            string key = (_lastCategory ?? LogCategories.Game) + "|" + Template(_lastText);
            if (_budgets.TryGetValue(key, out var budget))
            {
                budget.Suppressed++;
                budget.Sample = _lastText;
            }
        }
        _run = 0;
    }

    private LogEntry RunNote(DateTime now)
        => new(now, _lastLevel, _lastCategory ?? LogCategories.Game, $"{_lastText}  (x{_run} in {Span(now - _runStart)})", Note: true);

    private bool Spend(ServerLogLevel level, string category, string text, DateTime now, List<LogEntry> pending)
    {
        string key = category + "|" + Template(text);
        if (!_budgets.TryGetValue(key, out var budget))
        {
            if (_budgets.Count >= TableCap)
                SweepBudgets(now, pending, all: false, drop: true);
            budget = new Budget { Start = now, Level = level, Category = category };
            _budgets[key] = budget;
        }
        else if (now - budget.Start >= Window)
        {
            if (budget.Suppressed > 0)
                pending.Add(SuppressedNote(budget, now));
            budget.Start = now;
            budget.Count = 0;
            budget.Suppressed = 0;
        }
        if ((int)level > (int)budget.Level)
            budget.Level = level;
        int allowed = level switch
        {
            ServerLogLevel.Error => ErrorBudget,
            ServerLogLevel.Warn => WarnBudget,
            _ => InfoBudget,
        };
        if (budget.Count < allowed)
        {
            budget.Count++;
            return true;
        }
        budget.Suppressed++;
        budget.Sample = text;
        _suppressed++;
        return false;
    }

    private void SweepBudgets(DateTime now, List<LogEntry> pending, bool all, bool drop = false)
    {
        List<string>? expired = null;
        foreach (var (key, budget) in _budgets)
        {
            if (!all && now - budget.Start < Window)
                continue;
            if (budget.Suppressed > 0)
                pending.Add(SuppressedNote(budget, now));
            (expired ??= new()).Add(key);
        }
        if (expired != null)
        {
            foreach (var key in expired)
                _budgets.Remove(key);
        }
        if (drop && _budgets.Count >= TableCap)
            _budgets.Clear();
    }

    private static LogEntry SuppressedNote(Budget budget, DateTime now)
        => new(now, budget.Level, budget.Category, $"{budget.Sample}  (x{budget.Suppressed} more like this in {Span(now - budget.Start)})", Note: true);

    public static string Span(TimeSpan span)
    {
        if (span.TotalSeconds < 90)
            return ((int)System.Math.Max(1, System.Math.Round(span.TotalSeconds))).ToString(CultureInfo.InvariantCulture) + " s";
        if (span.TotalMinutes < 90)
            return ((int)System.Math.Round(span.TotalMinutes)).ToString(CultureInfo.InvariantCulture) + " min";
        return span.TotalHours.ToString("0.#", CultureInfo.InvariantCulture) + " h";
    }

    // the shape of a line without what changes between copies: numbers and anything quoted - xlinka
    public static string Template(string text)
    {
        var shape = new StringBuilder(text.Length);
        char quote = '\0';
        bool inNumber = false;
        foreach (char c in text)
        {
            if (quote != '\0')
            {
                if (c == quote)
                {
                    shape.Append(c);
                    quote = '\0';
                }
                continue;
            }
            if (c is '\'' or '"')
            {
                shape.Append(c).Append('*');
                quote = c;
                inNumber = false;
                continue;
            }
            if (char.IsAsciiDigit(c) || (inNumber && (c is '.' or ',' or ':' or '-' || char.IsAsciiHexDigit(c))))
            {
                if (!inNumber)
                    shape.Append('#');
                inNumber = true;
                continue;
            }
            inNumber = false;
            shape.Append(c);
        }
        return shape.ToString();
    }
}
