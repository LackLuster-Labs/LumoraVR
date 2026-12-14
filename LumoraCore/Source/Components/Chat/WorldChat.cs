// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Chat;

// number chat rows so multiple lines in one batch survive
// send on the target worlds update and prioritise user posts over world posts - xlinka
[ComponentCategory("Hidden")]
public sealed class WorldChat : Component
{
    public const string SlotName = "World Chat";

    public const int HistoryDepth = 100;

    // seconds between two lines on the local record
    public const double SendInterval = 0.5;

    public const int MaxPending = ChatText.LogDepth;

    // typing a graph or an OSC program turned on lapses after this without another on, nothing promises to send the off
    public const double HeldTypingSeconds = 10.0;

    private static readonly ConditionalWeakTable<World, WorldChat> Instances = new();

    private sealed class Peer
    {
        public string? Log;
        public int LastSeq;
        public bool Baselined;
        public ulong SeenAt;
        public WorldChatLine? Latest;
    }

    private readonly List<WorldChatLine> _history = new();
    private readonly Dictionary<User, Peer> _peers = new();
    private readonly List<User> _users = new();
    private readonly List<User> _gone = new();
    private readonly List<(int Seq, string Text, bool World)> _parsed = new();
    private readonly List<(int Seq, string Text, bool World)> _mine = new();
    private readonly Queue<string> _outbox = new();
    private readonly Queue<string> _worldOutbox = new();
    private int _sentSeq = -1;
    private double _nextSendAt;
    private int _typingWanted = -1;
    private int _heldWanted = -1;
    private bool _boxTyping;
    private bool _heldOn;
    private double _heldUntil;

    public static readonly color WorldInk = DashTheme.IconTeal;

    public IReadOnlyList<WorldChatLine> History => _history;

    // every line as it joins the history, world thread
    public event System.Action<WorldChatLine>? LineAdded;

    // the local users own line as it goes out whatever sent it, on the thread of the world it went out in
    public static event System.Action<World, string>? LocalLineSent;

    public int Version { get; private set; }

    public int Pending
    {
        get
        {
            lock (_outbox)
                return _outbox.Count;
        }
    }

    // call from that worlds own update, anywhere else use Find and have the world run this
    public static WorldChat? For(World? world)
    {
        var found = Find(world);
        if (found != null)
            return found;

        var root = world?.RootSlot;
        if (world == null || root == null || root.IsDestroyed || world.IsUserspace || world.IsDestroyed)
            return null;

        // find by component never name alone, a world slot with that name is user content
        // a local slot under the synced root is filed with its local children not regular children
        WorldChat? chat = null;
        foreach (var child in root.LocalChildren)
        {
            if (child.GetComponent<WorldChat>() is { IsDestroyed: false } existing)
            {
                chat = existing;
                break;
            }
        }
        if (chat == null)
        {
            var slot = root.AddLocalSlot(SlotName);
            slot.Persistent.Value = false;
            slot.GetOrAttachComponent<ImmutableComponent>();
            chat = slot.AttachComponent<WorldChat>();
        }
        Instances.AddOrUpdate(world, chat);
        return chat;
    }

    public static WorldChat? Find(World? world)
    {
        if (world == null || !Instances.TryGetValue(world, out var chat))
            return null;
        return chat.IsDestroyed ? null : chat;
    }

    public static color InkOf(User? user)
    {
        if (user == null || user.IsDestroyed || user.IsGuest)
            return NameplateTheme.GuestInk;
        var ink = user.NameColor.Value;
        return ink.a > 0f ? ink : color.White;
    }

    // cleans and queues the line, false when nothings left of it or the queue is full
    public bool TrySend(string? raw)
    {
        string text = ChatText.Clean(raw);
        if (text.Length == 0)
            return false;
        lock (_outbox)
        {
            if (_outbox.Count >= MaxPending)
                return false;
            _outbox.Enqueue(text);
        }
        return true;
    }

    // same cleaning and cap as a typed line but its own queue, a chatty world cant crowd out the local user
    public bool TryPostAsWorld(string? raw)
    {
        string text = ChatText.Clean(raw);
        if (text.Length == 0)
            return false;
        lock (_outbox)
        {
            if (_worldOutbox.Count >= MaxPending)
                return false;
            _worldOutbox.Enqueue(text);
        }
        return true;
    }

    // the chat box, held as given
    public void SetTyping(bool typing) => System.Threading.Volatile.Write(ref _typingWanted, typing ? 1 : 0);

    // graphs and OSC, an on lasts HeldTypingSeconds or until the next line goes out
    public void HoldTyping(bool typing) => System.Threading.Volatile.Write(ref _heldWanted, typing ? 1 : 0);

