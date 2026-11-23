// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.UI;

[ComponentCategory("UI")]
public class PanelShell : UIComponent
{
    public readonly Sync<string> Title;
    public readonly Sync<float2> Size;
    public readonly Sync<bool> AllowGrab;
    public readonly Sync<bool> Scalable;
    public readonly Sync<bool> ShowHeader;
    public readonly Sync<float> HeaderHeight;
    public readonly Sync<float> Padding;
    public readonly Sync<float> TitleTextSize;
    public readonly Sync<float> CloseButtonPadding;
    public readonly Sync<bool> ShowCloseButton;
    public readonly Sync<color> BackgroundColor;
    public readonly Sync<color> HeaderColor;
    public readonly Sync<color> HeaderSeparatorColor;
    public readonly Sync<color> BorderColor;
    public readonly Sync<color> TextColor;
    public readonly Sync<color> CloseButtonColor;
    public readonly Sync<color> CloseButtonHighlightColor;
    public readonly Sync<color> CloseButtonPressedColor;
    public readonly Sync<color> CloseButtonDisabledColor;
    public readonly Sync<color> CloseIconColor;
    public readonly AssetRef<FontSet> Font;
    // kept for serialized panels, corners come from CornerRadius -xlinka
    public readonly AssetRef<TextureAsset> RoundedSprite;
    public readonly Sync<float> CornerRadius;

    private bool _built;
    private Grabbable? _grabbable;
    private RectTransform? _rootRect;
    private RoundedPanel? _background;
    private Slot? _canvasSlot;
    private RectTransform? _canvasRect;
    private RoundedQuadMesh? _glassMesh;
    private Slot? _glassSlot;
    private const float GlassMargin = 12f;
    private const float GlassDepth = 6f;
    // panel units, about a centimetre at usual scale. clear of the face so a fingertip meets the canvas first -xlinka
    private const float GrabVolumeGap = 2f;
    private const float GrabVolumeDepth = 12f;
    // over world panels, under the radial menu's 10000
    private const int OverWorldSortingOrder = 9000;
    // below a prop's default so a grip with both in reach takes the prop
    private const int PanelGrabPriority = -1;
    private Slot? _grabVolumeSlot;
    private BoxCollider? _grabVolume;
    // glass draws GlassMargin past the canvas, this stops the beam on that rim like the backing does on the face
    // first under the canvas so everything after it still takes the pointer inside the face
    private Slot? _rimSlot;
    private RectTransform? _rimRect;
    // nested chunks pack into the top of one render priority band, more surfaces reach further down
    // title bar items sit under the header background without a reserved band above it -xlinka
    private const int HeaderChunkOverlayLevel = 3;
    private Slot? _headerSlot;
    private RectTransform? _headerRect;
    private RoundedPanel? _headerPanel;
    private InteractionElement? _headerGrabSurface;
    private Slot? _separatorSlot;
    private RectTransform? _separatorRect;
    private Image? _separatorImage;
    private Slot? _titleSlot;
    private RectTransform? _titleRect;
    private Text? _titleText;
    private Slot? _headerContentSlot;
    private RectTransform? _headerContentRect;
    private Slot? _closeSlot;
    private RectTransform? _closeRect;
    private Button? _closeButton;
    private Image? _closeImage;
    private ColorDriver? _closeColorDriver;
    private Text? _closeText;
    private Slot? _contentSlot;
    private RectTransform? _contentRect;

    public event Action<PanelShell>? CloseRequested;

    public Slot? HeaderSlot
    {
        get
        {
            EnsureBuilt();
            return _headerSlot;
        }
    }

    // a table line as the title, each machine shows its own language. in a shared world Title keeps the English so
    // the copy into the title text on every peer agrees, binding Title there would have each peer write its own words
    // into a synced field. userspace is this machine only so Title itself follows the language -xlinka
    public void SetTitle(in Lumora.Core.Localization.LocaleText title)
    {
        if (!LocaleTextRegistry.SharesWorld(Title))
        {
            LocaleTextRegistry.Bind(Title, in title);
            return;
        }
        Title.Value = Lumora.Core.Localization.LocaleManager.ResolveEnglish(in title);
        EnsureBuilt();
        if (_titleText != null && !_titleText.IsDestroyed)
            LocaleTextRegistry.Bind(_titleText, in title);
    }

