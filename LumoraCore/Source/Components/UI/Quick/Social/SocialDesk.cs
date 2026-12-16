// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Social;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// every button on a person goes through here. a refusal shows under their name until something else happens with
// that person - xlinka
internal sealed class SocialDesk
{
    private readonly QuickPage _page;
    private readonly Action _moved;

    // account id to the reason the last action was refused
    public readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal);

    public SocialDesk(QuickPage page, Action moved)
    {
        _page = page;
        _moved = moved;
    }

    private static ISocialService? Social => Engine.Current?.Social;

    public void Press(SocialEntry entry, SocialAct act)
    {
        var frame = _page.Frame;
        string account = entry.AccountId ?? string.Empty;
        if (act != SocialAct.Open && act != SocialAct.Chat)
            Refused.Remove(account);
        switch (act)
        {
            case SocialAct.Open:
                if (account.Length > 0)
                    frame?.OpenPerson(account);
                break;
            case SocialAct.Chat:
                frame?.OpenChat(account);
                break;
            case SocialAct.Join:
                Join(account);
                break;
            case SocialAct.WaitPlace:
                WaitPlace(account, SocialPlaces.SessionOf(Social?.FindFriend(account)?.Presence?.SessionId));
                break;
            case SocialAct.Add:
                Run(account, s => Plain(s.SendRequestAsync(account)));
                break;
            case SocialAct.Accept:
                Run(account, s => Plain(s.AcceptAsync(entry.Ref)));
                break;
            case SocialAct.Decline:
                Run(account, s => s.DeclineAsync(entry.Ref));
                break;
            case SocialAct.Cancel:
                Run(account, s => s.CancelAsync(entry.Ref));
                break;
            case SocialAct.LetIn:
            case SocialAct.NotNow when entry.Message == null:
                if (act == SocialAct.LetIn ? !JoinAskDesk.Current.LetIn(entry.Ref) : !JoinAskDesk.Current.NotNow(entry.Ref))
                    Refuse(account, JoinAskLocale.OverText.Resolve());
                break;
            case SocialAct.NotNow:
                SocialInbox.Current.Pass(entry.Message!);
                break;
            case SocialAct.JoinInvite:
                JoinInvite(account, entry.Message!);
                break;
            case SocialAct.Seen:
                Run(account, s => s.MarkReadAsync(account));
                break;
            case SocialAct.Mute:
                if (entry.User is { IsDestroyed: false, IsLocal: false } user)
                    user.SetAudioLocallyBlocked(!user.IsAudioLocallyBlocked);
                break;
            case SocialAct.Block:
                Block(account, entry.Name);
                break;
            case SocialAct.Unblock:
                Run(account, s => s.UnblockAsync(account));
                break;
        }
        _moved();
    }

    public void Join(string account)
    {
        if (Social?.FindFriend(account) is { } friend)
            FriendJoin.Press(account, friend.Presence, _page.World, _page.Frame?.Dash, why => Refuse(account, why));
        _moved();
    }

    public void WaitPlace(string account, LiveSession? session)
    {
        if (session == null)
            Refuse(account, PeopleLocale.JoinMissing.Resolve());
        else if (QuickWorldJoin.Join(session) is { } why)
            Refuse(account, why);
        _moved();
    }

    private void JoinInvite(string account, ChatMessageInfo invite)
    {
        var people = QuickActions.Screen<PeopleScreen>(_page.Frame?.Dash);
        if (people == null)
            Refuse(account, InviteLocale.JoinFailed.Resolve());
        else
            people.JoinFromNotice(invite, why => Refuse(account, why));
    }

    public void Block(string account, string name)
        => ModalHost.Confirm(_page.Slot, PeopleLocale.BlockTitle(name), PeopleLocale.BlockMessage, PeopleLocale.Block,
            () => Run(account, s => s.BlockAsync(account)));

    public SocialEntry Say(SocialEntry entry)
    {
        if (entry.AccountId != null && Refused.TryGetValue(entry.AccountId, out var why))
            (entry.Line, entry.LineLoud) = (why, true);
        return entry;
    }

    public void Refuse(string account, string why)
    {
        if (account.Length == 0 || why.Length == 0)
            return;
        Refused[account] = why;
        _moved();
    }

    private static async Task<ApiResponse> Plain<T>(Task<ApiResponse<T>> call) => await call.ConfigureAwait(false);

    public async void Run(string account, Func<ISocialService, Task<ApiResponse>> call, Action? done = null)
    {
        var social = Social;
        var world = _page.World;
        if (social == null || world == null || account.Length == 0)
            return;
        string? why = null;
        try
        {
            var answer = await call(social);
            if (!answer.Success)
                why = string.IsNullOrWhiteSpace(answer.Message) ? PeopleLocale.ActionFailed.Resolve() : answer.Message;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"SocialDesk: a call failed - {ex.Message}");
            why = PeopleLocale.ActionFailed.Resolve();
        }
        world.RunInUpdates(0, () =>
        {
            if (_page.IsDestroyed)
                return;
            if (why != null)
                Refuse(account, why);
            else
                done?.Invoke();
            _moved();
        });
    }
}
