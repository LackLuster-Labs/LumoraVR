// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;
using Lumora.Shading;
using Mask = Helio.UI.Mask;

namespace Lumora.Core.Components.Scripting;

public sealed class ScriptNodeCard
{
    private float EditorLeft => Layout.EditorLeft;
    private float EditorWidth => Layout.EditorWidth;
    private const float BackingDepth = 4f;
    private const float BackingMargin = 6f;

    private int _editing;
    private Slot? _options;
    private ScriptCardDrawer? _drawer;
    private readonly ScriptDrawerState _drawerState;
    private readonly Slot _content;
    private readonly RoundedPanel _background;
    private FontProvider? _font;
    private readonly ScriptGraphNode _node;
    private readonly List<ScriptCardHandle> _handles = new();
    private Text? _readout;
    private ScriptGraphNode? _shows;
    private Text? _previewMode;
    private Text? _previewUpper;
    private Text? _previewLower;
    private Slot? _previewAxes;
    private Slot? _previewRange;
    private const float MakeWidth = 118f;
    private const float MakeGap = 18f;

    private Text? _pointsAt;
    private ScriptGraphNode? _pointer;
    private string _pointerPort = string.Empty;
    private int _pointsAtVersion = int.MinValue;
    private ScriptGraphNode? _pointsAtTarget;
    private int _pointsAtTargetVersion;
    private int _pointsAtLocale;

    private static int _localeGeneration;

    static ScriptNodeCard()
    {
        Localization.LocaleManager.Changed += () => _localeGeneration++;
    }
    private bool? _previewShownCurve;
    private float _previewShownRange = float.NaN;

    public Slot Root { get; }
    public ScriptCardLayout Layout { get; }
    public int Stamp { get; }

    // what Stamp was worked out from, see ScriptGraphView.StampInputs
    internal ScriptGraphView.StampInputs Inputs { get; set; }

    // where the card stood at the view's last backing pass, 0 till it has been through one
    internal int PlacedKey { get; set; }

    // its place in a frame cell's mesh, see ScriptCardBatches
    internal ScriptCardBatches.Member? Batch { get; set; }

    // goes up when the drawer opening or shutting changed the card's height without a rebuild
    internal int LayoutVersion { get; private set; }

    private Canvas? _canvas;
    private ScriptCardBackings? _movingPlate;
    private double _followUntil;
    internal bool FollowsCard => _movingPlate is { IsDestroyed: false };

    internal Canvas? Canvas => _canvas ??= Root.GetComponent<Canvas>();

    // no rebuild while typing or it eats the field
    public bool IsEditing => _editing > 0;

    public ScriptCardHandle? FindHandle(ScriptCardHandleKind kind, string port)
    {
        foreach (var handle in _handles)
        {
            if (!handle.IsDestroyed && handle.Kind == kind && (kind == ScriptCardHandleKind.Header || handle.Port == port))
                return handle;
        }
        return null;
    }

    private ScriptNodeCard(ScriptGraphNode node, ScriptCardLayout layout, int stamp, ScriptNodeCard? previous)
    {
        Layout = layout;
        Stamp = stamp;
        _node = node;
        _drawerState = node.Drawer ??= new ScriptDrawerState();
        RectTransform rect;
        if (previous != null && !previous.Root.IsDestroyed && ReferenceEquals(previous.Root.Parent, node.Slot)
            && !previous._content.IsDestroyed && !previous._background.IsDestroyed)
        {
            // The canvas keeps drawing the last mesh while the worker builds the new controls.
            Root = previous.Root;
            rect = Root.GetComponent<RectTransform>()!;
            _content = previous._content;
            _background = previous._background;
            _content.DestroyChildren();
            Canvas!.MarkDirty();
            _followUntil = previous._followUntil;
            if (previous.FollowsCard)
            {
                _movingPlate = previous._movingPlate;
                _movingPlate!.SetSlabs(new[] { Slab(1f) });
            }
        }
        else
        {
            previous?.Destroy();
            Root = node.Slot.AddLocalSlot("Card");
            Root.LocalScale.Value = new float3(ScriptEditorStyle.CardScale, ScriptEditorStyle.CardScale, ScriptEditorStyle.CardScale);
            rect = Root.AttachComponent<RectTransform>();
            rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
            AttachCanvas(Root);
            RenderInPlace.Add(Root);
            Root.OnPrepareDestroy += RenderInPlace.Forget;
            _content = Root.AddSlot("Content");
            Fill(_content);
            _content.AttachComponent<DrawBatchRoot>();
            _background = _content.AttachComponent<RoundedPanel>();
            _background.CornerRadius.Value = ScriptEditorStyle.CornerRadius;
        }
        rect.OffsetMin.Value = new float2(0f, -layout.Height);
        rect.OffsetMax.Value = new float2(layout.Width, 0f);
        _background.Color.Value = ScriptEditorStyle.CardBackground;
    }

    public void Destroy()
    {
        RenderInPlace.Forget(Root);
        if (!Root.IsDestroyed)
            Root.Destroy();
    }

    // stale = the line every card of a group still running its last good version wears, kept in sight under the cap
    public static ScriptNodeCard Build(ScriptGraphNode node, IReadOnlyList<string> problems, int stamp, string? fault = null, bool optionsOpen = false,
        IReadOnlyList<string>? notes = null, string? stale = null)
        => Build(node, problems, stamp, fault, optionsOpen, notes, stale, null);

    // offer is the Function whose ports this card could take over, null when there is nothing to take
    internal static ScriptNodeCard Build(ScriptGraphNode node, IReadOnlyList<string> problems, int stamp, string? fault, bool optionsOpen,
        IReadOnlyList<string>? notes, string? stale, ScriptNodeCard? previous, ScriptGraphNode? offer = null)
    {
        var world = node.World!;
        var overload = node.Resolve(out var resolveError);
        var shown = new List<string>(problems);
        if (resolveError != null)
            shown.Insert(0, resolveError);
        bool bad = shown.Count > 0;
        bool faulted = !string.IsNullOrEmpty(fault);
        var noted = notes ?? Array.Empty<string>();
        var layout = ScriptCardLayout.For(node, shown.Count + noted.Count + (faulted ? 1 : 0) + (stale != null ? 1 : 0));
        bool overview = !layout.Compact && ScriptCardOverview.Shows(node);
        layout.Offer = offer != null && !overview && !layout.Compact;
        var drawer = node.Drawer ??= new ScriptDrawerState();
        bool asks = ScriptCardDrawer.Asks(node) && !drawer.Shut;
        // it opened by itself and got answered some other way, dragged onto a Function say, so it shuts again
        bool answered = !asks && drawer.OpenedItself;
        bool open = asks || ((optionsOpen || drawer.Open) && !answered);
        drawer.OpenedItself = asks && (drawer.OpenedItself || !drawer.Open);
        drawer.Open = open;
        layout.OptionsOpen = !overview && !layout.Compact && open && layout.OptionsRows > 0;
        var card = new ScriptNodeCard(node, layout, stamp, previous);
        if (layout.Compact)
            return BuildCompact(card, node);
        if (overview)
            return BuildOverview(card, node, bad, faulted, stale != null);

        var content = card._content;
        var look = LookOf(world);
        var bold = look.Bold;
        var font = look.Semibold;
        card._background.OutlineColor.Value = bad ? ScriptEditorStyle.Problem : faulted ? ScriptEditorStyle.Fault : ScriptEditorStyle.CardOutline;
        card._background.OutlineThickness.Value = bad || faulted ? 4f : 2f;
        card.BuildHeader(content, bold, node, bad);
        card.BuildPorts(content, font, node);
        card.BuildSettings(content, font, node);
        card.BuildAddButtons(content, font, node);
        card.BuildExtra(content, font, node);
        card.BuildPreviewWell(content, font, node);
        card.BuildOutputWell(content, font, node);
        card.BuildProblems(content, font, shown, noted, faulted ? AtRunTimeLabel.WithArgs(fault!).Resolve() : null, stale);
        if (layout.NoteLine)
            card.BuildNote(content, font, node);
        if (layout.Offer)
            card.BuildOffer(content, font, node, offer!);
        // options drawer is shut on nearly every card and a sixth of its slots, so it's built on first open -xlinka
        card._font = font;
        if (layout.OptionsOpen)
        {
            card.BuildOptions(content, font, node);
            card.FitToLayout();
        }
        return card;
    }

    private static ScriptNodeCard BuildCompact(ScriptNodeCard card, ScriptGraphNode node)
    {
        var content = card._content;
        var layout = card.Layout;
        float width = layout.Width;
        float height = layout.Height;
        var carried = layout.Left.Count > 0 ? layout.Left[0].Type : layout.Right.Count > 0 ? layout.Right[0].Type : null;
        var tint = ScriptEditorStyle.Type(carried);
        card._background.OutlineColor.Value = tint;
        card._background.OutlineThickness.Value = 2f;

        var line = content.AddSlot("Line");
        Place(line, 0f, height * 0.5f - 3f, width, 6f);
        line.AttachComponent<Image>().Tint.Value = tint;

        float input = 48f;
        float output = 48f;
        var middle = content.AddSlot("Header");
        Place(middle, input, 0f, width - input - output, height);
        var grip = middle.AttachComponent<Image>();
        grip.Tint.Value = new color(tint.r, tint.g, tint.b, 0.16f);
        grip.CornerRadius.Value = 8f;
        middle.AttachComponent<Button>().Tip.Value = ScriptNodeHelp.For(node.Overload?.Definition);
        var handle = middle.AttachComponent<ScriptCardHandle>();
        handle.Node = node;
        handle.Kind = ScriptCardHandleKind.Header;
        card._handles.Add(handle);

        float top = layout.RowTop(0);
        if (layout.Left.Count > 0)
            card.Handle(content, node, layout.Left[0], -ScriptEditorStyle.HandleSize * 0.5f, top, -10f, input + 10f);
        if (layout.Right.Count > 0)
            card.Handle(content, node, layout.Right[0], width - ScriptEditorStyle.HandleSize * 0.5f, top, width - output, output + 10f);
        return card;
    }

