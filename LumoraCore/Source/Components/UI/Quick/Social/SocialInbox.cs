// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// chat list and unread invites, read once and shared by every page. nothing loads until a page wants it and again
// only after a change - xlinka
internal sealed class SocialInbox
{
    private const int MostPerChat = 30;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    public static SocialInbox Current { get; } = new();

    private ISocialService? _social;
    private string? _account;
    private bool _dirty = true;
    private bool _reading;
    private DateTime _notBefore = DateTime.MinValue;
    private readonly HashSet<string> _passed = new(StringComparer.Ordinal);

    public IReadOnlyList<ChatSummaryInfo> Chats { get; private set; } = Array.Empty<ChatSummaryInfo>();
    // unread and not expired, newest first
    public IReadOnlyList<ChatMessageInfo> Invites { get; private set; } = Array.Empty<ChatMessageInfo>();
    public bool Loaded { get; private set; }
    public bool Failed { get; private set; }
    public int Version { get; private set; }

    // call while something on show needs it, on the userspace update
    public void Want(World world)
    {
        var social = Engine.Current?.Social;
        if (!ReferenceEquals(social, _social) || social?.SelfId != _account)
            Follow(social);
        if (social is not { IsReady: true } || !_dirty || _reading || DateTime.UtcNow < _notBefore)
            return;
        _reading = true;
        _dirty = false;
        _ = Read(social, world);
    }

    private void Follow(ISocialService? social)
    {
        if (_social != null)
        {
            _social.Changed -= Move;
            _social.MessageReceived -= OnMessage;
            _social.MessageDeleted -= OnDeleted;
        }
        _social = social;
        _account = social?.SelfId;
        if (social != null)
        {
            social.Changed += Move;
            social.MessageReceived += OnMessage;
            social.MessageDeleted += OnDeleted;
        }
        Chats = Array.Empty<ChatSummaryInfo>();
        Invites = Array.Empty<ChatMessageInfo>();
        Loaded = false;
        Failed = false;
        _passed.Clear();
        _dirty = true;
        Version++;
    }

    private void Move()
    {
        _dirty = true;
        _notBefore = DateTime.UtcNow + Pause;
    }

    private void OnMessage(ChatMessageInfo message) => Move();

    private void OnDeleted(ChatMessageDeletedInfo message) => Move();

    private async Task Read(ISocialService social, World world)
    {
        List<ChatSummaryInfo>? chats = null;
        var invites = new List<ChatMessageInfo>();
        try
        {
            var answer = await social.GetChatsAsync().ConfigureAwait(false);
            if (answer.Success && answer.Data != null)
            {
                chats = answer.Data;
                chats.RemoveAll(static c => c.Last == null || string.IsNullOrEmpty(c.UserId));
                chats.Sort(static (a, b) => b.Last!.CreatedAt.CompareTo(a.Last!.CreatedAt));
                foreach (var chat in chats)
                {
                    if (chat.Unread <= 0)
                        continue;
                    if (chat.Unread == 1)
                    {
                        Keep(chat.Last!, chat.UserId, invites);
                        continue;
                    }
                    var read = await social.GetMessagesAsync(chat.UserId, null, System.Math.Min(chat.Unread, MostPerChat)).ConfigureAwait(false);
                    if (!read.Success || read.Data == null)
                        continue;
                    foreach (var message in read.Data)
                        Keep(message, chat.UserId, invites);
                }
                invites.Sort(static (a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"SocialInbox: reading the chats failed - {ex.Message}");
        }
        world.RunSynchronously(() =>
        {
            _reading = false;
            if (!ReferenceEquals(social, _social) || social.SelfId != _account)
                return;
            Failed = chats == null;
            if (chats == null)
            {
                _dirty = true;
                _notBefore = DateTime.UtcNow + RetryAfter;
            }
            else
            {
                Loaded = true;
                Chats = chats;
                Invites = invites;
            }
            Version++;
        });
    }

    private static void Keep(ChatMessageInfo message, string from, List<ChatMessageInfo> invites)
    {
        if (!message.IsInvite || message.ReadAt != null || message.SenderId != from || !StillGood(message))
            return;
        // two invites into the same session count as one, keep the newer
        invites.RemoveAll(i => i.SenderId == from && i.Invite!.SessionId == message.Invite!.SessionId && i.CreatedAt <= message.CreatedAt);
        invites.Add(message);
    }

    public static bool StillGood(ChatMessageInfo message)
        => message.ClaimableUntil is not DateTime until || until.ToUniversalTime() > DateTime.UtcNow;

    public bool Passed(ChatMessageInfo message) => _passed.Contains(message.Id);

    // marks the whole chat read when nothing else in it is unread
    public void Pass(ChatMessageInfo invite)
    {
        if (!_passed.Add(invite.Id))
            return;
        Version++;
        var social = _social;
        if (social == null)
            return;
        int left = social.UnreadFrom(invite.SenderId);
        foreach (var other in Invites)
        {
            if (other.SenderId == invite.SenderId && _passed.Contains(other.Id))
                left--;
        }
        if (left <= 0)
            _ = social.MarkReadAsync(invite.SenderId);
    }

    public static string Preview(ChatMessageInfo message, string? self)
    {
        string words = message.IsInvite ? SocialText.InviteTo(message.Invite!.WorldName).Resolve()
            : VoiceMessages.Is(message) ? PeopleLocale.VoiceLabel.Resolve()
            : message.IsItem ? SocialText.SentThing(message.Item!.Name).Resolve()
            : message.Body.ReplaceLineEndings(" ").Trim();
        return message.SenderId == self ? SocialText.YouSaid(words).Resolve() : words;
    }

    public static string When(DateTime at)
    {
        var local = (at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at).Date;
        return local == DateTime.Now.Date ? PeopleFormat.ClockTime(at) : PeopleFormat.DayLabel(at);
    }
}
