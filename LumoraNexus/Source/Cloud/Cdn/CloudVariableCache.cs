// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using NexusLog = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Cloud.Cdn;

// Cache by owner and path for the signed-in account; account changes drop entries. Coalesce reads for one second in batches of 32. - xlinka
// Writes update locally immediately, newest wins, and persist at most once per 30 seconds per variable. Refresh active entries every five minutes and evict five minutes after last use. - xlinka
// One background loop; callers contend only on the lock. - xlinka
public sealed class CloudVariableCache : IDisposable
{
    public static readonly TimeSpan WriteSpacing = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(300);
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromSeconds(300);

    private static readonly TimeSpan ReadGather = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan WriteGather = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EnsureGather = TimeSpan.FromSeconds(1);
    // one call a route at a time and at most one per this, under the service's 30 a minute per route
    private static readonly TimeSpan CallSpacing = TimeSpan.FromSeconds(2.1);
    // a call that didnt get through goes again after this, doubling while they keep failing up to RetryMost, so an
    // api thats down or missing these routes doesnt get hammered every few seconds
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryMost = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan HousekeepEvery = TimeSpan.FromSeconds(1);
    // the service takes 50 KB a request
    private const int WriteCharsMax = 36 * 1024;

    public const string SignedOut = "signed_out";
    public const string Unreachable = "unreachable";
    public const string RateLimited = "rate_limited";

    private sealed class PendingEnsure
    {
        public required CloudVariableDefinitionDraft Draft;
        public required TaskCompletionSource<CloudVariableEnsureResult?> Done;
        public required DateTime Queued;
    }

    private readonly LumoraClient _client;
    private readonly object _lock = new();
    private readonly Dictionary<(string Owner, string Path), CloudVariableEntry> _entries = new();
    private readonly List<CloudVariableEntry> _readQueue = new();
    private readonly List<CloudVariableEntry> _writeQueue = new();
    private readonly HashSet<CloudVariableEntry> _changed = new();
    private readonly Dictionary<string, List<PendingEnsure>> _ensures = new(StringComparer.Ordinal);
    // definitions asked for and not answered yet, by owner and subpath
    private readonly Dictionary<(string Owner, string Subpath), int> _ensuring = new();
    private readonly CancellationTokenSource _stop = new();
    private DateTime _lastReadCall = DateTime.MinValue;
    private DateTime _lastWriteCall = DateTime.MinValue;
    private DateTime _lastEnsureCall = DateTime.MinValue;
    private DateTime _lastHousekeep = DateTime.MinValue;
    private bool _readCall;
    private bool _writeCall;
    private bool _ensureCall;
    private int _flushing;
    private string? _account;
    private int _generation;
    // calls in a row that did not get through, per route
    private int _readFailures;
    private int _writeFailures;
    private int _ensureFailures;

    public CloudVariableCache(LumoraClient client)
    {
        _client = client;
        _ = Task.Run(RunAsync);
    }

    // the account every entry belongs to, null signed out
    public string? Account
    {
        get
        {
            lock (_lock)
                return _account;
        }
    }

    // goes up whenever the account changes and every entry is dropped
    public int Generation => Volatile.Read(ref _generation);

    public int Count
    {
        get
        {
            lock (_lock)
                return _entries.Count;
        }
    }

    public bool HasUnsent
    {
        get
        {
            lock (_lock)
                return _changed.Count > 0;
        }
    }

    // drops everything from the previous account, unsent sets are lost, FlushAsync first
    public void UseAccount(string? account)
    {
        var orphaned = new List<TaskCompletionSource<string?>>();
        var ensures = new List<TaskCompletionSource<CloudVariableEnsureResult?>>();
        lock (_lock)
        {
            if (string.Equals(_account, account, StringComparison.Ordinal))
                return;
            _account = account;
            Interlocked.Increment(ref _generation);
            foreach (var entry in _entries.Values)
            {
                if (entry.Reading != null)
                    orphaned.Add(entry.Reading);
                entry.Reading = null;
            }
            foreach (var list in _ensures.Values)
            {
                foreach (var pending in list)
                    ensures.Add(pending.Done);
            }
            _entries.Clear();
            _readQueue.Clear();
            _writeQueue.Clear();
            _changed.Clear();
            _ensures.Clear();
            _ensuring.Clear();
        }
        foreach (var done in orphaned)
            done.TrySetResult(SignedOut);
        foreach (var done in ensures)
            done.TrySetResult(null);
    }

