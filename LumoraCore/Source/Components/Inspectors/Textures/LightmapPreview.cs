// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class LightmapPreview : Component, IInspectorActionHandler
{
    private const double Interval = 0.25;

    public readonly SyncRef<Component> Target = new();
    public readonly SyncRef<LightmapTextureProvider> Picture = new();
    public readonly SyncRef<RawImage> Thumb = new();
    public readonly SyncRef<Text> Badge = new();
    public readonly SyncRef<Text> Info = new();
    public readonly SyncRef<Text> Detail = new();
    public readonly SyncRef<Slot> LoadRow = new();

    private double _next;
    private int _shown;

    public static LightmapPreview Build(Slot container, IAssetProvider<LightmapAsset> provider, Slot themeContext)
    {
        var row = InspectorUI.FixedRow(container, "Preview", TexturePreview.RowHeight, out var ui, themeContext);
        var preview = row.AttachComponent<LightmapPreview>();
        preview.Target.Target = (Component)provider;
        var picture = row.AttachComponent<LightmapTextureProvider>();
        picture.Lightmap.Target = provider;
        preview.Picture.Target = picture;

        ui.PushStyle();
        ui.MinWidth(TexturePreview.RowHeight - 4f);
        ui.PreferredWidth(TexturePreview.RowHeight - 4f);
        ui.FlexibleWidth(0f);
        var well = ui.Next("Well");
        var frame = well.AttachComponent<BorderedImage>();
        frame.Tint.Value = new color(0.03f, 0.03f, 0.06f, 1f);
        frame.BorderTint.Value = new color(0.45f, 0.38f, 0.80f, 0.6f);
        frame.BorderThickness.Value = 1.5f;
        var pull = well.AttachComponent<PictureSource>();
        pull.Target.Target = (Component)provider;
        pull.Area.Target = well;
        var thumb = InspectorUI.TextureWell(well);
        thumb.PreserveAspect.Value = true;
        thumb.Texture.Target = picture;
        thumb.Enabled.Value = false;
        preview.Thumb.Target = thumb;
        var wellUi = new UIBuilder(well);
        InspectorUI.ApplyTheme(wellUi, themeContext);
        var badge = wellUi.Text("", InspectorUI.FontSize - 2f, InspectorUI.MutedColor);
        InspectorUI.FillParent(badge.RectTransform!);
        badge.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        badge.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        preview.Badge.Target = badge;
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var column = ui.Next("Info");
        var layout = column.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 2f;
        layout.PaddingLeft.Value = 6f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        var infoUi = new UIBuilder(column);
        InspectorUI.ApplyTheme(infoUi, themeContext);
        preview.Info.Target = Line(infoUi, 0f, InspectorUI.FontSize, InspectorUI.TextColor, wrap: false);
        preview.Detail.Target = Line(infoUi, 1f, InspectorUI.FontSize - 1f, InspectorUI.MutedColor, wrap: true);

        infoUi.PushStyle();
        infoUi.MinHeight(28f);
        infoUi.PreferredHeight(28f);
        var actions = infoUi.Next("Actions");
        var actionsLayout = actions.AttachComponent<HorizontalLayout>();
        actionsLayout.StretchHeight.Value = true;
        actionsLayout.StretchWidth.Value = false;
        infoUi.PopStyle();
        var actionsUi = new UIBuilder(actions);
        InspectorUI.ApplyTheme(actionsUi, themeContext);
        actionsUi.TextColor(InspectorUI.AccentColor);
        InspectorUI.RelayButton(actionsUi, preview, "load", "Inspector.TexturePreview.Load".AsLocale("Load preview"), 160f);
        actions.ActiveSelf.Value = false;
        preview.LoadRow.Target = actions;
        ui.PopStyle();

        preview.Refresh();
        return preview;
    }

    private static Text Line(UIBuilder ui, float flexible, float size, color tint, bool wrap)
    {
        ui.PushStyle();
        ui.MinHeight(24f);
        ui.FlexibleHeight(flexible);
        var text = ui.Text("", size, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = wrap ? TextVerticalAlignment.Top : TextVerticalAlignment.Middle;
        text.WordWrap.Value = wrap;
        text.ClipToRect.Value = true;
        ui.PopStyle();
        return text;
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument == "load" && Picture.Target is { IsDestroyed: false } picture && !picture.LoadUnused.Value)
            picture.LoadUnused.Value = true;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        _next = 0;
    }

    // a few reads and a hash, writes only when something changed. gone with the section so a closed or folded
    // inspector costs nothing
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World?.IsAuthority != true)
            return;
        double now = World.Time.TotalTime;
        if (now < _next)
            return;
        _next = now + Interval;
        Refresh();
    }

    private void Refresh()
    {
        if (Target.Target is not IAssetProvider<LightmapAsset> provider || Target.Target.IsDestroyed
            || Picture.Target is not { IsDestroyed: false } picture || Thumb.Target is not { IsDestroyed: false } thumb)
            return;
        var look = picture.State;
        var shown = look == LightmapTextureProvider.Look.Shown ? picture.Picture : null;
        string source = provider is IUrlAssetProvider { SourceUrl: { } url } ? Source(url) : "";
        int state = HashCode.Combine(look, shown, picture.Failure, source, picture.LoadUnused.Value);
        if (state == _shown)
            return;
        _shown = state;

        using var keep = World?.DataModelPermissions?.EnterUiUpkeep(this);
        if (thumb.Enabled.Value != (shown != null))
            thumb.Enabled.Value = shown != null;
        Write(Badge, BadgeOf(look), look == LightmapTextureProvider.Look.Failed ? InspectorUI.DangerColor : InspectorUI.MutedColor);
        // a lightmap's address is a content hash, it only says something while there is no picture
        Write(Info, shown != null ? SizeLine(shown) : LocaleText.Plain(source));
        Write(Detail, DetailOf(look, shown, picture.Failure));
        if (LoadRow.Target is { IsDestroyed: false } loadRow)
        {
            bool offer = look == LightmapTextureProvider.Look.Unused && !picture.LoadUnused.Value;
            if (loadRow.ActiveSelf.Value != offer)
                loadRow.ActiveSelf.Value = offer;
        }
    }

    private static string Source(Uri url)
    {
        string text = url.OriginalString;
        string tail = text[(text.LastIndexOf('/') + 1)..];
        int dot = tail.IndexOf('.');
        if (dot > 0)
            tail = tail[..dot];
        return tail.Length > 8 && url.IsAbsoluteUri ? $"{url.Scheme} {tail[..8]}" : text;
    }

    internal static LocaleText SizeLine(LightmapPicture picture)
    {
        string size = $"{picture.LayerWidth}x{picture.LayerHeight}  {(picture.BlockCompressed ? "BC6H" : "RGBAH")}";
        return picture.Directional
            ? "Inspector.LightmapPreview.LayersDirectional".AsLocale("{0}  {1} layers, directional", size, picture.Layers)
            : "Inspector.LightmapPreview.Layers".AsLocale("{0}  {1} layers", size, picture.Layers);
    }

    private static LocaleText BadgeOf(LightmapTextureProvider.Look look) => look switch
    {
        LightmapTextureProvider.Look.Reading => "Inspector.TexturePreview.Badge.Loading".AsLocale("Loading"),
        LightmapTextureProvider.Look.Failed => "Inspector.TexturePreview.Badge.Failed".AsLocale("Failed"),
        LightmapTextureProvider.Look.Unused => "Inspector.TexturePreview.Badge.Unused".AsLocale("Not in use"),
        LightmapTextureProvider.Look.NoFile => "Inspector.TexturePreview.Badge.NoFile".AsLocale("No file"),
        LightmapTextureProvider.Look.Unreadable => "Inspector.LightmapPreview.Badge.Unreadable".AsLocale("Can't show"),
        _ => LocaleText.Empty,
    };

    private static LocaleText DetailOf(LightmapTextureProvider.Look look, LightmapPicture? shown, string? failure)
    {
        switch (look)
        {
            case LightmapTextureProvider.Look.Shown when shown != null:
                return "Inspector.LightmapPreview.Shown".AsLocale("First layer at {0} stops, {1} file",
                    shown.Stops.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture), InspectorStats.Bytes(shown.FileBytes));
            case LightmapTextureProvider.Look.Reading:
                return "Inspector.LightmapPreview.Reading".AsLocale("Reading the first layer");
            case LightmapTextureProvider.Look.Failed:
                return failure != null
                    ? "Inspector.TexturePreview.Failed".AsLocale("Failed: {0}", failure)
                    : "Inspector.LightmapPreview.NoLayer".AsLocale("No light layer this can show");
            case LightmapTextureProvider.Look.Unused:
                return "Inspector.TexturePreview.Unused".AsLocale("Nothing here uses it so it is not loaded");
            case LightmapTextureProvider.Look.Unreadable:
                return "Inspector.LightmapPreview.Unreadable".AsLocale("This build can't read lightmaps");
            default:
                return "Inspector.TexturePreview.NoFile".AsLocale("No file set");
        }
    }

    private static void Write(SyncRef<Text> target, in LocaleText content, color? tint = null)
    {
        if (target.Target is not { IsDestroyed: false } text)
            return;
        LocaleTextRegistry.Bind(text, in content);
        if (tint is { } wanted && text.Color.Value != wanted)
            text.Color.Value = wanted;
    }
}
