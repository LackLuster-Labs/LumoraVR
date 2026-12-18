// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// your own profile as a page of its own: the parts down the side, the part you are on in the middle, how others will
// see it on the right, and one save for all of it -xlinka
[ComponentCategory("Hidden")]
public sealed partial class ProfileScreen : WidgetScreen
{
    internal enum Section
    {
        Pictures,
        Name,
        About,
        Badges,
        Privacy,
        Support,
    }

    private static readonly (Section Section, string Icon, LocaleText Word)[] Parts =
    {
        (Section.Pictures, "image", ProfileLocale.SectionPictures),
        (Section.Name, "nameplate", ProfileLocale.SectionName),
        (Section.About, "document", PeopleLocale.EditSectionAbout),
        (Section.Badges, "star", PeopleLocale.SectionBadges),
        (Section.Privacy, "lock", ProfileLocale.SectionPrivacy),
        (Section.Support, "shield", ProfileLocale.SectionSupport),
    };

    private const float Side = 22f;
    private const float HeadTop = 16f;
    private const float HeadTall = 62f;
    private const float FootTall = 62f;
    private const float PreviewWide = 310f;
    // the middle needs about this much or the forms crowd, the preview column goes before that
    private const float PreviewUnder = 820f;
    private const float Gap = 10f;

    private SettingsFonts _fontSet = new();
    private BigSideList? _side;
    private Slot? _middle;
    private Text? _title;
    private Text? _sub;
    private Slot? _paneHost;
    private BigPane? _pane;
    private Slot? _note;
    private Text? _noteText;
    private readonly Dictionary<Section, Slot> _columns = new();
    private Slot? _foot;
    private RoundedPanel? _footDot;
    private Text? _footText;
    private BigAction? _saveButton;
    private BigAction? _cancelButton;
    private Slot? _previewHost;
    private Slot? _previewRule;

    private Section _section = Section.Pictures;
    private float2 _laidFor;
    private float _middleWidth;
    private bool _showing;
    private bool _paint = true;
    private ISocialService? _bound;

    internal Section Showing => _section;
    internal BigSideList? SideList => _side;
    internal BigAction? SaveButton => _saveButton;
    internal BigAction? CancelButton => _cancelButton;
    internal string FootShown => _footText?.Content.Value ?? string.Empty;

    protected internal override bool ToEdges => true;

    private static ISocialService? Social => Engine.Current?.Social;

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        var dash = _dashboard;
        if (dash == null)
            return;
        _fontSet = new SettingsFonts { Regular = dash.Font.Target, Semibold = dash.FontSemibold.Target, Bold = dash.FontBold.Target };
        var root = builder.Current;
        root.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(root, DashTheme.Panel, color.Transparent, 0f);

        _side = new BigSideList(dash, root, ActionColour.Of(ActionColour.Profile), id => ShowSection((Section)id));
        foreach (var (section, icon, word) in Parts)
            _side.Add((int)section, icon, word);

