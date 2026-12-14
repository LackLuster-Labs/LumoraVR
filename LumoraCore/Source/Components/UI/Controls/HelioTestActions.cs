// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// methods, not closures, so the actions save as element + method refs and survive duplication
// a cloned panel's controls drive the clone's status line, not the original's -xlinka
[ComponentCategory("Hidden")]
public sealed class HelioTestActions : Component
{
    public readonly SyncRef<Text> Status;

    public HelioTestActions()
    {
        Status = new SyncRef<Text>(this);
    }

    [SyncMethod]
    public void OnLaserPressed(Button button, UIInteractionContext context)
    {
        SetStatus("Helio.Test.Clicked".AsLocale("Clicked {0}", DateTime.Now.ToString("HH:mm:ss")));
    }

    [SyncMethod]
    public void OnCheckboxChanged(Checkbox checkbox, bool value)
    {
        SetStatus(value ? "Helio.Test.CheckboxOn".AsLocale("Checkbox on") : "Helio.Test.CheckboxOff".AsLocale("Checkbox off"));
    }

    [SyncMethod]
    public void OnSliderChanged(Slider slider, float value)
    {
        SetStatus("Helio.Test.Slider".AsLocale("Slider {0}", value.ToString("0.00")));
    }

    private void SetStatus(in LocaleText text)
    {
        var status = Status.Target;
        if (status != null)
            LocaleTextRegistry.Bind(status, in text);
    }
}
