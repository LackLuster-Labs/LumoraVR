// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Session;

// host thins per receiver, its own samples too. a guest sends at its neediest receivers rate, host included
// only all-absolute groups thin like body, face, fingers, voice never. by sender clock, never message count -xlinka
internal sealed class StreamInterest
{
    internal const string PoseGroup = "Pose";

    private const float InViewCos = 0.17f;   // 80 degrees, as AvatarViewLod
    private const float AlwaysNear = 3f;
    // a sample is due after 85% of its spacing, so jitter never skips a steady sender
    private const double Slack = 0.85;

    private struct View
    {
        public float3 Head;
        public float3 Forward;
        // where the voice comes from, the head or a free camera flown off the body
        public float3 Voice;
    }

    private readonly World _world;
    private readonly Dictionary<User, View> _views = new();
    // operated camera counts as a second view, footage goes to a screen, stream or desktop window
    // so users in frame keep full rate whatever the operators head faces
    private readonly Dictionary<User, View> _cameras = new();
    private readonly List<User> _users = new();
    private ulong _viewsTick = ulong.MaxValue;
    private readonly Dictionary<(ulong Owner, ushort Group), (uint Version, Kind Kind)> _groups = new();

    private enum Kind : byte
    {
        Kept,
        Body,
        Face,
        Voice,
        // every stream in it is audio and it isnt the voice, kept whole like Kept but may relay early
        Audio,
    }
    private readonly Dictionary<ushort, double> _ownSent = new();
    private ulong _prunedTick;

    // cache each receivers lookup state once per sync tick before judging every stream sample - xlinka
    private sealed class Receiver
    {
        public User User = null!;
        public int Seat = -1;
        public bool Camera;
        public ulong Tick;
        public readonly Dictionary<(ulong Owner, ushort Group), double> Sent = new();
        public readonly Dictionary<ulong, double> Heard = new();
    }

    private readonly Dictionary<IConnection, Receiver> _receivers = new();
    private readonly List<IConnection> _links = new();
    private readonly List<IConnection> _goneLinks = new();
    private ulong _receiversTick = ulong.MaxValue;
    private readonly Receiver _here = new();

    private void RefreshReceivers(SessionConnectionManager connections)
    {
        ulong tick = _viewsTick;
        if (tick == _receiversTick)
            return;
        _receiversTick = tick;
        connections.CopyAllConnections(_links);
        foreach (var link in _links)
        {
            if (!connections.TryGetUser(link, out var user) || user == null)
                continue;
            if (!_receivers.TryGetValue(link, out var receiver))
                _receivers[link] = receiver = new Receiver();
            Place(receiver, user, tick);
        }
        _links.Clear();
        foreach (var (link, receiver) in _receivers)
        {
            if (receiver.Tick != tick)
                _goneLinks.Add(link);
        }
        foreach (var link in _goneLinks)
            _receivers.Remove(link);
        _goneLinks.Clear();
        if (_world.LocalUser is { } self)
            Place(_here, self, tick);
    }

    private void Place(Receiver receiver, User user, ulong tick)
    {
        if (!ReferenceEquals(receiver.User, user))
        {
            receiver.Sent.Clear();
            receiver.Heard.Clear();
        }
        receiver.User = user;
        receiver.Seat = _seat.TryGetValue(user, out int seat) ? seat : -1;
        receiver.Camera = _cameras.ContainsKey(user);
        receiver.Tick = tick;
    }

    // CROWDS
    // past the nearest eight a receiver gets people by rank whatever the distance. nobody watches sixty bodies at
    // full
    // rate and sixty full-rate bodies to each of sixty people absolutely flattens the hosts upload. behind the
    // receiver counts double. arrivals are smoothed so a lower rate plays late not jerky -xlinka
    private const int FullRateRanks = 8;
    private readonly Dictionary<User, int> _seat = new();
    private readonly List<View> _seen = new();
    private int[] _rank = System.Array.Empty<int>();
    private float[] _keys = System.Array.Empty<float>();
    private int[] _order = System.Array.Empty<int>();
    private int _ranked;

