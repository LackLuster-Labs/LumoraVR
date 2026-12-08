// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// every slot, mesh, material, renderer is local RefID so no sync member, no delta, not saved
// role reconcile on a timer because a host can move a role via the gates session override without touching the config -xlinka
[ComponentCategory("Users/Avatar")]
public sealed class NameplateManager : UserRootPart
{
    public const string RootSlotName = "Nameplate";

    private const string PlateSlotName = "Plate";
    private const string PanelSlotName = "Panel";
    private const string RimSlotName = "Rim";
    private const string AccentSlotName = "Accent";
    private const string LabelSlotName = "Label";
    private const string BadgeRowSlotName = "Badges";
    private const string StatusSlotName = "Status";
    private const string GroupCardSlotName = "GroupCard";
    private const string StaffTabSlotName = "StaffTab";
    private const string BadgeSlotPrefix = "badge_";

    private const float ReconcileInterval = 0.5f;

    // ONE SPACING UNIT. every inset, gap and chip on the plate is a multiple of it -xlinka
    private const float Gap = 0.012f;

    // total inset not per side, panel = name + this
    private const float PanelPadX = Gap * 3f;
    private const float PanelPadY = Gap * 2f;
    private const float BadgeGap = Gap * 0.6f;

    // group card base unit. chips size off the TEXT instead via ChipSize so the row scales with the worlds TextSize,
    // not only at the default -xlinka
    private const float CardUnit = Gap * 3.5f;

    // chip side as a fraction of the name size. the row sits ABOVE the plate, not bound by the names line box,
    // so a chip can run a little over it without pushing the plate around -xlinka
    private const float ChipHeightRatio = 0.8f;
    // share of a chip the mark takes. icon art goes to the edge of its square and a letter doesnt so they need
    // different numbers to look the same size
    private const float IconScale = 0.66f;
    private const float GlyphScale = 0.74f;
    // two-letter marks like role chips step down so both letters fit the square
    private const float PairGlyphScale = 0.44f;
    private const float RowGap = Gap * 1.2f;
    private const float StatusSize = Gap * 2.2f;
    private const float StatusGap = Gap;
    private const float PanelDepth = -0.004f;
    private const float ChipDepth = -0.002f;
    private const float IconDepth = -0.001f;
    // group strip depths in front of the strip, +Z faces the viewer here. chip, then its mark and tag
    private const float StripChipDepth = 0.001f;
    private const float CardMarkDepth = 0.002f;
    private const float StripTextDepth = 0.003f;

    // corner radius as a FRACTION of the piece it rounds not fixed metres so a short name doesnt turn into a pill
    // same ratios as the dash, RadiusCard over card height, RadiusChip over ChipHeight -xlinka
    private const float PanelRadiusRatio = 0.26f;
    private const float ChipRadiusRatio = 0.27f;

    // hairline like the dash card outline. the ring sits at the SAME depth as the panel and grows outward from its
    // outline so they share an edge and no second alpha layer darkens the panel
    private const float RimWidth = 0.002f;
    // staff ring is wider so the light running round it shows
    private const float StaffRimWidth = RimWidth * 2.5f;
    // tier colour runs round the whole ring as well as the bar, wide enough to read across a room
    private const float TierRimWidth = RimWidth * 1.5f;

    // THE STAFF TAB -xlinka
    private const float StaffTabHeightRatio = 0.56f;
    private const float StaffTabTextRatio = 0.66f;
    private const float StaffTabPadRatio = 1.2f;

    private const float AccentHeight = 0.004f;
    private const float AccentWidthRatio = 0.26f;
    private const float AccentInset = Gap * 0.35f;

    private const int MaxNameChars = 26;

    // THE GROUP CARD -xlinka
    private const float GroupCardGap = Gap * 0.3f;
    private const float GroupCardHeight = CardUnit * 1.3f;
    private const float GroupIconSize = CardUnit;
    private const float GroupDotSize = CardUnit * 0.3f;
    private const float GroupContentGap = Gap * 0.7f;
    private const float GroupTagScale = 0.8f;
    private const float GroupFillStrength = 0.6f;

    // THE GROUP BANNER -xlinka
    private const float BannerHeightRatio = 0.62f;
    // the strips widest shape, and how much of the plates width it can take at most
    private const float BannerAspect = 3.2f;
    private const float BannerMinAspect = 2.2f;
    private const float BannerWidthRatio = 0.86f;
    private const float BannerAlpha = 0.86f;
    private const float BannerChipHeightRatio = 0.7f;
    private const float BannerChipInset = Gap * 0.6f;
    private const float BannerChipPad = Gap * 0.7f;
    // the tag's size over the chip's height
    private const float BannerTagScale = 0.8f;
    private static readonly color BannerChipFill = new color(0.04f, 0.04f, 0.06f, 0.55f);

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HeightOffset = new();
    public readonly Sync<float> TextSize = new();

    // metres past which the plate stops drawing, fades over a band before the cut so it doesnt pop. zero = any distance
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance = new();

    // seconds of no head, hand or root motion before the dot goes amber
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
    private Slot? _badgeRow;
    private Slot? _accentSlot;
    private TextRenderer? _label;
    private Meshes.RoundedQuadMesh? _panelMesh;
    private Meshes.RoundedQuadRingMesh? _rimMesh;
    private MeshRenderer? _rimRenderer;
    private MeshRenderer? _accentRenderer;
    private MeshRenderer? _panelRenderer;
    private Slot? _staffTab;
    private Meshes.RoundedQuadMesh? _staffTabMesh;
    private MeshRenderer? _staffTabRenderer;
    private TextRenderer? _staffTabWord;
    private float2 _tabLaidOutFor = new float2(-1f, -1f);
    private NameplateTheme? _theme;
    private PlateFrame _frame;
    private Meshes.RoundedQuadMesh? _accentMesh;
    private Meshes.RoundedQuadMesh? _statusMesh;

    private Slot? _groupCard;
    private Meshes.RoundedQuadMesh? _groupCardMesh;
    private Slot? _groupIconSlot;
    private Meshes.RoundedQuadMesh? _groupIconMesh;
    private Lumora.Core.Assets.UnlitMaterial? _groupIconMaterial;
    private Lumora.Core.Assets.ImageProvider? _groupIconProvider;
    private TextRenderer? _groupTag;
    private Slot? _groupDotSlot;
    private Meshes.RoundedQuadMesh? _groupDotMesh;
    private MeshRenderer? _groupCardRenderer;
    private Slot? _groupChipSlot;
    private Meshes.RoundedQuadMesh? _groupChipMesh;
    private Lumora.Core.Assets.UnlitMaterial? _groupBannerMaterial;
    private Lumora.Core.Assets.ImageProvider? _groupBannerProvider;
    private string _cardBannerUrl = string.Empty;
    private bool _bannerWanted;
    private bool _bannerShown;
    private float _cardHeight;
    private float _stripAspect = BannerAspect;

