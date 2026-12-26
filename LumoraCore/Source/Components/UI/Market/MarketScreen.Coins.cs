// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the balance and what moved it. nothing here sells coins, the shop for them comes when they go on sale
public sealed partial class MarketScreen
{
    private const float BalanceTall = 118f;
    private const float CoinTile = 64f;
    private const float RowTall = 54f;
    private const float WideBalanceOver = 600f;

    private sealed class HistoryRow
    {
        public Slot Slot = null!;
        public Text When = null!;
        public Text Kind = null!;
        public Text Note = null!;
        public Text Amount = null!;
        public Text After = null!;
    }

    private Slot? _coinsView;
    private BigTitleRow? _coinsHead;
    private BigPane? _coinsPane;
    private Slot? _balanceCard;
    private Slot? _coinTile;
    private Text? _balanceLabel;
    private Text? _balance;
    private Text? _balanceName;
    private Slot? _balanceRule;
    private Text? _notYet;
    private Text? _notYetLine;
    private Text? _historyHead;
    private Slot? _historyCard;
    private Text? _historyEmpty;
    private readonly List<HistoryRow> _rows = new();

    private void BuildCoins(Dashboard dash, Slot content)
    {
        _coinsView = SettingsUI.Fill(content, "Coins");
        var head = SettingsUI.Child(_coinsView, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + 40f)), new float2(-Side, -PadTop));
        _coinsHead = new BigTitleRow(dash, head, () => Back());
        _coinsPane = new BigPane(SettingsUI.Fill(_coinsView, "Body", Side, 0f, Side, PadTop + 40f + Gap), DashWindow.GripSize);
        var body = _coinsPane.Content;

        _balanceCard = Part(body, "Balance");
        _balanceCard.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_balanceCard, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var tile = _coinTile = Part(_balanceCard, "Tile");
        SettingsUI.Panel(tile, BigPaint.Soft(MarketLook.Coin), BigPaint.Mix(DashTheme.Panel, MarketLook.Coin, 0.35f), DashTheme.RadiusCard);
        var coin = SettingsUI.Child(tile, "Glyph", float2.Zero, float2.One, new float2(16f, 16f), new float2(-16f, -16f)).AttachComponent<Image>();
        coin.Texture.Target = dash.IconProvider("coin");
        coin.PreserveAspect.Value = true;
        coin.HitTarget.Value = false;
        coin.Tint.Value = MarketLook.Coin;
        _balanceLabel = Words(_balanceCard, "Label", SemiboldFont, 13f, DashTheme.TextDim);
        LocaleTextRegistry.Bind(_balanceLabel, MarketLocale.Balance);
        _balance = Words(_balanceCard, "Amount", BoldFont, 36f, DashTheme.Text);
        _balance.Ellipsis.Value = false;
        _balanceName = Words(_balanceCard, "Name", SemiboldFont, 16f, DashTheme.TextDim);
        LocaleTextRegistry.Bind(_balanceName, MarketLocale.CoinName);
        _balanceRule = Part(_balanceCard, "Rule");
        _balanceRule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        _notYet = Words(_balanceCard, "NotYet", SemiboldFont, 15f, DashTheme.Text);
        LocaleTextRegistry.Bind(_notYet, MarketLocale.NotYet(MarketLocale.CoinName));
        _notYetLine = Words(_balanceCard, "NotYetLine", BodyFont, 13f, DashTheme.TextDim);
        _notYetLine.WordWrap.Value = true;
        _notYetLine.Ellipsis.Value = false;
        _notYetLine.VerticalAlignment.Value = TextVerticalAlignment.Top;
        LocaleTextRegistry.Bind(_notYetLine, MarketLocale.NotYetLine);

        _historyHead = Words(body, "HistoryHead", BoldFont, 16f, DashTheme.Text);
        LocaleTextRegistry.Bind(_historyHead, MarketLocale.History);
        _historyCard = Part(body, "History");
        _historyCard.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_historyCard, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _historyEmpty = SettingsUI.Label(_historyCard, "Empty", BodyFont, 13.5f, DashTheme.TextDim, TextHorizontalAlignment.Center,
            float2.Zero, float2.One, new float2(16f, 0f), new float2(-16f, 0f));
        _historyEmpty.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_historyEmpty, MarketLocale.HistoryEmpty);
        _coinsView.ActiveSelf.Value = false;
    }

    private HistoryRow Row(int index)
    {
        while (_rows.Count <= index)
        {
            var slot = Part(_historyCard!, "Row" + _rows.Count);
            var row = new HistoryRow { Slot = slot };
            if (_rows.Count > 0)
            {
                var rule = SettingsUI.Child(slot, "Rule", new float2(0f, 1f), new float2(1f, 1f), new float2(14f, -1f), new float2(-14f, 0f)).AttachComponent<Image>();
                rule.Tint.Value = BigPaint.Rule;
                rule.HitTarget.Value = false;
            }
            row.When = SettingsUI.Label(slot, "When", BodyFont, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
                new float2(0f, 0f), new float2(0f, 1f), new float2(16f, 0f), new float2(104f, 0f));
            row.Kind = SettingsUI.Label(slot, "Kind", SemiboldFont, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(112f, 27f), new float2(-150f, -8f)).Shrinks();
            row.Note = SettingsUI.Label(slot, "Note", BodyFont, 12.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(112f, 8f), new float2(-150f, -28f));
            row.Amount = SettingsUI.Label(slot, "Amount", BoldFont, 15f, DashTheme.Text, TextHorizontalAlignment.Right,
                float2.Zero, float2.One, new float2(-140f, 26f), new float2(-16f, -7f));
            row.After = SettingsUI.Label(slot, "After", BodyFont, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Right,
                float2.Zero, float2.One, new float2(-140f, 8f), new float2(-16f, -28f));
            foreach (var text in new[] { row.When, row.Kind, row.Note, row.Amount, row.After })
                text.HitTarget.Value = false;
            _rows.Add(row);
        }
        return _rows[index];
    }

    private static LocaleText KindWord(string kind) => kind switch
    {
        "spend" => MarketLocale.KindSpend,
        "refund" => MarketLocale.KindRefund,
        "purchase" => MarketLocale.KindPurchase,
        "payout" => MarketLocale.KindPayout,
        _ => MarketLocale.KindGrant,
    };

    private void PollCoins(bool changed)
    {
        string amount = MarketLook.Amount(Wallet.Balance);
        if (_balance!.Content.Value != amount)
        {
            ListingStyle.SetText(_balance, amount);
            _laidFor = default;
        }
        if (changed)
            _laidFor = default;
        var history = Feed.History(out _);
        int count = history?.Rows.Count ?? 0;
        for (int i = 0; i < System.Math.Max(count, _rows.Count); i++)
        {
            if (i >= count)
            {
                ListingStyle.SetActive(_rows[i].Slot, false);
                continue;
            }
            var data = history!.Rows[i];
            var row = Row(i);
            ListingStyle.SetActive(row.Slot, true);
            ListingStyle.SetText(row.When, data.At.ToLocalTime().ToString("d MMM yyyy", PlayerCulture.Current));
            LocaleTextRegistry.Bind(row.Kind, KindWord(data.Kind));
            ListingStyle.SetText(row.Note, data.Note ?? string.Empty);
            ListingStyle.SetText(row.Amount, (data.Amount > 0 ? "+" : data.Amount < 0 ? "-" : string.Empty) + MarketLook.Amount(System.Math.Abs(data.Amount)));
            ListingStyle.SetTextColor(row.Amount, data.Amount > 0 ? DashTheme.Positive : data.Amount < 0 ? DashTheme.Negative : DashTheme.Text);
            LocaleTextRegistry.Bind(row.After, MarketLocale.After(MarketLook.Amount(data.BalanceAfter)));
        }
        ListingStyle.SetActive(_historyEmpty!.Slot, count == 0);
    }

    private void LayCoins(float width, float height)
    {
        if (_coinsHead == null)
            return;
        _coinsHead.Set(MarketLocale.CoinName.Resolve(), MarketLocale.CoinsLine.Resolve(), back: false, search: false);
        _coinsHead.Layout(width);
        float top = PadTop + _coinsHead.Height + Gap;
        SettingsUI.SetOffsets(SettingsUI.Rect(_coinsHead.Slot), new float2(Side, -(PadTop + _coinsHead.Height)), new float2(-Side, -PadTop));
        SettingsUI.SetOffsets(SettingsUI.Rect(_coinsPane!.Slot), new float2(Side, 0f), new float2(-Side, -top));
        float paneHeight = MathF.Max(40f, height - top);

        bool wide = width >= WideBalanceOver;
        float left = 22f + CoinTile + 18f;
        float amountWidth = MathF.Ceiling(BigAction.Letters(_balance!.Content.Value) * 36f / DashTheme.FontSmall * 0.92f) + 4f;
        float balanceRight = wide ? MathF.Max(left + amountWidth + 90f, width * 0.42f) : width;
        float noteLeft = wide ? balanceRight + 22f : 22f;
        float noteWidth = (wide ? width - noteLeft : width - 44f) - 22f;
        int noteLines = BigAction.LinesFor(_notYetLine!.Content.Value, 13f, noteWidth);
        float noteTall = 22f + 6f + noteLines * 18f;
        float tall = wide ? MathF.Max(BalanceTall, noteTall + 40f) : BalanceTall + noteTall + 22f;
        SettingsUI.Place(_balanceCard!, 0f, 0f, width, tall);
        float middle = wide ? tall * 0.5f : BalanceTall * 0.5f;
        SettingsUI.Place(_coinTile!, 22f, middle - CoinTile * 0.5f, CoinTile, CoinTile);
        SettingsUI.Place(_balanceLabel!.Slot, left, middle - 30f, balanceRight - left, 18f);
        SettingsUI.Place(_balance.Slot, left, middle - 12f, amountWidth, 42f);
        SettingsUI.Place(_balanceName!.Slot, left + amountWidth + 8f, middle + 2f, MathF.Max(40f, balanceRight - left - amountWidth - 8f), 24f);
        ListingStyle.SetActive(_balanceRule!, true);
        if (wide)
        {
            SettingsUI.Place(_balanceRule!, balanceRight, 18f, 1f, tall - 36f);
            float noteTop = (tall - noteTall) * 0.5f;
            SettingsUI.Place(_notYet!.Slot, noteLeft, noteTop, noteWidth, 22f);
            SettingsUI.Place(_notYetLine.Slot, noteLeft, noteTop + 28f, noteWidth, noteLines * 18f + 2f);
        }
        else
        {
            SettingsUI.Place(_balanceRule!, 22f, BalanceTall, width - 44f, 1f);
            SettingsUI.Place(_notYet!.Slot, noteLeft, BalanceTall + 14f, noteWidth, 22f);
            SettingsUI.Place(_notYetLine.Slot, noteLeft, BalanceTall + 42f, noteWidth, noteLines * 18f + 2f);
        }
        float y = tall + 26f;
        SettingsUI.Place(_historyHead!.Slot, 0f, y, width, 22f);
        y += 32f;
        int shown = 0;
        foreach (var row in _rows)
        {
            if (!row.Slot.ActiveSelf.Value)
                continue;
            SettingsUI.Place(row.Slot, 0f, shown * RowTall, width, RowTall);
            shown++;
        }
        float listTall = shown == 0 ? 70f : shown * RowTall;
        SettingsUI.Place(_historyCard!, 0f, y, width, listTall);
        y += listTall + 12f;
        _coinsPane.SetHeight(y, paneHeight);
    }
}
