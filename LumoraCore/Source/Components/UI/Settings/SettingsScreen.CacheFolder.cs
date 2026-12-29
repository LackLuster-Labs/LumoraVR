// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// the cache folder rows under Asset Cache: where it is, moving it and opening it. a move copies while the game runs and
// switches at the next start, see CacheMover
public sealed partial class SettingsScreen
{
    private static readonly LocaleText CacheFolderLabel = "Settings.General.CacheFolder".AsLocale("Cache Folder");
    private static readonly LocaleText CacheMoveWord = "Settings.General.CacheFolder.Move".AsLocale("Move…");
    private readonly List<string> _cacheRows = new();
    private int _cacheVersion = -1;
    private long _cacheBytes = -1;
    private long _cacheFree = -1;
    private string _cacheDrive = string.Empty;
    private string _cacheCounted = string.Empty;
    private double _cacheCountedAt;
    private bool _cacheCounting;
    private bool _cacheOpenFailed;
    private const int TitlePath = 32;

    // last on the page, so taking them all out and adding them again keeps the order
    private void BuildCacheRows()
    {
        const string path = VideoPath;
        foreach (var key in _cacheRows)
            _entries.Remove(path, key);
        _cacheRows.Clear();
        _cacheVersion = CacheMover.Version;
        if (!CacheLocation.Offered)
            return;
        void Add(ListingItem item)
        {
            _entries.Add(path, item);
            _cacheRows.Add(item.Key);
        }

        var stage = CacheMover.Now;
        string root = CacheLocation.Root;
        string target = CacheMover.Target;
        bool counted = _cacheBytes >= 0 && CacheLocation.Same(_cacheCounted, root);
        string free = _cacheFree >= 0 ? CacheMover.Size(_cacheFree) : "?";
        string drive = _cacheDrive.Length > 0 ? _cacheDrive : CacheMover.DriveName(root);
        // the whole path on its own line, a field would cut the end of it off
        var hint = stage == CacheMover.Stage.Moved
            ? "Settings.General.CacheFolder.Switches".AsLocale("{0}\nMoves to {1} the next time Lumora starts", root, target)
            : counted
                ? "Settings.General.CacheFolder.Hint".AsLocale("{0}\n{1} there, {2} free on {3}", root, CacheMover.Size(_cacheBytes), free, drive)
                : "Settings.General.CacheFolder.Counting".AsLocale("{0}\n{1} free on {2}", root, free, drive);
        Add(new ListingAction("cachefolder", CacheFolderLabel)
        {
            DetailText = hint,
            ButtonLabel = CacheMoveWord,
            Invoke = PickCacheFolder,
            Interactable = stage != CacheMover.Stage.Moving,
        });

        switch (stage)
        {
            case CacheMover.Stage.Moving:
                long total = CacheMover.Total, copied = System.Math.Min(CacheMover.Copied, CacheMover.Total);
                int percent = total > 0 ? (int)(copied * 100 / total) : 0;
                Add(new ListingAction("cachestate", "Settings.General.CacheMoving".AsLocale("Moving the Cache, {0}%", percent))
                {
                    DetailText = "Settings.General.CacheMoving.Hint".AsLocale("{0} of {1} copied to {2}. Keep playing, it carries on in the background",
                        CacheMover.Size(copied), CacheMover.Size(total), target),
                    ButtonLabel = "Settings.General.CacheMoving.Stop".AsLocale("Stop"),
                    Destructive = true,
                    Invoke = CacheMover.Stop,
                });
                break;
            case CacheMover.Stage.Moved:
                Add(new ListingAction("cachestate", "Settings.General.CacheMoved".AsLocale("Ready to Switch"))
                {
                    DetailText = "Settings.General.CacheMoved.Hint".AsLocale("Everything is copied to {0}. Lumora uses it from the next start, then clears the old folder",
                        target),
                    ButtonLabel = "Settings.General.CacheMoved.Undo".AsLocale("Undo"),
                    Invoke = CacheMover.Undo,
                });
                break;
            case CacheMover.Stage.Failed:
                Add(new ListingAction("cachestate", "Settings.General.CacheFailed".AsLocale("The Cache Didn't Move"))
                {
                    DetailText = Refused(target),
                    ButtonLabel = "Settings.General.CacheFailed.Again".AsLocale("Pick another"),
                    Invoke = PickCacheFolder,
                });
                break;
        }

        if (CacheLocation.Missing is { } missing && stage != CacheMover.Stage.Moving)
        {
            Add(new ListingAction("cachemissing", "Settings.General.CacheMissing".AsLocale("Your Cache Folder Wasn't There"))
            {
                DetailText = "Settings.General.CacheMissing.Hint".AsLocale("{0} couldn't be found when Lumora started, maybe its drive is unplugged. This run uses the default folder. Plug the drive in and restart, or move the cache somewhere else",
                    missing),
                ButtonLabel = "Settings.General.CacheMissing.Keep".AsLocale("Keep default"),
                Invoke = () =>
                {
                    CacheLocation.KeepDefault();
                    BuildCacheRows();
                    _entryView?.RefreshValues();
                },
            });
        }

        Add(new ListingAction("cacheopen", "Settings.General.CacheOpen".AsLocale("Open Cache Folder"))
        {
            DetailText = _cacheOpenFailed
                ? "Settings.General.CacheOpen.Failed".AsLocale("Couldn't open a file manager on this device")
                : "Settings.General.CacheOpen.Hint".AsLocale("Shows it in your file manager. In VR it opens on your desktop"),
            ButtonLabel = "Settings.General.CacheOpen.Button".AsLocale("Open folder"),
            Invoke = OpenCacheFolder,
        });
        if (CacheLocation.Custom && stage is CacheMover.Stage.Idle or CacheMover.Stage.Failed)
        {
            Add(new ListingAction("cachedefault", "Settings.General.CacheDefault".AsLocale("Default Folder"))
            {
                DetailText = "Settings.General.CacheDefault.Hint".AsLocale("Move the cache back to {0}", CacheLocation.DefaultRoot),
                ButtonLabel = "Settings.General.CacheDefault.Button".AsLocale("Move back"),
                Invoke = () => AskCacheMove(CacheLocation.DefaultRoot),
            });
        }
    }

