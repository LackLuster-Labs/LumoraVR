// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Casting;
using Lumora.Core.Components.Utility;
using Lumora.Core.Desktop;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Casting;

// One local share at a time. The cast retains its termination reason for the dash.
public static class ScreenCastShare
{
    public const string StreamGroup = "ScreenCast";

    // metres in front of the eyes, a screen wants a bit more room than a panel
    private const float SpawnDistance = 1.2f;

    public static readonly LocaleText RoleRefused = "ScreenCast.Problem.Role".AsLocale("Your role in this session can't share screens.");
    private static readonly LocaleText NeedSession = "ScreenCast.Problem.Session".AsLocale("Join or host a session to share your screen.");
    private static readonly LocaleText NoCapture = "ScreenCast.Problem.Capture".AsLocale("Screen capture isn't available here.");
    private static readonly LocaleText Checking = "ScreenCast.Problem.Checking".AsLocale("Checking the video libraries...");
    public static readonly LocaleText AwayEnded = "ScreenCast.Ended.Away".AsLocale("The share stopped when you went to another world.");

    private static ScreenCast? _active;
    private static string _displayKey = string.Empty;
    private static string _worldName = string.Empty;

    public static ScreenCast? Active => _active is { IsDestroyed: false } cast ? cast : null;

    public static bool IsSharing => Active != null;

    // DesktopDisplay.Key of the monitor going out
    public static string DisplayKey => IsSharing ? _displayKey : string.Empty;

    public static string WorldName => IsSharing ? _worldName : string.Empty;

    // why the last share ended on its own, cleared by the next start
    public static LocaleText Ended { get; private set; } = LocaleText.Empty;

    // what stops a share into this world right now, Empty when nothing does
    public static LocaleText Refusal(World? world)
    {
        if (!DesktopPlatform.IsSupported || DesktopPlatform.Backend == null)
            return NoCapture;
        if (world == null || world.IsDestroyed || world.Session == null || world.Session.IsDisposed || world.LocalUser == null)
            return NeedSession;
        if (!ScreenCastStream.MaySend(world, world.LocalUser))
            return RoleRefused;
        if (!ScreenCastCodecs.IsLoaded)
        {
            ScreenCastCodecs.LoadInBackground();
            return ScreenCastCodecs.Failed ? ScreenCastCodecs.Problem : Checking;
        }
        return LocaleText.Empty;
    }

    // ANY THREAD, the spawn runs on that world's own update
    public static void Start(World world, DesktopDisplay display, ScreenCastQuality quality)
    {
        if (world == null || display == null)
            return;
        world.RunSynchronously(() =>
        {
            var refused = Refusal(world);
            if (!refused.IsEmpty)
            {
                Ended = refused;
                return;
            }
            // the old one goes first, here and now when it lives in this world
            var previous = Active;
            if (previous != null && ReferenceEquals(previous.World, world))
                previous.Stop();
            else if (previous != null)
                Stop();
            Ended = LocaleText.Empty;
            var cast = Spawn(world, display, quality);
            if (cast == null)
                return;
            _active = cast;
            _displayKey = display.Key;
            _worldName = world.WorldName?.Value ?? string.Empty;
            LumoraLogger.Log($"ScreenCast: sharing {display.Name} into {_worldName} at {ScreenCastPreset.Label(quality)}");
        });
    }

    // ANY THREAD
    public static void Stop()
    {
        var cast = Active;
        if (cast == null)
            return;
        var world = cast.World;
        if (world == null || world.IsDestroyed)
        {
            Forget(cast);
            return;
        }
        world.RunSynchronously(() => cast.Stop());
    }

    internal static void Forget(ScreenCast cast)
    {
        if (!ReferenceEquals(_active, cast))
            return;
        _active = null;
    }

    internal static void NoteEnded(ScreenCast cast, in LocaleText reason)
    {
        if (ReferenceEquals(_active, cast) && !reason.IsEmpty)
            Ended = reason;
    }

    // WORLD THREAD. a share stopped by going away starts again on the same screen with a fresh stream, a viewer's
    // receiver never has to pick up a sender that began over. Empty when it went, else why not
    internal static LocaleText Again(ScreenCast cast)
    {
        var world = cast.World;
        var display = cast.Display;
        var user = world?.LocalUser;
        if (world == null || user == null || display == null || cast.Slot is not { IsDestroyed: false })
            return NoCapture;
        var refused = Refusal(world);
        if (!refused.IsEmpty)
            return refused;
        var previous = Active;
        if (previous != null && !ReferenceEquals(previous, cast))
        {
            if (ReferenceEquals(previous.World, world))
                previous.Stop();
            else
                Stop();
        }
        var stream = NewStream(user);
        if (!stream.StartSending(new DesktopCastInput(display), cast.Quality))
        {
            user.RemoveStream(stream);
            return NoCapture;
        }
        var old = cast.Stream.Target;
        if (cast.Texture.Target is { IsDestroyed: false } texture)
            texture.Stream.Target = stream;
        cast.Stream.Target = stream;
        if (old != null && !old.IsDestroyed)
        {
            old.StopSending();
            user.RemoveStream(old);
        }
        Ended = LocaleText.Empty;
        _active = cast;
        _displayKey = display.Key;
        _worldName = world.WorldName?.Value ?? string.Empty;
        LumoraLogger.Log($"ScreenCast: sharing {display.Name} again into {_worldName}");
        return LocaleText.Empty;
    }

    private static ScreenCastStream NewStream(User user)
    {
        var stream = user.AddStream<ScreenCastStream>();
        stream.Name = "ScreenCast." + Guid.NewGuid().ToString("N").Substring(0, 8);
        stream.Group = StreamGroup;
        return stream;
    }

    private static ScreenCast? Spawn(World world, DesktopDisplay display, ScreenCastQuality quality)
    {
        var user = world.LocalUser;
        if (user == null || world.RootSlot == null)
            return null;
        var stream = NewStream(user);

        using var own = world.EnterSpawnAllocation();
        var slot = world.RootSlot.AddSlot("Screen Cast");
        slot.Persistent.Value = false;
        if (InspectorSpawnPose.TryInFront(world, SpawnDistance, out var position, out var rotation, slot))
        {
            slot.GlobalPosition = position;
            slot.GlobalRotation = rotation;
        }
        InspectorSpawnPose.SetScale(slot, world, 1f);
        slot.AttachComponent<DestroyWhenUserLeaves>().TargetUser.Target = user;
        slot.GetOrAttachComponent<ObjectRoot>().ObjectName.Value = $"{user.UserName.Value} - Screen";
        var grab = slot.GetOrAttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;

        var texture = slot.AttachComponent<ScreenCastTexture>();
        texture.Stream.Target = stream;
        var cast = slot.AttachComponent<ScreenCast>();
        cast.Stream.Target = stream;
        cast.Texture.Target = texture;
        cast.Display = display;
        cast.Quality = quality;

        if (!stream.StartSending(new DesktopCastInput(display), quality))
        {
            slot.Destroy();
            user.RemoveStream(stream);
            return null;
        }
        return cast;
    }
}
