// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core.Components;

internal sealed class InspectorAccessView : IDisposable
{
    private readonly Dictionary<Slot, Canvas> _hidden = new();
    private readonly HashSet<Slot> _wanted = new();
    private Slot? _overlay;
    private RectTransform? _cardRect;
    private Text? _heading;
    private Text? _ownerLabel;
    private Text? _message;
    private Text? _buttonLabel;
    private Button? _ask;
    private User? _owner;
    private World? _world;
    private Slot? _status;
    private Text? _statusText;
    private Component? _panel;
    private Slot? _target;
    private Slot? _root;
    private Slot? _content;
    private Slot? _detail;
    private Slot? _statusHost;
    private User? _viewer;
    private User? _person;
    private bool _denied;
    private bool _shown;
    private bool _pendingTarget;
    private EditAskState _state;
    private long _refreshedAt = -1;

    private static readonly LocaleText Required = "Inspector.PermissionRequired".AsLocale("Permission required");
    private static readonly LocaleText Unavailable = "Inspector.PermissionOwnerUnavailable".AsLocale("The owner must be here to allow access.");
    private static readonly LocaleText OwnerUnavailable = "Inspector.PermissionOwnerAbsent".AsLocale("Owner unavailable");
    private static readonly LocaleText Explanation = "Inspector.PermissionExplanation".AsLocale("Ask for permission to view and edit this content.");
    private static readonly LocaleText Request = "Inspector.PermissionRequest".AsLocale("Request access");
    private static readonly LocaleText Sent = "Inspector.PermissionSent".AsLocale("Request sent");
    private static readonly LocaleText Pending = "Inspector.PermissionPending".AsLocale("Waiting for a reply. This panel will unlock if access is granted.");
    private static readonly LocaleText Declined = "Inspector.PermissionDeclined".AsLocale("Your request was declined. You can ask again when the timer ends.");
    private static readonly LocaleText Waiting = "Inspector.PermissionWaiting".AsLocale("Access is locked. You can send another request when the timer ends.");
    private static readonly LocaleText Loading = "Inspector.PermissionLoading".AsLocale("Waiting for this inspector's target.");
    private static readonly LocaleText OwnContent = "Inspector.PermissionOwnContent".AsLocale("You own this content.");
    private static readonly LocaleText Allowed = "Inspector.PermissionAllowed".AsLocale("Access allowed.");

    private const float CardWidth = 480f;
    private const float CardHeight = 388f;

    internal static User? Actor(World? world, User? hint = null)
        => world == null ? null : PermissionEngine.CurrentControlUserFor(world) as User
            ?? hint ?? PermissionEngine.CurrentActor as User ?? world.LocalUser;

    internal static bool Refuses(Slot? slot, User? viewer)
        => slot is { IsDestroyed: false }
            && (SessionEditConsent.Refuses(slot, viewer)
                || ItemSeals.JudgeInside(slot, ItemSeals.AccountOf(viewer), SealRule.Inspect, out _, out _) == SealVerdict.Refused);

    internal static bool Refuses(IWorldElement? target, User? viewer)
        => Refuses(ElementInspector.OwnerOf(target).Slot, viewer);

    // the owner shows this panel to everyone here, view only. only what they could look at themselves, so a seal
    // someone else holds stays shut. nothing here lets anyone edit, the gates keep using Refuses - xlinka
    internal static bool SharedView(Slot? slot, Component? panel, User? viewer)
    {
        if (slot is not { IsDestroyed: false } || panel is not { IsDestroyed: false })
            return false;
        var person = SessionEditConsent.PersonOf(slot, viewer);
        return person is { IsDestroyed: false } && !ReferenceEquals(person, viewer) && SessionEditConsent.Shows(person, panel)
            && !Refuses(slot, person);
    }

