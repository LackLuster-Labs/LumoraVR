// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Import;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// THE CHAT
public sealed partial class PeopleScreen
{
    private const int ChatPage = 50;
    private const float SendWidth = 76f;
    private const float PlusWidth = 36f;

    private readonly List<ChatMessageInfo> _messages = new();
    private DateTime? _seenUpTo;
    private const float SeenBubbleMin = 128f;
    private LoadState _chatLoad = LoadState.Idle;
    private string _chatFor = string.Empty;
    private bool _chatHasOlder;
    // oldest message the service returned, the next older page starts here
    // kept apart from the list since that message may be deleted, the service still pages from it
    private string _chatOldest = string.Empty;
    private bool _chatVisible;
    private ScrollFollow? _chatFollow;
    private Slot? _compose;
    private TextInput? _composeInput;
    // A reply goes out as one quote line over the text, no service field, so any client reads it - vix
    private const string ReplyMark = "| ";
    private Slot? _replyBar;
    private Text? _replyLabel;
    private string _replyId = string.Empty;
    private string _replyQuote = string.Empty;

    // OURS ON THE WAY -xlinka
    private const string LocalPrefix = "local-";

    private enum SendState { Sending, Failed }

    private sealed class Outgoing
    {
        public required string Person;
        public required ChatMessageInfo Message;
        public SendState State;
        // removed while still on its way, if it lands after all its taken back from both sides at once
        public bool Withdrawn;
        // a voice message, the sound goes up before the message every try -xlinka
        public byte[]? Audio;
        public double Seconds;
    }

    private readonly List<Outgoing> _outbox = new();
    private int _localIds;

    // TYPING
    private const double TypingPingSeconds = 3.0;
    private const double TypingRearmSeconds = 1.6;
    private const double TypingShowSeconds = 6.0;
    private const double TypingStepSeconds = 0.2;
    private readonly Dictionary<string, double> _typingUntil = new(StringComparer.Ordinal);
    private readonly List<string> _typingLapsed = new();
    private readonly List<PeopleTypingTemplate> _typingDots = new();
    private string _typedTo = string.Empty;
    private double _typedAt = double.NegativeInfinity;
    private bool _typedRearmed;
    private bool _typingShown;

    private double Clock => World?.Time.TotalTime ?? 0.0;

