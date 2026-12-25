// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Import;

public static class UnityImportLocale
{
    public static readonly LocaleText Title = "Import.Unity.Title".AsLocale("Unity Package");
    public static readonly LocaleText Unpacking = "Import.Unity.Unpacking".AsLocale("Unpacking the package and finding its avatars and models...");
    public static LocaleText BringingIn(string? name) => "Import.Unity.BringingIn".AsLocale("Bringing in {0}...", name ?? string.Empty);
    public static readonly LocaleText Empty = "Import.Unity.Empty".AsLocale("The package holds no model or avatar to bring in.");
    public static LocaleText NotUnity(string reason) => "Import.Unity.NotUnity".AsLocale("The file is not a readable Unity package: {0}", reason);

    public static LocaleText ModelsMaterialsTextures(int models, int materials, int textures)
        => "Import.Unity.ModelsMaterialsTextures".AsLocale(
            "{0, plural, one {# model} other {# models}}, {1, plural, one {# material} other {# materials}}, {2, plural, one {# texture} other {# textures}}",
            models, materials, textures);
    public static LocaleText ClipsAndControllers(int clips, int controllers)
        => "Import.Unity.ClipsAndControllers".AsLocale(
            "{0, plural, one {# animation clip} other {# animation clips}}, {1, plural, one {# animator controller} other {# animator controllers}}",
            clips, controllers);
    public static LocaleText Shaders(int count)
        => "Import.Unity.Shaders".AsLocale("{0, plural, one {# shader} other {# shaders}} (the materials using them are converted to ours)", count);
    public static LocaleText Scripts(int count) => "Import.Unity.Scripts".AsLocale("{0, plural, one {# script} other {# scripts}}", count);

    public static readonly LocaleText Worlds = "Import.Unity.Worlds".AsLocale("Worlds");
    public static readonly LocaleText Scenes = "Import.Unity.Scenes".AsLocale("Scenes");
    public static readonly LocaleText OlderScenes = "Import.Unity.OlderScenes".AsLocale("Older and work-in-progress");
    public static readonly LocaleText Prefabs = "Import.Unity.Prefabs".AsLocale("Prefabs");
    public static readonly LocaleText ModelFiles = "Import.Unity.ModelFiles".AsLocale("Model files");
    public static LocaleText ListingCount(in LocaleText title, int entries)
        => "Import.Unity.Listing.Count".AsLocale("{0} ({1})", title, entries);
    public static LocaleText ListingInFiles(in LocaleText title, int entries, int files)
        => "Import.Unity.Listing.InFiles".AsLocale("{0} ({1} in {2, plural, one {# file} other {# files}})", title, entries, files);
    public static LocaleText ListingInScenes(in LocaleText title, int entries, int scenes)
        => "Import.Unity.Listing.InScenes".AsLocale("{0} ({1} in {2, plural, one {# scene} other {# scenes}})", title, entries, scenes);

    public static readonly LocaleText ReadingSetup = "Import.Unity.ReadingSetup".AsLocale("Reading Setup");
    public static LocaleText ReadingHow(string source, string name)
        => "Import.Unity.ReadingHow".AsLocale("Reading how {0} sets up {1}...", source, name);
    public static LocaleText SetupUnreadable(string reason) => "Import.Unity.SetupUnreadable".AsLocale("The setup could not be read: {0}", reason);

