// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Server.Config;
using Lumora.Server.Identity;
using Lumora.Server.Logging;
using Lumora.Server.Terminal;

namespace Lumora.Server.Host;

// THE LIFECYCLE. -xlinka
// every world in a numbered place: started, autosaved, restarted on its timers, and on a crash restarted, left
// closed or the process ends, as its config says. a process with nothing running and nothing coming back exits with
// a code instead of sitting there looking healthy. main thread only, time comes in as seconds so a test can drive it
public sealed class ServerHost
{
    public const double FirstRestartDelay = 5;
    public const double CrashWindow = 600;
    public const int CrashLimit = 3;
    public const int StartTries = 10;
    public const double StartBackoffMax = 300;
    public const double StopSaveWait = 90;
    public const double StopAllWait = 150;
    public const double CloseWait = 10;
    public const double UnlistGrace = 1.5;
    public const double PostponeRestart = 600;

    private readonly IWorldBackend _backend;
    private readonly IHostKeySession _key;
    private readonly Action<ServerLogLevel, string, string> _log;
    private readonly Action<int> _exit;
    private readonly Action<string> _readyLine;
    private readonly List<HostedWorld> _slots = new();
    private readonly List<(SaveJob Job, HostedWorld Slot, Action<string, bool>? Reply)> _watched = new();

    private bool _readyShown;
    private bool _exited;
    private double _stopStarted;
    private double _allClosedAt = -1;

    public ServerConfig Config { get; private set; }
    public IReadOnlyList<HostedWorld> Worlds => _slots;
    public bool Stopping { get; private set; }
    public int StopCode { get; private set; }
    public double StartedAt { get; private set; }
    public bool Ready => _readyShown;

    public ServerHost(ServerConfig config, IWorldBackend backend, IHostKeySession key, Action<ServerLogLevel, string, string> log,
        Action<int> exit, Action<string> readyLine)
    {
        Config = config;
        _backend = backend;
        _key = key;
        _log = log;
        _exit = exit;
        _readyLine = readyLine;
    }

    public void Start(double now)
    {
        StartedAt = now;
        foreach (var entry in Config.Worlds)
        {
            if (!entry.Enabled)
                continue;
            _slots.Add(new HostedWorld { Number = entry.Number, Entry = entry, StartAt = now });
        }
        _key.Start(now);
        Info(LogCategories.Server, $"hosting {_slots.Count} world{Plural(_slots.Count)} from {Config.SourcePath}");
    }

    public void Tick(double now)
    {
        if (_exited)
            return;
        _key.Tick(now);
        // the token went for good mid run: a server hosts nothing without one, so it saves, leaves the list and
        // stops - xlinka
        if (!Stopping && _readyShown && _key.State == KeyState.Refused)
        {
            Error(LogCategories.Key, "the host key was refused, stopping");
            RequestStop(save: true, ExitCodes.Key, now);
        }
        if (!Stopping && _key.State == KeyState.Ineligible)
        {
            for (int i = 0; i < _slots.Count; i++)
                Suspend(_slots[i], now);
        }
        for (int i = 0; i < _slots.Count; i++)
            Step(_slots[i], now);
        WatchSaves(now);
        if (Stopping)
            StepStop(now);
        else
            CheckReadyAndAlive(now);
    }

    // SLOTS - xlinka

