// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Components;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Audio;

public sealed class WorldAudioManager : IDisposable
{
    // m/s past which a position delta is a teleport. doppler on a teleport is a siren in the ear
    private const float MaxVelocity = 50f;

    // VELOCITY FOR DOPPLER
    // a hitch must not reach pitch. a frames movement over a frames length is a shit noisy reading of the speed
    // transforms land in lumps and poses get read at uneven points in a frame, so it only nudges a settled velocity -xlinka
    private const float VelocitySettleSeconds = 0.25f;
    // m/s per second. what one bad reading can do to the velocity, whatever it reads
    private const float MaxVelocityChange = 25f;
    // seconds: retain the previous velocity when a frame is too long to estimate current motion - xlinka
    private const float LongestVelocityFrame = 0.15f;
    private const float StillSpeed = 0.02f;

    private readonly World _world;
    private readonly List<AudioListener> _listeners = new();
    private readonly List<AudioOutput> _outputs = new();
    private readonly List<AudioOutput> _outputsToAddOrRemove = new();
    private readonly List<AudioOutput> _outputsToUpdate = new();
    private readonly List<AudioListenerVoice> _excludedScratch = new();
    private readonly List<VoicePermission> _voicePermissions = new();
    private readonly List<User> _userScratch = new();
    private readonly List<ReverbZone> _zones = new();
    private readonly List<ZoneWeight> _zoneWeights = new();
    private readonly List<IAudioDspFilter> _chain = new();
    private readonly List<IAudioDspFilter> _dropped = new();
    private readonly HashSet<IAudioDspFilter> _claimed = new(ReferenceEqualityComparer.Instance);
    private readonly List<AudioEffect> _claimedEffects = new();
    private readonly List<IAudioDspFilter> _pairChain = new();

    // blends nested deeper than this are refused, not walked
    private const int MaxEffectNesting = 8;

    // local mic setting as of the last frame. only a CHANGE pushes into User.IsMuted
    // IsMuted also carries the host's mute, pushing every frame would lift a host mute the moment it lands -xlinka
    private bool _lastMicrophoneSetting;
    private bool _hasMicrophoneSetting;

    // the dash range pick this world last took, null till its first focus
    private VoiceMode? _pickSeen;

    private AudioSpace? _space;
    private bool _disposed;

    // a listener added or removed invalidates every output's exclusion list, those hold listener voices, not components
    private bool _listenersChanged;

    public WorldAudioManager(World world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
    }

    public AudioSpace? Space => _space;

    public float3 LastPrimaryEarPosition { get; private set; }

    public floatQ LastPrimaryEarRotation { get; private set; } = floatQ.Identity;

    // real ear this frame vs last seen. a world with no listener would measure distances from the origin
    public bool HasPrimaryEar { get; private set; }

    // REGISTRATION

    internal void RegisterListener(AudioListener listener)
    {
        if (_disposed || listener == null || listener.InManager)
            return;
        listener.InManager = true;
        _listeners.Add(listener);
        _listenersChanged = true;
    }

    internal void UnregisterListener(AudioListener listener)
    {
        if (listener == null || !listener.InManager)
            return;
        listener.InManager = false;
        _listeners.Remove(listener);
        DropListenerVoice(listener);
        _listenersChanged = true;
    }

    internal void RegisterOutput(AudioOutput output)
    {
        if (_disposed || output == null || output.InManager)
            return;
        output.InManager = true;
        _outputs.Add(output);
        QueueAddOrRemove(output);
        QueueUpdate(output);
    }

    internal void UnregisterOutput(AudioOutput output)
    {
        if (output == null || !output.InManager)
            return;
        output.InManager = false;
        _outputs.Remove(output);
        DropOutputVoice(output);
    }

    internal void RegisterZone(ReverbZone zone)
    {
        if (_disposed || zone == null || zone.InManager)
            return;
        zone.InManager = true;
        _zones.Add(zone);
    }

    // zone reverbs aren't dropped here, each listener keeps its copy until the tail is out
    internal void UnregisterZone(ReverbZone zone)
    {
        if (zone == null || !zone.InManager)
            return;
        zone.InManager = false;
        _zones.Remove(zone);
    }

    internal void RegisterVoicePermission(VoicePermission permission)
    {
        if (_disposed || permission == null || _voicePermissions.Contains(permission))
            return;
        _voicePermissions.Add(permission);
    }

    internal void UnregisterVoicePermission(VoicePermission permission)
    {
        if (permission == null)
            return;
        _voicePermissions.Remove(permission);
    }

    // recomputed with the caps so readers never walk the permissions
    public bool VoicePermissionsAllowChangingOtherUsers { get; private set; } = true;