    public Slot? ContentSlot
    {
        get
        {
            EnsureBuilt();
            return _contentSlot;
        }
    }

    public PanelShell()
    {
        Title = new Sync<string>(this, string.Empty);
        Size = new Sync<float2>(this, new float2(640f, 420f));
        AllowGrab = new Sync<bool>(this, true);
        Scalable = new Sync<bool>(this, true);
        ShowHeader = new Sync<bool>(this, true);
        HeaderHeight = new Sync<float>(this, 52f);
        Padding = new Sync<float>(this, 8f);
        TitleTextSize = new Sync<float>(this, DashTheme.FontTitle);
        CloseButtonPadding = new Sync<float>(this, 5f);
        ShowCloseButton = new Sync<bool>(this, true);
        BackgroundColor = new Sync<color>(this, DashTheme.GlassBackdrop);
        HeaderColor = new Sync<color>(this, DashTheme.Surface);
        HeaderSeparatorColor = new Sync<color>(this, DashTheme.Divider);
        BorderColor = new Sync<color>(this, DashTheme.OutlineStrong);
        TextColor = new Sync<color>(this, DashTheme.Text);
        CloseButtonColor = new Sync<color>(this, DashTheme.Field);
        CloseButtonHighlightColor = new Sync<color>(this, DashTheme.Negative);
        CloseButtonPressedColor = new Sync<color>(this, DashTheme.SurfacePressed);
        CloseButtonDisabledColor = new Sync<color>(this, DashTheme.Surface);
        CloseIconColor = new Sync<color>(this, DashTheme.Text);
        Font = new AssetRef<FontSet>(this);
        RoundedSprite = new AssetRef<TextureAsset>(this);
        CornerRadius = new Sync<float>(this, DashTheme.RadiusPanel);
    }

    // lazy build so callers can set fields right after AttachComponent -xlinka
    public override void OnStart()
    {
        base.OnStart();
        EnsureBuilt();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_built)
        {
            EnsureBuilt();
        }
        else if (_closeSlot == null && ShowCloseButton.Value)
        {
            EnsureCloseButton();
            if (_closeSlot != null)
                UpdateVisualState();
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        UpdateVisualState();
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        // children serialize but the cached part refs and _built dont
        // reconnect once the subtree is loaded, deferred, or title/colour updates no-op on _built
        control.OnLoaded(EnsureBuilt);
    }

    public Slot EnsureHeaderContent()
    {
        EnsureBuilt();
        if (_headerContentSlot == null || _headerContentSlot.IsDestroyed)
        {
            _headerContentSlot = _headerSlot!.FindChildOrAdd("HeaderContent");
            _headerContentRect = _headerContentSlot.GetOrAttachComponent<RectTransform>();
            _headerContentSlot.GetOrAttachComponent<GraphicChunkRoot>();
        }
        UpdateVisualState();
        return _headerContentSlot;
    }

    // level is local not synced, each peer sets it from the visual refresh at start and every change
    // an already built chunk keeps its old band till re-meshed, hence the dirty
    private void LiftHeaderChunks()
    {
        LiftChunk(_titleSlot);
        LiftChunk(_closeSlot);
        LiftChunk(_headerContentSlot);
    }

    private static void LiftChunk(Slot? slot)
    {
        var chunk = slot != null && !slot.IsDestroyed ? slot.GetComponent<GraphicChunkRoot>() : null;
        if (chunk == null || chunk.OverlayLevel == HeaderChunkOverlayLevel)
            return;
        chunk.OverlayLevel = HeaderChunkOverlayLevel;
        slot!.GetComponent<RectTransform>()?.MarkChangeDirty();
    }

    public UIBuilder CreateContentBuilder()
    {
        EnsureBuilt();
        return new UIBuilder(_contentSlot!).Font(Font.Target).TextColor(TextColor.Value)
            .BackgroundColor(DashTheme.Field).CornerRadius(DashTheme.RadiusControl);
    }

    public void RebuildContent(Action<UIBuilder> build)
    {
        EnsureBuilt();
        if (_contentSlot == null) return;
        ClearContent();
        build(CreateContentBuilder());
    }

    public void ClearContent()
    {
        if (_contentSlot == null) return;
        DestroyChildren(_contentSlot);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.IsPanel = true;
    }