    private void Step(HostedWorld slot, double now)
    {
        slot.Handle?.Tick(now);
        switch (slot.State)
        {
            case SlotState.Waiting:
                if (Stopping)
                {
                    slot.State = SlotState.Closed;
                    break;
                }
                if (now < slot.StartAt)
                    break;
                if (_key.State != KeyState.Ready)
                {
                    slot.State = SlotState.WaitingForKey;
                    break;
                }
                Open(slot, now);
                break;
            case SlotState.WaitingForKey:
                if (Stopping)
                    slot.State = SlotState.Closed;
                else if (_key.State == KeyState.Ready)
                    slot.State = SlotState.Waiting;
                else if (_key.State is KeyState.NoKey or KeyState.Refused)
                {
                    slot.State = SlotState.Closed;
                    slot.Note = _key.State == KeyState.NoKey ? "needs a host key" : "host key refused";
                    Error(LogCategories.Key, $"{Strong(slot)} isn't starting: a server hosts nothing without a host token, and "
                        + (_key.State == KeyState.NoKey ? $"there is no key (server.keyFile or {ServerConfig.KeyEnvironment})"
                            : "the key was refused, see above"));
                }
                break;
            case SlotState.Opening:
                StepOpening(slot, now);
                break;
            case SlotState.Running:
                StepRunning(slot, now);
                break;
            case SlotState.Saving:
                StepSaving(slot, now);
                break;
            case SlotState.Closing:
                if (slot.Handle == null || slot.Handle.Phase is WorldPhase.Gone or WorldPhase.Failed || now - slot.CloseAskedAt >= CloseWait)
                    Closed(slot, now);
                break;
        }
    }

    private void Open(HostedWorld slot, double now)
    {
        slot.Handle = _backend.Open(slot.Entry, Config, now);
        slot.State = SlotState.Opening;
        slot.OpenedAt = now;
        slot.Note = null;
        Info(LogCategories.World, $"{Strong(slot)} starting from {slot.Entry.Source}");
    }

    private void StepOpening(HostedWorld slot, double now)
    {
        var handle = slot.Handle;
        if (handle == null)
        {
            slot.State = SlotState.Waiting;
            return;
        }
        if (handle.Phase == WorldPhase.Running)
        {
            slot.State = SlotState.Running;
            slot.RunningSince = now;
            slot.RunningSinceUtc = DateTime.UtcNow;
            slot.StartFailures = 0;
            slot.HadPeople = false;
            slot.EmptySince = -1;
            slot.NextAutosaveAt = slot.Entry.AutosaveMinutes > 0 ? now + slot.Entry.AutosaveMinutes * 60 : double.MaxValue;
            Info(LogCategories.World, $"{Strong(slot)} running ({slot.Entry.Access}, up to {slot.Entry.MaxUsers} people)");
            return;
        }
        if (handle.Phase is WorldPhase.Failed or WorldPhase.Gone)
        {
            slot.StartFailures++;
            string why = handle.Problem ?? "it didn't open";
            slot.Handle = null;
            if (Stopping)
            {
                slot.State = SlotState.Closed;
                return;
            }
            if (handle.CantRetry)
            {
                Error(LogCategories.World, $"{Strong(slot)} won't start: {why}");
                slot.State = SlotState.Closed;
                slot.Note = "can't start";
                return;
            }
            switch (slot.Entry.Restart.OnCrash)
            {
                case CrashPolicy.Exit:
                    Error(LogCategories.World, $"{Strong(slot)} failed to start: {why}. its crash policy is exit");
                    RequestStop(save: true, ExitCodes.WorldCrashed, now);
                    slot.State = SlotState.Closed;
                    break;
                case CrashPolicy.KeepClosed:
                    Error(LogCategories.World, $"{Strong(slot)} failed to start: {why}. kept closed");
                    slot.State = SlotState.Closed;
                    slot.Note = "failed to start";
                    break;
                default:
                    if (slot.StartFailures >= StartTries)
                    {
                        Error(LogCategories.World, $"{Strong(slot)} failed to start {slot.StartFailures} times: {why}. giving up, it stays closed");
                        slot.State = SlotState.Closed;
                        slot.Note = "failed to start";
                        break;
                    }
                    double wait = System.Math.Min(StartBackoffMax, 10 * System.Math.Pow(2, slot.StartFailures - 1));
                    Warn(LogCategories.World, $"{Strong(slot)} failed to start: {why}. trying again in {LogGate.Span(TimeSpan.FromSeconds(wait))}");
                    slot.State = SlotState.Waiting;
                    slot.StartAt = now + wait;
                    break;
            }
        }
    }