    public static readonly LocaleText Avatar = "Import.Unity.Avatar".AsLocale("Avatar");
    public static readonly LocaleText Model = "Import.Unity.Model".AsLocale("Model");
    public static readonly LocaleText World = "Import.Unity.World".AsLocale("World");
    public static LocaleText From(string path) => "Import.Unity.From".AsLocale("From {0}", path);
    public static LocaleText OwnMeshes(int meshes)
        => "Import.Unity.OwnMeshes".AsLocale("{0, plural, one {# mesh made in the project} other {# meshes made in the project}}, no model file", meshes);
    public static LocaleText ModelFile(string file) => "Import.Unity.ModelFile".AsLocale("Model file {0}", file);
    public static LocaleText PlacedModels(int count, string names)
        => "Import.Unity.PlacedModels".AsLocale("{0, plural, one {# more model placed in it} other {# more models placed in it}}: {1}", count, names);
    public static LocaleText MaterialsSet(int count)
        => "Import.Unity.MaterialsSet".AsLocale("{0, plural, one {# material set in the project} other {# materials set in the project}}", count);
    public static LocaleText SwitchedOff(int count)
        => "Import.Unity.SwitchedOff".AsLocale("{0, plural, one {# part switched off} other {# parts switched off}}", count);
    public static readonly LocaleText HasDescriptor = "Import.Unity.HasDescriptor".AsLocale("Has an avatar descriptor.");
    public static readonly LocaleText HasRig = "Import.Unity.HasRig".AsLocale("Has a humanoid rig.");
    public static LocaleText FuryLinks(int count)
        => "Import.Unity.LinksDetected".AsLocale("{0, plural, one {# armature link found} other {# armature links found}}", count);
    public static LocaleText FuryToggles(int count)
        => "Import.Unity.FuryToggles".AsLocale("{0, plural, one {# VRCFury toggle} other {# VRCFury toggles}} (into the avatar's menu)", count);
    public static LocaleText FuryGestures(int count)
        => "Import.Unity.FuryGestures".AsLocale("{0, plural, one {# VRCFury gesture set} other {# VRCFury gesture sets}} (read from your fingers)", count);
    public static LocaleText Constraints(int count)
        => "Import.Unity.Constraints".AsLocale("{0, plural, one {# constraint} other {# constraints}}", count);
    public static LocaleText BodySolvers(int count)
        => "Import.Unity.BodySolvers".AsLocale("{0, plural, one {# body solver} other {# body solvers}} (the creature follows the body through them)", count);
    public static LocaleText FuryLeftBehind(string features) => "Import.Unity.FuryLeftBehind".AsLocale("Not carried: VRCFury {0}", features);
    public static readonly LocaleText AsAvatar = "Import.Unity.AsAvatar".AsLocale("Import as Avatar");
    public static readonly LocaleText AsObject = "Import.Unity.AsObject".AsLocale("Import as Object");

    public static readonly LocaleText WorldHere = "Import.Unity.WorldHere".AsLocale("Opens as a world of its own. Brought into this world instead, its arrival point lands on the floor where you stand.");
    public static readonly LocaleText WorldScripts = "Import.Unity.WorldScripts".AsLocale("Scripts that came with their source become node graphs. What they need that Loom does not have yet stays as placeholder cards, and the rest stays as the file left it.");
    public static LocaleText ScriptsConverted(int placed, int clean, int placeholders)
        => "Import.Unity.ScriptsConverted".AsLocale(
            "{0, plural, one {# script became nodes} other {# scripts became nodes}}, {1, plural, one {# graph compiles} other {# graphs compile}} clean, {2, plural, one {# call is a placeholder} other {# calls are placeholders}} for now",
            placed, clean, placeholders);
    public static LocaleText ScriptsLifted(int behaviours, int programs)
        => "Import.Unity.ScriptsLifted".AsLocale(
            "{0, plural, one {# script} other {# scripts}} with only {1, plural, one {# compiled program} other {# compiled programs}} came in from the program itself",
            behaviours, programs);
    public static LocaleText ScriptsWithoutSource(int programs, int speeds, int placeholders)
        => "Import.Unity.ScriptsWithoutSource".AsLocale(
            "{0, plural, one {# program came} other {# programs came}} with no script of its own: {1, plural, one {# sets} other {# set}} the walking speeds, {2, plural, one {# stays a placeholder card} other {# stay placeholder cards}}",
            programs, speeds, placeholders);
    public static LocaleText WorldLive(int sounds, int animators, int canvases, int wired)
        => "Import.Unity.WorldLive".AsLocale(
            "{0, plural, one {# sound source} other {# sound sources}}, {1, plural, one {# animator} other {# animators}} and {2, plural, one {# canvas} other {# canvases}} came in working, {3, plural, one {# control call is wired} other {# control calls are wired}} to the scripts",
            sounds, animators, canvases, wired);
    public static LocaleText AnimatorUnread(string why) => "Import.Unity.AnimatorUnread".AsLocale("An animator's controller could not be read and stays still ({0}).", why);
    public static LocaleText SoundUnstored(string path, string why) => "Import.Unity.SoundUnstored".AsLocale("{0}: the sound could not be stored ({1}).", path, why);
    public static LocaleText WorldObjects(int objects, int drawn) => "Import.Unity.WorldObjects".AsLocale("{0} objects, {1} drawn", objects, drawn);
    public static readonly LocaleText OpenAsNewWorld = "Import.Unity.OpenAsNewWorld".AsLocale("Open as New World");
    public static readonly LocaleText ImportWorld = "Import.Unity.ImportWorld".AsLocale("Import Into This World");
    public static readonly LocaleText NoNewWorld = "Import.Unity.NoNewWorld".AsLocale("A new world could not be started.");