    // nothing nearer covers it or steals the beam. call on a local panel right after attach, before the canvas first
    // builds
    // no glass, it would draw in the world cut by whatever is in front
    public void DrawOverWorld()
    {
        EnsureBuilt();
        var canvas = _canvasSlot!.GetComponent<Canvas>()!;
        canvas.Overlay.Value = true;
        canvas.SortingOrder.Value = OverWorldSortingOrder;
        canvas.TakesBeamFirst = true;
        Slot.GetComponent<UIUnlitMaterial>()!.ZTest.Value = Lumora.Core.Assets.ZTest.Always;
        _glassSlot!.ActiveSelf.Value = false;
        BackgroundColor.Value = DashTheme.Panel;
    }

    public void Close()
    {
        CloseRequested?.Invoke(this);
        Slot.Destroy();
    }

    // duplicable action, not a closure, so a cloned panel's close destroys the clone
    [SyncMethod]
    public void OnClosePressed(Button button, UIInteractionContext context)
    {
        Close();
    }

    private void EnsureBuilt()
    {
        if (_built) return;
        if (!IsMintedHere && !PartsArrived())
            return;
        _built = true;

        // find or create, after a load these reconnect to deserialized children instead of duplicating
        _rootRect = RectTransform ?? Slot.GetOrAttachComponent<RectTransform>();
        _grabbable = Slot.GetComponent<Grabbable>();
        if (_grabbable == null)
        {
            _grabbable = Slot.AttachComponent<Grabbable>();
            _grabbable.GrabPriority.Value = PanelGrabPriority;
        }
        // panels saved before the grab volume still carry priority 0, which ties with props
        else if (World?.IsAuthority == true && _grabbable.GrabPriority.Value == 0)
        {
            _grabbable.GrabPriority.Value = PanelGrabPriority;
        }
        if (Font.Target == null && IsMintedHere)
        {
            var theme = Slot.GetComponentInParent<UITheme>() ?? Slot.GetOrAttachComponent<UITheme>();
            SetTarget(Font, theme.ThemeFont);
        }

        // glass mesh and canvas share a parent so grab/scale moves both, canvas layout and batching never take over
        // the glass -xlinka
        var canvasSlot = Slot.FindChildOrAdd("PanelCanvas");
        _canvasSlot = canvasSlot;
        _canvasRect = canvasSlot.GetOrAttachComponent<RectTransform>();
        canvasSlot.GetOrAttachComponent<Canvas>();
        _background = canvasSlot.GetOrAttachComponent<RoundedPanel>();

        // reconnect saved shells, retire the sprite backing, keep content -xlinka
        Slot.GetComponent<Canvas>()?.Destroy();
        Slot.GetComponent<Image>()?.Destroy();
        var oldHeader = Slot.FindChild("Header", recursive: false);
        oldHeader?.SetParent(canvasSlot, preserveGlobalTransform: false);
        var oldContent = Slot.FindChild("Content", recursive: false);
        oldContent?.SetParent(canvasSlot, preserveGlobalTransform: false);

        // keeps two sided backing and depth occlusion, RoundedPanel's border ring sits beside the fill so no depth
        // fight
        // other controls stay on the one sided canvas material, on the texts side
        var backing = Slot.GetOrAttachComponent<UIUnlitMaterial>();
        backing.ZWrite.Value = Lumora.Core.Assets.ZWrite.On;
        SetTarget(_background.Material, backing);

        _glassSlot = Slot.AddLocalSlot("PanelGlass");
        _glassSlot.LocalPosition.Value = new float3(0f, 0f, -GlassDepth);
        _glassMesh = _glassSlot.AttachComponent<RoundedQuadMesh>();
        _glassMesh.CornerSegments.Value = 8;
        _glassMesh.DualSided.Value = false;
        var glassRenderer = _glassSlot.AttachComponent<MeshRenderer>();
        glassRenderer.Mesh.Target = _glassMesh;
        var glassMaterial = DashGlass.Attach(_glassSlot);
        // glass draws before the canvas backdrop at root priority -1
        glassMaterial.RenderQueue.Value = 2872;
        glassRenderer.Material.Target = glassMaterial;
        glassRenderer.ShadowCastMode.Value = ShadowCastMode.Off;

        _grabVolumeSlot = Slot.AddLocalSlot("PanelGrabVolume");
        _grabVolume = _grabVolumeSlot.AttachComponent<BoxCollider>();
        _grabVolume.Type.Value = Lumora.Core.Physics.ColliderType.Trigger;
        _grabVolume.IgnoreRaycasts.Value = true;
        _grabVolume.CharacterCollider.Value = false;
        _grabVolume.Offset.Value = new float3(0f, 0f, -(GrabVolumeGap + GrabVolumeDepth * 0.5f));

        _rimSlot = canvasSlot.FindChildOrAdd("Rim");
        _rimRect = _rimSlot.GetOrAttachComponent<RectTransform>();
        _rimSlot.GetOrAttachComponent<InteractionBlock>();
        if (IsMintedHere && canvasSlot.Children.Count > 0 && !ReferenceEquals(canvasSlot.Children[0], _rimSlot))
            canvasSlot.MoveChildToIndex(_rimSlot, 0);

        _headerSlot = canvasSlot.FindChildOrAdd("Header");
        _headerRect = _headerSlot.GetOrAttachComponent<RectTransform>();
        _headerSlot.GetComponent<Image>()?.Destroy();
        _headerSlot.GetOrAttachComponent<GraphicChunkRoot>();
        _headerPanel = _headerSlot.GetOrAttachComponent<RoundedPanel>();
        _headerGrabSurface = _headerSlot.GetOrAttachComponent<InteractionElement>();

        var titleSlot = _headerSlot.FindChildOrAdd("Title");
        _titleSlot = titleSlot;
        _titleRect = titleSlot.GetOrAttachComponent<RectTransform>();
        _titleText = titleSlot.GetOrAttachComponent<Text>();
        titleSlot.GetOrAttachComponent<GraphicChunkRoot>();

        _headerContentSlot = _headerSlot.FindChild("HeaderContent", recursive: false);
        _headerContentRect = _headerContentSlot?.GetComponent<RectTransform>();

        _separatorSlot = _headerSlot.FindChildOrAdd("Separator");
        _separatorRect = _separatorSlot.GetOrAttachComponent<RectTransform>();
        _separatorImage = _separatorSlot.GetOrAttachComponent<Image>();

        _contentSlot = canvasSlot.FindChildOrAdd("Content");
        _contentRect = _contentSlot.GetOrAttachComponent<RectTransform>();
        _contentSlot.GetOrAttachComponent<GraphicChunkRoot>();

        UpdateVisualState();
    }