    private void StepRunning(HostedWorld slot, double now)
    {
        var handle = slot.Handle;
        if (handle == null || handle.Phase is WorldPhase.Gone or WorldPhase.Failed)
        {
            if (handle != null && handle.ClosedByHost)
            {
                Closed(slot, now);
                return;
            }
            Crashed(slot, now, handle?.Problem);
            return;
        }
        if (Stopping)
            return;

        int people = handle.People;
        if (people > 0)
        {
            slot.HadPeople = true;
            slot.EmptySince = -1;
        }
        else if (slot.EmptySince < 0)
        {
            slot.EmptySince = now;
        }

        var restart = slot.Entry.Restart;
        if (restart.EveryHours > 0 && now - slot.RunningSince >= restart.EveryHours * 3600)
        {
            BeginRestart(slot, now, $"its {Hours(restart.EveryHours)} restart", scheduled: true);
            return;
        }
        if (restart.WhenEmptyMinutes > 0 && slot.HadPeople && slot.EmptySince >= 0 && now - slot.EmptySince >= restart.WhenEmptyMinutes * 60)
        {
            BeginRestart(slot, now, $"empty for {LogGate.Span(TimeSpan.FromMinutes(restart.WhenEmptyMinutes))}", scheduled: true);
            return;
        }
        if (now >= slot.NextAutosaveAt)
        {
            slot.NextAutosaveAt = now + slot.Entry.AutosaveMinutes * 60;
            var job = handle.Save(now, onlyIfChanged: true);
            slot.LastSave = job;
            Watch(job, slot, null);
        }
    }

    private void Crashed(HostedWorld slot, double now, string? why)
    {
        slot.Handle = null;
        if (now - slot.FirstCrashAt > CrashWindow)
        {
            slot.FirstCrashAt = now;
            slot.RecentCrashes = 0;
        }
        slot.RecentCrashes++;
        string reason = string.IsNullOrWhiteSpace(why) ? string.Empty : $" ({why})";
        switch (slot.Entry.Restart.OnCrash)
        {
            case CrashPolicy.Exit:
                Error(LogCategories.World, $"{Strong(slot)} went away{reason}. its crash policy is exit");
                slot.State = SlotState.Closed;
                slot.Note = "crashed";
                RequestStop(save: true, ExitCodes.WorldCrashed, now);
                break;
            case CrashPolicy.KeepClosed:
                Error(LogCategories.World, $"{Strong(slot)} went away{reason}. kept closed");
                slot.State = SlotState.Closed;
                slot.Note = "crashed";
                break;
            default:
                if (slot.RecentCrashes > CrashLimit)
                {
                    Error(LogCategories.World, $"{Strong(slot)} went away{reason}, {slot.RecentCrashes} times in {LogGate.Span(TimeSpan.FromSeconds(CrashWindow))}. it stays closed");
                    slot.State = SlotState.Closed;
                    slot.Note = "crashed too often";
                    break;
                }
                Error(LogCategories.World, $"{Strong(slot)} went away{reason}, restarting in {FirstRestartDelay:0} s");
                slot.State = SlotState.Waiting;
                slot.StartAt = now + FirstRestartDelay;
                break;
        }
    }

    // RESTART, CLOSE, SAVE - xlinka

    public static bool SavesAtAll(WorldEntry entry) => entry.SaveTo != SaveTarget.None && (entry.SaveOnStop || entry.AutosaveMinutes > 0);

    public void BeginRestart(HostedWorld slot, double now, string why, bool scheduled = false, Action<string, bool>? reply = null)
    {
        if (slot.State != SlotState.Running || slot.Handle == null)
        {
            if (slot.State is SlotState.Closed or SlotState.Waiting or SlotState.WaitingForKey)
            {
                slot.State = SlotState.Waiting;
                slot.StartAt = now;
                slot.RecentCrashes = 0;
                slot.StartFailures = 0;
                reply?.Invoke($"{slot.Number} {slot.Name}: starting", false);
            }
            else
            {
                reply?.Invoke($"{slot.Number} {slot.Name} is {Word(slot.State)}, try again in a moment", true);
            }
            return;
        }
        Info(LogCategories.World, $"{Strong(slot)} restarting: {why}");
        reply?.Invoke($"{slot.Number} {slot.Name}: restarting", false);
        slot.ReopenAfterClose = true;
        slot.Note = scheduled ? "scheduled" : null;
        if (SavesAtAll(slot.Entry))
        {
            var job = slot.Handle.Save(now, onlyIfChanged: false);
            slot.PendingSave = job;
            slot.LastSave = job;
            slot.State = SlotState.Saving;
            Watch(job, slot, reply);
            return;
        }
        Close(slot, now);
    }