    public void CollectLocalUserListeners(List<AudioListener> target)
    {
        if (target == null)
            return;
        for (int i = 0; i < _listeners.Count; i++)
        {
            var listener = _listeners[i];
            if (listener != null && !listener.IsDestroyed && listener.IsLocalUserOutput)
                target.Add(listener);
        }
    }

    internal void MarkOutputChanged(AudioOutput output)
    {
        if (_disposed || output == null || !output.InManager)
            return;
        QueueUpdate(output);
        if (output.ShouldBeEnabled != output.IsRegistered)
            QueueAddOrRemove(output);
    }

    private void QueueUpdate(AudioOutput output)
    {
        if (output.QueuedForUpdate)
            return;
        output.QueuedForUpdate = true;
        _outputsToUpdate.Add(output);
    }

    private void QueueAddOrRemove(AudioOutput output)
    {
        if (output.QueuedForAddRemove)
            return;
        output.QueuedForAddRemove = true;
        _outputsToAddOrRemove.Add(output);
    }


    public void Update()
    {
        if (_disposed)
            return;

        var space = EnsureSpace();
        if (space == null)
            return;

        EnsureActive(space);

        float step = _world.Time.WallDelta;
        UpdateListeners(space, step);
        // after listeners, zone weight is measured from this frame's ear positions
        UpdateEffectChains(space);
        // after listeners, user distances use the ear positions just written
        // before outputs, each avatars manager reads mode and distance while driving its emitter
        UpdateUsers();
        ProcessOutputQueues(space);
        RefreshExclusions();
        // ear chains first, then output chains
        UpdateOutputs(step);
        ReleaseDroppedFilters();
    }

    // PER-USER VOICE STATE
    private void UpdateUsers()
    {
        PruneVoicePermissions();

        _world.GetAllUsers(_userScratch);
        if (_userScratch.Count == 0)
            return;

        var localUser = _world.LocalUser;
        bool authority = _world.IsAuthority;
        var ear = LastPrimaryEarPosition;
        bool hasEar = HasPrimaryEar;

        for (int i = 0; i < _userScratch.Count; i++)
        {
            var user = _userScratch[i];
            if (user == null || user.IsDisposed)
                continue;

            var cap = MaxAllowedFor(user);
            user.SetMaxAllowedVoiceMode(cap);

            bool isLocal = ReferenceEquals(user, localUser);
            if (isLocal)
            {
                ApplyLocalMicrophoneSetting(user);
                ApplyPickedVoiceMode(user);
            }

            // only the speaker or host writes this mode, host caps go through system scope so the social freeze cant reject
            // policy - xlinka
            if ((authority || isLocal) && user.VoiceMode > cap)
            {
                using (authority && !isLocal ? _world.DataModelPermissions?.EnterSystemBypass() : null)
                    user.VoiceMode = cap;
            }

            user.SetDistanceToLocalUserHead(DistanceTo(user, localUser, ear, hasEar));
        }

        _userScratch.Clear();
    }

    private static float DistanceTo(User user, User? localUser, in float3 ear, bool hasEar)
    {
        if (localUser == null || !hasEar)
            return float.PositiveInfinity;
        if (ReferenceEquals(user, localUser))
            return 0f;

        var head = user.Root?.HeadSlot;
        if (head == null || head.IsDestroyed)
            return float.PositiveInfinity;

        float distance = (head.GlobalPosition - ear).Length;
        return float.IsNaN(distance) ? float.PositiveInfinity : distance;
    }

    // local half of the mute. changes write through, a setting left ON keeps writing so nothing can unmute this mic
    // host mute arriving while the setting is off stays as the host set it
    private void ApplyLocalMicrophoneSetting(User user)
    {
        bool setting = EngineSettings.MicrophoneMuted;

        if (!_hasMicrophoneSetting || setting != _lastMicrophoneSetting)
        {
            _hasMicrophoneSetting = true;
            _lastMicrophoneSetting = setting;
            if (user.IsMuted.Value != setting)
                user.IsMuted.Value = setting;
            return;
        }

        if (setting && !user.IsMuted.Value)
            user.IsMuted.Value = true;
    }

    // the dash lives in userspace so its range buttons only set the userspace user, the one in the session would talk at
    // full range forever. the focused world copies a new pick, or one it missed in the background, and only on a change
    // so a stage mic or script that moved the mode here keeps it -xlinka
    private void ApplyPickedVoiceMode(User user)
    {
        if (_world.IsUserspace || _world.Focus != World.WorldFocus.Focused)
            return;
        var dash = Engine.Current?.WorldManager?.UserspaceWorld?.LocalUser;
        if (dash == null || dash.IsDisposed)
            return;
        var picked = dash.VoiceMode;
        if (_pickSeen == picked)
            return;
        _pickSeen = picked;
        if (user.VoiceMode != picked)
            user.VoiceMode = picked;
    }