        _middle = SettingsUI.Fill(_side.Content, "Middle");
        _title = SettingsUI.Label(_middle, "Title", BoldFont, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(HeadTop + 28f)), new float2(-Side, -HeadTop), shrinkToFit: true);
        _sub = SettingsUI.Label(_middle, "Sub", BodyFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(HeadTop + 50f)), new float2(-Side, -(HeadTop + 30f)), shrinkToFit: true);

        _paneHost = SettingsUI.Fill(_middle, "Pane", Side, FootTall + 4f, Side, HeadTop + HeadTall);
        _pane = new BigPane(_paneHost);
        foreach (var (section, _, _) in Parts)
        {
            var column = SettingsUI.Child(_pane.Content, section.ToString(), new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -400f), float2.Zero);
            var stack = column.AttachComponent<VerticalLayout>();
            stack.Spacing.Value = 8f;
            stack.PaddingBottom.Value = 12f;
            stack.StretchWidth.Value = true;
            stack.StretchHeight.Value = false;
            stack.MainAlignment.Value = MainAxisAlignment.Start;
            column.ActiveSelf.Value = false;
            _columns[section] = column;
        }
        BuildPictures(_columns[Section.Pictures]);
        BuildName(_columns[Section.Name]);
        BuildAbout(_columns[Section.About]);
        BuildBadges(_columns[Section.Badges]);
        BuildPrivacy(_columns[Section.Privacy]);
        BuildSupport(_columns[Section.Support]);

        _note = SettingsUI.Fill(_middle, "Note", Side, FootTall, Side, HeadTop + HeadTall);
        _noteText = SettingsUI.Label(_note, "Words", BodyFont, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -60f), float2.Zero);
        _noteText.WordWrap.Value = true;
        _noteText.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _note.ActiveSelf.Value = false;

        BuildPicker(_middle);
        BuildFoot(_middle);
        BuildPreview(_side.Content);
        ShowSection(_section);
    }

    private void BuildFoot(Slot middle)
    {
        _foot = SettingsUI.Child(middle, "Foot", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FootTall));
        _foot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_foot, BigPaint.Mix(DashTheme.Panel, DashTheme.Field, 0.5f), color.Transparent, 0f);
        var rule = SettingsUI.Child(_foot, "Rule", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -1f), float2.Zero);
        rule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        var dot = SettingsUI.Child(_foot, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Side, -4f), new float2(Side + 8f, 4f));
        _footDot = SettingsUI.Panel(dot, DashTheme.Warning, color.Transparent, 4f);
        _footText = SettingsUI.Label(_foot, "Words", BodyFont, DashTheme.FontSmall, DashTheme.Warning, TextHorizontalAlignment.Left,
            float2.Zero, new float2(1f, 1f), new float2(Side + 16f, 6f), new float2(-260f, -6f));
        _footText.WordWrap.Value = true;
        _footText.HitTarget.Value = false;
        var save = SettingsUI.Child(_foot, "Save", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(Side + 118f), -BigAction.Height * 0.5f), new float2(-Side, BigAction.Height * 0.5f));
        _saveButton = new BigAction(_dashboard!, save, "check", PeopleLocale.Save, DashTheme.Accent, BigAction.Look.Main, Save, centred: true);
        var cancel = SettingsUI.Child(_foot, "Cancel", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(Side + 118f + 10f + 110f), -BigAction.Height * 0.5f), new float2(-(Side + 128f), BigAction.Height * 0.5f));
        _cancelButton = new BigAction(_dashboard!, cancel, string.Empty, PeopleLocale.Cancel, DashTheme.TextDim, BigAction.Look.Plain, CancelPressed, centred: true);
    }

    // SECTIONS

    internal void ShowSection(Section section)
    {
        _section = section;
        if (_side == null)
            return;
        DropPicker();
        _side.Select((int)section);
        foreach (var (each, column) in _columns)
            ListingStyle.SetActive(column, each == section);
        var (word, sub) = section switch
        {
            Section.Pictures => (ProfileLocale.SectionPictures, ProfileLocale.SubPictures),
            Section.Name => (ProfileLocale.SectionName, ProfileLocale.SubName),
            Section.About => (PeopleLocale.EditSectionAbout, ProfileLocale.SubAbout),
            Section.Badges => (PeopleLocale.SectionBadges, ProfileLocale.SubBadges),
            Section.Privacy => (ProfileLocale.SectionPrivacy, ProfileLocale.SubPrivacy),
            _ => (ProfileLocale.SectionSupport, ProfileLocale.SubSupport),
        };
        LocaleTextRegistry.Bind(_title!, word);
        LocaleTextRegistry.Bind(_sub!, sub);
        _pane?.ToTop();
        _paint = true;
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    // FRAME

    protected override void OnShow()
    {
        base.OnShow();
        _showing = true;
        _paint = true;
        _laidFor = float2.Zero;
        Load();
    }

    protected override void OnHide()
    {
        base.OnHide();
        _showing = false;
        DropPicker();
        DropPlate();
        FlushTyping();
    }

    public override void OnDestroy()
    {
        DropPlate();
        Bind(null);
        base.OnDestroy();
    }

    private void Bind(ISocialService? social)
    {
        if (ReferenceEquals(social, _bound))
            return;
        if (_bound != null)
            _bound.ProfileChanged -= OnProfileChanged;
        _bound = social;
        if (social != null)
            social.ProfileChanged += OnProfileChanged;
    }

    // another machine or a staff gift moved it, the page follows unless the draft has changes of its own
    private void OnProfileChanged(string userId)
    {
        if (IsDestroyed || !_showing || userId != Social?.SelfId)
            return;
        Load();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_showing || _side == null || Slot == null || !Slot.ActiveSelf.Value)
            return;
        Bind(Social);
        if (RectTransform?.ArrangedRect is { width: > 101f } rect && (rect.width != _laidFor.x || rect.height != _laidFor.y))
        {
            _laidFor = new float2(rect.width, rect.height);
            Lay();
        }
        StepPicker();
        StepPlate(delta);
        if (_paint)
        {
            _paint = false;
            Paint();
        }
        Measure();
        LayPreview();
    }

    private void Lay()
    {
        if (_side == null || _middle == null || _previewHost == null)
            return;
        _side.Layout(_laidFor.x, _laidFor.y);
        float content = _laidFor.x - (_side.Folded ? 0f : BigSideList.Width);
        bool preview = !_side.Folded && content >= PreviewUnder;
        ListingStyle.SetActive(_previewHost, preview);
        ListingStyle.SetActive(_previewRule!, preview);
        SettingsUI.SetOffsets(SettingsUI.Rect(_middle), float2.Zero, new float2(preview ? -PreviewWide : 0f, 0f));
        _middleWidth = (preview ? content - PreviewWide : content) - Side * 2f;
        LayColours();
        _paint = true;
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private void Measure()
    {
        if (_pane == null || _paneHost == null || !_columns.TryGetValue(_section, out var column))
            return;
        float room = SettingsUI.Rect(_paneHost).ArrangedRect.height;
        float tall = HeightOf(column);
        if (MathF.Abs(tall - _pane.ContentHeight) > 0.5f)
        {
            SettingsUI.SetOffsets(SettingsUI.Rect(column), new float2(0f, -tall), float2.Zero);
            _pane.SetHeight(tall, room);
        }
    }

    private static float HeightOf(Slot column)
    {
        var rect = SettingsUI.Rect(column);
        float top = rect.ArrangedRect.yMax;
        float bottom = top;
        foreach (var child in column.Children)
        {
            if (child.ActiveSelf.Value && child.GetComponent<RectTransform>() is { } part && part.ArrangedRect.height < 5000f)
                bottom = MathF.Min(bottom, part.ArrangedRect.yMin);
        }
        return MathF.Ceiling(top - bottom) + 12f;
    }

    private void Close()
    {
        var dash = _dashboard ?? ResolveDashboard();
        if (dash == null)
            return;
        if (InMenu && dash.Quick is { } menu)
        {
            menu.CloseGuest();
            return;
        }
        if (dash.WindowOf(this) is { } window)
            dash.Workspace?.Close(window);
    }

    // BUILDING BITS

    private Text Heading(Slot column, string name, in LocaleText word)
    {
        var text = QuickCentre.Word(column, name, SemiboldFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left);
        LocaleTextRegistry.Bind(text, word);
        var size = text.Slot.AttachComponent<LayoutElement>();
        size.MinHeight.Value = 26f;
        size.PreferredHeight.Value = 26f;
        text.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        return text;
    }

    private Text Words(Slot column, string name, float size, in color tint, IAssetProvider<FontSet>? font = null)
    {
        var text = QuickCentre.Word(column, name, font ?? BodyFont, size, tint, TextHorizontalAlignment.Left);
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    private static Slot Card(Slot column, string name, float pad, float spacing)
    {
        var slot = column.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var stack = slot.AttachComponent<VerticalLayout>();
        stack.Spacing.Value = spacing;
        stack.PaddingLeft.Value = pad;
        stack.PaddingRight.Value = pad;
        stack.PaddingTop.Value = pad;
        stack.PaddingBottom.Value = pad;
        stack.StretchWidth.Value = true;
        stack.StretchHeight.Value = false;
        slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        return slot;
    }

    private BigAction Button(Slot row, string name, string icon, in LocaleText word, in color hue, BigAction.Look look, Action press, float width = 0f)
    {
        var slot = QuickCentre.Box(row, name, width > 0f ? width : BigAction.WidthFor(word.Resolve()) + 8f, BigAction.Height);
        return new BigAction(_dashboard!, slot, icon, word, hue, look, press);
    }

    private TextInput Field(Slot column, string name, string placeholder, int max, float tall = 36f)
    {
        var box = QuickCentre.Box(column, name, 0f, tall);
        box.GetComponent<LayoutElement>()!.FlexibleWidth.Value = 1f;
        var input = DashTextField.Attach(box, BodyFont, DashTheme.FontBody, placeholder, max);
        input.SubmitOnBlur.Value = true;
        return input;
    }

    private void FlushTyping()
    {
        var typing = TextInput.Focused;
        if (typing != null && !typing.IsDestroyed && typing.Slot != null && Slot != null && typing.Slot.IsDescendantOf(Slot))
            typing.Unfocus();
    }
}
