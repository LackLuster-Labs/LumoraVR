// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Networking.Streams;
using Lumora.Warden;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public enum HeadOutputDevice
{
    Server,
    Screen,
    VR,
    Camera
}

public enum Platform
{
    Windows,
    Linux,
    Android,
    Other
}

public class User : ContainerWorker<UserComponent>, ISyncObject, IDisposable, IPermissionActor
{
    private List<ISyncMember> _syncMembers = new();
    private readonly Dictionary<BodyNode, TrackingStreamPair> _trackingStreams = new();
    private bool _trackingStreamsInitialized;
    private readonly HashSet<IStream> _justAddedStreams = new();

    private const string TrackingGroupName = "Tracking";
    private static readonly BodyNode[] TrackingNodes =
    {
        // root carries whole-body translation. MUST be streamed like body nodes, the permission-gated delta channel
        // alone freezes a joined user in place for peers -xlinka
        BodyNode.Root,
        BodyNode.Head,
        BodyNode.LeftController,
        BodyNode.RightController,
        // Reserve both wrists here. Spawning them later gives them host IDs that can sort ahead
        // of the wearer's stream list when a user ID is reused.
        BodyNode.LeftHand,
        BodyNode.RightHand
    };

    private struct TrackingStreamPair
    {
        public Float3ValueStream Position;
        public FloatQValueStream Rotation;

        public TrackingStreamPair(Float3ValueStream position, FloatQValueStream rotation)
        {
            Position = position;
            Rotation = rotation;
        }
    }

    public readonly Sync<string> UserName = new();
    public readonly Sync<string> UserID = new();
    public readonly Sync<string> MachineID = new();
    // verified account id, the host sets it after the joiner signs the challenge. empty for guests
    // the STABLE id for bans and friends, UserID is per-session -xlinka
    public readonly Sync<string> AccountId = new();
    public readonly Sync<ulong> AllocationIDStart = new();
    public readonly Sync<ulong> AllocationIDEnd = new();
    public readonly Sync<byte> AllocationID = new();

    // hosts second byte, while the world is frozen what the host makes for itself mints here
    // the authority byte stays the worlds. 0 for every other user -xlinka
    public readonly Sync<byte> ItemAllocationID = new();
    [Quantity(typeof(TimeKind), Stored = "ms")]
    public readonly Sync<int> Ping = new();
    public readonly Sync<bool> IsPresent = new();
    public readonly Sync<bool> IsSilenced = new();
    public readonly Sync<bool> IsMuted = new();
    public readonly Sync<Audio.VoiceMode> voiceMode = new(Audio.VoiceMode.Normal);
    public readonly Sync<bool> VRActive = new();
    public readonly Sync<bool> PresentInWorld = new();
    public readonly Sync<bool> PresentInHeadset = new();
    public readonly Sync<float> FPS = new();
    public readonly Sync<HeadOutputDevice> HeadDevice = new();
    public readonly Sync<Platform> UserPlatform = new();
    public readonly Sync<float> DownloadSpeed = new();
    public readonly Sync<float> UploadSpeed = new();
    [Quantity(typeof(DataSizeKind))]
    public readonly Sync<ulong> DownloadedBytes = new();
    [Quantity(typeof(DataSizeKind))]
    public readonly Sync<ulong> UploadedBytes = new();

    public readonly Sync<float> DownloadSpeedMax = new();
    public readonly Sync<float> UploadSpeedMax = new();
    public readonly Sync<string> EngineVersion = new();
    public readonly Sync<string> RuntimeVersion = new();
    public readonly Sync<bool> DashOpen = new();

    public readonly Sync<Components.DesktopViewMode> ViewMode = new();
    public readonly Sync<Input.Chirality> PrimaryHand = new(Input.Chirality.Right);
    public readonly Sync<bool> IsLive = new();

    [Quantity(typeof(RatioKind), "%")]
    public readonly Sync<float> PacketLoss = new();
    public readonly Sync<int> QueuedMessages = new();
    public readonly Sync<int> DeltaMessages = new();
    public readonly Sync<int> StreamMessages = new();
    public readonly Sync<int> ControlMessages = new();
    public readonly Sync<bool> IsLagging = new();

    // THE GROUP THIS USER IS WEARING
    // host written from the public record of the proved account. a peer never writes its own card so cant wear a
    // group it isnt in. guest = empty strings and a clear colour, nametag shows no card -xlinka
    public readonly Sync<string> GroupId = new();
    public readonly Sync<string> GroupTag = new();
    public readonly Sync<string> GroupName = new();
    public readonly Sync<string> GroupIconHash = new();
    public readonly Sync<string> GroupBannerHash = new();
    public readonly Sync<string> GroupRole = new();
    public readonly Sync<Math.color> GroupColor = new();

