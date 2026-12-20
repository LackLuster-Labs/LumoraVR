// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Threading;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Desktop;

// derive the response path from bus name and token and subscribe before calling so an immediate reply cannot be missed
// accept signals only from the portal bus name - xlinka
[SupportedOSPlatform("linux")]
internal sealed class PortalSession : IDisposable
{
    private const string Service = "org.freedesktop.portal.Desktop";
    private const string ObjectPath = "/org/freedesktop/portal/desktop";
    private const string RemoteDesktop = "org.freedesktop.portal.RemoteDesktop";
    private const string ScreenCast = "org.freedesktop.portal.ScreenCast";
    private const uint DeviceKeyboard = 1, DevicePointer = 2;
    private const uint SourceMonitor = 1, SourceWindow = 2;
    private const uint CursorEmbedded = 2;
    private const uint PersistUntilRevoked = 2;
    private const uint AnswerSuccess = 0, AnswerCancelled = 1, AnswerOther = 2;
    private static readonly TimeSpan ApprovalWait = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RequestWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan InputWait = TimeSpan.FromSeconds(1);
    private const string MotionMember = "NotifyPointerMotionAbsolute";

    // Serial = PipeWire object serial the portal names the stream by, 0 when it only gives a node
    public sealed record Stream(uint Node, ulong Serial, DesktopDisplay Display);

    private readonly DBusConnection _bus;
    private readonly string _requestPrefix;
    private string _owner = string.Empty;
    private int _tokens;
    private string _session = string.Empty;
    private readonly object _inputGate = new();
    private readonly List<(string Member, string Signature, object[] Args)> _input = new();
    private Thread? _inputThread;
    private bool _inputBusy;
    private bool _inputSlowTold;

    private PortalSession(DBusConnection bus)
    {
        _bus = bus;
        _requestPrefix = "/org/freedesktop/portal/desktop/request/" + bus.UniqueName.TrimStart(':').Replace('.', '_') + "/";
    }

    public bool CanPoint { get; private set; }
    public bool CanType { get; private set; }
    public IReadOnlyList<Stream> Streams { get; private set; } = Array.Empty<Stream>();
    public bool IsOpen { get; private set; }

    // the portal said it can share single windows, so picking again is worth offering
    public bool CanShareWindows { get; private set; }

    // compositor or user ended the session, raised on the bus reader thread
    public event Action? Closed;

    // blocks the calling thread on the users reply. null with a reason, no portal, no reply or refused
    public static PortalSession? Start(string restoreToken, Action<string> saveToken, out string? problem)
    {
        problem = null;
        foreach (bool remote in new[] { true, false })
        {
            var bus = DBusConnection.OpenSession();
            if (bus == null)
            {
                problem = "No session bus to ask the desktop for its screen.";
                return null;
            }
            var session = new PortalSession(bus);
            uint answer = AnswerOther;
            try
            {
                answer = session.Open(remote, restoreToken, saveToken, out problem);
                if (answer == AnswerSuccess)
                    return session;
            }
            catch (Exception ex)
            {
                problem = "The desktop portal failed: " + ex.Message;
                LumoraLogger.Warn($"PortalSession: {ex}");
            }
            session.Dispose();
            // if remote control was denied still try a normal screen share (this one lets you pick windows)
            // note: on kde the remote control prompt has "allow without asking next time" ticked by default,
            // once allowed it never asks again and you cant get to the window picker. to undo it:
            //   flatpak permissions remote-desktop                  (find the entry for lumora)
            //   flatpak permission-remove remote-desktop <id>
            if (answer == AnswerCancelled && !remote)
                return null;
        }
        return null;
    }

