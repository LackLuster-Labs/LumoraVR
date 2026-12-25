// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.Avatar;

// the plate itself, panel, ring, name, bar, chips, group strip and picture, built once under a plate slot and drawn
// from a NameplateLook. the room's plates and the profile preview both go through here, one copy of the look
// every slot under the plate is local, nothing synced, nothing saved. writes only on transitions -xlinka
internal sealed class NameplateBody
{
    private const string PanelSlotName = "Panel";
    private const string RimSlotName = "Rim";
    private const string AccentSlotName = "Accent";
    private const string LabelSlotName = "Label";
    private const string BadgeRowSlotName = "Badges";
    private const string GroupCardSlotName = "GroupCard";
    private const string StaffTabSlotName = "StaffTab";
    private const string PictureSlotName = "Picture";
    private const string EffectSlotName = "Effect";
    private const string BadgeSlotPrefix = "badge_";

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
    // share of a badge's slot the mark takes. icon art goes to the edge of its square and a letter doesnt so they need
    // different numbers to look the same size. no chip round it any more so the icon takes most of the slot
    private const float BareIconScale = 0.88f;
    private const float GlyphScale = 0.74f;
    // two-letter marks like role chips step down so both letters fit the square
    private const float PairGlyphScale = 0.44f;
    private const float RowGap = Gap * 1.2f;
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
    private const float TagGapRatio = 0.22f;
    // extra plate height under the name for the tags, in tag heights
    private const float TagLiftRatio = 0.6f;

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
    private const float BannerAlpha = 0.86f;
    private const float BannerChipHeightRatio = 0.7f;
    private const float BannerChipPad = Gap * 0.7f;
    // the tag's size over the chip's height
    private const float BannerTagScale = 0.8f;
    private static readonly color BannerChipFill = new color(0.04f, 0.04f, 0.06f, 0.55f);

    // no box round the group any more, the strip runs wider than the plate and fades to nothing at both ends. the
    // marks stay inside the solid middle. long names cap the overhang so a 26 letter plate isnt a metre of strip
    private const float StripWidthRatio = 1.45f;
    private const float StripOverhang = 1.5f;
    private const float StripMinAspect = 3.6f;
    private const float StripFade = 0.22f;

    // THE PICTURE. sits half over the plates left edge, a hair taller than the plate, dark gap then the plates own
    // ring round it. the plate grows left by the half that sits inside -xlinka
    private const float PictureRatio = 1.02f;
    private const float PictureGapRatio = 0.04f;
    private const int PictureSegments = 12;
    private const float PictureDepth = ChipDepth;
    private const float PictureFaceDepth = 0.0005f;
    private const float InitialRatio = 0.44f;
    // the same caps the supporter dome uses so a picture loads once for both. a frame sheet packs every frame under
    // one cap, 256 leaves a frame 30ish px so sheets get 512 and no mips, mips bleed across the cells
    private const int PictureSize = 256;
    private const int SheetSize = 512;
    private const double SheetWaitSeconds = 5.0;
    private static readonly color PictureGapInk =
        new color(DashTheme.Panel.r, DashTheme.Panel.g, DashTheme.Panel.b, 0.96f);
    // how much of the name colour the initial's disc takes, same as the dash faces
    private const float DiscShare = 0.62f;
    private static readonly color[] DiscHues =
    {
        ActionColour.Of(ActionColour.Avatar), ActionColour.Of(ActionColour.Worlds), ActionColour.Of(ActionColour.Inventory),
        ActionColour.Of(ActionColour.Groups), ActionColour.Of(ActionColour.Messages), ActionColour.Of(ActionColour.Friends),
        ActionColour.Of(ActionColour.Camera),
    };

    // back to front inside one plate. every part sorts in the plate's own group so two plates never interleave, the
    // nearer draws whole over the farther. one shared depth for the group, so these orders are the only stacking
    // inside it -xlinka
    private const int EffectLayer = 0;
    private const int PanelLayer = 1;
    private const int StripChipLayer = 2;
    private const int StripMarkLayer = 3;
    private const int OnPanelLayer = 4;
    private const int InkLayer = 5;
    private const int PictureLayer = 6;
    private const int FaceLayer = 7;
    // plates move every frame, every part sending the plate's spot on each move is ~10 render calls a plate a frame.
    // plates stand 0.3 m and more apart so a spot up to 5 cm stale on both can't swap two of them -xlinka
    private const float SortSlack = 0.05f;

    // THE EFFECT. a quad behind the whole plate, a little over its top and well under it, wide enough for the picture.
    // drawn first so the glass, picture and name always sit over it -xlinka
    private const float EffectDepth = PanelDepth - 0.002f;
    private const float EffectAbove = 0.3f;
    private const float EffectBelow = 1.7f;
    private const float EffectSide = 0.35f;
    private const string AreaUniform = "area";
    private const string DiscUniform = "disc";

    private const string PictureUniform = "picture";
    private const string FitUniform = "fit";
    private const string SheetUniform = "sheet";

    // style word the accounts service sends for a tier with a moving name tag
    private const string AnimatedStyle = "Animated";

    internal enum PlateFrame { Plain, Tier, Staff, Animated }

    private readonly Slot _plate;
    private readonly NameplateTheme _theme;

    private readonly Meshes.RoundedQuadRingMesh _rimMesh;
    private readonly MeshRenderer _rimRenderer;
    private readonly Meshes.RoundedQuadMesh _panelMesh;
    private readonly MeshRenderer _panelRenderer;
    private readonly Slot _accentSlot;
    private readonly Meshes.RoundedQuadMesh _accentMesh;
    private readonly MeshRenderer _accentRenderer;
    // the tags under a staff or titled plate, STAFF first for paid staff, then each title. built as the look asks
    private readonly Slot _staffTab;
    private readonly List<TabPart> _tabParts = new();
    private sealed record TabPart(Slot Slot, Meshes.RoundedQuadMesh Mesh, MeshRenderer Renderer, TextRenderer Word);
    private readonly TextRenderer _label;
    private readonly Slot _badgeRow;

    private Slot _groupCard = null!;
    private NameplateStripMesh _groupCardMesh = null!;
    private MeshRenderer _groupCardRenderer = null!;
    private Slot _groupIconSlot = null!;
    private Meshes.RoundedQuadMesh _groupIconMesh = null!;
    private UnlitMaterial _groupIconMaterial = null!;
    private ImageProvider? _groupIconProvider;
    private TextRenderer _groupTag = null!;
    private Slot _groupDotSlot = null!;
    private Meshes.RoundedQuadMesh _groupDotMesh = null!;
    private Slot _groupChipSlot = null!;
    private Meshes.RoundedQuadMesh _groupChipMesh = null!;
    private UnlitMaterial _groupBannerMaterial = null!;
    private ImageProvider? _groupBannerProvider;

    private Slot _picture = null!;
    private Meshes.RoundedQuadRingMesh _pictureRim = null!;
    private MeshRenderer _pictureRimRenderer = null!;
    private NameplateDiscMesh _pictureBase = null!;
    private TextRenderer _initial = null!;
    private Slot _faceSlot = null!;
    private Meshes.RoundedQuadMesh _faceMesh = null!;
    private CustomShaderMaterial _faceMaterial = null!;
    private ImageProvider? _pictureProvider;
    private string _pictureUrl = string.Empty;
    private bool _pictureWanted;
    private bool _pictureShown;
    private TextureAsset? _firstLoad;
    private double _sheetAskedAt;
    private float _pictureDiameter;

    private Slot? _effect;
    private Meshes.QuadMesh? _effectMesh;
    private CustomShaderMaterial? _effectMaterial;
    private bool _effectOn;