    // the person gave this viewer view only, for anything of theirs they could look at themselves. read only, every
    // gate that changes something keeps using Refuses - xlinka
    internal static bool LookGranted(Slot? slot, User? viewer)
    {
        if (slot is not { IsDestroyed: false } || viewer == null)
            return false;
        var person = SessionEditConsent.PersonOf(slot, viewer);
        return person is { IsDestroyed: false } && !ReferenceEquals(person, viewer) && SessionEditConsent.ViewOnly(person, viewer)
            && !Refuses(slot, person);
    }

    internal static bool Hides(Slot? slot, User? viewer, Component? panel)
        => Refuses(slot, viewer) && !SharedView(slot, panel, viewer) && !LookGranted(slot, viewer);

    internal static bool HasBoundary(Slot? target)
        => target is { IsDestroyed: false } && (target.ActiveUserRoot?.ActiveUser is { IsDestroyed: false }
            || ItemSeals.SealOf(target) != null);

    internal static Slot? BuildStatusHost(Slot container, Slot theme)
    {
        var host = InspectorUI.FixedRow(container, "ConsentHost", InspectorUI.RowHeight, out _, theme);
        return host;
    }

    internal void Invalidate() => _refreshedAt = -1;

    internal bool IsReady => _content is { IsDestroyed: false };

    internal void Refresh(Component panel, Slot? target, Slot? root = null, Slot? hierarchy = null,
        Slot? statusHost = null, bool pendingTarget = false, bool scanHierarchy = true)
        => RefreshCore(panel, target, root, hierarchy, statusHost, null, pendingTarget, scanHierarchy);

    internal void RefreshUser(Component panel, User? person, Slot? people, Slot? statusHost, bool pendingTarget = false)
        => RefreshCore(panel, null, null, people, statusHost, person, pendingTarget, false);

