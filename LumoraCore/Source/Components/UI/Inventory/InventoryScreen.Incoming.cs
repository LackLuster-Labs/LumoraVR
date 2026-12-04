// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// INCOMING SHARES: what others shared with this account waits here for a yes, a no, or a block on the sender. a yes
// lands in the shared with me folder, from where it moves like anything else of theirs - xlinka
public sealed partial class InventoryScreen
{
    private const float IncomingWidth = 720f;
    private const float IncomingHeight = 540f;
    private const float IncomingRow = 60f;
    private const int IncomingPerPage = 5;
    private const float IncomingArt = 44f;
    private const float IncomingButtonsRoom = 270f;
    private const int BlockedShown = 4;
    private const float BlockedChipWidth = 150f;

    private static color IncomingInk => InventoryCard.IncomingInk;

    private Slot? _incomingRoot;
    private Slot? _incomingBody;
    private bool _incomingOpen;
    private bool _incomingBusy;
    private string? _incomingProblem;
    private int _incomingPage;
    private int _blockedPage;
    // a block asks twice, the sender's id while the second press is open
    private string? _blockArmed;
    private float _blockArmedLeft;
    // pictures still on their way, tried again each frame for a while, then the letter stays
    private readonly List<(ArtBlock Art, InventoryShareRequest Request)> _incomingArt = new();
    private float _incomingArtLeft;

    private void BuildIncomingPanel(Slot root)
    {
        _incomingRoot = root.AddSlot("Incoming");
        BrowserParts.Fill(_incomingRoot.AttachComponent<RectTransform>());
        _incomingRoot.AttachComponent<SkipLayout>();
        _incomingRoot.ActiveSelf.Value = false;

        var backdrop = _incomingRoot.AddSlot("Backdrop");
        BrowserParts.Fill(backdrop.AttachComponent<RectTransform>());
        backdrop.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        backdrop.AttachComponent<Button>().Clicked += (_, _) => CloseIncoming();
        backdrop.AttachComponent<Image>().Tint.Value = DashTheme.ModalScrim;

        var panel = _incomingRoot.AddSlot("Panel");
        var panelRect = panel.AttachComponent<RectTransform>();
        panelRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        panelRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        panelRect.OffsetMin.Value = new float2(-IncomingWidth * 0.5f, -IncomingHeight * 0.5f);
        panelRect.OffsetMax.Value = new float2(IncomingWidth * 0.5f, IncomingHeight * 0.5f);
        panel.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        BrowserParts.Panel(panel, DashTheme.Panel, DashTheme.RadiusCard, IncomingInk.WithAlpha(0.45f), 1.5f);
        panel.AttachComponent<Button>();

        var band = panel.AddSlot("Band");
        BrowserParts.PinTop(band.AttachComponent<RectTransform>(), 0f, 4f, DashTheme.RadiusCard);
        BrowserParts.Panel(band, IncomingInk.WithAlpha(0.85f), 2f);

        _incomingBody = BrowserParts.Child(panel, "Body");
        ShareInbox.Changed += OnInboxChanged;
    }

    // a notice asking for incoming, from whichever world it was pressed in
    private void OnIncomingRequested() => OnUi(() =>
    {
        var dash = Dashboard.Of(Slot);
        var local = UserspaceDashboard.LocalInstance;
        if (local != null && ReferenceEquals(local.Dashboard, dash) && !local.IsOpen.Value)
            local.Open();
        dash?.SwitchTo(this);
        OpenIncoming();
    });

    private void OnInboxChanged() => OnUi(() =>
    {
        _sidebar.SetIncoming(ShareInbox.Count);
        if (_incomingOpen && !_incomingBusy)
            RebuildIncoming();
    });

    internal void OpenIncoming()
    {
        if (_incomingRoot == null)
            return;
        if (_carried.HasValue)
            CancelCarry();
        CloseDialog();
        CloseShare();
        CloseRequests();
        _incomingOpen = true;
        _incomingProblem = null;
        _incomingPage = 0;
        _blockedPage = 0;
        _blockArmed = null;
        _incomingRoot.ActiveSelf.Value = true;
        ShareInbox.Refresh();
        RebuildIncoming();
    }

