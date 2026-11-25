// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Buttons")]
public class PressEraseText : ButtonAction
{
    public readonly SyncRef<IField<string>> TargetString;

    public readonly Sync<int> Count;

    public readonly Sync<bool> FromStart;

    public PressEraseText()
    {
        TargetString = new SyncRef<IField<string>>(this);
        Count = new Sync<int>(this, 1);
        FromStart = new Sync<bool>(this, false);
    }

    protected override void Pressed(User? actor)
    {
        var target = TargetString.Target;
        if (target == null || !target.CanWrite)
            return;

        string current = target.Value ?? "";
        if (current.Length == 0)
            return;

        // clamp so a backspace past the start is a no-op, not a range exception on the presser's peer
        int count = LuminaMath.Clamp(Count.Value, 0, current.Length);
        target.Value = FromStart.Value ? current[count..] : current[..(current.Length - count)];
    }
}