    // overview keeps the card's own size so wires still meet it where its ports are, wearing only its title as big as
    // the card holds. the whole face is the header for moving, there are no ports to drag. a problem, a fault or a
    // stale group shows in the outline
    private static ScriptNodeCard BuildOverview(ScriptNodeCard card, ScriptGraphNode node, bool bad, bool faulted, bool stale)
    {
        var content = card._content;
        float width = card.Layout.Width;
        float height = card.Layout.Height;
        var tint = bad ? ScriptEditorStyle.Problem : ScriptEditorStyle.HeaderTint(node.Category);
        card._background.OutlineColor.Value = bad ? ScriptEditorStyle.Problem : faulted ? ScriptEditorStyle.Fault : stale ? DashTheme.Warning : tint;
        card._background.OutlineThickness.Value = bad || faulted || stale ? 6f : 4f;
        var face = content.AddSlot("Header");
        Place(face, 6f, 6f, width - 12f, height - 12f);
        var image = face.AttachComponent<Image>();
        image.Tint.Value = new color(tint.r, tint.g, tint.b, 0.35f);
        image.CornerRadius.Value = ScriptEditorStyle.CornerRadius;
        face.AttachComponent<Button>().Tip.Value = ScriptNodeHelp.For(node.Overload?.Definition);
        var handle = face.AttachComponent<ScriptCardHandle>();
        handle.Node = node;
        handle.Kind = ScriptCardHandleKind.Header;
        card._handles.Add(handle);

        var title = Builder(face, LookOf(node.World!).Bold).Text(node.Title, MathF.Max(ScriptEditorStyle.TitleSize, MathF.Min(height * 0.6f, width * 0.3f)), DashTheme.Text);
        title.Slot.Name.Value = "Overview title";
        Place(title.RectTransform, 12f, 12f, width - 36f, height - 36f);
        title.WordWrap.Value = true;
        title.ClipToRect.Value = true;
        title.AutoSizeHorizontal.Value = true;
        title.AutoSizeVertical.Value = true;
        title.AutoSizeFloor.Value = ScriptEditorStyle.TitleSize;
        title.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        title.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return card;
    }

    private sealed class CardLook
    {
        public FontProvider Bold = null!;
        public FontProvider Semibold = null!;
        public Lumora.Core.Assets.UnlitMaterial Backing = null!;

        public bool IsGone => Bold.IsDestroyed || Semibold.IsDestroyed || Backing.IsDestroyed;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, CardLook> Looks = new();

    private static CardLook LookOf(World world)
    {
        if (Looks.TryGetValue(world, out var look) && !look.IsGone)
            return look;
        var holder = world.RootSlot.AddLocalSlot("Script Card Look");
        var regular = ImportPanel.ResolveFontUrl(world) ?? DashTheme.FontRegular;
        var material = holder.AttachComponent<Lumora.Core.Assets.UnlitMaterial>();
        material.BaseColor.Value = DashTheme.MeshTint(DashTheme.Surface);
        material.Culling.Value = Lumora.Core.Assets.Culling.None;
        look = new CardLook
        {
            Bold = Face(holder, DashTheme.FontBold, regular),
            Semibold = Face(holder, DashTheme.FontSemibold, regular),
            Backing = material,
        };
        Looks.AddOrUpdate(world, look);
        return look;
    }

    public static Lumora.Core.Assets.UnlitMaterial BackingMaterial(World world) => LookOf(world).Backing;

    // the view puts an opaque slab behind every card so the card draws like a solid thing, see Canvas.SortsFirst
    private static void AttachCanvas(Slot root)
    {
        var canvas = root.AttachComponent<Canvas>();
        canvas.SharesMaterials = true;
        canvas.OpaqueBehind = true;
    }

    public ScriptCardSlab SlabOf() => Slab(ScriptEditorStyle.CardScale);

    private ScriptCardSlab Slab(float scale) => new(
        new float3(Layout.Width * 0.5f, -Layout.Height * 0.5f, -BackingDepth) * scale,
        floatQ.Identity,
        new float2(Layout.Width + BackingMargin * 2f, Layout.Height + BackingMargin * 2f) * scale,
        (ScriptEditorStyle.CornerRadius + BackingMargin) * scale);

    // A hand can move after the graph tick. Keep its backing on the same transform as the face until it settles.
    internal bool FollowMotion(bool moving, double now)
    {
        if (moving)
            _followUntil = now + 0.35;
        if (now < _followUntil)
        {
            if (FollowsCard)
                return false;
            var plate = Root.AddLocalSlot("Card backing");
            _movingPlate = plate.AttachComponent<ScriptCardBackings>();
            _movingPlate.SetSlabs(new[] { Slab(1f) });
            var renderer = plate.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = _movingPlate;
            renderer.Material.Target = BackingMaterial(Root.World!);
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            return true;
        }
        if (!FollowsCard)
            return false;
        _movingPlate!.Slot.Destroy();
        _movingPlate = null;
        return true;
    }

    private static FontProvider Face(Slot slot, Uri url, Uri fallback)
    {
        var face = slot.AttachComponent<FontProvider>();
        face.URL.Value = url;
        face.FallbackURLs.Add(fallback);
        face.FallbackURLs.Add(DashTheme.FontRegular);
        return face;
    }

    // category colour band across the top, square against the body
    // a two unit category line under the header shimmered like shit at any distance -xlinka
    private void BuildHeader(Slot content, FontProvider bold, ScriptGraphNode node, bool bad)
    {
        float width = Layout.Width;
        float height = ScriptEditorStyle.HeaderHeight;
        var tint = bad ? ScriptEditorStyle.Problem : ScriptEditorStyle.HeaderTint(node.Category);
        var header = content.AddSlot("Header");
        Place(header, 0f, 0f, width, height);
        var image = header.AttachComponent<Image>();
        image.Tint.Value = tint;
        image.CornerRadius.Value = ScriptEditorStyle.CornerRadius;
        var grab = header.AttachComponent<Button>();
        grab.Tip.Value = ScriptNodeHelp.For(node.Overload?.Definition);
        var handle = header.AttachComponent<ScriptCardHandle>();
        handle.Node = node;
        handle.Kind = ScriptCardHandleKind.Header;
        _handles.Add(handle);

        var squared = header.AddSlot("Band");
        Place(squared, 0f, height * 0.5f, width, height * 0.5f);
        var band = squared.AttachComponent<Image>();
        band.Tint.Value = tint;
        grab.ApplyBackground(band.Tint);

        float right = Layout.OptionsRows > 0 ? 86f : 36f;
        // a shader propertys own card like a material panel row gives, gripped here it comes out to drop on a field
        // node or into the air. sibling of the header so a press here isnt a move
        if (node.ShaderSpace != null && ShaderPropertyLinks.UniformOf(node) != null)
        {
            right += 48f;
            var chip = content.AddSlot("Property card");
            Place(chip, width - right + 6f, (height - 40f) * 0.5f, 40f, 40f);
            var face = chip.AttachComponent<Image>();
            face.Tint.Value = DashTheme.Accent;
            face.CornerRadius.Value = 10f;
            var grip = chip.AttachComponent<ShaderPropertyGrip>();
            grip.Node = node;
            grip.Area = chip;
        }
        Label(header, bold, node.Title, 18f, 0f, width - right, height, DashTheme.Text, size: ScriptEditorStyle.TitleSize);
        if (Layout.OptionsRows > 0)
        {
            // sibling of the drag header so the node tool doesn't read this button as a grab
            var options = Builder(content, bold).Button("···", (_, _) => SetOptionsOpen(!Layout.OptionsOpen), ScriptEditorStyle.HeaderButton);
            Place(options.Slot, width - 58f, (height - 44f) * 0.5f, 44f, 44f);
        }
    }

    public void SetOptionsOpen(bool open)
    {
        Layout.OptionsOpen = open && Layout.OptionsRows > 0;
        _drawerState.Open = Layout.OptionsOpen;
        _drawerState.Shut = !open;
        _drawerState.OpenedItself = false;
        _drawerState.ForOnePick = false;
        if (open)
            _drawerState.GoHome();
        if (Layout.OptionsOpen && _content is { IsDestroyed: false } content && _font != null && _node is { IsDestroyed: false } node)
        {
            if (_options is { IsDestroyed: false })
                _options.Destroy();
            BuildOptions(content, _font, node);
        }
        if (_options != null)
            _options.ActiveSelf.Value = Layout.OptionsOpen;
        FitToLayout();
    }

    private void FitToLayout()
    {
        LayoutVersion++;
        if (FollowsCard)
            _movingPlate!.SetSlabs(new[] { Slab(1f) });
        Root.GetComponent<RectTransform>()!.OffsetMin.Value = new float2(0f, -Layout.Height);
    }