    private static float CrowdSpacing(int rank, Kind kind)
    {
        if (rank < FullRateRanks)
            return 0f;
        if (kind == Kind.Face)
            return rank < 16 ? 1f / 10f : rank < 32 ? 1f / 6f : 1f / 4f;
        return rank < 16 ? 1f / 30f : rank < 32 ? 1f / 15f : 1f / 10f;
    }

    private void RankViews()
    {
        int n = _seen.Count;
        _ranked = 0;
        if (n <= FullRateRanks + 1)
            return;
        if (_rank.Length < n * n)
            _rank = new int[n * n];
        if (_keys.Length < n)
        {
            _keys = new float[n];
            _order = new int[n];
        }
        for (int r = 0; r < n; r++)
        {
            var receiver = _seen[r];
            int m = 0;
            for (int o = 0; o < n; o++)
            {
                if (o == r)
                    continue;
                var toward = _seen[o].Head - receiver.Head;
                float distance = toward.Length;
                float key = distance;
                if (distance > AlwaysNear && float3.Dot(receiver.Forward, toward / distance) <= InViewCos)
                    key *= 2f;
                _keys[m] = key;
                _order[m] = o;
                m++;
            }
            System.Array.Sort(_keys, _order, 0, m);
            int row = r * n;
            _rank[row + r] = 0;
            for (int k = 0; k < m; k++)
                _rank[row + _order[k]] = k;
        }
        _ranked = n;
    }

    // by distance and view first, then by rank in the crowd
    private float SpacingFor(in View ownerView, int ownerSeat, Receiver receiver, Kind kind)
    {
        var head = _seen[receiver.Seat];
        float spacing = Spacing(ownerView, head, kind);
        // footage from an operated camera keeps the plain distance rule, its frame isnt the operators crowd
        if (receiver.Camera)
        {
            if (spacing > 0f && _cameras.TryGetValue(receiver.User, out var camera))
                spacing = System.Math.Min(spacing, Spacing(ownerView, camera, kind));
            return spacing;
        }
        if (_ranked > 0 && ownerSeat >= 0)
            spacing = System.Math.Max(spacing, CrowdSpacing(_rank[receiver.Seat * _ranked + ownerSeat], kind));
        return spacing;
    }

    // cap nearest audible talkers with hysteresis for active speech
    // broadcasts bypass the cap. a whisper goes to nobody past the whisper range and to nobody whose spot isnt known,
    // a mute to nobody at all, so a modified game outside has nothing to turn up - xlinka
    private const int HeardVoices = 12;
    private const double TalkingSeconds = 0.5;
    private const double SpurtSeconds = 0.3;
    private readonly Dictionary<User, double> _voiceAt = new();
    private readonly List<(int Seat, float Scale)> _talkers = new();
    private float[] _reach = System.Array.Empty<float>();
    private float[] _talkScratch = System.Array.Empty<float>();
    private bool _reachActive;

    public long VoicesHeld { get; private set; }

    private static double Clock => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    private static float VoiceScale(User user) => user.voiceMode.Value switch
    {
        Audio.VoiceMode.Broadcast => 0f,
        Audio.VoiceMode.Shout => 1f / 3f,
        _ => 1f,
    };

    // once a sync tick, each receiver's hearing reach is the distance of its nearest dozen talking
    private void ReachVoices()
    {
        double now = Clock;
        _talkers.Clear();
        foreach (var (user, at) in _voiceAt)
        {
            if (now - at < TalkingSeconds && _seat.TryGetValue(user, out int seat))
                _talkers.Add((seat, VoiceScale(user)));
        }
        _reachActive = _talkers.Count > HeardVoices;
        if (!_reachActive)
            return;
        int n = _seen.Count;
        if (_reach.Length < n)
            _reach = new float[n];
        if (_talkScratch.Length < _talkers.Count)
            _talkScratch = new float[_talkers.Count];
        for (int r = 0; r < n; r++)
        {
            int m = 0;
            foreach (var (seat, scale) in _talkers)
            {
                if (seat == r)
                    continue;
                _talkScratch[m++] = (_seen[seat].Voice - _seen[r].Voice).Length * scale;
            }
            if (m <= HeardVoices)
            {
                _reach[r] = float.PositiveInfinity;
                continue;
            }
            System.Array.Sort(_talkScratch, 0, m);
            _reach[r] = _talkScratch[HeardVoices - 1];
        }
    }