    // THE ACCOUNT THIS USER PROVED
    // host written from the accounts service once the account signs the host's challenge, cleared on sign-out -xlinka
    public readonly Sync<Math.color> NameColor = new();
    public readonly Sync<bool> IsSupporter = new();
    public readonly Sync<string> SupporterTier = new();
    public readonly Sync<Math.color> SupporterColor = new();
    public readonly Sync<string> SupporterStyle = new();
    // set by accounts service staff on the account record, never from a session
    public readonly Sync<bool> IsStaff = new();
    public readonly UserStreamStorage userStreams = new();
    public readonly Sync<uint> streamConfiguration = new();
    // owners peer requests a new body when its gone, broken or Respawn. host builds one and clears it
    // keep last so earlier members keep wire position
    public readonly Sync<bool> RespawnRequest = new();
    // only this user's machine writes it, same as IsLive. last for the same reason as the field above
    public readonly Sync<Photos.CaptureState> Capture = new();
    // several lines so a line sent while the last is in flight can't overwrite it. only that machine writes
    // last for the same reason as the two above -xlinka
    public readonly Sync<bool> ChatTyping = new();
    public readonly Sync<string> ChatLog = new();

    // network stats, not synced
    public ulong SentBytes { get; set; }
    public ulong ReceivedBytes { get; set; }
    public DateTime LastSyncMessage { get; set; }
    public int ImmediateDeltaCount { get; set; }
    public int ImmediateControlCount { get; set; }
    public int ImmediateStreamCount { get; set; }

    // seconds without a message from a user with the world in focus before the host flags lagging
    public const double LagSeconds = 1.5;

    // received from this user since the host last read it, counted on the decode thread
    private int _receivedDeltas;
    private int _receivedStreams;
    private int _receivedControls;

    internal void CountReceived(SyncMessage message)
    {
        switch (message)
        {
            case ControlMessage:
                System.Threading.Interlocked.Increment(ref _receivedControls);
                break;
            case StreamMessage or StreamBundle or RawFrameMessage:
                System.Threading.Interlocked.Increment(ref _receivedStreams);
                break;
            default:
                System.Threading.Interlocked.Increment(ref _receivedDeltas);
                break;
        }
        LastSyncMessage = DateTime.UtcNow;
    }

    internal void TakeReceived(out int deltas, out int streams, out int controls)
    {
        deltas = System.Threading.Interlocked.Exchange(ref _receivedDeltas, 0);
        streams = System.Threading.Interlocked.Exchange(ref _receivedStreams, 0);
        controls = System.Threading.Interlocked.Exchange(ref _receivedControls, 0);
    }

    public new List<ISyncMember> SyncMembers => _syncMembers;
    public bool IsAuthority => World?.IsAuthority ?? false;

    public override string ParentHierarchyToString() => $"User:{UserName.Value ?? UserID.Value}";

    // valid on every machine, on the host its its own user, elsewhere the user holding the authority allocation byte
    // the byte reads 0 till the hosts values arrive so range end still 0 means not synced yet, never the host -xlinka
    public bool IsHost => World is { } world && (world.IsAuthority
        ? world.LocalUser == this
        : AllocationIDEnd.Value != 0 && AllocationID.Value == RefIDConstants.AUTHORITY_BYTE);
    public bool IsDisposed { get; private set; }

    // never the authority byte
    public bool IsItemByte(byte userByte) => RefIDConstants.IsValidUserByte(userByte) && ItemAllocationID.Value == userByte;

    // ids in this byte are this users, its join byte or the hosts item byte
    public bool HoldsByte(byte userByte) => AllocationID.Value == userByte || IsItemByte(userByte);

    // PERMISSION GATE VIEW
    // AllocationID reads 0 till the hosts value syncs so the gate falls back to the byte baked into the RefID -xlinka

    ulong IPermissionActor.Id => ReferenceID.RawValue;

    byte IPermissionActor.AllocationByte => AllocationID.Value;

    byte IPermissionActor.ItemAllocationByte => ItemAllocationID.Value;

    string? IPermissionActor.DisplayName => UserName?.Value ?? ReferenceID.ToString();

    IPermissionTarget? IPermissionActor.RootElement => Root?.Slot;

    string? IPermissionActor.MachineKey => MachineID?.Value;

    string? IPermissionActor.AccountKey => AccountId?.Value;

    bool IPermissionActor.AllowsEditsBy(IPermissionActor other)
        => other != null && Networking.Session.SessionEditConsent.Allows(this, other.Id);

    // host side. equality gated writes since a Sync field has no gate and this runs per world on every profile
    // re-read -xlinka
    public void ApplyRepresentedGroup(Nexus.Cloud.Cdn.RepresentedGroupInfo? group)
    {
        SetIfChanged(GroupId, group?.Id ?? string.Empty);
        SetIfChanged(GroupTag, group?.Tag ?? string.Empty);
        SetIfChanged(GroupName, group?.Name ?? string.Empty);
        SetIfChanged(GroupIconHash, group?.IconHash ?? string.Empty);
        SetIfChanged(GroupBannerHash, group?.BannerHash ?? string.Empty);
        SetIfChanged(GroupRole, group?.Role ?? string.Empty);

        var tint = ParseGroupColor(group?.Color);
        if (!GroupColor.Value.Equals(tint))
            GroupColor.Value = tint;
    }

