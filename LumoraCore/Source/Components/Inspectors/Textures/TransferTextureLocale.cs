// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Shared rows bind LocaleText. Result text resolves on the pressing peer.
public static class TransferTextureLocale
{
    public static readonly LocaleText Title = "TransferTextureWizard.Title".AsLocale("Transfer Textures");

    public static readonly LocaleText RoleFrom = "TransferTextureWizard.Role.From".AsLocale("FROM · the one you set up");
    public static readonly LocaleText RoleTo = "TransferTextureWizard.Role.To".AsLocale("TO · the newer version");
    public static readonly LocaleText DropFrom = "TransferTextureWizard.Drop.From".AsLocale("Drop the old avatar's slot card here.");
    public static readonly LocaleText DropTo = "TransferTextureWizard.Drop.To".AsLocale("Drop the new avatar's slot card here.");
    public static readonly LocaleText Nothing = "TransferTextureWizard.Card.Nothing".AsLocale("Nothing yet");
    public static readonly LocaleText Clear = "TransferTextureWizard.Clear".AsLocale("Clear");
    public static readonly LocaleText Swap = "TransferTextureWizard.Swap".AsLocale("Swap");
    public static readonly LocaleText LookAgain = "TransferTextureWizard.LookAgain".AsLocale("Look again");
    public static readonly LocaleText ClearPicks = "TransferTextureWizard.ClearPicks".AsLocale("Forget my picks");

    public static LocaleText CardStats(int renderers, int slots, int textures) => "TransferTextureWizard.Card.Stats".AsLocale(
        "{0, plural, one {# renderer} other {# renderers}} · {1, plural, one {# material slot} other {# material slots}} · {2, plural, one {# texture} other {# textures}}",
        renderers, slots, textures);

    public static readonly LocaleText Intro = "TransferTextureWizard.Intro".AsLocale(
        "Drop the avatar you already set up on From and its newer version on To. Every material slot on the new one gets a match you can change, then one press copies the materials and textures across.");

    public static LocaleText Summary(int matched, int total, int unmatched, int leftOver) => "TransferTextureWizard.Summary".AsLocale(
        "{0} of {1} new slots matched · {2, plural, =0 {none without a match} one {# without a match} other {# without a match}} · {3, plural, =0 {nothing left over} one {# old renderer left over} other {# old renderers left over}}",
        matched, total, unmatched, leftOver);

    public static readonly LocaleText Same = "TransferTextureWizard.Refuse.Same".AsLocale("From and To are the same avatar. Drop two different ones.");
    public static readonly LocaleText Nested = "TransferTextureWizard.Refuse.Nested".AsLocale("One avatar is inside the other. Use two separate avatars.");
    public static readonly LocaleText NeedBoth = "TransferTextureWizard.Refuse.NeedBoth".AsLocale("Nothing changed: drop an avatar on From and one on To first.");
    public static readonly LocaleText NothingToDo = "TransferTextureWizard.Refuse.Nothing".AsLocale("Nothing changed: every slot is skipped or has nothing to take.");

    public static LocaleText Protected(string owner, string avatar) => "TransferTextureWizard.Refuse.Protected".AsLocale(
        "{0} protects {1}, so its materials and textures stay on it. Nothing was copied.", owner, avatar);

    public static LocaleText ProtectedBroken(string avatar) => "TransferTextureWizard.Refuse.Broken".AsLocale(
        "The Avatar Protection on {0} doesn't check out, so nothing comes off it. Nothing was copied.", avatar);

    public static LocaleText ToProtected(string avatar, string owner) => "TransferTextureWizard.Refuse.ToProtected".AsLocale(
        "{0} is protected by {1}. Only they can change it.", avatar, owner);

    public static LocaleText ToMarked(string avatar) => "TransferTextureWizard.Refuse.Marked".AsLocale("{0} is marked untouchable.", avatar);

    public static LocaleText NeedsYes(string avatar, string person) => "TransferTextureWizard.Refuse.NeedsYes".AsLocale(
        "{0} is part of {1}. Ask them first, nothing changes on it until they say yes.", avatar, person);

    public static LocaleText SessionRefuses(string avatar) => "TransferTextureWizard.Refuse.Session".AsLocale(
        "The session doesn't let you change {0}.", avatar);

    public static LocaleText CantCopy(string kind) => "TransferTextureWizard.Refuse.CantCopy".AsLocale(
        "Nothing changed: a {0} can't be copied into this world.", kind);

    public static LocaleText AskToChange(string person, string avatar) => "TransferTextureWizard.Ask".AsLocale(
        "Ask {0} to let you change {1}", person, avatar);

    public static LocaleText SlotsSection(int count) => "TransferTextureWizard.Section.Slots".AsLocale("Slots on the new avatar ({0})", count);
    public static LocaleText LeftSection(int count) => "TransferTextureWizard.Section.Left".AsLocale("Left on the old avatar ({0})", count);
    public static readonly LocaleText NoSlots = "TransferTextureWizard.List.None".AsLocale("The new avatar draws nothing here.");
    public static readonly LocaleText ColumnNew = "TransferTextureWizard.Column.New".AsLocale("New slot");
    public static readonly LocaleText ColumnTakes = "TransferTextureWizard.Column.Takes".AsLocale("Takes from the old avatar");

