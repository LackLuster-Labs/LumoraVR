// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickMenu
{
    public const float BigWidth = 1140f;
    public const float BigHeight = 660f;

    private static readonly Bands BigBands = new(58f, 56f, 0f, 0f, 0f);
    private static readonly Bands BigTight = new(48f, 46f, 0f, 0f, 0f);
    // on a tall window the big menu grows to this share of the canvas height
    private const float TallShare = 0.62f;

    public enum BigTab
    {
        Home,
        Worlds,
        Social,
        Avatars,
        Inventory,
        Market,
        Groups,
        Settings,
    }

    public enum SocialSection
    {
        Where,
        Friends,
        Messages,
        Requests,
        Here,
        Blocked,
    }

    private const int BigCount = 8;

    private Slot? _big;
    private RectTransform? _bigRect;
    private RectTransform? _bigHeadRect;
    private Slot? _bigBody;
    private RectTransform? _bigBodyRect;
    private TabBar? _bigTabs;
    private Bands _bigBands = BigBands;
    private readonly QuickPage?[] _bigPages = new QuickPage?[BigCount];
    // the big menu was up since the dash opened, reopening it goes back to its last tab
    private bool _bigSeen;

    public bool BigOpen { get; private set; }
    public BigTab BigCurrent { get; private set; }
    public Slot? BigSlot => _big;
    public Slot? BigBodySlot => _bigBody;
    public IReadOnlyList<Slot> BigTabSlots => _bigTabs?.Slots ?? Array.Empty<Slot>();
    public QuickPage? BigPageOf(BigTab tab) => _bigPages[(int)tab];
    internal float2 BigSize { get; private set; } = new(BigWidth, BigHeight);

    public event Action<BigTab>? BigChanged;

    public void OpenBig(BigTab tab)
    {
        if (!_built)
            return;
        CloseOver();
        bool again = BigOpen && _guest == null && tab == BigCurrent && _bigPages[(int)tab] is { Built: true } same && same.Slot.ActiveSelf.Value;
        if (again)
        {
            _bigPages[(int)tab]!.Reselected();
            return;
        }
        DropGuest();
        EnterBig(tab);
        for (int i = 0; i < _bigPages.Length; i++)
        {
            if (i != (int)tab)
                _bigPages[i]?.Hide();
        }
        _bigPages[(int)tab]?.Show();
        BigChanged?.Invoke(tab);
    }

    private void EnterBig(BigTab tab)
    {
        if (!BigOpen)
            PageOf(_page)?.Hide();
        BigCurrent = tab;
        _bigSeen = true;
        SwapTo(big: true);
        _bigTabs?.Select((int)tab);
    }

    public void OpenSmall()
    {
        if (!_built)
            return;
        ShowPage(BigOpen && Fitting(_page) != BigCurrent ? SmallFor(BigCurrent) : _page);
    }

    private void OpenBigHere()
    {
        if (_page == Page.Here)
        {
            OpenSocial(SocialSection.Here);
            return;
        }
        OpenBig(_page is Page.Home or Page.Camera && _bigSeen ? BigCurrent : Fitting(_page));
    }

    private static BigTab Fitting(Page page) => page switch
    {
        Page.Friends or Page.Alerts or Page.Here or Page.Safety => BigTab.Social,
        Page.Settings or Page.Nameplates => BigTab.Settings,
        _ => BigTab.Home,
    };

    private static Page SmallFor(BigTab tab) => tab switch
    {
        BigTab.Social => Page.Friends,
        BigTab.Settings => Page.Settings,
        _ => Page.Home,
    };

    public void OpenSocial(SocialSection section)
    {
        ShowSocial();
        (BigPageOf(BigTab.Social) as BigSocialPage)?.ShowSection(section);
    }

    public void OpenPerson(string accountId)
    {
        ShowSocial();
        (BigPageOf(BigTab.Social) as BigSocialPage)?.ShowPerson(accountId);
    }

    public void OpenChat(string accountId)
    {
        ShowSocial();
        (BigPageOf(BigTab.Social) as BigSocialPage)?.ShowChat(accountId);
    }

    // every caller says where to go right after, so when Social is already up dont send it back to its start
    private void ShowSocial()
    {
        if (!BigOpen || _guest != null || BigCurrent != BigTab.Social)
            OpenBig(BigTab.Social);
        else
            CloseOver();
    }

    internal void OpenWorld(QuickWorldEntry entry)
    {
        ShowWorlds();
        (BigPageOf(BigTab.Worlds) as BigWorldsPage)?.OpenWorld(entry);
    }

    public void StartWorld()
    {
        ShowWorlds();
        (BigPageOf(BigTab.Worlds) as BigWorldsPage)?.OpenStart();
    }

    private void ShowWorlds()
    {
        if (!BigOpen || _guest != null || BigCurrent != BigTab.Worlds)
            OpenBig(BigTab.Worlds);
        else
            CloseOver();
    }

    private void SwapTo(bool big)
    {
        if (_small == null || _big == null)
            return;
        bool swapped = BigOpen != big;
        if (swapped && !big)
        {
            HideBigPages();
            DropGuest();
        }
        BigOpen = big;
        ListingStyle.SetActive(_small, !big);
        ListingStyle.SetActive(_big, big);
        if (!swapped)
            return;
        _dash?.RefitFace();
        Layout();
        Refresh();
    }

    private void HideBigPages()
    {
        foreach (var page in _bigPages)
            page?.Hide();
    }

    private void BuildBig(Dashboard dash)
    {
        _big = BuildPanel("Big");
        _bigRect = SettingsUI.Rect(_big);
        _bigTabs = new TabBar(dash, _big, BigCount, stacked: false, index => OpenBig((BigTab)index));
        _bigTabs.Add("home", HomeHue, QuickLocale.TabHome);
        _bigTabs.Add("worlds", ActionColour.Of(ActionColour.Worlds), QuickLocale.Worlds);
        _bigTabs.Add("friends", ActionColour.Of(ActionColour.Friends), QuickLocale.TabSocial);
        _bigTabs.Add("avatar", ActionColour.Of(ActionColour.Avatar), QuickLocale.Avatars);
        _bigTabs.Add("inventory", ActionColour.Of(ActionColour.Inventory), QuickLocale.Inventory);
        _bigTabs.Add("market", ActionColour.Of(ActionColour.Market), MarketLocale.Title);
        _bigTabs.Add("groups", ActionColour.Of(ActionColour.Groups), QuickLocale.Groups);
        _bigTabs.Add("settings", ActionColour.Of(ActionColour.Settings), QuickLocale.TabSettings);

        var head = SettingsUI.Child(_big, "Header", TopLeft, TopRight, float2.Zero, float2.Zero);
        _bigHeadRect = SettingsUI.Rect(head);
        Rule(head, top: false);
        BuildBigHead(dash, head);

        _bigBody = SettingsUI.Child(_big, "Body", float2.Zero, float2.One, float2.Zero, float2.Zero);
        _bigBodyRect = SettingsUI.Rect(_bigBody);
        _bigBody.AttachComponent<Mask>();
        AddBigPage<BigHomePage>(BigTab.Home);
        AddBigPage<BigWorldsPage>(BigTab.Worlds);
        AddBigPage<BigSocialPage>(BigTab.Social);
        AddBigPage<BigAvatarsPage>(BigTab.Avatars);
        AddBigPage<BigScreenPage>(BigTab.Inventory).Holds = typeof(InventoryScreen);
        AddBigPage<BigScreenPage>(BigTab.Market).Holds = typeof(MarketScreen);
        AddBigPage<BigScreenPage>(BigTab.Groups).Holds = typeof(GroupsScreen);
        AddBigPage<BigScreenPage>(BigTab.Settings).Holds = typeof(SettingsScreen);
        _big.ActiveSelf.Value = false;
    }

    private T AddBigPage<T>(BigTab tab) where T : QuickPage, new()
    {
        var slot = SettingsUI.Fill(_bigBody!, tab.ToString());
        var component = slot.AttachComponent<T>();
        component.Bind(this);
        slot.ActiveSelf.Value = false;
        _bigPages[(int)tab] = component;
        return component;
    }

    private void LayBig(in float2 canvas, in float2 room)
    {
        if (_bigRect == null)
            return;
        var size = new float2(MathF.Min(BigWidth, room.x), MathF.Min(MathF.Max(BigHeight, MathF.Round(canvas.y * TallShare)), room.y));
        BigSize = size;
        SettingsUI.SetOffsets(_bigRect, size * -0.5f, size * 0.5f);
        _bigBands = size.y < TightUnder ? BigTight : BigBands;
        SettingsUI.SetOffsets(_bigHeadRect!, new float2(0f, -_bigBands.Head), float2.Zero);
        _bigTabs!.Place(0f, _bigBands.Tabs, size.x < 900f ? 8f : 16f, 5f, 1f);
        _bigTabs.Fit(size.x - (size.x < 900f ? 16f : 32f));
        if (_placeSlot != null)
            ListingStyle.SetActive(_placeSlot, size.x >= 620f);
        SettingsUI.SetOffsets(_bigBodyRect!, new float2(1f, _bigBands.Tabs), new float2(-1f, -_bigBands.Head));
    }
}
