// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Network;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components;

[ComponentCategory("Hidden")]
public sealed class WorldOrbContextActions : ContextMenuOffer
{
    public readonly SyncRef<WorldOrb> Orb;

    private static readonly float[] OpenFill = { 0.10f, 0.24f, 0.34f, 0.92f };
    private static readonly float[] PortalFill = { 0.20f, 0.12f, 0.32f, 0.92f };
    private static readonly float[] BlockedFill = { 0.22f, 0.16f, 0.16f, 0.92f };
    private static readonly float[] PublishFill = { 0.14f, 0.26f, 0.20f, 0.92f };
    private static readonly float[] CopyFill = { 0.12f, 0.25f, 0.23f, 0.92f };

    private static readonly LocaleText JoinLabel = "Worlds.Published.Join".AsLocale("Join");
    private static readonly LocaleText HostLabel = "Worlds.Orb.Menu.Host".AsLocale("Host");
    private static readonly LocaleText FocusLabel = "Worlds.Published.Focus".AsLocale("Focus");
    private static readonly LocaleText PublishLabel = "Worlds.Published.Publish".AsLocale("Publish");
    private static readonly LocaleText ManageLabel = "Worlds.Published.Manage".AsLocale("Manage");
    private static readonly LocaleText PortalLabel = "Worlds.Orb.Menu.Portal".AsLocale("Open a portal");

    public WorldOrbContextActions()
    {
        Orb = new SyncRef<WorldOrb>(this);
    }

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        var orb = Orb.Target;
        if (orb == null || orb.IsDestroyed || !orb.Enabled.Value)
            return;
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        if (orb.Kind.Value == WorldLinkKind.Session)
        {
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Held,
                Colour = RingColour.WorldJoin,
                IconPath = "friends",
                Label = JoinLabel.Resolve(),
                Hint = RingHints.WorldJoin.Resolve(),
                FillColor = OpenFill,
                OnPressed = _ => orb.Open(),
            });
            AddDropPortal(page, orb);
        }
        else
        {
            AddFirst(page, orb);
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Held,
                Colour = RingColour.WorldHostAs,
                IconPath = "settings",
                Label = HostAsPage.MenuLabel.Resolve(),
                Hint = RingHints.WorldHostAs.Resolve(),
                FillColor = OpenFill,
                OnPressed = _ => orb.OpenHostAs(),
            });
            AddPublish(page, orb);
            AddCopyUrl(page, orb);
        }
    }

    private static void AddCopyUrl(ContextMenuPage page, WorldOrb orb)
    {
        if (ServerWorldUrl.For(orb) is not { } url)
            return;
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Colour = RingColour.WorldCopyUrl,
            IconPath = "copy",
            Label = ServerWorldUrl.Label.Resolve(),
            Hint = RingHints.WorldCopyUrl.Resolve(),
            FillColor = CopyFill,
            OnPressed = _ =>
            {
                bool copied = ServerWorldUrl.Copy(url);
                ToolNotice.Say(orb.World, orb.DisplayName.Value, (copied ? ServerWorldUrl.Copied : ServerWorldUrl.Failed).Resolve(),
                    copied ? DashTheme.Positive : DashTheme.Warning);
            },
        });
    }

    // saved world always hosts. a published one joins wherever its users are, so the label shows that and tracks the
    // session list while the ring is open
    private static void AddFirst(ContextMenuPage page, WorldOrb orb)
    {
        if (orb.Kind.Value == WorldLinkKind.PublishedWorld)
            PublishedWorldDoor.WakeBrowser();
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Colour = RingColour.WorldOpen,
            IconPath = "worlds",
            Label = FirstLabel(orb),
            Hint = FirstHint(orb),
            FillColor = OpenFill,
            OnPressed = _ => orb.Open(),
            Refresh = item =>
            {
                string label = FirstLabel(orb);
                if (label == item.Label)
                    return false;
                item.Label = label;
                item.Hint = FirstHint(orb);
                return true;
            },
        });
    }

    private static string FirstHint(WorldOrb orb)
    {
        string label = FirstLabel(orb);
        return (label == JoinLabel.Resolve() ? RingHints.WorldJoin : label == FocusLabel.Resolve() ? RingHints.WorldFocus : RingHints.WorldHost).Resolve();
    }

    private static string FirstLabel(WorldOrb orb)
    {
        if (orb.Kind.Value != WorldLinkKind.PublishedWorld)
            return HostLabel.Resolve();
        string id = orb.PublishedWorldId.Value;
        if (PublishedWorldDoor.OpenHere(id) != null)
            return FocusLabel.Resolve();
        return (PublishedWorldDoor.WouldJoin(id) ? JoinLabel : HostLabel).Resolve();
    }

    private static void AddPublish(ContextMenuPage page, WorldOrb orb)
    {
        if (!orb.OffersPublish(out bool published))
            return;
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Colour = RingColour.WorldPublish,
            IconPath = "broadcast",
            Label = (published ? ManageLabel : PublishLabel).Resolve(),
            Hint = (published ? RingHints.WorldManage : RingHints.WorldPublish).Resolve(),
            FillColor = PublishFill,
            OnPressed = _ => orb.OpenPublishPage(),
            Refresh = item =>
            {
                if (!orb.OffersPublish(out bool now))
                    return false;
                string label = (now ? ManageLabel : PublishLabel).Resolve();
                if (label == item.Label)
                    return false;
                item.Label = label;
                item.Hint = (now ? RingHints.WorldManage : RingHints.WorldPublish).Resolve();
                return true;
            },
        });
    }

    // checked here too, the menu has already closed by the time an action runs so a refusal in the handler goes unseen
    private void AddDropPortal(ContextMenuPage page, WorldOrb orb)
    {
        var into = orb.World;
        bool allowed = WorldLink.CanSpawnIn(into, out var reason);
        if (allowed && orb.JoinUrl.Value == null)
        {
            allowed = false;
            reason = WorldLinkLocale.NoAddressYet.Resolve();
        }

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Held,
            Colour = RingColour.WorldPortal,
            IconPath = "new-world",
            Label = allowed ? PortalLabel.Resolve() : reason ?? PortalLabel.Resolve(),
            Hint = allowed ? RingHints.WorldPortal.Resolve() : null,
            IsEnabled = allowed,
            FillColor = allowed ? PortalFill : BlockedFill,
            OnPressed = allowed ? item => WorldPortal.Drop(into, orb, into.LocalUser, out _) : null,
        });
    }
}
