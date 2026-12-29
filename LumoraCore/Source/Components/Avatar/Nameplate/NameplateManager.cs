// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// every slot, mesh, material, renderer is local RefID so no sync member, no delta, not saved
// role reconcile on a timer because a host can move a role via the gates session override without touching the config -xlinka
// the plate itself is NameplateBody, this binds it to a person: their look, chips, visibility and presses
[ComponentCategory("Users/Avatar")]
public sealed class NameplateManager : UserRootPart
{
    public const string RootSlotName = "Nameplate";

    private const string PlateSlotName = "Plate";

    private const float ReconcileInterval = 0.5f;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HeightOffset = new();
    public readonly Sync<float> TextSize = new();

    // metres past which the plate stops drawing, fades over a band before the cut so it doesnt pop. zero = any distance
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance = new();

    // the status dot is gone, these two stay so old saves and the wire keep their places. nothing reads them -xlinka
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> IdleSeconds = new();

    public readonly Sync<bool> ShowBadges = new();
    public readonly Sync<bool> ShowStatus = new();

    public readonly Sync<bool> ShowGroupCard = new();

    // the local users plate hangs in front of their face in first person. third-person and free-cam still show it,
    // the view isnt from the eyes there
    public readonly Sync<bool> HideInFirstPerson = new();

    private static readonly color FallbackText = NameplateTheme.NameInk;
    private static readonly color FallbackOutline = NameplateTheme.NameOutline;
    private static readonly color FallbackAccent = NameplateTheme.Accent;

    // equip managers default for ungranted users is a near-black neutral, a grey smear as an underline. grim
    // this exact value draws the house accent, any other colour wins. compared here, never written -xlinka
    private static readonly color UngrantedAccent = new color(0.14f, 0.15f, 0.19f, 0.85f);

    private Slot? _plate;
    private NameplateBody? _body;

    private readonly List<NameplateBadge> _wanted = new();

    private User? _user;
    private AvatarEquipManager? _equip;
    private WorldPermissionConfig? _watchedConfig;
    private Action<IChangeable>? _userChanged;
    private Action<IChangeable>? _configChanged;
    private Action<IChangeable>? _equipChanged;

    private string _hostGroupId = string.Empty;

    private float _reconcileCountdown;
    private bool _hasCustomBadgeDriver;
    private bool _avatarShowing;
    private bool _badgesDirty = true;
    private bool _lookDirty = true;
    private bool _plateVisible = true;
    private RenderLayerOverride? _plateLayer;
    private NameplatePress? _press;

    public IReadOnlyList<NameplateBadge> Badges => _body?.Badges ?? Array.Empty<NameplateBadge>();

    public Slot? PlateSlot => _plate;

    // plate face size in its own space, widest part across and panel height -xlinka
    public float2 FaceSize => _body?.FaceSize ?? float2.Zero;

    public NameplatePress? Press => _press;

    internal NameplateBody? Body => _body;

    internal void SetPressHovered(bool hovered) => _body?.SetHovered(hovered);

    public TextRenderer? Label => _body?.Label;

    public override void OnInit()
    {
        base.OnInit();
        HeightOffset.Value = 0.35f;
        TextSize.Value = 0.06f;
        MaxViewDistance.Value = 40f;
        IdleSeconds.Value = 60f;
        ShowBadges.Value = true;
        ShowGroupCard.Value = true;
        ShowStatus.Value = false;
        // own plate already skips own eyes riding the skipped band, on also hides it from mirrors and cameras -xlinka
        HideInFirstPerson.Value = false;
    }

    public override void OnStart()
    {
        base.OnStart();

        HeightOffset.OnChanged += _ => ApplyHeight();
        TextSize.OnChanged += _ =>
        {
            if (_body != null)
                _body.TextSize = TextSize.Value;
            _badgesDirty = true;
        };
        MaxViewDistance.OnChanged += _ => _body?.SetViewDistance(MaxViewDistance.Value);
        ShowBadges.OnChanged += _ => _badgesDirty = true;
        ShowGroupCard.OnChanged += _ => _lookDirty = true;

        Bind();
        Compose();
    }

    // BINDING
    // handlers only raise a flag so a burst of changes in one frame costs one rebuild