    private uint Open(bool remote, string restoreToken, Action<string> saveToken, out string? problem)
    {
        problem = null;
        uint remoteVersion = VersionOf(RemoteDesktop), castVersion = VersionOf(ScreenCast);
        if (remote && remoteVersion < 1)
            return AnswerOther;
        if (castVersion < 1)
        {
            problem = "This desktop has no screen-share portal.";
            return AnswerOther;
        }
        var owner = _bus.TryCall("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "GetNameOwner", "s", Service);
        _owner = owner.Type == DBusMessage.MethodReturn && owner.Body.Length > 0 ? owner.Body[0] as string ?? string.Empty : string.Empty;
        if (_owner.Length == 0)
        {
            problem = "The desktop portal is not running.";
            return AnswerOther;
        }

        string iface = remote ? RemoteDesktop : ScreenCast;
        bool persist = remote ? remoteVersion >= 2 : castVersion >= 4;

        var created = Request(iface, "CreateSession", "a{sv}", RequestWait, Options(("session_handle_token", new DBusVariant("s", NextToken()))));
        if (created.Code != AnswerSuccess)
            return Fail(created, "start a screen share", out problem);
        _session = created.Results.TryGetValue("session_handle", out var handle) ? handle.ToString() ?? string.Empty : string.Empty;
        if (_session.Length == 0)
        {
            problem = "The desktop portal gave no session.";
            return AnswerOther;
        }
        IsOpen = true;
        _bus.OnSignal(_session, "org.freedesktop.portal.Session", "Closed", _ =>
        {
            IsOpen = false;
            WakeInput();
            Closed?.Invoke();
        }, Service, _owner);

        var keep = new List<(string, DBusVariant)>();
        if (persist)
        {
            keep.Add(("persist_mode", new DBusVariant("u", PersistUntilRevoked)));
            if (!string.IsNullOrEmpty(restoreToken))
                keep.Add(("restore_token", new DBusVariant("s", restoreToken)));
        }

        if (remote)
        {
            var devices = new List<(string, DBusVariant)> { ("types", new DBusVariant("u", DeviceKeyboard | DevicePointer)) };
            devices.AddRange(keep);
            var selected = Request(RemoteDesktop, "SelectDevices", "oa{sv}", RequestWait, new DBusObjectPath(_session), Options(devices.ToArray()));
            if (selected.Code != AnswerSuccess)
                return Fail(selected, "choose input devices", out problem);
        }

        uint windows = PropertyOf(ScreenCast, "AvailableSourceTypes") & SourceWindow;
        CanShareWindows = windows != 0;
        var sources = new List<(string, DBusVariant)>
        {
            //include windows too whenever xdg-desktop-portal is able to share them --v
            ("types", new DBusVariant("u", SourceMonitor | windows)),
            ("multiple", new DBusVariant("b", true)),
        };
        // the portal refuses a cursor mode it doesnt list, without one the cursor is left out
        if (castVersion >= 2 && (PropertyOf(ScreenCast, "AvailableCursorModes") & CursorEmbedded) != 0)
            sources.Add(("cursor_mode", new DBusVariant("u", CursorEmbedded)));
        if (!remote)
            sources.AddRange(keep);
        var chosen = Request(ScreenCast, "SelectSources", "oa{sv}", RequestWait, new DBusObjectPath(_session), Options(sources.ToArray()));
        if (chosen.Code != AnswerSuccess)
            return Fail(chosen, "choose which to share", out problem);

        var started = Request(iface, "Start", "osa{sv}", ApprovalWait, new DBusObjectPath(_session), "", Options());
        if (started.Code != AnswerSuccess)
            return Fail(started, "share the screen", out problem);
        uint granted = remote && started.Results.TryGetValue("devices", out var bits) && bits is uint value ? value : 0;
        CanPoint = (granted & DevicePointer) != 0;
        CanType = (granted & DeviceKeyboard) != 0;
        Streams = ReadStreams(started.Results);
        // dont remember window shares so you get the picker again next time
        bool sharedWindow = false;
        foreach (var stream in Streams)
        {
            if (stream.Display.Name.StartsWith("Window"))
                sharedWindow = true;
        }
        if (sharedWindow)
            saveToken("");
        else if (started.Results.TryGetValue("restore_token", out var token) && token is string text && text.Length > 0)
            saveToken(text);
        if (Streams.Count == 0)
        {
            problem = "Nothing was shared.";
            return AnswerOther;
        }
        return AnswerSuccess;
    }

    private static uint Fail(Answer answer, string what, out string? problem)
    {
        problem = answer.Code == AnswerCancelled
            ? $"Screen sharing was declined when asked to {what}."
            : $"The desktop could not {what}.";
        return answer.Code == AnswerCancelled ? AnswerCancelled : AnswerOther;
    }

    // fd to reach PipeWire through, one per caller, the caller owns it
    public int OpenPipeWire()
    {
        var reply = _bus.Call(Service, ObjectPath, ScreenCast, "OpenPipeWireRemote", "oa{sv}", new DBusObjectPath(_session), Options());
        return reply.Fds.Length > 0 ? reply.Fds[0] : -1;
    }

    // INPUT. stream coordinates, compositor logical pixels. portal refuses ungranted input, no reply requested,
    // so ungranted input is never sent

    public void PointerTo(uint node, double x, double y)
    {
        if (CanPoint)
            Notify("NotifyPointerMotionAbsolute", "oa{sv}udd", node, x, y);
    }

    public void PointerButton(int evdevButton, bool down)
    {
        if (CanPoint)
            Notify("NotifyPointerButton", "oa{sv}iu", evdevButton, down ? 1u : 0u);
    }

    public void PointerAxis(bool horizontal, int steps)
    {
        if (CanPoint)
            Notify("NotifyPointerAxisDiscrete", "oa{sv}ui", horizontal ? 1u : 0u, steps);
    }

    public void Keysym(uint keysym, bool down)
    {
        if (CanType)
            Notify("NotifyKeyboardKeysym", "oa{sv}iu", (int)keysym, down ? 1u : 0u);
    }

    // the portal can work on two calls at once and finish them out of order, so a key release sent straight behind its
    // press could get there first and leave the key held down, repeating till the next key. bloody brilliant. input
    // goes out on one thread one call at a time and each waits for its answer before the next - xlinka
    private void Notify(string member, string signature, params object[] rest)
    {
        if (!IsOpen)
            return;
        lock (_inputGate)
        {
            // only the newest pointer move matters, a slow portal doesnt get a backlog of old ones - xlinka
            int last = _input.Count - 1;
            if (member == MotionMember && last >= 0 && _input[last].Member == MotionMember)
                _input[last] = (member, signature, rest);
            else
                _input.Add((member, signature, rest));
            if (_inputThread == null)
            {
                _inputThread = new Thread(SendInput) { IsBackground = true, Name = "Desktop portal input" };
                _inputThread.Start();
            }
            Monitor.PulseAll(_inputGate);
        }
    }

    private void SendInput()
    {
        while (true)
        {
            (string Member, string Signature, object[] Args) next;
            lock (_inputGate)
            {
                while (_input.Count == 0 && IsOpen)
                    Monitor.Wait(_inputGate);
                if (!IsOpen)
                {
                    _input.Clear();
                    return;
                }
                next = _input[0];
                _input.RemoveAt(0);
                _inputBusy = true;
            }
            var args = new object[next.Args.Length + 2];
            args[0] = new DBusObjectPath(_session);
            args[1] = Options();
            next.Args.CopyTo(args, 2);
            try
            {
                if (!_bus.CallAndWait(InputWait, Service, ObjectPath, RemoteDesktop, next.Member, next.Signature, args) && !_inputSlowTold)
                {
                    _inputSlowTold = true;
                    LumoraLogger.Warn($"PortalSession: {next.Member} got no answer within {InputWait.TotalSeconds:0} s, sending on");
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"PortalSession: {next.Member} failed: {ex.Message}");
            }
            lock (_inputGate)
            {
                _inputBusy = false;
                Monitor.PulseAll(_inputGate);
            }
        }
    }

    // a release still queued goes out before the session closes or the key stays down on the desktop - xlinka
    private void DrainInput(TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        lock (_inputGate)
        {
            while ((_input.Count > 0 || _inputBusy) && IsOpen)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                    break;
                Monitor.Wait(_inputGate, left);
            }
        }
    }