    // only the panels maker builds parts. a mid update spawn goes out a frame before the maker starts it and peers
    // starting in that gap stack duplicate shells each with its own rows, ffs. other peers wait for all parts -xlinka
    private bool PartsArrived()
    {
        var canvas = Slot.FindChild("PanelCanvas", recursive: false);
        var rim = canvas?.FindChild("Rim", recursive: false);
        var header = canvas?.FindChild("Header", recursive: false);
        var title = header?.FindChild("Title", recursive: false);
        var separator = header?.FindChild("Separator", recursive: false);
        var content = canvas?.FindChild("Content", recursive: false);
        return Slot.GetComponent<RectTransform>() != null && Slot.GetComponent<Grabbable>() != null
            && Slot.GetComponent<UIUnlitMaterial>() != null
            && canvas?.GetComponent<RectTransform>() != null && canvas.GetComponent<Canvas>() != null && canvas.GetComponent<RoundedPanel>() != null
            && rim?.GetComponent<RectTransform>() != null && rim.GetComponent<InteractionBlock>() != null
            && header?.GetComponent<RectTransform>() != null && header.GetComponent<GraphicChunkRoot>() != null
            && header.GetComponent<RoundedPanel>() != null && header.GetComponent<InteractionElement>() != null
            && title?.GetComponent<RectTransform>() != null && title.GetComponent<Text>() != null && title.GetComponent<GraphicChunkRoot>() != null
            && separator?.GetComponent<RectTransform>() != null && separator.GetComponent<Image>() != null
            && content?.GetComponent<RectTransform>() != null && content.GetComponent<GraphicChunkRoot>() != null;
    }