    private void RefreshCore(Component panel, Slot? target, Slot? root, Slot? hierarchy, Slot? statusHost,
        User? explicitPerson, bool pendingTarget, bool scanHierarchy)
    {
        var world = panel.World;
        var viewer = world?.LocalUser;
        var panelCanvas = panel.Slot?.FindChild("PanelCanvas", recursive: false);
        var content = panelCanvas?.FindChild("Content", recursive: false)
            ?? panel.Slot?.FindChild("Content", recursive: false);
        var canvas = content?.GetComponentInParents<Canvas>();
        if (world == null || content == null || canvas == null)
            return;
        _world = world;
        var deniedTarget = Hides(target, viewer, panel) ? target : Hides(root, viewer, panel) ? root : null;
        var person = explicitPerson ?? SessionEditConsent.PersonOf(deniedTarget ?? target ?? root, viewer)
            ?? (target ?? root)?.ActiveUserRoot?.ActiveUser ?? SessionEditConsent.PersonOf(target ?? root, null);
        bool denied = deniedTarget != null || explicitPerson is { IsDestroyed: false }
            && !ReferenceEquals(explicitPerson, viewer) && !SessionEditConsent.Allows(explicitPerson, viewer)
            && !SessionEditConsent.ViewOnly(explicitPerson, viewer);
        // they gave this viewer view only, it reads as that rather than as a panel shown to everyone
        bool looking = person is { IsDestroyed: false } && !ReferenceEquals(person, viewer) && !SessionEditConsent.Allows(person, viewer)
            && SessionEditConsent.ViewOnly(person, viewer);
        // open to look at only because its owner shows it or lets this viewer look
        bool shown = !denied && (Refuses(target, viewer) || Refuses(root, viewer) || looking && explicitPerson != null);
        pendingTarget |= viewer == null && (target != null || root != null || explicitPerson != null);
        var body = hierarchy != null ? content.FindChild("Body", recursive: false) : null;
        var detail = body?.FindChild("Detail", recursive: false);
        var state = SessionEditConsent.StateOf(viewer, person);
        long now = SessionEditConsent.Now();
        bool changed = !ReferenceEquals(_panel, panel) || !ReferenceEquals(_target, target) || !ReferenceEquals(_root, root)
            || !ReferenceEquals(_viewer, viewer) || !ReferenceEquals(_person, person) || !ReferenceEquals(_content, content)
            || !ReferenceEquals(_detail, detail) || !ReferenceEquals(_statusHost, statusHost)
            || _denied != denied || _pendingTarget != pendingTarget || _state != state || _shown != shown;
        if (scanHierarchy && hierarchy is { IsDestroyed: false })
            foreach (var source in hierarchy.GetComponentsInChildren<ReferenceGripSource>())
                source.RefreshLocalRowAccess();
        if (!scanHierarchy && !changed && _refreshedAt == now && _overlay is not { IsDestroyed: true }
            && _status is not { IsDestroyed: true })
            return;
        _panel = panel;
        _target = target;
        _root = root;
        _viewer = viewer;
        _person = person;
        _content = content;
        _detail = detail;
        _statusHost = statusHost;
        _denied = denied;
        _shown = shown;
        _pendingTarget = pendingTarget;
        _state = state;
        _refreshedAt = now;
        _wanted.Clear();
        // old saved panels can still carry the openers shared status rows, never show those as this viewers answer - xlinka
        foreach (var slot in content.GetComponentsInChildren<RectTransform>())
            if (slot.Slot.Name.Value is "Consent" or "ConsentAsk")
                Hide(canvas, slot.Slot);
        if (denied || pendingTarget)
        {
            if (detail != null)
            {
                Hide(canvas, detail);
                foreach (var child in content.Children)
                    if (!ReferenceEquals(child, body))
                        Hide(canvas, child);
            }
            else
                Hide(canvas, content);
            var headerSlot = panelCanvas?.FindChild("Header", recursive: false)
                ?? panel.Slot?.FindChild("Header", recursive: false);
            if (headerSlot?.FindChild("HeaderContent", recursive: false) is { } header)
                Hide(canvas, header);
            ShowNotice(canvas, content, person, viewer, detail, pendingTarget);
        }
        else
        {
            if (_overlay is { IsDestroyed: false } && _overlay.ActiveSelf.Value)
                _overlay.ActiveSelf.Value = false;
            _owner = null;
        }
        ShowStatus(statusHost, person, viewer, !denied && !pendingTarget, shown, looking, panel);
        foreach (var entry in new List<KeyValuePair<Slot, Canvas>>(_hidden))
        {
            if (_wanted.Contains(entry.Key))
                continue;
            if (!entry.Value.IsDestroyed)
                entry.Value.SetLocallyExcluded(entry.Key, false, this);
            _hidden.Remove(entry.Key);
        }
    }

    private void ShowStatus(Slot? host, User? person, User? viewer, bool allowed, bool shown, bool looking, Component panel)
    {
        if (_status is { IsDestroyed: false } && !ReferenceEquals(_status.Parent, host))
        {
            _status.Destroy();
            _status = null;
            _statusText = null;
        }
        if (host is not { IsDestroyed: false } || !allowed)
        {
            if (_status is { IsDestroyed: false } && _status.ActiveSelf.Value)
                _status.ActiveSelf.Value = false;
            return;
        }
        if (_status == null || _status.IsDestroyed)
        {
            _status = host.AddLocalSlot("Local consent");
            var rect = _status.AttachComponent<RectTransform>();
            _status.AttachComponent<SkipLayout>();
            InspectorUI.FillParent(rect);
            _statusText = _status.AttachComponent<Text>();
            _statusText.Size.Value = InspectorUI.FontSize;
            _statusText.Color.Value = DashTheme.Positive;
            _statusText.RichText.Value = false;
            _statusText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            _statusText.Ellipsis.Value = true;
        }
        if (!_status.ActiveSelf.Value) _status.ActiveSelf.Value = true;
        SetFont(_statusText, LocalFont(_status, host));
        bool mine = person is { IsDestroyed: false } && ReferenceEquals(viewer, person);
        bool lookOnly = shown || mine && SessionEditConsent.Shows(person, panel);
        string text = person is not { IsDestroyed: false } ? Allowed.Resolve()
            : shown && looking ? EditConsentLocale.LookTitle(SessionPermissionsPanel.DisplayName(person)).Resolve()
            : shown ? InspectorLocale.ShownToYou(SessionPermissionsPanel.DisplayName(person)).Resolve()
            : mine ? (lookOnly ? InspectorLocale.ShownToOthers : OwnContent).Resolve()
            : EditConsentLocale.InspectorGranted(SessionPermissionsPanel.DisplayName(person)).Resolve();
        if (_statusText != null && _statusText.Content.Value != text)
            _statusText.Content.Value = text;
        var tint = lookOnly ? InspectorUI.MutedColor : DashTheme.Positive;
        if (_statusText != null && _statusText.Color.Value != tint)
            _statusText.Color.Value = tint;
    }