    private readonly List<NameplateBadge> _drawn = new();
    private float _chipsBuiltFor = -1f;

    private NameplateLook _look;
    private bool _hasLook;
    private PlateFrame _frame;
    private float _textSize;
    private float _viewDistance;
    private bool _hovered;

    private bool _labelDirty = true;
    private bool _groupDirty = true;
    private float2 _laidOutFor = new float2(-1f, -1f);
    private float2 _tabLaidOutFor = new float2(-1f, -1f);
    private float2 _cardLaidOutFor = new float2(-1f, -1f);

    private bool _cardActive;
    private bool _cardIconShown;
    private bool _cardTagShown;
    private bool _cardDotShown;
    private string _cardIconUrl = string.Empty;
    private string _cardBannerUrl = string.Empty;
    private bool _bannerWanted;
    private bool _bannerShown;
    private float _cardHeight;
    private float _stripAspect = 3.2f;
    private float _stripSolid;
    private color _stripFill;

    public NameplateBody(Slot plate, NameplateTheme theme, float textSize)
    {
        _plate = plate;
        _theme = theme;
        _textSize = textSize;

        float startHeight = textSize + PanelPadY;

        var rim = plate.AddSlot(RimSlotName);
        rim.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _rimMesh = rim.AttachComponent<Meshes.RoundedQuadRingMesh>();
        _rimMesh.Size.Value = new float2(0.4f, startHeight);
        _rimMesh.CornerRadius.Value = startHeight * PanelRadiusRatio;
        _rimMesh.RimWidth.Value = RimWidth;
        _rimRenderer = AttachRenderer(rim, _rimMesh, theme.PlateMaterial, PanelLayer);

        var panel = plate.AddSlot(PanelSlotName);
        panel.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _panelMesh = panel.AttachComponent<Meshes.RoundedQuadMesh>();
        _panelMesh.Size.Value = new float2(0.4f, startHeight);
        _panelMesh.CornerRadius.Value = startHeight * PanelRadiusRatio;
        _panelRenderer = AttachRenderer(panel, _panelMesh, theme.PlateMaterial, PanelLayer);

        var accent = plate.AddSlot(AccentSlotName);
        accent.LocalPosition.Value = new float3(0f, 0f, ChipDepth);
        _accentSlot = accent;
        _accentMesh = accent.AttachComponent<Meshes.RoundedQuadMesh>();
        _accentMesh.Size.Value = new float2(AccentHeight * 4f, AccentHeight);
        _accentMesh.CornerRadius.Value = AccentHeight * 0.5f;
        _accentMesh.Color = NameplateTheme.Accent;
        // bar and tab sit on the glass, both see-through, so draw after it or from some angles the glass dims both
        _accentRenderer = AttachRenderer(accent, _accentMesh, theme.PlateMaterial, OnPanelLayer);

        var tab = plate.AddSlot(StaffTabSlotName);
        tab.LocalPosition.Value = new float3(0f, 0f, ChipDepth);
        tab.ActiveSelf.Value = false;
        _staffTab = tab;

        var label = plate.AddSlot(LabelSlotName);
        _label = label.AttachComponent<TextRenderer>();
        if (theme.Font != null)
            _label.Font.Target = theme.Font;
        _label.Size.Value = textSize;
        _label.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _label.VerticalAlign.Value = TextVerticalAlignment.Middle;
        // shader caps the shift at ~1.4 texels of a pixel-range-4 atlas, past that the ring swallows the glyph quad -xlinka
        _label.OutlineThickness.Value = 0.6f;
        _label.SetTransparencySort(_plate, InkLayer, SortSlack);

        _badgeRow = plate.AddSlot(BadgeRowSlotName);
        ComposeGroupCard(plate);
        ComposePicture(plate);
        ApplyPlateColors();
    }

    public TextRenderer Label => _label;

    public Meshes.RoundedQuadMesh Panel => _panelMesh;

    public IReadOnlyList<NameplateBadge> Badges => _drawn;

    public NameplateLook Look => _look;

    // plate face size in its own space, widest part across and panel height. the strip counts by its solid middle,
    // the faded ends are not face -xlinka
    public float2 FaceSize
    {
        get
        {
            if (_panelMesh.IsDestroyed)
                return float2.Zero;
            var panel = _panelMesh.Size.Value;
            float width = panel.x;
            if (_cardActive && !_groupCardMesh.IsDestroyed)
                width = MathF.Max(width, _stripSolid);
            return new float2(width, panel.y);
        }
    }

    // the picture circle in plate space, for presses
    public float2 PictureCentre
    {
        get
        {
            if (_picture.IsDestroyed)
                return float2.Zero;
            var at = _picture.LocalPosition.Value;
            return new float2(at.x, at.y);
        }
    }
    public float PictureRadius => _pictureDiameter * 0.5f;

    public float TextSize
    {
        get => _textSize;
        set
        {
            if (_textSize == value)
                return;
            _textSize = value;
            _labelDirty = true;
        }
    }

    // chip side off the name not fixed metres, so the row scales with the worlds TextSize instead of towering at
    // big sizes or rattling round at small ones
    private float ChipSize => MathF.Max(0.001f, _textSize) * ChipHeightRatio;

    // LOOK

    public void Apply(in NameplateLook look)
    {
        var before = _look;
        bool first = !_hasLook;
        _look = look;
        _hasLook = true;

        if (first || !string.Equals(before.Name, look.Name, StringComparison.Ordinal) || !before.NameInk.Equals(look.NameInk)
            || !before.NameOutline.Equals(look.NameOutline) || !before.SameFrame(look)
            || !before.OwnColour.Equals(look.OwnColour) || !string.Equals(before.Key, look.Key, StringComparison.Ordinal))
        {
            _labelDirty = true;
        }
        if (first || !before.Accent.Equals(look.Accent))
            _accentMesh.Color = look.Accent;
        if (first || !before.SameGroup(look))
            _groupDirty = true;
        if (first || !string.Equals(before.PictureHash, look.PictureHash, StringComparison.Ordinal)
            || before.PictureMoves != look.PictureMoves)
        {
            PointPictureAt(look.PictureHash, look.PictureMoves);
        }
        if (first || !string.Equals(before.Effect, look.Effect, StringComparison.Ordinal))
            ApplyEffect();
    }

    public void SetHovered(bool hovered)
    {
        if (_hovered == hovered)
            return;
        _hovered = hovered;
        ApplyPlateColors();
    }

    // metres past which the plate stops drawing, fades over a band before the cut so it doesnt pop. zero = any distance
    public void SetViewDistance(float distance)
    {
        _viewDistance = MathF.Max(0f, distance);
        ApplyViewDistance();
    }

    // per update while the plate shows. every step returns early once settled
    public void Update(double now)
    {
        if (_labelDirty)
        {
            _labelDirty = false;
            ApplyLabel();
        }
        if (_groupDirty)
        {
            _groupDirty = false;
            RebuildGroupCard();
        }
        TryShowBanner();
        TryShowPicture(now);
        Layout();
    }

    private void ApplyLabel()
    {
        if (_label.IsDestroyed)
            return;

        string name = string.IsNullOrEmpty(_look.Name) ? "User" : _look.Name;
        _label.Text.Value = Clip(name);
        _label.Size.Value = _textSize;
        _label.Color.Value = _look.NameInk;
        var outline = _look.NameOutline;
        _label.OutlineColor.Value = new colorHDR(outline.r, outline.g, outline.b, outline.a);

        ApplyFrame();
        ApplyInitial(name);
        MarkLayoutDirty();
    }