    private void CloseIncoming()
    {
        if (!_incomingOpen || _incomingRoot == null)
            return;
        _incomingOpen = false;
        _incomingBusy = false;
        _blockArmed = null;
        _incomingRoot.ActiveSelf.Value = false;
        MarkDirty();
        Reload();
    }

    private void TickIncoming(float delta)
    {
        if (_blockArmed == null)
            return;
        _blockArmedLeft -= delta;
        if (_blockArmedLeft > 0f)
            return;
        _blockArmed = null;
        if (_incomingOpen)
            RebuildIncoming();
    }

    private void Answer(Func<System.Threading.Tasks.Task<InventoryResult>> call)
    {
        if (_incomingBusy)
            return;
        _incomingBusy = true;
        _incomingProblem = null;
        _blockArmed = null;
        RebuildIncoming();
        Await(System.Threading.Tasks.Task.Run(call), result =>
        {
            _incomingBusy = false;
            SetStatus(result.Message, result.Ok ? DashTheme.TextDim : DashTheme.Warning);
            if (!result.Ok)
                _incomingProblem = result.Message;
            if (_incomingOpen)
                RebuildIncoming();
            Reload();
        }, _ =>
        {
            _incomingBusy = false;
            if (_incomingOpen)
                RebuildIncoming();
        });
    }

    private void AcceptIncoming(InventoryShareRequest request)
        => Answer(() => Inventory.AcceptShareAsync(request));

    private void DeclineIncoming(InventoryShareRequest request)
        => Answer(() => Inventory.DeclineShareAsync(request));

    private void BlockSender(InventoryShareRequest request)
    {
        if (_blockArmed != request.SenderId)
        {
            _blockArmed = request.SenderId;
            _blockArmedLeft = ConfirmSeconds;
            SetStatus(InventoryScreenLocale.ConfirmBlock(SenderLabel(request)).Resolve(), DashTheme.Warning);
            RebuildIncoming();
            return;
        }
        Answer(() => Inventory.BlockSharerAsync(request.SenderId, SenderLabel(request)));
    }

    private void UnblockSharer(InventoryShareBlock block)
        => Answer(() => Inventory.UnblockSharerAsync(block.UserId, block.Username.Length > 0 ? block.Username : block.UserId));

    private static string SenderLabel(InventoryShareRequest request) => request.SenderName.Length > 0 ? request.SenderName : request.SenderId;

