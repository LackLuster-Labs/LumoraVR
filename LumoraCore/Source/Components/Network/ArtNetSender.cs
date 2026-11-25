// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Network;

// device commands, reprogramming and fixture reads need separate device consent
// broadcast sync and discovery require network-wide consent - xlinka
[ComponentCategory("Network/Art-Net")]
public sealed class ArtNetSender : DmxSender, ArtNetDiscovery.IWatcher
{
    private static readonly DmxWindow TimeCodesOverall = new(ArtNetLimits.TimeCodesPerSecondOverall, 1);
    private static readonly DmxWindow TriggersOverall = new(ArtNetLimits.TriggersPerSecondOverall, 1);
    private static readonly DmxWindow CommandsOverall = new(ArtNetLimits.CommandsPerSecondOverall, 1);
    private static readonly DmxWindow AlternatesOverall = new(ArtNetLimits.AlternatesPerSecondOverall, 1);

    // polls the network every 2.75 s for Known Nodes and the node events. asks the user for an allow first, stops as
    // soon as it's revoked
    public readonly Sync<bool> KeepPolling = new();

    // while polling ask for diagnostics unicast to this machine. DiagnosticPriority is the lowest wanted, 16 low, 64
    // medium, 128 high, 224 critical, 240 volatile
    public readonly Sync<bool> AskForDiagnostics = new();

    public readonly Sync<int> DiagnosticPriority = new(DiagnosticLow);

    [NonPersistent]
    [DontCopy]
    public readonly Sync<bool> IsPolling = new();

    [NonPersistent]
    [DontCopy]
    public readonly Sync<string> PollError = new();

    // world thread. address, name, bind
    public event Action<string, string, int>? NodeFound;

    public event Action<string, string, int>? NodeLost;

    // world thread. text, priority, logical port, sender
    public event Action<string, int, int, string>? DiagnosticHeard;

    private const int DiagnosticLow = 0x10;

    private readonly record struct NodeChange(string Address, string Name, int Bind, bool Found);

    private readonly record struct DiagnosticLine(string Text, int Priority, int Port, string From);

    private readonly DmxInbox<NodeChange> _nodeChanges = new(ArtNetLimits.WaitingNodeEvents, ArtNetLimits.NodeEventsPerSecond);
    private readonly DmxInbox<DiagnosticLine> _diagnostics = new(ArtNetLimits.WaitingHeard, ArtNetLimits.HeardDiagnosticsPerSecond);
    private IReadOnlyList<ArtNetFoundNode> _lastSearch = Array.Empty<ArtNetFoundNode>();
    private CancellationTokenSource? _polling;
    private AccessTarget _pollYes;
    private int _pollSeenVersion;
    private bool _pollWanted;
    private string _pollError = string.Empty;
    private volatile bool _watching;
    private volatile bool _wantsDiagnostics;
    private volatile int _diagnosticPriority = DiagnosticLow;

    protected override int FirstUniverse => 0;

    protected override int LastUniverse => ArtNetProtocol.MaxUniverse;

    protected override bool TryRoute(string? address, int universe, out DmxRoute route, out string problem)
    {
        route = default;
        if (!TryParseDevice(address, out var device, out problem))
            return false;
        var to = new IPEndPoint(device, ArtNetProtocol.Port);
        route = new DmxRoute(to, AccessTarget.ToHost(AccessScope.ArtNetSend, address!, ArtNetProtocol.Port), to.ToString(), NumberOf(device));
        return true;
    }

    protected override byte[] BuildFrame(byte sequence, int universe, ReadOnlySpan<byte> channels)
        => ArtNetCodec.WriteDmx(sequence, universe, channels);

    // 1..255 wrapping, 0 tells the receiver to stop ordering
    protected override byte NextSequence(byte sequence) => sequence == byte.MaxValue ? (byte)1 : (byte)(sequence + 1);

    // spec only allows sync as a directed broadcast and every device compares it with its last sender, so it needs
    // the broadcast allow
    // where no broadcast reaches, this computer or a two-address link, it goes straight to the device the send allow names
    protected override bool TrySyncRoute(out SyncRoute route, out string problem)
    {
        route = default;
        if (!TryParseDevice(RunningTarget, out var device, out problem))
            return false;
        if (AttachedNetworks.BroadcastFacing(device) is { } network)
        {
            route = new SyncRoute(new IPEndPoint(network, ArtNetProtocol.Port), AccessTarget.OnLocalNetwork(AccessScope.ArtNetSync, ArtNetProtocol.Port),
                true, "the network", NumberOf(network));
            return true;
        }
        route = new SyncRoute(new IPEndPoint(device, ArtNetProtocol.Port), null, false, device.ToString(), NumberOf(device));
        return true;
    }