    private VoiceMode MaxAllowedFor(User user)
    {
        var cap = VoicePermission.RoleCeiling(_world, user);
        for (int i = 0; i < _voicePermissions.Count; i++)
        {
            var permission = _voicePermissions[i];
            if (permission == null || !permission.AppliesTo(user))
                continue;
            var allowed = permission.LoudestVoiceMode.Value;
            if (allowed < cap)
                cap = allowed;
        }
        return cap;
    }

    private void PruneVoicePermissions()
    {
        bool allowChange = true;
        for (int i = _voicePermissions.Count - 1; i >= 0; i--)
        {
            var permission = _voicePermissions[i];
            if (permission == null || permission.IsDestroyed)
            {
                _voicePermissions.RemoveAt(i);
                continue;
            }
            if (permission.Enabled.Value && !permission.MayChangeOthers.Value)
                allowChange = false;
        }
        VoicePermissionsAllowChangingOtherUsers = allowChange;
    }

    private AudioSpace? EnsureSpace()
    {
        if (_space != null)
            return _space;

        var system = Engine.Current?.AudioSystem;
        if (system == null)
            return null;

        _space = system.Simulator.AddSpace(startActive: false);
        return _space;
    }

    // PrivateOverlay counts as audible, userspace with the dashboard and its audio runs in a world with that focus
    private void EnsureActive(AudioSpace space)
    {
        var focus = _world.Focus;
        bool active = focus == World.WorldFocus.Focused
            || focus == World.WorldFocus.Overlay
            || focus == World.WorldFocus.PrivateOverlay;

        if (active == space.IsActive)
            return;

        if (active)
            space.Simulator.ActivateSpace(space);
        else
            space.Simulator.DeactivateSpace(space);
    }

    private void UpdateListeners(AudioSpace space, float seconds)
    {
        var audio = Engine.Current?.AudioSystem;
        var device = audio?.Simulator.PrimaryOutput;
        var stream = audio?.Simulator.StreamOutput;
        bool sawEar = false;

        for (int i = _listeners.Count - 1; i >= 0; i--)
        {
            var listener = _listeners[i];
            if (listener == null || listener.IsDestroyed)
            {
                _listeners.RemoveAt(i);
                if (listener != null)
                {
                    listener.InManager = false;
                    DropListenerVoice(listener);
                }
                _listenersChanged = true;
                continue;
            }

            bool shouldBeActive = listener.ShouldBeActive;
            if (shouldBeActive && listener.Voice == null)
            {
                listener.Voice = space.AddListener();
                listener.HasLastPosition = false;
                listener.BoundToDevice = false;
                _listenersChanged = true;
            }
            else if (!shouldBeActive && listener.Voice != null)
            {
                DropListenerVoice(listener);
                _listenersChanged = true;
            }

            var voice = listener.Voice;
            if (voice == null)
                continue;

            var slot = listener.Slot;
            float3 position = slot != null ? slot.GlobalPosition : float3.Zero;
            floatQ rotation = slot != null ? slot.GlobalRotation : floatQ.Identity;
            bool camera = TryCameraEar(listener, ref position, ref rotation);
            // head to lens is a jump, not a speed
            if (camera != listener.HearsFromCamera)
            {
                listener.HearsFromCamera = camera;
                listener.HasLastPosition = false;
            }
            listener.LastRotation = rotation;

            voice.Update(new AudioListenerParams
            {
                Position = position,
                Rotation = rotation,
                Velocity = TrackVelocity(ref listener.Velocity, ref listener.StillFor, listener.LastPosition, position, seconds, listener.HasLastPosition),
            });
            listener.LastPosition = position;
            listener.HasLastPosition = true;

            // only the local user's ear goes to the device, every other listener mixes unbound
            bool streaming = listener.Streaming.Value;
            bool bind = listener.IsLocalUserOutput && !streaming;
            if (bind != listener.BoundToDevice)
            {
                voice.BindToDevice(bind ? device : null);
                listener.BoundToDevice = bind;
            }

            if (streaming)
                audio?.StreamingEars.Add(listener);
            else
                audio?.StreamingEars.Remove(listener);
            bool toStream = streaming || (bind && audio != null && audio.StreamingEars.Count == 0);
            if (toStream != listener.BoundToStream)
            {
                voice.BindToStream(toStream ? stream : null);
                listener.BoundToStream = toStream;
            }

            if (bind)
            {
                LastPrimaryEarPosition = position;
                LastPrimaryEarRotation = rotation;
                sawEar = true;
            }
        }

        HasPrimaryEar = sawEar;
    }

