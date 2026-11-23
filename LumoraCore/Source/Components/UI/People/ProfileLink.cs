// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

// world panels draw on every machine and take any beam, only the local user presses and it opens this machines dash -xlinka
internal sealed class ProfileLink
{
    public static readonly LocaleText ViewProfile = "Profile.View".AsLocale("View profile");

    private readonly Text _name;
    private readonly List<Button> _buttons = new(2);
    private string _account = string.Empty;
    private color _ink = DashTheme.Text;
    private bool _enabled = true;

    private ProfileLink(Text name) => _name = name;

    public string Account => _account;
    public IReadOnlyList<Button> Buttons => _buttons;
    public bool IsLive => _enabled && _account.Length > 0;

    public static ProfileLink On(Text name)
    {
        var link = new ProfileLink(name);
        link.Add(name.Slot);
        return link;
    }

    // Button adopts an Image already on its slot as its tint, ffs, so a slot with one gets a child for the press
    public Button Add(Slot slot)
    {
        var host = slot.GetComponent<Image>() == null ? slot : SettingsUI.Fill(slot, "Profile");
        var button = host.AttachComponent<Button>();
        button.HoverEntered += _ => Paint();
        button.HoverExited += _ => Paint();
        button.Pressed += _ => Paint();
        button.Released += _ => Paint();
        button.Clicked += OnClicked;
        _buttons.Add(button);
        Apply();
        return button;
    }

    public void Bind(User? user, bool enabled = true)
    {
        bool guest = user == null || user.IsDestroyed || user.IsGuest;
        Bind(guest ? null : user!.AccountId.Value, guest ? NameplateTheme.GuestInk : DashTheme.Text, enabled);
    }

    public void Bind(string? account, in color ink, bool enabled = true)
    {
        _account = account ?? string.Empty;
        _ink = ink;
        _enabled = enabled;
        Apply();
    }

    private void Apply()
    {
        bool live = IsLive;
        string tip = live ? ViewProfile.Resolve() : string.Empty;
        foreach (var button in _buttons)
        {
            if (button.IsDestroyed)
                continue;
            ListingStyle.SetInteractable(button, live);
            if (button.Tip.Value != tip)
                button.Tip.Value = tip;
        }
        Paint();
    }

    private void Paint()
    {
        if (_name.IsDestroyed)
            return;
        bool hot = false;
        bool down = false;
        foreach (var button in _buttons)
        {
            if (button.IsDestroyed || !button.CanInteract)
                continue;
            hot |= button.IsHovering.Value;
            down |= button.IsPressed.Value;
        }
        ListingStyle.SetTextColor(_name, down ? DashTheme.AccentPressed : hot ? DashTheme.Accent : _ink);
    }

    private void OnClicked(Button button, UIInteractionContext context)
    {
        var local = button.World?.LocalUser;
        if (context.Actor != null && local != null && !ReferenceEquals(context.Actor, local))
            return;
        if (IsLive)
            Profiles.Open(_account);
    }
}
