// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Osc;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Components.Network;

// No socket or packet before WebAccess approves the exact IPv4 address/port; a named local port needs its own approval.
// IPv4 literals prevent later DNS changes from altering the approved destination. Paths send once at start, then on change or deadline.
[ComponentCategory("Network/OSC")]
public sealed class OscSender : OscHandler
{
    public readonly Sync<Uri> URL = new();

    public readonly Sync<int> LocalPort = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<bool> IsSending = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> ConnectionError = new();

    public readonly Sync<OscSendMode> SendMode = new(OscSendMode.SendIndividually);

    // seconds between resends of an unchanged value, infinity sends only on change
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> AutoResendInterval = new(float.PositiveInfinity);

    private readonly List<OscMessage> _outgoing = new();
    private CancellationTokenSource? _stop;
    private UdpSender? _sender;
    private string? _error;
    private Uri? _url;
    private int _localPort;
    private bool _handling;
    private bool _sendEverything;
    private AccessTarget[]? _allowances;

    protected override bool IsConfigurationValid
        => Parse(URL.Value, out _) && LocalPort.Value is >= 0 and <= AccessTarget.MaxPort;

    protected override bool IsHandling => _handling;

    protected override IReadOnlyList<AccessTarget>? Allowances => _allowances;

    // udp or osc scheme, a literal reachable IPv4 address, a port
    private static bool Parse(Uri? url, out IPEndPoint target)
    {
        target = null!;
        if (url is not { IsAbsoluteUri: true } || url.Scheme is not ("udp" or "osc") || url.Port is < 1 or > AccessTarget.MaxPort
            || url.HostNameType != UriHostNameType.IPv4 || !IPAddress.TryParse(url.Host, out var address)
            || !WebAddressFilter.IsReachable(address))
            return false;
        target = new IPEndPoint(address, url.Port);
        return true;
    }

    protected override void StartHandling()
    {
        if (!Parse(URL.Value, out var target))
            return;
        _handling = true;
        _url = URL.Value;
        _localPort = LocalPort.Value;
        _sendEverything = true;
        _error = null;
        SetStatus(ConnectionError, string.Empty);
        var place = AccessWorld.Of(World);
        var host = AccessTarget.ToHost(AccessScope.OscSend, target.Address.ToString(), target.Port).In(place);
        var from = AccessTarget.OnLocalPort(AccessScope.OscSendFrom, _localPort).In(place);
        _allowances = _localPort == 0 ? new[] { host } : new[] { host, from };
        NoteAsking();
        var stop = new CancellationTokenSource();
        _stop = stop;
        _ = OpenAsync(target, _localPort, host, from, World.Name, AccessReason.Value, stop);
    }

    private async Task OpenAsync(IPEndPoint target, int localPort, AccessTarget host, AccessTarget from, string worldName, string? stated, CancellationTokenSource stop)
    {
        UdpSender? sender = null;
        string? error = null;
        try
        {
            var access = ScriptWebClient.Shared.Access;
            var answer = await access.AskAsync(host, Asker, worldName, stated, stop.Token).ConfigureAwait(false);
            if (answer == WebAccessAnswer.Allowed && localPort != 0)
                answer = await access.AskAsync(from, Asker, worldName, stated, stop.Token).ConfigureAwait(false);
            if (answer == WebAccessAnswer.Allowed)
                sender = UdpSender.Open(target, localPort, allowBroadcast: false, out error);
            else
            {
                error = answer == WebAccessAnswer.Denied
                    ? $"Sending to {target} was denied"
                    : $"Sending to {target} was not answered";
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var world = World;
        if (world == null || world.IsDisposed)
        {
            sender?.Dispose();
            return;
        }
        world.RunSynchronously(() =>
        {
            if (stop.IsCancellationRequested || IsDestroyed)
            {
                sender?.Dispose();
                return;
            }
            _sender = sender;
            _error = error;
            NoteAnswered(sender != null);
        });
    }

    protected override void UpdateConfiguration()
    {
        if (URL.Value == _url && LocalPort.Value == _localPort)
            return;
        StopHandling();
        StartHandling();
    }

    protected override void StopHandling()
    {
        _handling = false;
        _stop?.Cancel();
        _stop = null;
        _sender?.Dispose();
        _sender = null;
        _error = null;
        _url = null;
        _localPort = -1;
        SetStatus(IsSending, false);
        SetStatus(ConnectionError, string.Empty);
    }

    protected override void ClearStatus()
    {
        SetStatus(IsSending, false);
        SetStatus(ConnectionError, string.Empty);
    }

    // for direct sends, null when sent, else the reason. world thread
    public string? Send(OscMessage message)
    {
        if (!ShouldBeHandling)
            return "This machine is not handling this sender";
        if (_sender == null)
            return string.IsNullOrEmpty(_error) ? "The sender is not open" : _error;
        return _sender.TrySend(message.ToBytes()) ? null : "The message was too big, or too many are going out";
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!ShouldBeHandling)
            return;
        bool open = _sender is { IsOpen: true };
        SetStatus(IsSending, open);
        if (!open)
        {
            SetStatus(ConnectionError, _error ?? string.Empty);
            return;
        }

        double now = World.Time.TotalTime;
        float resend = AutoResendInterval.Value;
        _outgoing.Clear();
        foreach (var path in Values)
        {
            if (Build(path.Key, path.Value, now, resend) is { } message)
                _outgoing.Add(message);
        }
        _sendEverything = false;
        if (_outgoing.Count == 0)
            return;
        if (SendMode.Value == OscSendMode.SendAsBundles)
            SendBundles();
        else
        {
            foreach (var message in _outgoing)
                _sender!.TrySend(message.ToBytes());
        }
    }

    // gaps in the indices go out as N so the rest keep their positions
    private OscMessage? Build(string path, Dictionary<int, List<OscValueHandler>> slots, double now, float resend)
    {
        int length = 0;
        bool due = _sendEverything;
        foreach (var slot in slots)
        {
            if (FirstOn(slot.Value) is not { } first)
                continue;
            length = System.Math.Max(length, slot.Key + 1);
            due |= first.HasChanged || now - first.LastSendTime >= resend;
        }
        if (length == 0 || !due)
            return null;

        var arguments = new OscArgument[length];
        for (int i = 0; i < length; i++)
            arguments[i] = OscArgument.Null;
        foreach (var slot in slots)
        {
            if (FirstOn(slot.Value) is { } first)
                arguments[slot.Key] = first.TakeForSending(now);
        }
        return new OscMessage(path, arguments);
    }

    private static OscValueHandler? FirstOn(List<OscValueHandler> holders)
    {
        foreach (var holder in holders)
        {
            if (holder.IsOn)
                return holder;
        }
        return null;
    }

    // one bundle per datagram, the bundle header and each element's size count against it
    private void SendBundles()
    {
        const int BundleHead = 16;
        var bundle = new List<OscPacket>();
        int size = BundleHead;
        ulong time = OscTime.FromDateTime(DateTime.UtcNow);
        foreach (var message in _outgoing)
        {
            int length = message.ToBytes().Length + 4;
            if (bundle.Count > 0 && size + length > UdpLimits.MaxDatagramBytes)
            {
                _sender!.TrySend(new OscBundle(time, bundle).ToBytes());
                bundle = new List<OscPacket>();
                size = BundleHead;
            }
            bundle.Add(message);
            size += length;
        }
        if (bundle.Count > 0)
            _sender!.TrySend(new OscBundle(time, bundle).ToBytes());
    }
}