    // third person and the free camera hear from the lens, not the avatar's head. looking at your own face the
    // people on the right of the picture sounded from the left (issue 405). the head's own ear moves, so its effects,
    // the own voice it leaves out and a held thing's ear taking over all stay as they were. a focused panel and a
    // headset keep the head -xlinka
    private bool TryCameraEar(AudioListener listener, ref float3 position, ref floatQ rotation)
    {
        var engine = Engine.Current;
        var input = engine?.InputInterface;
        if (input == null || input.IsVRActive || !input.DesktopCameraPoseValid || input.DesktopViewOnPanel)
            return false;
        if (!ReferenceEquals(_world, engine!.WorldManager?.FocusedWorld))
            return false;
        var root = _world.LocalUser?.Root;
        if (root == null || root.IsDestroyed || !ReferenceEquals(listener, root.PrimaryListener))
            return false;
        if (root.Slot?.GetComponent<UserInputState>() is not { IsDestroyed: false, ExternalCameraActive: true })
            return false;
        var lens = input.DesktopCameraRotation;
        if (!float.IsFinite(lens.x) || !float.IsFinite(lens.y) || !float.IsFinite(lens.z) || !float.IsFinite(lens.w))
            return false;
        position = input.DesktopCameraPosition;
        rotation = lens;
        return true;
    }

    // claim each room state filter once a frame, this machines ear first, then other ears, then outputs
    // already claimed effects get skipped and a self referencing blend or one with a claimed nested effect runs dry
    // unused filters only reset after every chain is built - xlinka
    private void UpdateEffectChains(AudioSpace space)
    {
        PruneZones();
        _claimed.Clear();
        int sampleRate = space.Simulator.SampleRate;
        for (int pass = 0; pass < 2; pass++)
        {
            bool bound = pass == 0;
            for (int i = 0; i < _listeners.Count; i++)
            {
                var listener = _listeners[i];
                var voice = listener.Voice;
                if (voice == null || listener.BoundToDevice != bound)
                    continue;
                BuildChain(listener, voice, sampleRate);
            }
        }
    }

    private void ReleaseDroppedFilters()
    {
        for (int i = 0; i < _dropped.Count; i++)
        {
            if (!_claimed.Contains(_dropped[i]))
                _dropped[i].Reset();
        }
        _dropped.Clear();
    }

    private void BuildChain(AudioListener listener, AudioListenerVoice voice, int sampleRate)
    {
        _chain.Clear();
        _claimedEffects.Clear();
        var effects = listener.Effects;
        for (int i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (effect != null && Claim(effect, 0))
            {
                _chain.Add(effect.Filter);
                _claimedEffects.Add(effect);
            }
        }

        UpdateZoneVoices(listener, sampleRate);
        var zones = listener.ZoneVoices;
        for (int i = 0; i < zones.Count; i++)
            _chain.Add(zones[i].Blend);

        if (Swap(listener.PushedEffects, _chain))
            voice.SetEffects(_chain);

        int pairs = voice.EffectPairCount;
        if (pairs > 1 || listener.PushedPairs != null)
        {
            var pushed = listener.PushedPairs ??= new List<IAudioDspFilter>?[WideSample.MaxChannels];
            for (int p = 1; p < pushed.Length; p++)
            {
                BuildPairChain(p, p < pairs, zones, sampleRate);
                var list = pushed[p] ??= new List<IAudioDspFilter>();
                if (Swap(list, _pairChain))
                    voice.SetPairEffects(p, _pairChain);
            }
            if (pairs <= 1)
                listener.PushedPairs = null;
        }
    }

    private void BuildOutputChain(AudioOutput output, AudioOutputVoice voice)
    {
        _chain.Clear();
        _claimedEffects.Clear();
        var effects = output.Effects;
        for (int i = 0; i < effects.Count; i++)
        {
            var effect = effects[i];
            if (effect != null && Claim(effect, 0))
            {
                _chain.Add(effect.Filter);
                _claimedEffects.Add(effect);
            }
        }

        if (Swap(output.PushedEffects, _chain))
            voice.SetEffects(_chain);

        int pairs = _claimedEffects.Count > 0 ? output.EffectPairs : 1;
        if (pairs > 1 || output.PushedPairs != null)
        {
            var pushed = output.PushedPairs ??= new List<IAudioDspFilter>?[WideSample.MaxChannels];
            for (int p = 1; p < pushed.Length; p++)
            {
                BuildPairChain(p, p < pairs, null, 0);
                var list = pushed[p] ??= new List<IAudioDspFilter>();
                if (Swap(list, _pairChain))
                    voice.SetPairEffects(p, _pairChain);
            }
            if (pairs <= 1)
                output.PushedPairs = null;
        }
    }