    private readonly NameplateActivityWatcher _activity = new();
    private readonly List<NameplateBadge> _wanted = new();
    private readonly List<NameplateBadge> _drawn = new();

    private User? _user;
    private AvatarEquipManager? _equip;
    private WorldPermissionConfig? _watchedConfig;
    private Action<IChangeable>? _userChanged;
    private Action<IChangeable>? _configChanged;
    private Action<IChangeable>? _equipChanged;
    private Action<IChangeable>? _groupChanged;

    private bool _groupDirty = true;
    private bool _cardActive;
    private bool _cardIconShown;
    private bool _cardTagShown;
    private bool _cardDotShown;
    private string _cardIconUrl = string.Empty;
    private string _hostGroupId = string.Empty;
    private float2 _cardLaidOutFor = new float2(-1f, -1f);

    private float _reconcileCountdown;
    // time skipped while behind the viewer, added to the next run so the plates idle clock keeps time
    private float _heldDelta;
    private float _chipsBuiltFor = -1f;
    private bool _hasCustomBadgeDriver;
    private bool _avatarShowing;
    private bool _badgesDirty = true;
    private bool _labelDirty = true;
    private float2 _laidOutFor = new float2(-1f, -1f);
    private bool _plateVisible = true;
    private RenderLayerOverride? _plateLayer;
    private NameplatePress? _press;
    private bool _pressHovered;

    public NameplatePresence Presence => _activity.State;

    public IReadOnlyList<NameplateBadge> Badges => _drawn;

    public Slot? PlateSlot => _plate;

    // plate face size in its own space, widest part across and panel height -xlinka
    public float2 FaceSize
    {
        get
        {
            if (_panelMesh == null || _panelMesh.IsDestroyed)
                return float2.Zero;
            var panel = _panelMesh.Size.Value;
            float width = panel.x;
            if (_cardActive && _groupCardMesh is { IsDestroyed: false } card)
                width = MathF.Max(width, card.Size.Value.x);
            return new float2(width, panel.y);
        }
    }

    public NameplatePress? Press => _press;

    internal void SetPressHovered(bool hovered)
    {
        if (_pressHovered == hovered)
            return;
        _pressHovered = hovered;
        ApplyPlateColors();
    }

    public TextRenderer? Label => _label;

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

        HeightOffset.OnChanged += _ => MarkLayoutDirty();
        TextSize.OnChanged += _ => { _labelDirty = true; _badgesDirty = true; };
        MaxViewDistance.OnChanged += _ => ApplyViewDistance();
        IdleSeconds.OnChanged += _ => _activity.IdleThreshold = MathF.Max(1f, IdleSeconds.Value);
        ShowBadges.OnChanged += _ => _badgesDirty = true;
        ShowStatus.OnChanged += _ => MarkLayoutDirty();
        ShowGroupCard.OnChanged += _ => _groupDirty = true;

        _activity.IdleThreshold = MathF.Max(1f, IdleSeconds.Value);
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
            _userChanged = _ => { _labelDirty = true; _badgesDirty = true; };
            _user.UserName.Changed += _userChanged;
            _user.IsPresent.Changed += _userChanged;
            _user.IsLive.Changed += _userChanged;
            _user.Capture.Changed += _userChanged;
            _user.AccountId.Changed += _userChanged;
            _user.IsSupporter.Changed += _userChanged;
            _user.SupporterColor.Changed += _userChanged;
            _user.SupporterStyle.Changed += _userChanged;
            _user.IsStaff.Changed += _userChanged;
            _user.AccountKind.Changed += _userChanged;

