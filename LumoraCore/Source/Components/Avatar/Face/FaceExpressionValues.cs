// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;

namespace Lumora.Core.Components.Avatar;

internal static class FaceExpressionValues
{
    internal static bool IsEye(FaceExpression expression) => expression is
        FaceExpression.EyeClosed or FaceExpression.EyeClosedLeft or FaceExpression.EyeClosedRight or
        FaceExpression.EyeWiden or FaceExpression.EyeWidenLeft or FaceExpression.EyeWidenRight or
        FaceExpression.EyeSqueeze or FaceExpression.EyeSqueezeLeft or FaceExpression.EyeSqueezeRight or
        FaceExpression.EyeFrown or FaceExpression.EyeFrownLeft or FaceExpression.EyeFrownRight or
        FaceExpression.Pupil;

    // how far the lips are apart. the jaw minus the lips held together over it, what one open shape can show
    internal static float LipGap(MouthStreamManager? source)
    {
        if (source == null || !source.IsTracking)
            return 0f;
        float jaw = System.Math.Clamp(source.GetWeight(MouthShape.JawOpen), 0f, 1f);
        return System.Math.Max(0f, jaw - System.Math.Clamp(source.GetWeight(MouthShape.MouthClosed), 0f, 1f));
    }

    // closesLips = the avatar has a MouthClosed shape of its own. then JawOpen is the jaw and the closing shape does
    // the lips, without one the open shape carries the lip gap or sealed lips would show an open mouth -xlinka
    internal static float Mouth(MouthStreamManager? source, FaceExpression expression, bool closesLips = false)
    {
        bool tracking = source != null && source.IsTracking;
        float Channel(MouthShape shape) => tracking ? System.Math.Clamp(source!.GetWeight(shape), 0f, 1f) : 0f;
        float Average(MouthShape a, MouthShape b) => (Channel(a) + Channel(b)) * 0.5f;
        float Across(MouthShape toward0, MouthShape toward1) => (Channel(toward1) - Channel(toward0)) * 0.5f + 0.5f;
        float TongueReach() => System.Math.Clamp((Channel(MouthShape.TongueOut) + Channel(MouthShape.TongueExtend)) * 0.5f, 0f, 1f);

        return expression switch
        {
            FaceExpression.SmileLeft => Channel(MouthShape.SmileLeft),
            FaceExpression.SmileRight => Channel(MouthShape.SmileRight),
            FaceExpression.Smile => Average(MouthShape.SmileLeft, MouthShape.SmileRight),
            FaceExpression.SmileClosedLeft => (1f - Channel(MouthShape.UpperUpLeft)) * Channel(MouthShape.SmileLeft),
            FaceExpression.SmileClosedRight => (1f - Channel(MouthShape.UpperUpRight)) * Channel(MouthShape.SmileRight),
            FaceExpression.SmileClosed => ((1f - Channel(MouthShape.UpperUpLeft)) * Channel(MouthShape.SmileLeft)
                + (1f - Channel(MouthShape.UpperUpRight)) * Channel(MouthShape.SmileRight)) * 0.5f,
            FaceExpression.GrinLeft => Channel(MouthShape.UpperUpLeft) * Channel(MouthShape.SmileLeft),
            FaceExpression.GrinRight => Channel(MouthShape.UpperUpRight) * Channel(MouthShape.SmileRight),
            FaceExpression.Grin => (Channel(MouthShape.UpperUpLeft) * Channel(MouthShape.SmileLeft)
                + Channel(MouthShape.UpperUpRight) * Channel(MouthShape.SmileRight)) * 0.5f,
            FaceExpression.SmirkLeft => System.Math.Max(0f, Channel(MouthShape.SmileLeft) - Channel(MouthShape.SmileRight)),
            FaceExpression.SmirkRight => System.Math.Max(0f, Channel(MouthShape.SmileRight) - Channel(MouthShape.SmileLeft)),
            FaceExpression.FrownLeft => Channel(MouthShape.FrownLeft),
            FaceExpression.FrownRight => Channel(MouthShape.FrownRight),
            FaceExpression.Frown => Average(MouthShape.FrownLeft, MouthShape.FrownRight),
            FaceExpression.JawOpen => closesLips ? Channel(MouthShape.JawOpen) : LipGap(source),
            FaceExpression.MouthClosed => System.Math.Min(Channel(MouthShape.MouthClosed), Channel(MouthShape.JawOpen)),
            FaceExpression.JawLeft => Channel(MouthShape.JawLeft),
            FaceExpression.JawRight => Channel(MouthShape.JawRight),
            FaceExpression.JawSideways => Across(MouthShape.JawLeft, MouthShape.JawRight),
            FaceExpression.JawForward => Channel(MouthShape.JawForward),
            FaceExpression.Pout => Channel(MouthShape.MouthPucker),
            FaceExpression.CheekPuffLeft => Channel(MouthShape.CheekPuffLeft),
            FaceExpression.CheekPuffRight => Channel(MouthShape.CheekPuffRight),
            FaceExpression.CheekPuff => Average(MouthShape.CheekPuffLeft, MouthShape.CheekPuffRight),
            FaceExpression.CheekSuck => Channel(MouthShape.CheekSuck),
            FaceExpression.UpperLipRaiseLeft => Channel(MouthShape.UpperUpLeft),
            FaceExpression.UpperLipRaiseRight => Channel(MouthShape.UpperUpRight),
            FaceExpression.UpperLipRaise => Average(MouthShape.UpperUpLeft, MouthShape.UpperUpRight),
            FaceExpression.LowerLipDownLeft => Channel(MouthShape.LowerDownLeft),
            FaceExpression.LowerLipDownRight => Channel(MouthShape.LowerDownRight),
            FaceExpression.LowerLipDown => Average(MouthShape.LowerDownLeft, MouthShape.LowerDownRight),
            FaceExpression.UpperLipLeft => Channel(MouthShape.UpperLipLeft),
            FaceExpression.UpperLipRight => Channel(MouthShape.UpperLipRight),
            FaceExpression.UpperLipSideways => Across(MouthShape.UpperLipLeft, MouthShape.UpperLipRight),
            FaceExpression.LowerLipLeft => Channel(MouthShape.LowerLipLeft),
            FaceExpression.LowerLipRight => Channel(MouthShape.LowerLipRight),
            FaceExpression.LowerLipSideways => Across(MouthShape.LowerLipLeft, MouthShape.LowerLipRight),
            FaceExpression.UpperLipOverturn => Channel(MouthShape.UpperLipOverturn),
            FaceExpression.LowerLipOverturn => Channel(MouthShape.LowerLipOverturn),
            FaceExpression.UpperLipTuck => Channel(MouthShape.UpperLipInside),
            FaceExpression.LowerLipTuck => Channel(MouthShape.LowerLipInside),
            FaceExpression.LowerLipOverlay => Channel(MouthShape.LowerLipOverlay),
            FaceExpression.TongueOut => TongueReach(),
            FaceExpression.TongueRaise => System.Math.Clamp(TongueReach() * 2f, 0f, 1f),
            FaceExpression.TongueExtend => System.Math.Clamp(TongueReach() * 2f - 1f, 0f, 1f),
            FaceExpression.TongueUp => Channel(MouthShape.TongueUp),
            FaceExpression.TongueDown => Channel(MouthShape.TongueDown),
            FaceExpression.TongueLeft => Channel(MouthShape.TongueLeft),
            FaceExpression.TongueRight => Channel(MouthShape.TongueRight),
            FaceExpression.TongueVertical => Across(MouthShape.TongueDown, MouthShape.TongueUp),
            FaceExpression.TongueSideways => Across(MouthShape.TongueLeft, MouthShape.TongueRight),
            FaceExpression.TongueRoll => Channel(MouthShape.TongueRoll),
            FaceExpression.TongueUpLeft => Channel(MouthShape.TongueUpLeft),
            FaceExpression.TongueUpRight => Channel(MouthShape.TongueUpRight),
            FaceExpression.TongueDownLeft => Channel(MouthShape.TongueDownLeft),
            FaceExpression.TongueDownRight => Channel(MouthShape.TongueDownRight),
            FaceExpression.MouthWide => Channel(MouthShape.MouthWide),
            FaceExpression.DimpleLeft => Channel(MouthShape.DimpleLeft),
            FaceExpression.DimpleRight => Channel(MouthShape.DimpleRight),
            FaceExpression.PressLeft => Channel(MouthShape.PressLeft),
            FaceExpression.PressRight => Channel(MouthShape.PressRight),
            FaceExpression.NoseSneerLeft => Channel(MouthShape.NoseSneerLeft),
            FaceExpression.NoseSneerRight => Channel(MouthShape.NoseSneerRight),
            FaceExpression.UpperLipShrug => Channel(MouthShape.UpperLipShrug),
            _ => 0f,
        };
    }