    // PAIRS
    // past stereo the chain runs once per speaker or channel pair, each pair on its own filters. pair 0 is the chain
    // itself
    // later pairs run copies of what this ear or output claimed for pair 0, so claims still decide who runs an effect
    // a blend's copy binds its nested effect's copy -xlinka
    private void BuildPairChain(int pair, bool used, List<ZoneVoice>? zones, int sampleRate)
    {
        _pairChain.Clear();
        if (!used)
            return;
        for (int i = 0; i < _claimedEffects.Count; i++)
        {
            var effect = _claimedEffects[i];
            BindPair(effect, pair, 0);
            var filter = effect.PairFilter(pair);
            _claimed.Add(filter);
            _pairChain.Add(filter);
        }
        if (zones == null)
            return;
        for (int i = 0; i < zones.Count; i++)
        {
            var blend = zones[i].PairBlend(pair, sampleRate);
            _claimed.Add(blend);
            _pairChain.Add(blend);
        }
    }

    private void BindPair(AudioEffect effect, int pair, int depth)
    {
        if (effect is not AudioEffectBlend blend)
            return;
        var nested = blend.HasNested ? blend.Effect.Target : null;
        if (nested != null && depth < MaxEffectNesting)
        {
            BindPair(nested, pair, depth + 1);
            var filter = nested.PairFilter(pair);
            _claimed.Add(filter);
            blend.BindNested(pair, filter);
        }
        else
        {
            blend.BindNested(pair, null);
        }
    }

    private bool Swap(List<IAudioDspFilter> pushed, List<IAudioDspFilter> chain)
    {
        bool same = pushed.Count == chain.Count;
        for (int i = 0; same && i < pushed.Count; i++)
            same = ReferenceEquals(pushed[i], chain[i]);
        if (same)
            return false;
        for (int i = 0; i < pushed.Count; i++)
        {
            if (!chain.Contains(pushed[i]))
                _dropped.Add(pushed[i]);
        }
        pushed.Clear();
        pushed.AddRange(chain);
        return true;
    }

    private bool Claim(AudioEffect effect, int depth)
    {
        if (!effect.IsEffectActive)
            return false;
        var filter = effect.Filter;
        if (!_claimed.Add(filter))
            return false;
        if (effect is AudioEffectBlend blend)
        {
            var nested = blend.Effect.Target;
            bool bound = nested != null && depth < MaxEffectNesting && Claim(nested, depth + 1);
            blend.BindNested(bound ? nested!.Filter : null);
        }
        return true;
    }

    // ZONES
    // weights share by priority, total at most 1. equal priorities over the remainder scale down together
    // a weight 0 reverb stays in the chain until its blend reports the tail has died -xlinka
    private void UpdateZoneVoices(AudioListener listener, int sampleRate)
    {
        var voices = listener.ZoneVoices;
        var weights = _zoneWeights;
        weights.Clear();
        if (_zones.Count > 0)
        {
            float3 ear = listener.LastPosition;
            for (int z = 0; z < _zones.Count; z++)
            {
                var zone = _zones[z];
                if (!zone.IsZoneActive)
                    continue;
                float weight = zone.WeightAt(ear);
                if (weight > 0f)
                    weights.Add(new ZoneWeight(zone, weight, zone.Priority.Value, zone.ReferenceID.RawValue));
            }
            ShareWeights(weights);
        }

        for (int v = 0; v < voices.Count; v++)
            voices[v].Weight = 0f;
        for (int w = 0; w < weights.Count; w++)
        {
            var entry = weights[w];
            if (!(entry.Weight > 0f))
                continue;
            ZoneVoice? voice = null;
            for (int v = 0; v < voices.Count; v++)
            {
                if (ReferenceEquals(voices[v].Zone, entry.Zone))
                {
                    voice = voices[v];
                    break;
                }
            }
            if (voice == null)
            {
                voice = new ZoneVoice(entry.Zone, sampleRate);
                voices.Add(voice);
            }
            voice.Weight = entry.Weight;
        }

        for (int v = voices.Count - 1; v >= 0; v--)
        {
            var voice = voices[v];
            // IsIdle reflects the last written weight, so a voice drops only after a whole render at 0 with nothing ringing
            if (voice.Weight == 0f && voice.Blend.Weight == 0f && voice.IsIdle)
            {
                voices.RemoveAt(v);
                continue;
            }
            var zone = voice.Zone;
            if (!zone.IsDestroyed)
            {
                voice.Priority = zone.Priority.Value;
                if (voice.SettingsVersion != zone.SettingsVersion)
                {
                    voice.SettingsVersion = zone.SettingsVersion;
                    voice.SetSettings(zone.Settings);
                }
            }
            voice.SetWeight(voice.Weight);
        }

        // highest priority first, then id, so a zone keeps a stable spot in the chain
        for (int i = 1; i < voices.Count; i++)
        {
            var moving = voices[i];
            int j = i - 1;
            while (j >= 0 && Before(moving, voices[j]))
            {
                voices[j + 1] = voices[j];
                j--;
            }
            voices[j + 1] = moving;
        }
    }