    public static LocaleText SurfacesMatched(int count)
        => "Import.Unity.SurfacesMatched".AsLocale("{0, plural, one {# surface wears its Unity material} other {# surfaces wear the Unity materials}}", count);
    public static LocaleText SurfacesUnmatched(int count)
        => "Import.Unity.SurfacesUnmatched".AsLocale("{0} kept the model file's own", count);
    public static LocaleText Textures(int count) => "Import.Unity.Textures".AsLocale("{0, plural, one {# texture} other {# textures}}", count);
    public static LocaleText MoreModels(int count)
        => "Import.Unity.MoreModels".AsLocale("{0, plural, one {# more model placed in it} other {# more models placed in it}}", count);
    public static LocaleText Chains(int chains, int colliders)
        => "Import.Unity.Chains".AsLocale("{0, plural, one {# bone chain} other {# bone chains}}, {1, plural, one {# collider} other {# colliders}}", chains, colliders);
    public static LocaleText ChainsSkipped(int chains, int colliders, int skipped)
        => "Import.Unity.ChainsSkipped".AsLocale(
            "{0, plural, one {# bone chain} other {# bone chains}}, {1, plural, one {# collider} other {# colliders}} ({2} could not be placed)",
            chains, colliders, skipped);
    public static readonly LocaleText Visemes = "Import.Unity.Visemes".AsLocale("Lip sync shapes set from the descriptor");
    public static LocaleText Links(int links) => "Import.Unity.LinksApplied".AsLocale("{0, plural, one {# armature link applied} other {# armature links applied}}", links);
    public static LocaleText LinksSkipped(int links, int skipped)
        => "Import.Unity.LinksIncomplete".AsLocale("{0} armature links applied; {1} could not be fully applied", links, skipped);
    public static LocaleText LinkBones(int matched, int merged, int kept)
        => "Import.Unity.LinkBones".AsLocale("{0} bone pairs linked; {1} copies merged, {2} retained", matched, merged, kept);
    public static LocaleText LinkNotApplied(string name)
        => "Import.Unity.LinkNotApplied".AsLocale("Armature link on {0} could not be fully applied. Check its clothing and target bones.", name);
    public static LocaleText LinkNoProp(string name, string bone)
        => "Import.Unity.LinkNoProp".AsLocale("Armature link on {0}: its own bone {1} is not in the import.", name, bone);
    public static LocaleText LinkNoTarget(string name, string bone)
        => "Import.Unity.LinkNoTarget".AsLocale("Armature link on {0}: the avatar has no {1} bone to link to.", name, bone);
    public static LocaleText LinkOntoItself(string name, string bone)
        => "Import.Unity.LinkOntoItself".AsLocale("Armature link on {0}: its target {1} is inside the clothing itself.", name, bone);
    public static LocaleText LinkNoMatch(string name, string target)
        => "Import.Unity.LinkNoMatch".AsLocale("Armature link on {0}: none of its bones match a bone under {1}.", name, target);
    public static LocaleText LinkBonesLeft(string name, string target, string bones)
        => "Import.Unity.LinkBonesLeft".AsLocale("Armature link on {0}: these bones could not move onto {1}: {2}", name, target, bones);
    public static LocaleText SkinBindingInvalid(string mesh, string bone)
        => "Import.Unity.SkinBindingInvalid".AsLocale("{0}: bone {1} has no valid skin binding. This mesh needs attention.", mesh, bone);
    public static LocaleText SkinBindingAmbiguous(string mesh, string bone)
        => "Import.Unity.SkinBindingAmbiguous".AsLocale("{0}: more than one object matches bone {1}. Its skin binding could not be verified.", mesh, bone);
    public static LocaleText BinaryAsset(string path)
        => "Import.Unity.BinaryAsset".AsLocale("{0} is saved in binary form without the layout of its fields, so the materials, animations and menus inside it were left out. Exporting the project with text asset serialisation brings them across.", path);
    public static LocaleText ParameterTwice(string name, string first, string other)
        => "Import.Unity.ParameterTwice".AsLocale("The avatar's parameter list names {0} twice with different starting values, {1} then {2}. The first one is used.", name, first, other);
    public static LocaleText TextureFormat(string file, string format)
        => "Import.Unity.TextureFormat".AsLocale("{0}: its pixels are stored as {1}, which cannot be read yet, so the texture was left off.", file, format);
    public static LocaleText TextureType(string file, string extension)
        => "Import.Unity.TextureType".AsLocale("{0}: {1} textures cannot be read yet, so it was left off.", file, extension);
    public static LocaleText TextureUnreadable(string file)
        => "Import.Unity.TextureUnreadable".AsLocale("{0}: the texture saved inside it could not be read, so it was left off.", file);
    public static LocaleText NoHandPoser(bool left, int fingers, string hand)
        => "Import.Unity.NoHandPoser".AsLocale(
            "{0, select, left {Left hand} other {Right hand}}: {1, plural, =0 {no fingers} one {only one finger} other {only # fingers}} it can bend found under {2}, two are needed, so its fingers will not follow yours.",
            left ? "left" : "right", fingers, hand);
    public static readonly LocaleText VisemesWithoutMesh = "Import.Unity.VisemesWithoutMesh".AsLocale(
        "The descriptor's lip sync shapes are on no mesh this import could tie them to, so the mouth does not move as the wearer talks.");
    public static LocaleText VisemesFoundByShapes(string mesh) => "Import.Unity.VisemesFoundByShapes".AsLocale(
        "The descriptor names lip sync shapes but no mesh, so they move the mouth on {0}, the one mesh carrying them all.", mesh);
    public static LocaleText Switches(int count)
        => "Import.Unity.Switches".AsLocale("{0, plural, one {# switch in the avatar's menu} other {# switches in the avatar's menu}}", count);
    public static LocaleText Dials(int count)
        => "Import.Unity.Dials".AsLocale("{0, plural, one {# dial in the avatar's menu} other {# dials in the avatar's menu}}", count);
    public static LocaleText Pads(int count)
        => "Import.Unity.Pads".AsLocale("{0, plural, one {# pad in the avatar's menu} other {# pads in the avatar's menu}}", count);
    public static LocaleText Gestures(int count)
        => "Import.Unity.Gestures".AsLocale("{0, plural, one {# hand gesture} other {# hand gestures}}", count);
    public static LocaleText Contacts(int count)
        => "Import.Unity.Contacts".AsLocale("{0, plural, one {# touch reaction} other {# touch reactions}} (headpats, boops)", count);
    public static LocaleText ClipsConverted(int count)
        => "Import.Unity.ClipsConverted".AsLocale("{0, plural, one {# animation clip converted} other {# animation clips converted}}", count);
    public static LocaleText ScreenCanvases(int count)
        => "Import.Unity.ScreenCanvases".AsLocale("{0, plural, one {# canvas sits} other {# canvases sit}} on each person's own view instead of in the room", count);
    public static LocaleText MirrorsShared(string names)
        => "Import.Unity.MirrorsShared".AsLocale("These switch their mirror for everyone, as they hold more than the mirror: {0}", names);
    public static LocaleText LiveControllers(int count)
        => "Import.Unity.LiveControllers".AsLocale("{0, plural, one {# live animator controller} other {# live animator controllers}}", count);
    public static LocaleText PostUnseen(string names)
        => "Import.Unity.PostUnseen".AsLocale("Post processing the world's camera does not take is left out: {0}", names);
    public static LocaleText PostOff(string names)
        => "Import.Unity.PostOff".AsLocale("Post processing switched off in the package is left out: {0}", names);
    public static LocaleText PostNothing(string names)
        => "Import.Unity.PostNothing".AsLocale("Post processing with nothing that comes in yet is left out: {0}", names);
    public static LocaleText PostMeshShape(string names)
        => "Import.Unity.PostMeshShape".AsLocale("Post processing zones shaped by a mesh are left out: {0}", names);
    public static LocaleText PostWaiting(string effects)
        => "Import.Unity.PostWaiting".AsLocale("Post processing effects that do not come in yet: {0}", effects);
    public static LocaleText PostUnread(string settings)
        => "Import.Unity.PostUnread".AsLocale("Colour grading settings that do not come in: {0}", settings);
    public static LocaleText PostFilmic(string names)
        => "Import.Unity.PostFilmic".AsLocale("Drawn with the Filmic tone curve in place of the package's own: {0}", names);
    public static LocaleText PostFalloff(string names)
        => "Import.Unity.PostFalloff".AsLocale("These zones fade in a straight line where the package faded them on a curve: {0}", names);
    public static LocaleText PostUnreadEffects(string settings)
        => "Import.Unity.PostUnreadEffects".AsLocale("Post processing settings that do not come in: {0}", settings);
    public static LocaleText PostBloomApproximate(string names)
        => "Import.Unity.PostBloomApproximate".AsLocale("Bloom strength and spread come in close but not exact: {0}", names);
    public static LocaleText PostScreenApproximate(string names)
        => "Import.Unity.PostScreenApproximate".AsLocale("Vignette and depth of field come in close but not exact: {0}", names);
    public static LocaleText PostDepthDesktop(string names)
        => "Import.Unity.PostDepthDesktop".AsLocale("Depth of field shows on desktop and on cameras, never in a headset: {0}", names);
    public static LocaleText PostShapesBoxed(string names)
        => "Import.Unity.PostShapesBoxed".AsLocale("Zones made of several colliders come in as one box round them: {0}", names);
    public static LocaleText PostApproximate(string names)
        => "Import.Unity.PostApproximate".AsLocale("Full range colour grading comes in close but not exact: {0}", names);
    public static readonly LocaleText Another = "Import.Unity.Another".AsLocale("Another");

