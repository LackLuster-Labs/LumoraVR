// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components.UI;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Web;

// consent belongs to the requesting machine: host for Shared, each peer for Local; nothing replicates
// sites follow the account, ThisMachine scopes stay local, and worlds without durable identity keep session-only grants
// queue one prompt per target and show one at a time; absent users, dismissal and timeout do not persist a decision
// explicit allow and deny persist by target, with world-provided reason and display name stored separately - xlinka
public sealed class WebAccess
{
    public const string LegacyFileName = "web_access.json";

    public const int MaxWaitingHosts = 5;

    public static readonly TimeSpan PromptTimeout = TimeSpan.FromMinutes(2);

    private const int MaxPromptText = 200;

    // prompting port after port wears a user down into clicking Allow. outside the Web scope 12 new questions a
    // minute,
    // a dismissed target held back a while, past that the answer is Ignored with no prompt
    private const int ScopedAsksPerMinute = 12;
    private const string ReasonSuffix = "#reason";
    private const string WorldSuffix = "#world";
    private const int MaxDismissedRemembered = 256;
    private static readonly TimeSpan DismissedHold = TimeSpan.FromMinutes(1);

    private static readonly Lazy<WebAccess> _shared = new(() =>
        new WebAccess(new WebAccessDashboardPrompter(), PromptTimeout, PathResolver.Resolve(LegacyFileName)));

    public static WebAccess Shared => _shared.Value;

    private readonly object _lock = new();
    private readonly IWebAccessPrompter? _prompter;
    private readonly TimeSpan _promptTimeout;
    // hosts waiting for the screen, oldest first. the one showing is _showing, not in here
    private readonly List<Pending> _queue = new();
    private Pending? _showing;
    private int _version;
    private readonly Queue<long> _scopedAsks = new();
    private readonly Dictionary<string, long> _dismissed = new(StringComparer.Ordinal);

    // decisions for a world with no lasting identity, never in the store, session only
    private static readonly Dictionary<string, SessionDecision> SessionKept = new(StringComparer.Ordinal);
    private static event Action? SessionKeptChanged;

    private WebAccess(IWebAccessPrompter? prompter, TimeSpan promptTimeout, string? legacyFile)
    {
        _prompter = prompter;
        _promptTimeout = promptTimeout;
        Settings.Changed += (key, _) =>
        {
            if (key.StartsWith(AccountSettings.WebAccessSites, StringComparison.Ordinal)
                || key.StartsWith(AccountSettings.WebAccessThisMachine, StringComparison.Ordinal))
                Interlocked.Increment(ref _version);
        };
        SessionKeptChanged += () => Interlocked.Increment(ref _version);
        if (legacyFile != null)
            Migrate(legacyFile);
    }

    public int Version => Volatile.Read(ref _version);

    // STORE

    // sites follow the account, anything scoped to a port or local address stays on this machine
    private static string KeyOf(string host)
        => (host.Contains('@') ? AccountSettings.WebAccessThisMachine : AccountSettings.WebAccessSites) + host;

    // a server has nobody to ask and must never write the owner's site list, its operator's list answers - xlinka
    public static Func<string, bool>? ServerAnswer { get; set; }

    private static bool? Decision(string host)
    {
        if (Engine.IsDedicatedServer)
            return ServerAnswer?.Invoke(host) ?? false;
        if (IsSessionKey(host))
        {
            lock (SessionKept)
                return SessionKept.TryGetValue(host, out var kept) ? kept.Allowed : null;
        }
        return Settings.ReadValue(KeyOf(host), string.Empty) switch
        {
            "allow" => true,
            "deny" => false,
            _ => null,
        };
    }

    private static void Store(string host, bool allowed)
    {
        if (!IsSessionKey(host))
        {
            Settings.WriteValue(KeyOf(host), allowed ? "allow" : "deny");
            return;
        }
        lock (SessionKept)
        {
            SessionKept.TryGetValue(host, out var kept);
            SessionKept[host] = kept with { Allowed = allowed };
        }
        SessionKeptChanged?.Invoke();
    }

    private static string ReasonKeyOf(string key) => KeyOf(key) + ReasonSuffix;

    private static string WorldKeyOf(string key) => KeyOf(key) + WorldSuffix;