    private void RefreshDrawer()
    {
        if (_drawer == null || !Layout.OptionsOpen || IsEditing || _node is not { IsDestroyed: false } node || _content.IsDestroyed || _font == null
            || !_drawer.TakeStale(node.World?.Time.TotalTime ?? 0.0))
            return;
        if (_options is { IsDestroyed: false })
            _options.Destroy();
        BuildOptions(_content, _font, node);
        FitToLayout();
    }

    internal void BeginEdit() => _editing++;

    internal void EndEdit() => _editing = System.Math.Max(0, _editing - 1);

    internal static string MayNotChange => MayNotChangeLabel.Resolve();

    internal static string DoesNotFit => DoesNotFitLabel.Resolve();

    private void BuildOptions(Slot content, FontProvider font, ScriptGraphNode node)
    {
        if (Layout.OptionsRows == 0)
            return;
        _options = content.AddSlot("Options");
        _options.ActiveSelf.Value = Layout.OptionsOpen;
        float width = Layout.Width - 24f;
        _drawer = new ScriptCardDrawer(this, node, font, _drawerState);
        Layout.OptionsHeight = _drawer.Build(_options, width, slot => BuildTypeOptions(slot, font, node, width));
        Place(_options, 12f, Layout.OptionsTop, width, Layout.OptionsHeight);
    }

    private static readonly Localization.LocaleText AddInputLabel = Localization.LocaleText.Keyed("Loom.Card.AddInput", "+ Input");
    private static readonly Localization.LocaleText AddOutputLabel = Localization.LocaleText.Keyed("Loom.Card.AddOutput", "+ Output");
    private static readonly Localization.LocaleText TakeShapeLabel = Localization.LocaleText.Keyed("Loom.Card.TakeShape", "Take the inputs and outputs of {0}");
    private static readonly Localization.LocaleText TakeTypesLabel = Localization.LocaleText.Keyed("Loom.Card.TakeTypes", "Take the types of {0}");
    private static readonly Localization.LocaleText ChooseLabel = Localization.LocaleText.Keyed("Loom.Card.Choose", "choose...");

    // on the card face and not only in the drawer, otherwise it looks like a Function cant take inputs at all
    private void BuildAddButtons(Slot content, FontProvider font, ScriptGraphNode node)
    {
        if (!Layout.AddInput && !Layout.AddOutput)
            return;
        const float gap = 8f;
        float left = 12f;
        float width = Layout.Width - left * 2f;
        bool both = Layout.AddInput && Layout.AddOutput;
        float each = both ? (width - gap) * 0.5f : width;
        // a Return with no target Function has no ports to add to
        bool live = ScriptGraphEditing.PortOwner(node) != null;
        if (Layout.AddInput)
            AddButton(content, font, node, AddInputLabel, false, left, each).Interactable.Value = live;
        if (Layout.AddOutput)
            AddButton(content, font, node, AddOutputLabel, true, both ? left + each + gap : left, each).Interactable.Value = live;
    }

    private Button AddButton(Slot content, FontProvider font, ScriptGraphNode node, in Localization.LocaleText label, bool gives, float x, float width)
    {
        var button = Builder(content, font).Button(label.Resolve(), (_, _) => AddPort(node, gives), DashTheme.Surface);
        button.Slot.Name.Value = gives ? "Add output" : "Add input";
        Place(button.Slot, x, Layout.AddTop + 4f, width, ScriptEditorStyle.RowHeight - 8f);
        FitLabel(button);
        return button;
    }

    internal void AddPort(ScriptGraphNode node, bool gives)
    {
        string? error = null;
        bool added = false;
        try
        {
            added = ScriptGraphEditing.PortOwner(node) is { } owner && ScriptGraphEditing.AddPort(owner, gives, null, out _, out error);
        }
        catch (UnauthorizedAccessException)
        {
            error = MayNotChangeLabel.Resolve();
        }
        if (!added)
        {
            ToolNotice.Say(node.World, NothingMadeLabel.Resolve(), error ?? CouldNotMakeLabel.Resolve());
            return;
        }
        _drawerState.GoHome();
        if (!Layout.OptionsOpen)
            SetOptionsOpen(true);
    }

    private void BuildOffer(Slot content, FontProvider font, ScriptGraphNode node, ScriptGraphNode function)
    {
        var words = (node.Overload?.Definition.TakesFunction != null ? TakeTypesLabel : TakeShapeLabel).WithArgs(ScriptGraphEditing.FunctionName(function));
        var take = Builder(content, font).Button(words.Resolve(), (_, _) => TakeShape(node, function), DashTheme.Accent);
        take.Slot.Name.Value = "Take shape";
        Place(take.Slot, 12f, Layout.OfferTop + 4f, Layout.Width - 24f, ScriptEditorStyle.RowHeight - 8f);
        FitLabel(take);
    }

    private static void TakeShape(ScriptGraphNode node, ScriptGraphNode function)
    {
        string? error = null;
        bool taken = false;
        try
        {
            taken = !node.IsDestroyed && !function.IsDestroyed && ScriptGraphEditing.TakeShape(node, function, out error);
        }
        catch (UnauthorizedAccessException)
        {
            error = MayNotChangeLabel.Resolve();
        }
        if (!taken)
            ToolNotice.Say(node.World, DoesNotFitLabel.Resolve(), error ?? MayNotChangeLabel.Resolve());
    }

    internal static void FitLabel(Button button)
    {
        if (button.Slot.GetComponentInChildren<Text>() is not { RectTransform: { } rect } text)
            return;
        rect.OffsetMin.Value = new float2(6f, 0f);
        rect.OffsetMax.Value = new float2(-6f, 0f);
        text.WordWrap.Value = false;
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeFloor.Value = 14f;
        text.ClipToRect.Value = true;
        text.Ellipsis.Value = true;
    }

    internal void PortsAsText(Slot slot, FontProvider font, float x, float y, float width)
        => TypeEditor(slot, font, _node, SignatureText(_node, _node.Overload), x, width, "a:int,b:float|sum:float", y);

    private float BuildTypeOptions(Slot options, FontProvider font, ScriptGraphNode node, float width)
    {
        var overload = node.Resolve(out _);
        var ui = Builder(options, font);
        var choices = ScriptGraphEditing.SignatureChoices(node);
        var signature = SignatureText(node, overload);
        bool typeRow = overload?.Definition.IsGeneric == true || choices.Count > 1 || overload == null;
        if (typeRow)
        {
            if (overload?.Definition.IsGeneric == true && node.ShaderSpace == null)
            {
                var pick = ui.Button(TypeLabel.Resolve(), (_, _) => _drawer?.OpenTypes(0), DashTheme.Surface);
                pick.Slot.Name.Value = "Pick type";
                Place(pick.Slot, 0f, 3f, 68f, 42f);
                FitLabel(pick);
            }
            else
                Label(options, font, TypeLabel.Resolve(), 2f, 0f, 68f, ScriptEditorStyle.RowHeight, DashTheme.TextDim);
            float fieldWidth = width - 76f - (choices.Count > 1 ? 96f : 0f);
            if (overload?.Definition.IsGeneric == true || overload == null)
                TypeEditor(options, font, node, signature, 74f, fieldWidth, TypeHintLabel.Resolve());
            else
                Label(options, font, signature, 74f, 0f, fieldWidth, ScriptEditorStyle.RowHeight, ScriptEditorStyle.PortText);
            if (choices.Count > 1)
            {
                var previous = ui.Button("‹", (_, _) => ScriptGraphEditing.CycleOverload(node, -1), DashTheme.Field);
                Place(previous.Slot, width - 88f, 3f, 42f, 42f);
                var next = ui.Button("›", (_, _) => ScriptGraphEditing.CycleOverload(node, 1), DashTheme.Field);
                Place(next.Slot, width - 42f, 3f, 42f, 42f);
            }
        }
        float top = typeRow ? ScriptEditorStyle.RowHeight : 0f;
        if (overload?.Definition.IsVariadic == true || overload?.Definition.GrowsPicks == true || overload?.Definition.GrowsRepeats == true)
        {
            CountRow(options, ui, font, InputsLabel.Resolve(), width, top, step => ScriptGraphEditing.ChangeInputCount(node, step));
            top += ScriptEditorStyle.RowHeight;
        }
        if (overload?.Definition.GrowsExits == true)
        {
            CountRow(options, ui, font, OutputsLabel.Resolve(), width, top, step => ScriptGraphEditing.ChangeExitCount(node, step));
            top += ScriptEditorStyle.RowHeight;
        }
        return top;
    }

    // +/- row for a node's input or exit count
    private static void CountRow(Slot options, UIBuilder ui, FontProvider font, string label, float width, float top, Func<int, bool> change)
    {
        Label(options, font, label, 2f, top, width - 92f, ScriptEditorStyle.RowHeight, DashTheme.TextDim);
        var fewer = ui.Button("−", (_, _) => change(-1), DashTheme.Field);
        Place(fewer.Slot, width - 88f, top + 3f, 42f, 42f);
        var more = ui.Button("+", (_, _) => change(1), DashTheme.Field);
        Place(more.Slot, width - 42f, top + 3f, 42f, 42f);
    }