    public void CloseWorld(HostedWorld slot, double now, bool save, Action<string, bool>? reply = null)
    {
        if (slot.State is SlotState.Closed)
        {
            reply?.Invoke($"{slot.Number} {slot.Name} is already closed", true);
            return;
        }
        slot.ReopenAfterClose = false;
        if (slot.State is SlotState.Waiting or SlotState.WaitingForKey)
        {
            slot.State = SlotState.Closed;
            slot.Note = "closed";
            reply?.Invoke($"{slot.Number} {slot.Name}: closed", false);
            return;
        }
        if (slot.State == SlotState.Running && save && slot.Handle != null && slot.Entry.SaveTo != SaveTarget.None)
        {
            var job = slot.Handle.Save(now, onlyIfChanged: false);
            slot.PendingSave = job;
            slot.LastSave = job;
            slot.State = SlotState.Saving;
            Watch(job, slot, reply);
            reply?.Invoke($"{slot.Number} {slot.Name}: saving, then closing", false);
            return;
        }
        reply?.Invoke($"{slot.Number} {slot.Name}: closing", false);
        Close(slot, now);
    }

    public SaveJob? SaveWorld(HostedWorld slot, double now, Action<string, bool>? reply)
    {
        if (slot.State != SlotState.Running || slot.Handle == null)
        {
            reply?.Invoke($"{slot.Number} {slot.Name} isn't running", true);
            return null;
        }
        if (slot.Entry.SaveTo == SaveTarget.None)
        {
            reply?.Invoke($"{slot.Number} {slot.Name} has saveTo none, nothing to save to", true);
            return null;
        }
        var job = slot.Handle.Save(now, onlyIfChanged: false);
        slot.LastSave = job;
        Watch(job, slot, reply);
        return job;
    }

    private void StepSaving(HostedWorld slot, double now)
    {
        var job = slot.PendingSave;
        if (slot.Handle == null || slot.Handle.Phase is WorldPhase.Gone or WorldPhase.Failed)
        {
            slot.PendingSave = null;
            if (slot.Handle?.ClosedByHost == true)
                Closed(slot, now);
            else
                Crashed(slot, now, slot.Handle?.Problem);
            return;
        }
        if (job == null)
        {
            Close(slot, now);
            return;
        }
        // a restart only needs the save written here, the upload carries on in the background. a stop waits for it -
        // xlinka
        bool written = job.State is SaveState.Saved or SaveState.Synced;
        bool done = Stopping ? job.Done || (written && now - _stopStarted >= StopSaveWait) || now - _stopStarted >= StopAllWait
            : written || job.State == SaveState.Failed;
        if (!done)
            return;
        if (job.State == SaveState.Failed && !Stopping && slot.ReopenAfterClose && slot.Note == "scheduled")
        {
            Error(LogCategories.Save, $"{Strong(slot)} didn't save ({job.Problem}), its restart waits {LogGate.Span(TimeSpan.FromSeconds(PostponeRestart))}");
            slot.PendingSave = null;
            slot.ReopenAfterClose = false;
            slot.State = SlotState.Running;
            slot.RunningSince = now - slot.Entry.Restart.EveryHours * 3600 + PostponeRestart;
            slot.EmptySince = now;
            return;
        }
        slot.PendingSave = null;
        Close(slot, now);
    }

