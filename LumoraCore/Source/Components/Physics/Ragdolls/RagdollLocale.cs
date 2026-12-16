// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class RagdollLocale
{
    public static readonly LocaleText Title = "Ragdoll.Title".AsLocale("Ragdoll");
    public static readonly LocaleText Make = "Ragdoll.Make".AsLocale("Make Ragdoll");
    public static readonly LocaleText MakeHint = "Ragdoll.Make.Hint".AsLocale("It can fall over, be dragged by a hand or a foot, and get up again.");
    public static readonly LocaleText MakeDetail = "Ragdoll.Make.Detail".AsLocale("can fall over and get up");
    public static readonly LocaleText Fall = "Ragdoll.Fall".AsLocale("Go Limp");
    public static readonly LocaleText GetUp = "Ragdoll.GetUp".AsLocale("Get Up");
    public static readonly LocaleText Remove = "Ragdoll.Remove".AsLocale("Remove Ragdoll");
    public static LocaleText Parts(int parts, string kilograms) => "Ragdoll.Parts".AsLocale("{0} parts, {1} kg", parts, kilograms);
    public static readonly LocaleText NoSkeleton = "Ragdoll.NoSkeleton".AsLocale("This needs a model with a human skeleton: hips, head, arms and legs.");
    public static readonly LocaleText Worn = "Ragdoll.Worn".AsLocale("Not while someone wears it or has it in hand.");
    public static readonly LocaleText HasBody = "Ragdoll.HasBody".AsLocale("Take its Rigid Body off first, a ragdoll brings its own.");
    public static readonly LocaleText Refused = "Ragdoll.Refused".AsLocale("This world doesn't let you change that.");
}