    private void Hide(Canvas canvas, Slot subtree)
    {
        for (var at = subtree.Parent; at != null; at = at.Parent)
            if (_wanted.Contains(at))
                return;
        _wanted.Add(subtree);
        canvas.SetLocallyExcluded(subtree, true, this);
        _hidden[subtree] = canvas;
    }

    private static IAssetProvider<FontSet> LocalFont(Slot local, Slot context)
    {
        var theme = context.GetComponentInParents<UITheme>();
        var font = context.GetComponentInParents<PanelShell>()?.Font.Target ?? theme?.Font.Target
            ?? theme?.Slot.FindChild("ThemeFont", recursive: false)?.GetComponent<FontProvider>();
        if (font != null)
            return font;

        // theme getters can create shared assets and a permission notice has to work before those arrive - xlinka
        var fallback = local.GetOrAttachComponent<FontProvider>();
        if (fallback.URL.Value == null)
            fallback.URL.Value = DashTheme.FontSemibold;
        if (fallback.FallbackURLs.Count == 0)
            fallback.FallbackURLs.Add(DashTheme.FontRegular);
        return fallback;
    }

    private static void SetFont(Text? text, IAssetProvider<FontSet> font)
    {
        if (text != null && !ReferenceEquals(text.Font.Target, font))
            text.Font.Target = font;
    }

