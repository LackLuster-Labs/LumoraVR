// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Scripting;

internal static class ScriptSounds
{
    // Speed is a multiple of the clip's rate, pitch moves with it. PlayOnce checks every number for NaN. MaxScale 0 =
    // no upper limit
    public readonly record struct Sound(float Volume, float Speed, float SpatialBlend, float Doppler, float MinDistance,
        float MaxDistance, int Priority, AudioRolloffCurve Rolloff = AudioRolloffCurve.LogarithmicFadeOff,
        AudioMixGroup Group = AudioMixGroup.Effects, AudioRangeSpace Space = AudioRangeSpace.Local,
        float MinScale = 0f, float MaxScale = 0f, bool IgnoreEffects = false, bool Global = false);

    // metres in world space, under a scaled object a local reach would shrink with it
    public const float DefaultReach = 500f;

    // one shot forms by sig, the Old ones measure point from where the sound goes and the rest take a world point
    public const string OldShortForm = "audioclip,float3,float,float,float,float,float,float,int";
    public const string OldLongForm = "audioclip,float3,float,float,float,float,float,float,int,audioRolloffCurve,audioTypeGroup,audioDistanceSpace,float,float,bool,bool,slot";
    public const string ShortForm = "audioclip,slot,float3,float,float,float,float,float,float,int";
    public const string LongForm = "audioclip,slot,float3,float,float,float,float,float,float,int,audioRolloffCurve,audioMixGroup,audioRangeSpace,float,float,bool,bool,bool";

    // unwired parent uses the graphs object and legacy points remain parent-local
    // worldPoint uses world coordinates and localOnly suppresses replication - xlinka
    public static Slot? PlayOnce(ScriptContext ctx, IAssetProvider<AudioClip>? clip, float3 point, in Sound sound,
        Slot? parent = null, bool parentWired = false, bool localOnly = false, bool worldPoint = false)
    {
        var slot = TryPlay(ctx, clip, point, sound, parent, parentWired, localOnly, out var why, worldPoint);
        if (slot == null)
            ctx.Fail(why ?? "the sound did not play");
        return slot;
    }