    private static string ReasonOf(string key)
    {
        if (!IsSessionKey(key))
            return Settings.ReadValue(ReasonKeyOf(key), string.Empty);
        lock (SessionKept)
            return SessionKept.TryGetValue(key, out var kept) ? kept.Reason : string.Empty;
    }

    private static string WorldNameOf(string key)
    {
        if (!IsSessionKey(key))
            return Settings.ReadValue(WorldKeyOf(key), string.Empty);
        lock (SessionKept)
            return SessionKept.TryGetValue(key, out var kept) ? kept.WorldName : string.Empty;
    }

    private static bool IsSessionKey(string key)
    {
        int at = key.LastIndexOf('@');
        return at > 0 && key.AsSpan(at + 1).StartsWith(AccessWorld.SessionPrefix, StringComparison.Ordinal);
    }

    private static void NoteBeside(string key, WebAccessQuestion question)
    {
        if (IsSessionKey(key))
        {
            lock (SessionKept)
            {
                SessionKept.TryGetValue(key, out var kept);
                SessionKept[key] = kept with { Reason = question.StatedReason, WorldName = question.WorldName };
            }
            SessionKeptChanged?.Invoke();
            return;
        }
        if (question.StatedReason.Length > 0)
            Settings.WriteValue(ReasonKeyOf(key), question.StatedReason);
        if (question.Scope.PerWorld)
            Settings.WriteValue(WorldKeyOf(key), question.WorldName);
    }

    // world gone, drop every decision that was session-only for it
    public static void ForgetSession(string worldId)
    {
        bool changed = false;
        lock (SessionKept)
        {
            foreach (var key in new List<string>(SessionKept.Keys))
            {
                int at = key.LastIndexOf('@');
                if (at > 0 && key.AsSpan(at + 1).SequenceEqual(worldId))
                    changed |= SessionKept.Remove(key);
            }
        }
        if (changed)
            SessionKeptChanged?.Invoke();
    }

    // bare host, or any other scope's key
    private static string? KeyFrom(string? text) => AccessTarget.TryParse(text, out var target) ? target.Key : null;

    // HOST KEYS

