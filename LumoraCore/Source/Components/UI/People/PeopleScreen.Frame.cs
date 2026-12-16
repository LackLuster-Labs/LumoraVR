// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.UI;

public sealed partial class PeopleScreen : IPageFrame, IDashboardKeyInput
{
    private BigSocialPage? _page;
    // set while the simple menu has the pane
    private bool _lent;

    protected internal override bool ToEdges => true;

    internal BigSocialPage? Page
    {
        get
        {
            _ = ContentSlot;
            if (_page == null && ContentSlot is { } root)
            {
                _page = SettingsUI.Fill(root, "Page").AttachComponent<BigSocialPage>();
                _page.Bind(this);
                _page.Slot.ActiveSelf.Value = false;
            }
            if (_page is { Built: false })
                ShowPage();
            return _page;
        }
    }

    private void ShowPage()
    {
        if (_page == null)
        {
            _ = Page;
            return;
        }
        _page.Show();
    }

    internal void Lend()
    {
        _lent = true;
        _page?.Hide();
        if (_personPane != null && ContentSlot is { } root && !ReferenceEquals(_personPane.Parent, root))
            Canvas.Move(_personPane, root);
    }

    protected override void OnFrame(bool inMenu)
    {
        base.OnFrame(inMenu);
        _lent = false;
    }

    // fields take the keys first, Escape steps back inside the page before it closes the dash
    // in the simple menu the page belongs to the menu and Escape goes there instead

    public bool HasFieldFocus => false;

    public bool ConsumeChar(char c) => false;

    public bool ConsumeBackspace() => false;

    public bool ConsumeEnter() => false;

    public bool ConsumeEscape() => !InMenu && _page is { Built: true } && _page.Back();

    Dashboard? IPageFrame.Dash => _dashboard ?? ResolveDashboard();

    QuickWorldFeed IPageFrame.WorldFeed => QuickWorldFeed.Of(_dashboard!)!;

    bool IPageFrame.Rich => true;

    void IPageFrame.OpenWorld(QuickWorldEntry world)
    {
        if (_dashboard is { Simple: true, Quick: { } menu })
            menu.OpenWorld(world);
        else
            QuickActions.Open<WorldsScreen>(_dashboard, worlds => worlds.OpenWorld(world));
    }

    void IPageFrame.OpenPerson(string accountId) => _page?.ShowPerson(accountId);

    void IPageFrame.OpenChat(string accountId)
    {
        PeopleOpenOn.Remember(chat: true);
        _page?.ShowChat(accountId);
    }

    bool IPageFrame.Writes(string accountId) => IsTyping(accountId);

    PeopleScreen? IPageFrame.TakePeople(Slot area)
    {
        if (_personPane == null)
            return null;
        if (!ReferenceEquals(_personPane.Parent, area))
            Canvas.Move(_personPane, area);
        return this;
    }

    void IPageFrame.LetPeople(PeopleScreen people) => ShowPart(Part.Whole);
}