    private void PickListeners(StreamMessage message, User owner, in View ownerView)
    {
        double now = Clock;
        _voiceAt[owner] = now;
        var mode = owner.voiceMode.Value;
        float scale = VoiceScale(owner);
        bool closed = Closed(mode);
        var targets = message.Targets;
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            if (_receivers.TryGetValue(targets[i], out var receiver)
                ? Hears(message.UserID, receiver, ownerView, mode, scale, now)
                : !closed)
                continue;
            targets.RemoveAt(i);
            VoicesHeld++;
            if (closed)
                WhispersHeld++;
        }
        // host voice decode follows the same rule, what it wouldn't send itself it doesn't decode
        if (_here.User != null && !ReferenceEquals(_here.User, owner) && VoiceOf(owner) is { } voice)
            voice.Heard = Hears(message.UserID, _here, ownerView, mode, scale, now);
    }

    // whisper and mute never go anywhere they arent known to be heard
    private static bool Closed(Audio.VoiceMode mode) => mode is Audio.VoiceMode.Whisper or Audio.VoiceMode.Mute;

    // voice the whisper or mute rule kept off a receiver's link
    public long WhispersHeld { get; private set; }

    // owner with no known spot, a whisper or mute from them goes nowhere
    private void HoldClosed(StreamMessage message, User owner)
    {
        if (!Closed(owner.voiceMode.Value))
            return;
        int held = message.Targets.Count;
        message.Targets.Clear();
        VoicesHeld += held;
        WhispersHeld += held;
        if (_here.User != null && !ReferenceEquals(_here.User, owner) && VoiceOf(owner) is { } voice)
            voice.Heard = false;
    }

    private bool Hears(ulong ownerId, Receiver receiver, in View ownerView, Audio.VoiceMode mode, float scale, double now)
    {
        if (mode == Audio.VoiceMode.Mute)
            return false;
        if (mode == Audio.VoiceMode.Whisper)
            return receiver.Seat >= 0 && Audio.WhisperReach.Inside(ownerView.Voice, _seen[receiver.Seat].Voice) && Stamp(ownerId, receiver, now);
        if (mode == Audio.VoiceMode.Broadcast || receiver.Seat < 0)
            return true;
        float distance = (ownerView.Voice - _seen[receiver.Seat].Voice).Length;
        bool heard;
        if (!_reachActive)
            heard = true;
        else
        {
            float reach = _reach[receiver.Seat];
            float near = distance * scale;
            bool playing = receiver.Heard.TryGetValue(ownerId, out double last) && now - last < SpurtSeconds;
            heard = near <= reach || (playing && near <= reach * 1.5f);
        }
        // stamp it even when every voice is heard, so a voice already playing keeps going once the room passes the cap
        return heard && Stamp(ownerId, receiver, now);
    }

    private static bool Stamp(ulong ownerId, Receiver receiver, double now)
    {
        receiver.Heard[ownerId] = now;
        return true;
    }

    private readonly Dictionary<User, OpusStream> _voices = new();

    private OpusStream? VoiceOf(User owner)
    {
        if (_voices.TryGetValue(owner, out var voice) && !voice.IsDestroyed)
            return voice;
        // an early relay never walks a users streams off the model lock
        if (HoldViews)
            return null;
        voice = owner.GetStream<OpusStream>(s => s.Name == Components.UserRoot.VoiceStreamName);
        if (voice != null)
            _voices[owner] = voice;
        return voice;
    }

    public long Skipped { get; private set; }
    public long Passed { get; private set; }

    public long SentBytes { get; private set; }
    public long SkippedBytes { get; private set; }
    private const int HeaderBytes = 24;

    public StreamInterest(World world) => _world = world;

    // seconds between tracking samples for a receiver, 0 = every one. fingers, eyes, mouth shrink to pixels first so
    // ease off past 5 m and barely update behind the viewer
    private static float Spacing(in View owner, in View receiver, Kind kind)
    {
        var toward = owner.Head - receiver.Head;
        float distance = toward.Length;
        if (distance < AlwaysNear)
            return 0f;
        bool inView = float3.Dot(receiver.Forward, toward / distance) > InViewCos;
        if (kind == Kind.Face)
        {
            if (inView)
                return distance < 5f ? 0f : distance < 10f ? 1f / 20f : distance < 25f ? 1f / 8f : 1f / 3f;
            return 1f / 3f;
        }
        if (inView)
            return distance < 10f ? 0f : distance < 25f ? 1f / 30f : distance < 50f ? 1f / 15f : 1f / 8f;
        return distance < 10f ? 1f / 20f : 1f / 8f;
    }

    // spacing for a receiver from its head, or its camera when that needs more
    private float Need(in View owner, User receiver, in View head, Kind kind)
    {
        float spacing = Spacing(owner, head, kind);
        if (spacing > 0f && _cameras.TryGetValue(receiver, out var camera))
            spacing = System.Math.Min(spacing, Spacing(owner, camera, kind));
        return spacing;
    }

    // early relays use locked view snapshots. voice stays ordered with mode changes, including whisper - xlinka
    internal bool HoldViews;

    internal bool CanRelayAhead(User owner, ushort group) =>
        _groups.TryGetValue(((ulong)owner.ReferenceID, group), out var known)
        && known.Version == owner.StreamConfigurationVersion
        && known.Kind is Kind.Body or Kind.Face;

    // VOICE THROUGH A HOST THATS BUSY
    // voice waited for the hosts world frame like a delta, so a host loading an avatar held everyones voice and let it go
    // in lumps. normal, shout and broadcast go on early from the last locked views, the sync manager keeps each users
    // packets in order. whisper and mute keep the locked path so the range is judged on fresh views, and a switch to
    // whisper is safe anyway, the speaker holds its voice till the host confirmed the mode -xlinka
    internal bool CanRelayAudioAhead(User owner, ushort group) =>
        _groups.TryGetValue(((ulong)owner.ReferenceID, group), out var known)
        && known.Version == owner.StreamConfigurationVersion
        && (known.Kind == Kind.Audio || (known.Kind == Kind.Voice && !Closed(owner.voiceMode.Value)));

    // once a sync tick from the tracked heads, sync thread holds the data model lock here
    private void RefreshViews()
    {
        ulong tick = _world.SyncTick;
        if (tick == _viewsTick || HoldViews)
            return;
        _viewsTick = tick;
        _views.Clear();
        _seat.Clear();
        _seen.Clear();
        _users.Clear();
        _world.GetAllUsers(_users);
        foreach (var user in _users)
        {
            var root = user?.Root;
            var head = root?.HeadSlot;
            if (user == null || head == null || head.IsDestroyed)
                continue;
            var view = new View { Head = head.GlobalPosition, Forward = head.GlobalRotation * float3.Backward };
            var presence = root!.VoicePresence;
            view.Voice = presence.AtCamera ? presence.CameraPoint : view.Head;
            _views[user] = view;
            _seat[user] = _seen.Count;
            _seen.Add(view);
        }
        _users.Clear();
        _cameras.Clear();
        foreach (var camera in Components.PhotoCamera.InWorld(_world))
        {
            if (camera.IsDestroyed || !camera.Enabled.Value || camera.Slot is not { IsActive: true } body || camera.Operator.Target is not { } op)
                continue;
            _cameras[op] = new View { Head = body.GlobalPosition, Forward = body.GlobalRotation * float3.Backward };
        }
        // a free camera out is where that person looks from, the people in front of it keep their rate
        foreach (var user in _views.Keys)
        {
            if (user.Root?.VoicePresence is { CameraOut: true } flying && !_cameras.ContainsKey(user))
                _cameras[user] = new View { Head = flying.CameraPoint, Forward = flying.CameraTurn * float3.Backward };
        }
        // only the host ranks what it relays, a guest just needs how often to send its own
        _ranked = 0;
        _reachActive = false;
        if (_world.IsAuthority)
        {
            RankViews();
            ReachVoices();
        }
    }

    // only all-absolute groups thin, any sample can be skipped since the next doesn't depend on it.
    // a group with any array or flag is face/fingers, the rest is body
    private Kind Classify(User owner, ushort group)
    {
        var key = ((ulong)owner.ReferenceID, group);
        uint version = owner.StreamConfigurationVersion;
        if (_groups.TryGetValue(key, out var known) && known.Version == version)
            return known.Kind;
        if (HoldViews)
            return Kind.Kept;
        var kind = Kind.Kept;
        var streams = owner.StreamGroupManager?.GetGroup(group)?.Streams;
        if (streams != null && streams.Count == 1 && streams[0] is OpusStream { Name: Components.UserRoot.VoiceStreamName })
        {
            kind = Kind.Voice;
        }
        else if (streams != null && streams.Count > 0 && AllAudio(streams))
        {
            kind = Kind.Audio;
        }
        else if (streams != null && streams.Count > 0)
        {
            kind = Kind.Body;
            foreach (var stream in streams)
            {
                if (stream is BoolValueStream or FloatQArrayValueStream or Float3ArrayValueStream or FloatArrayValueStream)
                    kind = Kind.Face;
                bool absolute = stream switch
                {
                    Float3ValueStream f => f.Encoding != ValueEncoding.Delta,
                    FloatQValueStream q => q.Encoding != ValueEncoding.Delta,
                    BoolValueStream => true,
                    // arrays always go out whole, quantized or not
                    FloatQArrayValueStream or Float3ArrayValueStream or FloatArrayValueStream => true,
                    _ => false,
                };
                if (!absolute || !stream.IsImplicit)
                {
                    kind = Kind.Kept;
                    break;
                }
            }
        }
        _groups[key] = (version, kind);
        return kind;
    }

    private static bool AllAudio(IReadOnlyList<IStream> streams)
    {
        foreach (var stream in streams)
        {
            if (stream is not EncodedAudioStream)
                return false;
        }
        return true;
    }

    // receiver on a behind link gets bodies at most 15/s, face and fingers at most 5/s, whatever its view
    // on a thin link those samples queue in front of world changes and arrive late anyway, fewer still play back
    // smooth. voice never thins -xlinka
    private const float BehindBodySpacing = 1f / 15f;
    private const float BehindFaceSpacing = 1f / 5f;

    // AUTHORITY. drops every receiver the sample isnt due for yet from its targets
    // owner is the sending guest for a relayed sample, the hosts user for its own. behind = is the receivers link behind
    public void ThinTargets(StreamMessage message, User owner, SessionConnectionManager connections, System.Func<IConnection, bool>? behind = null)
    {
        long weight = message.GetData().Length + HeaderBytes;
        int before = message.Targets.Count;
        Thin(message, owner, connections, behind);
        SentBytes += weight * message.Targets.Count;
        SkippedBytes += weight * (before - message.Targets.Count);
    }

    // AUTHORITY. is the hosts own copy of a guests sample due, same rule as relay receivers
    // applying all sixty bodies at full rate under the data model lock properly stalls the hosts world update -xlinka
    public bool DueHere(StreamMessage message, User owner)
    {
        if (_here.User == null || owner == null || ReferenceEquals(_here.User, owner) || _here.Tick != _viewsTick || _here.Seat < 0)
            return true;
        var kind = Classify(owner, message.StreamGroup);
        if (kind == Kind.Kept || kind == Kind.Voice || kind == Kind.Audio || !_seat.TryGetValue(owner, out int ownerSeat))
            return true;
        float spacing = SpacingFor(_seen[ownerSeat], ownerSeat, _here, kind);
        return Due(_here, message, spacing, counted: false);
    }

    public long HereSkipped { get; private set; }

    private bool Due(Receiver receiver, StreamMessage message, float spacing, bool counted)
    {
        var key = (message.UserID, message.StreamGroup);
        double time = message.StreamTime;
        // older than the last sent is stale for a thinned receiver, otherwise a clock running backwards gets every sample
        // through the thinning
        if (spacing > 0f && receiver.Sent.TryGetValue(key, out double last) && (time < last || time - last < spacing * Slack))
        {
            if (counted)
                Skipped++;
            else
                HereSkipped++;
            return false;
        }
        receiver.Sent[key] = time;
        if (counted)
            Passed++;
        return true;
    }

    private void Thin(StreamMessage message, User owner, SessionConnectionManager connections, System.Func<IConnection, bool>? behind)
    {
        if (owner == null)
            return;
        var kind = Classify(owner, message.StreamGroup);
        if (kind == Kind.Kept || kind == Kind.Audio)
            return;
        RefreshViews();
        RefreshReceivers(connections);
        Prune();
        int ownerSeat = _seat.TryGetValue(owner, out int seat) ? seat : -1;
        if (kind == Kind.Voice)
        {
            if (ownerSeat >= 0)
                PickListeners(message, owner, _seen[ownerSeat]);
            else
                HoldClosed(message, owner);
            return;
        }
        if (ownerSeat < 0 && behind == null)
            return;
        var targets = message.Targets;
        for (int i = targets.Count - 1; i >= 0; i--)
        {
            var target = targets[i];
            if (!_receivers.TryGetValue(target, out var receiver))
                continue;
            float spacing = 0f;
            bool judged = false;
            if (ownerSeat >= 0 && receiver.Seat >= 0)
            {
                spacing = SpacingFor(_seen[ownerSeat], ownerSeat, receiver, kind);
                judged = true;
            }
            if (behind != null && behind(target))
            {
                spacing = System.Math.Max(spacing, kind == Kind.Face ? BehindFaceSpacing : BehindBodySpacing);
                judged = true;
            }
            if (!judged)
                continue;
            if (!Due(receiver, message, spacing, counted: true))
                targets.RemoveAt(i);
        }
    }

    // A GUEST'S OWN, does this group go to the host this tick at the neediest receivers rate
    public bool OwnDue(User self, ushort group, double time)
    {
        if (self == null)
            return true;
        var kind = Classify(self, group);
        if (kind == Kind.Kept || kind == Kind.Voice || kind == Kind.Audio)
            return true;
        RefreshViews();
        if (!_views.TryGetValue(self, out var own))
            return true;
        float need = float.MaxValue;
        foreach (var (user, view) in _views)
        {
            if (ReferenceEquals(user, self))
                continue;
            float spacing = Need(own, user, view, kind);
            if (spacing < need)
                need = spacing;
            if (need <= 0f)
                break;
        }
        if (need > 0f && need < float.MaxValue && _ownSent.TryGetValue(group, out double last) && time >= last && time - last < need * Slack)
        {
            Skipped++;
            return false;
        }
        _ownSent[group] = time;
        Passed++;
        return true;
    }

    private void Prune()
    {
        ulong tick = _world.SyncTick;
        if (tick - _prunedTick < 600)
            return;
        _prunedTick = tick;
        double now = Clock;
        _present.Clear();
        foreach (var user in _seat.Keys)
            _present.Add((ulong)user.ReferenceID);
        PruneSent(_here);
        foreach (var receiver in _receivers.Values)
            PruneSent(receiver);
        _staleTalkers.Clear();
        foreach (var (user, at) in _voiceAt)
        {
            if (now - at > 10.0 || user.IsDisposed)
                _staleTalkers.Add(user);
        }
        foreach (var user in _staleTalkers)
            _voiceAt.Remove(user);
        _staleTalkers.Clear();
        foreach (var (user, voice) in _voices)
        {
            if (user.IsDisposed || voice.IsDestroyed)
                _staleTalkers.Add(user);
        }
        foreach (var user in _staleTalkers)
            _voices.Remove(user);
        _staleTalkers.Clear();
    }

    private void PruneSent(Receiver receiver)
    {
        _staleSent.Clear();
        foreach (var key in receiver.Sent.Keys)
        {
            if (!_present.Contains(key.Owner))
                _staleSent.Add(key);
        }
        foreach (var key in _staleSent)
            receiver.Sent.Remove(key);
        _staleSent.Clear();
        _staleOwners.Clear();
        foreach (var owner in receiver.Heard.Keys)
        {
            if (!_present.Contains(owner))
                _staleOwners.Add(owner);
        }
        foreach (var owner in _staleOwners)
            receiver.Heard.Remove(owner);
        _staleOwners.Clear();
    }

    private readonly HashSet<ulong> _present = new();
    private readonly List<(ulong, ushort)> _staleSent = new();
    private readonly List<ulong> _staleOwners = new();
    private readonly List<User> _staleTalkers = new();
}