    private void Close(HostedWorld slot, double now)
    {
        slot.CloseAskedAt = now;
        slot.State = SlotState.Closing;
        try
        {
            slot.Handle?.Close();
        }
        catch (Exception ex)
        {
            Error(LogCategories.World, $"{Strong(slot)} close threw: {ex.Message}");
        }
    }

    // the owner may not host right now: save, close and leave the list, then wait for the key to be accepted
    // again - xlinka
    private void Suspend(HostedWorld slot, double now)
    {
        switch (slot.State)
        {
            case SlotState.Running when slot.Handle != null:
                slot.HoldForKey = true;
                slot.ReopenAfterClose = false;
                if (SavesAtAll(slot.Entry))
                {
                    var job = slot.Handle.Save(now, onlyIfChanged: false);
                    slot.PendingSave = job;
                    slot.LastSave = job;
                    slot.State = SlotState.Saving;
                    Watch(job, slot, null);
                }
                else
                {
                    Close(slot, now);
                }
                break;
            case SlotState.Opening:
                slot.HoldForKey = true;
                Close(slot, now);
                break;
            case SlotState.Waiting:
                slot.State = SlotState.WaitingForKey;
                break;
        }
    }

    private void Closed(HostedWorld slot, double now)
    {
        slot.Handle = null;
        if (slot.HoldForKey && !Stopping)
        {
            slot.HoldForKey = false;
            slot.State = SlotState.WaitingForKey;
            slot.Note = "waiting for the owner";
            Info(LogCategories.World, $"{Strong(slot)} closed until the owner may host again");
            return;
        }
        if (slot.ReopenAfterClose && !Stopping)
        {
            slot.ReopenAfterClose = false;
            slot.State = SlotState.Waiting;
            slot.StartAt = now + 1;
            return;
        }
        slot.State = SlotState.Closed;
        slot.Note ??= "closed";
        if (!Stopping)
            Info(LogCategories.World, $"{Strong(slot)} closed");
    }

    private void Watch(SaveJob job, HostedWorld slot, Action<string, bool>? reply) => _watched.Add((job, slot, reply));

    private void WatchSaves(double now)
    {
        for (int i = _watched.Count - 1; i >= 0; i--)
        {
            var (job, slot, reply) = _watched[i];
            if (job.State == SaveState.Failed)
            {
                string line = $"{Strong(slot)} not saved: {job.Problem}";
                Error(LogCategories.Save, line);
                reply?.Invoke(Plain(line), true);
                _watched.RemoveAt(i);
                continue;
            }
            if (job.State is SaveState.Saved or SaveState.Synced && !job.Announced)
            {
                job.Announced = true;
                slot.LastSavedUtc = DateTime.UtcNow;
                if (!job.Where.StartsWith("unchanged", StringComparison.Ordinal))
                {
                    string line = $"{Strong(slot)} saved{(job.Where.Length > 0 ? " to " + job.Where : string.Empty)}";
                    Info(LogCategories.Save, line);
                    reply?.Invoke(Plain(line), false);
                }
            }
            if (job.State == SaveState.Synced)
            {
                if (!job.SyncAnnounced && !job.Where.StartsWith("unchanged", StringComparison.Ordinal) && job.SyncedAt > job.SavedAt + 0.01)
                {
                    string line = $"{Strong(slot)} synced {LogGate.Span(TimeSpan.FromSeconds(System.Math.Max(0, job.SyncedAt - job.SavedAt)))} later";
                    Info(LogCategories.Save, line);
                    reply?.Invoke(Plain(line), false);
                }
                job.SyncAnnounced = true;
                _watched.RemoveAt(i);
            }
        }
    }

    // STOPPING - xlinka