    internal static float Eye(EyeStreamManager? source, FaceExpression expression)
    {
        if (source == null || !source.IsTracking)
            return 0f;

        float value = expression switch
        {
            FaceExpression.EyeClosed => 1f - source.Openness,
            FaceExpression.EyeClosedLeft => 1f - source.GetOpenness(Chirality.Left),
            FaceExpression.EyeClosedRight => 1f - source.GetOpenness(Chirality.Right),
            FaceExpression.EyeWiden => (source.GetWiden(Chirality.Left) + source.GetWiden(Chirality.Right)) * 0.5f,
            FaceExpression.EyeWidenLeft => source.GetWiden(Chirality.Left),
            FaceExpression.EyeWidenRight => source.GetWiden(Chirality.Right),
            FaceExpression.EyeSqueeze => (source.GetSqueeze(Chirality.Left) + source.GetSqueeze(Chirality.Right)) * 0.5f,
            FaceExpression.EyeSqueezeLeft => source.GetSqueeze(Chirality.Left),
            FaceExpression.EyeSqueezeRight => source.GetSqueeze(Chirality.Right),
            FaceExpression.EyeFrown => (source.GetFrown(Chirality.Left) + source.GetFrown(Chirality.Right)) * 0.5f,
            FaceExpression.EyeFrownLeft => source.GetFrown(Chirality.Left),
            FaceExpression.EyeFrownRight => source.GetFrown(Chirality.Right),
            FaceExpression.Pupil => source.Pupil,
            _ => 0f,
        };
        return System.Math.Clamp(value, 0f, 1f);
    }
}