    private static LocaleText Refused(string target)
    {
        string where = CacheMover.DriveName(target);
        return CacheMover.Why switch
        {
            CacheMover.Refusal.NoRoom => "Settings.General.CacheFailed.Room".AsLocale("{0} has {1} free and the cache needs {2}. Nothing changed",
                where, CacheMover.Size(CacheMover.FreeThere), CacheMover.Size(CacheMover.Total)),
            CacheMover.Refusal.RanOut => "Settings.General.CacheFailed.RanOut".AsLocale("{0} ran out of room while copying. Nothing changed", where),
            CacheMover.Refusal.Network => "Settings.General.CacheFailed.Network".AsLocale("{0} is a network folder, the cache needs one on this device. Nothing changed", target),
            CacheMover.Refusal.Inside => "Settings.General.CacheFailed.Inside".AsLocale("{0} is inside the cache or Lumora's data folder. Nothing changed", target),
            CacheMover.Refusal.CantWrite => "Settings.General.CacheFailed.Write".AsLocale("Lumora can't write to {0}. Nothing changed", target),
            _ => "Settings.General.CacheFailed.Copy".AsLocale("A file couldn't be copied to {0}. Nothing changed", target),
        };
    }

    // the refresh tick: rows follow the copy, the size gets counted while the page is open
    private void CacheTick()
    {
        if (!CacheLocation.Offered)
            return;
        if (CacheMover.Version != _cacheVersion)
            BuildCacheRows();
        if (_activeCategory == VideoPath)
            CountCache();
    }

