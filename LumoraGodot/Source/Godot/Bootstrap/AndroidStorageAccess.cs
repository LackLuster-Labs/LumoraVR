// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Files;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// a phone's pictures, videos and music sit in shared storage behind a question to the person, asked the first time the
// file browser opens a folder there. android 13 and up asks per kind, photos and videos as one, music on its own.
// older ones have the one read permission. other kinds of file there stay hidden either way, only all files access
// shows those and the stores keep that for file managers - xlinka
public partial class AndroidStorageAccess : Node, IStorageAccess
{
    private const string AllFiles = "android.permission.MANAGE_EXTERNAL_STORAGE";
    private const string ReadStorage = "android.permission.READ_EXTERNAL_STORAGE";
    private const string Images = "android.permission.READ_MEDIA_IMAGES";
    private const string Video = "android.permission.READ_MEDIA_VIDEO";
    private const string Audio = "android.permission.READ_MEDIA_AUDIO";

    // a question the system dropped never answers, so a quiet one counts as a no and the next goes up
    private const ulong QuietMilliseconds = 4000;

    private string[] _needed = Array.Empty<string>();
    private readonly Queue<string> _queue = new();
    private string? _asking;
    private ulong _askedAt;
    private ulong _backAt;
    // the window loses focus while the system question is up. a no with no question shown means the system won't show
    // it any more, a blocked answer only the settings page can change
    private bool _shown;
    private bool _anyShown;
    private StorageAccessState _answer = StorageAccessState.NotAsked;
    private volatile StorageAccessState _state = StorageAccessState.NotAsked;

    public StorageAccessState State => _state;

    public override void _Ready()
    {
        _needed = ApiLevel() >= 33 ? new[] { Images, Video, Audio } : new[] { ReadStorage };
        GetTree().OnRequestPermissionsResult += OnAnswer;
        SetProcess(false);
        Recheck();
    }

    public override void _ExitTree()
    {
        GetTree().OnRequestPermissionsResult -= OnAnswer;
        if (ReferenceEquals(StorageAccess.Current, this))
            StorageAccess.Current = null;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
        {
            if (_asking != null)
                _shown = true;
        }
        // back from the question or the settings page, a switch turned there shows here
        else if (what == NotificationApplicationFocusIn || what == NotificationApplicationResumed)
        {
            if (_asking != null)
                _backAt = Time.GetTicksMsec();
            Recheck();
        }
    }

    public override void _Process(double delta)
    {
        if (_asking == null)
        {
            SetProcess(false);
            return;
        }
        ulong now = Time.GetTicksMsec();
        ulong quiet = _shown ? (_backAt > 0 ? now - _backAt : 0) : now - _askedAt;
        if (quiet > QuietMilliseconds)
            OnAnswer(_asking, Granted().Contains(_asking));
    }

    // shared storage, the internal one under any of its names and a card, less the app folders under Android that read
    // the same with or without the question
    public bool Covers(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        string p = path.Replace('\\', '/');
        bool shared;
        if (p == "/sdcard" || p.StartsWith("/sdcard/", StringComparison.Ordinal))
            shared = true;
        else if (p.StartsWith("/storage/", StringComparison.Ordinal))
        {
            string rest = p.Substring("/storage/".Length).TrimEnd('/');
            int cut = rest.IndexOf('/');
            string volume = cut < 0 ? rest : rest.Substring(0, cut);
            shared = volume.Length > 0 && (cut >= 0 || (volume != "emulated" && volume != "self"));
        }
        else
            shared = false;
        return shared && !p.Contains("/Android/data", StringComparison.Ordinal) && !p.Contains("/Android/obb", StringComparison.Ordinal);
    }

    public void Ask() => WorldStepper.PostToMain(StartAsking);

    public void OpenSettings() => WorldStepper.PostToMain(() =>
    {
        if (!OpenAppPage())
            LumoraLogger.Warn("Storage access: couldn't open this app's page in the system settings");
    });

    private void StartAsking()
    {
        if (_asking != null || !IsInsideTree())
            return;
        var granted = Granted();
        if (HasAll(granted))
        {
            Recheck();
            return;
        }
        _queue.Clear();
        foreach (var name in _needed)
        {
            if (!granted.Contains(name))
                _queue.Enqueue(name);
        }
        _anyShown = false;
        AskNext();
    }

    private void AskNext()
    {
        while (_queue.Count > 0)
        {
            _asking = _queue.Dequeue();
            _shown = false;
            _backAt = 0;
            _askedAt = Time.GetTicksMsec();
            _state = StorageAccessState.Asking;
            // true is granted already, no question went up
            if (!OS.RequestPermission(_asking))
            {
                SetProcess(true);
                return;
            }
        }
        _asking = null;
        _answer = HasAll(Granted()) ? StorageAccessState.Granted
            : _anyShown ? StorageAccessState.Refused
            : StorageAccessState.Blocked;
        Recheck();
    }

    private void OnAnswer(string permission, bool granted)
    {
        if (_asking == null || permission != _asking)
            return;
        _anyShown |= _shown;
        // photos and videos are one question, a no to one is a no to both
        if (!granted && permission == Images)
            Drop(Video);
        _asking = null;
        AskNext();
    }

    private void Drop(string name)
    {
        int count = _queue.Count;
        for (int i = 0; i < count; i++)
        {
            string next = _queue.Dequeue();
            if (next != name)
                _queue.Enqueue(next);
        }
    }

    private void Recheck()
    {
        if (_asking != null)
        {
            _state = StorageAccessState.Asking;
            return;
        }
        if (HasAll(Granted()))
            _state = StorageAccessState.Granted;
        // a yes taken back in the settings page is a question not asked yet
        else
            _state = _answer == StorageAccessState.Granted ? StorageAccessState.NotAsked : _answer;
    }

    private bool HasAll(HashSet<string> granted)
        => granted.Contains(AllFiles) || Array.TrueForAll(_needed, granted.Contains);

    private static HashSet<string> Granted() => new(OS.GetGrantedPermissions(), StringComparer.Ordinal);

    // "14 (SDK 34 build ...)" on every android, stock or not
    private static int ApiLevel()
    {
        string alias = OS.GetVersionAlias() ?? string.Empty;
        int at = alias.IndexOf("SDK ", StringComparison.Ordinal);
        if (at < 0)
            return 0;
        int start = at + 4;
        int end = start;
        while (end < alias.Length && char.IsDigit(alias[end]))
            end++;
        return int.TryParse(alias.AsSpan(start, end - start), out int level) ? level : 0;
    }

    private static bool OpenAppPage()
    {
        try
        {
            if (!global::Godot.Engine.HasSingleton("AndroidRuntime"))
                return false;
            var activity = global::Godot.Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();
            var uriClass = JavaClassWrapper.Wrap("android.net.Uri");
            var intentClass = JavaClassWrapper.Wrap("android.content.Intent");
            if (activity == null || uriClass == null || intentClass == null)
                return false;
            string package = activity.Call("getPackageName").AsString();
            var uri = uriClass.Call("parse", "package:" + package);
            var intent = intentClass.Call("Intent", "android.settings.APPLICATION_DETAILS_SETTINGS", uri).AsGodotObject();
            if (intent == null)
                return false;
            // started from outside an activity's own task
            intent.Call("addFlags", 0x10000000);
            activity.Call("startActivity", intent);
            return JavaClassWrapper.GetException() == null;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Storage access: settings page failed: {ex.Message}");
            return false;
        }
    }
}