    private void Bind()
    {
        var root = Slot?.ActiveUserRoot;
        _user = root?.ActiveUser;
        _equip = root?.GetRegisteredComponent<AvatarEquipManager>()
                 ?? OwnParts.Above<AvatarEquipManager>(Slot);

        if (_user != null && !_user.IsDestroyed)
        {
            // card and picture rebuild off a change event never polled, string compares per frame per visible user
            // add up in a full room -xlinka
            _userChanged = _ => { _lookDirty = true; _badgesDirty = true; };
            _user.UserName.Changed += _userChanged;
            _user.IsPresent.Changed += _userChanged;
            _user.IsLive.Changed += _userChanged;
            _user.Capture.Changed += _userChanged;
            _user.AccountId.Changed += _userChanged;
            _user.NameColor.Changed += _userChanged;
            _user.IsSupporter.Changed += _userChanged;
            _user.SupporterColor.Changed += _userChanged;
            _user.SupporterStyle.Changed += _userChanged;
            _user.IsStaff.Changed += _userChanged;
            _user.Titles.Changed += _userChanged;
            _user.AccountKind.Changed += _userChanged;
            _user.GroupId.Changed += _userChanged;
            _user.GroupTag.Changed += _userChanged;
            _user.GroupName.Changed += _userChanged;
            _user.GroupIconHash.Changed += _userChanged;
            _user.GroupBannerHash.Changed += _userChanged;
            _user.GroupRole.Changed += _userChanged;
            _user.GroupColor.Changed += _userChanged;
            _user.PictureHash.Changed += _userChanged;
            _user.PictureMoves.Changed += _userChanged;
            _user.NameplateEffect.Changed += _userChanged;
        }

        if (_equip != null && !_equip.IsDestroyed)
        {
            _equipChanged = _ => _lookDirty = true;
            _equip.BadgeText.Changed += _equipChanged;
            _equip.BadgeColor.Changed += _equipChanged;
            _equip.BadgeOutline.Changed += _equipChanged;
            _equip.BadgeRim.Changed += _equipChanged;
        }

        WatchPermissionConfig();

        // late root binding must repaint the newly resolved authored colours - xlinka
        _lookDirty = true;
        _badgesDirty = true;
    }

    // config via RootSlot not World.PermissionConfig, that bloody property ATTACHES the component on the authority
    // and a nameplate mustnt author world state
    private void WatchPermissionConfig()
    {
        var config = World?.RootSlot?.GetComponent<WorldPermissionConfig>();
        if (config == null || config.IsDestroyed || ReferenceEquals(config, _watchedConfig))
            return;

        UnwatchPermissionConfig();
        _watchedConfig = config;
        _configChanged = _ => _badgesDirty = true;
        for (int i = 0; i < config.SyncMemberCount; i++)
        {
            if (config.GetSyncMember(i) is IChangeable changeable)
                changeable.Changed += _configChanged;
        }
    }

    private void UnwatchPermissionConfig()
    {
        if (_watchedConfig == null || _configChanged == null)
        {
            _watchedConfig = null;
            return;
        }

        if (!_watchedConfig.IsDestroyed)
        {
            for (int i = 0; i < _watchedConfig.SyncMemberCount; i++)
            {
                if (_watchedConfig.GetSyncMember(i) is IChangeable changeable)
                    changeable.Changed -= _configChanged;
            }
        }
        _watchedConfig = null;
        _configChanged = null;
    }

    // COMPOSITION

    private void Compose()
    {
        if (Slot == null || World == null || _plate != null)
            return;

        var theme = NameplateTheme.For(World);
        if (theme == null)
            return;

        var existing = Slot.FindChild(PlateSlotName, recursive: false);
        existing?.Destroy();

        var plate = Slot.AddLocalSlot(PlateSlotName);
        plate.Persistent.Value = false;
        plate.AttachComponent<AboveUserHead>().VerticalOffset.Value = HeightOffset.Value;
        plate.AttachComponent<FaceLocalUser>();
        _plateLayer = plate.AttachComponent<RenderLayerOverride>();
        _plateLayer.Layer.Value = RenderLayerOverride.NameplateLayer;
        Slot.GetOrAttachComponent<ImmutableComponent>();
        plate.GetOrAttachComponent<ImmutableComponent>();
        _plate = plate;
        plate.LocalScale.Value = float3.One * EngineSettings.TextScale;
        _plateVisible = NameplateVisibility.Shows(_user);
        plate.ActiveSelf.Value = _plateVisible;

        _body = new NameplateBody(plate, theme, TextSize.Value);
        _press = plate.AttachComponent<NameplatePress>();
        _press.Manager = this;
        _press.Panel = _body.Panel;

        _lookDirty = true;
        _badgesDirty = true;
        _body.SetViewDistance(MaxViewDistance.Value);
        Reconcile();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (Slot == null || World == null)
            return;

        if (_plate == null || _plate.IsDestroyed)
        {
            _plate = null;
            _body = null;
            Compose();
            if (_plate == null)
                return;
        }

        _reconcileCountdown -= delta;
        if (_reconcileCountdown <= 0f)
        {
            _reconcileCountdown = ReconcileInterval;

            if (_user == null || _user.IsDestroyed)
            {
                Unbind();
                Bind();
            }
            else if (_watchedConfig == null || _watchedConfig.IsDestroyed)
            {
                // the config shows up long after a guest joined, created on demand on the authority and reaches
                // guests
                // by state sync
                // pick it up when it lands, no dead watch for the rest of the session
                WatchPermissionConfig();
            }

            Reconcile();
        }

        UpdateVisibility();
        // The plate is local. Scale the whole layout so badges and the hit target follow the name.
        var localScale = float3.One * EngineSettings.TextScale;
        if (!_plate.LocalScale.Value.Equals(localScale))
            _plate.LocalScale.Value = localScale;
        if (!_plateVisible)
            return;

        var view = AvatarViewLod.Look(Slot.ActiveUserRoot?.Slot);
        if (view.Level == AvatarViewLod.Level.Hidden && !view.RunsThisFrame(World.Time.UpdateIndex))
            return;

        var body = _body;
        if (body == null)
            return;

        if (_lookDirty)
        {
            _lookDirty = false;
            body.Apply(LookNow());
        }

        if (_badgesDirty)
        {
            _badgesDirty = false;
            CollectBadges();
            body.SetBadges(_wanted);
        }

        body.Update(World.Time.TotalTime);
    }

