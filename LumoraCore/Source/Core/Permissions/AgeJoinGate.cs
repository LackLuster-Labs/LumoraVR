// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

// mature-session hosts require service-issued age verification keys; peer claims do not grant entry and guests are refused
// refusal strings travel on the wire and localize only for display - xlinka
public static class AgeJoinGate
{
    public const string ServiceCode = "age_not_verified";

    public const string Refusal = "This world is for accounts with verified age.";

    public const string GuestRefusal = "This world is for accounts with verified age. Sign in to join.";

    public static readonly LocaleText RefusedText = "WorldLoad.Age.Refused".AsLocale(Refusal);

    public static readonly LocaleText GuestRefusedText = "WorldLoad.Age.GuestRefused".AsLocale(GuestRefusal);
}
