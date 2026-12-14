// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private ListingChoice? _graphicsPresetChoice;
    private int _graphicsPreset = int.MinValue;

    private void BuildGraphicsPresets()
    {
        _graphicsPresetChoice = _entries.Add("graphics", new ListingChoice("preset",
            "Settings.Graphics.Preset".AsLocale("Graphics quality"))
        {
            Options = GraphicsPresets.Labels,
            Read = () => GraphicsPresets.Current,
            Write = index =>
            {
                GraphicsPresets.Apply(index);
                RefreshGraphicsPreset();
                _entryView?.RefreshValues();
            },
            DetailText = "Settings.Graphics.Preset.Hint".AsLocale("Choose a preset, then adjust individual settings below. Lower quality reduces rendering cost."),
        });
        _graphicsPreset = int.MinValue;
        RefreshGraphicsPreset();
        if (GraphicsPolicy.IsAndroid)
        {
            _entries.Add("graphics", new ListingLabel("androidlimits",
                "Settings.Graphics.AndroidLimits".AsLocale("Android graphics limits"))
            {
                Kind = KindProse,
                DetailText = Engine.IsHandheld
                    ? "Settings.Graphics.AndroidLimits.Hint".AsLocale("Screen effects, reflection probes and local-light shadows are off. Textures are capped at 2048, anti-aliasing at 2x and render scale at 100%. Presets stay within these limits.")
                    : "Settings.Graphics.AndroidLimits.HeadsetHint".AsLocale("Screen effects, reflection probes and local-light shadows are off. Textures are capped at 2048 and anti-aliasing at 2x. Ultra uses 130% eye resolution for a sharper picture; higher resolution costs more GPU time."),
            });
        }
    }

    private void RefreshGraphicsPreset()
    {
        if (_graphicsPresetChoice == null)
            return;
        int current = GraphicsPresets.Current;
        if (_graphicsPreset == current)
            return;
        _graphicsPreset = current;
        _graphicsPresetChoice.LabelText = current == GraphicsPresets.Custom
            ? "Settings.Graphics.Preset.Custom".AsLocale("Graphics quality: Custom")
            : "Settings.Graphics.Preset".AsLocale("Graphics quality");
        _entries.Touch(_graphicsPresetChoice);
    }
}