    // refusals come back as the reason and never throw, so a node can fail with it or output it
    public static Slot? TryPlay(ScriptContext ctx, IAssetProvider<AudioClip>? clip, float3 point, in Sound sound,
        Slot? parent, bool parentWired, bool localOnly, out string? why, bool worldPoint = false)
    {
        why = null;
        if (clip is not Component provider)
            return Refuse("no clip", out why);
        if (provider.IsDestroyed)
            return Refuse("the clip is gone", out why);
        if (Unreached(ctx, provider.Slot, "clip's slot") is { } lost)
            return Refuse(lost, out why);
        if (clip is IUrlAssetProvider { LoadFailure: { } failure })
            return Refuse("the clip does not load: " + failure, out why);
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z))
            return Refuse("point is not a finite number", out why);
        if (Check(sound) is { } bad)
            return Refuse(bad, out why);

        var world = ctx.World;
        Slot under;
        bool atGlobal;
        if (parentWired)
        {
            if (Unreached(ctx, parent, "parent") is { } gone)
                return Refuse(gone, out why);
            if (ScriptWrites.AnotherPersons(ctx, parent!))
                return Refuse("a sound plays outside anyone else's body", out why);
            under = parent!;
            atGlobal = under.IsRootSlot;
        }
        else if (ctx.Self is { } self && ScriptReads.Visible(ctx, self) && !self.IsRootSlot)
        {
            if (ScriptWrites.AnotherPersons(ctx, self))
            {
                // nodes inside another user's body never parent anything under it
                // the sound stays where it would have played
                under = world.RootSlot;
                if (!worldPoint)
                    point = self.LocalPointToGlobal(point);
            }
            else
            {
                under = self;
            }
            atGlobal = under.IsRootSlot;
        }
        else
        {
            under = world.RootSlot;
            atGlobal = true;
        }

        if (!localOnly && !world.IsLocalAllocationReady)
            return Refuse("this machine has not finished joining", out why);

        ctx.ReserveMade(1);
        Slot? slot = null;
        try
        {
            long started = Stopwatch.GetTimestamp();
            var paused = GC.GetTotalPauseDuration();
            slot = localOnly ? under.AddLocalSlot("One Shot") : under.AddSlot("One Shot");
            long attached = Stopwatch.GetTimestamp();
            Build(slot, clip, point, sound, atGlobal || worldPoint);
            var elapsed = Stopwatch.GetElapsedTime(started);
            if (elapsed.TotalMilliseconds >= 20)
            {
                double slotMs = Stopwatch.GetElapsedTime(started, attached).TotalMilliseconds;
                double gcMs = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
                Logging.Logger.Warn($"Play One Shot took {elapsed.TotalMilliseconds:0.0} ms (slot {slotMs:0.0}, player and output {elapsed.TotalMilliseconds - slotMs:0.0}, GC paused {gcMs:0.0})");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            if (slot is { IsDestroyed: false })
                slot.Destroy();
            return Refuse(ex.Message, out why);
        }
        ctx.Made(1);
        return slot;
    }

    private static Slot? Refuse(string reason, out string? why)
    {
        why = reason;
        return null;
    }

    private static string? Unreached(ScriptContext ctx, Slot? slot, string what)
    {
        if (ScriptReads.Visible(ctx, slot))
            return null;
        return slot == null ? $"no {what}"
            : slot.IsDestroyed ? $"the {what} is gone"
            : !ReferenceEquals(slot.World, ctx.World) ? $"the {what} is in another world"
            : $"{ScriptReads.Named(slot)} is only on one machine";
    }

    private static string? Check(in Sound sound)
        => Finite(sound.Volume, "volume") ?? Finite(sound.Speed, "speed") ?? Finite(sound.SpatialBlend, "spatial blend")
            ?? Finite(sound.Doppler, "doppler") ?? Finite(sound.MinDistance, "min distance") ?? Finite(sound.MaxDistance, "max distance")
            ?? Finite(sound.MinScale, "min scale") ?? Finite(sound.MaxScale, "max scale");

    private static string? Finite(float value, string name)
        => float.IsFinite(value) ? null : $"{name} is not a finite number";

    private static void Build(Slot slot, IAssetProvider<AudioClip> clip, float3 point, in Sound sound, bool atGlobal)
    {
        slot.Persistent.Value = false;
        if (atGlobal)
            slot.GlobalPosition = point;
        else
            slot.LocalPosition.Value = point;
        var player = slot.AttachComponent<AudioClipPlayer>();
        player.Clip.Target = clip;
        player.Speed.Value = sound.Speed;
        player.Playback.Speed = sound.Speed;
        var output = slot.AttachComponent<AudioOutput>();
        output.Source.Target = player;
        output.Volume.Value = sound.Volume;
        output.MixGroup.Value = sound.Group;
        output.Spatialize.Value = sound.SpatialBlend > 0f;
        output.SpatialBlend.Value = sound.SpatialBlend;
        output.MinDistance.Value = sound.MinDistance;
        output.MaxDistance.Value = sound.MaxDistance;
        output.RolloffMode.Value = sound.Rolloff;
        output.DopplerLevel.Value = sound.Doppler;
        output.Priority.Value = sound.Priority;
        output.RangeSpace.Value = sound.Space;
        output.MinRangeScale.Value = System.Math.Max(sound.MinScale, 0f);
        output.MaxRangeScale.Value = sound.MaxScale > 0f ? sound.MaxScale : float.PositiveInfinity;
        output.BypassEffects.Value = sound.IgnoreEffects;
        output.Global.Value = sound.Global;
        slot.AttachComponent<OneShotSound>();
        player.Play();
    }
}
