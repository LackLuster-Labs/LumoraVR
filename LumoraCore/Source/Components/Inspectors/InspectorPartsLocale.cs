// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Shared reference rows and cards must bind LocaleText rather than storing resolved strings.
public static class InspectorPartsLocale
{
    public static readonly LocaleText TargetInvalid = "Inspector.Target.Invalid".AsLocale("<i>invalid</i>");
    public static readonly LocaleText TargetNull = "Inspector.Target.Null".AsLocale("<i>null</i>");
    public static readonly LocaleText TargetUnnamed = "Inspector.Target.Unnamed".AsLocale("<i>unnamed</i>");
    public static readonly LocaleText TextureNull = "Inspector.Target.TextureNull".AsLocale("null");
    public static LocaleText On(string name, string slot) => "Inspector.Target.On".AsLocale("{0} on {1}", name, slot);
    public static LocaleText OnComponent(string name, string type, string slot)
        => "Inspector.Target.OnComponent".AsLocale("{0} on {1} on {2}", name, type, slot);
    public static LocaleText CantUse(in LocaleText why) => "Inspector.Target.CantUse".AsLocale("<i>can't use: {0}</i>", why);

    public static readonly LocaleText CardEmpty = "Inspector.Target.CardEmpty".AsLocale("the card points at nothing");
    public static readonly LocaleText OtherWorld = "Inspector.Target.OtherWorld".AsLocale("it is in another world");
    public static readonly LocaleText OnlyYours = "Inspector.Target.OnlyYours".AsLocale("it only exists for you, so nobody else could see it");
    public static readonly LocaleText FieldWontTake = "Inspector.Target.WontTake".AsLocale("this field can't take it");
    public static LocaleText NotAMesh(string type) => "Inspector.Target.NotMesh".AsLocale("a {0} is not a mesh", type);

    public static LocaleText ActionOn(string method, in LocaleText target) => "Inspector.ActionBinding.On".AsLocale("{0} on {1}", method, target);
    public static LocaleText ActionOnSlotPart(string method, string name, string slot)
        => "Inspector.ActionBinding.OnSlotPart".AsLocale("{0} on {1} on {2}", method, name, slot);
    public static LocaleText ActionOnPart(string method, string name, string type, string slot)
        => "Inspector.ActionBinding.OnPart".AsLocale("{0} on {1} on {2} on {3}", method, name, type, slot);
    public static LocaleText ActionStatic(string method) => "Inspector.ActionBinding.Static".AsLocale("{0} (static)", method);
    public static LocaleText ActionUnbound(string method) => "Inspector.ActionBinding.Unbound".AsLocale("<i>{0}, target missing</i>", method);
    public static readonly LocaleText ActionNoMethod = "Inspector.ActionBinding.NoMethod".AsLocale("no method set yet, drop a method card");
    public static LocaleText ActionMissing(in LocaleText target, string method)
        => "Inspector.ActionBinding.Missing".AsLocale("{0} has no {1} that fits here", target, method);
    public static LocaleText ActionCardNoFit(string method) => "Inspector.ActionBinding.CardNoFit".AsLocale("{0} doesn't fit this action", method);
    public static readonly LocaleText ActionNotMethod = "Inspector.ActionBinding.NotMethod".AsLocale("it holds a value, not a method");

    public static readonly LocaleText HeldNothing = "Inspector.Held.Nothing".AsLocale("nothing is held");
    public static readonly LocaleText HeldOrb = "Inspector.Held.Orb".AsLocale("an orb carries a material, not a mesh");
    public static LocaleText HeldMeshes(string name, int count) => "Inspector.Held.Meshes".AsLocale("'{0}' holds {1} meshes; hold one part", name, count);
    public static LocaleText NoMesh(string name) => "Inspector.Held.NoMesh".AsLocale("'{0}' carries no mesh", name);
    public static LocaleText NoSound(string name) => "Inspector.Held.NoSound".AsLocale("'{0}' carries no sound", name);
    public static LocaleText NoTexture(string name) => "Inspector.Held.NoTexture".AsLocale("'{0}' carries no texture", name);
    public static LocaleText NoMaterial(string name) => "Inspector.Held.NoMaterial".AsLocale("'{0}' carries no material", name);
    public static LocaleText NoAsset(string name) => "Inspector.Held.NoAsset".AsLocale("'{0}' carries no asset", name);
    public static LocaleText NoKind(string name, string kind) => "Inspector.Held.NoKind".AsLocale("'{0}' carries no {1}", name, kind);

    public static LocaleText CardSlot(string name) => "Inspector.Card.Slot".AsLocale("{0} (slot)", name);
}
