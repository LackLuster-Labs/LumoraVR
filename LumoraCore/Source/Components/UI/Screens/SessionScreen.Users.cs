// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

public sealed partial class SessionScreen
{
    private readonly ListingItemSource _userItems = new();
    private readonly SettingsRowFit _usersFit = new();
    private readonly Dictionary<User, (JumpBar Bar, double Until)> _jumpRefusals = new();
    private readonly GroupFaces _faces = new();
    private ListingView? _usersView;
    private DashScrollbar? _usersBar;
    private string _userSignature = string.Empty;
    private User? _openPerson;

    internal ListingView? UsersView => _usersView;

    private void BuildUsersPage(Slot page)
    {
        var templates = new ListingTemplateMapper { DefaultHeight = SessionPersonTemplate.RowHeight };
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.MapKind(KindUser, new SessionPersonTemplate(_dashboard!, _fonts, this) { Fit = _usersFit });
        templates.MapKind(KindNote, new PermNoteTemplate(_fonts) { Fit = _usersFit });
        templates.Fallback(new SettingsLabelTemplate(_fonts) { Fit = _usersFit });
        templates.Map<ListingAction>(new SettingsActionTemplate(_fonts) { Fit = _usersFit });
        _usersView = AttachListing(page, templates, _userItems, out var bar);
        _usersBar = bar;
    }

    internal bool IsOpen(User? user) => user != null && ReferenceEquals(user, _openPerson);

    internal void ToggleOpen(User user)
    {
        _openPerson = IsOpen(user) ? null : user;
        _usersView?.Refresh();
        MarkDirty();
    }

    // asked for once, a guest has none
    internal (string? Hash, bool Moving) FaceOf(User user)
    {
        string? account = user.IsLocal ? Engine.Current?.Social?.SelfId : user.AccountId?.Value;
        if (string.IsNullOrEmpty(account))
            return default;
        var look = _faces.Of(account!, null, null);
        return (look.Hash, look.Animated);
    }

    private void RebuildUsers()
    {
        if (_usersView == null)
            return;
        _userItems.ClearAll();
        _jumpRefusals.Clear();
        _userSignature = BuildUserSignature();

        var world = _world;
        if (world == null || world.IsDestroyed)
            return;

        var users = world.GetAllUsers();
        foreach (var user in users)
        {
            if (user == null || user.IsDestroyed)
                continue;
            // keyed on identity not name, a late name must not look like a new row
            string key = "user." + (string.IsNullOrEmpty(user.UserID.Value)
                ? user.ReferenceID.ToString()
                : user.UserID.Value);
            _userItems.AddRoot(new ListingCustom(key, KindUser, LocaleText.Plain(SessionPermissionsPanel.DisplayName(user)))
            {
                Tag = user,
            });
        }
        var remembered = Networking.Session.RememberedEditConsent.Entries(world.LocalUser);
        if (remembered.Count > 0)
            _userItems.AddRoot(new ListingHeader("h.remembered", EditConsentLocale.RememberedHeading));
        foreach (var person in remembered)
        {
            _userItems.AddRoot(new ListingAction("remembered." + person.AccountId, LocaleText.Plain(person.Name))
            {
                ButtonLabel = EditConsentLocale.Forget,
                Invoke = () =>
                {
                    world.RunSynchronously(() => Networking.Session.RememberedEditConsent.Forget(world.LocalUser, person.AccountId));
                    MarkDirty();
                },
            });
        }
        if (users.Count <= 1)
            _userItems.AddRoot(new ListingCustom("alone", KindNote,
                world.IsAuthority ? SessionLocale.AloneHost : SessionLocale.AloneGuest));
    }