    private void UpdateVisualState()
    {
        if (!_built)
        {
            return;
        }

        _rootRect ??= RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        SetCenteredRect(_rootRect, Size.Value);
        // canvas space pinned top-left, slot shifted so the panel centres. centred space moves every rect on resize
        // full re-mesh, old meshes drawn half a resize off. bottom-right resize leaves baked meshes in place -xlinka
        if (_canvasRect != null && !_canvasRect.IsDestroyed)
        {
            Set(_canvasRect.AnchorMin, new float2(0.5f, 0.5f));
            Set(_canvasRect.AnchorMax, new float2(0.5f, 0.5f));
            Set(_canvasRect.OffsetMin, new float2(0f, -Size.Value.y));
            Set(_canvasRect.OffsetMax, new float2(Size.Value.x, 0f));
        }
        if (_canvasSlot != null && !_canvasSlot.IsDestroyed)
            Set(_canvasSlot.LocalPosition, new float3(Size.Value.x * -0.5f, Size.Value.y * 0.5f, 0f));
        if (_glassMesh != null && !_glassMesh.IsDestroyed)
        {
            Set(_glassMesh.Size, Size.Value + new float2(GlassMargin * 2f, GlassMargin * 2f));
            Set(_glassMesh.CornerRadius, MathF.Max(0f, CornerRadius.Value) + GlassMargin);
        }
        float headerSize = MathF.Max(0f, HeaderHeight.Value);
        float headerHeight = ShowHeader.Value ? headerSize : 0f;
        bool canGrab = AllowGrab.Value;

        if (_grabVolume != null && !_grabVolume.IsDestroyed)
        {
            Set(_grabVolume.Size, new float3(Size.Value.x + GlassMargin * 2f, Size.Value.y + GlassMargin * 2f, GrabVolumeDepth));
            Set(_grabVolume.Enabled, canGrab);
        }
        if (_rimRect != null && !_rimRect.IsDestroyed)
            Stretch(_rimRect, new float2(-GlassMargin, -GlassMargin), new float2(GlassMargin, GlassMargin));

        if (_grabbable != null && !_grabbable.IsDestroyed)
        {
            Set(_grabbable.AllowGrab, canGrab);
            Set(_grabbable.Scalable, Scalable.Value);
        }

        if (_background != null && !_background.IsDestroyed)
        {
            Set(_background.Color, BackgroundColor.Value);
            Set(_background.OutlineColor, BorderColor.Value);
            Set(_background.OutlineThickness, DashTheme.OutlineWidth);
            Set(_background.CornerRadius, CornerRadius.Value);
        }

        if (_headerSlot != null && !_headerSlot.IsDestroyed)
        {
            Set(_headerSlot.ActiveSelf, ShowHeader.Value);
        }

        if (_headerGrabSurface != null && !_headerGrabSurface.IsDestroyed)
        {
            Set(_headerGrabSurface.Interactable, canGrab);
        }

        if (_headerRect != null && !_headerRect.IsDestroyed)
        {
            Set(_headerRect.AnchorMin, new float2(0f, 1f));
            Set(_headerRect.AnchorMax, new float2(1f, 1f));
            Set(_headerRect.OffsetMin, new float2(Padding.Value, -headerSize));
            Set(_headerRect.OffsetMax, new float2(-Padding.Value, -Padding.Value));
        }

        if (_headerPanel != null && !_headerPanel.IsDestroyed)
        {
            Set(_headerPanel.Color, HeaderColor.Value);
            Set(_headerPanel.CornerRadius, MathF.Min(CornerRadius.Value, DashTheme.RadiusControl));
            Set(_headerPanel.OutlineColor, BorderColor.Value);
            Set(_headerPanel.OutlineThickness, DashTheme.OutlineWidth);
        }

        if (_separatorRect != null && !_separatorRect.IsDestroyed)
        {
            Set(_separatorRect.AnchorMin, new float2(0f, 0f));
            Set(_separatorRect.AnchorMax, new float2(1f, 0f));
            Set(_separatorRect.OffsetMin, new float2(DashTheme.RadiusControl, -4f));
            Set(_separatorRect.OffsetMax, new float2(-DashTheme.RadiusControl, -3f));
        }

        if (_separatorImage != null && !_separatorImage.IsDestroyed)
        {
            Set(_separatorImage.Tint, HeaderSeparatorColor.Value);
        }

        if (_titleRect != null && !_titleRect.IsDestroyed)
        {
            float closeWidth = ShowCloseButton.Value ? headerSize : 0f;
            Stretch(_titleRect, new float2(Padding.Value, 0f), new float2(ShowCloseButton.Value ? -closeWidth : -Padding.Value, 0f));
        }

        // peers that didn't build the panel can get the row after start
        if (_headerContentSlot == null && _headerSlot != null && !_headerSlot.IsDestroyed)
        {
            _headerContentSlot = _headerSlot.FindChild("HeaderContent", recursive: false);
            _headerContentRect = _headerContentSlot?.GetComponent<RectTransform>();
        }
        bool customHeader = _headerContentSlot != null && !_headerContentSlot.IsDestroyed;
        if (_titleSlot != null && !_titleSlot.IsDestroyed)
            Set(_titleSlot.ActiveSelf, !customHeader);

        // same band as the close button so custom header content lines up with it
        if (customHeader && _headerContentRect != null && !_headerContentRect.IsDestroyed)
        {
            float barHeight = MathF.Max(0f, HeaderHeight.Value - Padding.Value);
            float inset = MathF.Max(0f, MathF.Min(CloseButtonPadding.Value, barHeight * 0.45f));
            Set(_headerContentRect.AnchorMin, float2.Zero);
            Set(_headerContentRect.AnchorMax, float2.One);
            Set(_headerContentRect.OffsetMin, new float2(inset, inset));
            Set(_headerContentRect.OffsetMax, new float2(ShowCloseButton.Value ? -barHeight : -inset, -inset));
        }

        if (_titleText != null && !_titleText.IsDestroyed)
        {
            Set(_titleText.Content, Title.Value);
            Set(_titleText.Color, TextColor.Value);
            Set(_titleText.Size, TitleTextSize.Value);
            Set(_titleText.HorizontalAlignment, TextHorizontalAlignment.Left);
            Set(_titleText.VerticalAlignment, TextVerticalAlignment.Middle);
            SetTarget(_titleText.Font, Font.Target);
        }

        if (ShowCloseButton.Value)
        {
            EnsureCloseButton();
            UpdateCloseButton();
        }
        else
        {
            DestroyCloseButton();
        }
        LiftHeaderChunks();

        if (_contentRect != null && !_contentRect.IsDestroyed)
        {
            Stretch(_contentRect, new float2(Padding.Value, Padding.Value), new float2(-Padding.Value, -headerHeight - Padding.Value));
        }
    }