    public WorldChatLine? LatestFor(User? user)
        => user != null && _peers.TryGetValue(user, out var peer) ? peer.Latest : null;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World == null || World.IsDestroyed)
            return;
        Instances.AddOrUpdate(World, this);
        Flush();
        Receive();
    }

    public override void OnDestroy()
    {
        if (World != null && Instances.TryGetValue(World, out var chat) && ReferenceEquals(chat, this))
            Instances.Remove(World);
        base.OnDestroy();
    }

    // SENDING

    private void Flush()
    {
        var user = World.LocalUser;
        if (user == null || user.IsDestroyed)
            return;

        double now = World.Time.TotalTime;
        int typing = System.Threading.Interlocked.Exchange(ref _typingWanted, -1);
        int held = System.Threading.Interlocked.Exchange(ref _heldWanted, -1);
        bool asked = typing >= 0 || held >= 0;
        if (typing >= 0)
            _boxTyping = typing == 1;
        if (held == 1)
        {
            _heldOn = true;
            _heldUntil = now + HeldTypingSeconds;
        }
        else if (_heldOn && (held == 0 || now >= _heldUntil))
        {
            _heldOn = false;
            asked = true;
        }
        if (asked && user.ChatTyping.Value != (_boxTyping || _heldOn))
            user.ChatTyping.Value = _boxTyping || _heldOn;

        if (now < _nextSendAt)
            return;
        string? text;
        bool world = false;
        lock (_outbox)
        {
            if (!_outbox.TryDequeue(out text))
            {
                if (!_worldOutbox.TryDequeue(out text))
                    return;
                world = true;
            }
        }
        Write(user, text, world);
        _nextSendAt = now + SendInterval;
    }

    private void Write(User user, string text, bool world)
    {
        if (_sentSeq < 0)
        {
            _sentSeq = ChatText.Parse(user.ChatLog.Value, _mine);
        }
        _sentSeq++;
        _mine.Add((_sentSeq, text, world));
        while (_mine.Count > ChatText.LogDepth)
            _mine.RemoveAt(0);
        user.ChatLog.Value = ChatText.Pack(_mine);
        if (world)
            return;
        if (_heldOn)
        {
            _heldOn = false;
            if (!_boxTyping && user.ChatTyping.Value)
                user.ChatTyping.Value = false;
        }
        LocalLineSent?.Invoke(World, text);
    }

    // RECEIVING

    private void Receive()
    {
        ulong frame = World.Time.UpdateIndex;
        World.GetAllUsers(_users);
        for (int i = 0; i < _users.Count; i++)
        {
            var user = _users[i];
            if (user == null || user.IsDestroyed)
                continue;
            if (!_peers.TryGetValue(user, out var peer))
            {
                peer = new Peer();
                _peers[user] = peer;
            }
            peer.SeenAt = frame;

            string log = user.ChatLog.Value ?? string.Empty;
            if (peer.Baselined && (ReferenceEquals(log, peer.Log) || string.Equals(log, peer.Log, System.StringComparison.Ordinal)))
                continue;

            if (!peer.Baselined)
            {
                // unarrived record reads empty, the full one landing would replay lines as new
                // a remote record counts once the hosts figures for that user are in
                if (!user.IsLocal && user.AllocationIDEnd.Value == 0)
                    continue;
                peer.Baselined = true;
                peer.Log = log;
                peer.LastSeq = ChatText.Parse(log, _parsed);
                continue;
            }

            peer.Log = log;
            int highest = ChatText.Parse(log, _parsed);
            if (highest <= peer.LastSeq)
            {
                peer.LastSeq = highest;
                continue;
            }
            for (int j = 0; j < _parsed.Count; j++)
            {
                var (seq, text, world) = _parsed[j];
                if (seq > peer.LastSeq && text.Length > 0)
                    Append(user, peer, seq, text, world);
            }
            peer.LastSeq = highest;
        }

        _gone.Clear();
        foreach (var pair in _peers)
        {
            if (pair.Value.SeenAt != frame)
                _gone.Add(pair.Key);
        }
        for (int i = 0; i < _gone.Count; i++)
            _peers.Remove(_gone[i]);
        _gone.Clear();
    }

    // a world line has no user and no bubble, the machine that carried it is only kept for blocking
    private void Append(User user, Peer peer, int seq, string text, bool world)
    {
        string account = user.AccountId.Value ?? string.Empty;
        WorldChatLine line;
        if (world)
        {
            line = new WorldChatLine(null, string.Empty, ChatText.CleanName(ChatLocale.World.Resolve()), WorldInk, text, seq, World.Time.TotalTime,
                false, true, account, user.IsLocal, System.DateTime.UtcNow);
        }
        else
        {
            string name = user.UserName.Value;
            if (string.IsNullOrWhiteSpace(name))
                name = "User";
            line = new WorldChatLine(user, account, ChatText.CleanName(name), InkOf(user), text, seq, World.Time.TotalTime,
                user.IsLocal, false, account, user.IsLocal, System.DateTime.UtcNow);
            peer.Latest = line;
        }
        _history.Add(line);
        if (_history.Count > HistoryDepth)
            _history.RemoveRange(0, _history.Count - HistoryDepth);
        Version++;
        LineAdded?.Invoke(line);
    }
}