    public bool IsGuest => string.IsNullOrEmpty(AccountId.Value);

    // host side. card = account that passed the hosts challenge. null = guest, named from the machine key the join
    // proved, never from anything the peer typed -xlinka
    public void ApplyAccount(AccountCard? card, string? machineKey)
    {
        if (World != null && !World.IsAuthority)
            return;

        SetIfChanged(UserName, card?.Username ?? AccountCard.GuestName(machineKey));
        SetIfChanged(AccountId, card?.AccountId ?? string.Empty);
        SetIfChanged(SupporterTier, card?.SupporterTier ?? string.Empty);
        if (IsSupporter.Value != (card?.IsSupporter ?? false))
            IsSupporter.Value = card?.IsSupporter ?? false;
        var nameColor = card?.NameColor ?? default;
        if (!NameColor.Value.Equals(nameColor))
            NameColor.Value = nameColor;
        var supporterColor = card?.SupporterColor ?? default;
        if (!SupporterColor.Value.Equals(supporterColor))
            SupporterColor.Value = supporterColor;
        SetIfChanged(SupporterStyle, card?.SupporterStyle ?? string.Empty);
        if (IsStaff.Value != (card?.IsStaff ?? false))
            IsStaff.Value = card?.IsStaff ?? false;
        SetIfChanged(Titles, card?.Titles ?? string.Empty);
        SetIfChanged(AccountKind, card?.AccountKind ?? string.Empty);
        SetIfChanged(ProfileStamp, card?.ProfileStamp ?? string.Empty);
        SetIfChanged(NameplateEffect, card?.NameplateEffect ?? string.Empty);
        SetIfChanged(PictureHash, card?.PictureHash ?? string.Empty);
        if (PictureMoves.Value != (card?.PictureMoves ?? false))
            PictureMoves.Value = card?.PictureMoves ?? false;
        ApplyRepresentedGroup(card?.Group);
    }

    // the first stamp is the join, only a later move is news. our own machine already has its own card
    private void OnProfileStampChanged()
    {
        string stamp = ProfileStamp.Value ?? string.Empty;
        string before = _stampSeen;
        _stampSeen = stamp;
        if (before.Length == 0 || stamp.Length == 0 || stamp == before || IsLocal)
            return;
        string account = AccountId.Value ?? string.Empty;
        if (account.Length > 0)
            Engine.Current?.Social?.NoteProfileMoved(account);
    }

    private static void SetIfChanged(Sync<string> field, string value)
    {
        if (field.Value != value)
            field.Value = value;
    }

    private static Math.color ParseGroupColor(string? hex) => AccountCard.ParseHex(hex);

    public void Destroy()
    {
        Dispose();
    }

    // no replicated traffic till JoinStartDelta is enqueued so live updates only follow full state
    // read on the sync thread, written from the control path, volatile is enough, no lock -xlinka
    private volatile bool _receivingStreams = false;

    public bool ReceiveStreams => _receivingStreams;

    // call right after the user's full state + JoinStartDelta are enqueued
    internal void StartTransmittingStreamData() => _receivingStreams = true;

    internal void StopTransmittingStreamData() => _receivingStreams = false;

    // one stream container per user, userStreams -xlinka
    public IEnumerable<Stream> Streams => userStreams.Streams;

    public int StreamCount => userStreams.Count;

    public StreamGroupManager StreamGroupManager { get; private set; } = null!;

    public uint StreamConfigurationVersion => streamConfiguration.Value;

    public bool IsLocal => World?.LocalUser == this;

    #region Voice

    // VoiceMode replicates and LocalVoiceModeOverride is local. MaxAllowedVoiceMode is worked out every frame so a
    // removed permission leaves no cap behind
    // ActiveVoiceMode combines all three, an override may only quiet a chosen Mute or Whisper mode - xlinka

    public Audio.VoiceMode VoiceMode
    {
        get => voiceMode.Value;
        set
        {
            if (!IsAuthority && World?.LocalUser != this)
                throw new InvalidOperationException("Only the user or the authority can change a voice mode");
            voiceMode.Value = value;
        }
    }

    public Audio.VoiceMode? LocalVoiceModeOverride { get; set; }

    public Audio.VoiceMode ActiveVoiceMode
    {
        get
        {
            if (LocalVoiceModeOverride == Audio.VoiceMode.Mute || IsMuted.Value)
                return Audio.VoiceMode.Mute;

            var mode = voiceMode.Value;
            if (mode == Audio.VoiceMode.Mute || mode == Audio.VoiceMode.Whisper)
                return mode;

            return LocalVoiceModeOverride ?? mode;
        }
    }

    private Audio.VoiceMode _maxAllowedVoiceMode = Audio.VoiceMode.Broadcast;

    public Audio.VoiceMode MaxAllowedVoiceMode => _maxAllowedVoiceMode;

