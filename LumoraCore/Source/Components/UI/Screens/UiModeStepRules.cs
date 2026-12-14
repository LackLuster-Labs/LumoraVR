// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

public enum UiModeStepNext
{
    Wait,
    Ask,
    Settled,
}

public readonly record struct UiModeStepFacts
{
    // the first height question opened for this person and no menu has been picked since
    public bool Due { get; init; }
    public bool HeightAsked { get; init; }
    // dont ask now, the height question, a world loading, a sign in or another dialog showing
    public bool Busy { get; init; }
}

// the menu question comes straight after the first height question, only for someone who got that one. an account that
// was set up before never sees it and keeps the big dash - xlinka
public static class UiModeStepRules
{
    public static UiModeStepNext Next(in UiModeStepFacts facts)
    {
        if (!facts.Due)
            return UiModeStepNext.Settled;
        if (!facts.HeightAsked || facts.Busy)
            return UiModeStepNext.Wait;
        return UiModeStepNext.Ask;
    }
}
