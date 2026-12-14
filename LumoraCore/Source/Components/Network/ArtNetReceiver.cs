// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Udp;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Network;

// merge only two address/physical-port sources with a 10 second silence timeout
// never accept remote ArtAddress reconfiguration - xlinka
[ComponentCategory("Network/Art-Net")]
public sealed class ArtNetReceiver : DmxReceiver
{
    // behind by more than this means the sender restarted, not a reordered packet
    private const int LateWindow = 20;
    private const double SequenceForgetSeconds = 2;
    private const double SyncHoldSeconds = 4;
    private const double SourceHoldSeconds = 10;
    private const double OutputRunningSeconds = 4;
    private const int MaxMergedSources = 2;
    private const int WaitingAlternates = 4;

    private static readonly UdpBudget PollAnswers = new(ArtNetLimits.PollAnswersPerSecond,
        ArtNetLimits.PollAnswersPerSecond * ArtNetCodec.PollReplyLength);
    private static int _reports;

    // poll reply names, short 17 chars, long 63. blank uses the defaults, plain text, truncated to fit
    public readonly Sync<string> DeviceName = new();

    public readonly Sync<string> DeviceLongName = new();

    // world thread. key, sub key, maker, sender
    public event Action<int, int, int, string>? TriggerHeard;

    // world thread. text, maker, sender
    public event Action<string, int, string>? CommandHeard;

    // world thread. latest only, at most 44 per second
    public event Action<ArtNetTimeCode, string>? TimeCodeHeard;

    // world thread. START code, value count, sender
    public event Action<int, int, string>? AlternateHeard;

    private readonly record struct HeardTrigger(int Key, int SubKey, int Oem, string From);

    private readonly record struct HeardCommand(string Text, int Maker, string From);

    private readonly DmxInbox<HeardTrigger> _triggers = new(ArtNetLimits.WaitingHeard, ArtNetLimits.HeardTriggersPerSecond);
    private readonly DmxInbox<HeardCommand> _commands = new(ArtNetLimits.WaitingHeard, ArtNetLimits.HeardCommandsPerSecond);
    private volatile string _shortNameNow = string.Empty;
    private volatile string _longNameNow = string.Empty;
    private volatile bool _mergesLatest;

    // under FrameLock
    private IPAddress? _lastSource;
    private long _syncUntil;
    private bool _timeCodeFresh;
    private bool _hasTimeCode;
    private ArtNetTimeCode _timeCode;
    private IPAddress? _timeCodeSender;
    private string _timeCodeFrom = string.Empty;
    private readonly byte[] _alternate = new byte[DmxRules.ChannelCount];
    private int _alternateLength;
    private int _alternateStart;
    private byte _alternateSequence;
    private IPAddress? _alternateSender;
    private string _alternateFrom = string.Empty;
    private bool _alternateFresh;
    private long _alternateAt;

    private long _timeCodeDue;
    private long _alternateDue;

    protected override AccessScope ReceiveScope => AccessScope.ArtNetReceive;

    protected override int ListenPort => ArtNetProtocol.Port;

    protected override int FirstUniverse => 0;

    protected override int LastUniverse => ArtNetProtocol.MaxUniverse;

    protected override int MaxSources => MaxMergedSources;

    protected override double SourceLostSeconds => SourceHoldSeconds;