    private void WakeInput()
    {
        lock (_inputGate)
            Monitor.PulseAll(_inputGate);
    }


    private readonly record struct Answer(uint Code, Dictionary<object, object> Results);

    // options dictionary is always the last argument, the request's handle token gets added to it
    private Answer Request(string iface, string member, string signature, TimeSpan wait, params object[] args)
    {
        string token = NextToken();
        ((Dictionary<string, DBusVariant>)args[^1])["handle_token"] = new DBusVariant("s", token);
        using var answered = new ManualResetEventSlim(false);
        Answer answer = new(AnswerOther, new Dictionary<object, object>());
        void OnResponse(DBusMessage message)
        {
            if (message.Body.Length >= 2 && message.Body[0] is uint code && message.Body[1] is Dictionary<object, object> results)
                answer = new Answer(code, results);
            answered.Set();
        }
        using (_bus.OnSignal(_requestPrefix + token, "org.freedesktop.portal.Request", "Response", OnResponse, Service, _owner))
        {
            var reply = _bus.Call(Service, ObjectPath, iface, member, signature, args);
            // an old portal may reply on a path of its own choosing
            string path = reply.Body.Length > 0 ? reply.Body[0]?.ToString() ?? string.Empty : string.Empty;
            using var other = path.Length > 0 && path != _requestPrefix + token
                ? _bus.OnSignal(path, "org.freedesktop.portal.Request", "Response", OnResponse, Service, _owner)
                : null;
            if (WaitHandle.WaitAny(new[] { answered.WaitHandle, _bus.Gone }, wait) != 0)
                return new Answer(AnswerOther, new Dictionary<object, object>());
        }
        return answer;
    }