    private void ShowNotice(Canvas canvas, Slot content, User? person, User? viewer, Slot? detail, bool pendingTarget)
    {
        var parent = detail?.Parent ?? canvas.Slot;
        if (_overlay == null || _overlay.IsDestroyed || !ReferenceEquals(_overlay.Parent, parent))
        {
            if (_overlay is { IsDestroyed: false })
                _overlay.Destroy();
            _overlay = parent.AddLocalSlot("Inspector permission");
            var rect = _overlay.AttachComponent<RectTransform>();
            _overlay.AttachComponent<SkipLayout>();
            InspectorUI.FillParent(rect);
            rect.OffsetMin.Value = new float2(20f, 20f);
            rect.OffsetMax.Value = new float2(-20f, -70f);
            _overlay.AttachComponent<Image>().Tint.Value = DashTheme.Panel;
            _overlay.AttachComponent<PointerBlocker>();
            _overlay.AttachComponent<DrawBatchRoot>().OverlayLevel = 4;
            BuildCard(content);
        }
        float availableWidth = (parent.GetComponent<RectTransform>()?.ArrangedRect.width ?? CardWidth + 72f) - 40f;
        if (detail?.GetComponent<RectTransform>() is { } detailRect
            && parent.GetComponent<RectTransform>() is { } parentRect
            && _overlay.GetComponent<RectTransform>() is { } noticeRect)
        {
            noticeRect.AnchorMin.Value = noticeRect.AnchorMax.Value = float2.Zero;
            var area = detailRect.ArrangedRect;
            var origin = parentRect.ArrangedRect.Min;
            var min = area.Min - origin;
            var max = area.Max - origin;
            availableWidth = area.width;
            if (noticeRect.OffsetMin.Value != min) noticeRect.OffsetMin.Value = min;
            if (noticeRect.OffsetMax.Value != max) noticeRect.OffsetMax.Value = max;
        }
        if (_cardRect != null)
        {
            float width = MathF.Min(CardWidth, MathF.Max(0f, availableWidth - 32f));
            var min = new float2(-width * 0.5f, -CardHeight * 0.5f);
            var max = new float2(width * 0.5f, CardHeight * 0.5f);
            if (_cardRect.OffsetMin.Value != min) _cardRect.OffsetMin.Value = min;
            if (_cardRect.OffsetMax.Value != max) _cardRect.OffsetMax.Value = max;
        }
        if (!_overlay.ActiveSelf.Value)
            _overlay.ActiveSelf.Value = true;
        var font = LocalFont(_overlay, content);
        SetFont(_heading, font);
        SetFont(_ownerLabel, font);
        SetFont(_message, font);
        SetFont(_buttonLabel, font);
        _owner = pendingTarget ? null : person;
        string heading = Required.Resolve();
        string ownerName = OwnerUnavailable.Resolve();
        string text = pendingTarget ? Loading.Resolve() : Unavailable.Resolve();
        string label = OwnerUnavailable.Resolve();
        color messageColor = InspectorUI.MutedColor;
        bool canAsk = false;
        if (_owner is { } owner)
        {
            ownerName = SessionPermissionsPanel.DisplayName(owner);
            var state = SessionEditConsent.StateOf(viewer, owner);
            string left = EditConsentLocale.Clock(SessionEditConsent.SecondsLeft(viewer, owner));
            text = state switch
            {
                EditAskState.Pending => Pending.Resolve(),
                EditAskState.Denied => Declined.Resolve(),
                EditAskState.Waiting => Waiting.Resolve(),
                _ => Explanation.Resolve(),
            };
            label = state switch
            {
                EditAskState.Pending => Sent.Resolve(),
                EditAskState.Denied or EditAskState.Waiting => "Inspector.PermissionRetry".AsLocale("Ask again in {0}", left).Resolve(),
                _ => Request.Resolve(),
            };
            if (state == EditAskState.Pending)
                heading = Sent.Resolve();
            if (state == EditAskState.Denied)
                messageColor = DashTheme.Warning;
            canAsk = state == EditAskState.None;
        }
        if (_heading != null && _heading.Content.Value != heading)
            _heading.Content.Value = heading;
        if (_ownerLabel != null && _ownerLabel.Content.Value != ownerName)
            _ownerLabel.Content.Value = ownerName;
        if (_message != null && _message.Content.Value != text)
            _message.Content.Value = text;
        if (_message != null && _message.Color.Value != messageColor)
            _message.Color.Value = messageColor;
        if (_buttonLabel != null && _buttonLabel.Content.Value != label)
            _buttonLabel.Content.Value = label;
        if (_ask != null && _ask.Interactable.Value != canAsk)
            _ask.Interactable.Value = canAsk;
    }