    protected override byte[] BuildSync() => ArtNetCodec.WriteSync();

    // POLLING

    public override void OnChanges()
    {
        base.OnChanges();
        KeepPollingNow();
    }

    protected override void ClearStatus()
    {
        base.ClearStatus();
        SetStatus(IsPolling, false);
        SetStatus(PollError, string.Empty);
    }

    private void KeepPollingNow()
    {
        bool wanted = ShouldBeHandling && KeepPolling.Value;
        if (wanted != _pollWanted)
        {
            _pollWanted = wanted;
            if (wanted)
                StartPolling();
            else
                StopPolling();
        }
        else if (wanted)
            WatchPollYes();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        KeepPollingNow();
        if (!ShouldBeHandling)
            return;
        // every frame, the previous handling machine may have just written its own stop
        SetStatus(IsPolling, _watching);
        SetStatus(PollError, _pollError);
        _wantsDiagnostics = _pollWanted && AskForDiagnostics.Value;
        _diagnosticPriority = System.Math.Clamp(DiagnosticPriority.Value, 0, 255);
        long now = Stopwatch.GetTimestamp();
        if (_nodeChanges.TryTake(now, out var change))
        {
            if (change.Found)
                NodeFound?.Invoke(change.Address, change.Name, change.Bind);
            else
                NodeLost?.Invoke(change.Address, change.Name, change.Bind);
        }
        if (_diagnostics.TryTake(now, out var line))
            DiagnosticHeard?.Invoke(line.Text, line.Priority, line.Port, line.From);
    }