    private void EnsureCloseButton()
    {
        if (_headerSlot == null || _headerSlot.IsDestroyed)
        {
            return;
        }

        if (_closeSlot != null && !_closeSlot.IsDestroyed)
        {
            return;
        }

        var arrived = _headerSlot.FindChild("Close", recursive: false);
        if (!IsMintedHere && !CloseArrived(arrived))
        {
            return;
        }

        _closeSlot = arrived ?? _headerSlot.AddSlot("Close");
        _closeSlot.GetOrAttachComponent<GraphicChunkRoot>();
        _closeRect = _closeSlot.GetOrAttachComponent<RectTransform>();
        _closeImage = _closeSlot.GetOrAttachComponent<Image>();
        _closeButton = _closeSlot.GetOrAttachComponent<Button>();
        _closeButton.SetAction(OnClosePressed);
        _closeColorDriver = _closeSlot.GetComponent<ColorDriver>() ?? _closeButton.SetupBackgroundColor(_closeImage.Tint);

        var closeLabel = _closeSlot.FindChildOrAdd("Label");
        var closeLabelRect = closeLabel.GetOrAttachComponent<RectTransform>();
        Fill(closeLabelRect);
        _closeText = closeLabel.GetOrAttachComponent<Text>();
    }

    private static bool CloseArrived(Slot? close)
    {
        var label = close?.FindChild("Label", recursive: false);
        return close?.GetComponent<GraphicChunkRoot>() != null && close.GetComponent<RectTransform>() != null
            && close.GetComponent<Image>() != null && close.GetComponent<Button>() != null && close.GetComponent<ColorDriver>() != null
            && label?.GetComponent<RectTransform>() != null && label.GetComponent<Text>() != null;
    }