    internal void SetMaxAllowedVoiceMode(Audio.VoiceMode mode) => _maxAllowedVoiceMode = mode;

    // metres, infinity when either end is unknown. written once a frame by WorldAudioManager -xlinka
    public float DistanceToLocalUserHead { get; private set; } = float.PositiveInfinity;

    internal void SetDistanceToLocalUserHead(float distance) => DistanceToLocalUserHead = distance;

    private string StableAudioKey
    {
        get
        {
            var account = AccountId?.Value;
            if (!string.IsNullOrEmpty(account))
                return account;
            var id = UserID?.Value;
            if (!string.IsNullOrEmpty(id))
                return id;
            return MachineID?.Value ?? string.Empty;
        }
    }

    private string MachineAudioKey => MachineID?.Value ?? string.Empty;

    // up to 2x so a quiet talker can go past unity, the master limiter stops it clipping
    public const float MaxLocalVolume = 2f;

    // local only, host silencing short-circuits, otherwise a per-category gain on the audio system
    // written under the stable key and the machine key so a mid-session sign in keeps the level
    public float LocalVolume
    {
        get
        {
            if (IsSilenced.Value)
                return 0f;

            var system = Engine.Current?.AudioSystem;
            if (system == null)
                return 1f;

            if (system.TryGetCategoryVolume(StableAudioKey, out float volume))
                return volume;
            if (system.TryGetCategoryVolume(MachineAudioKey, out volume))
                return volume;
            return 1f;
        }
        set
        {
            var system = Engine.Current?.AudioSystem;
            if (system == null)
                return;
            value = float.IsNaN(value) ? 0f : System.Math.Clamp(value, 0f, MaxLocalVolume);
            system.SetCategoryVolume(StableAudioKey, value);
            system.SetCategoryVolume(MachineAudioKey, value);
        }
    }

    // local level for one of this users streams like LocalVolume, this machine only, keyed by user and stream name
    // so its still there when they stream again -xlinka
    public float GetLocalStreamVolume(string stream)
    {
        var system = Engine.Current?.AudioSystem;
        if (system == null || string.IsNullOrEmpty(stream))
            return 1f;
        if (system.TryGetCategoryVolume(StreamAudioKey(StableAudioKey, stream), out float volume))
            return volume;
        if (system.TryGetCategoryVolume(StreamAudioKey(MachineAudioKey, stream), out volume))
            return volume;
        return 1f;
    }

    public void SetLocalStreamVolume(string stream, float value)
    {
        var system = Engine.Current?.AudioSystem;
        if (system == null || string.IsNullOrEmpty(stream))
            return;
        value = float.IsNaN(value) ? 0f : System.Math.Clamp(value, 0f, 1f);
        system.SetCategoryVolume(StreamAudioKey(StableAudioKey, stream), value);
        system.SetCategoryVolume(StreamAudioKey(MachineAudioKey, stream), value);
    }

    private static string StreamAudioKey(string user, string stream)
        => user.Length == 0 ? string.Empty : user + "/stream/" + stream;

    public bool IsBlockedByMe
    {
        get
        {
            var account = AccountId?.Value;
            return !string.IsNullOrEmpty(account) && !IsLocal && Engine.Current?.Social?.IsBlocked(account) == true;
        }
    }

    // on the local account's friends list, same snapshot
    public bool IsFriendOfMine
    {
        get
        {
            var account = AccountId?.Value;
            return !string.IsNullOrEmpty(account) && !IsLocal && Engine.Current?.Social?.IsFriend(account) == true;
        }
    }

    public bool IsAudioLocallyBlocked
    {
        get
        {
            var system = Engine.Current?.AudioSystem;
            if (system == null)
                return false;
            return system.IsAudioBlocked(StableAudioKey) || system.IsAudioBlocked(MachineAudioKey);
        }
    }

    public void SetAudioLocallyBlocked(bool blocked)
    {
        var system = Engine.Current?.AudioSystem;
        if (system == null)
            return;
        system.SetAudioBlocked(StableAudioKey, blocked);
        system.SetAudioBlocked(MachineAudioKey, blocked);
    }

    #endregion

    private Components.UserRoot _root = null!;
    public readonly SyncRef<Components.UserRoot> UserRootRef = new();

    // INVITES THROUGH THE SESSION
    // only the host writes and reads InviteBook. Never trust the joining peer's invite claim.
    // append these members to preserve existing wire positions - xlinka
    public readonly Sync<string> InviteAsks = new();
    public readonly Sync<string> InviteBook = new();

    // proved account kind, "User", bot or server login per the accounts service. host written, empty on a guest
    // last so every earlier member keeps its wire position -xlinka
    public readonly Sync<string> AccountKind = new();

    // EDITING ANOTHER USER
    // EditAsks = own numbered edit requests, last few, each with a target. EditGrants = own grants and timed refusals
    // only this users machine writes these and every gate reads EditGrants, so an askers claim counts for nothing
    // last so every earlier member keeps its wire position -xlinka
    public readonly Sync<string> EditAsks = new();
    public readonly Sync<string> EditGrants = new();

