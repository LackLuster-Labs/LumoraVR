// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Files;

// Page and scroll are local. Rich text stays off; only one page is drawn at a time.
[ComponentCategory("Assets/Files")]
public sealed class TextSheet : CarriedFile
{
    private const float Pad = 16f;
    private const float HeaderHeight = 70f;
    private const float FooterHeight = 44f;

    private static readonly LocaleText Loading = "Files.Text.Loading".AsLocale("Fetching the text…");
    private static readonly LocaleText Unavailable = "Files.Text.Unavailable".AsLocale("This text isn't available right now.");
    private static readonly LocaleText NotText = "Files.Text.NotText".AsLocale("This doesn't hold readable text. Save a copy to look at it elsewhere.");
    private static readonly LocaleText PageLine = "Files.Text.Page".AsLocale("Page {0} of {1}");
    private static readonly LocaleText Prev = "Files.Text.Prev".AsLocale("Back");
    private static readonly LocaleText Next = "Files.Text.Next".AsLocale("Next");
    private static readonly LocaleText Copy = "Files.Text.Copy".AsLocale("Copy all");
    private static readonly LocaleText Copied = "Files.Text.Copied".AsLocale("Copied to your clipboard");
    private static readonly LocaleText Lines = "Files.Text.Lines".AsLocale("{0} lines");
    private static readonly LocaleText Partial = "Files.Text.Partial".AsLocale("The first {0} of {1}");

    public readonly AssetRef<TextFileAsset> Source;
    [Quantity(typeof(Lumora.Script.DataSizeKind))]
    public readonly Sync<long> WholeSize;

    protected override float2 CanvasSize => new float2(660f, 820f);
    protected override float PanelWidth => 0.44f;

    private RoundedPanel? _tile;
    private Text? _badge, _name, _meta, _body, _pageLine, _notice;
    private ScrollRect? _scroll;
    private DashScrollbar? _scrollbar;
    private RectTransform? _viewport, _contentRect;
    private Slot? _prev, _next, _pageSlot;
    private int _page;
    private int _shownVersion = -1;
    private int _shownPage = -1;
    private int _pageCount;
    private bool _mono;

    public TextSheet()
    {
        Source = new AssetRef<TextFileAsset>(this);
        WholeSize = new Sync<long>(this, 0L);
    }

    private static bool WantsMono(string name) => FileNames.Extension(name) switch
    {
        ".json" or ".xml" or ".yaml" or ".yml" or ".toml" or ".ini" or ".csv" or ".tsv" or ".log" or ".cfg" or ".conf"
            or ".cs" or ".py" or ".lua" or ".js" or ".c" or ".h" or ".cpp" or ".hpp" or ".rs" or ".go" or ".java" or ".html" or ".css" => true,
        _ => false,
    };