    private void RebuildIncoming()
    {
        var body = _incomingBody;
        if (body == null || body.IsDestroyed)
            return;
        body.DestroyChildren();
        _incomingArt.Clear();

        var title = PinnedTop(body, "Title", 18f, 28f);
        _parts.Label(title, InventoryScreenLocale.Incoming.Resolve(), DashTheme.FontHeading, DashTheme.Text, BrowserParts.Weight.Bold);
        var sub = PinnedTop(body, "Sub", 46f, 18f);
        _parts.Label(sub, InventoryScreenLocale.IncomingSub.Resolve(), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);

        float y = 78f;
        var requests = ShareInbox.Requests;
        if (!ShareInbox.HasRead)
        {
            var wait = PinnedTop(body, "Wait", y, 20f);
            _parts.Label(wait, InventoryScreenLocale.IncomingAsking.Resolve(), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        }
        else if (requests.Count == 0)
        {
            var none = PinnedTop(body, "None", y, 20f);
            _parts.Label(none, InventoryScreenLocale.IncomingNone.Resolve(), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        }
        int pages = System.Math.Max(1, (requests.Count + IncomingPerPage - 1) / IncomingPerPage);
        _incomingPage = System.Math.Clamp(_incomingPage, 0, pages - 1);
        int first = _incomingPage * IncomingPerPage;
        for (int i = first; i < System.Math.Min(requests.Count, first + IncomingPerPage); i++)
        {
            AddIncomingRow(body, requests[i], y);
            y += IncomingRow;
        }

        AddBlockedList(body);

        var foot = body.AddSlot("Foot");
        BrowserParts.PinBottom(foot.AttachComponent<RectTransform>(), 16f, DashTheme.ControlHeight, ShareInset);
        var done = _parts.AddButton(foot, InventoryScreenLocale.Done.Resolve(), 84f, DashTheme.ControlHeight, DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed,
            DashTheme.OnAccent, BrowserParts.Weight.Semibold, CloseIncoming);
        BrowserParts.PinRight(done.Root.GetComponent<RectTransform>()!, 0f, 84f, 0f);
        var line = foot.AddSlot("Line");
        var lineRect = line.AttachComponent<RectTransform>();
        BrowserParts.Fill(lineRect);
        lineRect.OffsetMax.Value = new float2(-140f, 0f);
        string state = _incomingProblem ?? (_incomingBusy ? InventoryScreenLocale.Working : InventoryScreenLocale.IncomingWaiting(requests.Count)).Resolve();
        _parts.Label(line, pages > 1 ? state + " · " + InventoryScreenLocale.Page(_incomingPage + 1, pages).Resolve() : state, DashTheme.FontSmall,
            _incomingProblem != null ? DashTheme.Warning : DashTheme.TextDim, BrowserParts.Weight.Regular);
        if (pages > 1)
        {
            var next = _parts.AddButton(foot, "›", 36f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
                DashTheme.Text, BrowserParts.Weight.Semibold, () => { _incomingPage = (_incomingPage + 1) % pages; RebuildIncoming(); });
            BrowserParts.PinRight(next.Root.GetComponent<RectTransform>()!, 92f, 36f, 0f);
        }
        _incomingArtLeft = _incomingArt.Count > 0 ? ArtPatience : 0f;
    }

    private void AddIncomingRow(Slot body, InventoryShareRequest request, float y)
    {
        var row = PinnedTop(body, "Request", y, IncomingRow - 8f);
        BrowserParts.Panel(row, DashTheme.Surface.WithAlpha(0.7f), DashTheme.RadiusControl, IncomingInk.WithAlpha(0.3f), 1f);
        bool folder = request.TargetKind == "folder";

        var artHost = row.AddSlot("Art");
        var artRect = artHost.AttachComponent<RectTransform>();
        artRect.AnchorMin.Value = new float2(0f, 0.5f);
        artRect.AnchorMax.Value = new float2(0f, 0.5f);
        artRect.OffsetMin.Value = new float2(6f, -IncomingArt * 0.5f);
        artRect.OffsetMax.Value = new float2(6f + IncomingArt, IncomingArt * 0.5f);
        var art = new ArtBlock(_parts, artHost, DashTheme.RadiusControl, 18f, 0f);
        art.SetPlaceholder(null, request.Name);
        if (!folder && !string.IsNullOrEmpty(request.ThumbnailHash) && !(IncomingThumbnail(request) is { } picture && art.SetTexture(picture, whole: true)))
            _incomingArt.Add((art, request));

        float textLeft = 12f + IncomingArt;
        var name = row.AddSlot("Name");
        var nameRect = name.AttachComponent<RectTransform>();
        nameRect.AnchorMin.Value = new float2(0f, 0.5f);
        nameRect.AnchorMax.Value = new float2(1f, 1f);
        nameRect.OffsetMin.Value = new float2(textLeft, 0f);
        nameRect.OffsetMax.Value = new float2(-(IncomingButtonsRoom + 132f), -3f);
        _parts.Label(name, BrowserParts.Truncate(request.Name, 30), DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Semibold);

        var kindChip = _parts.AddChip(row, KindLabel(request).Resolve(), (folder ? InventoryCard.ShareInk : DashTheme.Accent).WithAlpha(0.8f), DashTheme.OnAccent, 58f);
        PinChip(kindChip.Root, IncomingButtonsRoom + 128f, 58f);
        bool writes = request.Access == Inventory.AccessWrite;
        var accessChip = _parts.AddChip(row, (writes ? InventoryScreenLocale.CanSave : InventoryScreenLocale.CanLook).Resolve(),
            writes ? IncomingInk.WithAlpha(0.85f) : DashTheme.SurfaceHover, writes ? DashTheme.GlyphInk(IncomingInk) : DashTheme.TextDim, 64f);
        PinChip(accessChip.Root, IncomingButtonsRoom + 60f, 64f);

        string sender = BrowserParts.Truncate(SenderLabel(request), 16);
        float senderWidth = MathF.Min(140f, 18f + 6.6f * sender.Length);
        var who = _parts.AddButton(row, sender, senderWidth, 20f, IncomingInk.WithAlpha(0.14f), IncomingInk.WithAlpha(0.3f), IncomingInk.WithAlpha(0.4f),
            IncomingInk, BrowserParts.Weight.Semibold, () => Profiles.Open(request.SenderId));
        var whoRect = who.Root.GetComponent<RectTransform>()!;
        whoRect.AnchorMin.Value = new float2(0f, 0f);
        whoRect.AnchorMax.Value = new float2(0f, 0.5f);
        whoRect.OffsetMin.Value = new float2(textLeft, 4f);
        whoRect.OffsetMax.Value = new float2(textLeft + senderWidth, -2f);

        string rest = InventoryScreenLocale.IncomingWhen(Ago(request.CreatedAt)).Resolve();
        if (!string.IsNullOrEmpty(request.ViaGroupName))
            rest += " " + InventoryScreenLocale.IncomingThrough(BrowserParts.Truncate(request.ViaGroupName!, 18)).Resolve();
        else if (request.OwnerId != request.SenderId && request.OwnerName.Length > 0)
            rest += " " + InventoryScreenLocale.IncomingOwner(BrowserParts.Truncate(request.OwnerName, 18)).Resolve();
        var line = row.AddSlot("Line");
        var lineRect = line.AttachComponent<RectTransform>();
        lineRect.AnchorMin.Value = new float2(0f, 0f);
        lineRect.AnchorMax.Value = new float2(1f, 0.5f);
        lineRect.OffsetMin.Value = new float2(textLeft + senderWidth + 6f, 3f);
        lineRect.OffsetMax.Value = new float2(-(IncomingButtonsRoom + 4f), 0f);
        _parts.Label(line, rest, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);

        var accept = _parts.AddButton(row, InventoryScreenLocale.Accept.Resolve(), 86f, 30f, IncomingInk.WithAlpha(0.28f), IncomingInk.WithAlpha(0.4f), IncomingInk.WithAlpha(0.5f),
            DashTheme.GlyphInk(IncomingInk), BrowserParts.Weight.Semibold, () => AcceptIncoming(request));
        PinRowButton(accept.Root, 10f, 86f);
        accept.SetEnabled(!_incomingBusy);
        var decline = _parts.AddButton(row, InventoryScreenLocale.Decline.Resolve(), 84f, 30f, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Semibold, () => DeclineIncoming(request));
        PinRowButton(decline.Root, 102f, 84f);
        decline.SetEnabled(!_incomingBusy);
        bool armed = _blockArmed == request.SenderId;
        var block = _parts.AddButton(row, (armed ? InventoryScreenLocale.Confirm : InventoryScreenLocale.Block).Resolve(), 74f, 30f, armed ? DashTheme.Negative : GroupPaint.DangerFill,
            GroupPaint.DangerHover, GroupPaint.DangerHover, armed ? DashTheme.OnAccent : DashTheme.Negative, BrowserParts.Weight.Semibold, () => BlockSender(request));
        PinRowButton(block.Root, 192f, 74f);
        block.SetEnabled(!_incomingBusy);
    }

    private static LocaleText KindLabel(InventoryShareRequest request)
    {
        if (request.TargetKind == "folder")
            return InventoryScreenLocale.KindFolder;
        if (string.Equals(request.ItemKind, Inventory.WorldKind, StringComparison.OrdinalIgnoreCase))
            return InventoryScreenLocale.KindWorld;
        if (string.Equals(request.ItemKind, Inventory.AvatarKind, StringComparison.OrdinalIgnoreCase))
            return InventoryScreenLocale.KindAvatar;
        if (string.Equals(request.ItemKind, Inventory.ImageKind, StringComparison.OrdinalIgnoreCase))
            return InventoryScreenLocale.KindImage;
        return InventoryScreenLocale.KindItem;
    }

    private static void PinChip(Slot chip, float fromRight, float width)
    {
        var rect = chip.GetComponent<RectTransform>()!;
        rect.AnchorMin.Value = new float2(1f, 1f);
        rect.AnchorMax.Value = new float2(1f, 1f);
        rect.OffsetMin.Value = new float2(-fromRight, -(5f + DashTheme.ChipHeight));
        rect.OffsetMax.Value = new float2(-fromRight + width, -5f);
    }

    private static void PinRowButton(Slot button, float fromRight, float width)
    {
        var rect = button.GetComponent<RectTransform>()!;
        rect.AnchorMin.Value = new float2(1f, 0.5f);
        rect.AnchorMax.Value = new float2(1f, 0.5f);
        rect.OffsetMin.Value = new float2(-(fromRight + width), -15f);
        rect.OffsetMax.Value = new float2(-fromRight, 15f);
    }

    private void AddBlockedList(Slot body)
    {
        var blocked = ShareInbox.Blocked;
        int pages = System.Math.Max(1, (blocked.Count + BlockedShown - 1) / BlockedShown);
        _blockedPage = System.Math.Clamp(_blockedPage, 0, pages - 1);
        var heading = body.AddSlot("BlockedHeading");
        BrowserParts.PinBottom(heading.AttachComponent<RectTransform>(), 92f, 18f, ShareInset);
        string title = InventoryScreenLocale.BlockedHeading.Resolve();
        if (pages > 1)
        {
            title += " · " + InventoryScreenLocale.Page(_blockedPage + 1, pages).Resolve();
            var next = _parts.AddButton(heading, "›", 28f, 20f, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
                DashTheme.Text, BrowserParts.Weight.Semibold, () => { _blockedPage = (_blockedPage + 1) % pages; RebuildIncoming(); });
            BrowserParts.PinRight(next.Root.GetComponent<RectTransform>()!, 0f, 28f, 0f);
            next.SetEnabled(!_incomingBusy);
        }
        _parts.Label(heading, title, DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold);

        var strip = body.AddSlot("Blocked");
        BrowserParts.PinBottom(strip.AttachComponent<RectTransform>(), 62f, 26f, ShareInset);
        if (blocked.Count == 0)
        {
            _parts.Label(strip, InventoryScreenLocale.NoneBlocked.Resolve(), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
            return;
        }
        int first = _blockedPage * BlockedShown;
        for (int i = first; i < System.Math.Min(first + BlockedShown, blocked.Count); i++)
        {
            var block = blocked[i];
            float x = (i - first) * (BlockedChipWidth + 8f);
            var chip = strip.AddSlot("Person");
            var rect = chip.AttachComponent<RectTransform>();
            rect.AnchorMin.Value = new float2(0f, 0f);
            rect.AnchorMax.Value = new float2(0f, 1f);
            rect.OffsetMin.Value = new float2(x, 0f);
            rect.OffsetMax.Value = new float2(x + BlockedChipWidth, 0f);
            BrowserParts.Panel(chip, DashTheme.Surface.WithAlpha(0.8f), DashTheme.RadiusControl, DashTheme.Outline, 1f);
            _parts.Label(chip, BrowserParts.Truncate(block.Username.Length > 0 ? block.Username : block.UserId, 11), DashTheme.FontSmall, DashTheme.Text,
                BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, 9f, 72f);
            var unblock = _parts.AddButton(chip, InventoryScreenLocale.Unblock.Resolve(), 66f, 20f, IncomingInk.WithAlpha(0.18f), IncomingInk.WithAlpha(0.32f),
                IncomingInk.WithAlpha(0.42f), IncomingInk, BrowserParts.Weight.Semibold, () => UnblockSharer(block));
            BrowserParts.PinRight(unblock.Root.GetComponent<RectTransform>()!, 3f, 66f, 3f);
            unblock.SetEnabled(!_incomingBusy);
        }
    }

    private IAssetProvider<TextureAsset>? IncomingThumbnail(InventoryShareRequest request)
        => ThumbnailFor(new InventoryEntry(request.TargetId, request.Name, InventoryEntryKind.Item, request.CreatedAt, 0, 0, request.ItemKind ?? string.Empty,
            string.Empty, request.ThumbnailHash, Inventory.Root, null) { OwnerId = request.OwnerId });

    private void TickIncomingArt(float delta)
    {
        if (!_incomingOpen || _incomingArt.Count == 0 || _incomingArtLeft <= 0f)
            return;
        _incomingArtLeft -= delta;
        for (int i = _incomingArt.Count - 1; i >= 0; i--)
        {
            var (art, request) = _incomingArt[i];
            if (art.Root.IsDestroyed || (IncomingThumbnail(request) is { } picture && art.SetTexture(picture, whole: true)))
                _incomingArt.RemoveAt(i);
        }
    }
}
