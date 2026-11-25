// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Utility;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Files;

// URL, Title and BroughtBy sync and save; each peer cleans values for its local display.
// Host text comes from the URL, never the title. Opening requires confirmation on the pressing peer.
[ComponentCategory("Assets/Files")]
public sealed class LinkCard : Component
{
    public readonly Sync<Uri> URL;
    public readonly Sync<string> Title;
    public readonly Sync<string> BroughtBy;

    public static readonly LocaleText OpenLabel = "Links.Card.Open".AsLocale("Open in browser");
    public static readonly LocaleText Reason = "Links.Card.Reason".AsLocale("It opens {0} in your web browser. {1}");
    public static readonly LocaleText NotOpened = "Links.Card.NotOpened".AsLocale("This link didn't open");
    public static readonly LocaleText NotWeb = "Links.Card.NotWeb".AsLocale("Only web links open from here, and this isn't one.");
    public static readonly LocaleText Local = "Links.Card.Local".AsLocale("This link points into a local network or at your own computer, so it doesn't open from here.");
    public static readonly LocaleText NoAsk = "Links.Card.NoAsk".AsLocale("A link only opens after you say yes on your dash, and the dash isn't up right now.");

    private const float Pad = 16f;
    private const float TileSize = 72f;
    private const float ButtonHeight = 40f;
    private const float BackingMargin = 0.012f;
    private const float BackingDepth = 0.004f;
    private const float ColliderThickness = 0.012f;
    private const float PanelWidth = 0.3f;
    private const int MaxShownAddress = 300;
    private const double RepeatWindow = 2.0;

    private static readonly float2 CanvasSize = new(460f, 208f);

    private Slot? _fonts, _backing, _face;
    private IAssetProvider<FontSet>? _regular, _strong, _mono;
    private Text? _badge, _heading, _host, _address, _from;
    private Uri? _lastAsked;
    private double _lastAskedAt;

    public LinkCard()
    {
        URL = new Sync<Uri>(this, null!);
        Title = new Sync<string>(this, string.Empty);
        BroughtBy = new Sync<string>(this, string.Empty);
    }

    public float2 FaceSize => new(PanelWidth + BackingMargin * 2f, CanvasSize.y * (PanelWidth / CanvasSize.x) + BackingMargin * 2f);

    // null unless its an address that would actually open
    public Uri? WebAddress => LinkFetcher.IsWebAddress(URL.Value) ? LinkFetcher.WithoutUserInfo(URL.Value) : null;

    // punycode, so a name built from lookalike letters shows what it really is
    public string HostLine => WebAddress?.IdnHost ?? string.Empty;

    public string ShownTitle => PageTitle.Tidy(Title.Value);

    public string ShownAddress
    {
        get
        {
            var address = WebAddress?.AbsoluteUri ?? string.Empty;
            return address.Length > MaxShownAddress ? address.Substring(0, MaxShownAddress) + "…" : address;
        }
    }

    public string FromLine => CarriedFile.FromLineOf(Slot, BroughtBy.Value);