    public void RequestStop(bool save, int code, double now)
    {
        if (Stopping)
        {
            if (code != ExitCodes.Clean && StopCode == ExitCodes.Clean)
                StopCode = code;
            return;
        }
        Stopping = true;
        StopCode = code;
        _stopStarted = now;
        int saving = 0;
        foreach (var slot in _slots)
        {
            slot.ReopenAfterClose = false;
            switch (slot.State)
            {
                case SlotState.Running:
                    if (save && slot.Entry.SaveOnStop && slot.Entry.SaveTo != SaveTarget.None && slot.Handle != null)
                    {
                        var job = slot.Handle.Save(now, onlyIfChanged: false);
                        slot.PendingSave = job;
                        slot.LastSave = job;
                        slot.State = SlotState.Saving;
                        Watch(job, slot, null);
                        saving++;
                    }
                    else
                    {
                        Close(slot, now);
                    }
                    break;
                case SlotState.Opening:
                    Close(slot, now);
                    break;
                case SlotState.Waiting:
                case SlotState.WaitingForKey:
                    slot.State = SlotState.Closed;
                    break;
            }
        }
        Info(LogCategories.Server, saving > 0
            ? $"stopping: saving {saving} world{Plural(saving)} first, then closing"
            : $"stopping{(save ? string.Empty : " without saving")}");
    }

    private void StepStop(double now)
    {
        if (now - _stopStarted >= StopAllWait)
        {
            foreach (var slot in _slots)
            {
                if (slot.State is SlotState.Saving)
                {
                    Warn(LogCategories.Save, $"{Strong(slot)} still saving after {StopAllWait:0} s, closing it anyway");
                    slot.PendingSave = null;
                    Close(slot, now);
                }
            }
        }
        foreach (var slot in _slots)
        {
            if (slot.State != SlotState.Closed)
                return;
        }
        if (_allClosedAt < 0)
        {
            // closing a session takes its listing down on a background call, give it a moment before the process goes -
            // xlinka
            _allClosedAt = now;
            return;
        }
        if (now - _allClosedAt < UnlistGrace)
            return;
        _exited = true;
        Info(LogCategories.Server, $"stopped: {ExitCodes.Describe(StopCode)} (exit {StopCode})");
        _exit(StopCode);
    }

    private void CheckReadyAndAlive(double now)
    {
        if (!_readyShown)
        {
            foreach (var slot in _slots)
            {
                if (slot.State is SlotState.Opening or SlotState.WaitingForKey
                    || (slot.State == SlotState.Waiting && slot.StartFailures == 0))
                    return;
            }
            int running = Count(SlotState.Running);
            if (running == 0)
            {
                bool key = _slots.Exists(s => s.Note is "needs a host key" or "host key refused");
                Error(LogCategories.Server, "no world could start, see above");
                RequestStop(save: false, key ? ExitCodes.Key : ExitCodes.NoWorlds, now);
                return;
            }
            _readyShown = true;
            _readyLine($"Lumora server ready: {running} of {_slots.Count} world{Plural(_slots.Count)} running");
            return;
        }
        foreach (var slot in _slots)
        {
            if (slot.IsAlive)
                return;
        }
        Error(LogCategories.Server, "every world is closed and none will restart, stopping");
        RequestStop(save: false, ExitCodes.NoWorlds, now);
    }

    private int Count(SlotState state)
    {
        int n = 0;
        foreach (var slot in _slots)
        {
            if (slot.State == state)
                n++;
        }
        return n;
    }

    // CONSOLE STARTS AND RELOADS - xlinka

    public HostedWorld AddAdHoc(WorldEntry entry, double now)
    {
        int number = 1;
        foreach (var slot in _slots)
            number = System.Math.Max(number, slot.Number + 1);
        foreach (var configured in Config.Worlds)
            number = System.Math.Max(number, configured.Number + 1);
        var added = new HostedWorld { Number = number, Entry = entry with { Number = number }, AdHoc = true, StartAt = now };
        _slots.Add(added);
        _readyShown = true;
        return added;
    }

    public HostedWorld? StartEntry(WorldEntry entry, double now)
    {
        foreach (var slot in _slots)
        {
            if (slot.Number == entry.Number && !slot.AdHoc)
            {
                if (slot.State != SlotState.Closed)
                    return null;
                slot.Entry = entry;
                slot.State = SlotState.Waiting;
                slot.StartAt = now;
                slot.RecentCrashes = 0;
                slot.StartFailures = 0;
                slot.Note = null;
                return slot;
            }
        }
        var added = new HostedWorld { Number = entry.Number, Entry = entry, StartAt = now };
        _slots.Add(added);
        return added;
    }