    // null for a bad owner or path. a new entry is read at once
    public CloudVariableEntry? Get(string owner, string path)
    {
        if (!CloudVariablePath.IsOwner(owner) || !CloudVariablePath.TrySplit(path, out var definitionOwner, out var subpath))
            return null;
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (!_entries.TryGetValue((owner, path), out var entry))
            {
                entry = new CloudVariableEntry(owner, path, definitionOwner, subpath) { LastUse = now };
                _entries.Add((owner, path), entry);
                QueueRead(entry, now);
            }
            // a first read dropped while signed out goes again
            else if (entry.State == CloudVariableState.Unknown && entry.Reading == null)
                QueueRead(entry, now);
            entry.LastUse = now;
            return entry;
        }
    }

    public CloudVariableView View(CloudVariableEntry entry)
    {
        lock (_lock)
            return entry.View();
    }

    // null once answered (definition known, readable or not), else the reason which is a service refusal code or
    // signed_out, unreachable, rate_limited
    // a value set here and not stored yet is the newest so it isnt re-read
    public Task<string?> Refresh(CloudVariableEntry entry)
    {
        lock (_lock)
        {
            if (!IsCurrent(entry))
                return Task.FromResult<string?>(SignedOut);
            entry.LastUse = DateTime.UtcNow;
            if (entry.State == CloudVariableState.ChangedHere || entry.Sending)
                return Task.FromResult<string?>(null);
            if (entry.Reading != null)
                return entry.Reading.Task;
            QueueRead(entry, DateTime.UtcNow);
            return entry.Reading!.Task;
        }
    }

    // applied here at once, stored within WriteSpacing. false while the definition is unknown. the caller checks the
    // text against the type
    public bool Set(CloudVariableEntry entry, string? text)
    {
        lock (_lock)
        {
            if (!IsCurrent(entry) || entry.Definition == null || entry.State is CloudVariableState.Unknown or CloudVariableState.Invalid)
                return false;
            entry.LastUse = DateTime.UtcNow;
            if (string.Equals(entry.Text, text, StringComparison.Ordinal))
                return true;
            entry.Text = text;
            entry.State = CloudVariableState.ChangedHere;
            entry.Changes++;
            entry.Error = null;
            _changed.Add(entry);
            entry.Bump();
            return true;
        }
    }

    // re-reads every value under the path, for one owner or all, after a change outside this cache like the settings
    // screen or another machine
    // unstored local sets keep their text
    public int RefreshPath(string path, string? owner = null)
    {
        int queued = 0;
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            foreach (var entry in _entries.Values)
            {
                if (!string.Equals(entry.Path, path, StringComparison.Ordinal) || (owner != null && !string.Equals(entry.Owner, owner, StringComparison.Ordinal)))
                    continue;
                if (entry.State == CloudVariableState.ChangedHere || entry.Sending)
                    continue;
                QueueRead(entry, now);
                queued++;
            }
        }
        return queued;
    }

    // listened variables get re-read every RefreshEvery and are never dropped
    public void Listen(CloudVariableEntry entry)
    {
        lock (_lock)
        {
            entry.Listeners++;
            entry.LastUse = DateTime.UtcNow;
        }
    }

    public void Unlisten(CloudVariableEntry entry)
    {
        lock (_lock)
        {
            if (entry.Listeners > 0)
                entry.Listeners--;
            entry.LastUse = DateTime.UtcNow;
        }
    }

    public void Touch(CloudVariableEntry entry)
    {
        lock (_lock)
            entry.LastUse = DateTime.UtcNow;
    }

    // sends every pending set now, ignoring the spacing. true when all were answered in time
    public async Task<bool> FlushAsync(TimeSpan timeout)
    {
        Interlocked.Increment(ref _flushing);
        try
        {
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                lock (_lock)
                {
                    if (_changed.Count == 0 && !_writeCall)
                        return true;
                }
                Pump();
                await Task.Delay(50).ConfigureAwait(false);
            }
            lock (_lock)
                return _changed.Count == 0 && !_writeCall;
        }
        finally
        {
            Interlocked.Decrement(ref _flushing);
        }
    }

    // creates a definition this account (or a group it runs) owns when missing, never changes an existing one. null
    // when the call couldn't be made
    public Task<CloudVariableEnsureResult?> Ensure(string owner, CloudVariableDefinitionDraft draft)
    {
        if (!CloudVariablePath.IsOwner(owner) || !CloudVariablePath.IsSubpath(draft.Subpath))
            return Task.FromResult<CloudVariableEnsureResult?>(null);
        var done = new TaskCompletionSource<CloudVariableEnsureResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (_account == null)
                return Task.FromResult<CloudVariableEnsureResult?>(null);
            if (!_ensures.TryGetValue(owner, out var list))
                _ensures[owner] = list = new List<PendingEnsure>();
            list.Add(new PendingEnsure { Draft = draft, Done = done, Queued = DateTime.UtcNow });
            _ensuring[(owner, draft.Subpath!)] = _ensuring.GetValueOrDefault((owner, draft.Subpath!)) + 1;
        }
        return done.Task;
    }

    // a read of a definition being made waits for it, or it would find none
    private bool Held(CloudVariableEntry entry) => _ensuring.ContainsKey((entry.DefinitionOwner, entry.Subpath));

    public void Dispose() => _stop.Cancel();

    private bool IsCurrent(CloudVariableEntry entry)
        => _entries.TryGetValue((entry.Owner, entry.Path), out var held) && ReferenceEquals(held, entry);

    private void QueueRead(CloudVariableEntry entry, DateTime now)
    {
        entry.Reading ??= new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (entry.InReadQueue)
            return;
        entry.InReadQueue = true;
        entry.Queued = now;
        _readQueue.Add(entry);
    }

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                Pump();
            }
            catch (Exception ex)
            {
                NexusLog.Warn($"CloudVariableCache: {ex.Message}");
            }
            try
            {
                await Task.Delay(Tick, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    // decides under the lock what goes, the calls run outside it, one a route at a time
    private void Pump()
    {
        var now = DateTime.UtcNow;
        bool flushing = Volatile.Read(ref _flushing) > 0;
        List<CloudVariableEntry>? reads = null;
        List<(CloudVariableEntry Entry, string? Text)>? writes = null;
        (string Owner, List<PendingEnsure> Items)? ensure = null;
        List<TaskCompletionSource<string?>>? refused = null;
        int generation;
        lock (_lock)
        {
            generation = _generation;
            if (_account == null || !_client.IsAuthenticated)
            {
                refused = DropReads();
                if (refused.Count == 0)
                    return;
            }
            else
            {
                if (flushing || now - _lastHousekeep >= HousekeepEvery)
                {
                    _lastHousekeep = now;
                    Housekeep(now, flushing);
                }
                reads = TakeReads(now, flushing);
                writes = TakeWrites(now, flushing);
                ensure = TakeEnsure(now);
            }
        }
        if (refused != null)
        {
            foreach (var done in refused)
                done.TrySetResult(SignedOut);
            return;
        }
        if (reads != null)
            _ = SendReadsAsync(reads, generation);
        if (writes != null)
            _ = SendWritesAsync(writes, generation);
        if (ensure != null)
            _ = SendEnsureAsync(ensure.Value.Owner, ensure.Value.Items, generation);
    }

    private List<TaskCompletionSource<string?>> DropReads()
    {
        var refused = new List<TaskCompletionSource<string?>>();
        foreach (var entry in _readQueue)
        {
            entry.InReadQueue = false;
            if (entry.Reading != null)
                refused.Add(entry.Reading);
            entry.Reading = null;
        }
        _readQueue.Clear();
        return refused;
    }

    private void Housekeep(DateTime now, bool flushing)
    {
        List<CloudVariableEntry>? forget = null;
        foreach (var entry in _entries.Values)
        {
            bool used = entry.Listeners > 0 || now - entry.LastUse < ForgetAfter;
            bool busy = entry.State == CloudVariableState.ChangedHere || entry.Sending || entry.Reading != null || entry.InWriteQueue;
            if (!used && !busy)
            {
                (forget ??= new List<CloudVariableEntry>()).Add(entry);
                continue;
            }
            if (!busy && now - entry.LastRead >= RefreshEvery
                && (entry.State == CloudVariableState.Loaded || (entry.State == CloudVariableState.Invalid && entry.Listeners > 0)))
                QueueRead(entry, now);
        }
        if (forget != null)
        {
            foreach (var entry in forget)
                _entries.Remove((entry.Owner, entry.Path));
        }
        foreach (var entry in _changed)
        {
            if (entry.Sending || entry.InWriteQueue || (!flushing && now - entry.LastSent < WriteSpacing))
                continue;
            entry.InWriteQueue = true;
            entry.Queued = now;
            _writeQueue.Add(entry);
        }
    }

    private List<CloudVariableEntry>? TakeReads(DateTime now, bool flushing)
    {
        if (_readCall || _readQueue.Count == 0)
            return null;
        bool full = _readQueue.Count >= LumoraClient.CloudVariableBatchMax;
        if (!full && !flushing && now - _readQueue[0].Queued < ReadGather)
            return null;
        if (now - _lastReadCall < CallSpacing)
            return null;
        var batch = new List<CloudVariableEntry>();
        for (int i = 0; i < _readQueue.Count && batch.Count < LumoraClient.CloudVariableBatchMax; i++)
        {
            if (_ensuring.Count == 0 || !Held(_readQueue[i]))
                batch.Add(_readQueue[i]);
        }
        if (batch.Count == 0)
            return null;
        foreach (var entry in batch)
        {
            entry.InReadQueue = false;
            _readQueue.Remove(entry);
        }
        _readCall = true;
        _lastReadCall = now;
        return batch;
    }

    private List<(CloudVariableEntry Entry, string? Text)>? TakeWrites(DateTime now, bool flushing)
    {
        if (_writeCall || _writeQueue.Count == 0)
            return null;
        bool full = _writeQueue.Count >= LumoraClient.CloudVariableBatchMax;
        if (!full && !flushing && now - _writeQueue[0].Queued < WriteGather)
            return null;
        if (!flushing && now - _lastWriteCall < CallSpacing)
            return null;
        var batch = new List<(CloudVariableEntry, string?)>();
        int chars = 0;
        int taken = 0;
        while (taken < _writeQueue.Count && batch.Count < LumoraClient.CloudVariableBatchMax)
        {
            var entry = _writeQueue[taken];
            int size = entry.Path.Length + entry.Owner.Length + Escaped(entry.Text) + 64;
            if (batch.Count > 0 && chars + size > WriteCharsMax)
                break;
            chars += size;
            taken++;
            entry.InWriteQueue = false;
            if (!_changed.Contains(entry))
                continue;
            entry.Sending = true;
            entry.SentChanges = entry.Changes;
            entry.LastSent = now;
            batch.Add((entry, entry.Text));
        }
        _writeQueue.RemoveRange(0, taken);
        if (batch.Count == 0)
            return null;
        _writeCall = true;
        _lastWriteCall = now;
        return batch;
    }

    private (string Owner, List<PendingEnsure> Items)? TakeEnsure(DateTime now)
    {
        if (_ensureCall || _ensures.Count == 0 || now - _lastEnsureCall < CallSpacing)
            return null;
        foreach (var (owner, list) in _ensures)
        {
            if (list.Count < LumoraClient.CloudVariableBatchMax && now - list[0].Queued < EnsureGather)
                continue;
            int count = Math.Min(list.Count, LumoraClient.CloudVariableBatchMax);
            var batch = list.GetRange(0, count);
            list.RemoveRange(0, count);
            if (list.Count == 0)
                _ensures.Remove(owner);
            _ensureCall = true;
            _lastEnsureCall = now;
            return (owner, batch);
        }
        return null;
    }

    private async Task SendReadsAsync(List<CloudVariableEntry> batch, int generation)
    {
        var keys = new List<CloudVariableKey>(batch.Count);
        foreach (var entry in batch)
            keys.Add(new CloudVariableKey(entry.Owner, entry.Path));
        ApiResponse<List<CloudVariableReadResult>> answer;
        try
        {
            answer = await _client.ReadCloudVariables(keys).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            answer = new ApiResponse<List<CloudVariableReadResult>> { Success = false, Status = HttpStatusCode.ServiceUnavailable, Message = ex.Message };
        }
        var settled = new List<(TaskCompletionSource<string?> Done, string? Code)>();
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            _readCall = false;
            if (generation != _generation)
                return;
            if (answer.Failed || answer.Data == null || answer.Data.Count != batch.Count)
            {
                string code = Failure(answer);
                var retry = Backoff(++_readFailures);
                foreach (var entry in batch)
                {
                    if (entry.Reading != null)
                        settled.Add((entry.Reading, code));
                    entry.Reading = null;
                    // a variable kept read comes round again sooner than RefreshEvery
                    if (entry.State == CloudVariableState.Loaded)
                        entry.LastRead = now - RefreshEvery + retry;
                }
                if (answer.Status != HttpStatusCode.Unauthorized)
                    NexusLog.Warn($"CloudVariableCache: a read of {batch.Count} failed ({(int)answer.Status} {answer.Error ?? answer.Message})");
            }
            else
            {
                _readFailures = 0;
                for (int i = 0; i < batch.Count; i++)
                {
                    var entry = batch[i];
                    string? code = IsCurrent(entry) ? Apply(entry, answer.Data[i], now) : SignedOut;
                    if (entry.Reading != null)
                        settled.Add((entry.Reading, code));
                    entry.Reading = null;
                }
            }
        }
        foreach (var (done, code) in settled)
            done.TrySetResult(code);
    }

    private static string? Apply(CloudVariableEntry entry, CloudVariableReadResult item, DateTime now)
    {
        entry.LastRead = now;
        if (item.Definition != null && item.Error is null or "read_denied")
        {
            bool changed = !SameDefinition(entry.Definition, item.Definition);
            entry.Definition = item.Definition;
            var access = item.Access ?? CloudVariableAccessInfo.None;
            changed |= !SameAccess(entry.Access, access);
            entry.Access = access;
            if (entry.State != CloudVariableState.ChangedHere && !entry.Sending)
            {
                string? text = item.Error == null ? item.Value : null;
                changed |= entry.State != CloudVariableState.Loaded || !string.Equals(entry.Text, text, StringComparison.Ordinal);
                entry.Text = text;
                entry.Stored = item.Timestamp;
                entry.State = CloudVariableState.Loaded;
            }
            changed |= !string.Equals(entry.Error, item.Error, StringComparison.Ordinal);
            entry.Error = item.Error;
            if (changed)
                entry.Bump();
            return null;
        }
        string code = item.Error ?? "refused";
        if (entry.State is CloudVariableState.ChangedHere || entry.Sending)
            return code;
        bool was = entry.State != CloudVariableState.Invalid || entry.Error != code;
        entry.State = CloudVariableState.Invalid;
        entry.Definition = null;
        entry.Access = CloudVariableAccessInfo.None;
        entry.Text = null;
        entry.Stored = null;
        entry.Error = code;
        if (was)
            entry.Bump();
        return code;
    }

    private async Task SendWritesAsync(List<(CloudVariableEntry Entry, string? Text)> batch, int generation)
    {
        var items = new List<CloudVariableWriteItem>(batch.Count);
        foreach (var (entry, text) in batch)
            items.Add(new CloudVariableWriteItem(entry.Owner, entry.Path, text));
        ApiResponse<List<CloudVariableWriteResult>> answer;
        try
        {
            answer = await _client.WriteCloudVariables(items).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            answer = new ApiResponse<List<CloudVariableWriteResult>> { Success = false, Status = HttpStatusCode.ServiceUnavailable, Message = ex.Message };
        }
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            _writeCall = false;
            if (generation != _generation)
                return;
            if (answer.Failed || answer.Data == null || answer.Data.Count != batch.Count)
            {
                string code = Failure(answer);
                // a refusal of the whole call stays refused, anything else goes again later
                bool final = code is not (Unreachable or RateLimited or SignedOut);
                var retry = Backoff(++_writeFailures);
                foreach (var (entry, _) in batch)
                {
                    entry.Sending = false;
                    if (!IsCurrent(entry))
                        continue;
                    if (final)
                        Refused(entry, code, now);
                    else
                        entry.LastSent = now - WriteSpacing + retry;
                }
                NexusLog.Warn($"CloudVariableCache: a write of {batch.Count} failed ({(int)answer.Status} {answer.Error ?? answer.Message})");
                return;
            }
            _writeFailures = 0;
            for (int i = 0; i < batch.Count; i++)
            {
                var entry = batch[i].Entry;
                var result = answer.Data[i];
                entry.Sending = false;
                if (!IsCurrent(entry))
                    continue;
                if (result.Error == null)
                {
                    entry.Stored = result.Timestamp;
                    entry.Error = null;
                    if (entry.Changes == entry.SentChanges)
                    {
                        entry.State = CloudVariableState.Loaded;
                        _changed.Remove(entry);
                    }
                    entry.Bump();
                }
                else
                {
                    Refused(entry, result.Error, now);
                }
            }
        }
    }

    // not stored, the services value comes back over whatever was set here
    private void Refused(CloudVariableEntry entry, string code, DateTime now)
    {
        _changed.Remove(entry);
        entry.Error = code;
        entry.State = CloudVariableState.Loaded;
        entry.LastRead = DateTime.MinValue;
        QueueRead(entry, now);
        entry.Bump();
        NexusLog.Warn($"CloudVariableCache: {entry.Path} for {entry.Owner} was not stored: {code}");
    }

    private async Task SendEnsureAsync(string owner, List<PendingEnsure> batch, int generation)
    {
        var drafts = new List<CloudVariableDefinitionDraft>(batch.Count);
        foreach (var pending in batch)
            drafts.Add(pending.Draft);
        ApiResponse<List<CloudVariableEnsureResult>> answer;
        try
        {
            answer = await _client.EnsureCloudVariableDefinitions(owner, drafts).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            answer = new ApiResponse<List<CloudVariableEnsureResult>> { Success = false, Status = HttpStatusCode.ServiceUnavailable, Message = ex.Message };
        }
        bool good = answer.Success && answer.Data != null && answer.Data.Count == batch.Count;
        lock (_lock)
        {
            _ensureCall = false;
            if (generation != _generation)
                good = false;
            // didnt get through at all so ask again later with the reads still held, an import made offline gets its
            // definitions once the service answers
            else if (!good && Failure(answer) is Unreachable or RateLimited)
            {
                var again = DateTime.UtcNow + Backoff(++_ensureFailures) - EnsureGather;
                if (!_ensures.TryGetValue(owner, out var list))
                    _ensures[owner] = list = new List<PendingEnsure>();
                foreach (var pending in batch)
                    list.Add(new PendingEnsure { Draft = pending.Draft, Done = pending.Done, Queued = again });
                NexusLog.Warn($"CloudVariableCache: {batch.Count} definitions for {owner} not made yet, asked again later ({(int)answer.Status} {answer.Error ?? answer.Message})");
                return;
            }
            else
            {
                if (good)
                    _ensureFailures = 0;
                foreach (var pending in batch)
                {
                    var key = (owner, pending.Draft.Subpath!);
                    if (_ensuring.TryGetValue(key, out int left) && left > 1)
                        _ensuring[key] = left - 1;
                    else
                        _ensuring.Remove(key);
                }
            }
        }
        if (!good)
            NexusLog.Warn($"CloudVariableCache: {batch.Count} definitions for {owner} could not be made ({(int)answer.Status} {answer.Error ?? answer.Message})");
        for (int i = 0; i < batch.Count; i++)
            batch[i].Done.TrySetResult(good ? answer.Data![i] : null);
    }

    private static string Failure(ApiResponse answer) => answer.Status switch
    {
        HttpStatusCode.Unauthorized => SignedOut,
        HttpStatusCode.TooManyRequests => RateLimited,
        HttpStatusCode.RequestTimeout or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.InternalServerError => Unreachable,
        HttpStatusCode.OK => Unreachable,
        _ => answer.Error ?? "refused",
    };

    private static TimeSpan Backoff(int failures)
    {
        double seconds = RetryAfterFailure.TotalSeconds * System.Math.Pow(2, System.Math.Min(failures - 1, 10));
        return TimeSpan.FromSeconds(System.Math.Min(seconds, RetryMost.TotalSeconds));
    }

    // what a text costs in the request, the serializer writes anything outside plain ASCII as a six character escape, lovely
    private static int Escaped(string? text)
    {
        if (text == null)
            return 4;
        int size = 2;
        foreach (char c in text)
            size += c is >= ' ' and <= '~' ? (c is '"' or '\\' ? 2 : 1) : 6;
        return size;
    }

    private static bool SameAccess(CloudVariableAccessInfo a, CloudVariableAccessInfo b)
        => a.Read == b.Read && a.Write == b.Write && a.WorldRead == b.WorldRead && a.WorldWrite == b.WorldWrite;

    private static bool SameDefinition(CloudVariableDefinitionInfo? a, CloudVariableDefinitionInfo b)
        => a != null && a.VariableType == b.VariableType && a.DefaultValue == b.DefaultValue && a.UpdatedAt == b.UpdatedAt;
}