    private void TypeEditor(Slot header, FontProvider font, ScriptGraphNode node, string signature, float x, float width, string placeholder, float y = 0f)
    {
        var ui = Builder(header, font);
        var input = ui.TextInput(signature, placeholder, null, false, DashTheme.Field);
        Place(input.Slot, x, y + 2f, width, ScriptEditorStyle.RowHeight - 4f);
        ClipField(input);
        input.EditingStarted += _ => _editing++;
        input.FocusLost += (field, text) =>
        {
            _editing = System.Math.Max(0, _editing - 1);
            bool taken = ScriptGraphEditing.TrySetSignature(node, text, out var refusal);
            if (node.IsDestroyed)
                return;
            node.SignatureRefusal = taken ? null : refusal ?? DoesNotFitLabel.Resolve();
            if (!taken && !input.IsDestroyed)
                input.Text.Value = SignatureText(node, node.Overload);
        };
    }

    // node signature, or empty for a Function with no ports yet so the field shows the port-typing hint, not a lone bar
    private static string SignatureText(ScriptGraphNode node, NodeOverload? overload)
    {
        if (overload?.FunctionSignature is { Inputs.Count: 0, Outputs.Count: 0 })
            return string.Empty;
        // a grown pick's count has its own row
        return overload != null ? ScriptGraphEditing.PickTypes(overload) : node.Signature.Value ?? string.Empty;
    }

    private void BuildPorts(Slot content, FontProvider font, ScriptGraphNode node)
    {
        float width = Layout.Width;
        float row = ScriptEditorStyle.RowHeight;
        for (int i = 0; i < Layout.Left.Count; i++)
        {
            var port = Layout.Left[i];
            float top = Layout.RowTop(i);
            bool hasEditor = port.Kind == ScriptCardHandleKind.DataInput && port.Type != null && node.FindInput(port.Name)?.Node.Target == null;
            Handle(content, node, port, -ScriptEditorStyle.HandleSize * 0.5f, top, -10f, EditorLeft + 6f);
            // a lone flow input shows as the arrow, several get their names
            Label(content, font, port.Kind == ScriptCardHandleKind.FlowInput && node.Overload?.FlowInputs.Count is null or < 2 ? "›" : port.Name,
                ScriptEditorStyle.PortInset, top, Layout.InputLabelWidth, row, ScriptEditorStyle.PortText);

            if (hasEditor)
                ValueEditor(content, font, node, port.Name, port.Type!, EditorLeft, top);
        }

        for (int i = 0; i < Layout.Right.Count; i++)
        {
            var port = Layout.Right[i];
            float top = Layout.RowTop(i);
            float left = Layout.OutputLeft - 8f;
            Handle(content, node, port, width - ScriptEditorStyle.HandleSize * 0.5f, top, left, width - left + 10f);
            Label(content, font, port.Name, Layout.OutputLeft, top, Layout.OutputLabelWidth, row,
                ScriptEditorStyle.PortText, TextHorizontalAlignment.Right);
        }
    }

    private void BuildSettings(Slot content, FontProvider font, ScriptGraphNode node)
    {
        for (int i = 0; i < Layout.Settings.Count; i++)
        {
            var setting = Layout.Settings[i];
            float top = Layout.SettingTop(i);
            if (setting.Kind == ScriptCardHandleKind.Variable)
            {
                var target = node.FindValue(setting.Name)?.Reference.Target as ScriptGraphNode;
                float button = target == null ? MakeWidth + MakeGap : 0f;
                Handle(content, node, setting, 4f, top, 0f, Layout.Width - button);
                _pointsAt = Label(content, font, PointsAt(node, target), ScriptEditorStyle.PortInset, top,
                    Layout.Width - ScriptEditorStyle.PortInset - 12f - button, ScriptEditorStyle.RowHeight,
                    target == null ? DashTheme.Warning : ScriptEditorStyle.PortText);
                _pointer = node;
                _pointerPort = setting.Name;
                if (target == null)
                    MakeTargetButton(content, font, node, setting.Name, top);
                continue;
            }

            Label(content, font, setting.Name, ScriptEditorStyle.PortInset, top, Layout.InputLabelWidth,
                ScriptEditorStyle.RowHeight, ScriptEditorStyle.PortText);
            if (setting.Type != null)
                ValueEditor(content, font, node, setting.Name, setting.Type, EditorLeft, top);
        }
    }

    // nothing to point at yet so one press makes it, no need to know the wire trick -xlinka
    private void MakeTargetButton(Slot content, FontProvider font, ScriptGraphNode node, string port, float top)
    {
        var make = Builder(content, font).Button(MakeOneLabel.Resolve(), (_, _) => MakeTarget(node, port), DashTheme.Accent);
        Place(make.Slot, Layout.Width - MakeWidth - 10f, top + 4f, MakeWidth, ScriptEditorStyle.RowHeight - 8f);
        FitLabel(make);
    }

    private void MakeTarget(ScriptGraphNode node, string port)
    {
        if (node.IsDestroyed || FindHandle(ScriptCardHandleKind.Variable, port) is not { } handle)
            return;
        string? error = null;
        try
        {
            if (ScriptGraphEditing.MakeBelow(handle, Layout.Height, out error) != null)
                return;
        }
        catch (UnauthorizedAccessException)
        {
            error = MayNotChangeLabel.Resolve();
        }
        ToolNotice.Say(node.World, NothingMadeLabel.Resolve(), error ?? CouldNotMakeLabel.Resolve());
    }

    // Display/Pulse readout from this machine's run, or a Call's button
    private void BuildExtra(Slot content, FontProvider font, ScriptGraphNode node)
    {
        if (!Layout.Readout && !Layout.CallButton)
            return;
        float top = Layout.ExtraTop + 4f;
        float height = Layout.ExtraHeight - 8f;
        float width = Layout.Width - 24f;
        if (Layout.CallButton)
        {
            var call = Builder(content, font).Button(CallLabel.Resolve(), (_, _) => ScriptNodeGroup.Call(node), DashTheme.Accent);
            Place(call.Slot, 10f, top, width, height);
            return;
        }
        var well = content.AddSlot("Readout");
        Place(well, 10f, top, width, height);
        var image = well.AttachComponent<Image>();
        image.Tint.Value = DashTheme.Field;
        image.CornerRadius.Value = 8f;
        var text = Builder(well, font).Text(ReadoutText(node), ScriptEditorStyle.FontSize + 2f, DashTheme.Text);
        Fill(text.Slot);
        well.AttachComponent<Mask>().ShowShape.Value = true;
        text.AutoSizeHorizontal.Value = text.AutoSizeVertical.Value = true;
        text.AutoSizeFloor.Value = 16f;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _readout = text;
        _shows = node;
    }

    // updates the readout to what the host last showed, no card rebuild
    public void Refresh()
    {
        RefreshPreviewControls();
        RefreshPointsAt();
        RefreshDrawer();
        if (_readout == null || _readout.IsDestroyed || _shows == null || _shows.IsDestroyed)
            return;
        var text = ReadoutText(_shows);
        if (_readout.Content.Value != text)
            _readout.Content.Value = text;
    }

    // the target can be renamed while the card content stays the same. only worked out again once either node is
    // edited or the language changes, every Write card building its line each frame read the targets name as json,
    // a tenth of a big open graphs frame -xlinka
    private void RefreshPointsAt()
    {
        if (_pointsAt == null || _pointsAt.IsDestroyed || _pointer == null || _pointer.IsDestroyed)
            return;
        if (_pointer.EditVersion == _pointsAtVersion && _pointsAtLocale == _localeGeneration
            && (_pointsAtTarget == null || (!_pointsAtTarget.IsDestroyed && _pointsAtTarget.EditVersion == _pointsAtTargetVersion)))
            return;
        var target = _pointer.FindValue(_pointerPort)?.Reference.Target as ScriptGraphNode;
        _pointsAtVersion = _pointer.EditVersion;
        _pointsAtTarget = target;
        _pointsAtTargetVersion = target?.EditVersion ?? 0;
        _pointsAtLocale = _localeGeneration;
        var text = PointsAt(_pointer, target);
        if (_pointsAt.Content.Value != text)
            _pointsAt.Content.Value = text;
    }

    // 0..1 toward the selection tint, 1 when selected, partway while a hold is about to select or deselect
    public float Highlight { get; private set; }

    public void SetHighlight(float amount)
    {
        Highlight = amount;
        if (!_background.IsDestroyed)
            _background.Color.Value = color.Lerp(ScriptEditorStyle.CardBackground, ScriptNodeSelection.Tint, amount * ScriptNodeSelection.Pull);
    }

    private static string ReadoutText(ScriptGraphNode node)
        => string.IsNullOrEmpty(node.Shown) ? "..." : node.Shown;

