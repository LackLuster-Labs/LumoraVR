// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// what the session and the assets are doing right now. Copy gives it as plain text for a bug report and that is
// always in english - xlinka
[ComponentCategory("Hidden")]
public sealed class DebugScreen : DashboardScreen
{
    private const float RefreshInterval = 0.25f;
    private const float SideMargin = 22f;
    private const float TopMargin = 16f;
    private const float SectionGap = 14f;
    private const float UnderGap = 8f;
    private const float ReloadHeight = 54f;
    private const double CopiedSeconds = 1.6;
    private const double FitSeconds = 0.4;

    private enum Page
    {
        Network,
        Assets,
    }

    private static readonly LocaleText NetworkWord = LocaleText.Keyed("Debug.Tab.Network", "Network");
    private static readonly LocaleText AssetsWord = LocaleText.Keyed("Debug.Tab.Assets", "Assets");
    private static readonly LocaleText NetworkLine = LocaleText.Keyed("Debug.Network.Blurb", "What this session sends, receives and had to repair");
    private static readonly LocaleText AssetsLine = LocaleText.Keyed("Debug.Assets.Blurb", "Files on their way, from us and from people here");
    private static readonly LocaleText CopyWord = LocaleText.Keyed("Debug.Copy", "Copy");
    private static readonly LocaleText CopiedWord = LocaleText.Keyed("Debug.Copied", "Copied");
    private static readonly LocaleText CopyTip = LocaleText.Keyed("Debug.Copy.Tip", "Copies this page as text, for a bug report");
    private static readonly LocaleText Alone = LocaleText.Keyed("Debug.Network.Alone", "Not in a session right now.");
    private static readonly LocaleText ReloadLabel = LocaleText.Keyed("Debug.Assets.Reload", "Reload assets");
    private static readonly LocaleText ReloadHint =
        LocaleText.Keyed("Debug.Assets.ReloadHint", "Loads every asset of the world you're in again. A big world stands still for a moment");

    private BigSideList? _side;
    private BigTitleRow? _title;
    private QuickButton? _copy;
    private Slot? _tools;
    private RectTransform? _headRect;
    private RectTransform? _bodyRect;
    private BigPane? _pane;
    private BigEmpty? _empty;
    private Dashboard? _dashboard;
    private Slot? _body;
    private Slot? _networkSlot;
    private Slot? _assetsSlot;
    private Page _page;
    private bool _alone;
    private float2 _laid;
    private float _refreshAccum;
    private double _copiedUntil = -1;
    private double _fitUntil = -1;

    private DebugCard _session = null!;
    private DebugCard _traffic = null!;
    private DebugCard _repairs = null!;
    private DebugCard _queues = null!;
    private DebugCard _loading = null!;
    private DebugCard _service = null!;
    private DebugCard _peers = null!;
    private DebugTransfers _serviceFiles = null!;
    private DebugTransfers _peerFiles = null!;
    private Slot _reloadRow = null!;
    private Text _reloadStatus = null!;

    protected internal override bool ToEdges => true;

