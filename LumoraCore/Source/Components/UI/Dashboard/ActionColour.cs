// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// every built-in action has a colour of its own, the same wherever it shows, so one colour always means one thing.
// twelve colours, spaced evenly by how far apart they look rather than by raw hue, with neighbours swapping between a
// light and a deep shade so even the two closest read as different. red and everything near it is kept for what
// destroys, removes, leaves or closes. within one dock, bar or ring page no two share one, check neighbours when adding
// one. the ring moves anything without its own onto a free one -xlinka
public static class ActionColour
{
    public const int Count = 12;

    // orange, gold, yellow, green, mint, cyan, sky, blue, periwinkle, purple, orchid, pink
    // even = light shade, odd = deep shade
    private const float FirstHue = 60f;
    private const float LastHue = 330f;

    // ring
    public const int Back = 5;
    public const int Previous = 2;
    public const int Next = 9;
    public const int Undo = 0;
    public const int Redo = 7;
    public const int Locomotion = 4;
    public const int Scaling = 10;
    public const int ResetScale = 11;
    public const int Calibrate = 8;
    public const int Avatar = 9;
    public const int EquipAvatar = 6;
    public const int CreateNew = 3;
    public const int UnequipTool = 1;
    public const int EquipTool = 5;
    public const int Inspector = 6;
    public const int Gizmo = 9;
    public const int Selection = 2;
    public const int AskToEdit = 8;
    public const int Duplicate = 4;
    // save to inventory and add to inventory are the same thing
    public const int Keep = 1;
    public const int PictureSave = 10;
    public const int PictureCopy = 6;
    public const int OpenFile = 2;
    public const int Profile = 7;
    public const int Jump = 4;
    public const int Report = 11;
    public const int Join = 7;
    public const int Host = 3;
    public const int Focus = 0;
    public const int Publish = 9;
    public const int Portal = 5;

    // dock, top to bottom
    public const int Workspace = 2;
    public const int Worlds = 7;
    public const int Groups = 11;
    public const int Friends = 4;
    public const int Inventory = 0;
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

    // chats, the friends one and the session one
    public const int Send = 4;

    // the row under someone's profile in Friends, beside Join, Friends for add and accept, red for decline
    public const int Invite = 10;
    public const int Unblock = 2;

    // inventory, shares waiting on a yes and the shared with me folder they land in
    public const int Incoming = 10;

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

    // nearest slot to an author's tint, false when its too grey to count as a colour or sits in the red kept for
    // destroying
    public static bool TrySlot(in color linear, out int slot, out bool red)
    {
        slot = 0;
        red = false;
        var (_, chroma, hue) = ToOklch(linear);
        if (chroma < 0.035f)
            return false;
        red = hue < FirstHue - 20f || hue > LastHue + 20f;
        float step = (LastHue - FirstHue) / (Count - 1);
        slot = (int)MathF.Round((System.Math.Clamp(hue, FirstHue, LastHue) - FirstHue) / step);
        return true;
    }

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

    private static (float L, float C, float H) ToOklch(in color linear)
    {
        float l = MathF.Cbrt(0.4122214708f * linear.r + 0.5363325363f * linear.g + 0.0514459929f * linear.b);
        float m = MathF.Cbrt(0.2119034982f * linear.r + 0.6806995451f * linear.g + 0.1073969566f * linear.b);
        float s = MathF.Cbrt(0.0883024619f * linear.r + 0.2817188376f * linear.g + 0.6299787005f * linear.b);
        float lightness = 0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s;
        float a = 1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s;
        float b = 0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s;
        float hue = MathF.Atan2(b, a) * 180f / MathF.PI;
        if (hue < 0f)
            hue += 360f;
        return (lightness, MathF.Sqrt(a * a + b * b), hue);
    }

    private static float Cube(float x) => x * x * x;
}
