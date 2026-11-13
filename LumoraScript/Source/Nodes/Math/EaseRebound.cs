// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Out runs past 1 and comes back, In dips below 0 first, InOut and OutIn join them like Ease
// overshoot default goes a tenth past, 0 not at all. time outside 0..1 clamps
// filed as Ease Back, the Back curve of Ease with its overshoot tunable. class name stays so saved graphs keep it -xlinka
[Node("Math/Easing/Ease Back", Description = "Ease's Back curve with its overshoot set here: turns a blend amount into motion that overshoots its endpoint and comes back.",
    Keywords = "overshoot, rebound")]
public sealed class EaseRebound : ValueNode
{
    public static float Run(float time, EaseDirection direction = EaseDirection.Out, float overshoot = 1.70158f)
        => (float)Run((double)time, direction, (double)overshoot);

    public static double Run(double time, EaseDirection direction = EaseDirection.Out, double overshoot = 1.70158d)
    {
        if (EaseMath.AtEnd(time, out double end))
            return end;
        var (t, offset, scale) = EaseMath.Place(time, direction);
        return offset + scale * EaseMath.BackIn(t, overshoot);
    }
}
