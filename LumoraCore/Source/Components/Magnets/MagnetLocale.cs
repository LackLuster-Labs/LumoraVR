// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Magnets;

public static class MagnetLocale
{
    public static readonly LocaleText AttachedTo = "Inspector.Magnet.AttachedTo".AsLocale("Attached to");
    public static readonly LocaleText Loose = "Inspector.Magnet.Loose".AsLocale("loose");
    public static readonly LocaleText Carrier = "Inspector.Magnet.Carrier".AsLocale("Carrier");
    public static readonly LocaleText None = "Inspector.Magnet.None".AsLocale("none");
    public static readonly LocaleText Reach = "Inspector.Magnet.Reach".AsLocale("Reach");
    public static LocaleText WorldMetres(float metres) => "Inspector.Magnet.WorldMetres".AsLocale("{0} m world", metres.ToString("0.###"));
    public static readonly LocaleText SocketsInRange = "Inspector.Magnet.SocketsInRange".AsLocale("Sockets in range");
    public static readonly LocaleText NearestGuide = "Inspector.Magnet.NearestGuide".AsLocale("Nearest guide");
    public static LocaleText GuideOn(string guide, string? slot) => "Inspector.Magnet.GuideOn".AsLocale("{0} on {1}", guide, slot ?? string.Empty);
    public static readonly LocaleText State = "Inspector.Magnet.State".AsLocale("State");
    public static readonly LocaleText Settling = "Inspector.Magnet.Settling".AsLocale("settling");
    public static readonly LocaleText Carried = "Inspector.Magnet.Carried".AsLocale("carried");
    public static readonly LocaleText Idle = "Inspector.Magnet.Idle".AsLocale("idle");

    public static readonly LocaleText Holding = "Inspector.Socket.Holding".AsLocale("Holding");
    public static readonly LocaleText Empty = "Inspector.Socket.Empty".AsLocale("empty");
    public static readonly LocaleText AngleLimit = "Inspector.Socket.AngleLimit".AsLocale("Angle limit");
    public static readonly LocaleText AnyAngle = "Inspector.Socket.AnyAngle".AsLocale("any");
    public static LocaleText Degrees(float degrees) => "Inspector.Socket.Degrees".AsLocale("{0} deg", degrees.ToString("0.#"));
    public static readonly LocaleText Mode = "Inspector.Socket.Mode".AsLocale("Mode");
    public static readonly LocaleText AutoAttach = "Inspector.Socket.AutoAttach".AsLocale("auto-attach while carried");
    public static readonly LocaleText OnRelease = "Inspector.Socket.OnRelease".AsLocale("on release");
    public static readonly LocaleText InRange = "Inspector.Socket.InRange".AsLocale("In range");
}