            // card rebuilds off a change event never polled, six string compares per frame per visible user adds up
            // in a full room -xlinka
            _groupChanged = _ => _groupDirty = true;
            _user.GroupId.Changed += _groupChanged;
            _user.GroupTag.Changed += _groupChanged;
            _user.GroupName.Changed += _groupChanged;
            _user.GroupIconHash.Changed += _groupChanged;
            _user.GroupBannerHash.Changed += _groupChanged;
            _user.GroupRole.Changed += _groupChanged;
            _user.GroupColor.Changed += _groupChanged;
        }

        if (_equip != null && !_equip.IsDestroyed)
        {
            _equipChanged = _ => { _labelDirty = true; ApplyAccentColor(); };
            _equip.BadgeText.Changed += _equipChanged;
            _equip.BadgeColor.Changed += _equipChanged;
            _equip.BadgeOutline.Changed += _equipChanged;
            _equip.BadgeRim.Changed += _equipChanged;
        }

        WatchPermissionConfig();

        // late root binding must repaint the newly resolved authored colours - xlinka
        _labelDirty = true;
        _badgesDirty = true;
        _groupDirty = true;
        ApplyAccentColor();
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
        _plateVisible = NameplateVisibility.Shows(_user);
        plate.ActiveSelf.Value = _plateVisible;

        float startHeight = TextSize.Value + PanelPadY;

        var rim = plate.AddSlot(RimSlotName);
        rim.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _rimMesh = rim.AttachComponent<Meshes.RoundedQuadRingMesh>();
        _rimMesh.Size.Value = new float2(0.4f, startHeight);
        _rimMesh.CornerRadius.Value = startHeight * PanelRadiusRatio;
        _rimMesh.RimWidth.Value = RimWidth;
        _rimRenderer = AttachRenderer(rim, _rimMesh, theme.PlateMaterial);
        _theme = theme;

        var panel = plate.AddSlot(PanelSlotName);
        panel.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _panelMesh = panel.AttachComponent<Meshes.RoundedQuadMesh>();
        _panelMesh.Size.Value = new float2(0.4f, startHeight);
        _panelMesh.CornerRadius.Value = startHeight * PanelRadiusRatio;
        _panelRenderer = AttachRenderer(panel, _panelMesh, theme.PlateMaterial);
        _press = plate.AttachComponent<NameplatePress>();
        _press.Manager = this;
        _press.Panel = _panelMesh;
        ApplyPlateColors();

        var accent = plate.AddSlot(AccentSlotName);
        accent.LocalPosition.Value = new float3(0f, 0f, ChipDepth);
        _accentSlot = accent;
        _accentMesh = accent.AttachComponent<Meshes.RoundedQuadMesh>();
        _accentMesh.Size.Value = new float2(AccentHeight * 4f, AccentHeight);
        _accentMesh.CornerRadius.Value = AccentHeight * 0.5f;
        _accentRenderer = AttachRenderer(accent, _accentMesh, theme.PlateMaterial);
        // bar and tab sit on the glass, both see-through, so draw after it or from some angles the glass dims both
        _accentRenderer.SortingOrder.Value = 1;
        ApplyAccentColor();

        var tab = plate.AddSlot(StaffTabSlotName);
        tab.LocalPosition.Value = new float3(0f, 0f, ChipDepth);
        tab.ActiveSelf.Value = false;
        _staffTab = tab;
        _staffTabMesh = tab.AttachComponent<Meshes.RoundedQuadMesh>();
        _staffTabMesh.Color = NameplateTheme.StaffTabFill;
        _staffTabRenderer = AttachRenderer(tab, _staffTabMesh, theme.PlateMaterial);
        _staffTabRenderer.SortingOrder.Value = 1;
        var word = tab.AddSlot("Word");
        word.LocalPosition.Value = new float3(0f, 0f, IconDepth - ChipDepth);
        _staffTabWord = word.AttachComponent<TextRenderer>();
        if (theme.Font != null)
            _staffTabWord.Font.Target = theme.Font;
        _staffTabWord.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _staffTabWord.VerticalAlign.Value = TextVerticalAlignment.Middle;
        _staffTabWord.Color.Value = NameplateTheme.StaffTabInk;
        _staffTabWord.OutlineThickness.Value = 0f;
        _staffTabWord.Text.Value = "Nameplate.Staff".AsLocale("STAFF").Resolve();

        var label = plate.AddSlot(LabelSlotName);
        _label = label.AttachComponent<TextRenderer>();
        if (theme.Font != null)
            _label.Font.Target = theme.Font;
        _label.Size.Value = TextSize.Value;
        _label.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _label.VerticalAlign.Value = TextVerticalAlignment.Middle;
        // shader caps the shift at ~1.4 texels of a pixel-range-4 atlas, past that the ring swallows the glyph quad -xlinka
        _label.OutlineThickness.Value = 0.6f;

        _badgeRow = plate.AddSlot(BadgeRowSlotName);
        ComposeGroupCard(plate, theme);

        var status = plate.AddSlot(StatusSlotName);
        _statusMesh = status.AttachComponent<Meshes.RoundedQuadMesh>();
        _statusMesh.Size.Value = new float2(StatusSize, StatusSize);
        _statusMesh.CornerRadius.Value = StatusSize * 0.5f;
        AttachRenderer(status, _statusMesh, theme.PlateMaterial);
        ApplyStatusColor();

        _labelDirty = true;
        _groupDirty = true;
        _laidOutFor = new float2(-1f, -1f);
        _cardLaidOutFor = new float2(-1f, -1f);
        ApplyViewDistance();
        Reconcile();
    }

    // built once, shown or hidden per user. the icons asset provider has to survive a hash change, not be replaced -xlinka
    private void ComposeGroupCard(Slot plate, NameplateTheme? theme)
    {
        var card = plate.AddSlot(GroupCardSlotName);
        card.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _groupCardMesh = card.AttachComponent<Meshes.RoundedQuadMesh>();
        _groupCardMesh.Size.Value = new float2(GroupCardHeight, GroupCardHeight);
        _groupCardMesh.CornerRadius.Value = GroupCardHeight * PanelRadiusRatio;
        _groupCardMesh.BottomCornerRadius.Value = GroupCardHeight * PanelRadiusRatio;
        _groupCardRenderer = AttachRenderer(card, _groupCardMesh, theme?.PlateMaterial);
        card.ActiveSelf.Value = false;
        _groupCard = card;

        // banner gets its own material like the icon, the plate material is shared by every plate in the world
        // swapped onto the strip once the picture loads
        var banner = card.AttachComponent<Lumora.Core.Assets.UnlitMaterial>();
        banner.BaseColor.Value = new colorHDR(1f, 1f, 1f, BannerAlpha);
        banner.UseVertexColor.Value = false;
        banner.BlendMode.Value = Lumora.Core.Assets.BlendMode.Alpha;
        banner.Culling.Value = Lumora.Core.Assets.Culling.None;
        _groupBannerMaterial = banner;

        var chip = card.AddSlot("Chip");
        chip.LocalPosition.Value = new float3(0f, 0f, StripChipDepth);
        _groupChipMesh = chip.AttachComponent<Meshes.RoundedQuadMesh>();
        AttachRenderer(chip, _groupChipMesh, theme?.PlateMaterial);
        _groupChipMesh.Color = BannerChipFill;
        chip.ActiveSelf.Value = false;
        _groupChipSlot = chip;

        var icon = card.AddSlot("Icon");
        icon.LocalPosition.Value = new float3(0f, 0f, CardMarkDepth);
        _groupIconMesh = icon.AttachComponent<Meshes.RoundedQuadMesh>();
        _groupIconMesh.Size.Value = new float2(GroupIconSize, GroupIconSize);
        _groupIconMesh.CornerRadius.Value = GroupIconSize * ChipRadiusRatio;
        _groupIconMesh.UseCornerColors.Value = false;
        // own material, the shared plate one has no texture on purpose and an icon on it would show on every plate
        // culling and blend match the plate so the card reads the same from behind
        var material = icon.AttachComponent<Lumora.Core.Assets.UnlitMaterial>();
        material.BaseColor.Value = colorHDR.White;
        material.UseVertexColor.Value = false;
        material.BlendMode.Value = Lumora.Core.Assets.BlendMode.Alpha;
        material.Culling.Value = Lumora.Core.Assets.Culling.None;
        _groupIconMaterial = material;
        AttachRenderer(icon, _groupIconMesh, material);
        icon.ActiveSelf.Value = false;
        _groupIconSlot = icon;

        var tagSlot = card.AddSlot("Tag");
        _groupTag = tagSlot.AttachComponent<TextRenderer>();
        if (theme?.Font != null)
            _groupTag.Font.Target = theme.Font;
        _groupTag.Size.Value = TextSize.Value * GroupTagScale;
        _groupTag.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _groupTag.VerticalAlign.Value = TextVerticalAlignment.Middle;
        tagSlot.ActiveSelf.Value = false;

        var dot = card.AddSlot("Dot");
        dot.LocalPosition.Value = new float3(0f, 0f, CardMarkDepth);
        _groupDotMesh = dot.AttachComponent<Meshes.RoundedQuadMesh>();
        _groupDotMesh.Size.Value = new float2(GroupDotSize, GroupDotSize);
        _groupDotMesh.CornerRadius.Value = GroupDotSize * 0.5f;
        AttachRenderer(dot, _groupDotMesh, theme?.PlateMaterial);
        dot.ActiveSelf.Value = false;
        _groupDotSlot = dot;
    }

    private static MeshRenderer AttachRenderer(Slot slot, Meshes.ProceduralMesh mesh, Lumora.Core.Assets.UnlitMaterial? material)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        if (material != null)
            renderer.Material.Target = material;
        // no shadows, a floating label shouldnt darken the floor and shadow passes are what nameplates cost in a full room
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        return renderer;
    }


    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (Slot == null || World == null)
            return;

        if (_plate == null || _plate.IsDestroyed)
        {
            _plate = null;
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
        if (!_plateVisible)
            return;

        var view = AvatarViewLod.Look(Slot.ActiveUserRoot?.Slot);
        _heldDelta += delta;
        if (view.Level == AvatarViewLod.Level.Hidden && !view.RunsThisFrame(World.Time.UpdateIndex))
            return;
        delta = _heldDelta;
        _heldDelta = 0f;

        if (_activity.Tick(Slot.ActiveUserRoot, _user, delta))
            ApplyStatusColor();

        if (_labelDirty)
        {
            _labelDirty = false;
            ApplyLabel();
        }

        if (_badgesDirty)
        {
            _badgesDirty = false;
            RebuildBadges();
        }

        if (_groupDirty)
        {
            _groupDirty = false;
            RebuildGroupCard();
        }
        TryShowBanner();

        Layout();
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
            _groupDirty = true;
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

    private void ApplyLabel()
    {
        if (_label == null || _label.IsDestroyed)
            return;

        string name = _equip?.BadgeText.Value ?? string.Empty;
        if (string.IsNullOrEmpty(name))
            name = _user?.UserName.Value ?? string.Empty;
        if (string.IsNullOrEmpty(name))
            name = "User";

        _label.Text.Value = Clip(name);
        _label.Size.Value = TextSize.Value;

        bool authored = _equip != null && !_equip.IsDestroyed;
        _label.Color.Value = authored ? _equip!.BadgeColor.Value : FallbackText;

        var outline = authored ? _equip!.BadgeOutline.Value : FallbackOutline;
        _label.OutlineColor.Value = new colorHDR(outline.r, outline.g, outline.b, outline.a);

        ApplyFrame();
        MarkLayoutDirty();
    }

    private enum PlateFrame { Plain, Tier, Staff, Animated }

    private void ApplyFrame()
    {
        var frame = FrameOf(_user);
        bool moving = frame is PlateFrame.Staff or PlateFrame.Animated;

        if (_label != null && !_label.IsDestroyed)
        {
            float shimmer = moving ? 1f : 0f;
            if (_label.Shimmer.Value != shimmer)
                _label.Shimmer.Value = shimmer;
            if (moving)
            {
                var glint = frame == PlateFrame.Staff ? NameplateTheme.StaffGlint : TierGlint(_user!);
                if (!_label.ShimmerColor.Value.Equals(glint))
                    _label.ShimmerColor.Value = glint;
            }
        }

        if (_theme != null && !_theme.IsDestroyed)
        {
            SetMaterial(_rimRenderer, frame switch
            {
                PlateFrame.Staff => _theme.StaffRimMaterial,
                PlateFrame.Animated => _theme.FlowRimMaterial,
                _ => _theme.PlateMaterial,
            });
            SetMaterial(_accentRenderer, frame switch
            {
                PlateFrame.Staff => _theme.StaffAccentMaterial,
                PlateFrame.Animated => _theme.FlowAccentMaterial,
                _ => _theme.PlateMaterial,
            });
            SetMaterial(_panelRenderer, frame == PlateFrame.Staff ? _theme.StaffPanelMaterial : _theme.PlateMaterial);
            SetMaterial(_staffTabRenderer, _theme.StaffAccentMaterial);
        }

        if (_rimMesh != null && !_rimMesh.IsDestroyed)
        {
            float width = frame switch
            {
                PlateFrame.Plain => RimWidth,
                PlateFrame.Tier => TierRimWidth,
                _ => StaffRimWidth,
            };
            if (_rimMesh.RimWidth.Value != width)
                _rimMesh.RimWidth.Value = width;
        }

        // staff plate, the tab replaces the bar
        bool staff = frame == PlateFrame.Staff;
        if (_staffTab != null && !_staffTab.IsDestroyed && _staffTab.ActiveSelf.Value != staff)
        {
            _staffTab.ActiveSelf.Value = staff;
            _tabLaidOutFor = new float2(-1f, -1f);
        }
        if (_accentSlot != null && !_accentSlot.IsDestroyed && _accentSlot.ActiveSelf.Value == staff)
            _accentSlot.ActiveSelf.Value = !staff;

        // every time not only on a look change, an animated tiers ring wears the tier colour and that changes while
        // the look stays the same
        _frame = frame;
        ApplyPlateColors();
    }

    private static PlateFrame FrameOf(User? user)
    {
        if (user == null || user.IsDestroyed || user.IsGuest)
            return PlateFrame.Plain;
        if (user.IsStaff.Value)
            return PlateFrame.Staff;
        if (!user.IsSupporter.Value)
            return PlateFrame.Plain;
        return string.Equals(user.SupporterStyle.Value, AnimatedStyle, StringComparison.OrdinalIgnoreCase)
            ? PlateFrame.Animated
            : PlateFrame.Tier;
    }

    // style word the accounts service sends for a tier with a moving name tag
    private const string AnimatedStyle = "Animated";

    // tier colour lifted toward white so the glint reads as light crossing a name already in colour
    private static colorHDR TierGlint(User user)
    {
        var tier = TierColor(user);
        return new colorHDR(tier.r + (1f - tier.r) * 0.4f, tier.g + (1f - tier.g) * 0.4f, tier.b + (1f - tier.b) * 0.4f, 1f);
    }

    private static color TierColor(User user)
        => user.SupporterColor.Value.a > 0f ? user.SupporterColor.Value : NameplateTheme.SupporterAccent;

    private static void SetMaterial(MeshRenderer? renderer, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.MaterialAsset>? wanted)
    {
        if (renderer == null || renderer.IsDestroyed || wanted == null)
            return;
        if (!ReferenceEquals(renderer.Material.Target, wanted))
            renderer.Material.Target = wanted;
    }

    // trailing dots not an ellipsis char, the shipping font is missing some dot glyphs and a missing-glyph box looks
    // shitter than three periods
    // backs off a char if the cut lands inside a surrogate pair -xlinka
    private static string Clip(string name)
    {
        if (name.Length <= MaxNameChars)
            return name;

        int cut = MaxNameChars - 3;
        if (char.IsHighSurrogate(name[cut - 1]))
            cut--;
        return name.Substring(0, cut).TrimEnd() + "...";
    }

    // no blur, twenty frosted plates is twenty screen-grab and blur passes so glass is tint only -xlinka
    private void ApplyPlateColors()
    {
        if (_panelMesh != null && !_panelMesh.IsDestroyed)
            _panelMesh.Color = _pressHovered ? NameplateTheme.PlateHoverFill : NameplateTheme.PlateFill;
        if (_rimMesh != null && !_rimMesh.IsDestroyed)
            _rimMesh.Color = _frame switch
            {
                PlateFrame.Staff => NameplateTheme.StaffRim,
                PlateFrame.Animated or PlateFrame.Tier when _user != null && !_user.IsDestroyed => TierColor(_user),
                _ => _pressHovered ? NameplateTheme.PlateHoverEdge : NameplateTheme.PlateEdge,
            };
    }

    private void ApplyAccentColor()
    {
        if (_accentMesh == null || _accentMesh.IsDestroyed)
            return;

        if (_equip == null || _equip.IsDestroyed)
        {
            _accentMesh.Color = FallbackAccent;
            return;
        }

        var rim = _equip.BadgeRim.Value;
        _accentMesh.Color = rim.a <= 0f || NearlySame(rim, UngrantedAccent) ? FallbackAccent : rim;
    }

    // loose compare, the value round-trips through a save and the wire, a rim a thousandth off the default is still the default
    private static bool NearlySame(in color a, in color b)
        => MathF.Abs(a.r - b.r) < 0.004f && MathF.Abs(a.g - b.g) < 0.004f
           && MathF.Abs(a.b - b.b) < 0.004f && MathF.Abs(a.a - b.a) < 0.004f;

    private void ApplyStatusColor()
    {
        if (_statusMesh == null || _statusMesh.IsDestroyed)
            return;
        _statusMesh.Color = NameplatePresenceColors.For(_activity.State);
    }

    private void ApplyViewDistance()
    {
        if (_label != null && !_label.IsDestroyed)
            _label.MaxViewDistance.Value = MathF.Max(0f, MaxViewDistance.Value);

        if (_plate == null || _plate.IsDestroyed)
            return;

        float distance = MathF.Max(0f, MaxViewDistance.Value);
        float margin = distance > 0f ? TextRenderer.ViewDistanceFadeMargin : 0f;
        foreach (var renderer in _plate.GetComponentsInChildren<MeshRenderer>())
        {
            if (renderer == null || renderer.IsDestroyed)
                continue;
            if (renderer.MaxViewDistance == distance && renderer.ViewDistanceFadeMargin == margin)
                continue;
            renderer.MaxViewDistance = distance;
            renderer.ViewDistanceFadeMargin = margin;
            renderer.MarkChangeDirty();
        }
    }

    // BADGES

    // chip side off the name not fixed metres, so the row scales with the worlds TextSize instead of towering at
    // big sizes or rattling round at small ones
    private float ChipSize => MathF.Max(0.001f, TextSize.Value) * ChipHeightRatio;

    private void RebuildBadges()
    {
        if (_badgeRow == null || _badgeRow.IsDestroyed)
            return;

        _wanted.Clear();
        if (ShowBadges.Value && _user != null && !_user.IsDestroyed)
        {
            var context = new NameplateBadgeContext(World!, _user, Slot?.ActiveUserRoot!);
            NameplateBadgeRegistry.Collect(in context, _wanted);
        }

        // chip geometry is baked at build so a TextSize change rebuilds the row even with the same badge SET
        // tracked as a number not by clearing the drawn list, the compare above needs that list -xlinka
        float chip = ChipSize;
        if (SameBadges(_wanted, _drawn) && MathF.Abs(chip - _chipsBuiltFor) < 1e-6f)
            return;
        _chipsBuiltFor = chip;

        _badgeRow.DestroyChildren();

        var theme = NameplateTheme.For(World);
        for (int i = 0; i < _wanted.Count; i++)
            BuildBadge(_badgeRow, _wanted[i], theme);

        _drawn.Clear();
        _drawn.AddRange(_wanted);
        MarkLayoutDirty();
        ApplyViewDistance();
    }

    private void BuildBadge(Slot row, in NameplateBadge badge, NameplateTheme? theme)
    {
        var slot = row.AddSlot(BadgeSlotPrefix + badge.Key);
        float size = ChipSize;

        var chip = slot.AddSlot("Chip");
        chip.LocalPosition.Value = new float3(0f, 0f, ChipDepth);
        var chipMesh = chip.AttachComponent<Meshes.RoundedQuadMesh>();
        chipMesh.Size.Value = new float2(size, size);
        chipMesh.CornerRadius.Value = size * ChipRadiusRatio;
        chipMesh.Color = badge.Chip;
        AttachRenderer(chip, chipMesh, theme?.PlateMaterial);

        if (!string.IsNullOrEmpty(badge.IconName))
        {
            // material is shared per icon kind across the world with no tint so the ink goes on the mesh corners. no
            // texture minted here
            var material = theme?.IconMaterial(badge.IconName);
            if (material == null)
                return;

            var iconSlot = slot.AddSlot("Icon");
            iconSlot.LocalPosition.Value = new float3(0f, 0f, IconDepth);
            var iconMesh = iconSlot.AttachComponent<Meshes.RoundedQuadMesh>();
            iconMesh.Size.Value = new float2(size * IconScale, size * IconScale);
            iconMesh.CornerRadius.Value = 0f;
            iconMesh.Color = badge.Ink;
            AttachRenderer(iconSlot, iconMesh, material);
            return;
        }

        if (string.IsNullOrEmpty(badge.Glyph))
            return;

        var glyphSlot = slot.AddSlot("Glyph");
        var glyph = glyphSlot.AttachComponent<TextRenderer>();
        if (theme?.Font != null)
            glyph.Font.Target = theme.Font;
        // a lone letter like host H has to read across a room so its bold and as big as the chip allows
        bool single = badge.Glyph.Length == 1;
        glyph.RichText.Value = single;
        glyph.Text.Value = single ? "<b>" + badge.Glyph + "</b>" : badge.Glyph;
        glyph.Size.Value = size * (single ? GlyphScale : PairGlyphScale);
        glyph.Color.Value = badge.Ink;
        glyph.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        glyph.VerticalAlign.Value = TextVerticalAlignment.Middle;
        glyph.MaxViewDistance.Value = MathF.Max(0f, MaxViewDistance.Value);
    }

    // THE GROUP CARD

    private void RebuildGroupCard()
    {
        var card = _groupCard;
        if (card == null || card.IsDestroyed)
            return;

        var user = _user;
        bool here = user != null && !user.IsDestroyed;
        string tag = here ? user!.GroupTag.Value ?? string.Empty : string.Empty;
        string iconHash = here ? user!.GroupIconHash.Value ?? string.Empty : string.Empty;
        string bannerHash = here ? user!.GroupBannerHash.Value ?? string.Empty : string.Empty;
        string groupId = here ? user!.GroupId.Value ?? string.Empty : string.Empty;

        bool active = ShowGroupCard.Value
            && groupId.Length > 0
            && (tag.Length > 0 || iconHash.Length > 0 || bannerHash.Length > 0);

        if (active != _cardActive)
        {
            _cardActive = active;
            card.ActiveSelf.Value = active;
            // everything stacked over the plate steps over the strip, so relayout when the strip comes or goes
            MarkLayoutDirty();
        }
        if (!active)
            return;

        var groupColor = user!.GroupColor.Value;
        var fill = CompositeGroupFill(groupColor);
        if (_groupCardMesh != null && !_groupCardMesh.IsDestroyed)
            _groupCardMesh.Color = fill;

        bool banner = bannerHash.Length > 0;
        if (banner)
            PointBannerAt(bannerHash);
        else
            DropBanner();
        if (banner != _bannerWanted)
        {
            _bannerWanted = banner;
            _cardLaidOutFor = new float2(-1f, -1f);
        }
        if (_groupChipSlot != null && !_groupChipSlot.IsDestroyed && _groupChipSlot.ActiveSelf.Value != banner)
            _groupChipSlot.ActiveSelf.Value = banner;

        bool showIcon = iconHash.Length > 0;
        if (showIcon)
            PointIconAt(iconHash);
        if (_groupIconSlot != null && !_groupIconSlot.IsDestroyed && _groupIconSlot.ActiveSelf.Value != showIcon)
            _groupIconSlot.ActiveSelf.Value = showIcon;

        bool showTag = tag.Length > 0;
        if (_groupTag != null && !_groupTag.IsDestroyed)
        {
            if (showTag)
            {
                _groupTag.Text.Value = tag;
                // white on the dark chip over a picture, the plates own ink rule on a colour strip
                _groupTag.Color.Value = banner ? color.White : InkFor(fill);
                _groupTag.MaxViewDistance.Value = MathF.Max(0f, MaxViewDistance.Value);
            }
            if (_groupTag.Slot != null && _groupTag.Slot.ActiveSelf.Value != showTag)
                _groupTag.Slot.ActiveSelf.Value = showTag;
        }

        // quiet marker for a groups own staff, only inside that groups own world. no word or glyph on purpose,
        // it mustnt get confused with official staff, a dot in the group colour is as far as it goes -xlinka
        bool showDot = groupId.Length > 0
            && string.Equals(groupId, _hostGroupId, StringComparison.Ordinal)
            && IsGroupStaff(user.GroupRole.Value);
        if (showDot && _groupDotMesh != null && !_groupDotMesh.IsDestroyed)
            _groupDotMesh.Color = color.Lerp(groupColor.a > 0f ? groupColor : fill, color.White, 0.5f);
        if (_groupDotSlot != null && !_groupDotSlot.IsDestroyed && _groupDotSlot.ActiveSelf.Value != showDot)
            _groupDotSlot.ActiveSelf.Value = showDot;

        if (showIcon != _cardIconShown || showTag != _cardTagShown || showDot != _cardDotShown)
        {
            _cardIconShown = showIcon;
            _cardTagShown = showTag;
            _cardDotShown = showDot;
            _cardLaidOutFor = new float2(-1f, -1f);
        }
        ApplyViewDistance();
    }

    // banner loads whenever. until then the strip shows the group colour, then the picture goes on cropped to cover the strip
    private void TryShowBanner()
    {
        if (!_bannerWanted || _bannerShown)
            return;
        var texture = _groupBannerProvider?.Asset;
        if (texture == null || texture.Width <= 0 || texture.Height <= 0
            || _groupBannerMaterial == null || _groupBannerMaterial.IsDestroyed
            || _groupCardRenderer == null || _groupCardRenderer.IsDestroyed)
            return;

        FitBanner();
        _groupCardRenderer.Material.Target = _groupBannerMaterial;
        _bannerShown = true;
    }

    // cover fit, picture fills the strip and overflow gets cut evenly from both ends
    private void FitBanner()
    {
        var texture = _groupBannerProvider?.Asset;
        if (texture == null || texture.Width <= 0 || texture.Height <= 0 || _groupBannerMaterial == null || _groupBannerMaterial.IsDestroyed)
            return;
        float picture = texture.Width / (float)texture.Height;
        var scale = picture > _stripAspect
            ? new float2(_stripAspect / picture, 1f)
            : new float2(1f, picture / _stripAspect);
        _groupBannerMaterial.Tiling.Value = scale;
        _groupBannerMaterial.TilingOffset.Value = (float2.One - scale) * 0.5f;
    }

    private void DropBanner()
    {
        _cardBannerUrl = string.Empty;
        ShowColourStrip();
    }

    private void ShowColourStrip()
    {
        if (!_bannerShown)
            return;
        _bannerShown = false;
        if (_groupCardRenderer != null && !_groupCardRenderer.IsDestroyed && _theme?.PlateMaterial != null)
            _groupCardRenderer.Material.Target = _theme.PlateMaterial;
    }

    // retargeted like the icon's, never replaced
    private void PointBannerAt(string hash)
    {
        var host = _groupCard;
        if (host == null || host.IsDestroyed)
            return;

        string url = Nexus.Cloud.Cdn.ServiceConfig.Current.GetContentUrl(hash);
        if (_groupBannerProvider != null && !_groupBannerProvider.IsDestroyed
            && string.Equals(url, _cardBannerUrl, StringComparison.Ordinal))
        {
            return;
        }

        if (_groupBannerProvider == null || _groupBannerProvider.IsDestroyed)
        {
            var slot = host.AddSlot("BannerAsset");
            slot.ActiveSelf.Value = false;
            _groupBannerProvider = slot.AttachComponent<Lumora.Core.Assets.ImageProvider>();
            if (_groupBannerMaterial != null && !_groupBannerMaterial.IsDestroyed)
                _groupBannerMaterial.BaseTexture.Target = _groupBannerProvider;
        }

        // a new picture shows the colour till its in, never the last groups picture
        ShowColourStrip();
        _cardBannerUrl = url;
        try
        {
            _groupBannerProvider.URL.Value = new Uri(url);
        }
        catch (UriFormatException)
        {
            _cardBannerUrl = string.Empty;
        }
    }

    private static bool IsGroupStaff(string? role)
        => role is "Moderator" or "Admin" or "Owner";

    // provider is built once and RETARGETED. replacing it per hash change leaves a dead asset component on the plate
    // for every group worn this session
    private void PointIconAt(string hash)
    {
        var host = _groupCard;
        if (host == null || host.IsDestroyed)
            return;

        string url = Nexus.Cloud.Cdn.ServiceConfig.Current.GetContentUrl(hash);
        if (_groupIconProvider != null && !_groupIconProvider.IsDestroyed
            && string.Equals(url, _cardIconUrl, StringComparison.Ordinal))
        {
            return;
        }

        if (_groupIconProvider == null || _groupIconProvider.IsDestroyed)
        {
            // own hidden child so the card layout never has to step over the provider
            var slot = host.AddSlot("IconAsset");
            slot.ActiveSelf.Value = false;
            _groupIconProvider = slot.AttachComponent<Lumora.Core.Assets.ImageProvider>();
            _groupIconProvider.GenerateMipmaps.Value = false;
            if (_groupIconMaterial != null && !_groupIconMaterial.IsDestroyed)
                _groupIconMaterial.BaseTexture.Target = _groupIconProvider;
        }

        _cardIconUrl = url;
        try
        {
            _groupIconProvider.URL.Value = new Uri(url);
        }
        catch (UriFormatException)
        {
            // a hash that doesn't make a URL draws nothing
            _cardIconUrl = string.Empty;
        }
    }

    // composited not a second quad, two alpha layers over the same pixels come out darker than the plate -xlinka
    private static color CompositeGroupFill(in color group)
    {
        var plate = NameplateTheme.PlateFill;
        if (group.a <= 0f)
            return plate;

        float source = GroupFillStrength * group.a;
        float outAlpha = source + plate.a * (1f - source);
        if (outAlpha <= 0f)
            return plate;
        float backing = plate.a * (1f - source);
        return new color(
            (group.r * source + plate.r * backing) / outAlpha,
            (group.g * source + plate.g * backing) / outAlpha,
            (group.b * source + plate.b * backing) / outAlpha,
            outAlpha);
    }

    private color InkFor(in color fill)
    {
        var plateInk = _equip != null && !_equip.IsDestroyed ? _equip.BadgeColor.Value : FallbackText;
        float fillLuma = Luminance(fill);
        return MathF.Abs(Luminance(color.White) - fillLuma) >= MathF.Abs(Luminance(plateInk) - fillLuma)
            ? color.White
            : plateInk;
    }

    private static float Luminance(in color value)
        => 0.2126f * value.r + 0.7152f * value.g + 0.0722f * value.b;

    // room the strip takes off the plates top edge. the badge row and status dot step over this, not the strip geometry
    private float GroupCardOffset => _cardActive ? _cardHeight + GroupCardGap + RowGap : 0f;

    // strip size follows only the plate height, same strip over every name. contents wait on the tags shaping like
    // the name does
    private void LayoutGroupCard(float panelWidth, float panelHeight)
    {
        var card = _groupCard;
        if (!_cardActive || card == null || card.IsDestroyed || _groupCardMesh == null || _groupCardMesh.IsDestroyed)
            return;

        // narrower than the plate under it, in a banner's shape, the shape kept within reason on a short name
        float height = panelHeight * BannerHeightRatio;
        float width = System.Math.Clamp(panelWidth * BannerWidthRatio, height * BannerMinAspect, height * BannerAspect);
        _cardHeight = height;

        float chipHeight = height * BannerChipHeightRatio;
        float icon = chipHeight * 0.72f;
        float dot = chipHeight * 0.3f;

        float tagWidth = 0f;
        if (_cardTagShown && _groupTag != null && !_groupTag.IsDestroyed)
        {
            // tag sized to the chip, a long one shrinks until it fits the strip beside the mark and dot
            // a size change reshapes so layout waits a frame for the new width
            float room = width - BannerChipInset * 2f - BannerChipPad * 2f
                - (_cardIconShown ? icon + GroupContentGap : 0f) - (_cardDotShown ? dot + GroupContentGap : 0f);
            float wanted = chipHeight * BannerTagScale;
            var shaped = _groupTag.RenderedSize;
            if (shaped.x <= 0f)
            {
                if (MathF.Abs(_groupTag.Size.Value - wanted) > wanted * 0.01f && _groupTag.Size.Value > wanted)
                    _groupTag.Size.Value = wanted;
                return;   // still shaping, next update lays it out
            }
            float size = _groupTag.Size.Value;
            float target = MathF.Min(wanted, size * room / shaped.x);
            if (MathF.Abs(size - target) > size * 0.01f)
            {
                _groupTag.Size.Value = target;
                _cardLaidOutFor = new float2(-1f, -1f);
                return;
            }
            tagWidth = shaped.x;
        }

        var signature = new float2(tagWidth + (_bannerWanted ? 1000f : 0f) + width * 10000f, panelHeight);
        if ((signature - _cardLaidOutFor).LengthSquared < 1e-8f)
            return;
        _cardLaidOutFor = signature;

        _groupCardMesh.Size.Value = new float2(width, height);
        _stripAspect = width / height;
        if (_bannerShown)
            FitBanner();
        _groupCardMesh.CornerRadius.Value = height * PanelRadiusRatio;
        _groupCardMesh.BottomCornerRadius.Value = height * PanelRadiusRatio;
        card.LocalPosition.Value = new float3(0f, panelHeight * 0.5f + GroupCardGap + height * 0.5f, 0f);
        if (_groupIconMesh != null && !_groupIconMesh.IsDestroyed)
        {
            _groupIconMesh.Size.Value = new float2(icon, icon);
            _groupIconMesh.CornerRadius.Value = icon * ChipRadiusRatio;
        }
        if (_groupDotMesh != null && !_groupDotMesh.IsDestroyed)
        {
            _groupDotMesh.Size.Value = new float2(dot, dot);
            _groupDotMesh.CornerRadius.Value = dot * 0.5f;
        }

        float content = 0f;
        if (_cardIconShown)
            content += icon;
        if (_cardTagShown)
            content += (content > 0f ? GroupContentGap : 0f) + tagWidth;
        if (_cardDotShown)
            content += (content > 0f ? GroupContentGap : 0f) + dot;

        float cursor;
        if (_bannerWanted)
        {
            float chipWidth = MathF.Min(content + BannerChipPad * 2f, width - BannerChipInset * 2f);
            float chipLeft = -width * 0.5f + BannerChipInset;
            if (_groupChipMesh != null && !_groupChipMesh.IsDestroyed)
            {
                _groupChipMesh.Size.Value = new float2(chipWidth, chipHeight);
                _groupChipMesh.CornerRadius.Value = chipHeight * PanelRadiusRatio;
            }
            if (_groupChipSlot != null && !_groupChipSlot.IsDestroyed)
                _groupChipSlot.LocalPosition.Value = new float3(chipLeft + chipWidth * 0.5f, 0f, StripChipDepth);
            cursor = chipLeft + BannerChipPad;
        }
        else
        {
            cursor = -content * 0.5f;
        }

        if (_cardIconShown && _groupIconSlot != null && !_groupIconSlot.IsDestroyed)
        {
            _groupIconSlot.LocalPosition.Value = new float3(cursor + icon * 0.5f, 0f, CardMarkDepth);
            cursor += icon + GroupContentGap;
        }
        if (_cardTagShown && _groupTag?.Slot != null && !_groupTag.Slot.IsDestroyed)
        {
            _groupTag.Slot.LocalPosition.Value = new float3(cursor + tagWidth * 0.5f, 0f, StripTextDepth);
            cursor += tagWidth + GroupContentGap;
        }
        if (_cardDotShown && _groupDotSlot != null && !_groupDotSlot.IsDestroyed)
            _groupDotSlot.LocalPosition.Value = new float3(cursor + dot * 0.5f, 0f, CardMarkDepth);
    }

    private static bool SameBadges(List<NameplateBadge> a, List<NameplateBadge> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!a[i].Equals(b[i]))
                return false;
        }
        return true;
    }

    // LAYOUT
    // RenderedSize fills during meshing, a frame or two after the text is set and again when the font atlas loads ffs

    private void MarkLayoutDirty() => _laidOutFor = new float2(-1f, -1f);

    private void Layout()
    {
        if (_label == null || _label.IsDestroyed || _plate == null || _plate.IsDestroyed)
            return;

        var size = _label.RenderedSize;
        if (size.x <= 0f || size.y <= 0f)
            return;

        float panelHeight = size.y + PanelPadY;

        // the card has its own guard, its width waits on TAG shaping which lands on a different frame than the names
        // an unmoved name is no reason to leave the card unplaced. staff tab waits on its word the same way
        LayoutGroupCard(MathF.Max(size.x, BadgeRowSpan()) + PanelPadX, panelHeight);
        LayoutStaffTab(panelHeight);

        if ((size - _laidOutFor).LengthSquared < 1e-8f)
            return;
        _laidOutFor = size;

        // CHIPS ABOVE, NAME INSIDE. the row is its own line on the plates top edge and the plate wraps the WIDER of
        // the two not the pair
        // a long name never shoves the chips sideways and a long chip row never stretches the name padding -xlinka
        float panelWidth = MathF.Max(size.x, BadgeRowSpan()) + PanelPadX;
        var panelSize = new float2(panelWidth, panelHeight);
        float radius = panelHeight * PanelRadiusRatio;
        if (_panelMesh != null && !_panelMesh.IsDestroyed)
        {
            _panelMesh.Size.Value = panelSize;
            _panelMesh.CornerRadius.Value = radius;
        }
        // same size and radius as the panel, the bands INNER outline is the panel outline so it hugs the edge at
        // any name width
        if (_rimMesh != null && !_rimMesh.IsDestroyed)
        {
            _rimMesh.Size.Value = panelSize;
            _rimMesh.CornerRadius.Value = radius;
        }

        if (_accentMesh != null && !_accentMesh.IsDestroyed && _accentSlot != null && !_accentSlot.IsDestroyed)
        {
            _accentMesh.Size.Value = new float2(MathF.Max(panelWidth * AccentWidthRatio, AccentHeight * 4f),
                AccentHeight);
            _accentSlot.LocalPosition.Value = new float3(0f,
                -panelHeight * 0.5f + AccentInset + AccentHeight * 0.5f, ChipDepth);
        }

        SpreadBadgeRow(panelHeight);
        var labelSlot = _label.Slot;
        if (labelSlot != null && !labelSlot.IsDestroyed)
            labelSlot.LocalPosition.Value = float3.Zero;

        var status = _plate.FindChild(StatusSlotName, recursive: false);
        if (status != null && !status.IsDestroyed)
        {
            status.ActiveSelf.Value = ShowStatus.Value;
            float statusX = -(panelWidth * 0.5f + StatusGap + StatusSize * 0.5f);
            status.LocalPosition.Value = new float3(statusX, GroupCardOffset, 0f);
        }

        var positioner = _plate.GetComponent<AboveUserHead>();
        if (positioner != null && !positioner.IsDestroyed)
            positioner.VerticalOffset.Value = HeightOffset.Value;
    }

    private void LayoutStaffTab(float panelHeight)
    {
        var tab = _staffTab;
        var word = _staffTabWord;
        if (tab == null || tab.IsDestroyed || !tab.ActiveSelf.Value || word == null || word.IsDestroyed
            || _staffTabMesh == null || _staffTabMesh.IsDestroyed)
        {
            return;
        }

        float height = MathF.Max(0.001f, TextSize.Value) * StaffTabHeightRatio;
        float wordSize = height * StaffTabTextRatio;
        if (word.Size.Value != wordSize)
        {
            word.Size.Value = wordSize;
            return;   // reshapes, next update lays it out
        }
        var shaped = word.RenderedSize;
        if (shaped.x <= 0f)
            return;

        var signature = new float2(shaped.x, panelHeight);
        if ((signature - _tabLaidOutFor).LengthSquared < 1e-8f)
            return;
        _tabLaidOutFor = signature;

        _staffTabMesh.Size.Value = new float2(shaped.x + height * StaffTabPadRatio, height);
        _staffTabMesh.CornerRadius.Value = height * 0.5f;
        tab.LocalPosition.Value = new float3(0f, -panelHeight * 0.5f, ChipDepth);
    }

    // row centred over the name, one RowGap off the plates top edge, steps over the group card when there is one
    // slot order is registry order, host role voice live by Order
    private void SpreadBadgeRow(float panelHeight)
    {
        if (_badgeRow == null || _badgeRow.IsDestroyed)
            return;

        float chip = ChipSize;
        _badgeRow.LocalPosition.Value = new float3(0f,
            panelHeight * 0.5f + GroupCardOffset + RowGap + chip * 0.5f, 0f);

        float left = BadgeRowSpan() * -0.5f;
        var children = _badgeRow.Children;
        for (int i = 0; i < children.Count; i++)
            children[i].LocalPosition.Value = new float3(left + chip * 0.5f + i * (chip + BadgeGap), 0f, 0f);
    }

    // measured off the chips actually BUILT not the registrys last list, the two can disagree for one update while
    // a rebuild is pending and the panel is sized off this
    private float BadgeRowSpan()
    {
        int count = _badgeRow == null || _badgeRow.IsDestroyed ? 0 : _badgeRow.Children.Count;
        return count > 0 ? count * ChipSize + (count - 1) * BadgeGap : 0f;
    }

    // TEARDOWN

    private void Unbind()
    {
        if (_user != null && !_user.IsDestroyed)
        {
            if (_userChanged != null)
            {
                _user.UserName.Changed -= _userChanged;
                _user.IsPresent.Changed -= _userChanged;
                _user.IsLive.Changed -= _userChanged;
                _user.Capture.Changed -= _userChanged;
                _user.AccountId.Changed -= _userChanged;
                _user.IsSupporter.Changed -= _userChanged;
                _user.SupporterColor.Changed -= _userChanged;
                _user.SupporterStyle.Changed -= _userChanged;
                _user.IsStaff.Changed -= _userChanged;
                _user.AccountKind.Changed -= _userChanged;
            }
            if (_groupChanged != null)
            {
                _user.GroupId.Changed -= _groupChanged;
                _user.GroupTag.Changed -= _groupChanged;
                _user.GroupName.Changed -= _groupChanged;
                _user.GroupIconHash.Changed -= _groupChanged;
                _user.GroupBannerHash.Changed -= _groupChanged;
                _user.GroupRole.Changed -= _groupChanged;
                _user.GroupColor.Changed -= _groupChanged;
            }
        }
        _userChanged = null;
        _groupChanged = null;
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
        _activity.Reset();
    }

    public override void OnDestroy()
    {
        Unbind();
        base.OnDestroy();
    }
}