    private void Reconcile()
    {
        _hasCustomBadgeDriver = HasCustomBadgeDriver();

        var root = Slot?.ActiveUserRoot;
        var head = root == null || root.IsDestroyed ? null : root.HeadSlot;
        // hidden avatar hides its plate. the plate is under the avatar container so slot activation covers the
        // container
        // this catches the head node going away or getting deactivated by itself
        _avatarShowing = root != null && !root.IsDestroyed
            && head != null && !head.IsDestroyed && head.IsActive;

        // a host can move a role by writing only the gates session override and no config change fires on any peer,
        // great
        // re-reading the resolved role here makes the plate follow the Session screen as well as Permissions
        _badgesDirty = true;

        // no change event to watch so read here, card rebuilt only when it moved
        // RootSlot not World.Configuration, that ATTACHES the settings on the authority -xlinka
        string hostGroup = World?.RootSlot?.GetComponent<WorldSettings>()?.HostGroupId.Value ?? string.Empty;
        if (!string.Equals(hostGroup, _hostGroupId, StringComparison.Ordinal))
        {
            _hostGroupId = hostGroup;
            _lookDirty = true;
        }
    }

    // chat bubbles share the render layer, so hide just the plate slot - xlinka
    private void UpdateVisibility()
    {
        bool show = _avatarShowing && !_hasCustomBadgeDriver && NameplateVisibility.Shows(_user);

        if (show && _equip != null && !_equip.IsDestroyed && !_equip.AutoAddNameBadge.Value)
            show = false;

        var root = Slot?.ActiveUserRoot;
        if (show && HideInFirstPerson.Value && root != null && root.IsLocalUserRoot
            && !UserInputState.FocusedExternalCameraActive)
            show = false;

        // own plate goes on the band the local eyes skip, mirrors and cameras only, unless the view isnt from the eyes
        int band = root != null && root.IsLocalUserRoot && !UserInputState.FocusedExternalCameraActive
            ? RenderLayerOverride.OwnNameplateLayer : RenderLayerOverride.NameplateLayer;
        if (_plateLayer != null && !_plateLayer.IsDestroyed && _plateLayer.Layer.Value != band)
            _plateLayer.Layer.Value = band;

        if (show == _plateVisible)
            return;
        _plateVisible = show;
        if (_plate != null && !_plate.IsDestroyed)
            _plate.ActiveSelf.Value = show;
    }

    private bool HasCustomBadgeDriver()
    {
        var host = _equip?.Slot;
        if (host == null || host.IsDestroyed)
            return false;
        foreach (var driver in OwnParts.Components<NameBadgeDriver>(host))
        {
            if (driver != null && !driver.IsDestroyed)
                return true;
        }
        return false;
    }

    private void ApplyHeight()
    {
        var positioner = _plate?.GetComponent<AboveUserHead>();
        if (positioner != null && !positioner.IsDestroyed)
            positioner.VerticalOffset.Value = HeightOffset.Value;
    }

    // THE LOOK
    // name and colours off the worn avatar's badge fields, the rest off the replicated user. guests never wear a tier,
    // a picture or an effect

