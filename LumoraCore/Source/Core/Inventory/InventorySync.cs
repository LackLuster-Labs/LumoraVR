// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Persistence;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public readonly struct InventorySyncStatus
{
    public readonly int Pending;
    public readonly int Syncing;
    public readonly int Failed;
    // of the blob uploading now, -1 when none
    public readonly int Percent;
    // textures in the current upload with variants still to go
    public readonly int Variants;
    public readonly bool OutOfSpace;
    public readonly string? LastError;
    // saves held until the email is verified
    public readonly bool WaitingForEmail;

    public InventorySyncStatus(int pending, int syncing, int failed, int percent, int variants, bool outOfSpace, string? lastError,
        bool waitingForEmail = false)
    {
        WaitingForEmail = waitingForEmail;
        Pending = pending;
        Syncing = syncing;
        Failed = failed;
        Percent = percent;
        Variants = variants;
        OutOfSpace = outOfSpace;
        LastError = lastError;
    }

    // warning colour for storage full or saves parked and nothing else moving
    public bool IsProblem => OutOfSpace || (WaitingForEmail && Pending > 0) || (Variants == 0 && Pending + Syncing == 0 && Failed > 0);
}

public static class InventorySync
{
    public const string Table = "inventory";
    private const string PictureExtension = ".jpg";
    private const string ClearPictureExtension = ".png";

    // world pictures are JPEG of the view, item pictures PNG with a clear background
    // filed and sent as what they are so nothing that trusts the name decodes them wrong
    private static string PictureExtensionOf(byte[] picture)
        => picture.Length >= 8 && picture[0] == 0x89 && picture[1] == 0x50 && picture[2] == 0x4E && picture[3] == 0x47
            ? ClearPictureExtension
            : PictureExtension;