    public override void OnStart()
    {
        base.OnStart();
        if (IsExecutionAllowed)
            EnsureFace();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (_face != null && !_face.IsDestroyed)
            Repaint();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_face == null && IsExecutionAllowed)
            EnsureFace();
    }

    public override void OnDestroy()
    {
        Drop(_face);
        Drop(_backing);
        Drop(_fonts);
        _face = _backing = _fonts = null;
        base.OnDestroy();
    }

    private static void Drop(Slot? slot)
    {
        if (slot != null && !slot.IsDestroyed)
            slot.Destroy();
    }

    public void PressOpen()
    {
        var url = WebAddress;
        if (url == null)
        {
            ToolNotice.Say(World, NotOpened.Resolve(), NotWeb.Resolve());
            return;
        }
        // a pasted link never gets this far but a saved or hand edited card can hold any url
        if (LinkFetcher.Refusal(url) != null)
        {
            ToolNotice.Say(World, NotOpened.Resolve(), Local.Resolve());
            return;
        }
        double now = World?.Time.TotalTime ?? 0.0;
        if (url == _lastAsked && now - _lastAskedAt < RepeatWindow)
            return;
        _lastAsked = url;
        _lastAskedAt = now;
        if (!WebLink.AskToOpen(url, Reason.WithArgs(url.IdnHost, FromLine).Resolve()))
            ToolNotice.Say(World, NotOpened.Resolve(), NoAsk.Resolve());
    }

    private void EnsureFace()
    {
        if (_face != null || Slot == null || Slot.IsDestroyed || World == null)
            return;

        _fonts = Slot.AddLocalSlot("Link Fonts");
        _regular = Font(_fonts, DashTheme.FontRegular);
        _strong = Font(_fonts, DashTheme.FontSemibold);
        _mono = Font(_fonts, DashTheme.FontMono);

        float scale = PanelWidth / CanvasSize.x;
        var size = FaceSize;

        // behind the face, a collider level with it would nick the beam from the button
        _backing = Slot.AddLocalSlot("Link Backing");
        _backing.LocalPosition.Value = new float3(0f, 0f, -BackingDepth);
        var mesh = _backing.AttachComponent<RoundedQuadMesh>();
        mesh.Size.Value = size;
        mesh.CornerRadius.Value = 0.016f;
        mesh.CornerSegments.Value = 4;
        mesh.DualSided.Value = false;
        var renderer = _backing.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        var glass = DashGlass.Attach(_backing);
        glass.RenderQueue.Value = 2872;
        renderer.Material.Target = glass;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        var collider = _backing.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(size.x, size.y, ColliderThickness);
        collider.Offset.Value = new float3(0f, 0f, -ColliderThickness * 0.5f);

        _face = Slot.AddLocalSlot("Link Face");
        _face.LocalScale.Value = new float3(scale, scale, scale);
        var rect = _face.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = CanvasSize * -0.5f;
        rect.OffsetMax.Value = CanvasSize * 0.5f;
        var canvas = _face.AttachComponent<Canvas>();
        canvas.MaxViewDistance.Value = 30f;
        var backdrop = SettingsUI.Panel(_face, DashTheme.GlassBackdrop, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        var depthWall = _face.AttachComponent<UIUnlitMaterial>();
        depthWall.ZWrite.Value = ZWrite.On;
        backdrop.Material.Target = depthWall;

        var content = SettingsUI.Fill(_face, "Content");
        content.AttachComponent<GraphicChunkRoot>();
        Build(content);
        Repaint();
    }

    private void Build(Slot content)
    {
        var tile = Box(content, "Tile", Pad, Pad, TileSize, TileSize);
        SettingsUI.Panel(tile, DashTheme.Accent.WithAlpha(0.9f), color.Transparent, DashTheme.RadiusCard);
        _badge = SettingsUI.FillLabel(tile, "Badge", _strong, DashTheme.FontDisplay, DashTheme.OnAccent, TextHorizontalAlignment.Center, shrinkToFit: true);

        float x = Pad + TileSize + 14f;
        float width = CanvasSize.x - x - Pad;
        _heading = Line(content, "Heading", _strong, DashTheme.FontHeading, DashTheme.Text, x, Pad, width, 46f);
        _heading.WordWrap.Value = true;
        _heading.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _host = Line(content, "Host", _strong, DashTheme.FontSmall, DashTheme.Accent, x, Pad + 50f, width, 20f);

        float full = CanvasSize.x - Pad * 2f;
        _address = Line(content, "Address", _mono, DashTheme.FontLabel, DashTheme.TextDim, Pad, Pad + TileSize + 8f, full, 20f);
        _from = Line(content, "From", _regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, Pad + TileSize + 30f, full, 20f);

        var open = SettingsUI.Child(content, "Open", float2.Zero, float2.Zero,
            new float2(Pad, 14f), new float2(Pad + full, 14f + ButtonHeight));
        var plate = SettingsUI.Panel(open, DashTheme.Accent, DashTheme.Outline, DashTheme.RadiusControl);
        var button = open.AttachComponent<Button>();
        button.Clicked += (_, context) =>
        {
            if (context.Actor == null || ReferenceEquals(context.Actor, World?.LocalUser))
                PressOpen();
        };
        var driver = button.AddColorDriver(plate.Color, DashTheme.Accent, InteractionColorMode.Direct);
        driver.HighlightColor.Value = DashTheme.AccentHover;
        driver.PressedColor.Value = DashTheme.AccentPressed;
        var label = SettingsUI.FillLabel(open, "Label", _strong, DashTheme.FontSmall, DashTheme.OnAccent, TextHorizontalAlignment.Center, shrinkToFit: true);
        label.Content.Value = OpenLabel.Resolve();
    }

    private void Repaint()
    {
        var url = WebAddress;
        string host = HostLine;
        string title = ShownTitle;
        SetText(_badge, Initial(host));
        SetText(_heading, title.Length > 0 ? title : url == null ? NotWeb.Resolve() : Bare(url));
        SetText(_host, host);
        SetText(_address, ShownAddress);
        SetText(_from, FromLine);
    }

    private static string Initial(string host)
    {
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            host = host.Substring(4);
        foreach (char c in host)
        {
            if (char.IsLetterOrDigit(c))
                return char.ToUpperInvariant(c).ToString();
        }
        return "?";
    }

    private static string Bare(Uri url)
    {
        var text = url.IdnHost + url.PathAndQuery;
        text = text.TrimEnd('/');
        return text.Length > PageTitle.MaxChars ? text.Substring(0, PageTitle.MaxChars) + "…" : text;
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    private static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    private static Text Line(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint, float x, float top, float width, float height)
    {
        var text = SettingsUI.Label(parent, name, font, size, tint, TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));
        text.RichText.Value = false;
        return text;
    }

    private static void SetText(Text? text, string content)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (!string.Equals(text.Content.Value, content, StringComparison.Ordinal))
            text.Content.Value = content;
    }
}