    private static bool Before(ZoneVoice a, ZoneVoice b)
        => a.Priority != b.Priority ? a.Priority > b.Priority : a.Order < b.Order;

    private static void ShareWeights(List<ZoneWeight> weights)
    {
        for (int i = 1; i < weights.Count; i++)
        {
            var moving = weights[i];
            int j = i - 1;
            while (j >= 0 && (moving.Priority > weights[j].Priority
                              || (moving.Priority == weights[j].Priority && moving.Order < weights[j].Order)))
            {
                weights[j + 1] = weights[j];
                j--;
            }
            weights[j + 1] = moving;
        }

        float left = 1f;
        int start = 0;
        while (start < weights.Count)
        {
            int priority = weights[start].Priority;
            int end = start;
            float asked = 0f;
            while (end < weights.Count && weights[end].Priority == priority)
            {
                asked += weights[end].Weight;
                end++;
            }
            float scale = asked > left ? (asked > 0f ? left / asked : 0f) : 1f;
            for (int k = start; k < end; k++)
            {
                var entry = weights[k];
                entry.Weight *= scale;
                weights[k] = entry;
            }
            left = MathF.Max(0f, left - MathF.Min(asked, left));
            start = end;
        }
    }

    private void PruneZones()
    {
        for (int i = _zones.Count - 1; i >= 0; i--)
        {
            var zone = _zones[i];
            if (zone == null || zone.IsDestroyed)
            {
                if (zone != null)
                    zone.InManager = false;
                _zones.RemoveAt(i);
            }
        }
    }

    private struct ZoneWeight
    {
        public readonly ReverbZone Zone;
        public float Weight;
        public readonly int Priority;
        public readonly ulong Order;

        public ZoneWeight(ReverbZone zone, float weight, int priority, ulong order)
        {
            Zone = zone;
            Weight = weight;
            Priority = priority;
            Order = order;
        }
    }

    internal sealed class ZoneVoice
    {
        public readonly ReverbZone Zone;
        public readonly ReverbFilter Reverb;
        public readonly BlendFilter Blend;
        public readonly ulong Order;
        public int SettingsVersion;
        public int Priority;
        public float Weight;

        // the same room for each speaker pair past the front one, made when an ear first plays past stereo
        private ReverbFilter?[]? _pairReverbs;
        private BlendFilter?[]? _pairBlends;

        public ZoneVoice(ReverbZone zone, int sampleRate)
        {
            Zone = zone;
            Reverb = new ReverbFilter(sampleRate, zone.Settings);
            Blend = new BlendFilter(Reverb);
            Order = zone.ReferenceID.RawValue;
            SettingsVersion = zone.SettingsVersion;
            Priority = zone.Priority.Value;
        }

        public BlendFilter PairBlend(int pair, int sampleRate)
        {
            if (pair <= 0)
                return Blend;
            _pairReverbs ??= new ReverbFilter?[WideSample.MaxChannels];
            _pairBlends ??= new BlendFilter?[WideSample.MaxChannels];
            var blend = _pairBlends[pair];
            if (blend == null)
            {
                var reverb = new ReverbFilter(sampleRate, Reverb.Settings);
                blend = new BlendFilter(reverb) { Weight = Blend.Weight };
                _pairReverbs[pair] = reverb;
                _pairBlends[pair] = blend;
            }
            return blend;
        }

        public void SetWeight(float weight)
        {
            Blend.Weight = weight;
            if (_pairBlends == null)
                return;
            for (int i = 1; i < _pairBlends.Length; i++)
            {
                if (_pairBlends[i] is { } blend)
                    blend.Weight = weight;
            }
        }

        public void SetSettings(in ReverbSettings settings)
        {
            Reverb.Settings = settings;
            if (_pairReverbs == null)
                return;
            for (int i = 1; i < _pairReverbs.Length; i++)
            {
                if (_pairReverbs[i] is { } reverb)
                    reverb.Settings = settings;
            }
        }

