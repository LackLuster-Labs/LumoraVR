// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

public static class ToolMenuLocale
{
    public static readonly LocaleText ModeArea = "Tools.Material.Mode.Area".AsLocale("Mode: Area");
    public static readonly LocaleText ModeObject = "Tools.Material.Mode.Object".AsLocale("Mode: Object");
    public static readonly LocaleText ModeScene = "Tools.Material.Mode.Scene".AsLocale("Mode: Scene");
    public static readonly LocaleText ModeRay = "Tools.Material.Mode.Ray".AsLocale("Mode: Ray");
    public static LocaleText SizeCm(float centimetres) => "Tools.Material.Size".AsLocale("Size {0:0} cm", centimetres);
    public static readonly LocaleText Material = "Tools.Material.Material".AsLocale("Material");
    public static readonly LocaleText Edit = "Tools.Material.Edit".AsLocale("Edit");
    public static readonly LocaleText Copy = "Tools.Material.Copy".AsLocale("Copy");
    public static readonly LocaleText Convert = "Tools.Material.Convert".AsLocale("Convert");
    public static readonly LocaleText Eject = "Tools.Material.Eject".AsLocale("Eject");
    public static readonly LocaleText ConvertAll = "Tools.Material.ConvertAll".AsLocale("Convert All");
    public static readonly LocaleText New = "Tools.Material.New".AsLocale("New");

    public static LocaleText HullPoint(float centimetres) => "Tools.Shape.HullPoint".AsLocale("Point {0:0.#} cm", centimetres);
    public static LocaleText HullMerge(float centimetres) => "Tools.Shape.HullMerge".AsLocale("Merge {0:0.#} cm", centimetres);
    public static readonly LocaleText Flat = "Tools.Shape.Flat".AsLocale("Flat");
    public static LocaleText SizeMetres(float metres) => "Tools.Shape.Size".AsLocale("Size {0:0.##} m", metres);

    public static readonly LocaleText ClearMeasurement = "Tools.Meter.Clear".AsLocale("Clear Measurement");
    public static LocaleText Shadows(string mode) => "Tools.Light.Shadows".AsLocale("Shadows: {0}", mode);
    public static readonly LocaleText PlaceBeside = "Tools.Duplicator.Beside".AsLocale("Place: Beside");
    public static readonly LocaleText PlaceInPlace = "Tools.Duplicator.InPlace".AsLocale("Place: In Place");
    public static readonly LocaleText NoCamera = "Tools.LeaveOut.NoCamera".AsLocale("you have no camera in this world");
    public static readonly LocaleText StoreRefused = "Tools.Mic.StoreRefused".AsLocale("the local store refused the clip");
}
