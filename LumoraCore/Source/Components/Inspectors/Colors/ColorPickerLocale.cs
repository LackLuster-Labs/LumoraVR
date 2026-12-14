// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class ColorPickerLocale
{
    public static readonly LocaleText Title = "ColorPicker.Title".AsLocale("Color");
    public static readonly LocaleText Pick = "ColorPicker.Pick".AsLocale("Pick");
    public static readonly LocaleText PickArmed = "ColorPicker.PickArmed".AsLocale("Point + click");

    public static readonly LocaleText SectionPreview = "ColorPicker.Section.Preview".AsLocale("PREVIEW");
    public static readonly LocaleText SectionPicker = "ColorPicker.Section.Picker".AsLocale("PICKER");
    public static readonly LocaleText SectionChannels = "ColorPicker.Section.Channels".AsLocale("CHANNELS");
    public static readonly LocaleText SectionSwatches = "ColorPicker.Section.Swatches".AsLocale("SWATCHES");
    public static readonly LocaleText SectionGain = "ColorPicker.Section.Gain".AsLocale("INTENSITY");
    public static readonly LocaleText GainHint = "ColorPicker.Gain.Hint".AsLocale("Multiplies RGB without changing alpha. Type a value above 16 for a stronger colour.");
    public static readonly LocaleText GainInvalid = "ColorPicker.Gain.Invalid".AsLocale("Use a finite value of zero or more that keeps RGB within the supported range.");

    public static readonly LocaleText Remove = "ColorPicker.Remove".AsLocale("Remove");
    public static readonly LocaleText Done = "ColorPicker.Done".AsLocale("Done");
    public static readonly LocaleText RemoveHint = "ColorPicker.Hint.Remove".AsLocale("tap a saved chip to delete");
    public static readonly LocaleText ApplyHint = "ColorPicker.Hint.Apply".AsLocale("tap a chip to apply");
    public static readonly LocaleText Saved = "ColorPicker.Saved".AsLocale("Saved");
    public static readonly LocaleText Recent = "ColorPicker.Recent".AsLocale("Recent");

    public static readonly LocaleText Cancel = "ColorPicker.Cancel".AsLocale("Cancel");
    public static readonly LocaleText Save = "ColorPicker.Save".AsLocale("Save");
}