    // MODERATING SOMEONE ELSE
    // own numbered asks, kick ban silence respawn or a role, each naming its target. the host checks every one against
    // this users role on its own view and acts, nothing here is trusted. last so every earlier member keeps its wire
    // place -xlinka
    public readonly Sync<string> ModerationAsks = new();

    // append synced fields so existing members keep their wire positions - xlinka
    public readonly Sync<bool> PlatformDashOpen = new();

    // host written off the proved account card (AccountCard.StampOf). peers reread the profile when it moves, the
    // profile itself still comes off the service. appended last like the rest -xlinka
    public readonly Sync<string> ProfileStamp = new();
    private string _stampSeen = string.Empty;

    // THE PROVED CARD'S LOOK FOR THE NAMEPLATE
    // host written in ApplyAccount from the card the host fetched itself, "" and false on a guest. appended after
    // ProfileStamp -xlinka
    public readonly Sync<string> NameplateEffect = new();
    public readonly Sync<string> PictureHash = new();
    public readonly Sync<bool> PictureMoves = new();

    // StaffTitles ids joined, written by the host off the proved card like IsStaff. tags and nothing else. appended
    // last -xlinka
    public readonly Sync<string> Titles = new();

    public bool IsBot => Nexus.Cloud.Cdn.AccountKinds.IsBot(AccountKind.Value);

    // host and self = root registered here. others on a guest = root the reference names, if it claims this user
    // without the fallback a guest sees no other bodies, no head for voice distance and the mirror shows only self -xlinka
    public Components.UserRoot Root
    {
        get => _root ?? (UserRootRef.Target is { IsDestroyed: false } named && ReferenceEquals(named.TargetUser.Target, this)
            ? named
            : null!);
        set
        {
            if (World?.IsAuthority == true || World?.LocalUser == this)
            {
                _root = value;
                UserRootRef.Target = value;
                if (value != null)
                {
                    var scope = World?.LocalUser == this ? "local" : "authority";
                    LumoraLogger.Debug($"User: Registered UserRoot for {scope} user '{UserName.Value}'");
                }
            }
            else
            {
                throw new Exception("Only the user or authority can register their UserRoot");
            }
        }
    }

    public User()
    {
    }

    internal void InitializeFromCollection(World world, RefID refID)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        var refController = world.ReferenceController;
        if (refController == null)
            throw new InvalidOperationException("ReferenceController required to initialize User.");