    // dark square behind a shader node's preview, the preview itself belongs to the view, not the card
    private void BuildPreviewWell(Slot content, FontProvider font, ScriptGraphNode node)
    {
        if (!Layout.Preview)
            return;
        var well = content.AddSlot("Preview");
        Place(well, 10f, Layout.PreviewTop, Layout.Width - 20f, ScriptCardLayout.PreviewSize);
        var image = well.AttachComponent<Image>();
        image.Tint.Value = DashTheme.Field;
        image.CornerRadius.Value = 8f;

        var outputs = node.Overload?.Outputs;
        if (outputs == null || outputs.Count == 0 || !ShaderTypes.TryFrom(outputs[0].Type, out var type) || !ShaderPreview.IsNumeric(type))
            return;

        float right = (Layout.Width + ScriptCardLayout.PreviewSize) * 0.5f + 2f;
        float controlsWidth = Layout.Width - right - 16f;
        var mode = Builder(content, font).Button(CurveLabel.Resolve(), (_, _) =>
        {
            if (node.Board?.View?.PreviewOf(node)?.Material is { } material)
                material.Curve = !material.Curve;
            RefreshPreviewControls();
        }, DashTheme.Surface);
        Place(mode.Slot, right, Layout.PreviewTop + 8f, controlsWidth, 36f);
        _previewMode = mode.Slot.GetComponentInChildren<Text>();

        _previewRange = content.AddSlot("Preview range");
        Fill(_previewRange);
        var ui = Builder(_previewRange, font);
        var wider = ui.Button("Y ×10", (_, _) => ChangePreviewRange(node, 10f), DashTheme.Surface);
        Place(wider.Slot, right, Layout.PreviewTop + 52f, controlsWidth, 36f);
        var narrower = ui.Button("Y ÷10", (_, _) => ChangePreviewRange(node, 0.1f), DashTheme.Surface);
        Place(narrower.Slot, right, Layout.PreviewTop + 96f, controlsWidth, 36f);

        _previewAxes = content.AddSlot("Preview axes");
        Fill(_previewAxes);
        float leftWidth = (Layout.Width - ScriptCardLayout.PreviewSize) * 0.5f - 12f;
        _previewUpper = Label(_previewAxes, font, "+1", 18f, Layout.PreviewTop + 8f, leftWidth, 30f, DashTheme.TextDim, size: 19f);
        _previewLower = Label(_previewAxes, font, "−1", 18f, Layout.PreviewTop + 160f, leftWidth, 30f, DashTheme.TextDim, size: 19f);
        Label(_previewAxes, font, "U: 0-1", 18f, Layout.PreviewTop + 52f, leftWidth, 28f, DashTheme.TextDim, size: 18f);
        Label(_previewAxes, font, "V: 0.5", 18f, Layout.PreviewTop + 78f, leftWidth, 28f, DashTheme.TextDim, size: 18f);
        Label(_previewAxes, font, ShaderTypes.Width(type) == 1 ? ValueLabel.Resolve() : "XYZW"[..ShaderTypes.Width(type)],
            18f, Layout.PreviewTop + 116f, leftWidth, 28f, DashTheme.TextDim, size: 18f);
    }

    private static readonly Localization.LocaleText DrivesLabel = Localization.LocaleText.Keyed("Loom.Shader.Drives", "Drives");
    private static readonly Localization.LocaleText NoMaterialLabel = Localization.LocaleText.Keyed("Loom.Shader.NoMaterial",
        "no material yet: spawn its orb, or drop something here");
    private static readonly Localization.LocaleText SpawnOrbLabel = Localization.LocaleText.Keyed("Loom.Shader.SpawnOrb", "Spawn orb");
    private static readonly Localization.LocaleText DropHintLabel = Localization.LocaleText.Keyed("Loom.Shader.DropHint",
        "drop an orb, a material or an object");
    private static readonly Localization.LocaleText SwapLabel = Localization.LocaleText.Keyed("Loom.Shader.Swap", "Swap in");
    private static readonly Localization.LocaleText KeepLabel = Localization.LocaleText.Keyed("Loom.Shader.Keep", "Keep");
    private static readonly Localization.LocaleText AtRunTimeLabel = Localization.LocaleText.Keyed("Loom.Card.AtRunTime", "at run time: {0}");
    private static readonly Localization.LocaleText TypeLabel = Localization.LocaleText.Keyed("Loom.Card.Type", "Type");
    private static readonly Localization.LocaleText TypeHintLabel = Localization.LocaleText.Keyed("Loom.Card.TypeHint", "type");
    private static readonly Localization.LocaleText InputsLabel = Localization.LocaleText.Keyed("Loom.Card.Inputs", "Inputs");
    private static readonly Localization.LocaleText OutputsLabel = Localization.LocaleText.Keyed("Loom.Card.Outputs", "Outputs");
    private static readonly Localization.LocaleText DoesNotFitLabel = Localization.LocaleText.Keyed("Loom.Card.DoesNotFit", "that does not fit this node");
    private static readonly Localization.LocaleText MakeOneLabel = Localization.LocaleText.Keyed("Loom.Card.MakeOne", "Make one");
    private static readonly Localization.LocaleText MayNotChangeLabel = Localization.LocaleText.Keyed("Loom.Card.MayNotChange", "you may not change that node");
    private static readonly Localization.LocaleText NothingMadeLabel = Localization.LocaleText.Keyed("Loom.Card.NothingMade", "Nothing was made");
    private static readonly Localization.LocaleText CouldNotMakeLabel = Localization.LocaleText.Keyed("Loom.Card.CouldNotMake", "it could not be made here");
    private static readonly Localization.LocaleText CallLabel = Localization.LocaleText.Keyed("Loom.Card.Call", "Call");
    private static readonly Localization.LocaleText CurveLabel = Localization.LocaleText.Keyed("Loom.Card.Curve", "Curve");
    private static readonly Localization.LocaleText ImageLabel = Localization.LocaleText.Keyed("Loom.Card.Image", "Image");
    private static readonly Localization.LocaleText ValueLabel = Localization.LocaleText.Keyed("Loom.Card.Value", "Value");
    private static readonly Localization.LocaleText DropTypeLabel = Localization.LocaleText.Keyed("Loom.Card.DropType", "drop {0}");
    private static readonly Localization.LocaleText DragFunctionLabel = Localization.LocaleText.Keyed("Loom.Card.DragFunction", "drag onto a Function");
    private static readonly Localization.LocaleText ReturnsFromLabel = Localization.LocaleText.Keyed("Loom.Card.ReturnsFrom", "returns from {0}");
    private static readonly Localization.LocaleText CallsLabel = Localization.LocaleText.Keyed("Loom.Card.Calls", "calls {0}");
    private static readonly Localization.LocaleText DragStoredLabel = Localization.LocaleText.Keyed("Loom.Card.DragStored", "drag onto a Stored Value");
    private static readonly Localization.LocaleText WritesLabel = Localization.LocaleText.Keyed("Loom.Card.Writes", "writes {0}");
    private static readonly Localization.LocaleText NoneLabel = Localization.LocaleText.Keyed("Loom.Card.None", "none");

    private void BuildOutputWell(Slot content, FontProvider font, ScriptGraphNode node)
    {
        if (!Layout.OutputWell)
            return;
        float top = Layout.PreviewTop;
        float size = ScriptCardLayout.PreviewSize;
        float width = Layout.Width - 20f;
        float row = ScriptEditorStyle.RowHeight;

        var area = content.AddSlot("Material Well");
        Place(area, 10f, top, width, ScriptCardLayout.OutputWellHeight);
        var ground = area.AttachComponent<Image>();
        ground.Tint.Value = new color(DashTheme.Field.r, DashTheme.Field.g, DashTheme.Field.b, 0.45f);
        ground.CornerRadius.Value = 10f;
        area.AttachComponent<Button>();
        var well = area.AttachComponent<ShaderOutputWell>();
        well.Node = node;

        var square = area.AddSlot("Sphere Well");
        Place(square, 0f, 0f, size, size);
        var squareImage = square.AttachComponent<Image>();
        squareImage.Tint.Value = DashTheme.Field;
        squareImage.CornerRadius.Value = 8f;
        square.AttachComponent<Button>();
        var handle = square.AttachComponent<ScriptCardHandle>();
        handle.Node = node;
        handle.Kind = ScriptCardHandleKind.Material;
        handle.Port = "material";
        _handles.Add(handle);
        var pull = square.AttachComponent<ReferenceGripSource>();
        pull.GrabArea.Target = square;
        well.Pull = pull;
        var empty = Builder(square, font).Text(NoMaterialLabel.Resolve(), ScriptEditorStyle.FontSize - 5f, DashTheme.TextMuted);
        Place(empty.RectTransform, 14f, 14f, size - 28f, size - 28f);
        empty.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        empty.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        empty.WordWrap.Value = true;
        well.Empty = empty;

        float radius = size * 0.5f - 18f;
        var sphere = Root.AddLocalSlot("Card Material");
        sphere.LocalPosition.Value = new float3(10f + size * 0.5f, -(top + size * 0.5f), radius + 2f);
        var mesh = sphere.AttachComponent<SphereMesh>();
        mesh.Radius.Value = radius;
        mesh.Segments.Value = 32;
        mesh.Rings.Value = 16;
        var renderer = sphere.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        // the preview draws above its own card, with the whole card still sorted against the world - xlinka
        renderer.TransparencySortRoot = Canvas!.TransparencySortRoot;
        renderer.TransparencySortFirst = Canvas.SortsFirst;
        renderer.SurfaceOverrides.Add(sphere.AttachComponent<ShaderPreviewOrder>());
        sphere.ActiveSelf.Value = false;
        well.Sphere = sphere;
        well.SphereRenderer = renderer;

        float listX = size + 14f;
        float listWidth = width - listX - 8f;
        Label(area, font, DrivesLabel.Resolve().ToUpperInvariant(), listX, 4f, listWidth, 32f, DashTheme.TextMuted, size: ScriptEditorStyle.FontSize - 6f);
        const int rows = 4;
        const float rowHeight = 38f;
        for (int i = 0; i < rows; i++)
        {
            int index = i;
            var button = Builder(area, font).Button(string.Empty, (_, _) => well.SpawnRow(index), DashTheme.Surface);
            button.Slot.Name.Value = "Driven " + i;
            Place(button.Slot, listX, 40f + i * (rowHeight + 2f), listWidth, rowHeight);
            var chip = button.Slot.AddSlot("Chip");
            Place(chip, 10f, (rowHeight - 18f) * 0.5f, 18f, 18f);
            var chipImage = chip.AttachComponent<Image>();
            chipImage.CornerRadius.Value = 9f;
            var label = Label(button.Slot, font, string.Empty, 36f, 0f, listWidth - 44f, rowHeight, DashTheme.Text, size: ScriptEditorStyle.FontSize - 4f);
            button.Slot.ActiveSelf.Value = false;
            well.Rows.Add((button.Slot, chipImage, label));
        }
        well.More = Label(area, font, string.Empty, listX + 10f, 40f + (rows - 1) * (rowHeight + 2f), listWidth - 10f, rowHeight, DashTheme.TextMuted,
            size: ScriptEditorStyle.FontSize - 5f);
        well.None = Label(area, font, ShaderOutputWell.NoneLabel.Resolve(), listX + 4f, 40f, listWidth - 4f, rowHeight, DashTheme.TextMuted,
            size: ScriptEditorStyle.FontSize - 5f);

        var spawn = Builder(area, font).Button(SpawnOrbLabel, (_, _) => well.SpawnOwn(), DashTheme.Accent);
        Place(spawn.Slot, 0f, size + 6f, 180f, row - 10f);
        Label(area, font, DropHintLabel.Resolve(), 194f, size + 6f, width - 198f, row - 10f, DashTheme.TextMuted, size: ScriptEditorStyle.FontSize - 5f);

        var status = Label(area, font, string.Empty, 4f, size + row + 2f, width - 8f, row - 10f, DashTheme.TextDim, size: ScriptEditorStyle.FontSize - 5f);
        status.Slot.ActiveSelf.Value = false;
        well.Status = status;
        var offer = area.AddSlot("Offer");
        Place(offer, 0f, size + row + 2f, width, row - 10f);
        well.OfferText = Label(offer, font, string.Empty, 4f, 0f, width - 236f, row - 10f, DashTheme.Warning, size: ScriptEditorStyle.FontSize - 5f);
        var swap = Builder(offer, font).Button(SwapLabel, (_, _) => well.TakeOffer(true), DashTheme.Accent);
        Place(swap.Slot, width - 228f, 0f, 112f, row - 10f);
        var keep = Builder(offer, font).Button(KeepLabel, (_, _) => well.TakeOffer(false), DashTheme.Surface);
        Place(keep.Slot, width - 110f, 0f, 110f, row - 10f);
        offer.ActiveSelf.Value = false;
        well.OfferRow = offer;
    }