        public bool IsIdle
        {
            get
            {
                if (!Blend.IsIdle)
                    return false;
                if (_pairBlends == null)
                    return true;
                for (int i = 1; i < _pairBlends.Length; i++)
                {
                    if (_pairBlends[i] is { IsIdle: false })
                        return false;
                }
                return true;
            }
        }
    }

    private void ProcessOutputQueues(AudioSpace space)
    {
        for (int i = 0; i < _outputsToAddOrRemove.Count; i++)
        {
            var output = _outputsToAddOrRemove[i];
            if (output == null)
                continue;
            output.QueuedForAddRemove = false;

            if (output.IsDestroyed || !output.InManager)
            {
                DropOutputVoice(output);
                continue;
            }

            bool wanted = output.ShouldBeEnabled;
            if (wanted && output.Voice == null)
            {
                output.Voice = space.AddOutput();
                output.ClearPushedSource();
                output.HasLastPosition = false;
                output.ExclusionsDirty = true;
                // the mixer can grab the voice before this frames output pass gets to it so where it is goes in ahead
                // of what it plays
                // or that block plays from the world origin at full fucking volume -xlinka
                output.Voice.Update(output.BuildParams(0f));
                output.PushSource();
            }
            else if (!wanted && output.Voice != null)
            {
                DropOutputVoice(output);
            }
        }
        _outputsToAddOrRemove.Clear();

        for (int i = 0; i < _outputsToUpdate.Count; i++)
        {
            var output = _outputsToUpdate[i];
            if (output == null)
                continue;
            output.QueuedForUpdate = false;
            if (output.IsDestroyed || output.Voice == null)
                continue;
            output.PushSource();
        }
        _outputsToUpdate.Clear();
    }

    private void RefreshExclusions()
    {
        bool all = _listenersChanged;
        _listenersChanged = false;

        for (int i = 0; i < _outputs.Count; i++)
        {
            var output = _outputs[i];
            if (output == null || output.Voice == null)
                continue;
            if (!all && !output.ExclusionsDirty)
                continue;

            output.ExclusionsDirty = false;
            _excludedScratch.Clear();
            output.CollectExcludedVoices(_excludedScratch);
            output.Voice.SetExcludedListeners(_excludedScratch.Count == 0 ? null : _excludedScratch.ToArray());
        }
    }

    // every voice every frame, a grabbed emitter moves with no member change so a change pass would miss it -xlinka
    // World update writes listener-relative directions. The renderer never reads live slots.
    public readonly record struct SoundCue(float3 Direction, bool Voice);
    private readonly List<SoundCue> _pendingCues = new();
    private readonly List<SoundCue> _publishedCues = new();
    private long _cueTime;

    public void ReadSoundCues(List<SoundCue> target)
    {
        target.Clear();
        lock (_publishedCues)
            if (Environment.TickCount64 - _cueTime < 300)
                target.AddRange(_publishedCues);
    }

    private void UpdateOutputs(float seconds)
    {
        bool show = HasPrimaryEar && _world.Focus == World.WorldFocus.Focused;
        bool voices = show && EngineSettings.VoiceSoundArrows;
        bool sounds = show && EngineSettings.WorldSoundArrows;
        _pendingCues.Clear();
        for (int i = _outputs.Count - 1; i >= 0; i--)
        {
            var output = _outputs[i];
            if (output == null || output.IsDestroyed)
            {
                _outputs.RemoveAt(i);
                if (output != null)
                {
                    output.InManager = false;
                    DropOutputVoice(output);
                }
                continue;
            }

            if (output.Voice == null)
            {
                // slot reactivation or a user unblock raises no change pass either, so a voiceless output polls every frame
                if (output.ShouldBeEnabled)
                    QueueAddOrRemove(output);
                continue;
            }

            // slot deactivating or a source dropping raises no change pass here, so re-read the enabled test every frame
            if (!output.ShouldBeEnabled)
            {
                DropOutputVoice(output);
                continue;
            }

            var parameters = output.BuildParams(seconds);
            var emitter = output.Voice;
            emitter.Update(parameters);
            BuildOutputChain(output, emitter);
            var group = output.MixGroup.Value;
            bool voice = group == AudioMixGroup.Voice;
            emitter.TrackDirection = (voice ? voices : sounds && group != AudioMixGroup.UI)
                && parameters.Spatialize && parameters.SpatialBlend > 0f && parameters.Volume > 0f;
            if (!emitter.TrackDirection || !emitter.RecentlyHeard) continue;
            var offset = parameters.Position - LastPrimaryEarPosition;
            if (offset.LengthSquared > 0.0001f && float.IsFinite(offset.LengthSquared))
                _pendingCues.Add(new SoundCue(LastPrimaryEarRotation.Inverse * offset, voice));
        }
        if (_pendingCues.Count == 0 && _cueTime == 0) return;
        lock (_publishedCues)
        {
            _publishedCues.Clear();
            _publishedCues.AddRange(_pendingCues);
            _cueTime = _pendingCues.Count == 0 ? 0 : Environment.TickCount64;
        }
    }