    protected override void BuildContent(UIBuilder builder)
    {
        if (Dashboard.Of(Slot) is not { } dash)
            return;
        var hue = ActionColour.Of(ActionColour.Debug);
        _side = new BigSideList(dash, builder.Current, hue, id => Show((Page)id));
        _side.Add((int)Page.Network, "broadcast", NetworkWord);
        _side.Add((int)Page.Assets, "package", AssetsWord);

        var head = SettingsUI.Child(_side.Content, "Head", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _headRect = SettingsUI.Rect(head);
        _title = new BigTitleRow(dash, SettingsUI.Fill(head, "Words"), () => { });
        _tools = QuickCentre.Row(head, "Tools", 8f, MainAxisAlignment.End);
        _copy = QuickButton.InRow(dash, _tools, "Copy", "copy", CopyWord, QuickButton.Look.Plain, Copy);
        LocaleTextRegistry.Bind(_copy.Button.Tip, CopyTip);

        _body = SettingsUI.Fill(_side.Content, "Body");
        _bodyRect = SettingsUI.Rect(_body);
        _pane = new BigPane(_body, DashWindow.GripSize - UnderGap);
        _dashboard = dash;
        Show(Page.Network);
    }

    private void Need(Page page)
    {
        if (page == Page.Network && _networkSlot == null)
            BuildNetwork(_dashboard!, _networkSlot = SettingsUI.Fill(_pane!.Content, "Network"));
        else if (page == Page.Assets && _assetsSlot == null)
            BuildAssets(_dashboard!, _assetsSlot = SettingsUI.Fill(_pane!.Content, "Assets"));
    }

    // the order of the cells is what FillNetwork and FillAssets count by
    private void BuildNetwork(Dashboard dash, Slot page)
    {
        _session = new DebugCard(dash, page, "Session", Word("Session", "Session"));
        _session.Add("World", Word("World", "World"), wide: true);
        _session.Add("Id", Word("SessionId", "Session ID"), wide: true, mono: true);
        _session.Add("Role", Word("Role", "Your role"));
        _session.Add("Visibility", Word("Visibility", "Who can come in"));
        _session.Add("Users", Word("Users", "People"));
        _session.Add("Rate", Word("Rate", "Tick rate"));

        _traffic = new DebugCard(dash, page, "Traffic", Word("Traffic", "Traffic"));
        _traffic.Add("DeltasOut", Word("DeltasOut", "Changes sent"));
        _traffic.Add("DeltasIn", Word("DeltasIn", "Changes received"));
        _traffic.Add("FullsOut", Word("FullsOut", "Full states sent"));
        _traffic.Add("FullsIn", Word("FullsIn", "Full states received"));
        _traffic.Add("StreamsOut", Word("StreamsOut", "Streams sent"));
        _traffic.Add("StreamsIn", Word("StreamsIn", "Streams received"));

        _repairs = new DebugCard(dash, page, "Repairs", Word("Repairs", "Repairs"));
        _repairs.Add("State", Word("State", "State"));
        _repairs.Add("Corrections", Word("Corrections", "Corrections"));
        _repairs.Add("Desyncs", Word("Desyncs", "Desyncs"));
        _repairs.Add("Duplicates", Word("Duplicates", "Doubled changes"));
        _repairs.Add("Mismatches", Word("Mismatches", "List mismatches"));
        _repairs.Add("Resyncs", Word("Resyncs", "Targeted resyncs"));

        _queues = new DebugCard(dash, page, "Queues", Word("Queues", "Waiting"));
        _queues.Add("Backlog", Word("Backlog", "Change batches"));
        _queues.Add("BacklogSize", Word("BacklogSize", "Size of those"));
        _queues.Add("ToProcess", Word("ToProcess", "Messages to handle"));
        _queues.Add("ToSend", Word("ToSend", "Messages to send"));
        _queues.Add("JobsUp", Word("JobsUp", "Files being sent"));
        _queues.Add("JobsDown", Word("JobsDown", "Files being received"));
        _queues.Add("Pending", Word("Pending", "Files asked for"));
        _queues.Add("Relay", Word("Relay", "Files to pass on"));
    }

    private void BuildAssets(Dashboard dash, Slot page)
    {
        _loading = new DebugCard(dash, page, "Loading", Word("Loading", "On this computer"));
        _loading.Add("Count", Word("LoadingCount", "Assets loading"));
        BuildReload(dash, page);

        _service = new DebugCard(dash, page, "Service", Word("Service", "From our servers"));
        _service.Add("Down", Word("Down", "Downloading"));
        _service.Add("Up", Word("Up", "Uploading"));
        _service.Add("Left", Word("Left", "Still to go"));
        _service.Add("DoneDown", Word("DoneDown", "Downloads done"));
        _service.Add("DoneUp", Word("DoneUp", "Uploads done"));
        _serviceFiles = new DebugTransfers(dash, page, "ServiceFiles");

        _peers = new DebugCard(dash, page, "Peers", Word("Peers", "From people in the session"));
        _peers.Add("Active", Word("Active", "On their way"));
        _peers.Add("JobsUp", Word("JobsUp", "Files being sent"));
        _peers.Add("JobsDown", Word("JobsDown", "Files being received"));
        _peers.Add("Pending", Word("Pending", "Files asked for"));
        _peerFiles = new DebugTransfers(dash, page, "PeerFiles");
    }

    private static LocaleText Word(string key, string english) => LocaleText.Keyed("Debug.Word." + key, english);

    // not on any menu, reloads every decoded asset of the focused world, a shit hitch on a big world -xlinka
    private void BuildReload(Dashboard dash, Slot page)
    {
        _reloadRow = SettingsUI.Child(page, "Reload", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _reloadRow.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_reloadRow, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var row = QuickCentre.Row(_reloadRow, "Tools", 8f, MainAxisAlignment.End, 12f, 12f);
        QuickButton.InRow(dash, row, "Press", "refresh", ReloadLabel, QuickButton.Look.Plain, ReloadFocused);
        _reloadStatus = SettingsUI.Label(_reloadRow, "Status", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(16f, 4f), new float2(-190f, -4f));
        _reloadStatus.WordWrap.Value = true;
        _reloadStatus.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_reloadStatus, ReloadHint);
    }

    private void ReloadFocused()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (world == null || world.IsDestroyed)
        {
            ShowReloadStatus(LocaleText.Keyed("Debug.Assets.NoWorld", "No world in focus."));
            return;
        }
        string name = world.WorldName?.Value ?? string.Empty;
        ShowReloadStatus(LocaleText.Keyed("Debug.Assets.Reloading", "Reloading the assets of {0}…", name));
        AssetReload.Run(world, report => World?.RunSynchronously(() => ShowReloadStatus(LocaleText.Keyed("Debug.Assets.Reloaded",
            "{0}: {1} loading again, {2} held by another world, {3} downloading again.", name, report.Reloaded, report.Kept, report.Downloads))));
    }

