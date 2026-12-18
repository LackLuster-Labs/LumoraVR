// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.IO;
using Lumora.Core.Desktop;
using Lumora.Core.Management;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Casting;

namespace Lumora.Core.Networking.Streams;

// screen payload bypasses stream updates through the raw router whose host gate enforces sharing permission - xlinka
public sealed class ScreenCastStream : Stream, IRawFrameSink
{
    public readonly Sync<int> Width = new();
    public readonly Sync<int> Height = new();
    public readonly Sync<int> FrameRate = new();
    public readonly Sync<bool> Paused = new();
    // the owner went to another world and the sender went with it. only a fresh stream shares again
    public readonly Sync<bool> Away = new();

    private ScreenCastSender? _sender;
    private ScreenCastReceiver? _receiver;
    private Lumora.Core.Networking.Session.Session? _session;
    private IRawFrameSink? _registered;
    private ushort _reportSequence;
    private bool _worldLoaded;
    // seconds the world has stayed loaded and settled. between two chunks of a big arrival it reads settled for a
    // moment, a viewer let back in then got the picture on top of its download
    private const float LoadedFor = 1f;
    private float _settledFor;
    private float _runningFor;
    // HOST. viewers still loading the world in get none of the picture till a viewer's own reports say it is in.
    // behind the join screen it only filled the one link that viewer was loading through -xlinka
    private readonly ConcurrentDictionary<ulong, byte> _loadingViewers = new();

    public override bool HasValidData => true;

    public override uint Period => 0;

    public override uint Phase => 0;

    public override bool IsExplicitUpdatePoint(ulong timePoint) => false;

    public override void Encode(BinaryWriter writer)
    {
    }

    public override void Decode(BinaryReader reader, StreamMessage message)
    {
    }

    public ScreenCastSender? Sender => _sender;

    public ScreenCastReceiver? Receiver => _receiver;

    // what this machine shows, the outgoing picture on the owner's
    public IDesktopFrameSource? Picture => IsLocal ? _sender?.Preview : _receiver?.Picture;

    public bool HasPicture => IsLocal ? _sender?.Preview.HasPicture == true : _receiver?.Picture.HasPicture == true;

    // OWNER, world thread. one sender for the stream's life, the input is the sender's to dispose
    public bool StartSending(IScreenCastInput input, ScreenCastQuality quality)
    {
        if (!IsLocal || _sender != null || World == null)
        {
            input.Dispose();
            return false;
        }
        var preset = ScreenCastPreset.For(quality);
        FrameRate.Value = preset.FrameRate;
        _sender = new ScreenCastSender(input, quality, SendPiece);
        _sender.Paused = Paused.Value;
        return true;
    }

    // the stream stays till its owner removes it, the sender is gone for good
    public void StopSending()
    {
        _sender?.Dispose();
        _sender = null;
    }

    // OWNER. the capture and the encoder go now, nothing more leaves this machine on this stream
    public void GoAway()
    {
        StopSending();
        if (IsLocal && !Away.Value)
            Away.Value = true;
    }

    public void SetPaused(bool paused)
    {
        if (!IsLocal)
            return;
        Paused.Value = paused;
        if (_sender != null)
            _sender.Paused = paused;
    }

    // SEND THREAD
    private bool SendPiece(ushort sequence, ReadOnlySpan<byte> payload)
        => _session is { IsDisposed: false } session && session.SendRawFrame(this, sequence, payload);

    // RECEIVER DECODE WORKER
    private bool SendReport(ReadOnlySpan<byte> payload)
        => _session is { IsDisposed: false } session && session.SendRawFrameToOwner(this, _reportSequence++, payload);

    // NETWORK DECODE THREAD, whichever side this machine is on
    public void OnRawFrame(ulong fromUser, ushort sequence, ReadOnlySpan<byte> payload)
    {
        if (IsLocal)
            _sender?.OnRawFrame(fromUser, sequence, payload);
        else
            _receiver?.OnRawFrame(fromUser, sequence, payload);
    }

    // host network-decode thread reads loading state from viewer reports - xlinka
    public void OnPassing(ulong fromUser, ReadOnlySpan<byte> payload)
    {
        if (!ScreenCastWire.TryReadReport(payload, out var report))
            return;
        if (report.Loading)
            _loadingViewers[fromUser] = 0;
        else
            _loadingViewers.TryRemove(fromUser, out _);
    }

    public bool Wants(ulong user) => _loadingViewers.IsEmpty || !_loadingViewers.ContainsKey(user);

    // WORLD THREAD, every frame the stream is active
    public override void Update()
    {
        base.Update();
        var world = World;
        var session = world?.Session;
        if (world == null || Owner == null)
            return;
        if (!ReferenceEquals(session, _session))
        {
            Unregister();
            _session = session;
        }
        // the session ended under the share, nothing out there to see it, the capture and the encoder go now
        if (session == null || session.IsDisposed)
        {
            StopSending();
            return;
        }

        if (IsLocal)
        {
            var sender = _sender;
            if (sender != null)
            {
                if (sender.Width > 0 && Width.Value != sender.Width)
                    Width.Value = sender.Width;
                if (sender.Height > 0 && Height.Value != sender.Height)
                    Height.Value = sender.Height;
                // a guest's share reaches the host first, the sender keeps the host's own report out of its rate
                if (!world.IsAuthority && sender.HostViewer == 0)
                    sender.HostViewer = FindHost(world);
            }
        }
        else
        {
            _receiver ??= new ScreenCastReceiver(SendReport);
            _receiver.FrameRate = FrameRate.Value > 0 ? FrameRate.Value : 30;
            // settled stays true after joining. Later spawns must not restart it.
            // shared uploads can prevent an idle signal forever, so honor the world manager's settle timeout - xlinka
            if (!_worldLoaded)
            {
                float delta = world.Time?.Delta ?? 0f;
                _runningFor = world.IsLoading ? 0f : _runningFor + delta;
                _settledFor = world.IsLoading || world.IsSettling ? 0f : _settledFor + delta;
                _worldLoaded = _settledFor >= LoadedFor || _runningFor >= WorldManager.SettleTimeoutSeconds;
            }
            _receiver.Loading = !_worldLoaded;
        }

        bool open = !world.IsAuthority || IsLocal || MaySend(world, Owner);
        if (_registered == null || !session.RawFrames.IsRegistered(this, this))
        {
            session.RawFrames.Register(this, this, open);
            _registered = this;
        }
        else if (world.IsAuthority)
        {
            session.RawFrames.SetOpen(this, open);
        }
    }

    private readonly System.Collections.Generic.List<User> _users = new();

    private ulong FindHost(World world)
    {
        world.GetAllUsers(_users);
        ulong host = 0;
        foreach (var user in _users)
        {
            if (user.IsHost)
                host = (ulong)user.ReferenceID;
        }
        _users.Clear();
        return host;
    }

    // the host's say, read off its role config
    public static bool MaySend(World world, User? user)
        => user != null && world.DataModelPermissions?.AllowsFeature(user, DataModelPermissionFeature.ShareScreen) != false;

    private void Unregister()
    {
        if (_registered != null)
            _session?.RawFrames.Unregister(this, _registered);
        _registered = null;
    }

    protected override void OnInit()
    {
        base.OnInit();
        FrameRate.Value = 30;
    }

    public override void Dispose()
    {
        Unregister();
        _sender?.Dispose();
        _sender = null;
        _receiver?.Dispose();
        _receiver = null;
        _session = null;
        base.Dispose();
    }
}
