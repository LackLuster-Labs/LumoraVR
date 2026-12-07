// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Chat;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class UserContextActions : ContextMenuOffer
{
    // how far off the beam a head may sit, at least, and per metre out
    private const float NearMiss = 0.25f;
    private const float MissPerMetre = 0.05f;
    private const float Reach = 20f;
    private const int MaxNameChars = 20;

    private static readonly float[] ProfileFill = { 0.14f, 0.20f, 0.34f, 0.92f };
    private static readonly float[] ReportFill = { 0.34f, 0.13f, 0.16f, 0.92f };
    private static readonly float[] JumpFill = { 0.11f, 0.25f, 0.27f, 0.92f };
    private static readonly float[] JumpHeldFill = { 0.15f, 0.17f, 0.19f, 0.92f };

    private readonly List<User> _users = new();

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        var world = World;
        var local = world?.LocalUser;
        if (world == null || local == null || Slot?.ActiveUserRoot?.ActiveUser != local)
            return;

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Colour = ActionColour.Send,
            Label = ChatLocale.Title.Resolve(),
            Detail = ChatLocale.OpenHint.Resolve(),
            IconPath = "chat",
            OnPressed = _ => WorldChatPanel.Open(),
        });
        var person = HitPerson(context?.Target, local) ?? PersonOnBeam(context, world, local);
        if (person == null)
            return;
        string? account = person.AccountId?.Value;

        string name = person.UserName?.Value ?? string.Empty;
        if (name.Length > MaxNameChars)
            name = name[..(MaxNameChars - 3)] + "...";
        if (!string.IsNullOrEmpty(account))
        {
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Content,
                Colour = ActionColour.Profile,
                Label = UsersLocale.Profile.Resolve(),
                Detail = name,
                IconPath = "avatar",
                FillColor = ProfileFill,
                OnPressed = _ => Profiles.Open(account),
            });
        }
        // a guest with no account still has a body to go to
        if (PersonJump.Offered(person))
            page.AddItem(JumpItem(person, name));
        if (string.IsNullOrEmpty(account))
            return;
        var report = ReportItem(account!, name, Engine.Current?.Social?.SelfId);
        if (report != null)
            page.AddItem(report);
    }

    // searched when the ring opens so a spot with nowhere to land greys out before the press, and again on the press
    // since they'll have moved
    internal static ContextMenuItem JumpItem(User person, string name)
    {
        var bar = PersonJump.Look(person);
        bool can = bar == JumpBar.None;
        return new ContextMenuItem
        {
            Group = ContextMenuGroup.Content,
            Colour = ActionColour.Jump,
            Label = JumpLocale.Jump.Resolve(),
            Detail = can ? name : JumpLocale.Why(bar).Resolve(),
            IconPath = "compass",
            FillColor = can ? JumpFill : JumpHeldFill,
            IsEnabled = can,
            OnPressed = can ? _ => PersonJump.Go(person) : null,
        };
    }

    internal static ContextMenuItem? ReportItem(string account, string name, string? self)
    {
        bool guest = string.IsNullOrEmpty(self);
        if (!guest && !Reports.CanReport(account, self))
            return null;
        return new ContextMenuItem
        {
            Group = ContextMenuGroup.Content,
            Colour = ActionColour.Report,
            Label = ReportLocale.Report.Resolve(),
            Detail = guest ? ReportLocale.SignInToReport.Resolve() : name,
            IconPath = "alert",
            FillColor = ReportFill,
            OnPressed = _ => Profiles.Open(account, PersonView.Report),
        };
    }

    private static User? HitPerson(Slot? hit, User local)
    {
        var user = hit?.ActiveUserRoot?.ActiveUser;
        return user == null || ReferenceEquals(user, local) ? null : user;
    }

    private User? PersonOnBeam(ContextMenuContext? context, World world, User local)
    {
        var laser = context?.Pointer?.GetComponent<InteractionBeam>();
        if (laser == null)
            return null;
        var origin = laser.RayOrigin;
        var direction = laser.RayDirection;
        if (direction.LengthSquared < 0.5f)
            return null;
        float blocked = laser.CurrentHitSlot != null ? laser.CurrentHitDistance : float.PositiveInfinity;

        User? best = null;
        float bestMiss = float.PositiveInfinity;
        world.GetAllUsers(_users);
        foreach (var user in _users)
        {
            if (user == null || ReferenceEquals(user, local) || user.IsDisposed)
                continue;
            if (Chat.ChatBubble.Of(user) is { } bubble && bubble.Crosses(origin, direction, out float said)
                && said <= Reach && said <= blocked + 0.5f && bestMiss > 0f)
            {
                best = user;
                bestMiss = 0f;
                continue;
            }
            var head = user.Root?.HeadSlot;
            if (head == null || head.IsDestroyed)
                continue;
            var toHead = head.GlobalPosition - origin;
            float along = float3.Dot(toHead, direction);
            if (along <= 0.1f || along > Reach || along > blocked + 0.5f)
                continue;
            float miss = (toHead - direction * along).Length / (NearMiss + MissPerMetre * along);
            if (miss < 1f && miss < bestMiss)
            {
                best = user;
                bestMiss = miss;
            }
        }
        _users.Clear();
        return best;
    }
}
