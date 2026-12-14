// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class CameraLocale
{
    public static readonly LocaleText NewRoute = "Camera.Route.New".AsLocale("New route");
    public static readonly LocaleText RouteRow = "Camera.Route.Row".AsLocale("Route: {0} stops, {1} s");
    public static readonly LocaleText RouteNeedsAnchors = "Camera.Route.NeedsAnchors".AsLocale("A route needs two anchors here");
    public static readonly LocaleText RouteRefused = "Camera.Route.Refused".AsLocale("This world does not let you add a route");
    public static readonly LocaleText AnchorsAndRoutes = "Camera.Route.Caption".AsLocale("Anchors and routes here");
    public static readonly LocaleText CameraRefused = "Camera.Director.CameraRefused".AsLocale("This world does not let you add a camera");
    public static readonly LocaleText AnchorRefused = "Camera.Director.AnchorRefused".AsLocale("This world does not let you add an anchor");
    public static readonly LocaleText ViewfinderKeys = "Camera.Viewfinder.Keys".AsLocale("Trigger: photo    B: timer");
    public static readonly LocaleText LetGoTimer = "Camera.Viewfinder.LetGoTimer".AsLocale("Let go to start the timer");
    public static readonly LocaleText LetGoPhoto = "Camera.Viewfinder.LetGoPhoto".AsLocale("Let go to take the photo");
}
