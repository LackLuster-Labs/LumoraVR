// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Import;

public static class PackageImportLocale
{
    public static readonly LocaleText Title = "PackageImport.Title".AsLocale("Package");
    public static readonly LocaleText Importing = "PackageImport.Importing".AsLocale("Importing");
    public static readonly LocaleText Converting = "PackageImport.Converting".AsLocale("Converting meshes and textures...");
    public static readonly LocaleText Imported = "PackageImport.Imported".AsLocale("Imported");
    public static readonly LocaleText Failed = "PackageImport.Failed".AsLocale("Import Failed");
    public static readonly LocaleText BroughtIn = "PackageImport.BroughtIn".AsLocale("BROUGHT IN");
    public static readonly LocaleText LeftBehind = "PackageImport.LeftBehind".AsLocale("LEFT BEHIND");
    public static readonly LocaleText Nothing = "PackageImport.Nothing".AsLocale("Nothing");
    public static readonly LocaleText Scripts = "PackageImport.Scripts".AsLocale("SCRIPTS");
    public static readonly LocaleText LogDetails = "PackageImport.LogDetails".AsLocale("Log Details");
    public static readonly LocaleText NoFile = "PackageImport.NoFile".AsLocale("No package file was given.");
    public static readonly LocaleText Reading = "PackageImport.Reading".AsLocale("Reading Package");
    public static readonly LocaleText ReadingBody = "PackageImport.Reading.Body".AsLocale("Reading the package and working out what converts...");
    public static readonly LocaleText CantRead = "PackageImport.CantRead".AsLocale("Cannot Read Package");
    public static readonly LocaleText UnknownError = "PackageImport.UnknownError".AsLocale("Unknown error.");
    public static readonly LocaleText Contents = "PackageImport.Contents".AsLocale("Package Contents");
    public static readonly LocaleText CarriedOver = "PackageImport.CarriedOver".AsLocale("CARRIED OVER");
    public static readonly LocaleText NotCarriedOver = "PackageImport.NotCarriedOver".AsLocale("NOT CARRIED OVER");
    public static readonly LocaleText ImportPackage = "PackageImport.ImportPackage".AsLocale("Import Package");
    public static readonly LocaleText CreateCloudVariables = "PackageImport.CreateCloudVariables".AsLocale("Create cloud variables on import");
    public static readonly LocaleText CreateCloudVariablesHint = "PackageImport.CreateCloudVariables.Hint".AsLocale("When off, missing variables are not created. Imported components and scripts keep their paths so you can set them up later.");
    public static readonly LocaleText CreateCloudVariablesOn = "PackageImport.CreateCloudVariables.On".AsLocale("Create cloud variables: On");
    public static readonly LocaleText CreateCloudVariablesOff = "PackageImport.CreateCloudVariables.Off".AsLocale("Create cloud variables: Off");
    public static readonly LocaleText Untitled = "PackageImport.Untitled".AsLocale("Untitled package");

    public static LocaleText SlotsAndComponents(int slots, int components)
        => "PackageImport.SlotsAndComponents".AsLocale("{0, plural, one {# slot} other {# slots}}, {1, plural, one {# component} other {# components}}", slots, components);
    public static LocaleText MeshesAndTextures(int meshes, int textures, int audio)
        => "PackageImport.MeshesAndTextures".AsLocale(
            "{0, plural, one {# mesh} other {# meshes}}, {1, plural, one {# texture} other {# textures}}{2, plural, =0 {} one {, # audio clip} other {, # audio clips}}",
            meshes, textures, audio);
    public static LocaleText Unmatched(int count)
        => "PackageImport.Unmatched".AsLocale("{0, plural, one {# component with no equivalent} other {# components with no equivalent}}", count);
    public static LocaleText AssetsFailed(int count)
        => "PackageImport.AssetsFailed".AsLocale("{0, plural, one {# asset failed to convert} other {# assets failed to convert}}", count);
    public static LocaleText ScriptsMade(int made, int running)
        => "PackageImport.ScriptsMade".AsLocale("{0, plural, one {# node graph became a script} other {# node graphs became scripts}}, {1} ready to run", made, running);
    public static LocaleText NodesCarried(int count)
        => "PackageImport.NodesCarried".AsLocale("{0, plural, one {# node carried over} other {# nodes carried over}}", count);
    public static LocaleText NodesMissing(int count)
        => "PackageImport.NodesMissing".AsLocale("{0, plural, one {# node with no equivalent yet:} other {# nodes with no equivalent yet:}}", count);
    public static LocaleText MoreKinds(int count)
        => "PackageImport.MoreKinds".AsLocale("  and {0} more kinds (Log Details)", count);
    public static LocaleText Pruned(int count)
        => "PackageImport.Pruned".AsLocale("{0, plural, one {# empty slot pruned.} other {# empty slots pruned.}}", count);
    public static LocaleText Maps(int percent) => "PackageImport.Maps".AsLocale("{0}% of components map", percent);
    public static LocaleText OfCount(int part, int whole) => "PackageImport.OfCount".AsLocale("{0} of {1}", part, whole);
    public static LocaleText NodesBecomeScripts(int nodes)
        => "PackageImport.NodesBecomeScripts".AsLocale("Node graphs become scripts ({0} nodes).", nodes);
    public static LocaleText OursDoes(int parts)
        => "PackageImport.OursDoes".AsLocale("{0} parts our own systems already do (nameplate, hands, touch, away), so they are left out.", parts);
    public static LocaleText NodeSlotsPruned(int slots)
        => "PackageImport.NodeSlotsPruned".AsLocale("{0, plural, one {# slot that only held nodes is pruned.} other {# slots that only held nodes are pruned.}}", slots);
    public static LocaleText Described(int components, int meshes, int textures, int audio)
        => "PackageImport.Described".AsLocale(
            "{0, plural, one {# component} other {# components}}{1, plural, =0 {} one {, # mesh} other {, # meshes}}{2, plural, =0 {} one {, # texture} other {, # textures}}{3, plural, =0 {} one {, # audio clip} other {, # audio clips}}",
            components, meshes, textures, audio);
    public static LocaleText NoShaderMatch(int count) => "PackageImport.NoShaderMatch".AsLocale("Shaders with no match: {0}", count);
    public static LocaleText NoEquivalent(int count) => "PackageImport.NoEquivalent".AsLocale("No equivalent yet: {0}", count);
}
