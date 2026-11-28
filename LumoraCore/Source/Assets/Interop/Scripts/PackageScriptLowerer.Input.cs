// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// input events run only on the local users machine
// fixed steps consume 0.02 s intervals before Update - xlinka
public sealed partial class PackageScriptLowerer
{
    private const float FixedStep = 0.02f;

    // the right hand's number in the hand enum
    private const int RightHand = 2;

    // at most a third of a second of fixed steps a frame, the rest is let go like a long frame lets it go
    private const float FixedCatchUp = 1f / 3f;

    private static bool IsInputArguments(PackageScriptTypeName type)
        => type.Last == "UdonInputEventArgs";

    private FunctionSlot? InputMethod(string name, PackageScriptTypeKind value)
    {
        var slot = Method(name, 1);
        return slot != null && slot.Parameters[0].Type.Kind == value && slot.Dropped.Count > 0 ? slot : null;
    }

    // run fixed steps before Update - xlinka
    private bool FixedSteps(LoomBlock frame)
    {
        if (Method("FixedUpdate") is not { } fixedUpdate)
            return false;
        var owed = Symbol("fixed_owed");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "float", Name = owed });
        var owedName = new LoomNameExpression { Name = owed };
        frame.Statements.Add(Write(owed, Node("Min", "float,float", ("a", Node("Add", "float,float", ("a", owedName), ("b", Port(Node("FrameDelta", null), "seconds")))),
            ("b", Lit(FixedCatchUp)))));
        var loop = new LoomNodeStatement
        {
            Keyword = "while",
            Call = KeywordCall("while", ("condition", Node("GreaterOrEqual", "float,float", ("a", owedName), ("b", Lit(FixedStep))))),
            Main = Block(new LoomAssignStatement { Name = owed, Kind = LoomAssignKind.Subtract, Value = Lit(FixedStep) }, CallStatement(fixedUpdate.Alias)),
        };
        frame.Statements.Add(loop);
        _report.EventsMapped++;
        return true;
    }

    // poll input after LateUpdate - xlinka
    private void InputPolling(LoomBlock frame)
    {
        var vr = Port(Node("HeadsetState", null), "vr");
        Button(frame, "InputUse", right => Node("PrimaryButton", "bool,actionButton", ("right", Lit(right)), ("action", Lit("Primary"))), bothHands: true, vr);
        Button(frame, "InputGrab", right => Node("PrimaryButton", "bool,actionButton", ("right", Lit(right)), ("action", Lit("Grab"))), bothHands: true, vr);
        Button(frame, "InputJump", _ => Node("PrimaryButton", "bool,actionButton", ("action", Lit("Jump"))), bothHands: false, vr);
        var move = Port(Node("MoveInput", null), "value");
        Axis(frame, "InputMoveHorizontal", move, "x");
        Axis(frame, "InputMoveVertical", move, "y");
        var look = Node("Conditional", "float2", ("condition", vr), ("whenTrue", Port(Node("ControllerState", "bool,user", ("right", Lit(true))), "stick")),
            ("whenFalse", Port(Node("MouseMotion", null), "look")));
        Axis(frame, "InputLookHorizontal", look, "x");
        Axis(frame, "InputLookVertical", look, "y");
        PickupUse(frame);
    }

    private void Button(LoomBlock frame, string name, Func<bool, LoomCall> read, bool bothHands, LoomExpression vr)
    {
        if (InputMethod(name, PackageScriptTypeKind.Bool) is not { } slot)
            return;
        foreach (bool right in bothHands ? new[] { true, false } : new[] { true })
        {
            var button = Share(read(right), "button");
            foreach (bool down in new[] { true, false })
            {
                LoomExpression edge = Port(button, down ? "pressed" : "released");
                // a screen has one set of buttons, the left hand's only in a headset
                if (!right)
                    edge = Node("And", "bool,bool", ("a", vr), ("b", edge));
                var call = new LoomCall { Name = slot.Alias };
                call.Arguments.Add(new LoomArgument { Name = slot.Parameters[0].Port, Value = Lit(down) });
                frame.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", edge)), Main = Block(new LoomNodeStatement { Call = call }) });
            }
        }
        _report.EventsMapped++;
    }

    private void Axis(LoomBlock frame, string name, LoomExpression vector, string lane)
    {
        if (InputMethod(name, PackageScriptTypeKind.Float) is not { } slot)
            return;
        var last = Symbol("input_" + name + "_last");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "float", Name = last });
        var value = Share(Port(Node("SplitVector", "float2", ("vector", vector)), lane), "axis");
        var call = new LoomCall { Name = slot.Alias };
        call.Arguments.Add(new LoomArgument { Name = slot.Parameters[0].Port, Value = value });
        frame.Statements.Add(new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", Node("NotEqual", "float,float", ("a", value), ("b", new LoomNameExpression { Name = last })))),
            Main = Block(Write(last, value), new LoomNodeStatement { Call = call }),
        });
        _report.EventsMapped++;
    }

    // a held thing's use button: the hand holding it, read only on its holder's machine
    private void PickupUse(LoomBlock frame)
    {
        var down = Method("OnPickupUseDown");
        var up = Method("OnPickupUseUp");
        if (down == null && up == null)
            return;
        var held = Share(Node("HoldingHand", "slot", ("slot", new LoomNameExpression { Name = SelfBinding() })), "held");
        var button = Share(Node("PrimaryButton", "bool,actionButton",
            ("right", Node("IsEqual", "int,int", ("a", Node("EnumToNumber", "chirality", ("value", Port(held, "side")))), ("b", Lit(RightHand)))), ("action", Lit("Primary"))), "use");
        var inside = new LoomBlock();
        if (down != null)
            inside.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Port(button, "pressed"))), Main = Block(CallStatement(down.Alias)) });
        if (up != null)
            inside.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Port(button, "released"))), Main = Block(CallStatement(up.Alias)) });
        frame.Statements.Add(new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", Port(Node("IsMachineUser", "user", ("user", Port(held, "user"))), "local"))),
            Main = inside,
        });
        _result.UsesPickup = true;
        _report.EventsMapped += (down != null ? 1 : 0) + (up != null ? 1 : 0);
    }
}
