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
    public static readonly LocaleText New = "Tools.Material.New".AsLocale("New Material");
    public static LocaleText ModeDetail(MaterialToolMode mode) => mode switch
    {
        MaterialToolMode.Area => "Tools.Material.Mode.Area.Detail".AsLocale("everything near the tip"),
        MaterialToolMode.Object => "Tools.Material.Mode.Object.Detail".AsLocale("everywhere that material is on the object"),
        MaterialToolMode.Scene => "Tools.Material.Mode.Scene.Detail".AsLocale("everywhere that material is in the world"),
        _ => "Tools.Material.Mode.Ray.Detail".AsLocale("the surface you point at"),
    };

    public static LocaleText Shape(ToolShape shape) => shape switch
    {
        ToolShape.Sphere => "CreateNew.Shape.Sphere".AsLocale("Sphere"),
        ToolShape.Cylinder => "CreateNew.Shape.Cylinder".AsLocale("Cylinder"),
        ToolShape.Cone => "CreateNew.Shape.Cone".AsLocale("Cone"),
        ToolShape.Capsule => "CreateNew.Shape.Capsule".AsLocale("Capsule"),
        ToolShape.Hull => "Tools.Shape.Hull".AsLocale("Hull"),
        _ => "CreateNew.Shape.Box".AsLocale("Box"),
    };
    public static readonly LocaleText HullDetail = "Tools.Shape.Hull.Detail".AsLocale("press points, get a solid");

    public static LocaleText HullPoint(float centimetres) => "Tools.Shape.HullPoint".AsLocale("Point {0:0.#} cm", centimetres);
    public static LocaleText HullMerge(float centimetres) => "Tools.Shape.HullMerge".AsLocale("Merge {0:0.#} cm", centimetres);
    public static readonly LocaleText Flat = "Tools.Shape.Flat".AsLocale("Flat");
    public static readonly LocaleText FlatDetail = "Tools.Shape.Flat.Detail".AsLocale("flat faces, hard edges");
    public static LocaleText SizeMetres(float metres) => "Tools.Shape.Size".AsLocale("Size {0:0.##} m", metres);

    public static readonly LocaleText ClearMeasurement = "Tools.Meter.Clear".AsLocale("Clear Measurement");
    public static LocaleText Shadows(ShadowType mode) => "Tools.Light.Shadows".AsLocale("Shadows: {0}", (mode switch
    {
        ShadowType.Hard => "Tools.Light.Shadows.Hard".AsLocale("Hard"),
        ShadowType.Soft => "Tools.Light.Shadows.Soft".AsLocale("Soft"),
        _ => "Tools.Light.Shadows.None".AsLocale("None"),
    }).Resolve());
    public static LocaleText Light(LightType kind) => kind switch
    {
        LightType.Directional => "CreateNew.Light.Directional".AsLocale("Directional"),
        LightType.Spot => "CreateNew.Light.Spot".AsLocale("Spot"),
        _ => "CreateNew.Light.Point".AsLocale("Point"),
    };
    public static readonly LocaleText PlaceBeside = "Tools.Duplicator.Beside".AsLocale("Place: Beside");
    public static readonly LocaleText PlaceInPlace = "Tools.Duplicator.InPlace".AsLocale("Place: In Place");
    public static readonly LocaleText NoCamera = "Tools.LeaveOut.NoCamera".AsLocale("you have no camera in this world");
    public static readonly LocaleText StoreRefused = "Tools.Mic.StoreRefused".AsLocale("the local store refused the clip");
}
