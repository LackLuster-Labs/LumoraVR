// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public enum HeightStepNext
{
    Wait,
    Ask,
    Settled,
}

public readonly record struct HeightStepFacts
{
    public bool Asked { get; init; }
    public float Height { get; init; }
    public bool SignedIn { get; init; }
    public bool AccountAnswered { get; init; }
    public bool SavedSignIn { get; init; }
    // dont ask now, world loading, sign in showing, another dialog open or a field being typed in
    public bool Busy { get; init; }
    // seconds signed out with nothing going on
    public float QuietSeconds { get; init; }
}

// prompt once per account after its settings load; remembered sign-in waits for that account, even if unavailable until a later launch
// signed-out users get SignedOutPatience to sign in before prompting - xlinka
public static class HeightStepRules
{
    public const float SignedOutPatience = 45f;

    public static HeightStepNext Next(in HeightStepFacts facts)
    {
        if (facts.Asked || !BodyHeight.IsDefault(facts.Height))
            return HeightStepNext.Settled;
        if (facts.SignedIn ? !facts.AccountAnswered : facts.SavedSignIn)
            return HeightStepNext.Wait;
        if (facts.Busy)
            return HeightStepNext.Wait;
        if (!facts.SignedIn && facts.QuietSeconds < SignedOutPatience)
            return HeightStepNext.Wait;
        return HeightStepNext.Ask;
    }
}
