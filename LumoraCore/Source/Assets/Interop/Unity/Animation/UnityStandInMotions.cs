// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// motions a controller plays that the package never carries. walking, running, standing and the idle breath stay
// with our own locomotion and every other kind plays a pose of ours keyed in humanoid muscles
// a breath of ours on an additive layer would hold the chest over our own walk whenever nothing is under it
// the kind comes from the asset the controller names when its a known one, else from where it plays, the layer,
// the state and the blend it sits in - xlinka
public static class UnityStandInMotions
{
    public enum Kind
    {
        // None has nothing standing in, Stepping and Breath stay with our own locomotion, the rest play poses of ours
        None, Stepping, Fall, Crawl, Away, Breath, Wave, Clap, Point, Cheer, Dance, Backflip, SadKick, Die,
        SeatedRaiseHand, SeatedClap, SeatedPoint, SeatedLaugh, SeatedDrum, SeatedShakeFist, SeatedDisapprove, SeatedDisbelief,
    }

    // assets many packages name and none carry, seen across the packages here
    private static readonly Dictionary<string, Kind> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["918c44c9b072e6549b41f11912f44876"] = Kind.Stepping,
        ["e8f272970e172914e8e134af1a1a337e"] = Kind.Stepping,
        ["954b4bdbab2834743b2e07d6621629e5"] = Kind.Stepping,
        ["83bb232deb6e1f345abe776aa2ea85ce"] = Kind.Stepping,
        ["23dba0ec7d8ff8443bdfe3434c6b3130"] = Kind.Stepping,
        ["b6d456f2ed810364ebe3be917824b2e7"] = Kind.Stepping,
        ["37dab4a2c63deb643bc9de4da0d212ed"] = Kind.Stepping,
        ["3f5e872b50a268c41a98ee9d299d2153"] = Kind.Stepping,
        ["036e18dc9d3a7dd428f7d83bf5c65db4"] = Kind.Stepping,
        ["95ec853e6c7731048be077df8b455bd0"] = Kind.Stepping,
        ["7f5045c3393abd04083addcb73707c1b"] = Kind.Stepping,
        ["703c82944d4b65e46942be9025df2266"] = Kind.Stepping,
        ["3457094102e371c42a1dc43cd659accf"] = Kind.Stepping,
        ["8466eec7b1f616648a737ed487def1f0"] = Kind.Stepping,
        ["1aa8b70341eb1a548819ab2de0a3dd15"] = Kind.Stepping,
        ["5ea269fcea5866f46a7acd87566ae0a1"] = Kind.Stepping,
        ["6c9ee9cc637173d49b2993bca08c631a"] = Kind.Crawl,
        ["116d68f15e1f2f1498404645567c69d6"] = Kind.Crawl,
        ["a5f9dea4a0261414ab29c975b6f70fda"] = Kind.Fall,
        ["806c242c97b686d4bac4ad50defd1fdb"] = Kind.Away,
        ["b0f4aa27579b9c442a87f46f90d20192"] = Kind.Breath,
        ["60873c431a64a744d87a5ad1e20bf886"] = Kind.Wave,
        ["44ce16481749f4c4baf0549d1bf3b3f3"] = Kind.Clap,
        ["498e9dfd6d870064184180c5e4a3fc59"] = Kind.Point,
        ["7359fa5b13647ba4986416b105f0d6dd"] = Kind.Cheer,
        ["0d2e5f9cc00d88a48b7bbe6e2898a4b4"] = Kind.Dance,
        ["2af7e07b1514ac14bafe50d6b79cd07e"] = Kind.Backflip,
        ["762c2cb22a9e6cc45803bd200a00c634"] = Kind.SadKick,
        ["4cf06429686164a45adaedb6a6e520a5"] = Kind.Die,
        ["1791a673b68e05943baa8b96f0d44bd7"] = Kind.SeatedRaiseHand,
        ["390816a8c9a0e634c8eb94e9907a8a81"] = Kind.SeatedClap,
        ["f7da25fc68cda2748bf78e7ed01e28a4"] = Kind.SeatedPoint,
        ["b405e069574439846861d02dc0b5ee62"] = Kind.SeatedLaugh,
        ["3aa84c817614d9a4e83d0250b9ac214e"] = Kind.SeatedDrum,
        ["fda92038a2576ec43ad296fc2b6528f6"] = Kind.SeatedShakeFist,
        ["593e00f8a0060b14ea6b289eb12f0db1"] = Kind.SeatedDisapprove,
        ["385699e4f9531f8468264ffc7c48d9ed"] = Kind.SeatedDisbelief,
    };

    private readonly record struct Place(int Playable, string Names, string BlendX, string BlendY);

    // every motion the controller plays with no clip and no tree behind it, by its asset, with what it stands in for
    public static Dictionary<string, Kind> Classify(UnityAnimatorProgram program)
    {
        var votes = new Dictionary<string, Dictionary<Kind, int>>(StringComparer.OrdinalIgnoreCase);
        Walk(program, (motion, place) =>
        {
            if (motion.Guid is not { } key || program.Clips.ContainsKey(key))
                return;
            var guid = UnityAnimatorController.Untag(key).Guid;
            if (!votes.TryGetValue(guid, out var counts))
                votes[guid] = counts = new Dictionary<Kind, int>();
            var kind = Known.TryGetValue(guid, out var known) ? known : Guess(place);
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
        });
        var kinds = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        foreach (var (guid, counts) in votes)
        {
            var named = counts.Where(c => c.Key != Kind.None).OrderByDescending(c => c.Value).ThenBy(c => c.Key).ToList();
            kinds[guid] = named.Count > 0 ? named[0].Key : Kind.None;
        }
        return kinds;
    }

    // a stand-in clip for every missing motion that gets one, under each key the controller reaches it by, the keys
    // filled go in filled
    public static Dictionary<string, Kind> Supply(UnityAnimatorProgram program, HashSet<string> filled)
    {
        var kinds = Classify(program);
        var clips = new Dictionary<Kind, UnityAnimationClip?>();
        foreach (var motion in program.Motions())
        {
            if (motion.Guid is not { } key || program.Clips.ContainsKey(key) || program.TryGetTree(motion, out _))
                continue;
            if (!kinds.TryGetValue(UnityAnimatorController.Untag(key).Guid, out var kind))
                continue;
            if (!clips.TryGetValue(kind, out var clip))
                clips[kind] = clip = Clip(kind);
            if (clip == null)
                continue;
            program.Clips[key] = clip;
            filled.Add(key);
        }
        return kinds;
    }

    private static void Walk(UnityAnimatorProgram program, Action<UnityRef, Place> visit)
    {
        var controller = program.Controller;
        foreach (var layer in controller.Layers)
        {
            var machines = new HashSet<long>();
            void Motion(UnityRef motion, Place place, int depth)
            {
                if (motion.IsNull || depth > 32)
                    return;
                if (!program.TryGetTree(motion, out var tree))
                {
                    visit(motion, place);
                    return;
                }
                foreach (var child in tree.Children)
                    Motion(UnityAnimatorProgram.Retag(child.Motion, motion), place with { BlendX = tree.Parameter, BlendY = tree.ParameterY }, depth + 1);
            }
            void Machine(long id, string names, int depth)
            {
                if (depth > 32 || !machines.Add(id) || !controller.Machines.TryGetValue(id, out var machine))
                    return;
                names += "/" + machine.Name;
                foreach (long s in machine.States)
                    if (controller.States.TryGetValue(s, out var state))
                        Motion(state.Motion, new Place(layer.Playable, names + "/" + state.Name, "", ""), 0);
                foreach (long child in machine.Machines)
                    Machine(child, names, depth + 1);
            }
            Machine(layer.Machine, layer.Name, 0);
            foreach (var motion in layer.SyncedMotions.Values)
                Motion(motion, new Place(layer.Playable, layer.Name, "", ""), 0);
        }
    }

    // from where the motion plays, body layers only
    private static Kind Guess(Place place)
    {
        if (place.Playable is not (0 or 2 or 4 or UnityAnimatorController.SittingPlayable))
            return Kind.None;
        var names = place.Names.ToLowerInvariant();
        bool Has(string word) => names.Contains(word, StringComparison.Ordinal);
        if (Has("afk") || Has("away"))
            return Kind.Away;
        if (place.Playable == 2 && (Has("idle") || Has("breath")))
            return Kind.Breath;
        if (Has("fall"))
            return Kind.Fall;
        bool moving = place.BlendX.StartsWith("Velocity", StringComparison.Ordinal) || place.BlendY.StartsWith("Velocity", StringComparison.Ordinal);
        if (moving)
            return Has("prone") || Has("crawl") ? Kind.Crawl : Kind.Stepping;
        if (place.Playable == 4)
        {
            bool seated = Has("seat") || Has("sit");
            if (Has("wave")) return Kind.Wave;
            if (Has("clap")) return seated ? Kind.SeatedClap : Kind.Clap;
            if (Has("point")) return seated ? Kind.SeatedPoint : Kind.Point;
            if (Has("cheer")) return Kind.Cheer;
            if (Has("dance")) return Kind.Dance;
            if (Has("backflip") || Has("flip")) return Kind.Backflip;
            if (Has("sad") || Has("kick")) return Kind.SadKick;
            if (Has("die") || Has("dead")) return Kind.Die;
            if (Has("raise")) return Kind.SeatedRaiseHand;
            if (Has("laugh")) return Kind.SeatedLaugh;
            if (Has("drum")) return Kind.SeatedDrum;
            if (Has("fist")) return Kind.SeatedShakeFist;
            if (Has("disapprove")) return Kind.SeatedDisapprove;
            if (Has("disbelief")) return Kind.SeatedDisbelief;
            return Kind.None;
        }
        if (place.Playable == 0 && (Has("idle") || Has("still") || Has("stand")))
            return Kind.Stepping;
        return Kind.None;
    }

    public static UnityAnimationClip? Clip(Kind kind) => kind switch
    {
        Kind.Fall => Fall(),
        Kind.Crawl => Crawl(),
        Kind.Away => Away(),
        Kind.Wave => Wave(),
        Kind.Clap => Clap(),
        Kind.Point => Point(),
        Kind.Cheer => Cheer(),
        Kind.Dance => Dance(),
        Kind.Backflip => Backflip(),
        Kind.SadKick => SadKick(),
        Kind.Die => Die(),
        Kind.SeatedRaiseHand => SeatedRaiseHand(),
        Kind.SeatedClap => SeatedClap(),
        Kind.SeatedPoint => SeatedPoint(),
        Kind.SeatedLaugh => SeatedLaugh(),
        Kind.SeatedDrum => SeatedDrum(),
        Kind.SeatedShakeFist => SeatedShakeFist(),
        Kind.SeatedDisapprove => SeatedDisapprove(),
        Kind.SeatedDisbelief => SeatedDisbelief(),
        _ => null,
    };

    private static Keyed Standing(string name, float length, bool loop) => new Keyed(name, length, loop)
        .Key("Spine Front-Back", 0f).Key("Chest Front-Back", 0f).Key("UpperChest Front-Back", 0f)
        .Key("Neck Nod Down-Up", 0f).Key("Head Nod Down-Up", 0f)
        .Both("Upper Leg Front-Back", 0.6f).Both("Upper Leg In-Out", 0f).Both("Upper Leg Twist In-Out", 0f)
        .Both("Lower Leg Stretch", 0.95f).Both("Foot Up-Down", 0f)
        .Both("Shoulder Down-Up", 0f).Both("Arm Down-Up", -0.75f).Both("Arm Front-Back", 0.25f).Both("Arm Twist In-Out", 0f)
        .Both("Forearm Stretch", 0.85f).Both("Hand Down-Up", 0f);

    private static UnityAnimationClip Fall() => Standing("Stand-in fall", 1.6f, true)
        .Key("Spine Front-Back", 0.08f, 0.12f, 0.08f, 0.12f, 0.08f)
        .Key("Head Nod Down-Up", 0.2f, 0.25f, 0.2f, 0.25f, 0.2f).Swing("Arm Down-Up", 0.45f, 0.6f, 0.5f, 0.35f, 0.45f)
        .Both("Arm Front-Back", 0.05f).Both("Forearm Stretch", 0.55f)
        .Swing("Upper Leg Front-Back", 0.25f, 0.35f, 0.45f, 0.35f, 0.25f)
        .Swing("Lower Leg Stretch", 0.35f, 0.45f, 0.6f, 0.45f, 0.35f).Both("Foot Up-Down", 0.3f).Clip;

    private static UnityAnimationClip Crawl() => new Keyed("Stand-in crawl", 1.4f, true)
        .Root(0.18f).Pitch(90f).Key("Spine Front-Back", 0.05f).Key("Chest Front-Back", 0.15f)
        .Key("Neck Nod Down-Up", 0.5f).Key("Head Nod Down-Up", 0.4f)
        .Swing("Arm Down-Up", 0.9f, 0.7f, 0.45f, 0.65f, 0.9f).Both("Arm Front-Back", 0.4f)
        .Swing("Forearm Stretch", 0.6f, 0.2f, -0.2f, 0.2f, 0.6f)
        .Swing("Upper Leg Front-Back", 0.6f, 0.45f, 0.25f, 0.45f, 0.6f)
        .Swing("Upper Leg In-Out", 0f, 0.3f, 0.55f, 0.3f, 0f)
        .Swing("Lower Leg Stretch", 0.95f, 0.75f, 0.6f, 0.75f, 0.95f).Both("Foot Up-Down", 0.5f).Clip;

    private static UnityAnimationClip Away() => Standing("Stand-in away", 4f, true)
        .Key("Spine Front-Back", -0.12f, -0.15f, -0.12f).Key("Chest Front-Back", -0.1f, -0.12f, -0.1f)
        .Key("Neck Nod Down-Up", -0.5f, -0.55f, -0.5f).Key("Head Nod Down-Up", -0.6f, -0.65f, -0.6f)
        .Both("Shoulder Down-Up", -0.4f, -0.45f, -0.4f).Both("Arm Down-Up", -0.75f).Both("Arm Front-Back", 0.1f)
        .Both("Forearm Stretch", 0.75f).Both("Lower Leg Stretch", 0.9f).Clip;

    private static UnityAnimationClip Wave() => Standing("Stand-in wave", 2.4f, false)
        .Key("Right Arm Down-Up", -0.75f, 0.55f, 0.7f, 0.7f, 0.7f, 0.7f, 0.7f, 0.55f, -0.75f)
        .Key("Right Arm Front-Back", 0.25f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.25f)
        .Key("Right Forearm Stretch", 0.85f, 0.1f, 0f, 0f, 0f, 0f, 0f, 0.1f, 0.85f)
        .Key("Right Arm Twist In-Out", 0f, 0f, 0.5f, -0.3f, 0.5f, -0.3f, 0.5f, 0f, 0f)
        .Key("Right Hand In-Out", 0f, 0f, 0.3f, -0.3f, 0.3f, -0.3f, 0.3f, 0f, 0f)
        .Key("Head Tilt Left-Right", 0f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0.1f, 0f).Clip;

    private static UnityAnimationClip Clap() => Standing("Stand-in clap", 2.4f, false)
        .Both("Arm Down-Up", -0.75f, -0.45f, -0.45f, -0.45f, -0.45f, -0.45f, -0.45f, -0.45f, -0.75f)
        .Both("Arm Front-Back", 0.25f, -0.45f, -0.75f, -0.45f, -0.75f, -0.45f, -0.75f, -0.45f, 0.25f)
        .Both("Forearm Stretch", 0.85f, 0f, -0.1f, 0f, -0.1f, 0f, -0.1f, 0f, 0.85f).Clip;

    private static UnityAnimationClip Point() => Standing("Stand-in point", 2f, false)
        .Key("Right Arm Down-Up", -0.75f, 0.3f, 0.35f, 0.35f, 0.35f, -0.75f)
        .Key("Right Arm Front-Back", 0.25f, -0.55f, -0.6f, -0.6f, -0.55f, 0.25f)
        .Key("Right Forearm Stretch", 0.85f, 0.9f, 1f, 1f, 0.9f, 0.85f).Clip;

    private static UnityAnimationClip Cheer() => Standing("Stand-in cheer", 2.4f, false)
        .Both("Arm Down-Up", -0.75f, 0.85f, 1f, 0.85f, 1f, 0.85f, 1f, 0.85f, -0.75f)
        .Both("Arm Front-Back", 0.25f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0.25f)
        .Both("Forearm Stretch", 0.85f, 0.7f, 0.9f, 0.7f, 0.9f, 0.7f, 0.9f, 0.7f, 0.85f)
        .Both("Lower Leg Stretch", 0.95f, 0.7f, 0.95f, 0.7f, 0.95f, 0.7f, 0.95f, 0.7f, 0.95f)
        .Both("Upper Leg Front-Back", 0.6f, 0.45f, 0.6f, 0.45f, 0.6f, 0.45f, 0.6f, 0.45f, 0.6f)
        .Key("Head Nod Down-Up", 0f, 0.3f, 0.4f, 0.3f, 0.4f, 0.3f, 0.4f, 0.3f, 0f).Clip;

    private static UnityAnimationClip Dance() => Standing("Stand-in dance", 4f, true)
        .Key("Spine Left-Right", 0f, 0.3f, 0f, -0.3f, 0f, 0.3f, 0f, -0.3f, 0f)
        .Key("Chest Left-Right", 0f, -0.2f, 0f, 0.2f, 0f, -0.2f, 0f, 0.2f, 0f)
        .Key("Head Tilt Left-Right", 0f, -0.15f, 0f, 0.15f, 0f, -0.15f, 0f, 0.15f, 0f)
        .Swing("Arm Down-Up", -0.3f, 0.3f, 0.6f, 0.3f, -0.3f, -0.5f, -0.6f, -0.5f, -0.3f)
        .Both("Arm Front-Back", -0.1f).Both("Forearm Stretch", 0.2f, 0.4f, 0.2f, 0.4f, 0.2f, 0.4f, 0.2f, 0.4f, 0.2f)
        .Both("Lower Leg Stretch", 0.95f, 0.7f, 0.95f, 0.7f, 0.95f, 0.7f, 0.95f, 0.7f, 0.95f)
        .Both("Upper Leg Front-Back", 0.6f, 0.5f, 0.6f, 0.5f, 0.6f, 0.5f, 0.6f, 0.5f, 0.6f).Clip;

    private static UnityAnimationClip Backflip() => Standing("Stand-in backflip", 1.6f, false)
        .Root(1f, 0.8f, 1.2f, 1.45f, 1.5f, 1.35f, 1.05f, 0.85f, 1f)
        .Pitch(0f, 5f, -40f, -130f, -220f, -300f, -350f, -360f, -360f)
        .Both("Upper Leg Front-Back", 0.6f, 0.3f, 0.4f, -0.5f, -0.6f, -0.4f, 0.2f, 0.4f, 0.6f)
        .Both("Lower Leg Stretch", 0.95f, 0.3f, 0.9f, -0.3f, -0.5f, -0.2f, 0.5f, 0.6f, 0.95f)
        .Both("Arm Down-Up", -0.75f, -0.6f, 0.9f, 0.6f, 0.2f, 0.3f, 0.6f, 0f, -0.75f)
        .Both("Forearm Stretch", 0.85f, 0.85f, 0.9f, 0.4f, 0.2f, 0.4f, 0.8f, 0.85f, 0.85f).Clip;

    private static UnityAnimationClip SadKick() => Standing("Stand-in sad kick", 2.4f, false)
        .Key("Neck Nod Down-Up", 0f, -0.4f, -0.5f, -0.5f, -0.5f, -0.5f, -0.4f, 0f)
        .Key("Head Nod Down-Up", 0f, -0.4f, -0.5f, -0.5f, -0.5f, -0.5f, -0.4f, 0f)
        .Both("Shoulder Down-Up", 0f, -0.3f, -0.4f, -0.4f, -0.4f, -0.4f, -0.3f, 0f)
        .Key("Right Upper Leg Front-Back", 0.6f, 0.6f, 0.7f, 0.25f, 0.6f, 0.7f, 0.3f, 0.6f)
        .Key("Right Lower Leg Stretch", 0.95f, 0.9f, 0.4f, 0.9f, 0.95f, 0.4f, 0.9f, 0.95f)
        .Key("Right Foot Up-Down", 0f, 0f, 0.3f, -0.3f, 0f, 0.3f, -0.3f, 0f).Clip;

    private static UnityAnimationClip Die() => Standing("Stand-in die", 2f, false)
        .Root(1f, 0.95f, 0.75f, 0.4f, 0.16f, 0.14f).Pitch(0f, -10f, -40f, -80f, -90f, -90f)
        .Both("Lower Leg Stretch", 0.95f, 0.4f, 0.5f, 0.8f, 0.9f, 0.9f)
        .Both("Upper Leg Front-Back", 0.6f, 0.3f, 0.3f, 0.5f, 0.6f, 0.6f)
        .Both("Arm Down-Up", -0.75f, 0f, 0.4f, 0.2f, 0.1f, 0.1f)
        .Both("Arm Front-Back", 0.25f, -0.2f, 0.1f, 0.3f, 0.3f, 0.3f)
        .Both("Forearm Stretch", 0.85f, 0.6f, 0.8f, 0.9f, 0.9f, 0.9f)
        .Key("Head Nod Down-Up", 0f, 0.2f, 0.4f, 0.3f, 0.1f, 0.1f)
        .Key("Head Turn Left-Right", 0f, 0f, 0.1f, 0.3f, 0.4f, 0.4f).Clip;

    private static UnityAnimationClip SeatedRaiseHand() => new Keyed("Stand-in seated raised hand", 2f, false)
        .Key("Right Arm Down-Up", -0.75f, 0.9f, 1f, 1f, 0.9f, -0.75f)
        .Key("Right Arm Front-Back", 0.25f, 0f, 0f, 0f, 0f, 0.25f)
        .Key("Right Forearm Stretch", 0.85f, 0.9f, 1f, 1f, 0.9f, 0.85f).Clip;

    private static UnityAnimationClip SeatedLaugh() => new Keyed("Stand-in seated laugh", 2.4f, false)
        .Key("Chest Front-Back", 0f, 0.1f, -0.05f, 0.1f, -0.05f, 0.1f, -0.05f, 0.1f, 0f)
        .Key("Head Nod Down-Up", 0f, 0.3f, 0.2f, 0.3f, 0.2f, 0.3f, 0.2f, 0.3f, 0f)
        .Both("Arm Down-Up", -0.75f, -0.5f, -0.5f, -0.5f, -0.5f, -0.5f, -0.5f, -0.5f, -0.75f)
        .Both("Arm Front-Back", 0.25f, -0.3f, -0.3f, -0.3f, -0.3f, -0.3f, -0.3f, -0.3f, 0.25f)
        .Both("Forearm Stretch", 0.85f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0.85f).Clip;

    private static UnityAnimationClip SeatedDrum() => new Keyed("Stand-in seated drum", 2.4f, false)
        .Both("Arm Down-Up", -0.75f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, -0.75f)
        .Both("Arm Front-Back", 0.25f, -0.35f, -0.35f, -0.35f, -0.35f, -0.35f, -0.35f, -0.35f, 0.25f)
        .Key("Left Forearm Stretch", 0.85f, 0.1f, 0.5f, 0.1f, 0.5f, 0.1f, 0.5f, 0.1f, 0.85f)
        .Key("Right Forearm Stretch", 0.85f, 0.5f, 0.1f, 0.5f, 0.1f, 0.5f, 0.1f, 0.5f, 0.85f).Clip;

    private static UnityAnimationClip SeatedShakeFist() => new Keyed("Stand-in seated shaken fist", 2.4f, false)
        .Key("Right Arm Down-Up", -0.75f, 0.45f, 0.5f, 0.45f, 0.5f, 0.45f, 0.5f, 0.45f, -0.75f)
        .Key("Right Arm Front-Back", 0.25f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, 0.25f)
        .Key("Right Forearm Stretch", 0.85f, 0.1f, 0.35f, 0.1f, 0.35f, 0.1f, 0.35f, 0.1f, 0.85f).Clip;

    private static UnityAnimationClip SeatedDisapprove() => new Keyed("Stand-in seated disapprove", 2.4f, false)
        .Key("Head Turn Left-Right", 0f, 0.35f, -0.35f, 0.35f, -0.35f, 0.35f, -0.35f, 0f)
        .Both("Arm Down-Up", -0.75f, -0.35f, -0.35f, -0.35f, -0.35f, -0.35f, -0.35f, -0.75f)
        .Both("Arm Front-Back", 0.25f, -0.6f, -0.6f, -0.6f, -0.6f, -0.6f, -0.6f, 0.25f)
        .Both("Forearm Stretch", 0.85f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, -0.4f, 0.85f).Clip;

    private static UnityAnimationClip SeatedDisbelief() => new Keyed("Stand-in seated disbelief", 2.4f, false)
        .Both("Arm Down-Up", -0.75f, 0.55f, 0.6f, 0.6f, 0.6f, 0.6f, 0.55f, -0.75f)
        .Both("Arm Front-Back", 0.25f, -0.25f, -0.3f, -0.3f, -0.3f, -0.3f, -0.25f, 0.25f)
        .Both("Forearm Stretch", 0.85f, -0.6f, -0.7f, -0.7f, -0.7f, -0.7f, -0.6f, 0.85f)
        .Key("Head Turn Left-Right", 0f, 0.2f, -0.2f, 0.2f, -0.2f, 0.2f, -0.2f, 0f)
        .Key("Head Nod Down-Up", 0f, -0.2f, -0.2f, -0.2f, -0.2f, -0.2f, -0.2f, 0f).Clip;

    private static UnityAnimationClip SeatedClap() => new Keyed("Stand-in seated clap", 2.4f, false)
        .Both("Arm Down-Up", -0.75f, -0.45f, -0.45f, -0.45f, -0.45f, -0.45f, -0.45f, -0.45f, -0.75f)
        .Both("Arm Front-Back", 0.25f, -0.45f, -0.75f, -0.45f, -0.75f, -0.45f, -0.75f, -0.45f, 0.25f)
        .Both("Forearm Stretch", 0.85f, 0f, -0.1f, 0f, -0.1f, 0f, -0.1f, 0f, 0.85f).Clip;

    private static UnityAnimationClip SeatedPoint() => new Keyed("Stand-in seated point", 2f, false)
        .Key("Right Arm Down-Up", -0.75f, 0.3f, 0.35f, 0.35f, 0.35f, -0.75f)
        .Key("Right Arm Front-Back", 0.25f, -0.55f, -0.6f, -0.6f, -0.55f, 0.25f)
        .Key("Right Forearm Stretch", 0.85f, 0.9f, 1f, 1f, 0.9f, 0.85f).Clip;

    private sealed class Keyed
    {
        public readonly UnityAnimationClip Clip;

        public Keyed(string name, float length, bool loop) => Clip = new UnityAnimationClip { Name = name, Length = length, Loop = loop };

        public Keyed Key(string attribute, params float[] values) => Put(attribute, values, 0f);

        public Keyed Both(string part, params float[] values) => Put("Left " + part, values, 0f).Put("Right " + part, values, 0f);

        // left takes the values, right the same half a cycle later, for gaits
        public Keyed Swing(string part, params float[] values) => Put("Left " + part, values, 0f).Put("Right " + part, values, 0.5f);

        // body centre height, human units with 1 the standing hips
        public Keyed Root(params float[] heights) => Key("RootT.x", 0f).Key("RootT.z", 0f).Key("RootT.y", heights);

        // body turn about the side axis, forward positive, keyed like the muscles
        public Keyed Pitch(params float[] degrees)
        {
            var turns = degrees.Select(d => floatQ.AxisAngle(float3.Right, d * (MathF.PI / 180f))).ToArray();
            return Key("RootQ.x", turns.Select(q => q.x).ToArray()).Key("RootQ.y", turns.Select(q => q.y).ToArray())
                .Key("RootQ.z", turns.Select(q => q.z).ToArray()).Key("RootQ.w", turns.Select(q => q.w).ToArray());
        }

        // values spread evenly from the start to the length, slopes so it runs smooth and wraps round when it loops
        private Keyed Put(string attribute, float[] values, float shift)
        {
            Clip.Floats.RemoveAll(c => c.Attribute == attribute);
            var curve = new UnityAnimationClip.FloatCurve { Attribute = attribute, ClassId = 95, Path = "" };
            int n = values.Length;
            if (n == 1)
            {
                curve.Keys.Add(new UnityAnimationClip.Key(0f, values[0], 0f, 0f));
                Clip.Floats.Add(curve);
                return this;
            }
            var at = values;
            if (shift != 0f && Clip.Loop)
            {
                int by = (int)MathF.Round((n - 1) * shift);
                at = new float[n];
                for (int i = 0; i < n - 1; i++)
                    at[i] = values[((i - by) % (n - 1) + (n - 1)) % (n - 1)];
                at[n - 1] = at[0];
            }
            float span = Clip.Length / (n - 1);
            for (int i = 0; i < n; i++)
            {
                float before = i > 0 ? at[i - 1] : Clip.Loop ? at[n - 2] : at[0];
                float after = i < n - 1 ? at[i + 1] : Clip.Loop ? at[1] : at[n - 1];
                float slope = (after - before) / (2f * span);
                curve.Keys.Add(new UnityAnimationClip.Key(i * span, at[i], slope, slope));
            }
            Clip.Floats.Add(curve);
            return this;
        }
    }
}