    private void BuildCompose(Slot pane)
    {
        _compose = SettingsUI.Child(pane, "Compose", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, PeopleMetrics.ComposeHeight));
        _compose.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_compose, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusCard);

        var plus = SettingsUI.Child(_compose, "SendItem", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(5f, -17f), new float2(5f + PlusWidth, 17f));
        IconButton(plus, "plus", color.Transparent, () => OpenPicker(PickPurpose.Item));
        LocaleTextRegistry.Bind(plus.GetComponent<Button>()!.Tip, PeopleLocale.SendItem);

        var field = SettingsUI.Child(_compose, "Field", float2.Zero, float2.One,
            new float2(5f + PlusWidth + 6f, 6f), new float2(-(SendWidth + 12f + MicWidth + 6f), -6f));
        _composeInput = DashTextField.AttachChat(field, _fonts.Body, DashTheme.FontBody, string.Empty, SocialLimits.MessageMax);
        LocaleTextRegistry.Bind(_composeInput.Placeholder, PeopleLocale.ChatHint);
        _composeInput.EditingFinished += (_, text) => SendTyped(text);
        _composeInput.EditingChanged += (_, text) => OnComposeTyped(text);
        BuildVoice(_compose, field);

        var send = SettingsChip.Build(SettingsUI.Child(_compose, "Send", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(SendWidth + 6f), -16f), new float2(-6f, 16f)), _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        ActionColour.PaintChip(send, ActionColour.Send);
        LocaleTextRegistry.Bind(send.Text, PeopleLocale.Send);
        send.Button.Clicked += (_, _) => SendTyped(_composeInput?.Text.Value ?? string.Empty);
        _compose.ActiveSelf.Value = false;
        BuildReplyBar(pane);
    }

    private void BuildReplyBar(Slot pane)
    {
        _replyBar = SettingsUI.Child(pane, "Replying", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, PeopleMetrics.ReplyBarHeight));
        _replyBar.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_replyBar, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        _replyLabel = SettingsUI.Label(_replyBar, "Text", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(12f, 0f), new float2(-36f, 0f));
        _replyLabel.WordWrap.Value = false;
        _replyLabel.Ellipsis.Value = true;
        var cancel = SettingsUI.Child(_replyBar, "Cancel", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-31f, -13f), new float2(-5f, 13f));
        IconButton(cancel, "close", color.Transparent, () => SetReply(null), DashTheme.TextDim);
        LocaleTextRegistry.Bind(cancel.GetComponent<Button>()!.Tip, PeopleLocale.ChatReplyCancel);
        _replyBar.ActiveSelf.Value = false;
    }

    private void ToggleReply(ChatMessageInfo message)
    {
        SetReply(_replyId == message.Id ? null : message);
        _composeInput?.Focus();
    }

    // null drops it
    private void SetReply(ChatMessageInfo? message)
    {
        _replyId = message?.Id ?? string.Empty;
        _replyQuote = message != null ? Quote(message) : string.Empty;
        if (_replyLabel != null && message != null)
            ListingStyle.SetText(_replyLabel, PeopleLocale.ChatReplyingTo(_replyQuote).Resolve());
        _headerDirty = true;
    }

    private bool ComposeShown()
        => _pane == PaneView.Person && _tab == PersonTab.Chat && RelationOf(_personId) == SocialRelations.Friend;

    private void EnterChat()
    {
        _chatVisible = true;
        _chatFollow?.Follow();
        if (!string.Equals(_chatFor, _personId, StringComparison.Ordinal) || _chatLoad is LoadState.Idle or LoadState.Error)
            LoadChat();
        else
            MarkRead();
    }

    private void LeaveChat()
    {
        _chatVisible = false;
        DropVoice();
        if (_replyId.Length > 0)
            SetReply(null);
        if (_composeInput != null && _composeInput.IsFocused)
            _composeInput.Unfocus();
    }

    private async void LoadChat()
    {
        var social = Social;
        string person = _personId;
        if (social == null || person.Length == 0 || RelationOf(person) != SocialRelations.Friend)
            return;
        _chatFor = person;
        _chatLoad = LoadState.Loading;
        _messages.Clear();
        _chatOldest = string.Empty;
        _seenUpTo = null;
        _paneDirty = true;
        var world = World;
        try
        {
            var result = await social.GetMessagesAsync(person, null, ChatPage);
            OnUi(world, () =>
            {
                if (!string.Equals(person, _chatFor, StringComparison.Ordinal))
                    return;
                if (result.Success && result.Data != null)
                {
                    _messages.Clear();
                    foreach (var message in result.Data)
                    {
                        if (!_deleting.ContainsKey(message.Id))
                            _messages.Add(message);
                    }
                    foreach (var outgoing in _outbox)
                    {
                        if (string.Equals(outgoing.Person, person, StringComparison.Ordinal) && !outgoing.Withdrawn)
                            _messages.Add(outgoing.Message);
                    }
                    _seenUpTo = Later(_seenUpTo, NewestSeen(result.Data));
                    _chatOldest = result.Data.Count > 0 ? result.Data[0].Id : string.Empty;
                    _chatHasOlder = result.Data.Count >= ChatPage;
                    _chatLoad = LoadState.Loaded;
                    _inviteStatesAt = double.NegativeInfinity;
                    _chatFollow?.Follow();
                    MarkRead();
                }
                else
                {
                    _chatLoad = LoadState.Error;
                    _paneError = string.IsNullOrWhiteSpace(result.Message) ? PeopleLocale.LoadFailed.Resolve() : result.Message;
                }
                _paneDirty = true;
            });
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            OnUi(world, () =>
            {
                _chatLoad = LoadState.Error;
                _paneError = message;
                _paneDirty = true;
            });
        }
    }

    private async void LoadOlder()
    {
        var social = Social;
        string person = _chatFor;
        string before = _chatOldest.Length > 0 ? _chatOldest : _messages.Count > 0 ? _messages[0].Id : string.Empty;
        if (social == null || person.Length == 0 || before.Length == 0 || !_chatHasOlder)
            return;
        var world = World;
        try
        {
            var result = await social.GetMessagesAsync(person, before, ChatPage);
            OnUi(world, () =>
            {
                if (!string.Equals(person, _chatFor, StringComparison.Ordinal) || !result.Success || result.Data == null)
                    return;
                var known = new HashSet<string>(StringComparer.Ordinal);
                foreach (var message in _messages)
                    known.Add(message.Id);
                var older = new List<ChatMessageInfo>();
                foreach (var message in result.Data)
                {
                    if (known.Add(message.Id) && !_deleting.ContainsKey(message.Id))
                        older.Add(message);
                }
                _messages.InsertRange(0, older);
                if (result.Data.Count > 0)
                    _chatOldest = result.Data[0].Id;
                _chatHasOlder = result.Data.Count >= ChatPage;
                _chatFollow?.Hold();
                _paneDirty = true;
                _body?.ResetToTop();
            });
        }
        catch (Exception)
        {
        }
    }

    private void MarkRead()
    {
        var social = Social;
        string person = _chatFor;
        if (social == null || person.Length == 0 || social.UnreadFrom(person) <= 0)
            return;
        _ = social.MarkReadAsync(person);
    }

    private void OnMessageReceived(ChatMessageInfo message)
    {
        string self = SelfId ?? string.Empty;
        bool fromSelf = string.Equals(message.SenderId, self, StringComparison.Ordinal);
        string other = fromSelf ? message.RecipientId : message.SenderId;
        if (!fromSelf && _typingUntil.Remove(other))
            TypingMoved(other);
        bool claimed = fromSelf && Claim(message);
        // one of ours being taken back as it lands
        if (_deleting.ContainsKey(message.Id) || !string.Equals(other, _chatFor, StringComparison.Ordinal))
            return;
        if ((claimed || Append(message)) && _chatVisible && _pane == PaneView.Person && _tab == PersonTab.Chat)
        {
            _paneDirty = true;
            if (!string.Equals(message.SenderId, self, StringComparison.Ordinal))
                MarkRead();
        }
        _headerDirty = true;
    }

    private void OnMessagesRead(string byUserId, DateTime upTo)
    {
        if (!string.Equals(byUserId, _chatFor, StringComparison.Ordinal))
            return;
        var seen = Later(_seenUpTo, upTo);
        if (seen == _seenUpTo)
            return;
        _seenUpTo = seen;
        _paneDirty = true;
    }

    private DateTime? NewestSeen(List<ChatMessageInfo> messages)
    {
        string self = SelfId ?? string.Empty;
        DateTime? newest = null;
        foreach (var message in messages)
        {
            if (message.ReadAt != null && string.Equals(message.SenderId, self, StringComparison.Ordinal))
                newest = Later(newest, message.CreatedAt);
        }
        return newest;
    }

    private static DateTime? Later(DateTime? a, DateTime? b)
    {
        if (a == null)
            return b?.ToUniversalTime();
        if (b == null)
            return a;
        var bu = b.Value.ToUniversalTime();
        return bu > a.Value ? bu : a;
    }

    // a message comes back from the send and may also arrive over the hub, the second copy is dropped
    private bool Append(ChatMessageInfo message)
    {
        for (int i = _messages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_messages[i].Id, message.Id, StringComparison.Ordinal))
                return false;
        }
        _messages.Add(message);
        return true;
    }

    private void SendTyped(string text)
    {
        string person = _personId;
        string body = (text ?? string.Empty).Trim();
        if (body.Length == 0 || person.Length == 0 || RelationOf(person) != SocialRelations.Friend)
            return;
        string head = _replyId.Length > 0 ? ReplyMark + _replyQuote + "\n" : string.Empty;
        SetReply(null);
        // the quote counts toward the limit, the cut comes off the end of the text and never splits a pair
        int room = SocialLimits.MessageMax - head.Length;
        if (body.Length > room)
        {
            body = body.Substring(0, char.IsHighSurrogate(body[room - 1]) ? room - 1 : room).TrimEnd();
            if (body.Length == 0)
                return;
        }
        body = head + body;
        if (_composeInput != null)
        {
            _composeInput.Text.Value = string.Empty;
            // Enter drops focus, chat takes it back so the next line can be typed straight away
            var input = _composeInput;
            World?.RunInUpdates(1, () =>
            {
                if (!input.IsDestroyed && _chatVisible)
                    input.Focus();
            });
        }
        // what comes next is a new message, so its first key pings as soon as the service would take one
        _typedRearmed = true;
        Queue(person, new ChatMessageInfo { Kind = "Text", Body = body });
    }

    private void SendItem(InventoryEntry entry)
    {
        string person = _personId;
        if (person.Length == 0)
            return;
        var item = new ChatItemInfo
        {
            Name = entry.Name,
            Kind = entry.Kind == InventoryEntryKind.World ? Inventory.WorldKind
                : entry.ItemKind.Length > 0 ? entry.ItemKind : Inventory.ObjectKind,
            FileHash = entry.Hash,
            ThumbnailHash = PeopleFormat.IsHash(entry.ThumbnailHash) ? entry.ThumbnailHash : null,
            FileBytes = entry.SizeBytes,
            WorldMode = entry.Kind == InventoryEntryKind.World ? Inventory.WorldModeOrNull(entry.ItemKind) : null,
        };
        Queue(person, new ChatMessageInfo { Kind = "Item", Item = item });
    }

    private void Queue(string person, ChatMessageInfo draft, byte[]? audio = null, double seconds = 0.0)
    {
        string? self = SelfId;
        if (Social == null || string.IsNullOrEmpty(self))
            return;
        var outgoing = new Outgoing
        {
            Person = person,
            Message = draft with { Id = LocalPrefix + (++_localIds), SenderId = self!, RecipientId = person, CreatedAt = DateTime.UtcNow },
            State = SendState.Sending,
            Audio = audio,
            Seconds = seconds,
        };
        _outbox.Add(outgoing);
        ShowOutgoing(outgoing);
        Post(outgoing);
    }

    // appended at the bottom of the open chat, the view follows
    private void ShowOutgoing(Outgoing outgoing)
    {
        if (!string.Equals(outgoing.Person, _chatFor, StringComparison.Ordinal))
            return;
        _messages.Add(outgoing.Message);
        _chatFollow?.Follow();
        _paneDirty = true;
    }

    private async void Post(Outgoing outgoing)
    {
        var social = Social;
        var world = World;
        var message = outgoing.Message;
        ApiResponse<ChatMessageInfo> result;
        try
        {
            result = social == null ? ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.Unauthorized, "Not signed in")
                : outgoing.Audio is { } audio ? await social.SendVoiceAsync(outgoing.Person, audio, VoiceMessages.Extension, outgoing.Seconds)
                : message.Item is { } item ? await social.SendItemAsync(outgoing.Person, item)
                : await social.SendTextAsync(outgoing.Person, message.Body);
        }
        catch (Exception ex)
        {
            result = ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.InternalServerError, ex.Message);
        }
        OnUi(world, () => Posted(outgoing, result));
    }

    private void Posted(Outgoing outgoing, ApiResponse<ChatMessageInfo> result)
    {
        if (IsDestroyed)
            return;
        if (result.Success && result.Data != null)
        {
            // already out of the outbox when the feed's copy got here first
            if (_outbox.Remove(outgoing))
            {
                if (outgoing.Withdrawn)
                    TakeBack(outgoing, result.Data);
                else
                    Settle(outgoing, result.Data);
            }
            if (!outgoing.Withdrawn)
                _paneError = null;
        }
        else if (_outbox.Contains(outgoing))
        {
            // removed on its way and it never went, nothing left to do
            if (outgoing.Withdrawn)
                _outbox.Remove(outgoing);
            else
                outgoing.State = SendState.Failed;
        }
        if (string.Equals(outgoing.Person, _chatFor, StringComparison.Ordinal))
            _paneDirty = true;
    }

    // feed copy of one of ours replaces the oldest pending row with the same text or item
    // true = handled, don't add again. a withdrawn one gets deleted, not shown
    private bool Claim(ChatMessageInfo real)
    {
        for (int i = 0; i < _outbox.Count; i++)
        {
            var outgoing = _outbox[i];
            if (outgoing.State != SendState.Sending || !string.Equals(outgoing.Person, real.RecipientId, StringComparison.Ordinal)
                || !SameContent(outgoing.Message, real))
                continue;
            _outbox.RemoveAt(i);
            if (outgoing.Withdrawn)
            {
                TakeBack(outgoing, real);
                return true;
            }
            return Settle(outgoing, real);
        }
        return false;
    }

    private static bool SameContent(ChatMessageInfo local, ChatMessageInfo real)
        => !real.IsInvite && (local.Item is { } item
            ? real.Item != null && string.Equals(item.FileHash, real.Item.FileHash, StringComparison.Ordinal)
            : real.Item == null && string.Equals(local.Body, real.Body, StringComparison.Ordinal));

    // local row swaps to the service copy, or is removed when that copy is already shown
    private bool Settle(Outgoing outgoing, ChatMessageInfo real)
    {
        int at = IndexOfMessage(outgoing.Message.Id);
        if (at < 0)
            return false;
        if (IndexOfMessage(real.Id) >= 0)
            _messages.RemoveAt(at);
        else
            _messages[at] = real;
        return true;
    }

    // resent as the newest message
    private void Retry(string localId)
    {
        var outgoing = FindOutgoing(localId);
        if (outgoing == null || outgoing.State != SendState.Failed || RelationOf(outgoing.Person) != SocialRelations.Friend)
            return;
        int at = IndexOfMessage(localId);
        if (at >= 0)
            _messages.RemoveAt(at);
        _outbox.Remove(outgoing);
        outgoing.Message = outgoing.Message with { CreatedAt = DateTime.UtcNow };
        outgoing.State = SendState.Sending;
        _outbox.Add(outgoing);
        ShowOutgoing(outgoing);
        _paneDirty = true;
        Post(outgoing);
    }

    // local clear, unsent messages go too and anything in flight still lands
    private void ClearedChat(string person)
    {
        _messages.Clear();
        SetReply(null);
        _outbox.RemoveAll(o => o.State == SendState.Failed && string.Equals(o.Person, person, StringComparison.Ordinal));
    }

    private Outgoing? FindOutgoing(string id)
    {
        if (!id.StartsWith(LocalPrefix, StringComparison.Ordinal))
            return null;
        for (int i = 0; i < _outbox.Count; i++)
        {
            if (string.Equals(_outbox[i].Message.Id, id, StringComparison.Ordinal))
                return _outbox[i];
        }
        return null;
    }

    private int IndexOfMessage(string id)
    {
        for (int i = _messages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_messages[i].Id, id, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    private static bool IsLocal(ChatMessageInfo message) => message.Id.StartsWith(LocalPrefix, StringComparison.Ordinal);

    // account changed or signed out, drop all chat state from the last account
    private void ForgetChatState()
    {
        DropVoice();
        _outbox.Clear();
        _messages.RemoveAll(IsLocal);
        _deleting.Clear();
        _inviteStates.Clear();
        DropHold();
        _heldRelease = null;
        _typingUntil.Clear();
        _typedTo = string.Empty;
        _typedAt = double.NegativeInfinity;
        _typingShown = false;
    }

    // HOLDING A MESSAGE
    // the release ending a hold is no press, so holding a failed message doesn't resend it -xlinka
    private const double HoldSeconds = 0.5;
    private Button? _held;
    private ListingRow? _heldRow;
    private string? _heldId;
    private double _heldSince;
    private Button? _heldRelease;

    internal void HoldDown(Button button, ListingRow row)
    {
        _heldRelease = null;
        _held = button;
        _heldRow = row;
        _heldId = HeldMessage(row.Item)?.Id;
        _heldSince = Clock;
    }

    internal void HoldUp(Button button)
    {
        if (ReferenceEquals(_held, button))
            DropHold();
    }

    // true once for the release that ended a hold, every other release is a normal press
    internal bool TakeHeldRelease(Button button)
    {
        if (!ReferenceEquals(_heldRelease, button))
            return false;
        _heldRelease = null;
        return true;
    }

    private void DropHold()
    {
        _held = null;
        _heldRow = null;
        _heldId = null;
    }

    private static ChatMessageInfo? HeldMessage(ListingItem? item) => item switch
    {
        PeopleMessageItem typed => typed.Message,
        PeopleItemMessageItem sent => sent.Message,
        PeopleInviteMessageItem invite => invite.Message,
        PeopleVoiceItem voice => voice.Message,
        _ => null,
    };

    private void TickHold()
    {
        var held = _held;
        if (held == null)
            return;
        var message = HeldMessage(_heldRow?.Item);
        if (held.IsDestroyed || !held.PushedNow || message == null || !string.Equals(message.Id, _heldId, StringComparison.Ordinal))
        {
            DropHold();
            return;
        }
        if (Clock - _heldSince < HoldSeconds)
            return;
        DropHold();
        _heldRelease = held;
        OpenMessageMenu(message);
    }

    // THE MESSAGE MENU
    private const int QuoteMax = 56;

    private void OpenMessageMenu(ChatMessageInfo message)
    {
        string person = _chatFor;
        string id = message.Id;
        if (person.Length == 0 || IndexOfMessage(id) < 0 || ModalHost.For(Slot) is not { } host)
            return;
        string name = ShownName();
        string quote = Quote(message);
        bool mine = string.Equals(message.SenderId, SelfId, StringComparison.Ordinal);
        var outgoing = FindOutgoing(id);
        var acts = new List<Action>();
        var request = new ModalRequest { Invoker = Slot, CancelIndex = 0 };
        request.AddOption(PeopleLocale.Cancel);
        if (outgoing != null)
        {
            request.Title = PeopleLocale.ChatRemoveTitle;
            request.Message = outgoing.State == SendState.Failed
                ? PeopleLocale.ChatRemoveNotSent(quote, name) : PeopleLocale.ChatRemoveSending(quote, name);
            request.AddOption(PeopleLocale.ChatRemove, ModalOptionStyle.Destructive);
            acts.Add(() => RemoveLocal(id));
        }
        else if (mine)
        {
            request.Title = PeopleLocale.ChatDeleteTitle;
            request.Message = message.IsItem && !VoiceMessages.Is(message) ? PeopleLocale.ChatDeleteMineItem(quote, name) : PeopleLocale.ChatDeleteMine(quote, name);
            request.AddOption(PeopleLocale.ChatDeleteForMe);
            acts.Add(() => DeleteMessage(person, message, forBoth: false));
            request.AddOption(PeopleLocale.ChatDeleteForBoth, ModalOptionStyle.Destructive);
            acts.Add(() => DeleteMessage(person, message, forBoth: true));
        }
        else
        {
            request.Title = PeopleLocale.ChatDeleteTitle;
            request.Message = PeopleLocale.ChatDeleteTheirs(quote, name);
            request.AddOption(PeopleLocale.ChatDeleteForMe, ModalOptionStyle.Destructive);
            acts.Add(() => DeleteMessage(person, message, forBoth: false));
        }
        request.Completed = result =>
        {
            int at = result.Index - 1;
            if (IsDestroyed || at < 0 || at >= acts.Count || !string.Equals(person, _chatFor, StringComparison.Ordinal) || IndexOfMessage(id) < 0)
                return;
            acts[at]();
        };
        host.Open(request);
    }

    // A message starting with | is a quote, of a message replied to or a part quoted manually.
    // It needs text under it, a lone "|..." line stays a plain message. - vix
    private static (string Quote, string Text) SplitReply(string body)
    {
        int end = body.IndexOf('\n');
        if (end < 1 || body[0] != '|')
            return (string.Empty, body);
        string quote = body.Substring(1, end - 1).Trim();
        string text = body.Substring(end + 1);
        return quote.Length == 0 || text.Trim().Length == 0 ? (string.Empty, body) : (quote, text);
    }

    // one line, cut past QuoteMax at a nearby word boundary. items quote their name
    private static string Quote(ChatMessageInfo message)
    {
        if (VoiceMessages.Is(message))
            return "“" + VoiceQuote(message) + "”";
        string text = message.Item is { } item ? item.Name : message.Invite is { } invite ? invite.WorldName : SplitReply(message.Body).Text;
        string flat = string.Join(" ", (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length > QuoteMax)
        {
            int cut = QuoteMax - 1;
            int word = flat.LastIndexOf(' ', cut);
            if (word > cut - 14)
                cut = word;
            else if (char.IsHighSurrogate(flat[cut - 1]))
                cut--;
            flat = flat.Substring(0, cut).TrimEnd() + "…";
        }
        return "“" + flat + "”";
    }

    // ONE MESSAGE GOING
    // removed on choosing, a refusal restores it and reloads skip it until the result
    private sealed class Deleting
    {
        public required string Person;
        public required ChatMessageInfo Message;
        // feed reported it gone so a refusal puts nothing back
        public bool Gone;
    }

    private readonly Dictionary<string, Deleting> _deleting = new(StringComparer.Ordinal);

    private async void DeleteMessage(string person, ChatMessageInfo message, bool forBoth)
    {
        var social = Social;
        if (social == null || person.Length == 0 || _deleting.ContainsKey(message.Id))
            return;
        var deleting = new Deleting { Person = person, Message = message };
        _deleting[message.Id] = deleting;
        Unshow(person, message.Id);
        var world = World;
        ApiResponse result;
        try
        {
            result = await social.DeleteMessageAsync(person, message.Id, forBoth);
        }
        catch (Exception ex)
        {
            result = ApiResponse.Fail(HttpStatusCode.InternalServerError, ex.Message);
        }
        OnUi(world, () => Deleted(deleting, result));
    }

    private void Deleted(Deleting deleting, ApiResponse result)
    {
        // gone with the account it was made for
        if (IsDestroyed || !_deleting.TryGetValue(deleting.Message.Id, out var known) || !ReferenceEquals(known, deleting))
            return;
        _deleting.Remove(deleting.Message.Id);
        // a chat not on show reads it back from the service when it next opens
        if (result.Success || deleting.Gone || !string.Equals(deleting.Person, _chatFor, StringComparison.Ordinal))
            return;
        if (IndexOfMessage(deleting.Message.Id) < 0)
            PutBack(deleting.Message);
        _paneError = PeopleLocale.ChatDeleteFailed.Resolve();
        _paneNotice = null;
        _paneDirty = true;
    }

    // unsent ones are removed locally only. one in flight is marked Withdrawn and deleted from both sides once the
    // service returns its id
    private void RemoveLocal(string localId)
    {
        var outgoing = FindOutgoing(localId);
        if (outgoing == null)
            return;
        Unshow(outgoing.Person, localId);
        if (outgoing.State == SendState.Failed)
            _outbox.Remove(outgoing);
        else
            outgoing.Withdrawn = true;
    }

    private void TakeBack(Outgoing outgoing, ChatMessageInfo real) => DeleteMessage(outgoing.Person, real, forBoth: true);

    private void OnMessageDeleted(ChatMessageDeletedInfo deleted)
    {
        if (_deleting.TryGetValue(deleted.MessageId, out var pending))
            pending.Gone = true;
        if (string.Equals(deleted.MessageId, _replyId, StringComparison.Ordinal))
            SetReply(null);
        if (!string.Equals(deleted.WithUserId, _chatFor, StringComparison.Ordinal))
            return;
        int at = IndexOfMessage(deleted.MessageId);
        if (at < 0)
            return;
        _messages.RemoveAt(at);
        _headerDirty = true;
        if (_pane == PaneView.Person && _tab == PersonTab.Chat)
            _paneDirty = true;
    }

    private void Unshow(string person, string id)
    {
        if (string.Equals(id, _replyId, StringComparison.Ordinal))
            SetReply(null);
        if (!string.Equals(person, _chatFor, StringComparison.Ordinal))
            return;
        int at = IndexOfMessage(id);
        if (at < 0)
            return;
        _messages.RemoveAt(at);
        _paneDirty = true;
    }

    // reinserted by time, ahead of our pending messages
    private void PutBack(ChatMessageInfo message)
    {
        var at = message.CreatedAt.ToUniversalTime();
        int index = _messages.Count;
        for (int i = 0; i < _messages.Count; i++)
        {
            var other = _messages[i];
            var when = other.CreatedAt.ToUniversalTime();
            if (IsLocal(other) || when > at || (when == at && string.CompareOrdinal(other.Id, message.Id) > 0))
            {
                index = i;
                break;
            }
        }
        _messages.Insert(index, message);
    }

    // THE DOTS

    private void OnComposeTyped(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            _typedRearmed = true;
            return;
        }
        string person = _chatFor;
        if (!_chatVisible || _composeInput?.IsFocused != true || person.Length == 0
            || !string.Equals(person, _personId, StringComparison.Ordinal) || RelationOf(person) != SocialRelations.Friend)
            return;
        double now = Clock;
        if (string.Equals(person, _typedTo, StringComparison.Ordinal)
            && now - _typedAt < (_typedRearmed ? TypingRearmSeconds : TypingPingSeconds))
            return;
        _typedTo = person;
        _typedAt = now;
        _typedRearmed = false;
        _ = Social?.SendTypingAsync(person);
    }

    // service filters to friends, rechecked here so a fresh block holds at once
    private void OnTyping(string fromUserId)
    {
        if (string.IsNullOrEmpty(fromUserId) || RelationOf(fromUserId) != SocialRelations.Friend)
            return;
        bool was = IsTyping(fromUserId);
        _typingUntil[fromUserId] = Clock + TypingShowSeconds;
        if (!was)
            TypingMoved(fromUserId);
    }

    private bool IsTyping(string userId) => _typingUntil.TryGetValue(userId, out var until) && until > Clock;

    private void TypingMoved(string userId)
    {
        _page?.Redraw();
        if (_pane != PaneView.Person || !string.Equals(userId, _personId, StringComparison.Ordinal))
            return;
        _headerDirty = true;
        if (_tab != PersonTab.Chat)
            return;
        _paneDirty = true;
    }

    private void TickTyping()
    {
        if (_typingUntil.Count == 0)
            return;
        double now = Clock;
        foreach (var pair in _typingUntil)
        {
            if (pair.Value <= now)
                _typingLapsed.Add(pair.Key);
        }
        if (_typingLapsed.Count > 0)
        {
            foreach (var id in _typingLapsed)
            {
                _typingUntil.Remove(id);
                TypingMoved(id);
            }
            _typingLapsed.Clear();
        }
        if (!_typingShown || !_chatVisible || _pane != PaneView.Person || _tab != PersonTab.Chat)
            return;
        long step = (long)(now / TypingStepSeconds);
        for (int i = 0; i < _typingDots.Count; i++)
            _typingDots[i].Animate(step);
    }

    private void BuildChatItems()
    {
        _typingShown = false;
        var shown = Shown();
        string relation = RelationOf(_personId, shown?.Relation);
        if (relation != SocialRelations.Friend)
        {
            _bodyItems.AddRoot(new PeopleNoteItem("chat.closed", PeopleLocale.ChatNotFriends) { Centered = true, Height = 44f });
            var actions = new PeopleActionsItem("chat.join");
            if (relation == SocialRelations.None)
                actions.Add(PeopleLocale.AddFriend.Resolve(), PeopleAction.AddFriend, lit: true);
            else if (relation == SocialRelations.RequestReceived)
                actions.Add(PeopleLocale.Accept.Resolve(), PeopleAction.Accept, lit: true);
            if (actions.Buttons.Count > 0)
                _bodyItems.AddRoot(actions);
            return;
        }

        if (!string.Equals(_chatFor, _personId, StringComparison.Ordinal) || _chatLoad == LoadState.Loading)
        {
            _bodyItems.AddRoot(new PeopleNoteItem("chat.loading", PeopleLocale.Loading));
            return;
        }
        if (_chatHasOlder)
        {
            _bodyItems.AddRoot(new PeopleActionsItem("chat.older").Add(PeopleLocale.ChatOlder.Resolve(), PeopleAction.LoadOlder, width: 150f));
        }
        if (_messages.Count == 0)
        {
            _bodyItems.AddRoot(new PeopleNoteItem("chat.empty", PeopleLocale.ChatEmpty) { Centered = true, Height = 60f });
            AddTypingItem();
            return;
        }

        string self = SelfId ?? string.Empty;
        float width = BodyWidth();
        float bubbleMax = MathF.Max(160f, width * PeopleMetrics.BubbleShare);
        DateTime lastDay = DateTime.MinValue;
        int seenAt = -1;
        int newestMine = -1;
        for (int i = 0; i < _messages.Count; i++)
        {
            if (!string.Equals(_messages[i].SenderId, self, StringComparison.Ordinal))
                continue;
            if (FindOutgoing(_messages[i].Id)?.State != SendState.Failed)
                newestMine = i;
            if (_seenUpTo is DateTime seenUpTo && !IsLocal(_messages[i]) && _messages[i].CreatedAt.ToUniversalTime() <= seenUpTo)
                seenAt = i;
        }
        for (int i = 0; i < _messages.Count; i++)
        {
            var message = _messages[i];
            var day = (message.CreatedAt.Kind == DateTimeKind.Utc ? message.CreatedAt.ToLocalTime() : message.CreatedAt).Date;
            if (day != lastDay)
            {
                lastDay = day;
                _bodyItems.AddRoot(new PeopleDayItem("day." + day.Ticks, PeopleFormat.DayLabel(message.CreatedAt)));
            }
            bool mine = string.Equals(message.SenderId, self, StringComparison.Ordinal);
            var outgoing = mine ? FindOutgoing(message.Id) : null;
            bool failed = outgoing?.State == SendState.Failed;
            bool sending = outgoing?.State == SendState.Sending;
            bool voice = VoiceMessages.Is(message);
            string? status = failed ? (message.IsItem && !voice ? PeopleLocale.ChatNotSent : PeopleLocale.ChatNotSentRetry).Resolve()
                : i == seenAt ? PeopleLocale.ChatSeen.Resolve()
                : i == newestMine ? (sending ? PeopleLocale.ChatSending : PeopleLocale.ChatSent).Resolve()
                : null;
            string meta = PeopleFormat.ClockTime(message.CreatedAt);
            if (status != null)
                meta = PeopleLocale.StatusPair(meta, status).Resolve();
            if (message.IsInvite)
            {
                _bodyItems.AddRoot(InviteItem(message, mine, meta));
                continue;
            }
            if (voice)
            {
                _bodyItems.AddRoot(VoiceItem(message, mine, meta, sending, failed));
                continue;
            }
            if (message.IsItem)
            {
                bool expired = message.ClaimableUntil is DateTime until && until < DateTime.UtcNow;
                _bodyItems.AddRoot(new PeopleItemMessageItem("msg." + message.Id)
                {
                    Message = message,
                    Mine = mine,
                    Meta = meta,
                    Expired = expired,
                    IsWorld = string.Equals(message.Item!.Kind, Inventory.WorldKind, StringComparison.OrdinalIgnoreCase),
                    Kept = _kept.Contains(message.Id),
                    Sending = sending,
                    Failed = failed,
                });
                continue;
            }
            var (quote, text) = SplitReply(message.Body);
            var (height, bubble) = BubbleSize(text, bubbleMax);
            // a short line still leaves room for its time and status under it
            if (status != null)
                bubble = MathF.Min(bubbleMax, MathF.Max(bubble, MetaWidth(meta)));
            // quote box goes on top, so make room for it. I borrowed 0.47 since that's BubbleSize's width guess. - vix
            if (quote.Length > 0)
            {
                height += PeopleMetrics.ReplyQuoteHeight + PeopleMetrics.ReplyQuoteGap;
                bubble = MathF.Min(bubbleMax, MathF.Max(bubble, quote.Length * DashTheme.FontSmall * 0.47f + PeopleMetrics.BubblePadX * 2f + 16f));
            }
            _bodyItems.AddRoot(new PeopleMessageItem("msg." + message.Id)
            {
                Message = message,
                Mine = mine,
                Text = text,
                Quote = quote,
                Meta = meta,
                Height = height,
                BubbleWidth = bubble,
                Sending = sending,
                Failed = failed,
            });
        }
        AddTypingItem();
    }

    private void AddTypingItem()
    {
        _typingShown = IsTyping(_personId);
        if (_typingShown)
            _bodyItems.AddRoot(new PeopleTypingItem("typing"));
    }

    private static float MetaWidth(string meta)
        => MathF.Max(SeenBubbleMin, meta.Length * (DashTheme.FontLabel - 0.5f) * 0.52f + PeopleMetrics.BubblePadX * 2f + 6f);

    // one short line hugs its text, anything longer takes the full pane share and wraps
    private static (float Height, float Width) BubbleSize(string text, float maxWidth)
    {
        float size = PeopleMetrics.BubbleFont;
        float inner = maxWidth - PeopleMetrics.BubblePadX * 2f;
        int perLine = System.Math.Max(8, (int)(inner / (size * PeopleMetrics.GlyphWidth)));
        int lines = 0;
        int longest = 0;
        foreach (var paragraph in text.Split('\n'))
        {
            lines += System.Math.Max(1, (paragraph.Length + perLine - 1) / perLine);
            longest = System.Math.Max(longest, paragraph.Length);
        }
        float textHeight = lines * size * PeopleMetrics.LineHeight;
        float height = textHeight + PeopleMetrics.BubblePadY * 2f + PeopleMetrics.BubbleMetaHeight + 2f;
        float width = lines > 1 ? maxWidth
            : MathF.Min(maxWidth, MathF.Max(84f, longest * size * 0.47f + PeopleMetrics.BubblePadX * 2f + 8f));
        return (height, width);
    }

    // the newest line stays in view only while the view sits on it, see ScrollFollow
    private float _chatTextScale = 1f;

    private void TickChat()
    {
        if (_chatFollow == null || !_chatVisible || _pane != PaneView.Person || _tab != PersonTab.Chat)
            return;
        if (_chatTextScale != EngineSettings.TextScale)
        {
            _chatTextScale = EngineSettings.TextScale;
            _paneDirty = true;
        }
        _chatFollow.Tick();
    }

    // SPAWNING WHAT WAS SENT
    // fetched by hash like an inventory save, then loaded in front of the user with the same readout. worlds open
    // instead -xlinka
    private bool _spawning;

    private void SpawnFromChat(PeopleItemMessageItem sent)
    {
        var info = sent.Message.Item;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (info == null || sent.Expired || _spawning || world == null)
            return;
        var entry = new InventoryEntry("chat-" + sent.Message.Id, info.Name,
            sent.IsWorld ? InventoryEntryKind.World : InventoryEntryKind.Item, sent.Message.CreatedAt, info.FileBytes, 0,
            sent.IsWorld ? info.WorldMode ?? string.Empty : info.Kind, info.FileHash, info.ThumbnailHash, Inventory.Root, null);

        object? readout = null;
        if (!sent.IsWorld)
        {
            readout = ModelImportIndicator.Show(world, null, SpawnLocale.Spawning, info.Name);
            ModelImportIndicator.Report(new ImportProgress(ImportStage.Fetching, 0.1f), readout);
        }
        _spawning = true;
        var own = World;
        _ = _inventory.FetchToCache(entry).ContinueWith(t =>
        {
            string? path = t.Status == TaskStatus.RanToCompletion ? t.Result.path : null;
            string? problem = t.Status == TaskStatus.RanToCompletion ? t.Result.problem : t.Exception?.GetBaseException().Message;
            own?.RunSynchronously(() =>
            {
                _spawning = false;
                if (IsDestroyed)
                    return;
                if (path == null)
                {
                    RefuseSpawn(problem ?? PeopleLocale.ActionFailed.Resolve(), readout);
                    return;
                }
                if (sent.IsWorld)
                {
                    var opened = Engine.Current?.WorldManager?.OpenSavedWorld(path, info.Name, fromCloudRecord: true);
                    if (opened == null)
                        RefuseSpawn(PeopleLocale.SpawnFailed(info.Name).Resolve(), readout);
                    return;
                }
                var target = Engine.Current?.WorldManager?.FocusedWorld ?? world;
                if (target.IsDestroyed)
                {
                    RefuseSpawn(PeopleLocale.ActionFailed.Resolve(), readout);
                    return;
                }
                if (!target.AllowsItemSpawning
                    || target.DataModelPermissions?.AllowsDomain(target.LocalUser, DataModelPermissionDomain.Spawn) == false)
                {
                    RefuseSpawn(PeopleLocale.SpawnRefused.Resolve(), readout);
                    return;
                }
                // loaded on the targets own update, from this screens world its sync thread can be holding it -xlinka
                target.RunSynchronously(() =>
                {
                    var spawned = target.IsDestroyed ? null : Inventory.LoadItem(target, path, info.Name);
                    if (spawned == null)
                    {
                        own.RunSynchronously(() =>
                        {
                            if (!IsDestroyed)
                                RefuseSpawn(PeopleLocale.SpawnFailed(info.Name).Resolve(), readout);
                        });
                        return;
                    }
                    var root = target.LocalUser?.Root;
                    spawned.GlobalPosition = root?.HeadSlot != null
                        ? root.HeadPosition + root.HeadRotation * (float3.Backward * 1.0f)
                        : new float3(0f, 1f, 0f);
                    InspectorUndo.Record(target, SlotExistenceUndoBatch.Created(target, new[] { spawned }, UndoLocale.SpawnItem));
                    ModelImportIndicator.Follow(readout, spawned, SpawnLocale.InFront, SpawnLocale.Spawned);
                    own.RunSynchronously(() =>
                    {
                        if (IsDestroyed)
                            return;
                        _paneNotice = PeopleLocale.Spawned(info.Name).Resolve();
                        _paneError = null;
                        _paneDirty = true;
                    });
                });
            });
        });
    }

    // KEEPING WHAT WAS SENT
    // into the inventory's open folder like any save, so it outlives the chat's 30 days -xlinka
    private readonly HashSet<string> _kept = new(StringComparer.Ordinal);
    private bool _keeping;

    private void KeepFromChat(PeopleItemMessageItem sent)
    {
        var info = sent.Message.Item;
        if (info == null || sent.Mine || sent.Expired || _keeping || _kept.Contains(sent.Message.Id))
            return;
        var entry = new InventoryEntry("chat-" + sent.Message.Id, info.Name,
            sent.IsWorld ? InventoryEntryKind.World : InventoryEntryKind.Item, sent.Message.CreatedAt, info.FileBytes, 0,
            sent.IsWorld ? info.WorldMode ?? string.Empty : info.Kind, info.FileHash, info.ThumbnailHash, Inventory.Root, null);
        _keeping = true;
        string id = sent.Message.Id;
        var own = World;
        _ = _inventory.KeepSentHere(entry).ContinueWith(t =>
        {
            bool ok = t.Status == TaskStatus.RanToCompletion && t.Result.Ok;
            string? why = t.Status == TaskStatus.RanToCompletion ? t.Result.Message : t.Exception?.GetBaseException().Message;
            own?.RunSynchronously(() =>
            {
                _keeping = false;
                if (IsDestroyed)
                    return;
                if (ok)
                {
                    _kept.Add(id);
                    _paneNotice = PeopleLocale.KeptNotice(info.Name).Resolve();
                    _paneError = null;
                }
                else
                {
                    _paneError = string.IsNullOrWhiteSpace(why) ? PeopleLocale.ActionFailed.Resolve() : why;
                    _paneNotice = null;
                }
                _paneDirty = true;
            });
        });
    }

    private void RefuseSpawn(string why, object? readout)
    {
        _paneError = why;
        _paneNotice = null;
        _paneDirty = true;
        if (readout != null)
            ModelImportIndicator.Fail(LocaleText.Plain(why), readout);
    }
}