    // live settings take at once, a different source, port, mode or access waits for that world's next restart - xlinka
    public List<string> Reload(ServerConfig config, double now)
    {
        var notes = new List<string>();
        var old = Config;
        Config = config;
        foreach (var entry in config.Worlds)
        {
            var slot = _slots.Find(s => s.Number == entry.Number && !s.AdHoc);
            if (slot == null)
            {
                if (entry.Enabled && !Stopping)
                {
                    _slots.Add(new HostedWorld { Number = entry.Number, Entry = entry, StartAt = now });
                    notes.Add($"{entry.Number} {entry.DisplayName}: new, starting");
                }
                continue;
            }
            var before = slot.Entry;
            if (before.Source != entry.Source || before.Port != entry.Port || before.Mode != entry.Mode || before.Access != entry.Access
                || before.Group != entry.Group || before.MaxUsers != entry.MaxUsers || before.Mature != entry.Mature)
                notes.Add($"{entry.Number} {entry.DisplayName}: source, port, mode, access, group or size changed, takes effect on its next restart");
            if (!entry.Enabled && slot.State != SlotState.Closed)
                notes.Add($"{entry.Number} {entry.DisplayName}: turned off in the config, still running until you close it");
            slot.Entry = entry;
            if (slot.State == SlotState.Running)
            {
                slot.NextAutosaveAt = entry.AutosaveMinutes > 0 ? now + entry.AutosaveMinutes * 60 : double.MaxValue;
                if (slot.Handle != null)
                    _backend.Reconfigure(slot.Handle, entry, config);
            }
        }
        foreach (var slot in _slots)
        {
            if (!slot.AdHoc && !config.Worlds.Any(e => e.Number == slot.Number) && slot.State != SlotState.Closed)
                notes.Add($"{slot.Number} {slot.Name}: gone from the config, still running until you close it");
        }
        if (old.Server.KeyFile != config.Server.KeyFile)
            notes.Add("server.keyFile changed, the key is read again on the next start");
        if (old.Server.TickRate != config.Server.TickRate)
            notes.Add("server.tickRate changed, takes effect on the next start");
        return notes;
    }

    public HostedWorld? Find(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return null;
        query = query.Trim().TrimStart('#');
        if (int.TryParse(query, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            return _slots.Find(s => s.Number == number);
        var exact = _slots.FindAll(s => string.Equals(s.Name, query, StringComparison.OrdinalIgnoreCase));
        if (exact.Count == 1)
            return exact[0];
        var prefix = _slots.FindAll(s => s.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase));
        return prefix.Count == 1 ? prefix[0] : null;
    }

    // WORDS - xlinka

    public static string Word(SlotState state) => state switch
    {
        SlotState.Waiting => "waiting",
        SlotState.WaitingForKey => "waiting for key",
        SlotState.Opening => "starting",
        SlotState.Running => "running",
        SlotState.Saving => "saving",
        SlotState.Closing => "closing",
        _ => "closed",
    };

    private static string Strong(HostedWorld slot) => Ansi.Strong(Ansi.OneLine(slot.Name));

    private static string Plain(string text) => Ansi.Render(text, false);

    private static string Plural(int n) => n == 1 ? string.Empty : "s";

    private static string Hours(double hours) => hours >= 1 && System.Math.Abs(hours - System.Math.Round(hours)) < 0.001
        ? $"{(int)System.Math.Round(hours)} h"
        : LogGate.Span(TimeSpan.FromHours(hours));

    private void Info(string category, string text) => _log(ServerLogLevel.Info, category, text);

    private void Warn(string category, string text) => _log(ServerLogLevel.Warn, category, text);

    private void Error(string category, string text) => _log(ServerLogLevel.Error, category, text);
}