    private void ApplyFrame()
    {
        var frame = FrameOf(_look);
        bool moving = frame is PlateFrame.Staff or PlateFrame.Animated;
        string? first = StaffTitles.First(_look.Titles);
        var titled = first != null && !_theme.IsDestroyed ? _theme.Titled(first, StaffTitles.Second(_look.Titles)) : default;

        if (!_label.IsDestroyed)
        {
            float shimmer = moving ? 1f : 0f;
            if (_label.Shimmer.Value != shimmer)
                _label.Shimmer.Value = shimmer;
            if (moving)
            {
                var glint = frame switch
                {
                    PlateFrame.Staff when first != null => StaffTitleLook.Of(first).Glint,
                    PlateFrame.Staff => NameplateTheme.StaffGlint,
                    _ => TierGlint(_look),
                };
                if (!_label.ShimmerColor.Value.Equals(glint))
                    _label.ShimmerColor.Value = glint;
            }
        }

        if (!_theme.IsDestroyed)
        {
            IAssetProvider<MaterialAsset>? rimMaterial = frame switch
            {
                PlateFrame.Staff when first != null => titled.Rim,
                PlateFrame.Staff => _theme.StaffRimMaterial,
                PlateFrame.Animated => _theme.FlowRimMaterial,
                _ => _theme.PlateMaterial,
            };
            // the picture's ring is the plates ring carried round the circle, same material, colour and width
            SetMaterial(_rimRenderer, rimMaterial);
            SetMaterial(_pictureRimRenderer, rimMaterial);
            SetMaterial(_accentRenderer, frame switch
            {
                PlateFrame.Staff when first != null => titled.Accent,
                PlateFrame.Staff => _theme.StaffAccentMaterial,
                PlateFrame.Animated => _theme.FlowAccentMaterial,
                _ => _theme.PlateMaterial,
            });
            SetMaterial(_panelRenderer, frame switch
            {
                PlateFrame.Staff when first != null => titled.Panel,
                PlateFrame.Staff => _theme.StaffPanelMaterial,
                _ => _theme.PlateMaterial,
            });
        }

        float width = RimWidthOf(frame);
        if (!_rimMesh.IsDestroyed && _rimMesh.RimWidth.Value != width)
            _rimMesh.RimWidth.Value = width;
        if (!_pictureRim.IsDestroyed && _pictureRim.RimWidth.Value != width)
            _pictureRim.RimWidth.Value = width;
        // a ring on the plain material rides in the circle's own mesh, one draw. a moving one keeps its shader and slot
        bool ownRing = frame is PlateFrame.Staff or PlateFrame.Animated;
        if (_pictureRim.Slot != null && !_pictureRim.Slot.IsDestroyed && _pictureRim.Slot.ActiveSelf.Value != ownRing)
            _pictureRim.Slot.ActiveSelf.Value = ownRing;
        float merged = ownRing ? 0f : width;
        if (!_pictureBase.IsDestroyed && _pictureBase.Ring.Value != merged)
            _pictureBase.Ring.Value = merged;

        // staff and titled plates, the tags replace the bar
        bool staff = frame == PlateFrame.Staff;
        if (staff)
            DressTags();
        if (!_staffTab.IsDestroyed && _staffTab.ActiveSelf.Value != staff)
        {
            _staffTab.ActiveSelf.Value = staff;
            _tabLaidOutFor = new float2(-1f, -1f);
        }
        if (!_accentSlot.IsDestroyed && _accentSlot.ActiveSelf.Value == staff)
            _accentSlot.ActiveSelf.Value = !staff;

        // every time not only on a look change, an animated tiers ring wears the tier colour and that changes while
        // the look stays the same
        _frame = frame;
        ApplyPlateColors();
    }

    private static float RimWidthOf(PlateFrame frame) => frame switch
    {
        PlateFrame.Plain => RimWidth,
        PlateFrame.Tier => TierRimWidth,
        _ => StaffRimWidth,
    };

    internal static PlateFrame FrameOf(in NameplateLook look)
    {
        if (look.IsGuest)
            return PlateFrame.Plain;
        if (look.IsStaff || !string.IsNullOrEmpty(look.Titles))
            return PlateFrame.Staff;
        if (!look.IsSupporter)
            return PlateFrame.Plain;
        return string.Equals(look.SupporterStyle, AnimatedStyle, StringComparison.OrdinalIgnoreCase)
            ? PlateFrame.Animated
            : PlateFrame.Tier;
    }

    // tier colour lifted toward white so the glint reads as light crossing a name already in colour
    private static colorHDR TierGlint(in NameplateLook look)
    {
        var tier = TierColor(look);
        return new colorHDR(tier.r + (1f - tier.r) * 0.4f, tier.g + (1f - tier.g) * 0.4f, tier.b + (1f - tier.b) * 0.4f, 1f);
    }

    private static color TierColor(in NameplateLook look)
        => look.SupporterColor.a > 0f ? look.SupporterColor : NameplateTheme.SupporterAccent;