    public static LocaleText SlotName(string renderer, int index) => "TransferTextureWizard.Slot".AsLocale("{0} · slot {1}", renderer, index);
    public static LocaleText WholeName(string renderer) => "TransferTextureWizard.Slot.Whole".AsLocale("{0} · whole mesh", renderer);
    public static LocaleText RestName(string renderer) => "TransferTextureWizard.Slot.Rest".AsLocale("{0} · other surfaces", renderer);
    public static LocaleText Now(string material) => "TransferTextureWizard.Now".AsLocale("now: {0}", material);
    public static readonly LocaleText NowNothing = "TransferTextureWizard.Now.Nothing".AsLocale("now: nothing");
    public static readonly LocaleText Unnamed = "TransferTextureWizard.Unnamed".AsLocale("unnamed");
    public static LocaleText FromWhere(LocaleText slot) => "TransferTextureWizard.From".AsLocale("from {0}", slot);
    public static readonly LocaleText NoMatch = "TransferTextureWizard.Row.NoMatch".AsLocale("No match. Pick one, or it stays as it is.");
    public static readonly LocaleText Skipped = "TransferTextureWizard.Row.Skipped".AsLocale("Skipped. It stays as it is.");
    public static readonly LocaleText EmptySource = "TransferTextureWizard.Row.Empty".AsLocale("That old slot has no material, so this one stays as it is.");
    public static LocaleText More(int count) => "TransferTextureWizard.More".AsLocale("+{0}", count);
    public static readonly LocaleText Change = "TransferTextureWizard.Change".AsLocale("Change");
    public static readonly LocaleText Skip = "TransferTextureWizard.Skip".AsLocale("Skip");
    public static readonly LocaleText Restore = "TransferTextureWizard.Restore".AsLocale("Put back");

    public static readonly LocaleText ByPath = "TransferTextureWizard.By.Path".AsLocale("same place");
    public static readonly LocaleText ByName = "TransferTextureWizard.By.Name".AsLocale("same name");
    public static readonly LocaleText ByMesh = "TransferTextureWizard.By.Mesh".AsLocale("same mesh");
    public static readonly LocaleText ByShape = "TransferTextureWizard.By.Shape".AsLocale("same shape");
    public static readonly LocaleText ByIndex = "TransferTextureWizard.By.Index".AsLocale("in order");
    public static readonly LocaleText ByMaterialName = "TransferTextureWizard.By.MaterialName".AsLocale("material name");
    public static readonly LocaleText ByPick = "TransferTextureWizard.By.Pick".AsLocale("your pick");
    public static LocaleText Joined(LocaleText first, LocaleText second) => "TransferTextureWizard.Joined".AsLocale("{0} · {1}", first, second);

    public static LocaleText LeftSlots(int count) => "TransferTextureWizard.Left.Slots".AsLocale(
        "{0, plural, one {# slot} other {# slots}}, nothing new takes from it", count);

    public static LocaleText PickTitle(LocaleText slot) => "TransferTextureWizard.Pick.Title".AsLocale("What goes on {0}?", slot);
    public static readonly LocaleText Automatic = "TransferTextureWizard.Pick.Auto".AsLocale("Automatic");
    public static readonly LocaleText SkipThis = "TransferTextureWizard.Pick.Skip".AsLocale("Skip this slot");
    public static readonly LocaleText Back = "TransferTextureWizard.Pick.Back".AsLocale("Back");
    public static readonly LocaleText UseThis = "TransferTextureWizard.Pick.Use".AsLocale("Use this");
    public static readonly LocaleText InUse = "TransferTextureWizard.Pick.InUse".AsLocale("In use");
    public static readonly LocaleText PickNone = "TransferTextureWizard.Pick.None".AsLocale("The old avatar draws nothing to take from.");

    public static LocaleText TransferButton(int slots) => "TransferTextureWizard.Transfer".AsLocale(
        "{0, plural, =0 {Nothing to transfer} one {Transfer # slot} other {Transfer # slots}}", slots);

    public static LocaleText Done(int materials, int textures, int skipped) => "TransferTextureWizard.Done".AsLocale(
        "{0, plural, one {# material} other {# materials}} and {1, plural, one {# texture} other {# textures}} copied, {2, plural, one {# slot} other {# slots}} skipped.",
        materials, textures, skipped);

    public static LocaleText DoneBlocks(int count) => "TransferTextureWizard.Done.Blocks".AsLocale(
        "{0, plural, one {# property block} other {# property blocks}} copied.", count);

    public static LocaleText DoneOthers(int count) => "TransferTextureWizard.Done.Others".AsLocale(
        "{0, plural, one {# other asset} other {# other assets}} copied with them.", count);

    public static LocaleText DoneAlready(int count) => "TransferTextureWizard.Done.Already".AsLocale(
        "{0, plural, one {# slot already had its own copy} other {# slots already had their own copy}}.", count);

    public static LocaleText DoneLinks(int count) => "TransferTextureWizard.Done.Links".AsLocale(
        "{0, plural, one {# link still points} other {# links still point}} at the old avatar, nothing on the new one matches it.", count);

    public static LocaleText DoneKept(int count) => "TransferTextureWizard.Done.Kept".AsLocale(
        "{0, plural, one {# shader graph stays} other {# shader graphs stay}} on the old avatar, a graph only copies with its object.", count);

    public static LocaleText UndoStep(string from, string to) => "TransferTextureWizard.Undo".AsLocale("Transfer textures: {0} to {1}", from, to);

    public static readonly LocaleText DropRefused = "TransferTextureWizard.Drop.Refused".AsLocale(
        "That can't be used here. Drop the avatar itself, not a person or the whole world.");
}