    private static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromMinutes(5),
    };
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(30);

    private static readonly object Gate = new();
    private static readonly Dictionary<string, InventoryRow> Rows = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim Wake = new(0, 1);
    // held from writing a save's files until its row names them, and while an uploaded save drops its copies, so
    // neither drops a file the other is about to name
    private static readonly SemaphoreSlim Keeping = new(1, 1);

    private static IInventoryService? _service;
    private static LocalDB? _db;
    // account the running queue uploads for, null until known
    private static string? _account;
    private static CancellationTokenSource? _run;
    private static string? _current;
    private static CancellationTokenSource? _currentHalt;
    private static TaskCompletionSource? _currentDone;
    private static int _percent = -1;
    private static int _variants;
    private static long _revision;
    private static long _storage;
    // last raised out of space flag, 1 = set
    private static int _full;
    // last quota the service reported, and for which account
    private static string? _roomOf;
    private static long _room;
    private static string? _notice;
    private static bool _emailHeld;
    // missing parts this run already tried to re-upload, once each
    private static readonly HashSet<string> Repairing = new(StringComparer.Ordinal);

    // any change, upload progress included. raised off the main thread
    public static event Action? Changed;

    public static IInventoryService? Service => _service;
    public static bool SignedIn => _service?.SignedIn == true;

    public static string? Account
    {
        get
        {
            lock (Gate)
                return _account;
        }
    }

    // bumped when a save is added, removed, renamed or moved, or the account changes, so older listings are stale
    // progress and queue steps don't bump it
    public static long Revision => Interlocked.Read(ref _revision);

    // bumped when account storage might read differently, a save finished uploading or got parked, a save or item was
    // deleted, or the out of space flag changed
    public static long StorageRevision => Interlocked.Read(ref _storage);

    public static InventorySyncStatus Status
    {
        get
        {
            lock (Gate)
            {
                int pending = 0, syncing = 0, failed = 0;
                bool full = false;
                InventoryRow? lastFailed = null;
                if (_account != null)
                {
                    foreach (var row in Rows.Values)
                    {
                        if (row.Account != _account)
                            continue;
                        // parked saves keep the flag while retrying, until one gets through
                        full |= row.OutOfSpace && row.State != InventoryRowState.Synced;
                        switch (row.State)
                        {
                            case InventoryRowState.Pending:
                                pending++;
                                break;
                            case InventoryRowState.Syncing:
                                syncing++;
                                break;
                            case InventoryRowState.Failed:
                                failed++;
                                if (lastFailed == null || row.SavedUtc > lastFailed.SavedUtc)
                                    lastFailed = row;
                                break;
                        }
                    }
                }
                return new InventorySyncStatus(pending, syncing, failed, syncing > 0 ? _percent : -1, _variants, full, lastFailed?.LastError,
                    _emailHeld);
            }
        }
    }

    public static string Describe(in InventorySyncStatus status)
    {
        if (status.WaitingForEmail && status.Pending + status.Syncing > 0)
            return AccountEmailLocale.SyncWaiting.Resolve();
        if (status.OutOfSpace)
            return InventoryLocale.OutOfSpace.Resolve();
        if (status.Variants > 0)
            return InventoryLocale.UploadingVariants(status.Variants.ToString()).Resolve();
        int waiting = status.Pending + status.Syncing;
        if (waiting > 0)
            return (status.Percent >= 0 ? InventoryLocale.SyncingPercent(waiting, status.Percent) : InventoryLocale.Syncing(waiting)).Resolve();
        if (status.Failed > 0)
            return InventoryLocale.SyncError(status.LastError ?? InventoryLocale.SaveDidNotGoUp.Resolve()).Resolve();
        return InventoryLocale.AllSynced.Resolve();
    }

    public static string? TakeNotice() => Interlocked.Exchange(ref _notice, null);

    internal static void Repair(IReadOnlyList<string> parts)
    {
        var service = _service;
        var db = Engine.Current?.LocalDB;
        if (service == null || !service.SignedIn || db == null || parts.Count == 0 || AccountEmail.SavesHeld)
            return;
        var fresh = new List<string>(parts.Count);
        lock (Gate)
        {
            foreach (var hash in parts)
            {
                if (Repairing.Add(hash))
                    fresh.Add(hash);
            }
        }
        if (fresh.Count == 0)
            return;
        var cache = Engine.Current?.ContentCache;
        _ = Task.Run(async () =>
        {
            int back = 0;
            foreach (var hash in fresh)
            {
                try
                {
                    var (bytes, extension, _) = await CloudAssetPacker.LocalCopyAsync(db, cache, hash).ConfigureAwait(false);
                    if (bytes == null)
                        continue;
                    var answer = await service.UploadAsync(hash, bytes, extension, null, CancellationToken.None).ConfigureAwait(false);
                    if (answer.Success)
                        back++;
                    else
                        LumoraLogger.Warn($"Inventory: a missing part ({hash}) did not go back up: {answer.Message ?? ((int)answer.Status).ToString()}");
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"Inventory: a missing part ({hash}) could not be put back: {ex.Message}");
                }
            }
            if (back == 0)
                return;
            LumoraLogger.Log($"Inventory: put back {back} missing part(s) from this machine.");
            NoteStorage();
            Bump();
        });
    }

    public static void Attach(LumoraClient client) => Use(new LumoraInventoryService(client));

    // real service at startup, null on shutdown. stops whatever ran and re-reads the rows from the database
    public static void Use(IInventoryService? service)
    {
        IInventoryService? old;
        CancellationTokenSource? stop;
        lock (Gate)
        {
            old = _service;
            _service = service;
            stop = _run;
            _run = null;
            Rows.Clear();
            _db = null;
            _account = null;
        }
        stop?.Cancel();
        if (old != null)
        {
            old.AccountChanged -= OnAccountChanged;
            old.BackOnline -= OnBackOnline;
        }
        if (service != null)
        {
            service.AccountChanged += OnAccountChanged;
            service.BackOnline += OnBackOnline;
        }
        OnAccountChanged();
    }

    public static List<InventoryRow> Snapshot()
    {
        lock (Gate)
        {
            var rows = new List<InventoryRow>(Rows.Count);
            foreach (var row in Rows.Values)
                rows.Add(row.Clone());
            return rows;
        }
    }

    public static void Retry(string id) => RetryWhere(row => row.Id == id);

    internal static void EmailCleared()
    {
        bool was;
        lock (Gate)
        {
            was = _emailHeld;
            _emailHeld = false;
        }
        if (!was)
            return;
        LumoraLogger.Log("Inventory: the email is verified; the saves that waited go up now.");
        Signal();
        RaiseChanged();
    }

    public static void RetryAll() => RetryWhere(_ => true);

    internal static void SpaceFreed()
    {
        NoteStorage();
        RetryWhere(row => row.OutOfSpace);
    }

    // more room than last seen means space freed elsewhere so parked saves try again -xlinka
    internal static void QuotaSeen(string? account, long usedBytes, long limitBytes)
    {
        bool more;
        lock (Gate)
        {
            if (account == null || account != _account)
                return;
            long room = limitBytes - usedBytes;
            more = _roomOf == account && room > _room;
            _roomOf = account;
            _room = room;
        }
        if (more)
            RetryWhere(row => row.OutOfSpace);
    }

    private static void RetryWhere(Func<InventoryRow, bool> which)
    {
        var again = new List<InventoryRow>();
        lock (Gate)
        {
            foreach (var row in Rows.Values)
            {
                if (row.Account != _account || row.Held || row.State == InventoryRowState.Synced
                    || row.State == InventoryRowState.Syncing || !which(row))
                    continue;
                Requeue(row);
                again.Add(row);
            }
        }
        if (again.Count == 0)
            return;
        foreach (var row in again)
            _ = PersistAsync(row);
        Signal();
        RaiseChanged();
    }

    // SAVING

    // no network wait here, a save works offline. runs off the caller's thread, which is the world's -xlinka
    // baseVersion = the service version of itemId the caller started from, null to overwrite whatever is there
    internal static Task<InventoryResult> SaveAsync(DataTreeDictionary tree, string extension, string name, string kind, InventoryPlace place,
        byte[]? picture, string? mode, string? itemId = null, long? baseVersion = null)
        => Task.Run(() => SaveHereAsync(tree, extension, name, kind, place, picture, mode, itemId, baseVersion));

    private static async Task<InventoryResult> SaveHereAsync(DataTreeDictionary tree, string extension, string name, string kind, InventoryPlace place,
        byte[]? picture, string? mode, string? itemId, long? baseVersion)
    {
        var service = _service;
        if (service == null || !service.SignedIn)
            return Inventory.NotSignedIn();
        var account = Account ?? service.Account;
        if (account == null)
            return InventoryResult.Failure(InventoryLocale.StillSigningIn.Resolve());
        // refuse here dont keep it, the service wont take it till the email is verified so it would only pile up
        // offline or before the first read lands its kept and waits in the queue as usual
        await AccountEmail.EnsureKnownAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        if (AccountEmail.SavesHeld && (AccountEmail.Account == null || AccountEmail.Account == account))
            return new InventoryResult(false, AccountEmailLocale.SaveRefused.Resolve()) { Code = AccountEmail.NotVerifiedCode };
        var db = Engine.Current?.LocalDB;
        if (db == null || await Task.WhenAny(db.Ready, Task.Delay(ReadyWait)).ConfigureAwait(false) != db.Ready)
            return InventoryResult.Failure(InventoryLocale.CacheNotUp.Resolve());
        Load(db);
        await CloudAssetPacker.GatherAbsentAsync(tree, db).ConfigureAwait(false);
        string? owner = string.IsNullOrEmpty(place.OwnerId) || place.OwnerId == account ? null : place.OwnerId;
        string? folderId = place.FolderId;

        // stop and hold a pending save of this item before replacing it, or it can write its stored row back -xlinka
        InventoryRow? previous = null;
        if (itemId != null)
        {
            previous = await HoldAsync(itemId).ConfigureAwait(false);
            if (previous != null)
                (name, folderId, owner) = (previous.Name, previous.Folder, previous.Owner);
            else
                (name, folderId) = await ListedAsAsync(service, itemId, name, folderId, owner).ConfigureAwait(false);
            // a save still waiting here never reached the service, so this one stands on the same version it did
            if (previous != null)
                baseVersion = previous.BaseVersion ?? baseVersion;
        }
        else
            baseVersion = null;

        List<string> missing;
        long localBytes;
        byte[] bytes;
        try
        {
            (missing, localBytes) = await CloudAssetPacker.CheckFilesAsync(tree, db).ConfigureAwait(false);
            bytes = DataTreeConverter.SaveToBytes(tree);
        }
        catch (Exception ex)
        {
            if (previous != null)
                Release(previous);
            return InventoryResult.Failure(InventoryLocale.PackFailed(name, ex.Message).Resolve());
        }
        InventoryRow row;
        await Keeping.WaitAsync().ConfigureAwait(false);
        try
        {
            var uri = await db.SaveAssetAsync(bytes, extension).ConfigureAwait(false);
            if (uri == null)
            {
                if (previous != null)
                    Release(previous);
                return InventoryResult.Failure(InventoryLocale.KeepFailed(name).Resolve());
            }
            string? thumbnail = picture == null ? null : await db.SaveAssetAsync(picture, PictureExtensionOf(picture)).ConfigureAwait(false);

            row = new InventoryRow
            {
                Id = itemId ?? Guid.NewGuid().ToString(),
                Account = account,
                Name = name,
                Kind = kind,
                Folder = string.IsNullOrEmpty(folderId) ? Inventory.Root : folderId!,
                Owner = owner,
                Mode = mode,
                LocalUri = uri,
                ThumbnailUri = thumbnail,
                // whole save size once synced, tree plus picture plus the files it names
                Size = bytes.LongLength + (picture?.LongLength ?? 0) + localBytes,
                SavedUtc = DateTime.UtcNow,
                State = InventoryRowState.Pending,
                BaseVersion = baseVersion is > 0 ? baseVersion : null,
                Mature = string.Equals(kind, Inventory.WorldKind, StringComparison.OrdinalIgnoreCase) ? null : MatureTree.Marked(tree.TryGetNode("Object")),
            };
            if (!await db.PutRowAsync(Table, row.Id, row.ToFields()).ConfigureAwait(false))
            {
                // failed, a later index write mustnt carry it and the save it was replacing goes back as it was
                if (previous != null)
                {
                    await PersistAsync(previous).ConfigureAwait(false);
                    Release(previous);
                }
                else
                    await db.DeleteRowAsync(Table, row.Id).ConfigureAwait(false);
                return InventoryResult.Failure(InventoryLocale.KeepFailed(name).Resolve());
            }
            lock (Gate)
            {
                if (ReferenceEquals(_db, db))
                    Rows[row.Id] = row;
                if (previous != null)
                {
                    previous.Gone = true;
                    previous.Held = false;
                }
            }
        }
        finally
        {
            Keeping.Release();
        }
        if (previous != null)
            await DropCopiesAsync(db, previous).ConfigureAwait(false);
        Bump();
        Signal();
        if (missing.Count > 0)
            LumoraLogger.Warn($"Inventory: \"{name}\" saved without {missing.Count} file(s) missing on this machine: {string.Join("; ", missing)}");
        return InventoryResult.Success(missing.Count == 0 ? $"Saved \"{name}\"{Inventory.SyncingTail}" : Inventory.LeftOut(name, missing), row.Id);
    }

    private static async Task<(string name, string? folderId)> ListedAsAsync(IInventoryService service, string itemId, string name, string? folderId,
        string? owner)
    {
        try
        {
            var listed = await service.ListAsync(string.IsNullOrEmpty(folderId) ? Inventory.Root : folderId!, owner).ConfigureAwait(false);
            if (!listed.Failed && listed.Data != null)
            {
                foreach (var item in listed.Data.Items)
                {
                    if (string.Equals(item.Id, itemId, StringComparison.Ordinal))
                        return (item.Name, item.FolderId ?? Inventory.Root);
                }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Inventory: couldn't look up \"{name}\" before saving over it: {ex.Message}");
        }
        return (name, folderId);
    }

    // LISTING

    // overlays the signed-in accounts not yet uploaded saves on a folder listing
    // a save the service already lists shows once, the services version once its done uploading, the local one
    // while it still has changes to send -xlinka
    internal static void MergeInto(InventoryListing listing, string folderId, string? ownerId = null)
        => Merge(listing, row => row.GoesTo(ownerId) && string.Equals(row.Folder, folderId, StringComparison.Ordinal));

    internal static void MergeSearch(InventoryListing listing, string query, string? ownerId = null)
        => Merge(listing, row => row.GoesTo(ownerId) && row.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

    // a share or unshare makes older listings stale, their badges changed
    internal static void Touch() => Bump();

    private static void Merge(InventoryListing listing, Func<InventoryRow, bool> wanted)
    {
        List<InventoryRow>? done = null;
        lock (Gate)
        {
            if (_account == null)
                return;
            var at = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < listing.Entries.Count; i++)
                at[listing.Entries[i].Id] = i;
            foreach (var row in Rows.Values)
            {
                if (row.Account != _account || !wanted(row))
                    continue;
                bool listed = at.TryGetValue(row.Id, out int index);
                if (row.State == InventoryRowState.Synced && listed)
                {
                    // service has it, its listing wins from here
                    (done ??= new List<InventoryRow>()).Add(row);
                    continue;
                }
                if (listed)
                    listing.Entries[index] = row.ToEntry();
                else
                    listing.Entries.Add(row.ToEntry());
            }
        }
        if (done != null)
        {
            foreach (var row in done)
                _ = ForgetAsync(row);
        }
    }

    internal static InventoryRow? Find(string id)
    {
        lock (Gate)
            return Rows.TryGetValue(id, out var row) && row.Account == _account ? row.Clone() : null;
    }

    // EDITS
    // an upload in flight is stopped and awaited first. null = it already landed, use the service -xlinka

    internal static async Task<InventoryResult?> RenameAsync(string id, string name)
    {
        var row = await HoldAsync(id).ConfigureAwait(false);
        if (row == null)
            return null;
        lock (Gate)
        {
            row.Name = name;
            Requeue(row);
        }
        await PersistAsync(row).ConfigureAwait(false);
        Release(row);
        Bump();
        return InventoryResult.Success(InventoryLocale.Renamed(name).Resolve());
    }

    internal static async Task<InventoryResult?> MoveAsync(string id, string folderId, string folderName)
    {
        var row = await HoldAsync(id).ConfigureAwait(false);
        if (row == null)
            return null;
        string name;
        lock (Gate)
        {
            row.Folder = string.IsNullOrEmpty(folderId) ? Inventory.Root : folderId;
            name = row.Name;
            Requeue(row);
        }
        await PersistAsync(row).ConfigureAwait(false);
        Release(row);
        Bump();
        return InventoryResult.Success(InventoryLocale.Moved(name, folderName).Resolve());
    }

    internal static async Task<InventoryResult?> DeleteAsync(string id)
    {
        var row = await HoldAsync(id).ConfigureAwait(false);
        if (row == null)
            return null;
        IInventoryService? service;
        lock (Gate)
            service = _service;
        await ForgetAsync(row).ConfigureAwait(false);
        // might have reached the service with the response lost, that copy goes too
        if (row.Sent && service != null)
            _ = DeleteSentAsync(service, id);
        NoteStorage();
        Bump();
        return InventoryResult.Success(InventoryLocale.Deleted(row.Name).Resolve());
    }

    // the service copy used quota, deleting it frees that
    private static async Task DeleteSentAsync(IInventoryService service, string id)
    {
        var answer = await service.DeleteItemAsync(id).ConfigureAwait(false);
        if (answer.Success)
            SpaceFreed();
    }

    // folder deleted on the service with its contents, so local saves headed into it go too instead of turning up at
    // the root later
    internal static async Task DropFolderAsync(string folderId)
    {
        var ids = new List<string>();
        lock (Gate)
        {
            foreach (var row in Rows.Values)
            {
                if (row.Account == _account && row.Folder == folderId)
                    ids.Add(row.Id);
            }
        }
        foreach (var id in ids)
            await DeleteAsync(id).ConfigureAwait(false);
    }

    // folder merged into another on the service, local saves headed for it go there instead of being refused for a gone folder
    internal static async Task RefolderAsync(string folderId, string intoId)
    {
        var ids = new List<string>();
        lock (Gate)
        {
            foreach (var row in Rows.Values)
            {
                if (row.Account == _account && row.Folder == folderId)
                    ids.Add(row.Id);
            }
        }
        foreach (var id in ids)
            await MoveAsync(id, intoId, string.Empty).ConfigureAwait(false);
    }

    // takes a save from the queue for an edit, an in-flight upload is stopped and awaited and the queue leaves the
    // row
    // alone till Release
    // null when theres no such save here or it reached the service by the time the upload stopped -xlinka
    private static async Task<InventoryRow?> HoldAsync(string id)
    {
        InventoryRow? row;
        CancellationTokenSource? halt = null;
        Task? done = null;
        lock (Gate)
        {
            if (!Rows.TryGetValue(id, out row) || row.Account != _account || row.Held)
                return null;
            row.Held = true;
            if (_current == id)
            {
                halt = _currentHalt;
                done = _currentDone?.Task;
            }
        }
        if (halt != null)
        {
            try
            {
                halt.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
        if (done != null)
            await done.ConfigureAwait(false);
        bool synced;
        lock (Gate)
            synced = row.State == InventoryRowState.Synced;
        if (!synced)
            return row;
        await ForgetAsync(row).ConfigureAwait(false);
        return null;
    }

    private static void Release(InventoryRow row)
    {
        lock (Gate)
            row.Held = false;
        Signal();
    }

    // THE QUEUE

    private static void OnAccountChanged()
    {
        var service = _service;
        CancellationTokenSource? stop;
        CancellationTokenSource? run = null;
        lock (Gate)
        {
            stop = _run;
            _account = null;
            _notice = null;
            _emailHeld = false;
            _run = null;
            if (service != null && service.SignedIn)
                _run = run = new CancellationTokenSource();
        }
        stop?.Cancel();
        Bump();
        if (run != null)
        {
            var token = run.Token;
            _ = Task.Run(() => RunAsync(service!, token));
        }
    }

    private static void OnBackOnline()
    {
        bool any = false;
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            foreach (var row in Rows.Values)
            {
                if (row.Account != _account || row.State != InventoryRowState.Pending || row.NextAttemptUtc <= now)
                    continue;
                row.NextAttemptUtc = now;
                any = true;
            }
        }
        if (any)
            Signal();
    }

    private static async Task RunAsync(IInventoryService service, CancellationToken stop)
    {
        try
        {
            string? account = service.Account;
            for (int tries = 1; account == null; tries++)
            {
                account = await service.ResolveAccountAsync(stop).ConfigureAwait(false);
                if (account == null)
                    await Task.Delay(BackoffFor(tries), stop).ConfigureAwait(false);
            }
            var db = await DatabaseAsync(stop).ConfigureAwait(false);
            lock (Gate)
            {
                if (stop.IsCancellationRequested)
                    return;
                _account = account;
                // every not-yet-uploaded row of this account goes back in the queue, parked ones too. one still
                // uploading for the replaced queue rejoins when that try ends
                foreach (var row in Rows.Values)
                {
                    if (row.Account == account && row.State != InventoryRowState.Synced && row.State != InventoryRowState.Syncing && !row.Held)
                        Requeue(row);
                }
            }
            Bump();

            while (!stop.IsCancellationRequested)
            {
                InventoryRow? next;
                TimeSpan wait;
                lock (Gate)
                    next = Head(account, out wait);
                if (next == null)
                {
                    await Wake.WaitAsync(wait, stop).ConfigureAwait(false);
                    continue;
                }
                await AttemptAsync(service, db, next, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Inventory sync: the queue stopped: {ex.Message}");
        }
    }

    // the engine may open the database after the queue is already running
    private static async Task<LocalDB> DatabaseAsync(CancellationToken stop)
    {
        while (true)
        {
            var db = Engine.Current?.LocalDB;
            if (db != null)
            {
                await db.Ready.WaitAsync(stop).ConfigureAwait(false);
                Load(db);
                return db;
            }
            await Task.Delay(TimeSpan.FromSeconds(1), stop).ConfigureAwait(false);
        }
    }

    private static void Load(LocalDB db)
    {
        List<InventoryRow>? done = null;
        lock (Gate)
        {
            if (ReferenceEquals(_db, db))
                return;
            _db = db;
            Rows.Clear();
            foreach (var (id, fields) in db.GetRows(Table))
            {
                var row = InventoryRow.FromFields(id, fields);
                if (row == null)
                    continue;
                if (row.State == InventoryRowState.Synced)
                {
                    (done ??= new List<InventoryRow>()).Add(row);
                    continue;
                }
                if (row.State == InventoryRowState.Syncing)
                    row.State = InventoryRowState.Pending;
                Rows[id] = row;
            }
        }
        if (done != null)
        {
            foreach (var row in done)
            {
                _ = db.DeleteRowAsync(Table, row.Id);
                _ = DropCopiesAsync(db, row);
            }
        }
    }

    // strictly oldest first, the rest wait behind a failing head since any of them would likely fail the same way -xlinka
    private static InventoryRow? Head(string account, out TimeSpan wait)
    {
        wait = Timeout.InfiniteTimeSpan;
        if (_emailHeld)
            return null;
        InventoryRow? head = null;
        foreach (var row in Rows.Values)
        {
            if (row.Account != account || row.State != InventoryRowState.Pending || row.Held)
                continue;
            if (head == null || row.SavedUtc < head.SavedUtc
                || (row.SavedUtc == head.SavedUtc && string.CompareOrdinal(row.Id, head.Id) < 0))
                head = row;
        }
        if (head == null)
            return null;
        var now = DateTime.UtcNow;
        if (head.NextAttemptUtc <= now)
            return head;
        wait = head.NextAttemptUtc - now;
        return null;
    }

    private static async Task AttemptAsync(IInventoryService service, LocalDB db, InventoryRow row, CancellationToken stop)
    {
        using var halt = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Gate)
        {
            row.State = InventoryRowState.Syncing;
            _current = row.Id;
            _currentHalt = halt;
            _currentDone = done;
            _percent = -1;
            _variants = 0;
        }
        RaiseChanged();
        try
        {
            Outcome outcome;
            try
            {
                outcome = await UploadAsync(service, db, row, halt.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (halt.IsCancellationRequested)
            {
                outcome = Outcome.Cancelled;
            }
            catch (Exception ex)
            {
                outcome = Outcome.Retry(ex.Message);
            }
            // a cancelled call might return instead of throwing, either way its not a failure
            if (halt.IsCancellationRequested && outcome.Kind != OutcomeKind.Done)
                outcome = Outcome.Cancelled;
            Apply(row, outcome);
            if (outcome.Kind == OutcomeKind.Held)
                AccountEmail.Refused(saves: true, joins: false);
            if (outcome.Kind == OutcomeKind.Conflict)
                await ForkAsync(db, row).ConfigureAwait(false);
            await PersistAsync(row).ConfigureAwait(false);
            if (outcome.Kind == OutcomeKind.Done)
                await DropCopiesAsync(db, row).ConfigureAwait(false);
            if (outcome.Kind is OutcomeKind.Done or OutcomeKind.Refused or OutcomeKind.NoRoom)
                NoteStorage();
        }
        finally
        {
            lock (Gate)
            {
                if (_currentDone == done)
                {
                    _current = null;
                    _currentHalt = null;
                    _currentDone = null;
                    _percent = -1;
                    _variants = 0;
                }
            }
            done.TrySetResult();
            Signal();
            RaiseChanged();
        }
    }

    // one try at one save. read the tree back and pack it, upload every file it names unless the store has it,
    // rewrite URLs to the clouds
    // then texture variants, the packed tree and the picture, and last the item once listing all of it -xlinka
    private static async Task<Outcome> UploadAsync(IInventoryService service, LocalDB db, InventoryRow row, CancellationToken ct)
    {
        var bytes = await db.ReadAssetBytesAsync(row.LocalUri).ConfigureAwait(false);
        if (bytes == null)
            return Outcome.Refused(InventoryLocale.CopyGone(row.Name).Resolve());
        DataTreeDictionary tree;
        try
        {
            tree = DataTreeConverter.LoadFromBytes(bytes) as DataTreeDictionary ?? throw new InvalidDataException("not a saved object");
        }
        catch (Exception ex)
        {
            return Outcome.Refused(InventoryLocale.CopyUnreadable(row.Name, ex.Message).Resolve());
        }

        var sink = new Sink(service);
        var problems = new List<string>();
        var dropped = new List<string>();
        var lost = new List<string>();
        var manifest = await CloudAssetPacker.PackAsync(tree, sink, db, sink.MissingAsync, problems, dropped, ct, lost,
            Engine.Current?.ContentCache).ConfigureAwait(false);
        if (problems.Count > 0)
            return sink.Verdict(Inventory.NotUploaded(row.Name, problems));
        if (dropped.Count > 0)
            LumoraLogger.Warn($"Inventory: \"{row.Name}\" goes up without {dropped.Count} file(s) missing on this machine: {string.Join("; ", dropped)}");
        if (lost.Count > 0)
            LumoraLogger.Warn($"Inventory: \"{row.Name}\" goes up naming {lost.Count} part(s) missing on the server and on this machine: {string.Join("; ", lost)}");

        var entries = new List<AssetManifestEntry>(manifest.Count);
        foreach (var entry in manifest)
            entries.Add(Listed(entry, entry.Type));
        var refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        entries.AddRange(await VariantsAsync(service, db, manifest, refused, ct).ConfigureAwait(false));
        ct.ThrowIfCancellationRequested();

        var packed = DataTreeConverter.SaveToBytes(tree);
        var (hash, error) = await sink.StoreAsync(packed, Inventory.ExtensionFor(row.Kind), ct).ConfigureAwait(false);
        if (hash == null)
            return sink.Verdict(error ?? InventoryLocale.SaveNotUp.Resolve());
        string? thumbnail = null;
        if (!string.IsNullOrEmpty(row.ThumbnailUri))
        {
            var picture = await db.ReadAssetBytesAsync(row.ThumbnailUri!).ConfigureAwait(false);
            if (picture != null)
            {
                var (shot, shotError) = await sink.StoreAsync(picture, PictureExtensionOf(picture), ct).ConfigureAwait(false);
                if (shot == null)
                    return sink.Verdict(shotError ?? InventoryLocale.PictureNotUp.Resolve());
                thumbnail = shot;
            }
        }
        ct.ThrowIfCancellationRequested();

        // no cancel from here on, an incoming edit waits so the service never holds an item this machine doesnt know about
        var put = await PutAsync(service, row, packed.LongLength, hash, thumbnail, entries).ConfigureAwait(false);
        if (!put.Success && put.Error == AccountEmail.NotVerifiedCode)
            return Outcome.Held(put.Message ?? AccountEmailLocale.SaveRefused.Resolve());
        if (!put.Success)
            return Verdict(put, InventoryLocale.ItemRefused.Resolve());
        if (put is ApiResponse<InventoryItemInfo> { Data: { Version: > 0 } saved })
            NoteVersion(row, saved.Version);

        Inventory.Keep(hash, packed, row.IsWorld);
        GpuRungUploader.QueueAfterSave(db, manifest, tree, new Sink(service, reportProgress: false), row.Account, refused);
        return Outcome.Done(hash, lost.Count == 0 ? null : InventoryPartsLocale.Lost(row.Name, lost.Count).Resolve());
    }

    private static async Task<ApiResponse> PutAsync(IInventoryService service, InventoryRow row, long size, string hash, string? thumbnail,
        List<AssetManifestEntry> entries)
    {
        long? based;
        lock (Gate)
        {
            row.Sent = true;
            based = row.BaseVersion;
        }
        var answer = await service.PutItemAsync(row.Id, row.Name, row.Kind, row.Folder, hash, thumbnail, size, row.Mode, entries,
            row.Owner, CancellationToken.None, based, row.Mature).ConfigureAwait(false);
        // a service without picture support keeps it as an object
        if (answer.Status == HttpStatusCode.BadRequest && answer.Error == "bad-kind" && row.Kind == Inventory.ImageKind)
        {
            lock (Gate)
                row.Kind = Inventory.ObjectKind;
            Bump();
            answer = await service.PutItemAsync(row.Id, row.Name, row.Kind, row.Folder, hash, thumbnail, size, row.Mode, entries,
                row.Owner, CancellationToken.None, based, row.Mature).ConfigureAwait(false);
        }
        if (answer.Error == AccountEmail.NotVerifiedCode)
            return answer;
        // a server never moves a group's world into its owner's own inventory, the save fails and says why - xlinka
        if (answer.Status == HttpStatusCode.Forbidden && !string.IsNullOrEmpty(row.Owner) && Engine.IsDedicatedServer)
            return answer.Error == "no-save-right"
                ? new ApiResponse { Status = answer.Status, Error = answer.Error, Message = "the group doesn't let this account save worlds there (no-save-right)" }
                : answer;
        if (answer.Status == HttpStatusCode.Forbidden && !string.IsNullOrEmpty(row.Owner))
        {
            LumoraLogger.Warn($"Inventory: \"{row.Name}\" can no longer go where it was saved, so it goes in at the top of your inventory.");
            lock (Gate)
            {
                row.Owner = null;
                row.Folder = Inventory.Root;
            }
            Bump();
            return await service.PutItemAsync(row.Id, row.Name, row.Kind, Inventory.Root, hash, thumbnail, size, row.Mode, entries,
                null, CancellationToken.None, based, row.Mature).ConfigureAwait(false);
        }
        if (answer.Status != HttpStatusCode.NotFound || (answer.Error != null && answer.Error != "folder") || row.Folder == Inventory.Root)
            return answer;
        LumoraLogger.Warn($"Inventory: the folder \"{row.Name}\" was saved into is gone, so it goes in at the top.");
        lock (Gate)
            row.Folder = Inventory.Root;
        Bump();
        return await service.PutItemAsync(row.Id, row.Name, row.Kind, Inventory.Root, hash, thumbnail, size, row.Mode, entries,
            row.Owner, CancellationToken.None, based, row.Mature).ConfigureAwait(false);
    }

    // open worlds saved as this item now stand on the version this machine just wrote, so the next save from one goes
    // over it
    private static void NoteVersion(InventoryRow row, long version)
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null)
            return;
        foreach (var world in manager.Worlds)
        {
            if (world != null && !world.IsDestroyed && world.SavedItemId == row.Id && world.SavedItemAccount == row.Account)
                world.SavedItemVersion = version;
        }
    }

    // another machine saved the item since this save was made, so this save becomes a new item beside it and nothing
    // anyone saved is lost. worlds open as the old item follow the copy -xlinka
    private static async Task ForkAsync(LocalDB db, InventoryRow row)
    {
        string oldId, newId = Guid.NewGuid().ToString(), name;
        lock (Gate)
        {
            oldId = row.Id;
            name = row.Name;
            if (!Rows.TryGetValue(oldId, out var live) || !ReferenceEquals(live, row) || row.Gone)
                return;
            Rows.Remove(oldId);
            row.Id = newId;
            // the base name gives way so the copy mark always fits
            string shortName = name.Length > 40 ? name[..global::Lumora.Core.Input.TextElements.Floor(name, 40)].TrimEnd() : name;
            row.Name = Inventory.CleanName(InventoryConflictLocale.CopyName(shortName).Resolve());
            row.BaseVersion = null;
            row.Sent = false;
            row.State = InventoryRowState.Pending;
            row.Attempts = 0;
            row.LastError = null;
            row.NextAttemptUtc = DateTime.MinValue;
            Rows[newId] = row;
            _notice = InventoryConflictLocale.Kept(name, row.Name).Resolve();
        }
        await PersistAsync(row).ConfigureAwait(false);
        await db.DeleteRowAsync(Table, oldId).ConfigureAwait(false);
        var manager = Engine.Current?.WorldManager;
        if (manager != null)
        {
            foreach (var world in manager.Worlds)
            {
                if (world == null || world.IsDestroyed || world.SavedItemId != oldId || world.SavedItemAccount != row.Account)
                    continue;
                world.SavedItemId = newId;
                world.SavedItemName = row.Name;
                world.SavedItemVersion = null;
            }
        }
        LumoraLogger.Warn($"Inventory: \"{name}\" was saved from somewhere else meanwhile, this save goes in beside it as \"{row.Name}\".");
        Bump();
    }

    // variant failures never fail the save since a loading machine makes its own. own sink, refusals count for
    // nothing
    // only a textures first uploader can register variants -xlinka
    private static async Task<List<AssetManifestEntry>> VariantsAsync(IInventoryService service, LocalDB db, List<CloudAssetEntry> manifest,
        HashSet<string> refused, CancellationToken ct)
    {
        var sink = new Sink(service);
        var made = new List<AssetManifestEntry>();
        var textures = new List<CloudAssetEntry>();
        foreach (var entry in manifest)
        {
            if (entry.Type == "texture" && !string.IsNullOrEmpty(entry.LocalUri))
                textures.Add(entry);
        }
        var sent = new IReadOnlyList<CloudAssetEntry>?[textures.Count];
        int left = textures.Count;
        SetVariants(left);
        try
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = CloudAssetPacker.UploadWidth, CancellationToken = ct };
            await Parallel.ForEachAsync(System.Linq.Enumerable.Range(0, textures.Count), options, async (i, token) =>
            {
                try
                {
                    sent[i] = await CloudVariantUploader.UploadAsync(db, textures[i].LocalUri, textures[i].Hash, sink, token, refused).ConfigureAwait(false);
                }
                catch (NotImplementedException)
                {
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"Inventory: the variants of \"{textures[i].Name}\" did not go up: {ex.Message}");
                }
                SetVariants(Interlocked.Decrement(ref left));
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            SetVariants(0);
        }
        foreach (var entries in sent)
        {
            if (entries == null)
                continue;
            foreach (var entry in entries)
                made.Add(Listed(entry, "variant"));
        }
        return made;
    }

    private static AssetManifestEntry Listed(CloudAssetEntry entry, string type) => new()
    {
        Hash = entry.Hash,
        Name = entry.Name,
        Extension = entry.Extension,
        Type = type,
        SizeBytes = entry.SizeBytes,
    };

    private static void Apply(InventoryRow row, Outcome outcome)
    {
        string name;
        int attempts;
        bool firstHold = false;
        lock (Gate)
        {
            name = row.Name;
            switch (outcome.Kind)
            {
                case OutcomeKind.Done:
                    if (row.OutOfSpace)
                    {
                        foreach (var other in Rows.Values)
                        {
                            if (other.Account == row.Account && other.State != InventoryRowState.Failed)
                                other.OutOfSpace = false;
                        }
                    }
                    row.State = InventoryRowState.Synced;
                    row.CloudHash = outcome.Hash;
                    row.Attempts = 0;
                    row.LastError = null;
                    row.OutOfSpace = false;
                    row.NextAttemptUtc = DateTime.MinValue;
                    if (outcome.Message != null)
                        _notice = outcome.Message;
                    break;
                case OutcomeKind.Cancelled:
                case OutcomeKind.Conflict:
                    row.State = InventoryRowState.Pending;
                    break;
                case OutcomeKind.Held:
                    row.State = InventoryRowState.Pending;
                    row.LastError = outcome.Message;
                    row.NextAttemptUtc = DateTime.MinValue;
                    firstHold = !_emailHeld;
                    _emailHeld = true;
                    break;
                case OutcomeKind.Retry:
                    row.State = InventoryRowState.Pending;
                    row.Attempts++;
                    row.LastError = outcome.Message;
                    row.NextAttemptUtc = DateTime.UtcNow + BackoffFor(row.Attempts);
                    break;
                default:
                    row.State = InventoryRowState.Failed;
                    row.Attempts++;
                    row.LastError = outcome.Message;
                    row.OutOfSpace = outcome.Kind == OutcomeKind.NoRoom;
                    break;
            }
            attempts = row.Attempts;
        }
        switch (outcome.Kind)
        {
            case OutcomeKind.Done:
                LumoraLogger.Debug($"Inventory: \"{name}\" is on the service.");
                break;
            case OutcomeKind.Retry:
                LumoraLogger.Warn($"Inventory: \"{name}\" did not go up, trying again in {BackoffFor(attempts).TotalSeconds:0} s: {outcome.Message}");
                break;
            case OutcomeKind.Refused:
            case OutcomeKind.NoRoom:
                LumoraLogger.Warn($"Inventory: \"{name}\" is parked: {outcome.Message}");
                break;
            case OutcomeKind.Held when firstHold:
                LumoraLogger.Log("Inventory: saves wait until this account's email is verified; nothing goes up meanwhile.");
                break;
        }
    }

    private static TimeSpan BackoffFor(int attempts) => Backoff[System.Math.Clamp(attempts - 1, 0, Backoff.Length - 1)];

    // keeps the out-of-space flag across retries, so the status line stays until one gets through
    private static void Requeue(InventoryRow row)
    {
        row.State = InventoryRowState.Pending;
        row.Attempts = 0;
        row.NextAttemptUtc = DateTime.MinValue;
    }

    // a row an edit removed meanwhile gets removed again after, so a late write can't bring a deleted save back next run
    private static async Task PersistAsync(InventoryRow row)
    {
        LocalDB? db;
        Dictionary<string, string> fields;
        lock (Gate)
        {
            db = _db;
            if (db == null || row.Gone || !Rows.TryGetValue(row.Id, out var live) || !ReferenceEquals(live, row))
                return;
            fields = row.ToFields();
        }
        await db.PutRowAsync(Table, row.Id, fields).ConfigureAwait(false);
        bool gone;
        lock (Gate)
            gone = row.Gone;
        if (gone)
            await db.DeleteRowAsync(Table, row.Id).ConfigureAwait(false);
    }

    private static async Task ForgetAsync(InventoryRow row)
    {
        LocalDB? db;
        bool replaced;
        lock (Gate)
        {
            row.Gone = true;
            row.Held = false;
            bool listed = Rows.TryGetValue(row.Id, out var live);
            if (listed && ReferenceEquals(live, row))
                Rows.Remove(row.Id);
            replaced = listed && !ReferenceEquals(live, row);
            db = _db;
        }
        if (db != null && !replaced)
            await db.DeleteRowAsync(Table, row.Id).ConfigureAwait(false);
    }

    // kept only while a pending save names the same file
    // a record under another extension came in some other way like an import of the same bytes and stays -xlinka
    private static async Task DropCopiesAsync(LocalDB db, InventoryRow row)
    {
        await Keeping.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Needed(db, row, row.LocalUri) && KeptAs(db, row.LocalUri, Inventory.ExtensionFor(row.Kind)))
                await db.DeleteAssetAsync(row.LocalUri).ConfigureAwait(false);
            if (row.ThumbnailUri is { } picture && !Needed(db, row, picture)
                && (KeptAs(db, picture, PictureExtension) || KeptAs(db, picture, ClearPictureExtension)))
                await db.DeleteAssetAsync(picture).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Inventory: the copy of \"{row.Name}\" kept on this machine could not be dropped: {ex.Message}");
        }
        finally
        {
            Keeping.Release();
        }
    }

    // true while another pending save names the file, or the rows are from another database
    private static bool Needed(LocalDB db, InventoryRow done, string uri)
    {
        lock (Gate)
        {
            if (!ReferenceEquals(_db, db))
                return true;
            foreach (var other in Rows.Values)
            {
                if (!ReferenceEquals(other, done) && other.State != InventoryRowState.Synced
                    && (other.LocalUri == uri || other.ThumbnailUri == uri))
                    return true;
            }
        }
        return false;
    }

    private static bool KeptAs(LocalDB db, string uri, string extension)
        => string.Equals(db.GetExtension(uri), extension, StringComparison.OrdinalIgnoreCase);

    private static void SetVariants(int count)
    {
        lock (Gate)
        {
            if (_variants == count)
                return;
            _variants = count;
        }
        RaiseChanged();
    }

    private static void SetPercent(int percent)
    {
        lock (Gate)
        {
            if (_percent == percent)
                return;
            _percent = percent;
        }
        RaiseChanged();
    }

    private static void Signal()
    {
        try
        {
            Wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private static void Bump()
    {
        Interlocked.Increment(ref _revision);
        RaiseChanged();
    }

    private static void NoteStorage() => Interlocked.Increment(ref _storage);

    private static void RaiseChanged()
    {
        int full = Status.OutOfSpace ? 1 : 0;
        if (Interlocked.Exchange(ref _full, full) != full)
            NoteStorage();
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Inventory sync: a listener failed: {ex.Message}");
        }
    }

    // 409 = item id held by another account, sending again gets the same result
    // 409 version-conflict = another machine saved the item since, this save forks into a new item
    private static OutcomeKind Classify(ApiResponse answer)
    {
        int code = (int)answer.Status;
        if (answer.Error == AccountEmail.NotVerifiedCode)
            return OutcomeKind.Held;
        if (code == 409 && answer.Error == VersionConflictCode)
            return OutcomeKind.Conflict;
        if (code == 413)
            return OutcomeKind.NoRoom;
        if (code == 0 || code == 408 || code == 429 || code >= 500)
            return OutcomeKind.Retry;
        return OutcomeKind.Refused;
    }

    private static Outcome Verdict(ApiResponse answer, string fallback)
        => Outcome.Of(Classify(answer), string.IsNullOrWhiteSpace(answer.Message) ? fallback : answer.Message!);

    private const string VersionConflictCode = "version-conflict";

    private enum OutcomeKind
    {
        Done,
        Cancelled,
        Retry,
        Refused,
        NoRoom,
        Held,
        Conflict,
    }

    private readonly struct Outcome
    {
        public readonly OutcomeKind Kind;
        public readonly string? Message;
        public readonly string? Hash;

        private Outcome(OutcomeKind kind, string? message, string? hash)
        {
            Kind = kind;
            Message = message;
            Hash = hash;
        }

        public static Outcome Cancelled => new(OutcomeKind.Cancelled, null, null);
        public static Outcome Done(string hash, string? note = null) => new(OutcomeKind.Done, note, hash);
        public static Outcome Retry(string message) => new(OutcomeKind.Retry, message, null);
        public static Outcome Refused(string message) => new(OutcomeKind.Refused, message, null);
        public static Outcome Held(string message) => new(OutcomeKind.Held, message, null);
        public static Outcome Of(OutcomeKind kind, string message) => new(kind, message, null);
    }

    private sealed class Sink : ICloudUploadSink
    {
        private readonly IInventoryService _service;
        private readonly object _gate = new();
        private ApiResponse? _failure;
        public long Total;
        public long Done;

        // the background ready copies go up through one of these with no progress, the save's bar is long finished
        private readonly bool _reportProgress;

        public Sink(IInventoryService service, bool reportProgress = true)
        {
            _service = service;
            _reportProgress = reportProgress;
        }

        public async Task<IReadOnlyCollection<string>?> MissingAsync(IReadOnlyList<string> hashes, CancellationToken ct)
        {
            var answer = await _service.MissingAsync(hashes, ct).ConfigureAwait(false);
            return answer.Success && answer.Data != null ? answer.Data : null;
        }

        public async Task<(string? Hash, string? Error)> StoreAsync(byte[] bytes, string extension, CancellationToken ct)
        {
            var hash = ContentHash.FromBytes(bytes);
            var answer = await _service.UploadAsync(hash, bytes, extension, _reportProgress ? new Sent(this, bytes.LongLength) : null, ct).ConfigureAwait(false);
            if (answer.Success)
                return (hash, null);
            Note(answer);
            return (null, answer.Message ?? $"refused ({(int)answer.Status})");
        }

        public async Task<IReadOnlyList<string>?> ListVariantsAsync(string baseHash, CancellationToken ct)
        {
            var answer = await _service.ListVariantsAsync(baseHash, ct).ConfigureAwait(false);
            if (answer.Failed || answer.Data == null)
                return null;
            var ids = new List<string>(answer.Data.Count);
            foreach (var variant in answer.Data)
                ids.Add(variant.VariantId);
            return ids;
        }

        // service status passes through unchanged so the uploader can tell a missing blob 404 from variants refused 403
        public async Task<(bool Ok, int Status, string? Error)> RegisterVariantAsync(string baseHash, string variantId, string resultHash,
            long size, CancellationToken ct)
        {
            var answer = await _service.RegisterVariantAsync(baseHash, variantId, resultHash, size, ct).ConfigureAwait(false);
            if (answer.Success)
                return (true, (int)answer.Status, null);
            Note(answer);
            return (false, (int)answer.Status, answer.Message ?? $"refused ({(int)answer.Status})");
        }

        public Outcome Verdict(string message)
        {
            ApiResponse? failure;
            lock (_gate)
                failure = _failure;
            return failure == null ? Outcome.Refused(message) : Outcome.Of(Classify(failure), message);
        }

        private void Note(ApiResponse answer)
        {
            lock (_gate)
            {
                if (_failure == null || Grave(answer) > Grave(_failure))
                    _failure = answer;
            }
        }

        private static int Grave(ApiResponse answer) => Classify(answer) switch
        {
            OutcomeKind.Held => 4,
            OutcomeKind.NoRoom => 3,
            OutcomeKind.Refused => 2,
            _ => 1,
        };
    }

    // blobs go concurrently so percent is of all together, never the last reporter
    private sealed class Sent : IProgress<long>
    {
        private readonly Sink _sink;
        private long _reported;

        public Sent(Sink sink, long total)
        {
            _sink = sink;
            Interlocked.Add(ref sink.Total, total);
        }

        public void Report(long value)
        {
            long step = value - Interlocked.Exchange(ref _reported, value);
            long sent = Interlocked.Add(ref _sink.Done, step);
            long total = Interlocked.Read(ref _sink.Total);
            SetPercent(total <= 0 ? 100 : (int)System.Math.Clamp(sent * 100 / total, 0, 100));
        }
    }
}