    private static void SetMaterial(MeshRenderer? renderer, IAssetProvider<MaterialAsset>? wanted)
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
        if (!_panelMesh.IsDestroyed)
            _panelMesh.Color = _hovered ? NameplateTheme.PlateHoverFill : NameplateTheme.PlateFill;
        var ring = _frame switch
        {
            PlateFrame.Staff when StaffTitles.First(_look.Titles) is { } title => StaffTitleLook.Of(title).Rim,
            PlateFrame.Staff => NameplateTheme.StaffRim,
            PlateFrame.Animated or PlateFrame.Tier => TierColor(_look),
            _ => _hovered ? NameplateTheme.PlateHoverEdge : NameplateTheme.PlateEdge,
        };
        if (!_rimMesh.IsDestroyed)
            _rimMesh.Color = ring;
        if (_pictureRim != null && !_pictureRim.IsDestroyed)
            _pictureRim.Color = ring;
        if (_pictureBase != null && !_pictureBase.IsDestroyed && !_pictureBase.RingColor.Value.Equals(ring))
            _pictureBase.RingColor.Value = ring;
    }

    private void ApplyViewDistance()
    {
        if (!_label.IsDestroyed)
            _label.MaxViewDistance.Value = _viewDistance;
        if (_initial != null && !_initial.IsDestroyed)
            _initial.MaxViewDistance.Value = _viewDistance;
        if (_groupTag != null && !_groupTag.IsDestroyed)
            _groupTag.MaxViewDistance.Value = _viewDistance;

        if (_plate.IsDestroyed)
            return;

        float margin = _viewDistance > 0f ? TextRenderer.ViewDistanceFadeMargin : 0f;
        foreach (var renderer in _plate.GetComponentsInChildren<MeshRenderer>())
        {
            if (renderer == null || renderer.IsDestroyed)
                continue;
            if (renderer.MaxViewDistance == _viewDistance && renderer.ViewDistanceFadeMargin == margin)
                continue;
            renderer.MaxViewDistance = _viewDistance;
            renderer.ViewDistanceFadeMargin = margin;
            renderer.MarkChangeDirty();
        }
    }

    private MeshRenderer AttachRenderer(Slot slot, Meshes.ProceduralMesh mesh, IAssetProvider<MaterialAsset>? material, int layer)
    {
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        if (material != null)
            renderer.Material.Target = material;
        // no shadows, a floating label shouldnt darken the floor and shadow passes are what nameplates cost in a full room
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        renderer.SortingOrder.Value = layer;
        renderer.TransparencySortSlack = SortSlack;
        renderer.TransparencySortRoot = _plate;
        return renderer;
    }

    // BADGES

    // chip geometry is baked at build so a TextSize change rebuilds the row even with the same badge SET
    // tracked as a number not by clearing the drawn list, the compare needs that list -xlinka
    public void SetBadges(List<NameplateBadge> wanted)
    {
        if (_badgeRow.IsDestroyed)
            return;

        float chip = ChipSize;
        if (SameBadges(wanted, _drawn) && MathF.Abs(chip - _chipsBuiltFor) < 1e-6f)
            return;
        _chipsBuiltFor = chip;

        _badgeRow.DestroyChildren();
        for (int i = 0; i < wanted.Count; i++)
            BuildBadge(_badgeRow, wanted[i]);

        _drawn.Clear();
        _drawn.AddRange(wanted);
        MarkLayoutDirty();
        ApplyViewDistance();
    }

    private void BuildBadge(Slot row, in NameplateBadge badge)
    {
        var slot = row.AddSlot(BadgeSlotPrefix + badge.Key);
        float size = ChipSize;

        if (!string.IsNullOrEmpty(badge.IconName))
        {
            // material is shared per icon kind across the world with no tint so the colour goes on the mesh corners. no
            // texture minted here. no chip under it, the quad is wider than the icon so the shader's halo has room
            var material = _theme.IconMaterial(badge.IconName);
            if (material == null)
                return;

            var iconSlot = slot.AddSlot("Icon");
            iconSlot.LocalPosition.Value = new float3(0f, 0f, IconDepth);
            var iconMesh = iconSlot.AttachComponent<Meshes.RoundedQuadMesh>();
            float quad = size * BareIconScale * NameplateTheme.BadgeSpan;
            iconMesh.Size.Value = new float2(quad, quad);
            iconMesh.CornerRadius.Value = 0f;
            iconMesh.Color = badge.Chip;
            AttachRenderer(iconSlot, iconMesh, material, OnPanelLayer);
            return;
        }

        if (string.IsNullOrEmpty(badge.Glyph))
            return;

        var glyphSlot = slot.AddSlot("Glyph");
        var glyph = glyphSlot.AttachComponent<TextRenderer>();
        if (_theme.Font != null)
            glyph.Font.Target = _theme.Font;
        // a lone letter like host H has to read across a room so its bold and as big as the slot allows. bare like the
        // icons, in the badge colour with a dark outline for the halo
        bool single = badge.Glyph.Length == 1;
        glyph.RichText.Value = single;
        glyph.Text.Value = single ? "<b>" + badge.Glyph + "</b>" : badge.Glyph;
        glyph.Size.Value = size * (single ? GlyphScale : PairGlyphScale);
        glyph.Color.Value = badge.Chip;
        glyph.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 0.75f);
        glyph.OutlineThickness.Value = 0.6f;
        glyph.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        glyph.VerticalAlign.Value = TextVerticalAlignment.Middle;
        glyph.MaxViewDistance.Value = _viewDistance;
        glyph.SetTransparencySort(_plate, InkLayer, SortSlack);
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

    // THE GROUP CARD

    // built once, shown or hidden per look. the icons asset provider has to survive a hash change, not be replaced -xlinka
    private void ComposeGroupCard(Slot plate)
    {
        var card = plate.AddSlot(GroupCardSlotName);
        card.LocalPosition.Value = new float3(0f, 0f, PanelDepth);
        _groupCardMesh = card.AttachComponent<NameplateStripMesh>();
        _groupCardMesh.Size.Value = new float2(GroupCardHeight * 3f, GroupCardHeight);
        _groupCardMesh.Fade.Value = StripFade;
        _groupCardRenderer = AttachRenderer(card, _groupCardMesh, _theme.PlateMaterial, PanelLayer);
        card.ActiveSelf.Value = false;
        _groupCard = card;

        // banner gets its own material like the icon, the plate material is shared by every plate in the world
        // swapped onto the strip once the picture loads. vertex colour on so the strip's fade fades the picture too
        var banner = card.AttachComponent<UnlitMaterial>();
        banner.BaseColor.Value = new colorHDR(1f, 1f, 1f, BannerAlpha);
        banner.UseVertexColor.Value = true;
        banner.BlendMode.Value = BlendMode.Alpha;
        banner.Culling.Value = Culling.None;
        _groupBannerMaterial = banner;

        var chip = card.AddSlot("Chip");
        chip.LocalPosition.Value = new float3(0f, 0f, StripChipDepth);
        _groupChipMesh = chip.AttachComponent<Meshes.RoundedQuadMesh>();
        AttachRenderer(chip, _groupChipMesh, _theme.PlateMaterial, StripChipLayer);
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
        var material = icon.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = colorHDR.White;
        material.UseVertexColor.Value = false;
        material.BlendMode.Value = BlendMode.Alpha;
        material.Culling.Value = Culling.None;
        _groupIconMaterial = material;
        AttachRenderer(icon, _groupIconMesh, material, StripMarkLayer);
        icon.ActiveSelf.Value = false;
        _groupIconSlot = icon;

        var tagSlot = card.AddSlot("Tag");
        _groupTag = tagSlot.AttachComponent<TextRenderer>();
        if (_theme.Font != null)
            _groupTag.Font.Target = _theme.Font;
        _groupTag.Size.Value = _textSize * GroupTagScale;
        _groupTag.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _groupTag.VerticalAlign.Value = TextVerticalAlignment.Middle;
        _groupTag.SetTransparencySort(_plate, InkLayer, SortSlack);
        tagSlot.ActiveSelf.Value = false;

        var dot = card.AddSlot("Dot");
        dot.LocalPosition.Value = new float3(0f, 0f, CardMarkDepth);
        _groupDotMesh = dot.AttachComponent<Meshes.RoundedQuadMesh>();
        _groupDotMesh.Size.Value = new float2(GroupDotSize, GroupDotSize);
        _groupDotMesh.CornerRadius.Value = GroupDotSize * 0.5f;
        AttachRenderer(dot, _groupDotMesh, _theme.PlateMaterial, StripMarkLayer);
        dot.ActiveSelf.Value = false;
        _groupDotSlot = dot;
    }

    private void RebuildGroupCard()
    {
        var card = _groupCard;
        if (card.IsDestroyed)
            return;

        string tag = _look.GroupTag ?? string.Empty;
        string iconHash = _look.GroupIconHash ?? string.Empty;
        string bannerHash = _look.GroupBannerHash ?? string.Empty;
        bool active = _look.HasGroup;

        if (active != _cardActive)
        {
            _cardActive = active;
            card.ActiveSelf.Value = active;
            // everything stacked over the plate steps over the strip, so relayout when the strip comes or goes
            MarkLayoutDirty();
        }
        if (!active)
            return;

        var groupColor = _look.GroupColor;
        _stripFill = CompositeGroupFill(groupColor);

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
        PaintStrip();
        if (!_groupChipSlot.IsDestroyed && _groupChipSlot.ActiveSelf.Value != banner)
            _groupChipSlot.ActiveSelf.Value = banner;

        bool showIcon = iconHash.Length > 0;
        if (showIcon)
            PointIconAt(iconHash);
        if (!_groupIconSlot.IsDestroyed && _groupIconSlot.ActiveSelf.Value != showIcon)
            _groupIconSlot.ActiveSelf.Value = showIcon;

        bool showTag = tag.Length > 0;
        if (!_groupTag.IsDestroyed)
        {
            if (showTag)
            {
                _groupTag.Text.Value = tag;
                // white on the dark chip over a picture, the plates own ink rule on a colour strip
                _groupTag.Color.Value = banner ? color.White : InkFor(_stripFill);
                _groupTag.MaxViewDistance.Value = _viewDistance;
            }
            if (_groupTag.Slot != null && _groupTag.Slot.ActiveSelf.Value != showTag)
                _groupTag.Slot.ActiveSelf.Value = showTag;
        }

        // quiet marker for a groups own staff, only inside that groups own world. no word or glyph on purpose,
        // it mustnt get confused with official staff, a dot in the group colour is as far as it goes -xlinka
        bool showDot = _look.GroupStaffDot;
        if (showDot && !_groupDotMesh.IsDestroyed)
            _groupDotMesh.Color = color.Lerp(groupColor.a > 0f ? groupColor : _stripFill, color.White, 0.5f);
        if (!_groupDotSlot.IsDestroyed && _groupDotSlot.ActiveSelf.Value != showDot)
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

    // the strip's vertex colour, the group fill for a colour strip and plain white under a picture so the banner keeps
    // its own colours. the alpha ramp is the mesh's either way
    private void PaintStrip()
    {
        if (_groupCardMesh.IsDestroyed)
            return;
        var wanted = _bannerShown ? color.White : _stripFill;
        if (!_groupCardMesh.Color.Value.Equals(wanted))
            _groupCardMesh.Color.Value = wanted;
    }

    // banner loads whenever. until then the strip shows the group colour, then the picture goes on cropped to cover the strip
    private void TryShowBanner()
    {
        if (!_bannerWanted || _bannerShown)
            return;
        var texture = _groupBannerProvider?.Asset;
        if (texture == null || texture.Width <= 0 || texture.Height <= 0
            || _groupBannerMaterial.IsDestroyed || _groupCardRenderer.IsDestroyed)
        {
            return;
        }

        FitBanner();
        _groupCardRenderer.Material.Target = _groupBannerMaterial;
        _bannerShown = true;
        PaintStrip();
    }

    // cover fit, picture fills the strip and overflow gets cut evenly from both ends
    private void FitBanner()
    {
        var texture = _groupBannerProvider?.Asset;
        if (texture == null || texture.Width <= 0 || texture.Height <= 0 || _groupBannerMaterial.IsDestroyed)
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
        if (!_groupCardRenderer.IsDestroyed && _theme.PlateMaterial != null)
            _groupCardRenderer.Material.Target = _theme.PlateMaterial;
        PaintStrip();
    }

    // retargeted like the icon's, never replaced
    private void PointBannerAt(string hash)
    {
        var host = _groupCard;
        if (host.IsDestroyed)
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
            _groupBannerProvider = slot.AttachComponent<ImageProvider>();
            if (!_groupBannerMaterial.IsDestroyed)
                _groupBannerMaterial.BaseTexture.Target = _groupBannerProvider;
            // our own hold on the picture. the strip only wears the banner material once it loads, and a material
            // nobody wears stays asleep after a strip that went away and came back, so it never loaded again
            host.AttachComponent<AssetHolder<TextureAsset>>().Asset.Target = _groupBannerProvider;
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

    // provider is built once and RETARGETED. replacing it per hash change leaves a dead asset component on the plate
    // for every group worn this session
    private void PointIconAt(string hash)
    {
        var host = _groupCard;
        if (host.IsDestroyed)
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
            _groupIconProvider = slot.AttachComponent<ImageProvider>();
            _groupIconProvider.GenerateMipmaps.Value = false;
            if (!_groupIconMaterial.IsDestroyed)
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
        var plateInk = _look.NameInk;
        float fillLuma = Luminance(fill);
        return MathF.Abs(Luminance(color.White) - fillLuma) >= MathF.Abs(Luminance(plateInk) - fillLuma)
            ? color.White
            : plateInk;
    }

    private static float Luminance(in color value)
        => 0.2126f * value.r + 0.7152f * value.g + 0.0722f * value.b;

    // room the strip takes off the plates top edge. the badge row steps over this, not the strip geometry
    private float GroupCardOffset => _cardActive ? _cardHeight + GroupCardGap + RowGap : 0f;

    // strip size follows the plate, wider than it with faded ends. contents wait on the tags shaping like the name does
    private void LayoutGroupCard(float panelWidth, float panelHeight)
    {
        var card = _groupCard;
        if (!_cardActive || card.IsDestroyed || _groupCardMesh.IsDestroyed)
            return;

        float height = panelHeight * BannerHeightRatio;
        float width = MathF.Max(MathF.Min(panelWidth * StripWidthRatio, panelWidth + height * StripOverhang * 2f),
            height * StripMinAspect);
        float solid = width * (1f - StripFade * 2f);
        _cardHeight = height;
        _stripSolid = solid;

        float chipHeight = height * BannerChipHeightRatio;
        float icon = chipHeight * 0.72f;
        float dot = chipHeight * 0.3f;

        float tagWidth = 0f;
        if (_cardTagShown && !_groupTag.IsDestroyed)
        {
            // tag sized to the chip, a long one shrinks until it fits the solid middle beside the mark and dot
            // a size change reshapes so layout waits a frame for the new width
            float room = solid - (_bannerWanted ? BannerChipPad * 2f : 0f)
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
            float target = MathF.Min(wanted, size * MathF.Max(room, 0.001f) / shaped.x);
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
        card.LocalPosition.Value = new float3(0f, panelHeight * 0.5f + GroupCardGap + height * 0.5f, 0f);
        if (!_groupIconMesh.IsDestroyed)
        {
            _groupIconMesh.Size.Value = new float2(icon, icon);
            _groupIconMesh.CornerRadius.Value = icon * ChipRadiusRatio;
        }
        if (!_groupDotMesh.IsDestroyed)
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

        // marks centred in the solid middle. over a banner the dark chip sits under them so the tag still reads
        float cursor = -content * 0.5f;
        if (_bannerWanted)
        {
            float chipWidth = MathF.Min(content + BannerChipPad * 2f, solid);
            if (!_groupChipMesh.IsDestroyed)
            {
                _groupChipMesh.Size.Value = new float2(chipWidth, chipHeight);
                _groupChipMesh.CornerRadius.Value = chipHeight * PanelRadiusRatio;
            }
            if (!_groupChipSlot.IsDestroyed)
                _groupChipSlot.LocalPosition.Value = new float3(0f, 0f, StripChipDepth);
        }

        if (_cardIconShown && !_groupIconSlot.IsDestroyed)
        {
            _groupIconSlot.LocalPosition.Value = new float3(cursor + icon * 0.5f, 0f, CardMarkDepth);
            cursor += icon + GroupContentGap;
        }
        if (_cardTagShown && _groupTag.Slot != null && !_groupTag.Slot.IsDestroyed)
        {
            _groupTag.Slot.LocalPosition.Value = new float3(cursor + tagWidth * 0.5f, 0f, StripTextDepth);
            cursor += tagWidth + GroupContentGap;
        }
        if (_cardDotShown && !_groupDotSlot.IsDestroyed)
            _groupDotSlot.LocalPosition.Value = new float3(cursor + dot * 0.5f, 0f, CardMarkDepth);
    }

    // THE PICTURE

    private void ComposePicture(Slot plate)
    {
        var picture = plate.AddSlot(PictureSlotName);
        picture.LocalPosition.Value = new float3(0f, 0f, PictureDepth);
        _picture = picture;

        // the initial's disc, a dark gap so the picture never touches the ring, and the plates ring carried round the
        // circle, all one mesh on the plate material
        var circle = picture.AddSlot("Base");
        _pictureBase = circle.AttachComponent<NameplateDiscMesh>();
        _pictureBase.GapColor.Value = PictureGapInk;
        AttachRenderer(circle, _pictureBase, _theme.PlateMaterial, PictureLayer);

        // the ring alone, only for the rings that move, staff and the animated tiers, their shader runs round it
        var rim = picture.AddSlot("Rim");
        _pictureRim = rim.AttachComponent<Meshes.RoundedQuadRingMesh>();
        _pictureRim.CornerSegments.Value = PictureSegments;
        _pictureRim.RimWidth.Value = RimWidth;
        _pictureRimRenderer = AttachRenderer(rim, _pictureRim, _theme.PlateMaterial, PictureLayer);
        rim.ActiveSelf.Value = false;

        var initial = picture.AddSlot("Initial");
        initial.LocalPosition.Value = new float3(0f, 0f, PictureFaceDepth);
        _initial = initial.AttachComponent<TextRenderer>();
        if (_theme.Font != null)
            _initial.Font.Target = _theme.Font;
        _initial.RichText.Value = true;
        _initial.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _initial.VerticalAlign.Value = TextVerticalAlignment.Middle;
        _initial.Color.Value = NameplateTheme.NameInk;
        _initial.OutlineThickness.Value = 0f;
        _initial.SetTransparencySort(_plate, FaceLayer, SortSlack);

        // own material per plate, the picture and its fit are this persons. the texture itself is shared, every plate
        // and the supporter dome asking for the same picture at the same cap get one decode
        var face = picture.AddSlot("Face");
        face.LocalPosition.Value = new float3(0f, 0f, PictureFaceDepth);
        _faceMesh = face.AttachComponent<Meshes.RoundedQuadMesh>();
        _faceMesh.CornerSegments.Value = PictureSegments;
        _faceMesh.Color = color.White;
        _faceMaterial = face.AttachComponent<CustomShaderMaterial>();
        _faceMaterial.ShaderPath.Value = NameplateTheme.PictureShader;
        _faceMaterial.BlendMode.Value = BlendMode.Alpha;
        _faceMaterial.Culling.Value = Culling.None;
        SetVec4(_faceMaterial, FitUniform, new float4(1f, 1f, 0f, 0f));
        SetVec4(_faceMaterial, SheetUniform, new float4(1f, 1f, 1f, 0f));
        AttachRenderer(face, _faceMesh, _faceMaterial, FaceLayer);
        face.ActiveSelf.Value = false;
        _faceSlot = face;
    }

    private void ApplyInitial(string name)
    {
        if (_initial.IsDestroyed || _pictureBase.IsDestroyed)
            return;
        _initial.Text.Value = "<b>" + PeopleFormat.Initials(name) + "</b>";
        var own = _look.OwnColour;
        var disc = own.a > 0f ? Mix(DashTheme.Panel, own, DiscShare) : HueOf(_look.Key ?? name);
        if (!_pictureBase.DiscColor.Value.Equals(disc))
            _pictureBase.DiscColor.Value = disc;
    }

    // same pick as the dash faces, so a person's letter sits on the same colour everywhere
    private static color HueOf(string key)
    {
        uint hash = 2166136261;
        for (int i = 0; i < key.Length; i++)
            hash = (hash ^ char.ToLowerInvariant(key[i])) * 16777619;
        return Mix(DashTheme.Panel, DiscHues[(int)(hash % (uint)DiscHues.Length)], DiscShare);
    }

    private static color Mix(in color ground, in color hue, float share)
        => new color(ground.r + (hue.r - ground.r) * share, ground.g + (hue.g - ground.g) * share,
            ground.b + (hue.b - ground.b) * share, 1f);

    // provider built once and retargeted. a new picture shows the letter till its in, never the last persons face
    private void PointPictureAt(string? hash, bool moves)
    {
        bool wanted = PeopleFormat.IsHash(hash);
        if (!wanted)
        {
            _pictureWanted = false;
            _pictureUrl = string.Empty;
            HidePicture();
            // let go of the old picture so its texture can unload
            if (_pictureProvider != null && !_pictureProvider.IsDestroyed && _pictureProvider.URL.Value != null)
                _pictureProvider.URL.Value = null!;
            return;
        }

        string url = Nexus.Cloud.Cdn.ServiceConfig.Current.GetContentUrl(hash!);
        bool same = _pictureProvider != null && !_pictureProvider.IsDestroyed
            && string.Equals(url, _pictureUrl, StringComparison.Ordinal);
        _pictureWanted = true;
        if (same)
        {
            // only the right to move changed, the shown sheet just changes its rate
            if (_pictureShown && _pictureProvider!.Asset is { } shown)
                FitPicture(shown);
            return;
        }

        if (_pictureProvider == null || _pictureProvider.IsDestroyed)
        {
            var slot = _picture.AddSlot("PictureAsset");
            slot.ActiveSelf.Value = false;
            _pictureProvider = slot.AttachComponent<ImageProvider>();
            Param(_faceMaterial, PictureUniform, ShaderUniformType.Texture2D).Texture.Target = _pictureProvider;
            // held here as well, the face only shows once the picture is in and a hidden face's material can sleep
            _picture.AttachComponent<AssetHolder<TextureAsset>>().Asset.Target = _pictureProvider;
        }

        HidePicture();
        _firstLoad = null;
        _pictureUrl = url;
        _pictureProvider.MaxSizeOverride.Value = PictureSize;
        _pictureProvider.GenerateMipmaps.Value = true;
        try
        {
            _pictureProvider.URL.Value = new Uri(url);
        }
        catch (UriFormatException)
        {
            _pictureUrl = string.Empty;
            _pictureWanted = false;
        }
    }

    private void HidePicture()
    {
        _pictureShown = false;
        if (!_faceSlot.IsDestroyed && _faceSlot.ActiveSelf.Value)
            _faceSlot.ActiveSelf.Value = false;
        if (_initial.Slot != null && !_initial.Slot.IsDestroyed && !_initial.Slot.ActiveSelf.Value)
            _initial.Slot.ActiveSelf.Value = true;
    }

    // a moving picture comes back as one sheet. the first load shows it has frames, then the sheet is asked for at its
    // own cap and the letter stays till that lands or the wait runs out
    private void TryShowPicture(double now)
    {
        if (!_pictureWanted || _pictureShown || _pictureProvider == null || _pictureProvider.IsDestroyed)
            return;
        var texture = _pictureProvider.Asset;
        if (texture == null || texture.Width <= 0 || texture.Height <= 0)
            return;
        if (texture.AnimationFrames > 1 && _firstLoad == null && _pictureProvider.MaxSizeOverride.Value != SheetSize)
        {
            _firstLoad = texture;
            _sheetAskedAt = now;
            _pictureProvider.GenerateMipmaps.Value = false;
            _pictureProvider.MaxSizeOverride.Value = SheetSize;
            return;
        }
        if (ReferenceEquals(texture, _firstLoad) && now - _sheetAskedAt < SheetWaitSeconds)
            return;

        FitPicture(texture);
        _pictureShown = true;
        if (!_faceSlot.IsDestroyed)
            _faceSlot.ActiveSelf.Value = true;
        if (_initial.Slot != null && !_initial.Slot.IsDestroyed)
            _initial.Slot.ActiveSelf.Value = false;
    }

    // cover fit on the frame, half a texel in from a sheet cell's edges so filtering never bleeds into the next one,
    // and the frame rate from the file's own frame times. the shader runs the frames, nothing here per frame
    private void FitPicture(TextureAsset texture)
    {
        if (_faceMaterial.IsDestroyed)
            return;
        int frames = System.Math.Max(1, texture.AnimationFrames);
        int columns = frames > 1 ? System.Math.Clamp(texture.AnimationColumns, 1, frames) : 1;
        int rows = (frames + columns - 1) / columns;
        float frameW = frames > 1 ? texture.FrameWidth : texture.Width;
        float frameH = frames > 1 ? texture.FrameHeight : texture.Height;
        float aspect = frameW / MathF.Max(frameH, 1f);
        var cover = aspect > 1f ? new float2(1f / aspect, 1f) : new float2(1f, aspect);
        var inset = frames > 1 ? new float2(0.5f / MathF.Max(frameW, 1f), 0.5f / MathF.Max(frameH, 1f)) : float2.Zero;
        var span = float2.One - inset * 2f;
        var scale = cover * span;
        var offset = inset + (float2.One - cover) * 0.5f * span;
        SetVec4(_faceMaterial, FitUniform, new float4(scale.x, scale.y, offset.x, offset.y));
        float rate = _look.PictureMoves ? FrameRate(texture, frames) : 0f;
        SetVec4(_faceMaterial, SheetUniform, new float4(columns, rows, frames, rate));
    }

    private static float FrameRate(TextureAsset texture, int frames)
    {
        if (frames <= 1)
            return 0f;
        long total = 0;
        if (texture.AnimationDurationsMs is { } durations)
        {
            foreach (int ms in durations)
                total += System.Math.Max(ms, 0);
        }
        if (total > 0)
            return frames * 1000f / total;
        return texture.AnimationFps > 0f ? texture.AnimationFps : 10f;
    }

    // the material's own copy of a value, added by name and type since a built-in shader brings no list of its own
    private static ShaderUniformParam Param(CustomShaderMaterial material, string name, ShaderUniformType type)
    {
        foreach (var param in material.Parameters)
        {
            if (param.Name.Value == name)
            {
                if (param.Type.Value != type)
                    param.Type.Value = type;
                return param;
            }
        }
        var added = material.Parameters.Add();
        added.Name.Value = name;
        added.Type.Value = type;
        return added;
    }

    private static void SetVec4(CustomShaderMaterial material, string name, in float4 value)
    {
        var param = Param(material, name, ShaderUniformType.Vec4);
        if (param.Value.Value != value)
            param.Value.Value = value;
    }

    // LAYOUT
    // RenderedSize fills during meshing, a frame or two after the text is set and again when the font atlas loads ffs

    private void MarkLayoutDirty() => _laidOutFor = new float2(-1f, -1f);

    // name to panel edge on the right, and on the left the inner half of the picture, its rings and the same gap
    private float RightRoom => PanelPadX * 0.5f;

    private float LeftRoom(float diameter)
        => diameter * 0.5f + diameter * PictureGapRatio + RimWidthOf(_frame) + PanelPadX * 0.5f;

    private void Layout()
    {
        if (_label.IsDestroyed || _plate.IsDestroyed)
            return;

        var size = _label.RenderedSize;
        if (size.x <= 0f || size.y <= 0f)
            return;

        // tags under a staff or titled plate get their own room under the name and widen the plate, none ever hangs
        // past an end. the name keeps the room above it and moves up by half the extra
        float tags = TagRowSpan();
        float lift = tags > 0f ? MathF.Max(0.001f, _textSize) * StaffTabHeightRatio * TagLiftRatio : 0f;
        float panelHeight = size.y + PanelPadY + lift;
        float diameter = panelHeight * PictureRatio;
        float left = LeftRoom(diameter);
        float right = RightRoom;
        // CHIPS ABOVE, NAME INSIDE. the row is its own line on the plates top edge and the plate wraps the WIDER of
        // the two not the pair
        // a long name never shoves the chips sideways and a long chip row never stretches the name padding -xlinka
        float panelWidth = MathF.Max(MathF.Max(size.x, tags) + left + right, BadgeRowSpan() + PanelPadX);

        // the card has its own guard, its width waits on TAG shaping which lands on a different frame than the names
        // an unmoved name is no reason to leave the card unplaced. staff tab waits on its word the same way
        LayoutGroupCard(panelWidth, panelHeight);
        // the name sits in what the picture leaves, the bar or the staff tab under it
        float nameX = (left - right) * 0.5f;
        LayoutStaffTab(panelHeight, nameX, size.x);

        var laid = new float2(size.x + tags * 1000f, size.y);
        if ((laid - _laidOutFor).LengthSquared < 1e-8f)
            return;
        _laidOutFor = laid;

        var panelSize = new float2(panelWidth, panelHeight);
        float radius = panelHeight * PanelRadiusRatio;
        if (!_panelMesh.IsDestroyed)
        {
            _panelMesh.Size.Value = panelSize;
            _panelMesh.CornerRadius.Value = radius;
        }
        // same size and radius as the panel, the bands INNER outline is the panel outline so it hugs the edge at
        // any name width
        if (!_rimMesh.IsDestroyed)
        {
            _rimMesh.Size.Value = panelSize;
            _rimMesh.CornerRadius.Value = radius;
        }

        if (!_accentMesh.IsDestroyed && !_accentSlot.IsDestroyed)
        {
            _accentMesh.Size.Value = new float2(MathF.Max((MathF.Max(size.x, BadgeRowSpan()) + PanelPadX) * AccentWidthRatio,
                AccentHeight * 4f), AccentHeight);
            _accentSlot.LocalPosition.Value = new float3(nameX,
                -panelHeight * 0.5f + AccentInset + AccentHeight * 0.5f, ChipDepth);
        }

        SpreadBadgeRow(panelHeight);
        var labelSlot = _label.Slot;
        if (labelSlot != null && !labelSlot.IsDestroyed)
            labelSlot.LocalPosition.Value = new float3(nameX, lift * 0.5f, 0f);

        LayoutPicture(panelWidth, diameter);
        LayoutEffect(panelWidth, panelHeight, diameter * 0.5f + diameter * PictureGapRatio + RimWidthOf(_frame));
    }

    // THE EFFECT

    // built the first time a plate wears one, then only switched. an id this build doesnt know shows nothing
    private void ApplyEffect()
    {
        bool snow = string.Equals(_look.Effect, Nexus.Cloud.Cdn.NameplateEffects.Snowfall, StringComparison.Ordinal);
        if (snow == _effectOn)
            return;
        _effectOn = snow;
        if (snow && (_effect == null || _effect.IsDestroyed))
        {
            var slot = _plate.AddSlot(EffectSlotName);
            slot.LocalPosition.Value = new float3(0f, 0f, EffectDepth);
            // off till the layout has given the shader its plate, so no frame draws flakes over the wrong outline
            slot.ActiveSelf.Value = false;
            _effectMesh = slot.AttachComponent<Meshes.QuadMesh>();
            _effectMaterial = slot.AttachComponent<CustomShaderMaterial>();
            _effectMaterial.ShaderPath.Value = NameplateTheme.SnowShader;
            _effectMaterial.BlendMode.Value = BlendMode.Alpha;
            _effectMaterial.Culling.Value = Culling.None;
            AttachRenderer(slot, _effectMesh, _effectMaterial, EffectLayer);
            _effect = slot;
            ApplyViewDistance();
        }
        if (!snow && _effect != null && !_effect.IsDestroyed && _effect.ActiveSelf.Value)
            _effect.ActiveSelf.Value = false;
        MarkLayoutDirty();
    }

    // the shader works in metres off the quad's own middle, so it gets the panel and the picture circle it must keep
    // clear of, and the name height it counts flakes in
    private void LayoutEffect(float panelWidth, float panelHeight, float pictureOuter)
    {
        if (!_effectOn || _effect == null || _effect.IsDestroyed || _effectMesh == null || _effectMaterial == null)
            return;
        float halfWidth = panelWidth * 0.5f + pictureOuter + panelHeight * EffectSide;
        float top = panelHeight * (0.5f + EffectAbove);
        float bottom = -panelHeight * (0.5f + EffectBelow);
        float middle = (top + bottom) * 0.5f;
        _effectMesh.Size.Value = new float2(halfWidth * 2f, top - bottom);
        _effect.LocalPosition.Value = new float3(0f, middle, EffectDepth);
        SetVec4(_effectMaterial, AreaUniform, new float4(panelWidth * 0.5f, panelHeight * 0.5f, panelHeight * PanelRadiusRatio, middle));
        SetVec4(_effectMaterial, DiscUniform, new float4(-panelWidth * 0.5f, 0f, pictureOuter, MathF.Max(0.001f, _textSize)));
        if (!_effect.ActiveSelf.Value)
            _effect.ActiveSelf.Value = true;
    }

    private void LayoutPicture(float panelWidth, float diameter)
    {
        if (_picture.IsDestroyed)
            return;
        _pictureDiameter = diameter;
        float gap = diameter * PictureGapRatio;
        _picture.LocalPosition.Value = new float3(-panelWidth * 0.5f, 0f, PictureDepth);

        var face = new float2(diameter, diameter);
        _faceMesh.Size.Value = face;
        _faceMesh.CornerRadius.Value = diameter * 0.5f;
        _pictureBase.Radius.Value = diameter * 0.5f;
        _pictureBase.Gap.Value = gap;
        var ring = face + new float2(gap * 2f, gap * 2f);
        _pictureRim.Size.Value = ring;
        _pictureRim.CornerRadius.Value = ring.x * 0.5f;
        if (!_initial.IsDestroyed)
            _initial.Size.Value = diameter * InitialRatio;
    }

    // the tab replaces the bar so it hangs where the bar sits, under the name, centred on the plates bottom edge as today
    // one tag per entry, built the first time a plate needs that many and only ever switched off after
    private void DressTags()
    {
        if (_staffTab.IsDestroyed)
            return;
        var wanted = new List<(string Word, color Fill, color Ink, IAssetProvider<MaterialAsset>? Material)>(StaffTitles.Most + 1);
        if (_look.IsStaff)
            wanted.Add((StaffWord.Resolve(), NameplateTheme.StaffTabFill, NameplateTheme.StaffTabInk, _theme.StaffAccentMaterial));
        foreach (var title in StaffTitles.Split(_look.Titles))
        {
            var paint = StaffTitleLook.Of(title);
            wanted.Add((StaffTitleLook.Tag(title), paint.Fill, paint.Ink, _theme.Titled(title, null).Accent));
        }
        while (_tabParts.Count < wanted.Count)
            _tabParts.Add(MakeTag(_tabParts.Count));
        for (int i = 0; i < _tabParts.Count; i++)
        {
            var part = _tabParts[i];
            bool used = i < wanted.Count;
            if (part.Slot.ActiveSelf.Value != used)
                part.Slot.ActiveSelf.Value = used;
            if (!used)
                continue;
            var (word, fill, ink, material) = wanted[i];
            part.Mesh.Color = fill;
            SetMaterial(part.Renderer, material);
            if (!part.Word.Color.Value.Equals(ink))
                part.Word.Color.Value = ink;
            if (part.Word.Text.Value != word)
                part.Word.Text.Value = word;
        }
        _tabLaidOutFor = new float2(-1f, -1f);
    }

    private TabPart MakeTag(int index)
    {
        var slot = _staffTab.AddSlot("Tag" + index);
        var mesh = slot.AttachComponent<Meshes.RoundedQuadMesh>();
        var renderer = AttachRenderer(slot, mesh, _theme.PlateMaterial, OnPanelLayer);
        var wordSlot = slot.AddSlot("Word");
        wordSlot.LocalPosition.Value = new float3(0f, 0f, IconDepth - ChipDepth);
        var word = wordSlot.AttachComponent<TextRenderer>();
        if (_theme.Font != null)
            word.Font.Target = _theme.Font;
        word.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        word.VerticalAlign.Value = TextVerticalAlignment.Middle;
        word.OutlineThickness.Value = 0f;
        word.SetTransparencySort(_plate, InkLayer, SortSlack);
        return new TabPart(slot, mesh, renderer, word);
    }

    private static readonly LocaleText StaffWord = "Nameplate.Staff".AsLocale("STAFF");

    // the row across, 0 with none or while a word is still shaping. Layout widens the plate to it so no tag hangs
    // past an end, a reshape moves the number and lays the plate out again
    private float TagRowSpan()
    {
        if (_staffTab.IsDestroyed || !_staffTab.ActiveSelf.Value)
            return 0f;
        float height = MathF.Max(0.001f, _textSize) * StaffTabHeightRatio;
        float wordSize = height * StaffTabTextRatio;
        float total = 0f;
        int shown = 0;
        foreach (var part in _tabParts)
        {
            if (!part.Slot.ActiveSelf.Value || part.Word.IsDestroyed)
                continue;
            if (part.Word.Size.Value != wordSize)
                part.Word.Size.Value = wordSize;
            float shaped = part.Word.RenderedSize.x;
            if (shaped <= 0f)
                return 0f;
            total += shaped + height * StaffTabPadRatio;
            shown++;
        }
        return shown == 0 ? 0f : total + height * TagGapRatio * (shown - 1);
    }

    // side by side, a small gap between, centred under the name like the one tag was. the plate is already as wide
    // as the row
    private void LayoutStaffTab(float panelHeight, float nameX, float nameWidth)
    {
        var tab = _staffTab;
        if (tab.IsDestroyed || !tab.ActiveSelf.Value)
            return;

        float height = MathF.Max(0.001f, _textSize) * StaffTabHeightRatio;
        float wordSize = height * StaffTabTextRatio;
        float gap = height * TagGapRatio;
        float total = 0f;
        int shown = 0;
        bool resized = false;
        foreach (var part in _tabParts)
        {
            if (!part.Slot.ActiveSelf.Value || part.Word.IsDestroyed)
                continue;
            if (part.Word.Size.Value != wordSize)
            {
                part.Word.Size.Value = wordSize;
                resized = true;
                continue;
            }
            float shaped = part.Word.RenderedSize.x;
            if (shaped <= 0f)
                return;
            total += shaped + height * StaffTabPadRatio;
            shown++;
        }
        if (resized || shown == 0)
            return;   // reshapes, next update lays it out
        total += gap * (shown - 1);

        var signature = new float2(total + nameX * 1000f + nameWidth * 1e6f, panelHeight);
        if ((signature - _tabLaidOutFor).LengthSquared < 1e-8f)
            return;
        _tabLaidOutFor = signature;

        tab.LocalPosition.Value = new float3(nameX, -panelHeight * 0.5f, ChipDepth);
        float x = -total * 0.5f;
        foreach (var part in _tabParts)
        {
            if (!part.Slot.ActiveSelf.Value)
                continue;
            float width = part.Word.RenderedSize.x + height * StaffTabPadRatio;
            part.Mesh.Size.Value = new float2(width, height);
            part.Mesh.CornerRadius.Value = height * 0.5f;
            part.Slot.LocalPosition.Value = new float3(x + width * 0.5f, 0f, 0f);
            x += width + gap;
        }
    }

    // row centred over the plate, one RowGap off the plates top edge, steps over the group card when there is one
    // slot order is registry order, host role voice live by Order
    private void SpreadBadgeRow(float panelHeight)
    {
        if (_badgeRow.IsDestroyed)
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
        int count = _badgeRow.IsDestroyed ? 0 : _badgeRow.Children.Count;
        return count > 0 ? count * ChipSize + (count - 1) * BadgeGap : 0f;
    }
}