    private static Dictionary<string, DBusVariant> Options(params (string Key, DBusVariant Value)[] entries)
    {
        var options = new Dictionary<string, DBusVariant>();
        foreach (var (key, value) in entries)
            options[key] = value;
        return options;
    }

    private string NextToken() => "lumora" + Environment.ProcessId + "_" + Interlocked.Increment(ref _tokens);

    private uint VersionOf(string iface) => PropertyOf(iface, "version");

    private uint PropertyOf(string iface, string property)
    {
        var reply = _bus.TryCall(Service, ObjectPath, "org.freedesktop.DBus.Properties", "Get", "ss", iface, property);
        return reply.Type == DBusMessage.MethodReturn && reply.Body.Length > 0 && reply.Body[0] is uint value ? value : 0;
    }

    private static IReadOnlyList<Stream> ReadStreams(Dictionary<object, object> results)
    {
        var streams = new List<Stream>();
        if (!results.TryGetValue("streams", out var raw) || raw is not List<object> list)
            return streams;
        int index = 0, beside = 0, monitors = 0, windows = 0;
        foreach (var item in list)
        {
            if (item is not object[] entry || entry.Length < 2 || entry[0] is not uint node || entry[1] is not Dictionary<object, object> properties)
                continue;
            bool window = properties.TryGetValue("source_type", out var t) && t is uint type && type == SourceWindow;
            var (w, h) = Pair(properties, "size");
            // kde doesnt send a size for windows, the real size comes with the video later
            if (!window && (w <= 0 || h <= 0))
                continue;
            bool placed = properties.ContainsKey("position");
            var (x, y) = placed ? Pair(properties, "position") : (beside, 0);
            beside = System.Math.Max(beside, x + w);
            ulong serial = properties.TryGetValue("pipewire-serial", out var s) && s is ulong value ? value : 0;
            string name = window ? "Window " + ++windows : "Monitor " + ++monitors;
            streams.Add(new Stream(node, serial, new DesktopDisplay(0, index, name, x, y, w, h, index == 0)));
            index++;
        }
        return streams;
    }

    private static (int, int) Pair(Dictionary<object, object> properties, string key)
        => properties.TryGetValue(key, out var value) && value is object[] pair && pair.Length == 2 && pair[0] is int a && pair[1] is int b ? (a, b) : (0, 0);

    public void Dispose()
    {
        if (IsOpen)
        {
            DrainInput(TimeSpan.FromMilliseconds(250));
            IsOpen = false;
            WakeInput();
            try
            {
                _bus.TryCall(Service, _session, "org.freedesktop.portal.Session", "Close", "");
            }
            catch (Exception)
            {
            }
        }
        _bus.Dispose();
    }
}
