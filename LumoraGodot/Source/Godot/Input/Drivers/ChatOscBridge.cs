// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Threading;
using Lumora.Core;
using Lumora.Core.Components.Chat;
using Lumora.Core.Input;
using Lumora.Core.Networking.Osc;
using Lumora.Core.Networking.Udp;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// local-machine OSC only because packets can send chat as the user - xlinka
// input /lumora/chat/input text [send], /lumora/chat/typing bool, output /lumora/chat/sent text - xlinka
// focused world only through its chat queue, no listener while disabled - xlinka
public sealed class ChatOscBridge : IInputDriver
{
    public const string InputAddress = "/lumora/chat/input";
    public const string TypingAddress = "/lumora/chat/typing";
    public const string SentAddress = "/lumora/chat/sent";

    private const float RetrySeconds = 5f;

    // a program spamming the port fills this and the rest gets dropped, chat only takes 4 waiting anyway
    private const int MaxWaiting = 64;

    private readonly record struct Arrival(bool Typing, string? Text, bool Flag);

    private readonly ConcurrentQueue<Arrival> _arrived = new();
    private int _waiting;
    private OscListener? _listener;
    private UdpSender? _sender;
    private int _port;
    private int _replyPort;
    private float _retry;
    private float _replyRetry;
    private bool _toldTaken;
    private bool _toldReply;
    private bool _toldFull;
    private volatile bool _on;

    public static bool ShouldRegister() => !OperatingSystem.IsAndroid();

    public int UpdateOrder => 100;

    public bool IsListening => _listener != null;

    public void RegisterInputs(InputInterface inputInterface)
    {
        WorldChat.LocalLineSent += Sent;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
    }

    public void UpdateInputs(float deltaTime)
    {
        if (!EngineSettings.ChatOsc)
        {
            if (_on)
            {
                Shutdown();
                LumoraLogger.Log("Chat OSC: off in settings, not listening");
            }
            return;
        }
        _on = true;
        KeepListening(deltaTime);
        KeepReplying(deltaTime);
        Deliver();
    }

    public void Shutdown()
    {
        _on = false;
        _listener?.Close();
        _listener = null;
        Interlocked.Exchange(ref _sender, null)?.Dispose();
        _port = 0;
        _replyPort = 0;
        _retry = 0f;
        _replyRetry = 0f;
        _toldTaken = false;
        _toldReply = false;
        while (_arrived.TryDequeue(out _))
            Interlocked.Decrement(ref _waiting);
    }

    // port change opens the new one at once, whether the old one was bound or still retrying
    private void KeepListening(float deltaTime)
    {
        int port = EngineSettings.ChatOscPort;
        if (port != _port)
        {
            _port = port;
            _listener?.Close();
            _listener = null;
            _retry = 0f;
            _toldTaken = false;
        }
        if (_listener != null)
            return;
        _retry -= deltaTime;
        if (_retry > 0f)
            return;
        _retry = RetrySeconds;
        var listener = new OscListener("Chat OSC", port, Heard, localNetwork: false);
        if (listener.TryStart(out var error))
        {
            _listener = listener;
            LumoraLogger.Log($"Chat OSC: listening on port {port}, this machine only");
        }
        else if (!_toldTaken)
        {
            _toldTaken = true;
            LumoraLogger.Log($"Chat OSC: {error}; asking again until it is free");
        }
    }

    private void KeepReplying(float deltaTime)
    {
        int reply = EngineSettings.ChatOscReplyPort;
        if (reply != _replyPort)
        {
            _replyPort = reply;
            Interlocked.Exchange(ref _sender, null)?.Dispose();
            _replyRetry = 0f;
            _toldReply = false;
        }
        if (_sender != null)
            return;
        _replyRetry -= deltaTime;
        if (_replyRetry > 0f)
            return;
        _replyRetry = RetrySeconds;
        var sender = UdpSender.Open(new IPEndPoint(IPAddress.Loopback, reply), 0, allowBroadcast: false, out var error);
        Volatile.Write(ref _sender, sender);
        if (sender == null && !_toldReply)
        {
            _toldReply = true;
            LumoraLogger.Log($"Chat OSC: cant send your lines to port {reply}, {error}");
        }
    }

    // receive thread. a send flag is a second argument, numbers and bools both count, none means send
    private void Heard(string address, ReadOnlySpan<float> values, ReadOnlySpan<string> texts)
    {
        Arrival arrival;
        if (address == InputAddress && texts.Length > 0)
            arrival = new Arrival(false, texts[0], values.Length == 0 || values[0] != 0f);
        else if (address == TypingAddress && values.Length > 0)
            arrival = new Arrival(true, null, values[0] != 0f);
        else
            return;
        if (Interlocked.Increment(ref _waiting) > MaxWaiting)
        {
            Interlocked.Decrement(ref _waiting);
            return;
        }
        _arrived.Enqueue(arrival);
    }

    private void Deliver()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        bool usable = world != null && !world.IsDestroyed && !world.IsUserspace && world.LocalUser != null;
        while (_arrived.TryDequeue(out var arrival))
        {
            Interlocked.Decrement(ref _waiting);
            if (!arrival.Typing && !arrival.Flag)
            {
                Draft(arrival.Text);
                continue;
            }
            if (!usable)
                continue;
            var target = world!;
            if (arrival.Typing)
            {
                bool typing = arrival.Flag;
                target.RunSynchronously(() => WorldChat.For(target)?.HoldTyping(typing));
                continue;
            }
            string? text = arrival.Text;
            target.RunSynchronously(() =>
            {
                if (WorldChat.For(target)?.TrySend(text) == false && !_toldFull)
                {
                    _toldFull = true;
                    LumoraLogger.Log("Chat OSC: a line was dropped, empty once cleaned or chat already has lines waiting");
                }
            });
        }
    }

    // send false only fills the desktop box, it holds text shut or open. in VR it waits there for the next desktop open
    private static void Draft(string? text)
    {
        var box = DesktopChatBox.LocalInstance;
        if (box == null || box.IsDestroyed || box.World is not { IsDestroyed: false } space)
            return;
        space.RunSynchronously(() =>
        {
            if (!box.IsDestroyed)
                box.SetDraft(text);
        });
    }

    // world thread of the world the line went out in. only the focused one, a world in the background is out of
    // earshot and nobody wants their tts reading lines from it
    private void Sent(World world, string text)
    {
        if (!_on || Volatile.Read(ref _sender) is not { } sender)
            return;
        if (!ReferenceEquals(world, Engine.Current?.WorldManager?.FocusedWorld))
            return;
        sender.TrySend(new OscMessage(SentAddress, OscArgument.String(text)).ToBytes());
    }
}
