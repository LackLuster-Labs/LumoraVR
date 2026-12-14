// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
public class AnyAllBools : Component
{
    public readonly Sync<BoolCombineMode> Mode;

    public readonly Sync<bool> Invert;

    public readonly SyncList<BoolInput> Inputs;

    public readonly FieldDrive<bool> Target;

    public AnyAllBools()
    {
        Mode = new Sync<BoolCombineMode>(this, BoolCombineMode.All);
        Invert = new Sync<bool>(this, false);
        Inputs = new SyncList<BoolInput>();
        Target = new FieldDrive<bool>(this) { LocalValueOnly = true };
    }

    public BoolInput AddInput(IField<bool>? field, bool invert = false)
    {
        var input = Inputs.Add();
        input.Field.Target = field!;
        input.Invert.Value = invert;
        return input;
    }

    public bool Result
    {
        get
        {
            bool all = Mode.Value == BoolCombineMode.All;
            // empty list = All is true, Any is false. stops a half-built setup flickering the target
            bool result = all;
            foreach (var input in Inputs.Elements)
            {
                bool value = input.Evaluate();
                if (all)
                {
                    if (!value)
                    {
                        result = false;
                        break;
                    }
                }
                else if (value)
                {
                    result = true;
                    break;
                }
            }
            return Invert.Value ? !result : result;
        }
    }

    public override void OnUpdate(float delta)
    {
        Target.SetValue(Result);
    }
}
