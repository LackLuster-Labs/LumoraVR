// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void Locomotion()
    {
        On("SwitchLocomotionModule", s =>
        {
            string swap = s.Add("SwitchLocomotion");
            UserOrMachine(s, s.Node, "TargetUser", swap, "user");
            if (s.Feeder("ModuleName") is { Class: "ValueObjectInput" } named && named.Value("Value") is string name)
                s.Set(swap, "name", StockLocomotion(name));
            else
                s.In("ModuleName", swap, "name");
            s.In("ExactMatch", swap, "exact", false);
            string which = s.Add("If");
            s.Wire(swap, "switched", which, "condition");
            s.Op("", swap);
            s.Flow(swap, "next", which);
            s.Exit("OnSwitched", which, "true");
            s.Exit("OnNotFound", which, "false");
        });

        // exits only when something came in, same as the package
        On("InstallLocomotionModules", s =>
        {
            string install = s.Add("InstallLocomotions");
            s.In("ModulesRoot", install, "from");
            UserOrMachine(s, s.Node, "TargetUser", install, "user");
            s.In("ClearExisting", install, "clear", false);
            string worked = s.Add("If");
            s.Wire(install, "installed", worked, "condition");
            s.Op("", install);
            s.Flow(install, "next", worked);
            s.Exit("Next", worked, "true");
        });

        // only pulls while walking, flying or noclip has it off. Actual is at the user's own scale
        On("CharacterGravity", s =>
        {
            string gravity = s.Add("UserGravity");
            UserOrMachine(s, s.Node, "Character", gravity, "user");
            string mode = s.Add("LocomotionMode");
            UserOrMachine(s, s.Node, "Character", mode, "user");
            string walking = s.Add("IsSame", "locomotionKind");
            s.Wire(mode, "kind", walking, "a");
            s.Set(walking, "b", "Walk");
            string pull = s.Add("Conditional", "float3");
            s.Wire(walking, "same", pull, "condition");
            s.Wire(gravity, "gravity", pull, "whenTrue");
            s.Set(pull, "whenFalse", new[] { 0d, 0d, 0d });
            s.Out("Gravity", pull, "result");
            if (!s.IsRead("ActualGravity"))
                return;
            string actual = s.Add("Conditional", "float3");
            s.Wire(walking, "same", actual, "condition");
            s.Wire(gravity, "scaled", actual, "whenTrue");
            s.Set(actual, "whenFalse", new[] { 0d, 0d, 0d });
            s.Out("ActualGravity", actual, "result");
        });
        On("SetCharacterGravity", s =>
        {
            string set = s.Add("SetUserGravity");
            s.In("Character", set, "user");
            s.In("Gravity", set, "gravity", new[] { 0d, 0d, 0d });
            s.Op("", set);
            s.Exit("Next", set, "next");
        });

        // world flow can't do this for a user here, the node needs the user's own press behind it
        // the package's also stops there when it doesn't go on
        On("EquipAvatar", s =>
        {
            string wear = s.Add("WearAvatar");
            UserOrMachine(s, s.Node, "User", wear, "user");
            s.In("AvatarRoot", wear, "avatar");
            s.In("DestroyOld", wear, "replaceCurrent", false);
            string went = s.Add("If");
            s.Wire(wear, "equipped", went, "condition");
            s.Op("", wear);
            s.Flow(wear, "next", went);
            s.Exit("Next", went, "true");
        });
        // whatever the hand held is always put away here, a package that would refuse a full hand isn't told apart
        On("EquipTool", s =>
        {
            string equip = s.Add("EquipTool");
            UserOrMachine(s, s.Node, "User", equip, "user");
            s.In("Tool", equip, "tool");
            s.In("Side", equip, "side");
            string went = s.Add("If");
            s.Wire(equip, "equipped", went, "condition");
            s.Op("", equip);
            s.Flow(equip, "next", went);
            s.Exit("OnEquipped", went, "true");
            s.Exit("OnEquipFail", went, "false");
        });
        On("DequipTool", s =>
        {
            string away = s.Add("PutAwayTool");
            UserOrMachine(s, s.Node, "User", away, "user");
            s.In("Side", away, "side", "Left");
            s.In("PopOff", away, "drop", false);
            string went = s.Add("If");
            s.Wire(away, "putAway", went, "condition");
            s.Op("", away);
            s.Flow(away, "next", went);
            s.Exit("OnDequipped", went, "true");
            s.Exit("OnDequipFail", went, "false");
        });
        // our menus have no summoner to tell apart, it closes the local user's menu
        On("CloseContextMenu", s =>
        {
            string close = s.Add("CloseContextMenu");
            string me = s.Add("MachineUser");
            s.Wire(me, "user", close, "user");
            s.Op("", close);
            s.Exit("Next", close, "next");
        });
        On("OnConsumableConsuming", s => Eating(s, "OnEating", "OnConsuming", ("StageIndex", "bite"), ("NormalizedConsumeProgress", "progress")));
        On("OnConsumableStageConsumed", s => Eating(s, "OnBiteTaken", "OnConsumed", ("ConsumedStageIndex", "bite")));
        On("OnConsumableFullyConsumed", s => Eating(s, "OnEaten", "OnConsumed"));
        Map("IsUserPatron", "UserSupporter", null, ins: "User=user", outs: "=supporter");
        Map("IsUserLive", "UserLive", null, ins: "User=user", outs: "=live");

        // text order is by char code here. the package defaults to a fucking culture order, which sorts a and B like
        // a
        // case-blind compare
        On("CompareStrings", s => s.Out("", TextOrder(s), "order"));
        foreach (var (cls, ours) in new[] { ("LessThan", "LessThan"), ("LessOrEqual", "LessOrEqual"), ("GreaterThan", "GreaterThan"), ("GreaterOrEqual", "GreaterOrEqual") })
        {
            On(cls, s =>
            {
                string test = s.Add(ours, "int,int");
                s.Wire(TextOrder(s), "order", test, "a");
                s.Set(test, "b", 0d);
                s.Out("", test, "result");
            });
        }

        On("SetHipsPosition", s =>
        {
            string place = s.Add("PlaceFeet");
            s.Set(place, "point", "Hips");
            UserOrMachine(s, s.Node, "UserRoot", place, "user");
            s.In("Position", place, "position");
            s.Op("", place);
            s.Exit("Next", place, "next");
        });
        On("SetHipsRotation", s =>
        {
            string turn = s.Add("TurnHips");
            UserOrMachine(s, s.Node, "UserRoot", turn, "user");
            s.In("Rotation", turn, "rotation", new[] { 0d, 0d, 0d, 1d });
            s.Op("", turn);
            s.Exit("Next", turn, "next");
        });
        // a character is its user here, the package maps one to the other too
        On("IsCharacterOnGround", s =>
        {
            string ground = s.Add("UserOnGround");
            s.In("Character", ground, "user");
            s.Out("", ground, "grounded");
        });
        On("SetCharacterVelocity", s =>
        {
            string set = s.Add("SetUserVelocity");
            s.In("Character", set, "user");
            s.In("Velocity", set, "velocity");
            s.Op("", set);
            s.Exit("Next", set, "next");
        });
        // an impulse with mass = a speed change of a tenth of it, the package's stock character weighs 10
        On("ApplyCharacterImpulse", s =>
        {
            string light = s.Add("Multiply", "float3,float");
            s.In("Impulse", light, "a");
            s.Set(light, "b", 0.1d);
            string change = s.Add("Conditional", "float3");
            s.In("IgnoreMass", change, "condition", false);
            s.In("Impulse", change, "whenTrue");
            s.Wire(light, "result", change, "whenFalse");
            string push = s.Add("PushUser");
            s.In("Character", push, "user");
            s.Wire(change, "result", push, "velocity");
            s.Op("", push);
            s.Exit("Next", push, "next");
        });

        On("UserPrimaryHand", s =>
        {
            string hand = s.Add("PrimaryHand");
            UserOrMachine(s, s.Node, "User", hand, "user");
            s.Out("", hand, "hand");
        });

        // only read through the kind checks below, which look through them
        Same(_ => { }, "UserActiveViewTargettingController");
        // a kind check on a locomotion or view, else the two type names compared as text
        foreach (var cls in new[] { "ObjectEquals", "ObjectNotEquals" })
        {
            TryGet(cls, out var plain);
            bool equal = cls == "ObjectEquals";
            On(cls, s =>
            {
                if (s.Node.Args.Count != 1 || s.Node.Args[0] != "Type" || !KindCheck(s, equal))
                    plain(s);
            });
        }
    }

    // package stock locomotion names to ours
    private static string StockLocomotion(string name) => name switch
    {
        "Locomotion.Noclip.Name" => "Noclip",
        "Locomotion.WalkRun.Name" => "Walk",
        "Locomotion.Teleport.Name" => "Blink",
        _ => name,
    };

    // false when the subject is no locomotion or view, left to the name comparison
    private static bool KindCheck(PackageNodeScope s, bool equal)
    {
        var a = s.Feeder("A");
        var (asked, named) = a is { Class: "GetType" } ? (a, s.Feeder("B")) : (s.Feeder("B"), a);
        string? type = named is { Class: "TypeObjectInput" } ? s.Index.TypeName(named.Value("Type")) : null;
        var subject = asked is { Class: "GetType" } ? Underneath(s, asked.Ref("Object")) : null;
        if (!KindSubject(subject))
            return false;
        string? node = null, port = null;
        switch (subject?.Class)
        {
            case "GetActiveLocomotionModule" when type != null:
                {
                    string mode = s.Add("LocomotionMode");
                    UserOrMachine(s, subject, "User", mode, "user");
                    node = s.Add("IsSame", "locomotionKind");
                    s.Wire(mode, "kind", node, "a");
                    s.Set(node, "b", type switch
                    {
                        "PhysicalLocomotion" => "Walk",
                        "NoclipLocomotion" => "Noclip",
                        "TeleportLocomotion" => "Teleport",
                        _ => "Other",
                    });
                    port = "same";
                    break;
                }
            case "UserActiveViewTargettingController" when type != null:
                {
                    string? view = type switch
                    {
                        "FirstPersonTargettingController" => "FirstPerson",
                        "ThirdPersonTargettingController" => "ThirdPerson",
                        "FreeformTargettingController" => "FreeCam",
                        _ => null,
                    };
                    if (view == null)
                        break;
                    string device = s.Add("UserDevice");
                    UserOrMachine(s, subject, "User", device, "user");
                    string presence = s.Add("UserPresence");
                    UserOrMachine(s, subject, "User", presence, "user");
                    string same = s.Add("IsSame", "desktopViewMode");
                    s.Wire(device, "viewMode", same, "a");
                    s.Set(same, "b", view);
                    string flat = s.Add("Not", "bool");
                    s.Wire(presence, "vr", flat, "value");
                    node = s.Add("And", "bool,bool");
                    s.Wire(same, "same", node, "a");
                    s.Wire(flat, "result", node, "b");
                    port = "result";
                    break;
                }
        }
        if (node == null || port == null)
        {
            s.Fail($"asks whether something is a {type ?? "kind of thing"}, which has no counterpart here");
            return true;
        }
        if (equal)
        {
            s.Out("", node, port);
            return true;
        }
        string not = s.Add("Not", "bool");
        s.Wire(node, port, not, "value");
        s.Out("", not, "result");
        return true;
    }

    private static bool KindSubject(PackageNode? subject) => subject?.Class is "GetActiveLocomotionModule" or "UserActiveViewTargettingController";

    // the real source of a value through the casts and relays in front of it
    private static PackageNode? Underneath(PackageNodeScope s, string? id)
    {
        for (int depth = 0; depth < 32 && id != null; depth++)
        {
            if (!s.Index.TryNode(id, out var node, out _))
                return null;
            if (!node.Class.StartsWith("ObjectCast", System.StringComparison.Ordinal) && !node.Class.StartsWith("ObjectRelay", System.StringComparison.Ordinal))
                return node;
            id = node.Ref("Input");
        }
        return null;
    }

    // the package's fires on the eating user's machine, ours on every machine, so it goes through a test for that
    private static void Eating(PackageNodeScope s, string ours, string call, params (string Theirs, string Mine)[] outs)
    {
        if (s.WorldOf("Consumable") is not Lumora.Core.Component edible)
        {
            s.Fail("listens to a consumable that did not come across");
            return;
        }
        string heard = s.Add(ours);
        s.Bind(heard, "source", edible.Slot, "slot");
        string mine = s.Add("IsMachineUser");
        s.Wire(heard, "user", mine, "user");
        string only = s.Add("If");
        s.Wire(mine, "local", only, "condition");
        s.Flow(heard, "next", only);
        s.Exit(call, only, "true");
        foreach (var (theirs, port) in outs)
            s.Out(theirs, heard, port);
    }

    private static string TextOrder(PackageNodeScope s)
    {
        string compare = s.Add("CompareText");
        s.In("A", compare, "a");
        s.In("B", compare, "b");
        var kind = s.Feeder("ComparisonType");
        string? named = kind is { Class: "ValueInput" } ? kind.Value("Value")?.ToString() : null;
        if (s.Wired("ComparisonType") && named == null)
            s.Problem("how it compares is worked out as it runs; here it goes by character code, ignoring case");
        s.Set(compare, "ignoreCase", named is not "Ordinal");
        return compare;
    }

    // a package node's user input, or the local user when it's empty, same as the package
    private static void UserOrMachine(PackageNodeScope s, PackageNode from, string theirInput, string ourNode, string ourPort)
    {
        if (from.Ref(theirInput) != null)
        {
            s.InFrom(from, theirInput, ourNode, ourPort);
            return;
        }
        string me = s.Add("MachineUser");
        s.Wire(me, "user", ourNode, ourPort);
    }
}