    private void DropListenerVoice(AudioListener listener)
    {
        var voice = listener.Voice;
        listener.Voice = null;
        listener.BoundToDevice = false;
        listener.HasLastPosition = false;
        for (int i = 0; i < listener.PushedEffects.Count; i++)
            listener.PushedEffects[i].Reset();
        listener.PushedEffects.Clear();
        ResetPairs(ref listener.PushedPairs);
        listener.ZoneVoices.Clear();
        listener.BoundToStream = false;
        Engine.Current?.AudioSystem?.StreamingEars.Remove(listener);
        if (voice == null || _space == null)
            return;
        voice.BindToDevice(null);
        voice.BindToStream(null);
        _space.RemoveListener(voice);
    }

    private void DropOutputVoice(AudioOutput output)
    {
        var voice = output.Voice;
        output.Voice = null;
        output.ClearPushedSource();
        output.HasLastPosition = false;
        for (int i = 0; i < output.PushedEffects.Count; i++)
            output.PushedEffects[i].Reset();
        output.PushedEffects.Clear();
        ResetPairs(ref output.PushedPairs);
        if (voice == null || _space == null)
            return;
        voice.SetEffects(null);
        voice.SetSource(null);
        _space.RemoveOutput(voice);
    }

    private static void ResetPairs(ref List<IAudioDspFilter>?[]? pairs)
    {
        if (pairs == null)
            return;
        for (int p = 0; p < pairs.Length; p++)
        {
            var list = pairs[p];
            if (list == null)
                continue;
            for (int i = 0; i < list.Count; i++)
                list[i].Reset();
        }
        pairs = null;
    }

    // velocity holds through teleports and long frames, the next move gets measured over the whole gap and it clears at
    // the stop timeout - xlinka
    internal static float3 TrackVelocity(ref float3 velocity, ref float stillFor, float3 last, float3 now, float seconds, bool hasLast)
    {
        if (!hasLast)
        {
            velocity = float3.Zero;
            stillFor = 0f;
            return velocity;
        }
        if (seconds <= 0.0001f)
            return velocity;

        float3 reading;
        float span;
        if (now == last)
        {
            stillFor += seconds;
            if (stillFor <= LongestVelocityFrame)
                return velocity;
            reading = float3.Zero;
            span = seconds;
        }
        else
        {
            span = stillFor + seconds;
            stillFor = 0f;
            if (span > LongestVelocityFrame)
                return velocity;
            reading = (now - last) / span;
            float speedSquared = reading.LengthSquared;
            if (float.IsNaN(speedSquared) || speedSquared > MaxVelocity * MaxVelocity)
                return velocity;
        }

        var nudge = (reading - velocity) * (1f - MathF.Exp(-span / VelocitySettleSeconds));
        float most = MaxVelocityChange * span;
        float size = nudge.Length;
        if (size > most)
            nudge *= most / size;
        velocity += nudge;
        if (velocity.LengthSquared < StillSpeed * StillSpeed)
            velocity = float3.Zero;
        return velocity;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        for (int i = 0; i < _listeners.Count; i++)
        {
            var listener = _listeners[i];
            if (listener == null)
                continue;
            listener.InManager = false;
            DropListenerVoice(listener);
        }
        _listeners.Clear();

        for (int i = 0; i < _outputs.Count; i++)
        {
            var output = _outputs[i];
            if (output == null)
                continue;
            output.InManager = false;
            output.QueuedForUpdate = false;
            output.QueuedForAddRemove = false;
            DropOutputVoice(output);
        }
        _outputs.Clear();
        _outputsToAddOrRemove.Clear();
        _outputsToUpdate.Clear();
        _excludedScratch.Clear();
        _voicePermissions.Clear();
        _userScratch.Clear();
        for (int i = 0; i < _zones.Count; i++)
        {
            if (_zones[i] != null)
                _zones[i].InManager = false;
        }
        _zones.Clear();
        _zoneWeights.Clear();
        _chain.Clear();
        _claimed.Clear();
        _dropped.Clear();

        var space = _space;
        _space = null;
        space?.Simulator.RemoveSpace(space);
    }
}