        IsInInitPhase = true;
        refController.AllocationBlockBegin(refID);
        try
        {
            base.Initialize(world, parent: null);

            // host-only, a guest writing UserID/MachineID dodges bans and rewriting AllocationID claims another users
            // RefIDs. nice try -xlinka
            UserName.MarkHostOnly();
            UserID.MarkHostOnly();
            MachineID.MarkHostOnly();
            AccountId.MarkHostOnly();
            AllocationID.MarkHostOnly();
            ItemAllocationID.MarkHostOnly();
            AllocationIDStart.MarkHostOnly();
            AllocationIDEnd.MarkHostOnly();
            IsSilenced.MarkHostOnly(); // host/platform-imposed silence, a guest can't lift it -xlinka
            NameColor.MarkHostOnly();
            IsSupporter.MarkHostOnly();
            SupporterTier.MarkHostOnly();
            SupporterColor.MarkHostOnly();
            SupporterStyle.MarkHostOnly();
            IsStaff.MarkHostOnly();
            Titles.MarkHostOnly();
            AccountKind.MarkHostOnly();
            ProfileStamp.MarkHostOnly();
            NameplateEffect.MarkHostOnly();
            PictureHash.MarkHostOnly();
            PictureMoves.MarkHostOnly();
            GroupId.MarkHostOnly();
            GroupTag.MarkHostOnly();
            GroupName.MarkHostOnly();
            GroupIconHash.MarkHostOnly();
            GroupBannerHash.MarkHostOnly();
            GroupRole.MarkHostOnly();
            GroupColor.MarkHostOnly();
            PacketLoss.MarkHostOnly();
            QueuedMessages.MarkHostOnly();
            DeltaMessages.MarkHostOnly();
            StreamMessages.MarkHostOnly();
            ControlMessages.MarkHostOnly();
            IsLagging.MarkHostOnly();
            IsLive.MarkOwnUserOnly();
            Capture.MarkOwnUserOnly();
            ChatTyping.MarkOwnUserOnly();
            ChatLog.MarkOwnUserOnly();
            InviteAsks.MarkOwnUserOnly();
            InviteBook.MarkOwnUserOnly();
            EditAsks.MarkOwnUserOnly();
            EditGrants.MarkOwnUserOnly();
            ModerationAsks.MarkOwnUserOnly();
            // self-reported. host writes like moderation mute, voice cap clamp and respawn clear are local and skip
            // these rules
            // guests cant write another users record or a Builder could mute, unmute or respawn any user -xlinka
            IsMuted.MarkOwnUserOnly();
            voiceMode.MarkOwnUserOnly();
            RespawnRequest.MarkOwnUserOnly();
            Ping.MarkOwnUserOnly();
            IsPresent.MarkOwnUserOnly();
            PresentInWorld.MarkOwnUserOnly();
            PresentInHeadset.MarkOwnUserOnly();
            VRActive.MarkOwnUserOnly();
            FPS.MarkOwnUserOnly();
            HeadDevice.MarkOwnUserOnly();
            UserPlatform.MarkOwnUserOnly();
            DownloadSpeed.MarkOwnUserOnly();
            UploadSpeed.MarkOwnUserOnly();
            DownloadedBytes.MarkOwnUserOnly();
            UploadedBytes.MarkOwnUserOnly();
            DownloadSpeedMax.MarkOwnUserOnly();
            UploadSpeedMax.MarkOwnUserOnly();
            EngineVersion.MarkOwnUserOnly();
            RuntimeVersion.MarkOwnUserOnly();
            DashOpen.MarkOwnUserOnly();
            PlatformDashOpen.MarkOwnUserOnly();
            ViewMode.MarkOwnUserOnly();
            PrimaryHand.MarkOwnUserOnly();
            streamConfiguration.MarkOwnUserOnly();
            // guest can only name its own body, the host binds whatever root this names. own user only as well cos a
            // cleared ref skips the check below and everyone else then loses this persons body -xlinka
            UserRootRef.MarkOwnUserOnly();
            UserRootRef.CheckRemoteSets((sender, _, root) => root != null && ReferenceEquals(sender, this)
                && ReferenceEquals(root.TargetUser.Target, this));

            EndInitializationStageForMembers();

            // host writes a new users fields before it has a world, unmarked, or peers already in session stay blank -xlinka
            if (world.IsAuthority)
                SendPresetFields();

            _syncMembers = new List<ISyncMember>(SyncMemberCount);
            for (int i = 0; i < SyncMemberCount; i++)
            {
                _syncMembers.Add(GetSyncMember(i));
            }

            StreamGroupManager = new StreamGroupManager(this);
            userStreams.Initialize(this);
            userStreams.OnElementAdded += OnStreamAdded;
            userStreams.OnElementRemoved += OnStreamRemoved;

            UserRootRef.OnTargetChange += OnUserRootRefChanged;
            RespawnRequest.OnChanged += _ => OnRespawnRequested();
            InviteAsks.OnChanged += _ => OnInviteAsked();
            ModerationAsks.OnChanged += _ => OnModerationAsked();
            EditAsks.OnChanged += _ => Networking.Session.SessionEditConsent.AsksChanged(this);
            EditGrants.OnChanged += _ => Networking.Session.SessionEditConsent.GrantsChanged(this);
            ProfileStamp.OnChanged += _ => OnProfileStampChanged();

            if (world.IsAuthority)
            {
                EnsureTrackingStreamsInitialized();
            }
            EndInitPhase();

            LumoraLogger.Debug($"User created with {_syncMembers.Count} sync members");
        }
        finally
        {
            refController.AllocationBlockEnd();
        }
    }

    private void SendPresetFields()
    {
        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (GetSyncMember(i) is ConflictingSyncElement field and not ISyncRef)
                field.InvalidateSyncElement();
        }
    }

    internal void Initialize()
    {
        if (!World.IsAuthority && World.LocalUser == null)
        {
            var session = World.Session;
            var syncManager = session?.Sync;
            // null check, a default target would match any user whose RefID also defaulted to 0 and a malformed
            // JoinGrant could make a client adopt the wrong local user -xlinka
            if (syncManager != null && !syncManager.LocalUserRefIDToInit.IsNull && ReferenceID == syncManager.LocalUserRefIDToInit)
            {
                World.SetLocalUser(this);
                LumoraLogger.Debug($"User.Initialize: Set local user '{UserName.Value}' (RefID: {ReferenceID})");
            }
        }
    }

    // authority or local user only
    public void SetUserName(string name)
    {
        if (IsAuthority || World.LocalUser == this)
        {
            UserName.Value = name;
        }
        else
        {
            LumoraLogger.Warn("Non-authority user cannot change username");
        }
    }

    // host only, can't kick the host. others ask through SessionModeration and the host does this for them
    // a kick takes their invite back and holds them out a few minutes, or a kicked friend is straight back in -xlinka
    public void Kick()
    {
        if (World == null || !World.IsAuthority)
        {
            LumoraLogger.Warn("Kick requires host authority");
            return;
        }
        if (IsHost)
        {
            LumoraLogger.Warn("Kick refused, that is the host");
            return;
        }
        LumoraLogger.Log($"Kicking user '{UserName.Value}'");
        Networking.Session.SessionInvites.Revoke(World, AccountId.Value);
        Security.BanManager.HoldOut(World, AccountId.Value, MachineID.Value, Security.BanManager.KickHold);
        Drop("kicked");
    }

    // closes the connection and drops this user copy like any leave. left open the kicked user lurks in the session
    // unseen still writing to it -xlinka
    private void Drop(string reason)
    {
        var world = World;
        world.RemoveUser(this);
        if (world.Session?.Connections is { } connections)
            connections.DisconnectUser(this, reason);
        else
            Dispose();
    }

    // host only, can't ban the host
    public void Ban()
    {
        if (World == null || !World.IsAuthority)
        {
            LumoraLogger.Warn("Ban requires host authority");
            return;
        }
        if (IsHost)
        {
            LumoraLogger.Warn("Ban refused, that is the host");
            return;
        }
        LumoraLogger.Log($"Banning user '{UserName.Value}'");
        // held by the proven account, empty for a guest, and the machine. UserID is only this sessions slot
        // the machine pseudonyms too, a new account on the same PC stays out of this host's world
        var devices = Security.BanManager.DevicesOf(this);
        Security.BanManager.TempBan(AccountId.Value, MachineID.Value, devices);
        Security.BanManager.AddBan(UserName.Value, AccountId.Value, MachineID.Value, World, devices);
        Networking.Session.SessionInvites.Revoke(World, AccountId.Value);
        Drop("banned");
    }

    public List<ISyncMember> GetDirtySyncMembers()
    {
        var dirty = new List<ISyncMember>();
        foreach (var member in _syncMembers)
        {
            if (member.IsDirty)
            {
                dirty.Add(member);
            }
        }
        return dirty;
    }

    public void ClearDirtyFlags()
    {
        foreach (var member in _syncMembers)
        {
            member.IsDirty = false;
        }
    }

    #region Stream Management

    public IStream GetStream(RefID id)
    {
        return (userStreams.TryGetValue(id, out var stream) ? stream : null) ?? null!;
    }

    public S AddStream<S>() where S : Networking.Streams.Stream, new()
    {
        var stream = new S();
        RefID key = World.ReferenceController.PeekID();
        userStreams.Add(key, stream, isNewlyCreated: true);
        return stream;
    }

    public S? GetStream<S>(Func<S, bool> predicate) where S : Networking.Streams.Stream
    {
        foreach (var stream in Streams)
        {
            if (stream is S typed && predicate(typed))
                return typed;
        }
        return null;
    }

    public S GetStreamOrAdd<S>(string name, Action<S>? init = null) where S : Networking.Streams.Stream, new()
    {
        var existing = GetStream<S>(s => s.Name == name);
        if (existing != null)
            return existing;

        var stream = AddStream<S>();
        stream.Name = name;
        init?.Invoke(stream);
        return stream;
    }

    public void RemoveStream(Networking.Streams.Stream stream)
    {
        userStreams.Remove(stream.ReferenceID);
    }

    public void StreamConfigurationChanged()
    {
        if (!streamConfiguration.IsSyncDirty)
        {
            streamConfiguration.Value++;
        }
    }

    public bool WasStreamJustAdded(Networking.Streams.Stream stream)
    {
        return _justAddedStreams.Contains(stream);
    }

    public void UpdateStreams()
    {
        userStreams.Update();
    }

    private void OnStreamAdded(ReplicatedDictionary<RefID, Stream> collection, RefID key, Stream stream, bool isNew)
    {
        using (World.ReferenceController.AllocationScopeAt(key))
        {
            stream.Initialize(this);
        }

        if (IsLocal)
        {
            // a stream with no group rides with the body. host makes a joiners tracking streams before the joiner is
            // in, under the bodys name, only the same name gives the same index here so dont fuck with it -xlinka
            stream.Group = TrackingGroupName;
            stream.Active = true;
        }
        else
        {
            _justAddedStreams.Add(stream);
        }
    }

    private void OnStreamRemoved(ReplicatedDictionary<RefID, Stream> collection, RefID key, Stream stream)
    {
        _justAddedStreams.Remove(stream);
        stream.Dispose();
    }

    internal void ClearJustAddedStreams()
    {
        _justAddedStreams.Clear();
    }

    public void GetTrackingStreams(BodyNode node, out Float3ValueStream position, out FloatQValueStream rotation)
    {
        EnsureTrackingStreamsInitialized();

        if (!_trackingStreams.TryGetValue(node, out var pair))
        {
            pair = CreateTrackingStreamPair(node);
            _trackingStreams[node] = pair;
        }

        position = pair.Position;
        rotation = pair.Rotation;
    }

    private const string RootScaleStreamName = "Root.Scale";

    // same group as the root position so a size and the position it was taken with turn up in one message -xlinka
    public Float3ValueStream? GetRootScaleStream() => IsLocal
        ? GetStreamOrAdd<Float3ValueStream>(RootScaleStreamName, s =>
        {
            s.SetUpdatePeriod(1, 0);
            s.Group = TrackingGroupName;
        })
        : GetStream<Float3ValueStream>(s => s.Name == RootScaleStreamName);

    internal void ConfigureLocalTrackingStreams()
    {
        foreach (var stream in Streams)
        {
            stream.Active = true;

            if (stream is ImplicitStream implicitStream)
            {
                implicitStream.SetUpdatePeriod(1, 0);
            }

            StreamGroupManager.AssignToGroup(stream, null);
        }

        if (_trackingStreamsInitialized)
        {
            foreach (var pair in _trackingStreams.Values)
            {
                pair.Position.Active = true;
                pair.Rotation.Active = true;

                pair.Position.SetUpdatePeriod(1, 0);
                pair.Rotation.SetUpdatePeriod(1, 0);

                StreamGroupManager.AssignToGroup(pair.Position, null);
                StreamGroupManager.AssignToGroup(pair.Rotation, null);
            }
        }

        LumoraLogger.Debug($"ConfigureLocalTrackingStreams: Configured {StreamCount} streams for local user");
    }

    private void EnsureTrackingStreamsInitialized()
    {
        if (_trackingStreamsInitialized)
            return;

        _trackingStreamsInitialized = true;

        foreach (var node in TrackingNodes)
        {
            if (_trackingStreams.ContainsKey(node))
                continue;

            _trackingStreams[node] = CreateTrackingStreamPair(node);
        }
    }

    // rotations use 16 bits per component and local positions 24 bits across +/-1024 metres
    // root position stays full precision for world-scale movement - xlinka
    private const int PoseBits = 16;
    private const int PosePlaceBits = 24;
    private const float PoseReach = 1024f;

    private TrackingStreamPair CreateTrackingStreamPair(BodyNode node)
    {
        var position = CreateTrackingStream<Float3ValueStream>();
        var rotation = CreateTrackingStream<FloatQValueStream>();
        if (node != BodyNode.Root)
            position.InitializeQuantized(PosePlaceBits, new Math.float3(-PoseReach), new Math.float3(PoseReach));
        rotation.InitializeQuantized(PoseBits, new Math.floatQ(-1f, -1f, -1f, -1f), new Math.floatQ(1f, 1f, 1f, 1f));
        return new TrackingStreamPair(position, rotation);
    }

    private T CreateTrackingStream<T>() where T : Stream, new()
    {
        var stream = new T();
        RefID key = World.ReferenceController.PeekID();
        userStreams.Add(key, stream, isNewlyCreated: true);

        stream.InitializeDefaults(active: true, groupName: TrackingGroupName);

        if (IsLocal)
        {
            if (stream is ImplicitStream implicitStream)
            {
                implicitStream.SetUpdatePeriod(1, 0);
            }
        }

        return stream;
    }

    #endregion

    public override void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;

        UserRootRef.OnTargetChange -= OnUserRootRefChanged;
        userStreams.OnElementAdded -= OnStreamAdded;
        userStreams.OnElementRemoved -= OnStreamRemoved;

        // host sends the removal through the gate as its own. a guest just removes its copy locally, nothing to send
        // or judge
        // every stream goes too or its fields stay registered and hold this user
        var streams = new List<Stream>(userStreams.Streams);
        if (World is { IsAuthority: true } world)
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
                userStreams.Clear();
        }
        foreach (var stream in streams)
            stream.Dispose();
        StreamGroupManager?.Clear();
        _trackingStreams.Clear();
        _justAddedStreams.Clear();

        base.Dispose();
    }

    private void OnRespawnRequested()
    {
        var world = World;
        if (!RespawnRequest.Value || world == null || !world.IsAuthority || IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (IsDestroyed || !RespawnRequest.Value)
                return;
            world.RespawnUser(this);
            using (world.DataModelPermissions?.EnterSystemBypass())
                RespawnRequest.Value = false;
        });
    }

    // host handles requests in its own update, never inside the delivering sync write
    private void OnInviteAsked()
    {
        var world = World;
        if (world == null || !world.IsAuthority || IsDestroyed || world.LocalUser == this)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                Networking.Session.SessionInvites.TakeAsks(world, this);
        });
    }

    private void OnModerationAsked()
    {
        var world = World;
        if (world == null || !world.IsAuthority || IsDestroyed || world.LocalUser == this)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                Networking.Session.SessionModeration.TakeAsks(world, this);
        });
    }

    private void OnUserRootRefChanged(SyncRef<Components.UserRoot> syncRef)
    {
        var userRoot = syncRef.Target;
        if (userRoot == null || userRoot.IsDestroyed)
        {
            return;
        }

        if (userRoot.ActiveUser == this)
        {
            return;
        }

        // authority only binds UserRoot, clients must not write synced refs in callbacks
        if (World?.IsAuthority == true)
        {
            if (userRoot.ActiveUser is { IsDestroyed: false } other && other != this)
            {
                LumoraLogger.Warn(
                    $"User: UserRootRef of '{UserName.Value ?? "(null)"}' names the root of '{other.UserName.Value ?? "(null)"}', refused");
                return;
            }

            userRoot.Initialize(this);
        }
    }

    public override string ToString()
    {
        return $"User({UserName.Value ?? UserID.Value}, ID={ReferenceID})";
    }
}