    private void BuildCard(Slot content)
    {
        var card = _overlay!.AddSlot("Access card");
        _cardRect = card.AttachComponent<RectTransform>();
        _cardRect.AnchorMin.Value = _cardRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        var backing = card.AttachComponent<Image>();
        backing.Tint.Value = DashTheme.Surface;
        backing.CornerRadius.Value = DashTheme.RadiusPanel;
        var layout = card.AttachComponent<VerticalLayout>();
        layout.PaddingLeft.Value = layout.PaddingRight.Value = 24f;
        layout.PaddingTop.Value = layout.PaddingBottom.Value = 24f;
        layout.Spacing.Value = 12f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        var ui = new UIBuilder(card);
        var theme = content.GetComponentInParents<UITheme>();
        ui.FontSize(InspectorUI.FontSize).CornerRadius(DashTheme.RadiusControl).Font(LocalFont(_overlay!, content));
        ui.TextColor(theme?.TextPrimary.Value ?? InspectorUI.TextColor);
        ui.BackgroundColor(theme?.ButtonFill.Value ?? DashTheme.Surface);
        ui.RoundedSprite(null);
        // zero flex has to override the text and button metrics or the notice stretches across the whole panel - xlinka
        ui.FlexibleHeight(0f).AllowZero(true);

        ui.PushStyle().MinHeight(48f).PreferredHeight(48f);
        var iconRow = ui.Next("Lock");
        var badge = iconRow.AddSlot("Badge");
        Center(badge.AttachComponent<RectTransform>(), 48f);
        var badgeImage = badge.AttachComponent<Image>();
        badgeImage.Tint.Value = DashTheme.AccentSoft;
        badgeImage.CornerRadius.Value = DashTheme.RadiusCard;
        var glyph = badge.AddSlot("Icon");
        Center(glyph.AttachComponent<RectTransform>(), 28f);
        var picture = glyph.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.AllowCompression.Value = false;
        picture.MaxSizeOverride.Value = -1;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/lock.svg");
        var icon = glyph.AttachComponent<Image>();
        icon.Texture.Target = picture;
        icon.Tint.Value = DashTheme.Accent;
        ui.PopStyle();

        _heading = CardLabel(ui, 28f, 64f, InspectorUI.TextColor);
        _ownerLabel = CardLabel(ui, 22f, 48f, InspectorUI.TextColor);
        _ownerLabel.Ellipsis.Value = true;
        _message = CardLabel(ui, 20f, 80f, InspectorUI.MutedColor);

        ui.PushStyle().MinHeight(52f).PreferredHeight(52f).FontSize(22f).TextColor(DashTheme.OnAccent);
        _ask = ui.Button("", background: DashTheme.Accent);
        if (_ask.Slot.GetComponent<StateTint>() is { } colors)
        {
            colors.RestColor.Value = DashTheme.Accent;
            colors.HoverColor.Value = DashTheme.AccentHover;
            colors.PushedColor.Value = DashTheme.AccentPressed;
            colors.DisabledColor.Value = DashTheme.SurfacePressed;
        }
        _ask.Clicked += (_, context) =>
        {
            if (_world is { } here && _owner is { IsDestroyed: false } owner
                && ReferenceEquals(context.Actor ?? here.LocalUser, here.LocalUser))
                SessionEditConsent.Ask(here, owner);
        };
        _buttonLabel = _ask.Slot.GetComponentInChildren<Text>();
        if (_buttonLabel != null)
        {
            _buttonLabel.WordWrap.Value = true;
            _buttonLabel.RichText.Value = false;
            _buttonLabel.RectTransform!.OffsetMin.Value = new float2(12f, 4f);
            _buttonLabel.RectTransform.OffsetMax.Value = new float2(-12f, -4f);
        }
        ui.PopStyle();
    }

    private static Text CardLabel(UIBuilder ui, float size, float height, color tint)
    {
        ui.PushStyle().MinHeight(height).PreferredHeight(height);
        var text = ui.Text("", size, tint);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = true;
        text.RichText.Value = false;
        text.ClipToRect.Value = true;
        ui.PopStyle();
        return text;
    }

    private static void Center(RectTransform rect, float size)
    {
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-size * 0.5f, -size * 0.5f);
        rect.OffsetMax.Value = new float2(size * 0.5f, size * 0.5f);
    }

    public void Dispose()
    {
        foreach (var entry in _hidden)
            if (!entry.Value.IsDestroyed)
                entry.Value.SetLocallyExcluded(entry.Key, false, this);
        _hidden.Clear();
        if (_overlay is { IsDestroyed: false })
            _overlay.Destroy();
        if (_status is { IsDestroyed: false })
            _status.Destroy();
        _overlay = null;
        _status = null;
    }
}
