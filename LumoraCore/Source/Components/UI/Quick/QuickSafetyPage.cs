// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickSafetyPage : QuickPage
{
    private const float HintHeight = 40f;
    private const float ListTop = 50f;
    private const float RowGap = 8f;
    private const int MaxRows = 4;
    private const float FooterHeight = 52f;
    private const int MuteChip = 0;
    private const int BlockChip = 1;
    private const int ReportChip = 2;

    private readonly QuickPersonRow?[] _rows = new QuickPersonRow?[MaxRows];
    private readonly List<User> _users = new();
    private Text? _empty;
    private Text? _more;
    private QuickTile? _blocked;
    private QuickTile? _nameplates;

    public override LocaleText Title => QuickLocale.TitleSafety;

    internal IReadOnlyList<QuickPersonRow?> Rows => _rows;
    internal QuickTile? BlockedTile => _blocked;
    internal QuickTile? NameplatesTile => _nameplates;
    public int PeopleShown { get; private set; }

    protected override void Build(Slot root, Dashboard dash)
    {
        var hint = SettingsUI.Label(root, "Hint", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -HintHeight), new float2(-2f, 0f));
        hint.WordWrap.Value = true;
        hint.Ellipsis.Value = false;
        hint.HitTarget.Value = false;
        LocaleTextRegistry.Bind(hint, QuickLocale.SafetyHint);

        for (int i = 0; i < MaxRows; i++)
        {
            var host = Band(root, "Person" + i, ListTop + i * (QuickPersonRow.Height + RowGap), QuickPersonRow.Height);
            _rows[i] = QuickPersonRow.Build(dash, host, PressRow, 92f, 92f, 86f);
            // a guest row has no Block or Report, Mute stays over the Mute above it
            _rows[i]!.KeepPlaces = true;
            host.ActiveSelf.Value = false;
        }
        _empty = SettingsUI.Label(root, "Empty", Regular(dash), DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(ListTop + 34f)), new float2(0f, -ListTop));
        _empty.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_empty, QuickLocale.SafetyEmpty);

        var footer = SettingsUI.Child(root, "Footer", float2.Zero, new float2(0.5f, 0f), float2.Zero, new float2(-6f, FooterHeight));
        footer.AttachComponent<DrawBatchRoot>();
        _blocked = QuickTile.Inline(dash, footer, "lock", ActionColour.Destroy, QuickLocale.BlockedAccounts, () => QuickActions.Blocked(Dash));
        var right = SettingsUI.Child(root, "Names", new float2(0.5f, 0f), new float2(1f, 0f), new float2(6f, 0f), new float2(0f, FooterHeight));
        right.AttachComponent<DrawBatchRoot>();
        _nameplates = QuickTile.Inline(dash, right, "nameplate", ActionColour.Of(ActionColour.Nameplates), QuickLocale.Nameplates,
            () => Menu?.ShowPage(QuickMenu.Page.Nameplates));
        _more = SettingsUI.Label(root, "More", Semibold(dash), DashTheme.FontSmall, DashTheme.Accent, TextHorizontalAlignment.Right,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -(ListTop + MaxRows * (QuickPersonRow.Height + RowGap) + 20f)),
            new float2(-2f, -(ListTop + MaxRows * (QuickPersonRow.Height + RowGap))));
        _more.Slot.AttachComponent<Button>().Clicked += (_, _) => QuickActions.PeopleHere(Dash);
    }

    private void PressRow(QuickPersonRow row, int chip)
    {
        if (row.Tag is not User user || user.IsDestroyed || user.IsLocal)
            return;
        string? account = user.AccountId?.Value;
        switch (chip)
        {
            case MuteChip:
                user.SetAudioLocallyBlocked(!user.IsAudioLocallyBlocked);
                break;
            case BlockChip:
                if (string.IsNullOrEmpty(account))
                    return;
                if (user.IsBlockedByMe)
                {
                    _ = Engine.Current?.Social?.UnblockAsync(account!);
                    break;
                }
                string name = user.UserName?.Value ?? account!;
                ModalHost.Confirm(Slot, PeopleLocale.BlockTitle(name), PeopleLocale.BlockMessage, PeopleLocale.Block,
                    () => _ = Engine.Current?.Social?.BlockAsync(account!));
                break;
            case ReportChip:
                if (!string.IsNullOrEmpty(account))
                    QuickActions.Open<PeopleScreen>(Dash, people => people.ShowPerson(account!, PersonView.Report));
                break;
        }
        Poll();
    }

    protected override void Poll()
    {
        if (_rows[0] == null)
            return;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        _users.Clear();
        if (world != null && !world.IsDestroyed && !world.IsUserspace)
            world.GetAllUsers(_users);
        _users.RemoveAll(u => u == null || u.IsDestroyed || u.IsLocal);
        int shown = System.Math.Min(_users.Count, MaxRows);
        PeopleShown = shown;
        bool signedIn = Engine.Current?.Social?.SelfId != null;
        for (int i = 0; i < MaxRows; i++)
        {
            var row = _rows[i]!;
            bool on = i < shown;
            ListingStyle.SetActive(row.Slot, on);
            if (!on)
            {
                row.Tag = null;
                continue;
            }
            var user = _users[i];
            row.Tag = user;
            bool muted = user.IsAudioLocallyBlocked;
            bool blocked = user.IsBlockedByMe;
            string? account = user.AccountId?.Value;
            bool guest = string.IsNullOrEmpty(account);
            string detail = blocked ? SessionLocale.BlockedByYou.Resolve() : muted ? SessionLocale.MutedForMe.Resolve()
                : guest ? QuickLocale.Guest.Resolve() : string.Empty;
            var dot = blocked ? DashTheme.Negative : muted ? DashTheme.Warning : DashTheme.Positive;
            row.Bind(user.UserName?.Value ?? WidgetLocale.Someone.Resolve(), guest ? Lumora.Core.Components.Avatar.NameplateTheme.GuestInk : DashTheme.Text, detail, dot, account);
            row.SetChip(MuteChip, (muted ? QuickLocale.Unmute : QuickLocale.MuteForMe).Resolve(), ActionColour.Of(ActionColour.Safety), true, true);
            row.SetChip(BlockChip, (blocked ? QuickLocale.Unblock : QuickLocale.Block).Resolve(),
                blocked ? ActionColour.Of(ActionColour.Unblock) : ActionColour.Destroy, !guest, signedIn);
            row.SetChip(ReportChip, QuickLocale.Report.Resolve(), ActionColour.Of(ActionColour.Report), !guest, signedIn);
        }
        if (_empty != null)
            ListingStyle.SetActive(_empty.Slot, shown == 0);
        if (_more != null)
        {
            int rest = _users.Count - shown;
            ListingStyle.SetText(_more, rest > 0 ? "+" + rest : string.Empty);
        }
        _blocked?.SetAvailable(signedIn ? null : QuickLocale.SignedOut.Resolve());
        _users.Clear();
    }
}
