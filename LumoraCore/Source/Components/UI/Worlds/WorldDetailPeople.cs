// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldDetailPeople
{
    public readonly Slot Root;
    private readonly BrowserParts _parts;
    private readonly Text _heading;
    private readonly Slot _rows;
    private string _signature = string.Empty;

    public WorldDetailPeople(BrowserParts parts, Slot parent)
    {
        _parts = parts;
        Root = parent.AddSlot("People");
        Root.AttachComponent<RectTransform>();
        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;
        var title = Root.AddSlot("Heading");
        title.AttachComponent<RectTransform>();
        BrowserParts.Height(title, 26f);
        _heading = parts.Label(title, string.Empty, DashTheme.FontHeading, DashTheme.Text, BrowserParts.Weight.Semibold);
        _rows = Root.AddSlot("Users");
        _rows.AttachComponent<RectTransform>();
        var wrap = _rows.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = wrap.LineSpacing.Value = DashTheme.Gap;
        Root.ActiveSelf.Value = false;
    }

    public void Apply(World? world)
    {
        bool show = world != null && !world.IsDestroyed;
        BrowserParts.SetActive(Root, show);
        if (!show) return;
        var users = world!.GetAllUsers();
        var signature = new StringBuilder();
        int count = 0;
        foreach (var user in users)
        {
            if (user == null || user.IsDestroyed) continue;
            count++;
            signature.Append(user.ReferenceID).Append('|').Append(SessionPermissionsPanel.DisplayName(user))
                .Append('|').Append(user.AccountId.Value).Append('|').Append(Status(world, user)).Append('\n');
        }
        BrowserParts.SetText(_heading, Heading(count).Resolve());
        string key = signature.ToString();
        if (key == _signature && _rows.Children.Count > 0) return;
        _signature = key;
        _rows.DestroyChildren();
        foreach (var user in users)
        {
            if (user == null || user.IsDestroyed) continue;
            var row = _rows.AddSlot("User");
            row.AttachComponent<RectTransform>();
            BrowserParts.Size(row, 220f, 58f);
            BrowserParts.Panel(row, DashTheme.Surface, DashTheme.RadiusControl);
            var name = row.AddSlot("Name");
            BrowserParts.PinTop(name.AttachComponent<RectTransform>(), 8f, 23f, 12f);
            ProfileLink.On(_parts.Label(name, SessionPermissionsPanel.DisplayName(user), DashTheme.FontBody, DashTheme.Text,
                BrowserParts.Weight.Semibold)).Bind(user);
            var status = row.AddSlot("Status");
            BrowserParts.PinBottom(status.AttachComponent<RectTransform>(), 7f, 18f, 12f);
            _parts.Label(status, Status(world, user), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        }
        if (count == 0)
        {
            var empty = _rows.AddSlot("Empty");
            empty.AttachComponent<RectTransform>();
            BrowserParts.Size(empty, 300f, 32f);
            _parts.Label(empty, Nobody.Resolve(), DashTheme.FontBody, DashTheme.TextDim, BrowserParts.Weight.Regular);
        }
    }

    private static LocaleText MoreNames(int count) => "Worlds.Detail.PeopleMore".AsLocale("and {0} more", count);

    private static LocaleText Heading(int count) => "Worlds.Detail.People".AsLocale("People here · {0}", count);

    private static readonly LocaleText Nobody = "Worlds.Detail.People.Empty".AsLocale("No users in this world.");

    private static LocaleText StatusLine(string role, string device, string capture, string away)
        => "Worlds.Detail.People.Status".AsLocale(
            "{0, select, youhost {You · Host} you {You} host {Host} other {Guest}} · {1, select, vr {VR} other {Desktop}}{2, select, live { · Live} recording { · Recording} other {}}{3, select, away { · Away} other {}}",
            role, device, capture, away);

    public void ApplyListed(IReadOnlyList<string> names, int total)
    {
        bool show = names.Count > 0;
        BrowserParts.SetActive(Root, show);
        if (!show)
        {
            _signature = string.Empty;
            return;
        }
        int count = System.Math.Max(total, names.Count);
        BrowserParts.SetText(_heading, Heading(count).Resolve());
        string key = "listed|" + count + "|" + string.Join("\n", names);
        if (key == _signature && _rows.Children.Count > 0)
            return;
        _signature = key;
        _rows.DestroyChildren();
        foreach (var name in names)
        {
            var row = _rows.AddSlot("Name");
            row.AttachComponent<RectTransform>();
            BrowserParts.Size(row, 168f, 34f);
            BrowserParts.Panel(row, DashTheme.Surface, DashTheme.RadiusControl);
            _parts.Label(row, name, DashTheme.FontSmall, DashTheme.Text, BrowserParts.Weight.Semibold, TextHorizontalAlignment.Left, 12f, 12f);
        }
        if (count > names.Count)
        {
            var more = _rows.AddSlot("More");
            more.AttachComponent<RectTransform>();
            BrowserParts.Size(more, 168f, 34f);
            _parts.Label(more, MoreNames(count - names.Count).Resolve(), DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular,
                TextHorizontalAlignment.Left, 12f, 12f);
        }
    }

    private static string Status(World world, User user)
    {
        var permissions = world.DataModelPermissions;
        bool host = permissions != null && ReferenceEquals(permissions.GetRole(user), permissions.HostRole);
        string role = ReferenceEquals(user, world.LocalUser) ? host ? "youhost" : "you" : host ? "host" : "guest";
        string device = user.VRActive.Value ? "vr" : "desktop";
        return StatusLine(role, device, Capture(user), user.PresentInWorld.Value ? "here" : "away").Resolve();
    }

    private static string Capture(User user) => user.Capture.Value switch
    {
        _ when user.IsLive.Value => "live",
        Lumora.Core.Photos.CaptureState.Streaming => "live",
        Lumora.Core.Photos.CaptureState.Recording => "recording",
        _ => "none",
    };
}