    // walks the whole cache so it's off the main thread and at most once a minute
    private void CountCache()
    {
        string root = CacheLocation.Root;
        double now = World.Time.TotalTime;
        // a copy only reads the folder in use, its size doesn't move worth counting again
        if (_cacheCounting || CacheLocation.Same(_cacheCounted, root) && (now - _cacheCountedAt < 60.0 || CacheMover.Now == CacheMover.Stage.Moving))
            return;
        _cacheCounting = true;
        var world = World;
        _ = Task.Run(() =>
        {
            long bytes = CacheMover.Measure(root);
            long free = CacheMover.FreeOn(root);
            string drive = CacheMover.DriveName(root);
            world.RunSynchronously(() =>
            {
                _cacheCounting = false;
                if (IsDestroyed)
                    return;
                _cacheBytes = bytes;
                _cacheFree = free;
                _cacheDrive = drive;
                _cacheCounted = root;
                _cacheCountedAt = World.Time.TotalTime;
                BuildCacheRows();
                _entryView?.RefreshValues();
                MarkDirty();
            });
        });
    }

    // the system's folder picker on a desktop. in VR it would open on the monitor, so the folder gets typed instead
    private void PickCacheFolder()
    {
        if (CacheMover.Now == CacheMover.Stage.Moving)
            return;
        if (DesktopFileDialogs?.PickFolder(CacheFolderLabel.Resolve(), CacheLocation.Root, OnThisWorld(AskCacheMove)) == true)
            return;
        ModalHost.Ask(Slot, "Settings.General.CacheType.Title".AsLocale("Move the cache"),
            "Settings.General.CacheType.Message".AsLocale("Type the folder to move it to. It's made if it isn't there yet."),
            CacheMover.Suggest(), AskCacheMove);
    }

    // the size and the free space are checked first, a pick that can't work shows why on the row and never asks
    private void AskCacheMove(string picked)
    {
        if (string.IsNullOrWhiteSpace(picked) || CacheMover.Now == CacheMover.Stage.Moving)
            return;
        string target = CacheMover.Settle(picked);
        string root = CacheLocation.Root;
        var world = World;
        _ = Task.Run(() =>
        {
            long need = CacheMover.Measure(root);
            var why = CacheMover.Check(target, need, out long free);
            world.RunSynchronously(() =>
            {
                if (IsDestroyed || why == CacheMover.Refusal.Same)
                    return;
                if (why != CacheMover.Refusal.None)
                {
                    CacheMover.Refuse(target, why, free, need);
                    return;
                }
                CacheMover.Clear();
                string room = free >= 0 ? CacheMover.Size(free) : "?";
                // a long path shrinks a title to nothing, it goes in the message instead
                bool fits = target.Length <= TitlePath;
                ModalHost.Confirm(Slot,
                    fits ? "Settings.General.CacheAsk.Title".AsLocale("Move the cache to {0}?", target) : "Settings.General.CacheAsk.TitleLong".AsLocale("Move the cache?"),
                    fits
                        ? "Settings.General.CacheAsk.Message".AsLocale("{0} goes over and {1} is free there. It copies while you play, and Lumora switches to it the next time it starts.",
                            CacheMover.Size(need), room)
                        : "Settings.General.CacheAsk.MessageLong".AsLocale("To {0}. {1} goes over and {2} is free there. It copies while you play, and Lumora switches to it the next time it starts.",
                            target, CacheMover.Size(need), room),
                    "Settings.General.CacheAsk.Move".AsLocale("Move"), () => CacheMover.Start(target, free), destructive: false);
            });
        });
    }

    private void OpenCacheFolder()
    {
        bool opened = Engine.Current?.InputInterface?.Browser?.OpenFolder(CacheLocation.Root) == true;
        if (opened == !_cacheOpenFailed)
            return;
        _cacheOpenFailed = !opened;
        BuildCacheRows();
        _entryView?.RefreshValues();
    }
}