    public static LocaleText Family(int count, in LocaleText family) => "Import.Unity.Family".AsLocale("{0} {1}", count, family);
    public static readonly LocaleText Poiyomi = "Import.Unity.Family.Poiyomi".AsLocale("Poiyomi as toon");
    public static readonly LocaleText LilToon = "Import.Unity.Family.LilToon".AsLocale("lilToon as toon");
    public static readonly LocaleText ChanToon = "Import.Unity.Family.ChanToon".AsLocale("UTS as toon");
    public static readonly LocaleText MToon = "Import.Unity.Family.MToon".AsLocale("MToon as toon");
    public static readonly LocaleText Xiexe = "Import.Unity.Family.Xiexe".AsLocale("Xiexe as toon");
    public static readonly LocaleText Toon = "Import.Unity.Family.Toon".AsLocale("toon");
    public static readonly LocaleText Standard = "Import.Unity.Family.Standard".AsLocale("Standard as PBS");
    public static readonly LocaleText StandardSpecular = "Import.Unity.Family.StandardSpecular".AsLocale("Standard Specular as PBS");
    public static readonly LocaleText Unlit = "Import.Unity.Family.Unlit".AsLocale("unlit");
    public static readonly LocaleText UnknownShader = "Import.Unity.Family.Unknown".AsLocale("unknown shader as PBS");
}
