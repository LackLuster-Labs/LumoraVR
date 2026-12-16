// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Import;

public static class ImportLocale
{
    public static readonly LocaleText Title = "Import.Dialog.Title".AsLocale("Import");
    public static readonly LocaleText Back = "Import.Dialog.Back".AsLocale("Back");
    public static readonly LocaleText Close = "Dialog.Close".AsLocale("Close");
    public static readonly LocaleText AsRaw = "Import.Dialog.AsRaw".AsLocale("As Raw File");
    public static readonly LocaleText Regular = "Import.Dialog.Regular".AsLocale("Regular");
    public static readonly LocaleText CantImportHere = "Import.Dialog.CantImportHere".AsLocale("Can't Import Here");
    public static readonly LocaleText NotSupported = "Import.Dialog.NotSupported".AsLocale("Not Supported Yet");
    public static readonly LocaleText NoWorld = "Import.Refusal.NoWorld".AsLocale("There is no world to import into.");
    public static readonly LocaleText NoSpawning = "Import.Refusal.NoSpawning".AsLocale("This world does not let you bring files in.");

    public static readonly LocaleText ImageTitle = "Import.Image.Title".AsLocale("Image Import");
    public static readonly LocaleText ImageQuestion = "Import.Image.Question".AsLocale("How should this image be imported?");
    public static readonly LocaleText ImageSkybox = "Import.Image.Skybox".AsLocale("As Skybox");
    public static readonly LocaleText ImageCubemap = "Import.Image.Cubemap".AsLocale("As Cubemap");

    public static readonly LocaleText ShaderTitle = "Import.Shader.Title".AsLocale("Shader Import");
    public static readonly LocaleText ShaderQuestion = "Import.Shader.Question".AsLocale("How should this shader be imported?");
    public static readonly LocaleText ShaderOrb = "Import.Shader.Orb".AsLocale("Material Orb");

    public static readonly LocaleText VideoTitle = "Import.Video.Title".AsLocale("Video Import");
    public static readonly LocaleText VideoQuestion = "Import.Video.Question".AsLocale("How should this video be imported?");
    public static readonly LocaleText VideoStereo = "Import.Video.Stereo".AsLocale("Stereo");
    public static readonly LocaleText VideoStereo360 = "Import.Video.Stereo360".AsLocale("Stereo 360");
    public static readonly LocaleText VideoStereo180 = "Import.Video.Stereo180".AsLocale("Stereo 180");
    public static readonly LocaleText VideoLeftEye = "Import.Video.LeftEye".AsLocale("Which half is the left eye?");
    public static readonly LocaleText VideoHorizontalLR = "Import.Video.HorizontalLR".AsLocale("Horizontal L|R");
    public static readonly LocaleText VideoHorizontalRL = "Import.Video.HorizontalRL".AsLocale("Horizontal R|L");
    public static readonly LocaleText VideoVerticalLR = "Import.Video.VerticalLR".AsLocale("Vertical L|R");
    public static readonly LocaleText VideoVerticalRL = "Import.Video.VerticalRL".AsLocale("Vertical R|L");
    public static readonly LocaleText VideoNoPlayback = "Import.Video.NoPlayback".AsLocale(
        "Video playback isn't supported yet.\nUse \"As Raw File\" to drop the file into the world.");

    public static readonly LocaleText FolderTitle = "Import.Folder.Title".AsLocale("Folder Import");

    public static readonly LocaleText ModelTitle = "Import.Model.Title".AsLocale("Model Import");
    public static readonly LocaleText ModelQuestion = "Import.Model.Question".AsLocale("How should this model be imported?");
    public static readonly LocaleText ModelVertexColor = "Import.Model.VertexColor".AsLocale("Vertex Color");
    public static readonly LocaleText ModelAdvanced = "Import.Model.Advanced".AsLocale("Advanced");
    public static readonly LocaleText ModelUnits = "Import.Model.Units".AsLocale("Units");
    public static readonly LocaleText ModelAuto = "Import.Model.Units.Auto".AsLocale("Auto");
    public static readonly LocaleText ModelHumanoid = "Import.Model.Units.Humanoid".AsLocale("Humanoid");
    public static readonly LocaleText ModelMeters = "Import.Model.Units.Meters".AsLocale("Meters");
    public static readonly LocaleText ModelMillimeters = "Import.Model.Units.Millimeters".AsLocale("Millimeters");
    public static readonly LocaleText ModelCentimeters = "Import.Model.Units.Centimeters".AsLocale("Centimeters");
    public static readonly LocaleText ModelInches = "Import.Model.Units.Inches".AsLocale("Inches");
    public static readonly LocaleText ModelFinalize = "Import.Model.Finalize".AsLocale("Finalize");
    public static readonly LocaleText ModelImport = "Import.Advanced.Import".AsLocale("Import Model");
}