    private void ChangePreviewRange(ScriptGraphNode node, float factor)
    {
        if (node.Board?.View?.PreviewOf(node)?.Material is { } material)
            material.Range *= factor;
        RefreshPreviewControls();
    }

    private void RefreshPreviewControls()
    {
        if (_previewMode == null || _previewMode.IsDestroyed || _node == null)
            return;
        var material = _node.Board?.View?.PreviewOf(_node)?.Material;
        bool curve = material?.Curve ?? true;
        float valueRange = material?.Range ?? 1f;
        if (_previewShownCurve == curve && _previewShownRange == valueRange)
            return;
        _previewShownCurve = curve;
        _previewShownRange = valueRange;
        string mode = (curve ? CurveLabel : ImageLabel).Resolve();
        if (_previewMode.Content.Value != mode) _previewMode.Content.Value = mode;
        if (_previewAxes != null) _previewAxes.ActiveSelf.Value = curve;
        if (_previewRange != null) _previewRange.ActiveSelf.Value = curve;
        string range = valueRange.ToString("G3", CultureInfo.InvariantCulture);
        if (_previewUpper != null && _previewUpper.Content.Value != "+" + range) _previewUpper.Content.Value = "+" + range;
        if (_previewLower != null && _previewLower.Content.Value != "−" + range) _previewLower.Content.Value = "−" + range;
    }

    // problems in red, then notes in warning colour, then a run-time fault
    private void BuildProblems(Slot content, FontProvider font, List<string> problems, IReadOnlyList<string> notes, string? fault, string? stale)
    {
        var lines = new List<(string Text, color Tint)>();
        foreach (var problem in problems)
            lines.Add((problem, ScriptEditorStyle.Problem));
        foreach (var note in notes)
            lines.Add((note, DashTheme.Warning));
        if (fault != null)
            lines.Add((fault, ScriptEditorStyle.Fault));
        // under the card's own first problem, never pushed off the bottom by the rest
        if (stale != null)
            lines.Insert(System.Math.Min(problems.Count, System.Math.Max(0, Layout.ProblemLines - 1)), (stale, DashTheme.Warning));
        for (int i = 0; i < Layout.ProblemLines && i < lines.Count; i++)
        {
            Label(content, font, Shorten(lines[i].Text, 64), 12f, Layout.ProblemTop(i),
                Layout.Width - 24f, ScriptEditorStyle.RowHeight, lines[i].Tint, size: ScriptEditorStyle.FontSize - 3f);
        }
    }

    // what the text form's comment on this node reads as on its card, empty for none
    public static string NoteOf(ScriptGraphNode node)
        => string.IsNullOrEmpty(node.Note.Value) ? string.Empty : Lumora.Script.LoomSharp.LoomNotes.Shown(node.Notes);

    // a sticky strip along the bottom, the comment's own green so it reads as the same words as in the text
    private void BuildNote(Slot content, FontProvider font, ScriptGraphNode node)
    {
        var strip = content.AddSlot("Note");
        Place(strip, 8f, Layout.NoteTop + 4f, Layout.Width - 16f, ScriptEditorStyle.RowHeight - 8f);
        var plate = strip.AttachComponent<Image>();
        plate.Tint.Value = new color(ScriptTextTints.Comment.r, ScriptTextTints.Comment.g, ScriptTextTints.Comment.b, 0.14f);
        plate.CornerRadius.Value = 8f;
        plate.HitTarget.Value = false;
        var mark = strip.AddSlot("Mark");
        Place(mark, 0f, 0f, 5f, ScriptEditorStyle.RowHeight - 8f);
        var bar = mark.AttachComponent<Image>();
        bar.Tint.Value = ScriptTextTints.Comment;
        bar.CornerRadius.Value = 2f;
        bar.HitTarget.Value = false;
        var words = Label(strip, font, "// " + Shorten(NoteOf(node), 60), 14f, 0f, Layout.Width - 40f, ScriptEditorStyle.RowHeight - 8f,
            ScriptTextTints.Comment, size: ScriptEditorStyle.FontSize - 4f);
        words.HitTarget.Value = false;
    }

    private void Handle(Slot content, ScriptGraphNode node, in ScriptCardPort port, float dotX, float top, float left, float width)
    {
        var slot = content.AddSlot("Port " + port.Name);
        Place(slot, left, top, width, ScriptEditorStyle.RowHeight);
        var button = slot.AttachComponent<Button>();
        var handle = slot.AttachComponent<ScriptCardHandle>();
        handle.Node = node;
        handle.Port = port.Name;
        handle.Kind = port.Kind;
        _handles.Add(handle);

        var dot = slot.AddSlot("Dot");
        float size = ScriptEditorStyle.HandleSize;
        Place(dot, dotX - left, (ScriptEditorStyle.RowHeight - size) * 0.5f, size, size);
        var image = dot.AttachComponent<Image>();
        image.Tint.Value = port.Kind == ScriptCardHandleKind.Variable ? DashTheme.Warning : ScriptEditorStyle.Type(port.Type);
        image.CornerRadius.Value = port.Type == null ? 2f : size * 0.5f;
        button.ApplyBackground(image.Tint);
    }

    // the field that names a Function. "deal damage" typed there goes in as dealDamage so the compiler takes it
    private static bool NamesFunction(ScriptGraphNode node, string port)
        => node.ShaderSpace == null && node.Overload?.Definition is { } definition
            && (port == "name" && (definition.Kind == NodeKind.Function || definition.ClrType == typeof(FunctionValue))
                || port == ScriptGraphEditing.FunctionPort && (definition.IsScriptCall || definition.IsScriptRun));

    private void ChooseFunction(string port)
    {
        bool shut = !Layout.OptionsOpen;
        if (shut)
            SetOptionsOpen(true);
        _drawer?.OpenFunctions(port);
        _drawerState.ForOnePick = shut;
    }

