// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one colour per action everywhere. twelve of them spaced by how far apart they look and not by raw hue, neighbours swap
// between a light and a deep shade so even the closest two read apart. red and near red is only for what destroys,
// removes, leaves or closes. no two in one dock or bar share one, check the neighbours when adding - xlinka
public static class ActionColour
{
    public const int Count = 12;

    // orange, gold, yellow, green, mint, cyan, sky, blue, periwinkle, purple, orchid, pink
    // even = light shade, odd = deep shade
    private const float FirstHue = 60f;
    private const float LastHue = 330f;

    // dash and widget actions only, the round menus have a table of their own in RingColour
    public const int Calibrate = 8;
    public const int Avatar = 9;
    public const int Selection = 2;
    public const int Keep = 1;
    public const int PictureSave = 10;
    public const int Profile = 7;
    public const int Report = 11;
    public const int Join = 7;
    public const int Host = 3;
    public const int Focus = 0;
    public const int Publish = 9;
    public const int Portal = 5;
    public const int CopyWorldUrl = 2;

    // dock, top to bottom
    public const int Workspace = 2;
    public const int Worlds = 7;
    public const int Groups = 11;
    public const int Friends = 4;
    public const int Inventory = 0;
    public const int Market = 3;
    public const int Session = 9;
    public const int Desktop = 5;
    public const int Files = 1;
    public const int Settings = 8;

    // top bar, left to right after Profile. green is the live mic's alone up there
    public const int MicLive = 3;
    public const int AvatarStudio = 5;
    public const int Camera = 1;
    public const int StreamAudio = 10;
    public const int Paste = 0;
    public const int Freeform = 6;
    public const int EditWidgets = 2;
    public const int NewWorld = 9;
    public const int Logs = 4;
    public const int Debug = 11;
    public const int More = 8;

    // desk cards
    public const int Pose = 4;
    public const int Seated = 8;

    // quick menu, its home page shares one set of twelve with Worlds, Avatar, Friends, Inventory, MicLive and Seated
    public const int GoHome = 6;
    public const int Respawn = 10;
    public const int Safety = 5;
    public const int Nameplates = 2;
    public const int Volume = 11;
    public const int Messages = 6;
    public const int Requests = 2;
    public const int PeopleHere = 5;
    public const int Alerts = 11;

    // chats, the friends one and the session one
    public const int Send = 4;

    // the row under someone's profile in Friends, beside Join, Friends for add and accept, red for decline
    public const int Invite = 10;
    public const int Unblock = 2;

    // inventory, shares waiting on a yes and the shared with me folder they land in
    public const int Incoming = 10;

    // send to the team, one tile per kind of ticket, never side by side. a bug is a report
    public const int Bug = 11;
    public const int Feature = 1;
    public const int Proposal = 8;
    public const int SecurityProblem = 4;

    // window controls, pale so the app's own tile stays the loudest thing in its title bar
    public const int PopOut = 6;
    public const int Minimize = 2;
    public const int Fill = 10;

    public static color Destroy => DashTheme.Negative;

    public static float HueOf(int slot) => FirstHue + Wrap(slot) * (LastHue - FirstHue) / (Count - 1);

    public static bool IsLight(int slot) => Wrap(slot) % 2 == 0;

    // light enough to read as glyph ink and rims on the dark plates, comes out linear like every theme colour
    public static color Of(int slot) => IsLight(slot) ? Oklch(0.83f, 0.13f, HueOf(slot)) : Oklch(0.72f, 0.16f, HueOf(slot));

    public static color Pale(int slot) => Oklch(0.90f, 0.06f, HueOf(slot));

    internal static void PaintChip(SettingsChip chip, int slot)
    {
        var hue = Of(slot);
        chip.SetPaint(hue.WithAlpha(0.22f), hue.WithAlpha(0.32f), hue.WithAlpha(0.6f), DashTheme.GlyphInk(hue), 1.25f);
    }

    // same name, same colour, every session, for anything without one assigned
    public static int FromName(string? name)
    {
        uint hash = 2166136261;
        foreach (char c in (name ?? string.Empty).ToLowerInvariant())
        {
            hash ^= c;
            hash *= 16777619;
        }
        return (int)(hash % Count);
    }

    // comes out linear like the rest
    public static color Shade(float lightness, float chroma, float hue) => Oklch(lightness, chroma, hue);

    private static int Wrap(int slot) => ((slot % Count) + Count) % Count;

    private static color Oklch(float lightness, float chroma, float hue)
    {
        // pulled in until it fits the screen's colours, so no channel clips and shifts the hue
        for (int i = 0; i < 12; i++)
        {
            var (r, g, b) = ToLinear(lightness, chroma, hue);
            if (r >= 0f && r <= 1f && g >= 0f && g <= 1f && b >= 0f && b <= 1f)
                return new color(r, g, b, 1f);
            chroma *= 0.85f;
        }
        var (fr, fg, fb) = ToLinear(lightness, chroma, hue);
        return new color(System.Math.Clamp(fr, 0f, 1f), System.Math.Clamp(fg, 0f, 1f), System.Math.Clamp(fb, 0f, 1f), 1f);
    }

    private static (float R, float G, float B) ToLinear(float lightness, float chroma, float hue)
    {
        float angle = hue * MathF.PI / 180f;
        float a = chroma * MathF.Cos(angle);
        float b = chroma * MathF.Sin(angle);
        float l = Cube(lightness + 0.3963377774f * a + 0.2158037573f * b);
        float m = Cube(lightness - 0.1055613458f * a - 0.0638541728f * b);
        float s = Cube(lightness - 0.0894841775f * a - 1.2914855480f * b);
        return (4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s,
            -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s,
            -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s);
    }

    private static float Cube(float x) => x * x * x;
}