    private void UpdateCloseButton()
    {
        if (_closeRect != null && !_closeRect.IsDestroyed)
        {
            float headerSize = MathF.Max(0f, HeaderHeight.Value - Padding.Value);
            float inset = MathF.Max(0f, MathF.Min(CloseButtonPadding.Value, headerSize * 0.45f));
            float buttonSize = MathF.Max(0f, headerSize - inset * 2f);
            Set(_closeRect.AnchorMin, new float2(1f, 0f));
            Set(_closeRect.AnchorMax, new float2(1f, 1f));
            Set(_closeRect.OffsetMin, new float2(-buttonSize - inset, inset));
            Set(_closeRect.OffsetMax, new float2(-inset, -inset));
        }

        if (_closeColorDriver != null && !_closeColorDriver.IsDestroyed)
        {
            Set(_closeColorDriver.TintColorMode, InteractionColorMode.Direct);
            Set(_closeColorDriver.NormalColor, CloseButtonColor.Value);
            Set(_closeColorDriver.HighlightColor, CloseButtonHighlightColor.Value);
            Set(_closeColorDriver.PressedColor, CloseButtonPressedColor.Value);
            Set(_closeColorDriver.DisabledColor, CloseButtonDisabledColor.Value);
            if (_closeButton != null && !_closeButton.IsDestroyed)
            {
                _closeColorDriver.Apply(_closeButton);
            }
        }
        else if (_closeImage != null && !_closeImage.IsDestroyed)
        {
            Set(_closeImage.Tint, CloseButtonColor.Value);
        }

        if (_closeImage != null && !_closeImage.IsDestroyed)
        {
            SetTarget(_closeImage.Texture, null);
            Set(_closeImage.NineSlice, false);
            Set(_closeImage.CornerRadius, DashTheme.RadiusChip);
        }

        if (_closeText != null && !_closeText.IsDestroyed)
        {
            Set(_closeText.Content, "×");
            Set(_closeText.Color, CloseIconColor.Value);
            Set(_closeText.Size, TitleTextSize.Value);
            Set(_closeText.HorizontalAlignment, TextHorizontalAlignment.Center);
            Set(_closeText.VerticalAlignment, TextVerticalAlignment.Middle);
            SetTarget(_closeText.Font, Font.Target);
        }
    }

    private void DestroyCloseButton()
    {
        if (_closeSlot != null && !_closeSlot.IsDestroyed && _closeSlot.MayDestroy())
        {
            _closeSlot.Destroy();
        }

        _closeSlot = null;
        _closeRect = null;
        _closeButton = null;
        _closeImage = null;
        _closeColorDriver = null;
        _closeText = null;
    }

    private static void DestroyChildren(Slot slot)
    {
        var children = new List<Slot>(slot.Children);
        foreach (var child in children)
        {
            child.Destroy();
        }

        var localChildren = new List<Slot>(slot.LocalChildren);
        foreach (var child in localChildren)
        {
            child.Destroy();
        }
    }

    public override void OnDestroy()
    {
        if (_glassSlot != null && !_glassSlot.IsDestroyed)
            _glassSlot.Destroy();
        if (_grabVolumeSlot != null && !_grabVolumeSlot.IsDestroyed)
            _grabVolumeSlot.Destroy();
        base.OnDestroy();
    }

    private static void SetCenteredRect(RectTransform rect, in float2 size)
    {
        Set(rect.AnchorMin, new float2(0.5f, 0.5f));
        Set(rect.AnchorMax, new float2(0.5f, 0.5f));
        Set(rect.OffsetMin, new float2(size.x * -0.5f, size.y * -0.5f));
        Set(rect.OffsetMax, new float2(size.x * 0.5f, size.y * 0.5f));
    }

    private static void Fill(RectTransform rect) => Stretch(rect, float2.Zero, float2.Zero);

    // each field written only when it differs, peers that didn't build the panel already match and write nothing
    private static void Stretch(RectTransform rect, in float2 offsetMin, in float2 offsetMax)
    {
        Set(rect.AnchorMin, float2.Zero);
        Set(rect.AnchorMax, float2.One);
        Set(rect.OffsetMin, offsetMin);
        Set(rect.OffsetMax, offsetMax);
    }

    // every peer derives these from the same synced fields. check writability first, panel in another users hand, or
    // the refusal hits the log and racing a pickup it reaches the host -xlinka
    private static void Set<T>(Sync<T> field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field.Value, value) && field.IsWriteAllowedQuietly())
        {
            field.Value = value;
        }
    }

    private static void SetTarget<T>(AssetRef<T> field, IAssetProvider<T>? target) where T : Asset
    {
        if (!ReferenceEquals(field.Target, target) && field.IsWriteAllowedQuietly())
        {
            field.Target = target!;
        }
    }
}