    // stored key = host only, lowercased, IDN in punycode. no scheme or port. null when theres no usable host
    public static string? HostKey(Uri? url)
    {
        if (url == null || !url.IsAbsoluteUri)
            return null;
        try
        {
            return NormalizeHost(url.IdnHost);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string? NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;
        string text = host.Trim();
        if (text.Length > 2 && text[0] == '[' && text[^1] == ']')
            text = text.Substring(1, text.Length - 2);
        // "example.com." is the same site as "example.com".
        if (text.EndsWith('.'))
            text = text.Substring(0, text.Length - 1);
        if (text.Length == 0)
            return null;
        if (!Ascii.IsValid(text))
        {
            try
            {
                text = new IdnMapping().GetAscii(text);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
        text = text.ToLowerInvariant();
        if (text.Length > 253)
            return null;
        foreach (char c in text)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-' or '_' or ':'))
                return null;
        }
        return text;
    }

    // DECISIONS

    public bool IsAllowed(string host)
    {
        var key = KeyFrom(host);
        if (key == null)
            return false;
        return Decision(key) == true;
    }

    public bool TryGetDecision(AccessTarget target, out bool allowed)
    {
        allowed = false;
        return target.Key is { } key && TryGetDecision(key, out allowed);
    }

    public bool TryGetDecision(string host, out bool allowed)
    {
        allowed = false;
        var key = KeyFrom(host);
        if (key == null)
            return false;
        var decision = Decision(key);
        allowed = decision == true;
        return decision != null;
    }

    // every decision, sites first by name, then the other scopes
    public IReadOnlyList<WebAccessEntry> Entries()
    {
        var list = new List<WebAccessEntry>();
        foreach (var prefix in new[] { AccountSettings.WebAccessSites, AccountSettings.WebAccessThisMachine })
        {
            foreach (var key in Settings.KeysUnder(prefix))
            {
                string host = key.Substring(prefix.Length);
                if (AccessTarget.TryParse(host, out var target) && Decision(host) is bool allowed)
                    list.Add(new WebAccessEntry(host, allowed, target.Scope, target.Shown, ReasonOf(host), WorldNameOf(host)));
            }
        }
        lock (SessionKept)
        {
            foreach (var pair in SessionKept)
            {
                if (AccessTarget.TryParse(pair.Key, out var target))
                    list.Add(new WebAccessEntry(pair.Key, pair.Value.Allowed, target.Scope, target.Shown, pair.Value.Reason, pair.Value.WorldName, ForSession: true));
            }
        }
        list.Sort((a, b) =>
        {
            int scope = string.CompareOrdinal(a.Scope.Id, b.Scope.Id);
            return scope != 0 ? scope : string.CompareOrdinal(a.Host, b.Host);
        });
        return list;
    }

    public bool Set(AccessTarget target, bool allowed) => target.Key is { } key && Set(key, allowed);

    public bool Set(string host, bool allowed)
    {
        var key = KeyFrom(host);
        if (key == null)
            return false;

        WebAccessQuestion? withdrawn = null;
        Pending? next = null;
        if (Decision(key) != allowed)
            Store(key, allowed);
        lock (_lock)
        {
            var answer = allowed ? WebAccessAnswer.Allowed : WebAccessAnswer.Denied;
            if (_showing != null && _showing.Host == key)
            {
                var shown = _showing;
                _showing = null;
                shown.StopTimer();
                ResolveLocked(shown, answer);
                withdrawn = shown.Question;
                next = TakeNextLocked();
            }
            else
            {
                for (int i = 0; i < _queue.Count; i++)
                {
                    if (_queue[i].Host != key)
                        continue;
                    ResolveLocked(_queue[i], answer);
                    _queue.RemoveAt(i);
                    break;
                }
            }
        }

        if (withdrawn != null)
            WithdrawSafe(withdrawn);
        Present(next);
        return true;
    }

    public bool Remove(AccessTarget target) => target.Key is { } key && Remove(key);

    public bool Remove(string host)
    {
        var key = KeyFrom(host);
        if (key == null)
            return false;
        if (IsSessionKey(key))
        {
            bool had;
            lock (SessionKept)
                had = SessionKept.Remove(key);
            if (had)
                SessionKeptChanged?.Invoke();
            return had;
        }
        if (Settings.HasValue(ReasonKeyOf(key)))
            Settings.DeleteValue(ReasonKeyOf(key));
        if (Settings.HasValue(WorldKeyOf(key)))
            Settings.DeleteValue(WorldKeyOf(key));
        if (!Settings.HasValue(KeyOf(key)))
            return false;
        Settings.DeleteValue(KeyOf(key));
        return true;
    }

    // ASKING

    // decided host returns at once. no local user or too many hosts waiting = Denied. dismissal or timeout = Ignored
    // cancel only removes this caller, prompt stays up while other callers wait on the host
    // statedReason = a worlds own text, shown marked as such. reason = client text only
    public Task<WebAccessAnswer> AskAsync(string host, string askerName, string worldName, string reason,
        CancellationToken cancel, string? statedReason = null)
    {
        var key = NormalizeHost(host);
        if (key == null)
            return Task.FromResult(WebAccessAnswer.Denied);
        return Ask(key, AccessTarget.ToHost(AccessScope.Web, key), askerName, worldName, reason, statedReason, cancel);
    }

    // any scope, the line for what allowing means comes from the scope
    public Task<WebAccessAnswer> AskAsync(AccessTarget target, string askerName, string worldName, string? statedReason,
        CancellationToken cancel)
    {
        var key = target.Key;
        if (key == null)
            return Task.FromResult(WebAccessAnswer.Denied);
        return Ask(key, target, askerName, worldName, target.Scope.Means.Resolve(), statedReason, cancel);
    }

    private Task<WebAccessAnswer> Ask(string key, AccessTarget target, string askerName, string worldName, string reason,
        string? statedReason, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested)
            return Task.FromCanceled<WebAccessAnswer>(cancel);

        Pending pending;
        var waiter = new Waiter();
        Pending? next = null;
        if (Decision(key) is bool decided)
            return Task.FromResult(decided ? WebAccessAnswer.Allowed : WebAccessAnswer.Denied);
        lock (_lock)
        {

            var existing = FindLocked(key);
            if (existing == null)
            {
                if (target.Scope != AccessScope.Web && !TakeScopedAskLocked(key))
                    return Task.FromResult(WebAccessAnswer.Ignored);
                if (WaitingCountLocked() >= MaxWaitingHosts || !CanAskLocked())
                    return Task.FromResult(WebAccessAnswer.Denied);
                existing = new Pending(key, new WebAccessQuestion(this, target,
                    Clean(askerName), Clean(worldName), Clean(reason), Clean(statedReason)));
                _queue.Add(existing);
            }
            pending = existing;
            pending.Waiters.Add(waiter);
            if (_showing == null)
                next = TakeNextLocked();
        }

        Present(next);

        // register outside the lock, an already-cancelled token runs the callback right here and the callback takes
        // the bloody lock
        if (cancel.CanBeCanceled)
        {
            var registration = cancel.Register(() => CancelWaiter(pending, waiter, cancel));
            lock (_lock)
            {
                if (waiter.Source.Task.IsCompleted)
                    registration.Unregister();
                else
                    waiter.Registration = registration;
            }
        }
        return waiter.Source.Task;
    }

    internal bool IsShowing(WebAccessQuestion question)
    {
        lock (_lock)
            return _showing != null && ReferenceEquals(_showing.Question, question);
    }

    internal void Answer(WebAccessQuestion question, WebAccessAnswer answer, bool remember)
    {
        if (answer is not (WebAccessAnswer.Allowed or WebAccessAnswer.Denied))
            answer = WebAccessAnswer.Ignored;

        Pending? next;
        lock (_lock)
        {
            var shown = _showing;
            if (shown == null || !ReferenceEquals(shown.Question, question))
                return;
            _showing = null;
            shown.StopTimer();
            if (answer == WebAccessAnswer.Ignored)
                NoteDismissedLocked(shown);
            else if (remember)
            {
                Store(shown.Host, answer == WebAccessAnswer.Allowed);
                NoteBeside(shown.Host, shown.Question);
            }
            ResolveLocked(shown, answer);
            next = TakeNextLocked();
        }
        Present(next);
    }

    private void Expire(Pending pending)
    {
        Pending? next;
        lock (_lock)
        {
            if (!ReferenceEquals(_showing, pending))
                return;
            _showing = null;
            pending.StopTimer();
            NoteDismissedLocked(pending);
            ResolveLocked(pending, WebAccessAnswer.Ignored);
            next = TakeNextLocked();
        }
        WithdrawSafe(pending.Question);
        Present(next);
    }

    private void CancelWaiter(Pending pending, Waiter waiter, CancellationToken cancel)
    {
        WebAccessQuestion? withdrawn = null;
        Pending? next = null;
        lock (_lock)
        {
            if (!pending.Waiters.Remove(waiter))
                return;
            waiter.Source.TrySetCanceled(cancel);
            if (pending.Waiters.Count > 0)
                return;
            if (ReferenceEquals(_showing, pending))
            {
                _showing = null;
                pending.StopTimer();
                withdrawn = pending.Question;
                next = TakeNextLocked();
            }
            else
            {
                _queue.Remove(pending);
            }
        }
        if (withdrawn != null)
            WithdrawSafe(withdrawn);
        Present(next);
    }

    private Pending? TakeNextLocked()
    {
        while (_showing == null && _queue.Count > 0)
        {
            var next = _queue[0];
            _queue.RemoveAt(0);
            if (next.Waiters.Count == 0)
                continue;
            if (Decision(next.Host) is bool allowed)
            {
                ResolveLocked(next, allowed ? WebAccessAnswer.Allowed : WebAccessAnswer.Denied);
                continue;
            }
            _showing = next;
            next.StartTimer(_promptTimeout, () => Expire(next));
            return next;
        }
        return null;
    }

    // invoke prompts outside the lock because they can answer synchronously
    // inability to display means an unremembered denial, then try the next prompt - xlinka
    private void Present(Pending? pending)
    {
        while (pending != null)
        {
            bool shown;
            try
            {
                shown = _prompter != null && _prompter.Show(pending.Question);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"WebAccess: the prompt failed to open: {ex.Message}");
                shown = false;
            }
            if (shown)
                return;

            lock (_lock)
            {
                if (!ReferenceEquals(_showing, pending))
                    return;
                _showing = null;
                pending.StopTimer();
                ResolveLocked(pending, WebAccessAnswer.Denied);
                pending = TakeNextLocked();
            }
        }
    }