    protected override void BuildFace(Slot content)
    {
        var tile = Box(content, "Tile", Pad, Pad, 54f, 54f);
        _tile = SettingsUI.Panel(tile, DashTheme.Field, color.Transparent, DashTheme.RadiusControl);
        _badge = SettingsUI.FillLabel(tile, "Badge", StrongFont, DashTheme.FontSmall, DashTheme.Backdrop, TextHorizontalAlignment.Center, shrinkToFit: true);

        float x = Pad + 54f + 12f;
        float width = CanvasSize.x - x - Pad;
        _name = SettingsUI.Label(content, "Name", StrongFont, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(Pad + 30f)), new float2(x + width, -Pad));
        _meta = SettingsUI.Label(content, "Meta", RegularFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(Pad + 54f)), new float2(x + width, -(Pad + 32f)));

        var well = SettingsUI.Child(content, "Well", float2.Zero, float2.One,
            new float2(Pad, Pad + FooterHeight + 8f), new float2(-Pad, -(Pad + HeaderHeight)));
        SettingsUI.Panel(well, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusCard);

        var viewportSlot = SettingsUI.Child(well, "Viewport", float2.Zero, float2.One,
            new float2(0f, 0f), new float2(-(DashScrollbar.Width + 10f), 0f));
        _viewport = viewportSlot.GetComponent<RectTransform>();
        viewportSlot.AttachComponent<Mask>();
        _scroll = viewportSlot.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _scroll.ScrollChanged += (_, _) => _scrollbar?.Refresh();
        // a drag has to land on something for the scroll to take it, the text below takes no pointer
        viewportSlot.AttachComponent<Image>().Tint.Value = new color(0f, 0f, 0f, 0f);

        var contentSlot = viewportSlot.AddSlot("Content");
        _contentRect = contentSlot.AttachComponent<RectTransform>();
        _contentRect.AnchorMin.Value = new float2(0f, 1f);
        _contentRect.AnchorMax.Value = new float2(1f, 1f);
        _contentRect.OffsetMin.Value = new float2(0f, -100f);
        _contentRect.OffsetMax.Value = float2.Zero;
        contentSlot.AttachComponent<ScrollContentSizer>();
        contentSlot.AttachComponent<GraphicChunkRoot>().ScrollContent = true;
        var column = contentSlot.AttachComponent<VerticalLayout>();
        column.PaddingLeft.Value = 14f;
        column.PaddingRight.Value = 10f;
        column.PaddingTop.Value = 12f;
        column.PaddingBottom.Value = 16f;
        column.ForceExpandHeight.Value = false;
        column.ForceExpandWidth.Value = true;
        _scroll.Content.Target = _contentRect;

        _mono = WantsMono(SafeName);
        var bodySlot = contentSlot.AddSlot("Body");
        bodySlot.AttachComponent<RectTransform>();
        _body = bodySlot.AttachComponent<Text>();
        _body.Font.Target = (_mono ? MonoFont : RegularFont)!;
        _body.Size.Value = _mono ? DashTheme.FontSmall : DashTheme.FontBody;
        _body.Color.Value = DashTheme.Text;
        _body.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _body.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _body.WordWrap.Value = true;
        _body.RichText.Value = false;
        _body.InteractionTarget.Value = false;

        _scrollbar = DashScrollbar.OnRightEdge(well, 4f, 4f, 4f);
        _scrollbar.Bind(_scroll, _viewport, _contentRect);

        _notice = SettingsUI.FillLabel(viewportSlot, "Notice", RegularFont, DashTheme.FontBody, DashTheme.TextDim);
        _notice.WordWrap.Value = true;

        BuildFooter(content);
    }

    private void BuildFooter(Slot content)
    {
        float y = Pad;
        float h = FooterHeight;
        _prev = BoxFromBottom(content, "Prev", Pad, y, 76f, h);
        ActionButton(_prev, Prev, () => Turn(-1));
        _pageSlot = BoxFromBottom(content, "PageLine", Pad + 80f, y, 116f, h);
        _pageLine = SettingsUI.FillLabel(_pageSlot, "Text", RegularFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center, shrinkToFit: true);
        _next = BoxFromBottom(content, "Next", Pad + 200f, y, 76f, h);
        ActionButton(_next, Next, () => Turn(1));

        float right = CanvasSize.x - Pad;
        var save = BoxFromBottom(content, "Save", right - 150f, y, 150f, h);
        ActionButton(save, SaveLabel, PressSave, primary: true);
        var copy = BoxFromBottom(content, "Copy", right - 150f - 8f - 96f, y, 96f, h);
        ActionButton(copy, Copy, PressCopy);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Face == null)
            return;
        ShowText();
        _scrollbar?.Refresh();
    }

    private void ShowText()
    {
        var asset = Source.Asset;
        if (asset == null || asset.Text == null)
        {
            var provider = Source.Target as IUrlAssetProvider;
            bool failed = provider != null && (provider.LoadFailure != null
                || (provider.SourceUrl != null && !StoredFiles.IsStoreAddress(provider.SourceUrl)));
            if (_shownVersion != -2)
            {
                _shownVersion = -2;
                SetText(_body, string.Empty);
                SetActive(_notice?.Slot, true);
            }
            SetText(_notice, (failed ? Unavailable : Loading).Resolve());
            return;
        }

        int version = asset.Version;
        if (version == _shownVersion && _page == _shownPage)
            return;
        _shownVersion = version;
        _shownPage = _page;
        _pageCount = asset.PageCount;
        if (asset.WasBinary)
        {
            SetText(_notice, NotText.Resolve());
            SetActive(_notice?.Slot, true);
            SetText(_body, string.Empty);
        }
        else
        {
            SetActive(_notice?.Slot, false);
            _page = System.Math.Clamp(_page, 0, System.Math.Max(0, _pageCount - 1));
            SetText(_body, asset.Page(_page));
            if (_scroll != null)
                _scroll.AbsolutePosition = float2.Zero;
        }
        Repaint();
    }

    private void Turn(int by)
    {
        int page = System.Math.Clamp(_page + by, 0, System.Math.Max(0, _pageCount - 1));
        if (page == _page)
            return;
        _page = page;
        ShowText();
    }

    private void PressCopy()
    {
        if (!MayTake(out var refusal))
        {
            ToolNotice.Say(World, RefusedTitle.Resolve(), refusal ?? string.Empty);
            return;
        }
        var text = Source.Asset?.Text;
        if (text == null)
            return;
        Engine.Current?.InputInterface?.ClipboardText?.SetText(text);
        ToolNotice.Say(World, SafeName, Copied.Resolve(), DashTheme.Positive);
    }

    protected override void Repaint()
    {
        var name = SafeName;
        SettingsUI.SetFill(_tile!, (FileTints.For(name) ?? DashTheme.TextDim).WithAlpha(0.9f));
        SetText(_badge, FileNames.Badge(name));
        SetText(_name, name);

        var asset = Source.Asset;
        string size = WholeSize.Value > ByteSize.Value
            ? Partial.WithArgs(SizeLabel, FileNames.FormatBytes(WholeSize.Value)).Resolve()
            : SizeLabel;
        string lines = asset != null && asset.Text != null ? $"{Lines.WithArgs(asset.Lines.ToString("N0")).Resolve()}  ·  " : string.Empty;
        string encoding = asset != null && asset.Text != null && asset.Encoding.Length > 0 ? $"{asset.Encoding}  ·  " : string.Empty;
        SetText(_meta, $"{lines}{size}  ·  {encoding}{FromLine}");

        bool many = _pageCount > 1;
        SetActive(_prev, many);
        SetActive(_next, many);
        SetActive(_pageSlot, many);
        SetText(_pageLine, PageLine.WithArgs(_page + 1, _pageCount).Resolve());
    }
}
