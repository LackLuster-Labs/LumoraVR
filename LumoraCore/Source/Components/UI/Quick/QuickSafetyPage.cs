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
    private const float HintLine = 16f;
    private const float RowHeight = 50f;
    private const float RowGap = 6f;
    private const float Face = 34f;
    private const float WordWidth = 74f;

    private static readonly SettingsRowFit Fit = new();

    internal sealed class PersonRow
    {
        public Slot Slot = null!;
        public QuickFace Face = null!;
        public Text Name = null!;
        public Text Detail = null!;
        public QuickButton Mute = null!;
        public QuickButton Block = null!;
        public QuickButton Report = null!;
        public User? User;
    }

    private readonly List<PersonRow> _rows = new();
    private readonly List<User> _users = new();
    private Text? _hint;
    private Text? _heading;
    private Text? _empty;
    private Slot? _buttons;
    private QuickButton? _blocked;
    private QuickButton? _nameplates;
    private string? _laidFor;
    private float _listTop;
    private float _height;

    public override LocaleText Title => QuickLocale.TitleSafety;
    public override float ContentHeight => _height;

    internal IReadOnlyList<PersonRow> Rows => _rows;
    internal QuickButton? BlockedButton => _blocked;
    internal QuickButton? NameplatesButton => _nameplates;
    public int PeopleShown { get; private set; }

    protected override void Build(Slot root, Dashboard dash)
    {
        _hint = SettingsUI.Label(root, "Hint", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, new float2(0f, -HintLine * 2f), float2.Zero);
        _hint.WordWrap.Value = true;
        _hint.Ellipsis.Value = false;
        _hint.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _hint.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_hint, QuickLocale.SafetyHint);

        _buttons = Band(root, "Buttons", 0f, QuickButton.WideHeight);
        var halves = Cells(_buttons, 2, 8f);
        _blocked = QuickButton.Wide(dash, halves[0], "lock", ActionColour.Destroy, QuickLocale.BlockedAccounts, () => QuickActions.Blocked(Dash));
        _nameplates = QuickButton.Wide(dash, halves[1], "nameplate", ActionColour.Of(ActionColour.Nameplates), QuickLocale.Nameplates,
            () => Menu?.ShowPage(QuickMenu.Page.Nameplates));
        _heading = Heading(root, dash, "PeopleHeading", 0f, QuickLocale.PeopleHere);
        _empty = SettingsUI.Label(root, "Empty", Regular(dash), DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _empty.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_empty, QuickLocale.SafetyEmpty);
        Lay();
    }

    private void Lay()
    {
        var font = Dash?.Font.Target;
        string now = LocaleManager.CurrentLocale + BodyWidth + (font?.Asset is { IsValid: true });
        if (now == _laidFor || _hint == null || _buttons == null || _heading == null || _empty == null)
            return;
        _laidFor = now;
        float top = Fit.MeasureLines(font, _hint.Content.Value, DashTheme.FontSmall, BodyWidth) * HintLine;
        SettingsUI.SetOffsets(SettingsUI.Rect(_hint.Slot), new float2(0f, -top), float2.Zero);
        top += 10f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_buttons), new float2(0f, -(top + QuickButton.WideHeight)), new float2(0f, -top));
        top += QuickButton.WideHeight + 12f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_heading.Slot), new float2(0f, -(top + 18f)), new float2(0f, -top));
        top += 25f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_empty.Slot), new float2(0f, -(top + 20f)), new float2(0f, -top));
        _listTop = top;
        for (int i = 0; i < _rows.Count; i++)
            PlaceRow(_rows[i].Slot, i);
    }

    private void PlaceRow(Slot slot, int index)
    {
        float top = _listTop + index * (RowHeight + RowGap);
        SettingsUI.SetOffsets(SettingsUI.Rect(slot), new float2(0f, -(top + RowHeight)), new float2(0f, -top));
    }

    private PersonRow RowAt(int index)
    {
        while (_rows.Count <= index)
        {
            int i = _rows.Count;
            var dash = Dash!;
            var slot = Band(Slot, "Person" + i, 0f, RowHeight);
            PlaceRow(slot, i);
            slot.AttachComponent<DrawBatchRoot>();
            SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
            var row = new PersonRow { Slot = slot };
            var face = SettingsUI.Child(slot, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(10f, -Face * 0.5f), new float2(10f + Face, Face * 0.5f));
            row.Face = new QuickFace(dash, face, Face, dot: false);
            const float words = WordWidth * 3f + 12f + 10f;
            var lines = QuickCentre.Column(slot, "Lines", 1f, 10f + Face + 10f, words + 8f);
            row.Name = QuickCentre.Shrink(QuickCentre.Word(lines, "Name", Semibold(dash), 14f, DashTheme.Text, TextHorizontalAlignment.Left));
            row.Detail = QuickCentre.Shrink(QuickCentre.Word(lines, "Detail", Regular(dash), 11.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left));
            var right = QuickCentre.Row(slot, "Buttons", 6f, Helio.UI.Layout.MainAxisAlignment.End, 0f, 10f);
            row.Mute = Word(dash, right, "Mute", QuickLocale.MuteForMe, ActionColour.Of(ActionColour.Safety), () => Mute(row));
            row.Block = Word(dash, right, "Block", QuickLocale.Block, DashTheme.NegativeHover, () => Block(row));
            row.Report = Word(dash, right, "Report", QuickLocale.Report, ActionColour.Of(ActionColour.Report), () => Report(row));
            _rows.Add(row);
        }
        return _rows[index];
    }

    private static QuickButton Word(Dashboard dash, Slot row, string name, in LocaleText label, in color hue, System.Action press)
        => QuickButton.InRow(dash, row, name, null, label, QuickButton.Look.Soft, press, width: WordWidth, hue: hue);

    // the user can leave between the last refresh and the press
    private static User? Live(PersonRow row) => row.User is { IsDestroyed: false, IsLocal: false } user ? user : null;

    private void Mute(PersonRow row)
    {
        if (Live(row) is not { } user)
            return;
        user.SetAudioLocallyBlocked(!user.IsAudioLocallyBlocked);
        Poll();
    }

    private void Block(PersonRow row)
    {
        if (Live(row) is not { } user || user.AccountId?.Value is not { Length: > 0 } account)
            return;
        if (user.IsBlockedByMe)
            _ = Engine.Current?.Social?.UnblockAsync(account);
        else
            ModalHost.Confirm(Slot, PeopleLocale.BlockTitle(user.UserName?.Value ?? account), PeopleLocale.BlockMessage, PeopleLocale.Block,
                () => _ = Engine.Current?.Social?.BlockAsync(account));
        Poll();
    }

    private void Report(PersonRow row)
    {
        if (Live(row)?.AccountId?.Value is { Length: > 0 } account)
            QuickActions.Report(Dash, account);
    }

    protected override void Poll()
    {
        if (_hint == null)
            return;
        Lay();
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        _users.Clear();
        if (world != null && !world.IsDestroyed && !world.IsUserspace)
            world.GetAllUsers(_users);
        _users.RemoveAll(u => u == null || u.IsDestroyed || u.IsLocal);
        _users.Sort((a, b) => string.Compare(a.UserName?.Value, b.UserName?.Value, System.StringComparison.CurrentCultureIgnoreCase));
        int shown = _users.Count;
        PeopleShown = shown;
        var social = Engine.Current?.Social;
        bool signedIn = social?.SelfId != null;
        for (int i = 0; i < shown; i++)
        {
            var user = _users[i];
            var row = RowAt(i);
            row.User = user;
            bool muted = user.IsAudioLocallyBlocked;
            bool blocked = user.IsBlockedByMe;
            string? account = user.AccountId?.Value;
            bool guest = string.IsNullOrEmpty(account);
            var friend = guest ? null : social?.FindFriend(account!);
            string name = user.UserName?.Value ?? WidgetLocale.Someone.Resolve();
            row.Face.Bind(account, name, friend?.AvatarHash, friend?.AnimatedPictures == true, null);
            ListingStyle.SetText(row.Name, name);
            ListingStyle.SetTextColor(row.Name, guest ? Lumora.Core.Components.Avatar.NameplateTheme.GuestInk : DashTheme.Text);
            string detail = (blocked ? SessionLocale.BlockedByYou : muted ? SessionLocale.MutedForMe : friend != null ? QuickLocale.AFriend
                : guest ? QuickLocale.Guest : LocaleText.Empty).Resolve();
            ListingStyle.SetText(row.Detail, detail);
            ListingStyle.SetTextColor(row.Detail, blocked ? DashTheme.Negative : muted ? DashTheme.Warning : DashTheme.TextMuted);
            ListingStyle.SetActive(row.Detail.Slot, detail.Length > 0);
            row.Mute.SetText((muted ? QuickLocale.Unmute : QuickLocale.MuteForMe).Resolve());
            row.Block.SetText((blocked ? QuickLocale.Unblock : QuickLocale.Block).Resolve());
            row.Block.SetHue(blocked ? ActionColour.Of(ActionColour.Unblock) : DashTheme.NegativeHover);
            // a guest has no account and can only be muted. the other two grey out instead of
            // hiding so Mute never moves - xlinka
            row.Block.SetAvailable(!guest && signedIn);
            row.Report.SetAvailable(!guest && signedIn);
            ListingStyle.SetActive(row.Slot, true);
        }
        for (int i = shown; i < _rows.Count; i++)
        {
            if (_rows[i].User == null)
                continue;
            _rows[i].User = null;
            _rows[i].Face.Clear();
            ListingStyle.SetActive(_rows[i].Slot, false);
        }
        ListingStyle.SetActive(_empty!.Slot, shown == 0);
        _blocked?.SetAvailable(signedIn);
        _height = shown == 0 ? 0f : _listTop + shown * (RowHeight + RowGap) + 4f;
        _users.Clear();
    }
}
