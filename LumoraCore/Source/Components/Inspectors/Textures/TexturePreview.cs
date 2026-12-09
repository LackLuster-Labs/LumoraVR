// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// automatic previews only use loaded textures a live ref can fucking wake a sleeper or start decoding
// unresolved assets wait for an explicit Load preview - xlinka
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class TexturePreview : Component, IInspectorActionHandler
{
    public const float RowHeight = 96f;
    private const double Interval = 0.25;
    private const int HeaderChars = 32;

    private enum Look { Shown, Loading, Failed, Asleep, Unused, NoFile, HeldBack }

    public readonly SyncRef<Component> Target = new();
    public readonly SyncRef<RawImage> Thumb = new();
    public readonly SyncRef<Text> Badge = new();
    public readonly SyncRef<Text> Info = new();
    public readonly SyncRef<Text> Detail = new();
    public readonly SyncRef<Slot> LoadRow = new();
    // someone pressed Load preview, the thumb may wake it from here on
    public readonly Sync<bool> Asked = new();

    private double _next;
    private int _shown;

    public static TexturePreview Build(Slot container, IAssetProvider<TextureAsset> provider, Slot themeContext)
    {
        var row = InspectorUI.FixedRow(container, "Preview", RowHeight, out var ui, themeContext);
        var preview = row.AttachComponent<TexturePreview>();
        preview.Target.Target = (Component)provider;

        ui.PushStyle();
        ui.MinWidth(RowHeight - 4f);
        ui.PreferredWidth(RowHeight - 4f);
        ui.FlexibleWidth(0f);
        var well = ui.Next("Well");
        var pull = well.AttachComponent<PictureSource>();
        pull.Target.Target = (Component)provider;
        pull.Area.Target = well;
        var frame = well.AttachComponent<BorderedImage>();
        frame.Tint.Value = new color(0.03f, 0.03f, 0.06f, 1f);
        frame.BorderTint.Value = new color(0.45f, 0.38f, 0.80f, 0.6f);
        frame.BorderThickness.Value = 1.5f;
        var thumb = InspectorUI.TextureWell(well);
        thumb.PreserveAspect.Value = true;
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
        if (argument == "load" && !Asked.Value)
            Asked.Value = true;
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
        if (Target.Target is not IAssetProvider<TextureAsset> provider || Target.Target.IsDestroyed)
            return;
        var thumb = Thumb.Target;
        if (thumb == null || thumb.IsDestroyed)
            return;

        bool bound = ReferenceEquals(thumb.Texture.Target, provider);
        if (!bound && MayBind(provider))
        {
            using var binding = World?.DataModelPermissions?.EnterUiUpkeep(this);
            thumb.Texture.Target = provider;
            bound = true;
        }

        var look = LookOf(provider, bound);
        var asset = look == Look.Shown ? provider.Asset : null;
        var metadata = asset?.Metadata;
        string? failure = look == Look.Failed ? (provider as IUrlAssetProvider)?.LoadFailure : null;
        int users = provider.AssetReferenceCount - (bound ? 1 : 0);
        int state = HashCode.Combine(look, asset, asset?.Width ?? 0, asset?.Height ?? 0, metadata, metadata?.GpuBytes, metadata?.CardBytes, users);
        state = HashCode.Combine(state, (provider as IUrlAssetProvider)?.SourceUrl, asset?.LoadedVariant, failure, Asked.Value);
        if (state == _shown)
            return;
        _shown = state;

        using var keep = World?.DataModelPermissions?.EnterUiUpkeep(this);
        if (thumb.Enabled.Value != (look == Look.Shown))
            thumb.Enabled.Value = look == Look.Shown;
        Write(Badge, BadgeOf(look), look == Look.Failed ? InspectorUI.DangerColor : InspectorUI.MutedColor);
        string source = SourceName(provider) ?? "";
        Write(Info, LocaleText.Plain(look == Look.Shown ? Joined(InspectorStats.TextureLine(asset), source) : source));
        Write(Detail, DetailOf(look, provider, failure));
        if (LoadRow.Target is { IsDestroyed: false } loadRow)
        {
            bool offer = !Asked.Value && (look is Look.Asleep or Look.Unused);
            if (loadRow.ActiveSelf.Value != offer)
                loadRow.ActiveSelf.Value = offer;
        }
    }

    private bool MayBind(IAssetProvider<TextureAsset> provider)
        => Asked.Value || (!Sleeping(provider) && (provider.AssetReferenceCount > 0 || provider.IsAssetAvailable));

    // only a url texture lets its file go when it sleeps, a procedural one keeps its picture and binding that is free
    private static bool Sleeping(IAssetProvider<TextureAsset> provider)
        => provider.IsAsleep && (provider is not IProceduralAssetProvider || !provider.IsAssetAvailable);

    private static Look LookOf(IAssetProvider<TextureAsset> provider, bool bound)
    {
        if (provider is IUrlAssetProvider { SourceUrl: null })
            return Look.NoFile;
        if (!bound)
            return Sleeping(provider) ? Look.Asleep : Look.Unused;
        if (provider.Asset is { Width: > 0, Height: > 0 })
            return Look.Shown;
        if (provider is IUrlAssetProvider { LoadFailure: not null })
            return Look.Failed;
        if (provider is StaticAssetProvider<TextureAsset> { IsParkedLocally: true })
            return Look.HeldBack;
        return Look.Loading;
    }

    private static LocaleText BadgeOf(Look look) => look switch
    {
        Look.Loading => "Inspector.TexturePreview.Badge.Loading".AsLocale("Loading"),
        Look.Failed => "Inspector.TexturePreview.Badge.Failed".AsLocale("Failed"),
        Look.Asleep => "Inspector.TexturePreview.Badge.Asleep".AsLocale("Asleep"),
        Look.Unused => "Inspector.TexturePreview.Badge.Unused".AsLocale("Not in use"),
        Look.NoFile => "Inspector.TexturePreview.Badge.NoFile".AsLocale("No file"),
        Look.HeldBack => "Inspector.TexturePreview.Badge.HeldBack".AsLocale("Held back"),
        _ => LocaleText.Empty,
    };

    private static LocaleText DetailOf(Look look, IAssetProvider<TextureAsset> provider, string? failure)
    {
        switch (look)
        {
            case Look.Shown:
                if (Use(provider, out int count, out string? on) is not { } first)
                    return "Inspector.TexturePreview.OnlyPreviews".AsLocale("Only inspector previews use it");
                if (on != null)
                    return count > 1
                        ? "Inspector.TexturePreview.UsedByOnMore".AsLocale("Used by {0} on {1} and {2} more", first, on, count - 1)
                        : "Inspector.TexturePreview.UsedByOn".AsLocale("Used by {0} on {1}", first, on);
                return count > 1
                    ? "Inspector.TexturePreview.UsedByMore".AsLocale("Used by {0} and {1} more", first, count - 1)
                    : "Inspector.TexturePreview.UsedBy".AsLocale("Used by {0}", first);
            case Look.Loading:
                return "Inspector.TexturePreview.Loading".AsLocale("Still loading");
            case Look.Failed:
                return "Inspector.TexturePreview.Failed".AsLocale("Failed: {0}", failure ?? "");
            case Look.Asleep:
                return "Inspector.TexturePreview.Asleep".AsLocale("Asleep, everything using it is hidden");
            case Look.Unused:
                return "Inspector.TexturePreview.Unused".AsLocale("Nothing here uses it so it is not loaded");
            case Look.NoFile:
                return "Inspector.TexturePreview.NoFile".AsLocale("No file set");
            default:
                return "Inspector.TexturePreview.HeldBack".AsLocale("Held back, this avatar is past your detail budget");
        }
    }

    private static string Joined(string line, string source)
        => string.IsNullOrEmpty(source) ? line : $"{line}  {source}";

    private static void Write(SyncRef<Text> target, in LocaleText content, color? tint = null)
    {
        if (target.Target is not { IsDestroyed: false } text)
            return;
        LocaleTextRegistry.Bind(text, in content);
        if (tint is { } wanted && text.Color.Value != wanted)
            text.Color.Value = wanted;
    }

    // what draws with it, by member name, and how many things do. thumbs on inspector panels and cards dont count
    internal static string? Use(IAssetProvider<TextureAsset> provider, out int count)
    {
        var first = Use(provider, out count, out string? on);
        return first == null || on == null ? first : "Inspector.TexturePreview.On".AsLocale("{0} on {1}", first, on).Resolve();
    }

    // on is the slot the first user sits on when that is not the texture's own
    private static string? Use(IAssetProvider<TextureAsset> provider, out int count, out string? on)
    {
        count = 0;
        on = null;
        string? first = null;
        var home = (provider as Component)?.Slot;
        try
        {
            foreach (var reference in provider.References)
            {
                if (!TryUse(reference, out var owner, out string member) || owner.IsDestroyed || OnPanel(owner.Slot))
                    continue;
                if (count++ > 0)
                    continue;
                first = member;
                if (owner.Slot != null && !ReferenceEquals(owner.Slot, home))
                    on = owner.Slot.SlotName.Value;
            }
        }
        catch (InvalidOperationException)
        {
            // a reference came or went mid walk, the next look gets it
        }
        return first;
    }

    // a material's own field, or the uniform name when it sits in a shader's property list
    private static bool TryUse(IAssetRef reference, out Component owner, out string member)
    {
        owner = null!;
        member = "";
        string? uniform = null;
        ISyncMember? top = reference as ISyncMember;
        IWorldElement? node = reference as IWorldElement;
        for (int depth = 0; depth < 8 && node != null; depth++)
        {
            if (node is Component component)
            {
                owner = component;
                member = uniform ?? (top != null ? InspectorUI.MemberDisplayName(top) : "");
                return true;
            }
            if (uniform == null && node is ShaderUniformParam param && !string.IsNullOrEmpty(param.Name.Value))
                uniform = param.Name.Value;
            if (node is ISyncMember element)
                top = element;
            node = (node as SyncElement)?.Parent;
        }
        return false;
    }

    private static bool OnPanel(Slot? slot)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            if (s.GetComponent<PanelShell>() != null || s.GetComponent<ReferenceGrip>() != null)
                return true;
        }
        return false;
    }

    internal static string? SourceName(IAssetProvider<TextureAsset> provider)
        => provider is IUrlAssetProvider { SourceUrl: { } url } ? Readable(url) ?? Hashed(url) : null;

    // a file name when this machine knows one, imports go by hash so only the importer's own record has it
    private static string? Readable(Uri url)
    {
        if (!url.IsAbsoluteUri)
            return url.OriginalString;
        if (url.Scheme == "local")
            return Engine.Current?.LocalDB?.GetImportedName(url.OriginalString) is { Length: > 0 } imported ? imported : null;
        if (url.Scheme is "lumora" or "lumdb")
            return null;
        string name = System.IO.Path.GetFileName(Uri.UnescapeDataString(url.AbsolutePath));
        if (url.Scheme is "http" or "https")
            return string.IsNullOrEmpty(name) ? url.Host : $"{url.Host}/{name}";
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static string Hashed(Uri url)
    {
        string text = url.OriginalString;
        string tail = text[(text.LastIndexOf('/') + 1)..];
        int dot = tail.IndexOf('.');
        if (dot > 0)
            tail = tail[..dot];
        return tail.Length > 8 && url.IsAbsoluteUri ? $"{url.Scheme} {tail[..8]}" : text;
    }

    // the components note, else its file, else what uses it, beside the type name. a material slot full of textures
    // otherwise reads ImageProvider ImageProvider ImageProvider
    internal static string HeaderName(Component component)
    {
        string type = EditorRowBuilder.NiceTypeName(component.GetType());
        string? label = InspectorComponentNote.Find(component)?.Note.Value;
        if (string.IsNullOrWhiteSpace(label) && component is IAssetProvider<TextureAsset> picture)
            label = (picture is IUrlAssetProvider { SourceUrl: { IsAbsoluteUri: true } url } ? Readable(url) : null) ?? Use(picture, out _);
        if (string.IsNullOrWhiteSpace(label))
            return type;
        label = label.Trim();
        int newline = label.IndexOfAny(LineBreaks);
        if (newline > 0)
            label = label[..newline];
        if (label.Length > HeaderChars)
            label = label[..(HeaderChars - 1)] + "…";
        return $"{type}: {label}";
    }

    private static readonly char[] LineBreaks = { '\r', '\n' };
}