    protected override void ForgetSources()
    {
        _lastSource = null;
        _syncUntil = 0;
        _timeCodeFresh = false;
        _hasTimeCode = false;
        _timeCodeSender = null;
        _timeCodeFrom = string.Empty;
        _alternateLength = 0;
        _alternateFresh = false;
        _alternateSender = null;
        // port gone, clear what came through it so none of it reaches a graph, a revoked allow least of all
        _triggers.Clear();
        _commands.Clear();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!ShouldBeHandling)
            return;
        _shortNameNow = DeviceName.Value ?? string.Empty;
        _longNameNow = DeviceLongName.Value ?? string.Empty;
        _mergesLatest = MergeMode.Value == DmxMergeMode.Latest;
        long now = Stopwatch.GetTimestamp();
        if (_triggers.TryTake(now, out var trigger))
            TriggerHeard?.Invoke(trigger.Key, trigger.SubKey, trigger.Oem, trigger.From);
        if (_commands.TryTake(now, out var command))
            CommandHeard?.Invoke(command.Text, command.Maker, command.From);
        RaiseLatest(now);
    }

    private void RaiseLatest(long now)
    {
        ArtNetTimeCode code = default;
        string codeFrom = string.Empty;
        bool codeDue = false, alternateDue = false;
        int start = 0, length = 0;
        string alternateFrom = string.Empty;
        lock (FrameLock)
        {
            if (_timeCodeFresh && now >= _timeCodeDue)
            {
                _timeCodeFresh = false;
                codeDue = true;
                code = _timeCode;
                codeFrom = _timeCodeFrom;
            }
            if (_alternateFresh && now >= _alternateDue)
            {
                _alternateFresh = false;
                alternateDue = true;
                start = _alternateStart;
                length = _alternateLength;
                alternateFrom = _alternateFrom;
            }
        }
        if (codeDue)
        {
            _timeCodeDue = now + (long)(Stopwatch.Frequency / (double)DmxRules.MaxPacketsPerSecond);
            TimeCodeHeard?.Invoke(code, codeFrom);
        }
        if (alternateDue)
        {
            _alternateDue = now + (long)(Stopwatch.Frequency / (double)DmxRules.MaxPacketsPerSecond);
            AlternateHeard?.Invoke(start, length, alternateFrom);
        }
    }

    public bool TryReadTimeCode(out ArtNetTimeCode code, out string from)
    {
        code = default;
        from = string.Empty;
        if (!ShouldBeHandling)
            return false;
        lock (FrameLock)
        {
            if (!_hasTimeCode)
                return false;
            code = _timeCode;
            from = _timeCodeFrom;
            return true;
        }
    }

    // latest alternate START code packet, copied out, up to 512 values
    public bool TryReadAlternate(Span<byte> into, out int startCode, out int length, out string from)
    {
        startCode = 0;
        length = 0;
        from = string.Empty;
        if (!ShouldBeHandling || into.Length < _alternate.Length)
            return false;
        lock (FrameLock)
        {
            if (_alternateLength == 0)
                return false;
            startCode = _alternateStart;
            length = _alternateLength;
            from = _alternateFrom;
            _alternate.AsSpan(0, length).CopyTo(into);
            return true;
        }
    }

    protected override void Take(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!ArtNetCodec.TryReadOpCode(datagram, out ushort opCode))
        {
            CountBad();
            return;
        }
        switch (opCode)
        {
            case ArtNetProtocol.OpDmx:
                if (ArtNetCodec.TryReadDmx(datagram, out var dmx))
                    TakeDmx(dmx, from);
                else
                    CountBad();
                break;
            case ArtNetProtocol.OpSync:
                if (ArtNetCodec.IsSync(datagram))
                    TakeSync(from);
                else
                    CountBad();
                break;
            case ArtNetProtocol.OpPoll:
                if (ArtNetCodec.TryReadPoll(datagram, out var poll))
                    AnswerPoll(poll, from);
                else
                    CountBad();
                break;
            case ArtNetProtocol.OpTimeCode:
                if (ArtNetCodec.TryReadTimeCode(datagram, out var code))
                    TakeTimeCode(code, from);
                else
                    CountBad();
                break;
            case ArtNetProtocol.OpTrigger:
                if (ArtNetCodec.TryReadTrigger(datagram, out var trigger))
                    TakeTrigger(trigger, from);
                else
                    CountBad();
                break;
            case ArtNetProtocol.OpCommand:
                TakeCommand(datagram, from);
                break;
            case ArtNetProtocol.OpNzs:
                if (ArtNetCodec.TryReadNzs(datagram, out var nzs))
                    TakeAlternate(nzs, from);
                else
                    CountBad();
                break;
        }
    }

    private void TakeTimeCode(in ArtNetTimeCode code, IPAddress from)
    {
        lock (FrameLock)
        {
            _timeCode = code;
            if (!from.Equals(_timeCodeSender))
            {
                _timeCodeSender = from;
                _timeCodeFrom = from.ToString();
            }
            _hasTimeCode = true;
            _timeCodeFresh = true;
        }
    }

    // keys follow the spec only with the shared OEM code. any other maker's key is taken only when it names this product
    private void TakeTrigger(in ArtTriggerPacket trigger, IPAddress from)
    {
        if (!ArtNetCodec.TriggerIsForUs(trigger.Oem, trigger.Key) || !_triggers.HasRoom)
            return;
        _triggers.Post(new HeardTrigger(trigger.Key, trigger.SubKey, trigger.Oem, from.ToString()));
    }

    private void TakeCommand(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (!_commands.HasRoom)
            return;
        if (!ArtNetCodec.TryReadCommand(datagram, out int maker, out string text))
        {
            CountBad();
            return;
        }
        _commands.Post(new HeardCommand(text, maker, from.ToString()));
    }

    private void TakeAlternate(in ArtNzsPacket nzs, IPAddress from)
    {
        if (nzs.Universe != WantedUniverse)
            return;
        long now = Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            // ordered per sender, any other sender may restart, no merging here
            if (nzs.Sequence != 0 && from.Equals(_alternateSender) && Stopwatch.GetElapsedTime(_alternateAt, now).TotalSeconds < SequenceForgetSeconds)
            {
                int ahead = (nzs.Sequence - _alternateSequence + 255) % 255;
                if (ahead == 0 || ahead >= 255 - LateWindow)
                    return;
            }
            nzs.Data.CopyTo(_alternate);
            _alternateLength = nzs.Data.Length;
            _alternateStart = nzs.StartCode;
            _alternateSequence = nzs.Sequence;
            if (!from.Equals(_alternateSender))
            {
                _alternateSender = from;
                _alternateFrom = from.ToString();
            }
            _alternateAt = now;
            _alternateFresh = true;
        }
    }

    private static Guid IdOf(IPAddress from, byte physical)
    {
        Span<byte> bytes = stackalloc byte[16];
        from.TryWriteBytes(bytes, out _);
        bytes[15] = physical;
        return new Guid(bytes);
    }

    private void TakeDmx(in ArtDmxPacket dmx, IPAddress from)
    {
        if (dmx.Universe != WantedUniverse)
            return;
        long now = Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            var id = IdOf(from, dmx.Physical);
            var source = Sources.Find(id) ?? Sources.Add(id);
            if (source == null)
                return;
            bool late = IsLate(source, dmx.Sequence, now);
            source.Heard = now;
            if (late)
                return;
            source.From = from;
            source.Heard = now;
            _lastSource = from;
            if (now < _syncUntil)
            {
                source.Parked ??= new byte[DmxRules.ChannelCount];
                dmx.Channels.CopyTo(source.Parked);
                source.ParkedLength = System.Math.Max(source.ParkedLength, dmx.Channels.Length);
                NoteHeard(source, from, now);
                return;
            }
            ReleaseParked();
            Feed(source, dmx.Channels, from, now);
        }
    }

    // a stream is one source + physical port, sequence 1..255 wrapping, 0 means unnumbered
    private static bool IsLate(DmxSourceTable.Source source, byte sequence, long now)
    {
        if (sequence == 0)
        {
            source.Sequence = 0;
            return false;
        }
        bool numbered = source.Sequence != 0 && Stopwatch.GetElapsedTime(source.Heard, now).TotalSeconds < SequenceForgetSeconds;
        if (numbered)
        {
            int ahead = (sequence - source.Sequence + 255) % 255;
            if (ahead == 0 || ahead >= 255 - LateWindow)
                return true;
        }
        source.Sequence = sequence;
        return false;
    }

    // only from the last ArtDmx source, and not while two addresses feed this, a sync means nothing to the other
    // once one lands, ArtDmx is held for the next sync until syncs stop
    private void TakeSync(IPAddress from)
    {
        long now = Stopwatch.GetTimestamp();
        lock (FrameLock)
        {
            if (_lastSource == null || !_lastSource.Equals(from))
                return;
            for (int i = 0; i < Sources.Count; i++)
            {
                if (Sources.At(i).From is { } other && !other.Equals(from))
                    return;
            }
            _syncUntil = now + (long)(Stopwatch.Frequency * SyncHoldSeconds);
            ReleaseParked();
        }
    }

    // under FrameLock
    private void ReleaseParked()
    {
        for (int i = 0; i < Sources.Count; i++)
        {
            var source = Sources.At(i);
            if (source.ParkedLength == 0)
                continue;
            // keeps its arrival time, releasing a parked frame doesn't count as hearing it again
            Feed(source, source.Parked.AsSpan(0, source.ParkedLength), source.From!, source.Heard);
            source.ParkedLength = 0;
        }
    }

    // past the timeout nothing stays parked, packet or not
    protected override void Sweep(long now)
    {
        if (_syncUntil != 0 && now >= _syncUntil)
        {
            _syncUntil = 0;
            ReleaseParked();
        }
    }

    // replies spread out per spec so a big rig's replies don't all land at once
    // budget taken first so a poll flood can't pile up queued replies
    private void AnswerPoll(in ArtPollPacket poll, IPAddress from)
    {
        int universe = WantedUniverse;
        var lease = PortLease;
        if (universe < 0 || lease == null || (poll.Targeted && (universe > poll.Top || universe < poll.Bottom)))
            return;
        if (!PollAnswers.TryTake(ArtNetCodec.PollReplyLength))
            return;
        bool outputting, merging;
        lock (FrameLock)
        {
            outputting = HeardWithin(OutputRunningSeconds, Stopwatch.GetTimestamp());
            merging = Sources.Count > 1;
        }
        var reply = ArtNetCodec.WritePollReply(AttachedNetworks.AddressFacing(from), universe, BindIndex, outputting,
            Interlocked.Increment(ref _reports) - 1, Plain(_shortNameNow), Plain(_longNameNow), merging, merging && _mergesLatest);
        var to = new IPEndPoint(from, ArtNetProtocol.Port);
        Task.Delay(Random.Shared.Next(ArtNetLimits.MaxAnswerDelayMilliseconds))
            .ContinueWith(_ => lease.TrySend(reply, to), TaskScheduler.Default);
    }

    // wire is ASCII, no control characters from world-set names
    private static string Plain(string name)
    {
        if (ArtNetCodec.IsPlainAscii(name))
            return name;
        var text = new char[name.Length];
        for (int i = 0; i < text.Length; i++)
            text[i] = name[i] is >= ' ' and < (char)0x7F ? name[i] : '?';
        return new string(text);
    }
}