    private void WithdrawSafe(WebAccessQuestion question)
    {
        try
        {
            _prompter?.Withdraw(question);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"WebAccess: the prompt failed to close: {ex.Message}");
        }
    }

    private bool CanAskLocked()
    {
        if (_prompter == null)
            return false;
        try
        {
            return _prompter.CanAsk;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private Pending? FindLocked(string key)
    {
        if (_showing != null && _showing.Host == key)
            return _showing;
        for (int i = 0; i < _queue.Count; i++)
        {
            if (_queue[i].Host == key)
                return _queue[i];
        }
        return null;
    }

    private int WaitingCountLocked() => _queue.Count + (_showing != null ? 1 : 0);

    private bool TakeScopedAskLocked(string key)
    {
        long now = Stopwatch.GetTimestamp();
        if (_dismissed.TryGetValue(key, out long at))
        {
            if (Stopwatch.GetElapsedTime(at, now) < DismissedHold)
                return false;
            _dismissed.Remove(key);
        }
        while (_scopedAsks.Count > 0 && Stopwatch.GetElapsedTime(_scopedAsks.Peek(), now) >= TimeSpan.FromMinutes(1))
            _scopedAsks.Dequeue();
        if (_scopedAsks.Count >= ScopedAsksPerMinute)
            return false;
        _scopedAsks.Enqueue(now);
        return true;
    }

    private void NoteDismissedLocked(Pending pending)
    {
        if (pending.Question.Scope == AccessScope.Web)
            return;
        if (_dismissed.Count >= MaxDismissedRemembered)
            _dismissed.Clear();
        _dismissed[pending.Host] = Stopwatch.GetTimestamp();
    }

    private static void ResolveLocked(Pending pending, WebAccessAnswer answer)
    {
        foreach (var waiter in pending.Waiters)
        {
            waiter.Registration.Unregister();
            waiter.Source.TrySetResult(answer);
        }
        pending.Waiters.Clear();
    }

    // names go on a prompt and a line break could forge a prompt line, so control chars become spaces and length is capped
    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var builder = new StringBuilder(System.Math.Min(text.Length, MaxPromptText));
        foreach (char c in text)
        {
            if (builder.Length >= MaxPromptText)
                break;
            builder.Append(char.IsControl(c) ? ' ' : c);
        }
        return builder.ToString().Trim();
    }

    // THE OLD FILE
    // {"version":1,"hosts":{"example.com":"allow","other.example":"deny"}} predates the settings store
    // imported once, never overriding store decisions, then removed. an unparseable file stays and gets reported

    private static void Migrate(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;
            using (var document = JsonDocument.Parse(File.ReadAllBytes(path)))
            {
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty("hosts", out var hosts)
                    && hosts.ValueKind == JsonValueKind.Object)
                {
                    foreach (var entry in hosts.EnumerateObject())
                    {
                        var key = NormalizeHost(entry.Name);
                        if (key == null || entry.Value.ValueKind != JsonValueKind.String || Decision(key) != null)
                            continue;
                        switch (entry.Value.GetString())
                        {
                            case "allow":
                                Store(key, true);
                                break;
                            case "deny":
                                Store(key, false);
                                break;
                        }
                    }
                }
            }
            File.Delete(path);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"WebAccess: could not bring {LegacyFileName} into the settings: {ex.Message}");
        }
    }

    private readonly record struct SessionDecision(bool Allowed, string Reason, string WorldName);

    private sealed class Waiter
    {
        public readonly TaskCompletionSource<WebAccessAnswer> Source =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenRegistration Registration;
    }

    private sealed class Pending
    {
        public readonly string Host;
        public readonly WebAccessQuestion Question;
        public readonly List<Waiter> Waiters = new();
        private Timer? _timer;

        public Pending(string host, WebAccessQuestion question)
        {
            Host = host;
            Question = question;
        }

        public void StartTimer(TimeSpan after, Action expire)
        {
            if (after <= TimeSpan.Zero)
                return;
            _timer = new Timer(static state => ((Action)state!)(), expire, after, Timeout.InfiniteTimeSpan);
        }

        public void StopTimer()
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