    private void StartPolling()
    {
        _pollError = string.Empty;
        var stop = new CancellationTokenSource();
        _polling = stop;
        var world = AccessWorld.Of(World);
        _pollYes = AccessTarget.OnLocalNetwork(AccessScope.ArtNetFind, ArtNetProtocol.Port).In(world);
        string? stated = AccessReason.Value;
        var yes = _pollYes;
        _ = Task.Run(async () =>
        {
            string? error = null;
            try
            {
                var answer = await Access.AskAsync(yes, Asker, world.Name, stated, stop.Token).ConfigureAwait(false);
                if (answer != WebAccessAnswer.Allowed)
                    error = answer == WebAccessAnswer.Denied ? "Searching the network was denied" : "Searching the network was not answered";
                else if (!stop.IsCancellationRequested)
                {
                    error = ArtNetDiscovery.Watch(this);
                    // stopped while Watch ran, the stop checked before this watcher was registered
                    if (error == null && stop.IsCancellationRequested)
                    {
                        ArtNetDiscovery.Unwatch(this);
                        return;
                    }
                }
                else
                    return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (World is not { IsDisposed: false } running)
                return;
            running.RunSynchronously(() =>
            {
                if (stop.IsCancellationRequested || IsDestroyed)
                    return;
                _watching = error == null;
                _pollSeenVersion = Access.Version;
                _pollError = error ?? string.Empty;
            });
        });
    }

    private void StopPolling()
    {
        // a closing world drops what is queued, so cancel the polls here, they must not outlive it
        if (_polling != null)
        {
            _polling.Cancel();
            _polling = null;
            ArtNetDiscovery.Unwatch(this);
        }
        _watching = false;
        _pollError = string.Empty;
        _nodeChanges.Clear();
        _diagnostics.Clear();
        SetStatus(IsPolling, false);
        SetStatus(PollError, string.Empty);
    }

    // an allow revoked in settings ends the polls on the next frame
    private void WatchPollYes()
    {
        if (!_watching || Access.Version == _pollSeenVersion)
            return;
        _pollSeenVersion = Access.Version;
        if (Access.TryGetDecision(_pollYes, out bool allowed) && allowed)
            return;
        // re-asked next frame, a deny returns straight away with its reason and a forgotten answer prompts the user again
        StopPolling();
        _pollWanted = false;
    }

    public override void OnDestroy()
    {
        StopPolling();
        base.OnDestroy();
    }

    bool ArtNetDiscovery.IWatcher.WantsDiagnostics => _wantsDiagnostics;

    int ArtNetDiscovery.IWatcher.DiagnosticPriority => _diagnosticPriority;

    void ArtNetDiscovery.IWatcher.NodeFound(in ArtNetFoundNode node)
        => _nodeChanges.Post(new NodeChange(node.Address, node.Reply.ShortName, node.Reply.BindIndex, true));

    void ArtNetDiscovery.IWatcher.NodeLost(in ArtNetFoundNode node)
        => _nodeChanges.Post(new NodeChange(node.Address, node.Reply.ShortName, node.Reply.BindIndex, false));

    void ArtNetDiscovery.IWatcher.Diagnostic(string text, int priority, int logicalPort, string from)
        => _diagnostics.Post(new DiagnosticLine(text, priority, logicalPort, from));

    // SEARCH AND WHAT IT LEFT

    // runs on the handling machine, as its user
    public async Task<ArtNetSearchResult> FindNodesAsync(CancellationToken cancel)
    {
        if (RefusalToSearch is { } why)
            return ArtNetSearchResult.Failed(why);
        var result = await ArtNetSearch.FindAsync(Asker, AccessWorld.Of(World), AccessReason.Value, cancel).ConfigureAwait(false);
        if (result.Outcome == WebOutcome.Response)
            Volatile.Write(ref _lastSearch, result.Replies);
        return result;
    }

    // nodes from polling plus the last search, empty except on the handling machine
    public List<ArtNetFoundNode> KnownNodes()
    {
        var known = new List<ArtNetFoundNode>();
        if (!ShouldBeHandling)
            return known;
        if (_watching)
            known.AddRange(ArtNetDiscovery.Known());
        foreach (var node in Volatile.Read(ref _lastSearch))
        {
            if (!known.Any(k => k.Address == node.Address && k.Reply.BindIndex == node.Reply.BindIndex))
                known.Add(node);
        }
        return known;
    }

    // SENDING MORE THAN LEVELS

    public string? SendTimeCode(in ArtNetTimeCode code)
    {
        if (RefusalToSend is { } why)
            return why;
        if (!ArtNetTimeCode.IsValid(code.Hours, code.Minutes, code.Seconds, code.Frames, code.Type) || code.Stream is < 0 or > 255)
            return $"{code.Hours}:{code.Minutes}:{code.Seconds}:{code.Frames} of type {code.Type} is not a time code";
        if (!DmxPace.TryTake(PaceKey, DmxPace.TimeCodeLane, ArtNetLimits.TimeCodesPerSecond) || !TimeCodesOverall.TryTake())
            return "Time code is being sent too fast";
        return PostToTarget(ArtNetCodec.WriteTimeCode(code)) ? null : "The time code could not be sent";
    }

    public string? SendAlternateStartCode(int startCode, ReadOnlySpan<byte> values)
    {
        if (RefusalToSend is { } why)
            return why;
        if (!ArtNetCodec.IsAlternateStartCode(startCode))
            return $"{startCode} is not an alternate START code: 1 to 255, and not 204, which is RDM's";
        if (values.Length is < 1 or > DmxRules.ChannelCount)
            return $"{values.Length} values do not fit in 1 to {DmxRules.ChannelCount}";
        if (!DmxPace.TryTake(PaceKey, DmxPace.AlternateLane, ArtNetLimits.AlternatesPerSecond) || !AlternatesOverall.TryTake())
            return "Alternate START codes are being sent too fast";
        return PostToTarget(ArtNetCodec.WriteNzs(TakeSequence(), (byte)startCode, RunningUniverse, values)) ? null : "The packet could not be sent";
    }

    public Task<ArtNetSendAnswer> SendTriggerAsync(int oem, int key, int subKey, byte[] data, CancellationToken cancel)
    {
        if (oem is < 0 or > ArtNetProtocol.AnyMaker || key is < 0 or > 255 || subKey is < 0 or > 255)
            return Task.FromResult(ArtNetSendAnswer.Failed($"Maker {oem}, key {key}, sub key {subKey}: a maker is 0 to 65535, keys are 0 to 255"));
        // with the shared OEM code the spec defines four keys and no data, other makers define their own
        if (oem == ArtNetProtocol.AnyMaker)
        {
            if (key > ArtNetProtocol.MaxTriggerKey)
                return Task.FromResult(ArtNetSendAnswer.Failed($"Key {key} means nothing to every maker: 0 key press, 1 macro, 2 soft key, 3 show"));
            data = Array.Empty<byte>();
        }
        return SendControlAsync(() => ArtNetCodec.WriteTrigger(oem, (byte)key, (byte)subKey, data), DmxPace.TriggerLane, ArtNetLimits.TriggersPerSecond, TriggersOverall, cancel);
    }

    public Task<ArtNetSendAnswer> SendCommandAsync(int estaManufacturer, string? text, CancellationToken cancel)
    {
        if (estaManufacturer is < 0 or > ArtNetProtocol.AnyMaker)
            return Task.FromResult(ArtNetSendAnswer.Failed($"Maker {estaManufacturer} is not 0 to 65535"));
        if (string.IsNullOrEmpty(text) || ArtNetCodec.WriteCommand(estaManufacturer, text) is not { } packet)
            return Task.FromResult(ArtNetSendAnswer.Failed($"A command is plain text of 1 to {ArtNetProtocol.MaxTextLength - 1} characters"));
        return SendControlAsync(() => packet, DmxPace.CommandLane, ArtNetLimits.CommandsPerSecond, CommandsOverall, cancel);
    }

    // one packet to one device, on its own allow. checked every send so a revoke applies from the next one
    // starts on the world thread, off it once the answer is in
    private async Task<ArtNetSendAnswer> SendControlAsync(Func<byte[]> packet, int lane, float perSecond, DmxWindow overall, CancellationToken cancel)
    {
        if (RefusalToSend is { } why)
            return ArtNetSendAnswer.Failed(why);
        // grab socket, device and allow now, the field might already name another and the sender can move while a
        // prompt is up
        // if it does the socket is shut and nothing goes
        string address = RunningTarget!;
        var socket = RunningSocket!;
        var target = AccessTarget.ToHost(AccessScope.ArtNetControl, address, ArtNetProtocol.Port).In(AccessWorld.Of(World));
        uint pace = PaceKey;
        var answer = await Access.AskAsync(target, Asker, World.Name, AccessReason.Value, cancel).ConfigureAwait(false);
        if (answer != WebAccessAnswer.Allowed)
        {
            return ArtNetSendAnswer.Denied(answer == WebAccessAnswer.Denied
                ? $"Operating {address} was denied"
                : $"Operating {address} was not answered");
        }
        if (!DmxPace.TryTake(pace, lane, perSecond) || !overall.TryTake())
            return ArtNetSendAnswer.Failed("These are being sent too fast");
        return socket.TrySend(packet()) ? new ArtNetSendAnswer(WebOutcome.Response, string.Empty) : ArtNetSendAnswer.Failed("The packet could not be sent");
    }

    // REPROGRAMMING AND READING FIXTURES
    // the device here can differ from the levels target, blank means the levels target

    private bool TryDevice(string? address, out IPAddress device, out string problem)
    {
        if (RefusalToSearch is { } why)
        {
            device = IPAddress.None;
            problem = why;
            return false;
        }
        return TryParseDevice(string.IsNullOrEmpty(address) ? TargetAddress.Value : address, out device, out problem);
    }

    public Task<ArtNetDeviceAnswer> ChangeDeviceAsync(string? address, byte[] packet, CancellationToken cancel)
    {
        if (!TryDevice(address, out var device, out string problem))
            return Task.FromResult(ArtNetDeviceAnswer.Failed(problem));
        var world = World;
        string asker = Asker;
        string? stated = AccessReason.Value;
        // off the frame. a standing answer returns at once, the port comes next
        return Task.Run(() => ArtNetDeviceChange.SendAsync(device, NumberOf(device), packet, asker, world, stated, cancel));
    }

    public Task<ArtNetFixtureList> ListFixturesAsync(string? address, int universe, CancellationToken cancel)
    {
        if (!TryDevice(address, out var device, out string problem))
            return Task.FromResult(ArtNetFixtureList.Failed(problem));
        if (!ArtNetProtocol.IsUniverse(universe))
            return Task.FromResult(ArtNetFixtureList.Failed($"Universe {universe} is not one of 0 to {ArtNetProtocol.MaxUniverse}"));
        var world = AccessWorld.Of(World);
        string asker = Asker;
        string? stated = AccessReason.Value;
        return Task.Run(() => ArtNetFixtures.ListAsync(device, NumberOf(device), universe, asker, world, stated, cancel));
    }

    public Task<ArtNetFixtureLabels> ReadFixtureAsync(string? address, int universe, string? uid, CancellationToken cancel)
    {
        if (!TryDevice(address, out var device, out string problem))
            return Task.FromResult(ArtNetFixtureLabels.Failed(problem));
        if (!ArtNetProtocol.IsUniverse(universe))
            return Task.FromResult(ArtNetFixtureLabels.Failed($"Universe {universe} is not one of 0 to {ArtNetProtocol.MaxUniverse}"));
        if (!ArtRdmCodec.TryParseUid(uid, out long fixture))
            return Task.FromResult(ArtNetFixtureLabels.Failed($"{uid} is not a fixture's id, written as 7FF0:12345678"));
        var world = AccessWorld.Of(World);
        string asker = Asker;
        string? stated = AccessReason.Value;
        return Task.Run(() => ArtNetFixtures.ReadAsync(device, NumberOf(device), universe, fixture, asker, world, stated, cancel));
    }
}