    // typed constants get a text field, object inputs get a drop row for reference cards plus a clear button while set
    private void ValueEditor(Slot content, FontProvider font, ScriptGraphNode node, string port, ScriptType type, float x, float top)
    {
        var entry = node.FindValue(port);
        if (typeof(ScriptCollection).IsAssignableFrom(type.ClrType))
        {
            var none = Builder(content, font).Text(NoneLabel.Resolve(), ScriptEditorStyle.FontSize - 3f, DashTheme.TextMuted);
            Place(none.RectTransform, x, top + 3f, EditorWidth, ScriptEditorStyle.RowHeight - 6f);
            none.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            none.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            return;
        }
        // a function cant be dropped in like an object, it gets picked off a list and wired in from a Function Value
        if (type.ClrType == typeof(ScriptFunctionRef))
        {
            // a setting takes no wire, a Stored Value of functions starts with none
            if (node.Overload?.ConnectableInputIndex(port) is null or < 0)
            {
                Label(content, font, NoneLabel.Resolve(), x, top, EditorWidth, ScriptEditorStyle.RowHeight, DashTheme.TextMuted,
                    TextHorizontalAlignment.Center, ScriptEditorStyle.FontSize - 3f);
                return;
            }
            var choose = Builder(content, font).Button(ChooseLabel.Resolve(), (_, _) => ChooseFunction(port), DashTheme.Field);
            choose.Slot.Name.Value = "Choose " + port;
            Place(choose.Slot, x, top + 3f, EditorWidth, ScriptEditorStyle.RowHeight - 6f);
            FitLabel(choose);
            return;
        }
        if (type.Name == "texture" && node.ShaderSpace is { } shaderSpace)
        {
            TextureSlot(content, font, node, shaderSpace, x, top);
            return;
        }
        if (type.ClrType.IsEnum && node.ShaderSpace != null)
        {
            Choice(content, font, node, port, type, x, top);
            return;
        }
        if (!ScriptValueText.IsTyped(type))
        {
            var bound = ScriptValueText.Display(entry);
            // a bound rows target opens in an inspector from here, the field a drive writes or the slot a node reads -xlinka
            var inspected = bound.Length > 0 ? entry?.Reference.Target : null;
            bool inspectable = ElementInspector.CanOpen(inspected);
            var drop = content.AddSlot("Drop " + port);
            Place(drop, x, top + 3f, bound.Length > 0 ? EditorWidth - (inspectable ? 84f : 42f) : EditorWidth, ScriptEditorStyle.RowHeight - 6f);
            var image = drop.AttachComponent<Image>();
            image.Tint.Value = DashTheme.Field;
            image.CornerRadius.Value = 8f;
            drop.AttachComponent<Mask>().ShowShape.Value = true;
            drop.AttachComponent<Button>();
            var receiver = drop.AttachComponent<ScriptPortDrop>();
            receiver.Node = node;
            receiver.Port = port;
            receiver.Type = type;
            if (bound.Length > 0)
            {
                var clear = Builder(content, font).TextColor(DashTheme.Negative).Button("Ø", (_, _) => receiver.Clear(), DashTheme.Field);
                Place(clear.Slot, x + EditorWidth - 40f, top + 3f, 40f, ScriptEditorStyle.RowHeight - 6f);
            }
            if (inspectable)
                InspectButton(content, font, node, inspected!, x + EditorWidth - 82f, top + 3f);
            var dropUi = Builder(drop, font);
            var label = dropUi.Text(bound.Length > 0 ? Shorten(bound, 16) : DropTypeLabel.WithArgs(type.Name).Resolve(), ScriptEditorStyle.FontSize - 3f,
                bound.Length > 0 ? DashTheme.Text : DashTheme.TextMuted);
            Fill(label.Slot);
            label.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            return;
        }

        if (type == ScriptTypes.Bool)
        {
            Flip(content, font, node, port, x, top);
            return;
        }

        // unset shows the port or type default not blank, a blank Constant that evaluates false is misleading
        string fallback = DefaultText(node, port, type);
        var ui = Builder(content, font);
        // string fields are multi line, enter adds a line break and clicking away commits. a Function's name is one word
        bool name = NamesFunction(node, port);
        var input = ui.TextInput(Shown(entry, fallback), name ? ScriptCardDrawer.NameHint.Resolve() : Placeholder(node, port, type), null,
            type == ScriptTypes.String && !name, DashTheme.Field);
        Place(input.Slot, x, top + 3f, EditorWidth, ScriptEditorStyle.RowHeight - 6f);
        ClipField(input);
        string before = string.Empty;
        double start = 0d;
        // nodes that call this Function by name, collected before the first key changes the name
        List<ScriptGraphNode>? namers = null;
        bool number = ScriptValueText.IsNumber(type);
        if (number)
            input.Tip.Value = FieldMath.Tip;
        input.EditingStarted += _ =>
        {
            _editing++;
            before = node.IsDestroyed ? string.Empty : node.FindValue(port)?.Json.Value ?? string.Empty;
            namers = name && node.Overload?.Definition.Kind == NodeKind.Function ? ScriptGraphEditing.NamersOf(node) : null;
            if (number)
                start = StartNumber(node, port, fallback);
        };
        input.EditingChanged += (_, text) => Apply(node, port, type, name ? ScriptGraphEditing.PlainName(text) : text, fallback, start);
        input.FocusLost += (_, text) =>
        {
            _editing = System.Math.Max(0, _editing - 1);
            Apply(node, port, type, name ? ScriptGraphEditing.PlainName(text) : text, fallback, start);
            if (namers is { Count: > 0 } && !node.IsDestroyed)
                ScriptGraphEditing.FollowName(node, namers, () => RecordSession(node, port, before));
            else
                RecordSession(node, port, before);
            if (!node.IsDestroyed && !input.IsDestroyed)
            {
                var shown = Shown(node.FindValue(port), fallback);
                if (input.Text.Value != shown)
                    input.Text.Value = shown;
                if (number && !string.IsNullOrWhiteSpace(text) && FieldMath.Evaluate(text, start) is { Ok: false } refused)
                    FieldHint.Show(input, text, refused.Hint, () => input.Text.Value = Shown(node.FindValue(port), fallback));
            }
        };
    }