    private void ShowReloadStatus(LocaleText text)
    {
        if (_reloadStatus == null || _reloadStatus.IsDestroyed)
            return;
        LocaleTextRegistry.Bind(_reloadStatus, text);
        MarkDirty();
    }

    private void Copy()
    {
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (clipboard == null || _copy == null)
            return;
        clipboard.SetText(_page == Page.Network ? BuildNetworkInfo() : BuildAssetsInfo());
        Say(CopiedWord);
        _copiedUntil = (World?.Time.TotalTime ?? 0.0) + CopiedSeconds;
    }

    // the button is as wide as its word, so the layout has to run again
    private void Say(in LocaleText word)
    {
        _copy?.SetText(word.Resolve());
        _fitUntil = (World?.Time.TotalTime ?? 0.0) + FitSeconds;
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private void MarkDirty() => Slot.GetComponentInParents<Canvas>()?.MarkDirty();

    private void Show(Page page)
    {
        _page = page;
        _side?.Select((int)page);
        _pane?.ToTop();
        Again();
    }

    protected override void OnShow()
    {
        base.OnShow();
        Again();
    }

    private void Again()
    {
        bool network = _page == Page.Network;
        _title?.Set((network ? NetworkWord : AssetsWord).Resolve(), (network ? NetworkLine : AssetsLine).Resolve(), back: false);
        _laid = float2.Zero;
        Refresh();
        Lay();
    }

    public override void SwapLines(System.Collections.Generic.Dictionary<string, string> keys) => Again();

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Slot.ActiveSelf.Value || _pane == null)
            return;
        if (_copiedUntil >= 0 && World.Time.TotalTime >= _copiedUntil)
        {
            _copiedUntil = -1;
            Say(CopyWord);
        }
        // the word is measured a few frames after it changed, laid only once the button keeps the old words width
        if (World.Time.TotalTime < _fitUntil)
            Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
        _refreshAccum += delta;
        if (_refreshAccum >= RefreshInterval)
            Refresh();
        Lay();
    }

    // laid by hand so a narrow window puts fewer cells on a line

    private void Lay()
    {
        var room = RectTransform?.ArrangedRect.Size ?? float2.Zero;
        if (room.x <= 1f || room.y <= 1f || _side == null || _title == null || _pane == null || _tools == null || room == _laid)
            return;
        _laid = room;
        _side.Layout(room.x, room.y);
        float wide = _side.Folded ? room.x : room.x - BigSideList.Width - 1f;
        float tall = _side.Folded ? room.y + SettingsUI.Rect(_side.Content).OffsetMax.Value.y : room.y;
        float width = MathF.Max(1f, wide - SideMargin * 2f);
        const float copy = 120f;
        _title.Layout(width - copy);
        float top = TopMargin + _title.Height;
        SettingsUI.SetOffsets(_headRect!, new float2(SideMargin, -top), new float2(-SideMargin, -TopMargin));
        SettingsUI.SetOffsets(SettingsUI.Rect(_title.Slot), float2.Zero, new float2(-copy, 0f));
        SettingsUI.SetOffsets(_bodyRect!, new float2(SideMargin, UnderGap), new float2(-SideMargin, -(top + 12f)));
        float at = 0f;
        if (_alone)
            _pane.ToTop();
        else if (_page == Page.Network)
        {
            Stack(_session, ref at, width);
            Stack(_traffic, ref at, width);
            Stack(_repairs, ref at, width);
            Stack(_queues, ref at, width);
        }
        else
        {
            Stack(_loading, ref at, width);
            Under(_reloadRow, ReloadHeight, ref at, width);
            Stack(_service, ref at, width);
            if (_serviceFiles.Shown > 0)
                Under(_serviceFiles.Slot, _serviceFiles.Height, ref at, width);
            Stack(_peers, ref at, width);
            if (_peerFiles.Shown > 0)
                Under(_peerFiles.Slot, _peerFiles.Height, ref at, width);
        }
        _pane.SetHeight(MathF.Max(0f, at), MathF.Max(1f, tall - top - 12f - UnderGap));
        MarkDirty();
    }

    private static void Stack(DebugCard card, ref float at, float width)
    {
        if (!card.Shown)
            return;
        card.Lay(0f, at, width);
        at += card.Height + SectionGap;
    }

    // belongs to the card over it, so it stands closer
    private static void Under(Slot slot, float height, ref float at, float width)
    {
        SettingsUI.Place(slot, 0f, at - SectionGap + UnderGap, width, height);
        at += height + UnderGap;
    }

    // only what changed is written, a session at rest draws nothing

    private void Refresh()
    {
        if (_pane == null || _side == null)
            return;
        _refreshAccum = 0f;
        bool network = _page == Page.Network;
        var transferer = Engine.Current?.ActiveSessionTransferer;
        bool empty = network && transferer?.Session == null;
        if (!empty)
            Need(_page);
        if (_networkSlot != null)
            ListingStyle.SetActive(_networkSlot, network && !empty);
        if (_assetsSlot != null)
            ListingStyle.SetActive(_assetsSlot, !network);
        if (empty != _alone)
        {
            _alone = empty;
            if (empty)
            {
                _empty ??= new BigEmpty(_dashboard!, _body!, ActionColour.Of(ActionColour.Debug));
                _empty.Say(Alone, "broadcast");
            }
            ListingStyle.SetActive(_empty!.Slot, empty);
            _laid = float2.Zero;
            MarkDirty();
        }
        _side.SetCount((int)Page.Assets, Asset.LoadingCount);
        if (empty)
            return;
        if (network ? FillNetwork(transferer!) : FillAssets(transferer))
            MarkDirty();
    }

    private bool FillNetwork(Networking.Session.SessionAssetTransferer transferer)
    {
        var session = transferer.Session!;
        var world = session.World;
        var sync = session.Sync;
        var meta = session.Metadata;
        bool changed = _session.Set(0, world?.WorldName?.Value ?? "-");
        changed |= _session.Set(1, meta?.SessionId ?? "-");
        changed |= _session.Set(2, (world?.IsAuthority == true ? Word("Host", "Host") : Word("Guest", "Guest")).Resolve());
        changed |= _session.Set(3, meta == null ? "-" : (GroupSessionTags.IsMembersOnly(meta.Tags) ? AccessLabels.MembersOnly : Access(meta.Visibility)).Resolve());
        changed |= _session.Set(4, world?.GetAllUsers()?.Count ?? 0);
        changed |= _session.Set(5, sync == null ? "-" : sync.SyncRate + " Hz");
        changed |= _queues.Set(4, transferer.UploadJobCount);
        changed |= _queues.Set(5, transferer.DownloadJobCount);
        changed |= _queues.Set(6, transferer.PendingAssetRequestCount);
        changed |= _queues.Set(7, transferer.PendingRelayCount);
        if (_traffic.SetShown(sync != null) | _repairs.SetShown(sync != null))
        {
            _laid = float2.Zero;
            changed = true;
        }
        if (sync == null)
        {
            for (int i = 0; i < 4; i++)
                changed |= _queues.Set(i, "-");
            return changed;
        }
        changed |= _traffic.Set(0, sync.TotalSentDeltas);
        changed |= _traffic.Set(1, sync.TotalReceivedDeltas);
        changed |= _traffic.Set(2, sync.TotalSentFulls);
        changed |= _traffic.Set(3, sync.TotalReceivedFulls);
        changed |= _traffic.Set(4, sync.TotalSentStreams);
        changed |= _traffic.Set(5, sync.TotalReceivedStreams);
        changed |= sync.IsDesynced ? _repairs.Set(0, Word("OutOfStep", "Out of step").Resolve(), DashTheme.NegativeHover)
            : _repairs.Set(0, Word("InStep", "In step").Resolve(), DashTheme.Positive);
        changed |= _repairs.Set(1, sync.TotalCorrections);
        changed |= _repairs.Set(2, sync.TotalDesyncs);
        changed |= _repairs.Set(3, sync.TotalDuplicateDeltas);
        changed |= _repairs.Set(4, sync.TotalListMismatches);
        changed |= _repairs.Set(5, sync.TotalTargetedResyncs);
        changed |= _queues.Set(0, sync.PendingDeltaCount);
        changed |= _queues.Set(1, sync.PendingDeltaBytes / 1024 + " KB");
        changed |= _queues.Set(2, sync.MessagesToProcessCount);
        changed |= _queues.Set(3, sync.MessagesToTransmitCount);
        return changed;
    }

    private static LocaleText Access(Lumora.Nexus.Cloud.SessionVisibility visibility) => visibility switch
    {
        Lumora.Nexus.Cloud.SessionVisibility.Private => AccessLabels.Private,
        Lumora.Nexus.Cloud.SessionVisibility.LAN => AccessLabels.Lan,
        Lumora.Nexus.Cloud.SessionVisibility.Contacts => AccessLabels.Friends,
        _ => AccessLabels.Anyone,
    };

    private bool FillAssets(Networking.Session.SessionAssetTransferer? transferer)
    {
        bool changed = _loading.Set(0, Asset.LoadingCount);
        var totals = TransferRegistry.Totals();
        changed |= _service.Set(0, totals.downloads);
        changed |= _service.Set(1, totals.uploads);
        changed |= _service.Set(2, FormatBytes(totals.remainingBytes));
        changed |= _service.Set(3, TransferRegistry.CompletedDownloads);
        changed |= _service.Set(4, TransferRegistry.CompletedUploads);
        _serviceFiles.Begin();
        foreach (var entry in TransferRegistry.Snapshot())
        {
            _serviceFiles.Add(entry.IsUpload, ShortHash(entry.Hash), (float)entry.Fraction, entry.TotalBytes > 0
                ? FormatBytes(entry.TransferredBytes) + " / " + FormatBytes(entry.TotalBytes) : Word("SizeUnknown", "size unknown").Resolve());
        }
        bool moved = _serviceFiles.End() | _peers.SetShown(transferer != null);
        _peerFiles.Begin();
        if (transferer != null)
        {
            var transfers = transferer.GetActiveTransfers();
            changed |= _peers.Set(0, transfers.Count);
            changed |= _peers.Set(1, transferer.UploadJobCount);
            changed |= _peers.Set(2, transferer.DownloadJobCount);
            changed |= _peers.Set(3, transferer.PendingAssetRequestCount);
            foreach (var t in transfers)
                _peerFiles.Add(t.IsUpload, ShortName(t.Uri), t.Fraction, FormatBytes(t.Transferred) + " / " + FormatBytes(t.Total));
        }
        moved |= _peerFiles.End();
        if (moved)
            _laid = float2.Zero;
        return changed | moved | _serviceFiles.Shown + _peerFiles.Shown > 0;
    }

    private static string BuildNetworkInfo()
    {
        var transferer = Engine.Current?.ActiveSessionTransferer;
        var session = transferer?.Session;
        if (session == null)
            return "Not connected to a session.";

        var world = session.World;
        var sync = session.Sync;
        var meta = session.Metadata;
        int users = world?.GetAllUsers()?.Count ?? 0;

        var sb = new StringBuilder();
        sb.AppendLine($"Role: {(world?.IsAuthority == true ? "Host" : "Client")}");
        sb.AppendLine($"World: {world?.WorldName?.Value ?? "-"}");
        sb.AppendLine($"Session: {meta?.SessionId ?? "-"}");
        sb.AppendLine($"Visibility: {meta?.Visibility.ToString() ?? "-"}");
        sb.AppendLine($"Users: {users}");
        if (sync != null)
        {
            sb.AppendLine($"Tick rate: {sync.SyncRate} Hz");
            sb.AppendLine($"Deltas  sent/recv: {sync.TotalSentDeltas}/{sync.TotalReceivedDeltas}");
            sb.AppendLine($"Fulls   sent/recv: {sync.TotalSentFulls}/{sync.TotalReceivedFulls}");
            sb.AppendLine($"Streams sent/recv: {sync.TotalSentStreams}/{sync.TotalReceivedStreams}");
            sb.AppendLine($"Corrections: {sync.TotalCorrections}");
            sb.AppendLine($"Desyncs: {sync.TotalDesyncs}  dup deltas: {sync.TotalDuplicateDeltas}");
            sb.AppendLine($"List mismatches: {sync.TotalListMismatches}  targeted resyncs: {sync.TotalTargetedResyncs}");
            sb.AppendLine($"Delta backlog: {sync.PendingDeltaCount} batches / {sync.PendingDeltaBytes / 1024} KB{(sync.IsDesynced ? " (DESYNCED)" : "")}");
            sb.AppendLine($"Queues  proc/tx: {sync.MessagesToProcessCount}/{sync.MessagesToTransmitCount}");
        }
        sb.AppendLine($"Asset jobs  up/down: {transferer!.UploadJobCount}/{transferer.DownloadJobCount}");
        sb.Append($"Asset pending/relay: {transferer.PendingAssetRequestCount}/{transferer.PendingRelayCount}");
        return sb.ToString();
    }

    // two sources on one page, client to content service and client to session peers
    // assets in flight covers both plus the decode and upload after a transfer -xlinka
    private static string BuildAssetsInfo()
    {
        var sb = new StringBuilder();
        int loading = Asset.LoadingCount;
        sb.AppendLine($"Assets loading: {loading}");

        var cloud = TransferRegistry.Snapshot();
        var totals = TransferRegistry.Totals();
        sb.AppendLine($"Cloud: {totals.downloads} down / {totals.uploads} up"
            + (totals.remainingBytes > 0 ? $"  {FormatBytes(totals.remainingBytes)} left" : string.Empty)
            + $"  (done {TransferRegistry.CompletedDownloads} down / {TransferRegistry.CompletedUploads} up)");
        foreach (var entry in cloud)
        {
            string arrow = entry.IsUpload ? "up  " : "down";
            float fraction = (float)entry.Fraction;
            int pct = (int)(System.Math.Clamp(fraction, 0f, 1f) * 100f);
            string size = entry.TotalBytes > 0
                ? $"({FormatBytes(entry.TransferredBytes)}/{FormatBytes(entry.TotalBytes)})"
                : "(size unknown)";
            sb.AppendLine($"{arrow} {ShortHash(entry.Hash)}  [{Bar(fraction)}] {pct}%  {size}");
        }

        var transferer = Engine.Current?.ActiveSessionTransferer;
        if (transferer == null)
        {
            sb.AppendLine("Peers: not in a session.");
            return sb.ToString();
        }

        var transfers = transferer.GetActiveTransfers();
        sb.AppendLine($"Peers: {transfers.Count} active"
            + $"  jobs {transferer.UploadJobCount} up / {transferer.DownloadJobCount} down"
            + $"  pending {transferer.PendingAssetRequestCount}");
        foreach (var t in transfers)
        {
            string arrow = t.IsUpload ? "up  " : "down";
            int pct = (int)(System.Math.Clamp(t.Fraction, 0f, 1f) * 100f);
            sb.AppendLine($"{arrow} {ShortName(t.Uri)}  [{Bar(t.Fraction)}] {pct}%  ({FormatBytes(t.Transferred)}/{FormatBytes(t.Total)})");
        }
        return sb.ToString();
    }

    private static string ShortHash(string hash)
        => string.IsNullOrEmpty(hash) ? "?" : hash.Length > 14 ? hash.Substring(0, 14) : hash;

    private static string ShortName(Uri uri)
    {
        var s = uri.OriginalString;
        int slash = s.LastIndexOf('/');
        var name = slash >= 0 && slash + 1 < s.Length ? s.Substring(slash + 1) : s;
        return name.Length > 14 ? name.Substring(0, 14) : name;
    }

    private static string Bar(float fraction)
    {
        const int cells = 12;
        int filled = (int)(System.Math.Clamp(fraction, 0f, 1f) * cells + 0.5f);
        return new string('#', filled) + new string('-', cells - filled);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L)
            return $"{bytes / (1024f * 1024f):0.0}MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024f:0.0}KB";
        return $"{bytes}B";
    }
}