    private NameplateLook LookNow()
    {
        var user = _user;
        bool here = user != null && !user.IsDestroyed;
        var equip = _equip;
        bool authored = equip != null && !equip.IsDestroyed;

        string name = authored ? equip!.BadgeText.Value ?? string.Empty : string.Empty;
        if (string.IsNullOrEmpty(name))
            name = here ? user!.UserName.Value ?? string.Empty : string.Empty;
        if (string.IsNullOrEmpty(name))
            name = "User";

        bool guest = !here || user!.IsGuest;
        var look = new NameplateLook
        {
            Name = name,
            Key = here && !string.IsNullOrEmpty(user!.AccountId.Value) ? user.AccountId.Value : name,
            OwnColour = here && !guest ? user!.NameColor.Value : default,
            NameInk = authored ? equip!.BadgeColor.Value : FallbackText,
            NameOutline = authored ? equip!.BadgeOutline.Value : FallbackOutline,
            Accent = AccentNow(),
            IsGuest = guest,
            IsStaff = !guest && user!.IsStaff.Value,
            Titles = !guest ? user!.Titles.Value ?? string.Empty : string.Empty,
            IsSupporter = !guest && user!.IsSupporter.Value,
            SupporterColor = !guest ? user!.SupporterColor.Value : default,
            SupporterStyle = !guest ? user!.SupporterStyle.Value ?? string.Empty : string.Empty,
            Effect = !guest ? user!.NameplateEffect.Value ?? string.Empty : string.Empty,
            PictureHash = !guest ? user!.PictureHash.Value ?? string.Empty : string.Empty,
            PictureMoves = !guest && user!.PictureMoves.Value,
            GroupId = string.Empty,
            GroupTag = string.Empty,
            GroupIconHash = string.Empty,
            GroupBannerHash = string.Empty,
        };

        if (!ShowGroupCard.Value || !here)
            return look;

        string groupId = user!.GroupId.Value ?? string.Empty;
        // quiet marker for a groups own staff, only inside that groups own world -xlinka
        bool staffDot = groupId.Length > 0
            && string.Equals(groupId, _hostGroupId, StringComparison.Ordinal)
            && IsGroupStaff(user.GroupRole.Value);
        return look.WithGroup(groupId, user.GroupTag.Value, user.GroupIconHash.Value, user.GroupBannerHash.Value,
            user.GroupColor.Value, staffDot);
    }

    private color AccentNow()
    {
        if (_equip == null || _equip.IsDestroyed)
            return FallbackAccent;
        var rim = _equip.BadgeRim.Value;
        return rim.a <= 0f || NearlySame(rim, UngrantedAccent) ? FallbackAccent : rim;
    }

    // loose compare, the value round-trips through a save and the wire, a rim a thousandth off the default is still the default
    private static bool NearlySame(in color a, in color b)
        => MathF.Abs(a.r - b.r) < 0.004f && MathF.Abs(a.g - b.g) < 0.004f
           && MathF.Abs(a.b - b.b) < 0.004f && MathF.Abs(a.a - b.a) < 0.004f;

    private static bool IsGroupStaff(string? role)
        => role is "Moderator" or "Admin" or "Owner";

    // BADGES

    private void CollectBadges()
    {
        _wanted.Clear();
        if (ShowBadges.Value && _user != null && !_user.IsDestroyed)
        {
            var context = new NameplateBadgeContext(World!, _user, Slot?.ActiveUserRoot!);
            NameplateBadgeRegistry.Collect(in context, _wanted);
        }
    }

    // TEARDOWN

    private void Unbind()
    {
        if (_user != null && !_user.IsDestroyed && _userChanged != null)
        {
            _user.UserName.Changed -= _userChanged;
            _user.IsPresent.Changed -= _userChanged;
            _user.IsLive.Changed -= _userChanged;
            _user.Capture.Changed -= _userChanged;
            _user.AccountId.Changed -= _userChanged;
            _user.NameColor.Changed -= _userChanged;
            _user.IsSupporter.Changed -= _userChanged;
            _user.SupporterColor.Changed -= _userChanged;
            _user.SupporterStyle.Changed -= _userChanged;
            _user.IsStaff.Changed -= _userChanged;
            _user.Titles.Changed -= _userChanged;
            _user.AccountKind.Changed -= _userChanged;
            _user.GroupId.Changed -= _userChanged;
            _user.GroupTag.Changed -= _userChanged;
            _user.GroupName.Changed -= _userChanged;
            _user.GroupIconHash.Changed -= _userChanged;
            _user.GroupBannerHash.Changed -= _userChanged;
            _user.GroupRole.Changed -= _userChanged;
            _user.GroupColor.Changed -= _userChanged;
            _user.PictureHash.Changed -= _userChanged;
            _user.PictureMoves.Changed -= _userChanged;
            _user.NameplateEffect.Changed -= _userChanged;
        }
        _userChanged = null;
        _user = null;

        if (_equip != null && !_equip.IsDestroyed && _equipChanged != null)
        {
            _equip.BadgeText.Changed -= _equipChanged;
            _equip.BadgeColor.Changed -= _equipChanged;
            _equip.BadgeOutline.Changed -= _equipChanged;
            _equip.BadgeRim.Changed -= _equipChanged;
        }
        _equipChanged = null;
        _equip = null;

        UnwatchPermissionConfig();
    }

    public override void OnDestroy()
    {
        Unbind();
        base.OnDestroy();
    }
}