    // same field as a row in the node's inspector section
    internal static void InspectorField(UIBuilder ui, ScriptGraphNode node, string port, ScriptType type)
    {
        InspectorUI.FixedRow(ui.Root, port, InspectorStats.RowHeight, out var row, ui.Root);
        row.PushStyle();
        row.MinWidth(150f);
        row.PreferredWidth(190f);
        row.FlexibleWidth(0f);
        var label = row.Text(port, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        row.PopStyle();

        row.PushStyle();
        row.FlexibleWidth(1f);
        string fallback = DefaultText(node, port, type);
        var input = row.TextInput(Shown(node.FindValue(port), fallback), Placeholder(node, port, type), null, type == ScriptTypes.String, DashTheme.Field);
        row.PopStyle();
        string before = string.Empty;
        double start = 0d;
        input.EditingStarted += _ =>
        {
            before = node.IsDestroyed ? string.Empty : node.FindValue(port)?.Json.Value ?? string.Empty;
            start = ScriptValueText.IsNumber(type) ? StartNumber(node, port, fallback) : 0d;
        };
        input.EditingChanged += (_, text) => Apply(node, port, type, text, fallback, start);
        input.FocusLost += (_, text) =>
        {
            Apply(node, port, type, text, fallback, start);
            RecordSession(node, port, before);
        };
    }

    private static double StartNumber(ScriptGraphNode node, string port, string fallback)
        => double.TryParse(node.IsDestroyed ? fallback : Shown(node.FindValue(port), fallback),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value)
            && double.IsFinite(value) ? value : 0d;

    private static string Shown(ScriptGraphValue? entry, string fallback)
    {
        var shown = ScriptValueText.Display(entry);
        return shown.Length == 0 ? fallback : shown;
    }

    // unset value text = the port default, else the types zero. strings show none
    private static string DefaultText(ScriptGraphNode node, string port, ScriptType type)
    {
        if (type == ScriptTypes.String || UnwiredValue(node, port, type) != null)
            return string.Empty;
        if (type.ClrType == typeof(ScriptBigInt))
            return "0";
        var overload = node.Overload;
        int index = overload?.InputIndex(port) ?? -1;
        object? value = index >= 0 && overload!.Inputs[index].HasDefault ? overload.Inputs[index].Default : null;
        try
        {
            value ??= type.ClrType.IsValueType ? Activator.CreateInstance(type.ClrType) : null;
            return value == null ? string.Empty : ScriptTextForm.Format(type, value);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidCastException or NotSupportedException)
        {
            return string.Empty;
        }
    }

    private static NodePort? UnwiredValue(ScriptGraphNode node, string port, ScriptType type)
    {
        var overload = node.Overload;
        int index = overload?.InputIndex(port) ?? -1;
        return index >= 0 && !type.IsHandle && overload!.Inputs[index] is { TellsUnwired: true } tells ? tells : null;
    }

    private static string Placeholder(ScriptGraphNode node, string port, ScriptType type)
        => UnwiredValue(node, port, type) is { } tells ? tells.Unset ?? type.Name : type.Name;

    private void Flip(Slot content, FontProvider font, ScriptGraphNode node, string port, float x, float top)
    {
        bool on = CurrentBool(node, port);
        var button = Builder(content, font).Button(on ? "true" : "false", (_, _) => FlipValue(node, port),
            on ? DashTheme.Accent : DashTheme.Field);
        Place(button.Slot, x, top + 3f, EditorWidth, ScriptEditorStyle.RowHeight - 6f);
    }

    private static bool CurrentBool(ScriptGraphNode node, string port)
    {
        if (node.FindValue(port) is { } entry && !string.IsNullOrEmpty(entry.Json.Value))
        {
            try
            {
                return GraphValue.ParseJson(entry.Json.Value).Bool;
            }
            catch (GraphFormatException)
            {
            }
        }
        var overload = node.Overload;
        int index = overload?.InputIndex(port) ?? -1;
        return index >= 0 && overload!.Inputs[index].Default is true;
    }

    private static void FlipValue(ScriptGraphNode node, string port)
    {
        if (node.IsDestroyed)
            return;
        string before = node.FindValue(port)?.Json.Value ?? string.Empty;
        try
        {
            node.SetValue(port, GraphValue.Of(!CurrentBool(node, port)));
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        RecordSession(node, port, before);
    }

    private void TextureSlot(Slot content, FontProvider font, ScriptGraphNode node, ScriptGraphSpace space, float x, float top)
    {
        float height = ScriptEditorStyle.RowHeight - 6f;
        var slot = content.AddSlot("Texture");
        Place(slot, x, top + 3f, EditorWidth, height);
        var well = slot.AttachComponent<Image>();
        well.Tint.Value = DashTheme.Field;
        well.CornerRadius.Value = 8f;
        slot.AttachComponent<Mask>().ShowShape.Value = true;
        slot.AttachComponent<Button>();

        float side = height - 4f;
        var frame = slot.AddSlot("Checker");
        Place(frame, 2f, 2f, side, side);
        var checker = frame.AttachComponent<Lumora.Core.Assets.CheckerTextureProvider>();
        checker.Width.Value = 16;
        checker.Height.Value = 16;
        checker.CellSize.Value = 4;
        checker.ColorA.Value = new color(0.20f, 0.20f, 0.24f, 1f);
        checker.ColorB.Value = new color(0.12f, 0.12f, 0.15f, 1f);
        frame.AttachComponent<RawImage>().Texture.Target = checker;
        var picture = frame.AddSlot("Picture");
        Fill(picture);
        var raw = picture.AttachComponent<RawImage>();

        var label = Builder(slot, font).Text(string.Empty, ScriptEditorStyle.FontSize - 3f, DashTheme.TextMuted);
        Place(label.RectTransform, side + 8f, 0f, EditorWidth - side - 10f, height);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;

        string? name = null;
        if (node.FindValue("name") is { } named && !string.IsNullOrEmpty(named.Json.Value))
        {
            try
            {
                name = GraphValue.ParseJson(named.Json.Value).String;
            }
            catch (GraphFormatException)
            {
            }
        }
        var receiver = slot.AttachComponent<ShaderTextureSlot>();
        receiver.Space = space;
        receiver.Uniform = Lumora.Shading.ImageTexture.UniformName(node.NodeId.Value ?? string.Empty, name);
        receiver.Picture = raw;
        receiver.Label = label;
    }

    // shader node setting with arrows either side to step its choices, faster in VR than typing
    // Opaque/Cutout/Transparent
    private void Choice(Slot content, FontProvider font, ScriptGraphNode node, string port, ScriptType type, float x, float top)
    {
        float height = ScriptEditorStyle.RowHeight - 6f;
        var ui = Builder(content, font);
        var previous = ui.Button("\u2039", (_, _) => StepChoice(node, port, type, -1), DashTheme.Field);
        Place(previous.Slot, x, top + 3f, 38f, height);
        var shown = Builder(content, font).Text(CurrentChoice(node, port, type), ScriptEditorStyle.FontSize - 2f, DashTheme.Text);
        Place(shown.RectTransform, x + 40f, top + 3f, EditorWidth - 80f, height);
        shown.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        shown.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        shown.AutoSizeHorizontal.Value = true;
        shown.AutoSizeFloor.Value = 14f;
        var next = ui.Button("\u203a", (_, _) => StepChoice(node, port, type, 1), DashTheme.Field);
        Place(next.Slot, x + EditorWidth - 38f, top + 3f, 38f, height);
    }

    private static string CurrentChoice(ScriptGraphNode node, string port, ScriptType type)
    {
        var names = Enum.GetNames(type.ClrType);
        if (node.FindValue(port) is { } entry && !string.IsNullOrEmpty(entry.Json.Value))
        {
            try
            {
                if (GraphValue.ParseJson(entry.Json.Value).String is { } text)
                {
                    foreach (var name in names)
                    {
                        if (string.Equals(name, text, StringComparison.OrdinalIgnoreCase))
                            return name;
                    }
                }
            }
            catch (GraphFormatException)
            {
            }
        }
        var overload = node.Overload;
        int index = overload?.InputIndex(port) ?? -1;
        return index >= 0 && overload!.Inputs[index].Default is { } fallback ? fallback.ToString() ?? names[0] : names[0];
    }

    private static void InspectButton(Slot content, FontProvider font, ScriptGraphNode node, IWorldElement target, float x, float y)
    {
        var button = Builder(content, font).Button(string.Empty, (button, _) =>
        {
            var at = button.Slot;
            if (!node.IsDestroyed && at != null && !at.IsDestroyed)
                ElementInspector.Open(node.World, target, at.GlobalPosition);
        }, DashTheme.Field);
        button.Slot.Name.Value = "Inspect";
        Place(button.Slot, x, y, 40f, ScriptEditorStyle.RowHeight - 6f);
        var glyph = button.Slot.AddSlot("Glass");
        var rect = glyph.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-9f, -9f);
        rect.OffsetMax.Value = new float2(9f, 9f);
        var picture = glyph.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.AllowCompression.Value = false;
        picture.MaxSizeOverride.Value = -1;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/inspect.svg");
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = DashTheme.TextDim;
    }

    private static void StepChoice(ScriptGraphNode node, string port, ScriptType type, int step)
    {
        if (node.IsDestroyed)
            return;
        var names = Enum.GetNames(type.ClrType);
        int at = System.Math.Max(0, Array.IndexOf(names, CurrentChoice(node, port, type)));
        string chosen = names[((at + step) % names.Length + names.Length) % names.Length];
        string before = node.FindValue(port)?.Json.Value ?? string.Empty;
        try
        {
            node.SetValue(port, GraphValue.Of(chosen));
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        if (node.FindValue(port) is { } entry && entry.Json.Value != before)
            InspectorUndo.Record(node, new FieldEditUndoBatch(entry.Json, before, entry.Json.Value, ScriptGraphEditing.ValueStep));
    }

    private static void Apply(ScriptGraphNode node, string port, ScriptType type, string text, string fallback = "", double start = 0d)
    {
        if (node.IsDestroyed)
            return;
        try
        {
            var entry = node.FindValue(port);
            string current = entry?.Json.Value ?? string.Empty;
            bool bound = entry != null && !entry.Reference.Value.IsNull;
            // nothing differs from what the node holds, so a field only visited changes nothing
            if (text == ScriptValueText.Display(entry) || (current.Length == 0 && !bound && text == fallback && fallback.Length > 0))
                return;
            // strings keep exactly what was typed, an emptied one is "". any other type left blank clears the value
            if (type != ScriptTypes.String && string.IsNullOrWhiteSpace(text))
            {
                if (current.Length > 0 || bound)
                    node.ClearValue(port);
            }
            else if (ScriptValueText.TryParse(text, type, start, out var value, out _) && (value.ToJson() != current || bound))
            {
                node.SetValue(port, value);
            }
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void RecordSession(ScriptGraphNode node, string port, string before)
    {
        if (node.IsDestroyed)
            return;
        var entry = node.FindValue(port);
        if (entry != null && entry.Json.Value != before)
            InspectorUndo.Record(node, new FieldEditUndoBatch(entry.Json, before, entry.Json.Value, ScriptGraphEditing.ValueStep));
    }

    private static string PointsAt(ScriptGraphNode node, ScriptGraphNode? target)
    {
        var kind = node.Overload?.Definition.Kind;
        if (kind is NodeKind.Return or NodeKind.CallFunction or NodeKind.EvaluateFunction)
        {
            if (target == null)
                return DragFunctionLabel.Resolve();
            return (kind == NodeKind.Return ? ReturnsFromLabel : CallsLabel).WithArgs(VariableName(target)).Resolve();
        }
        return (target == null ? DragStoredLabel : WritesLabel.WithArgs(VariableName(target))).Resolve();
    }

    private static string VariableName(ScriptGraphNode variable)
    {
        var name = variable.FindValue("name");
        var text = ScriptValueText.Display(name);
        return text.Length > 0 ? text : variable.Title;
    }

    internal static UIBuilder Builder(Slot slot, FontProvider font)
    {
        var ui = new UIBuilder(slot);
        ui.Font(font).FontSize(ScriptEditorStyle.FontSize).TextColor(DashTheme.Text).ForegroundColor(DashTheme.Accent)
            .BackgroundColor(DashTheme.Surface).CornerRadius(8f);
        return ui;
    }

    internal static Text Label(Slot parent, FontProvider font, string value, float x, float y, float width,
        float height, color tint, TextHorizontalAlignment alignment = TextHorizontalAlignment.Left, float size = ScriptEditorStyle.FontSize)
    {
        var text = Builder(parent, font).Text(value, size, tint);
        text.Slot.Name.Value = "Label " + value;
        Place(text.RectTransform, x, y, width, height);
        text.ClipToRect.Value = true;
        text.WordWrap.Value = false;
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeFloor.Value = 16f;
        text.HorizontalAlignment.Value = alignment;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return text;
    }

    internal static void ClipField(TextInput input)
    {
        input.Slot.AttachComponent<Mask>().ShowShape.Value = true;
        var text = input.Slot.FindChild("Text")?.GetComponent<Text>();
        if (text != null)
        {
            text.Size.Value = ScriptEditorStyle.FontSize - 2f;
            text.WordWrap.Value = false;
            text.KeepCaretVisible.Value = true;
        }
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 3)] + "...";

    internal static void Place(Slot slot, float x, float y, float w, float h)
        => Place(slot.GetComponent<RectTransform>() ?? slot.AttachComponent<RectTransform>(), x, y, w, h);

    // top-left anchored, y down from the parent's top edge
    private static void Place(RectTransform? rect, float x, float y, float w, float h)
    {
        if (rect == null)
            return;
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0f, 1f);
        rect.OffsetMin.Value = new float2(x, -(y + h));
        rect.OffsetMax.Value = new float2(x + w, -y);
    }

    private static void Fill(Slot slot)
    {
        var rect = slot.GetComponent<RectTransform>() ?? slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = rect.OffsetMax.Value = float2.Zero;
    }
}