    private string BuildUserSignature()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return string.Empty;
        var users = world.GetAllUsers();
        var builder = new System.Text.StringBuilder(users.Count * 12);
        for (int i = 0; i < users.Count; i++)
        {
            var user = users[i];
            if (user == null || user.IsDestroyed)
                continue;
            builder.Append(user.ReferenceID).Append(':');
        }
        foreach (var person in Networking.Session.RememberedEditConsent.Entries(world.LocalUser))
            builder.Append(person.AccountId).Append(':').Append(person.Name).Append(';');
        return builder.ToString();
    }

    // every action re-checks state, the row only reflects the last bind

    internal bool IsHostUser(User user)
    {
        var permissions = _world?.DataModelPermissions;
        return permissions != null && ReferenceEquals(permissions.GetRole(user), permissions.HostRole);
    }

    // only decides which buttons show, the host checks it again on its own view
    internal bool CanAct(User user, ModerationAct act)
        => _world != null && !_world.IsDestroyed && !user.IsLocal
            && SessionModeration.May(_world, _world.LocalUser, user, act);

    internal bool CanModerate(User user)
        => CanAct(user, ModerationAct.Kick) || CanAct(user, ModerationAct.Ban) || CanAct(user, ModerationAct.Silence)
            || CanAct(user, ModerationAct.Respawn);

    internal string DescribeUser(User user, bool hostUser)
    {
        bool sees = hostUser || user.IsLocal || SessionModeration.SeesRoles(_world, _world?.LocalUser);
        string role = hostUser ? RoleLabels.Host.Resolve()
            : sees ? RoleLabels.Of(_world?.DataModelPermissions?.GetRole(user)) : string.Empty;
        if (user.IsBot)
            role = role.Length > 0 ? PeopleLocale.ChipBot.Resolve() + " · " + role : PeopleLocale.ChipBot.Resolve();
        string tail = user.IsLocal ? SessionLocale.You.Resolve() : user.IsBlockedByMe ? SessionLocale.BlockedByYou.Resolve() : string.Empty;
        return role.Length == 0 ? tail : tail.Length == 0 ? role : $"{role} · {tail}";
    }

    // on the worlds own update. the host does it directly, any other machine sends it over as a request
    private void Moderate(User user, ModerationAct act)
    {
        var world = user.World;
        if (world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                SessionModeration.Ask(world, user, act);
        });
    }

    internal void ToggleMuted(User user)
    {
        if (!CanAct(user, ModerationAct.Mute))
            return;
        Moderate(user, user.IsMuted.Value ? ModerationAct.Unmute : ModerationAct.Mute);
        _usersView?.RefreshValues();
    }

    internal void ToggleSilenced(User user)
    {
        if (!CanAct(user, ModerationAct.Silence))
            return;
        Moderate(user, user.IsSilenced.Value ? ModerationAct.Unsilence : ModerationAct.Silence);
        _usersView?.RefreshValues();
    }

    internal void ToggleMutedForMe(User user)
    {
        if (user.IsLocal)
            return;
        user.SetAudioLocallyBlocked(!user.IsAudioLocallyBlocked);
        _usersView?.RefreshValues();
    }

    // edit consent from the row, request or revoke. both write this machines own record in the session world
    // on its update -xlinka
    internal void AskToEdit(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                Networking.Session.SessionEditConsent.Ask(world, user);
        });
    }

    // asks here too, so a stray click cant hand out edit rights - xlinka
    internal void LetEdit(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, EditConsentLocale.PromptTitle(name),
            EditConsentLocale.LetMessage(name, EditConsentDashboardPrompter.WorldName(world)), EditConsentLocale.Allow, () =>
            {
                if (user.IsDestroyed || world.IsDestroyed)
                    return;
                world.RunSynchronously(() =>
                {
                    if (!user.IsDestroyed)
                        Networking.Session.SessionEditConsent.Grant(world, user);
                });
                _usersView?.RefreshValues();
            }, destructive: false);
    }

    internal void TakeBackEdits(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                Networking.Session.SessionEditConsent.Revoke(world, user);
        });
    }

    internal void LetLook(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, EditConsentLocale.LetLookTitle(name),
            EditConsentLocale.LetLookMessage(name, EditConsentDashboardPrompter.WorldName(world)), EditConsentLocale.ViewOnly, () =>
            {
                if (user.IsDestroyed || world.IsDestroyed)
                    return;
                world.RunSynchronously(() =>
                {
                    if (!user.IsDestroyed)
                        Networking.Session.SessionEditConsent.GrantLook(world, user);
                });
                _usersView?.RefreshValues();
            }, destructive: false);
    }

    internal void StopLook(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                Networking.Session.SessionEditConsent.StopLook(world, user);
        });
    }

    internal void RequestKick(User user)
    {
        if (!CanAct(user, ModerationAct.Kick))
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, PermissionLocale.KickTitle, PermissionLocale.KickMessage(name),
            PermissionLocale.KickConfirm, () =>
            {
                if (user.IsDestroyed)
                    return;
                Moderate(user, ModerationAct.Kick);
                RebuildUsers();
            });
    }

    internal void RequestBan(User user)
    {
        var world = _world;
        if (world == null || !CanAct(user, ModerationAct.Ban))
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, SessionLocale.BanTitle, SessionLocale.BanMessage(name, WorldDisplayName(world)),
            SessionLocale.Ban, () =>
            {
                if (user.IsDestroyed)
                    return;
                Moderate(user, ModerationAct.Ban);
                RebuildUsers();
            });
    }

    internal void Respawn(User user)
    {
        var world = user.World;
        if (world == null || world.IsDestroyed)
            return;
        if (!user.IsLocal)
        {
            if (CanAct(user, ModerationAct.Respawn))
                Moderate(user, ModerationAct.Respawn);
            return;
        }
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                world.RequestLocalRespawn();
        });
    }

    // a refusal found on the press stays on the chip for a moment, then the live state takes over
    internal JumpBar JumpState(User user)
    {
        if (_jumpRefusals.TryGetValue(user, out var refusal))
        {
            if ((World?.Time.TotalTime ?? 0.0) < refusal.Until && !user.IsDestroyed)
                return refusal.Bar;
            _jumpRefusals.Remove(user);
        }
        return PersonJump.Check(user);
    }

    internal void JumpTo(User user)
    {
        var world = user.World;
        var dashWorld = World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (user.IsDestroyed)
                return;
            var bar = PersonJump.Go(user);
            dashWorld?.RunSynchronously(() =>
            {
                if (IsDestroyed)
                    return;
                if (bar == JumpBar.None)
                {
                    _jumpRefusals.Remove(user);
                    UserspaceDashboard.LocalInstance?.Close();
                    return;
                }
                _jumpRefusals[user] = (bar, (World?.Time.TotalTime ?? 0.0) + FeedbackSeconds);
                _usersView?.RefreshValues();
                MarkDirty();
            });
        });
    }
}
