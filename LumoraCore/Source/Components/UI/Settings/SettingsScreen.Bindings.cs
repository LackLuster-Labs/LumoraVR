// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    internal void OpenBindingEditor(InputAction action, InputDeviceKind[] devices)
    {
        var map = Engine.Current?.InputInterface?.Actions;
        var host = ModalHost.For(Slot);
        if (IsDestroyed || _activeCategory != "controls" || !action.Rebindable || devices.Length == 0
            || map == null || host == null || host.IsOpen)
            return;
        CancelPendingRebind();
        PumpRebindCapture();

        var bindings = new List<InputBinding>();
        foreach (var binding in action.Bindings)
            if (Array.IndexOf(devices, binding.Control.Device) >= 0)
                bindings.Add(binding);

        string deviceName = (devices[0] switch
        {
            InputDeviceKind.Gamepad => "Settings.Controls.Gamepad".AsLocale("Gamepad"),
            InputDeviceKind.VRController => "Settings.Controls.BindingDeviceVR".AsLocale("VR controllers"),
            _ => "Settings.Controls.BindingDeviceDesktop".AsLocale("Keyboard / mouse"),
        }).Resolve();
        var request = new ModalRequest
        {
            Title = "Settings.Controls.BindingEditor".AsLocale("Bindings for {0}", action.Label),
            Message = bindings.Count == 0
                ? "Settings.Controls.NoBindings".AsLocale("{0}\nNo bindings yet. Use Add binding to assign a button.", deviceName)
                : "Settings.Controls.BindingEditorHint".AsLocale("{0}\nAdd binding keeps the existing buttons. Choose a binding to remove it.", deviceName),
            SearchChoices = bindings.Count > 0,
            CloseOnChoice = true,
            Invoker = Slot,
            ChoiceChanged = index =>
            {
                if (!IsDestroyed && _activeCategory == "controls" && index >= 0 && index < bindings.Count)
                    AskRemoveBinding(action, bindings[index], devices);
            },
            Completed = result =>
            {
                if (IsDestroyed || _activeCategory != "controls")
                    return;
                if (result.Index == 1)
                    BeginRebind(action, devices, addBinding: true);
                else if (result.Index == 2)
                    BeginRebind(action, devices);
            },
        };
        foreach (var binding in bindings)
        {
            string direction = action.Kind == InputActionKind.Digital ? string.Empty
                : (binding.Scale < 0f ? "-" : "+") + (binding.Target == BindingAxis.Auto ? string.Empty : binding.Target.ToString());
            request.AddChoice(binding.Describe(), direction);
        }
        request.AddOption("Modal.Cancel".AsLocale("Cancel"));
        request.AddOption("Settings.Controls.AddBinding".AsLocale("Add binding"), ModalOptionStyle.Accent);
        if (bindings.Count > 0)
            request.AddOption("Settings.Controls.ReplaceBindings".AsLocale("Replace bindings"));
        host.Open(request);
    }

    private void AskRemoveBinding(InputAction action, InputBinding binding, InputDeviceKind[] devices)
    {
        ModalHost.Confirm(Slot,
            "Settings.Controls.RemoveBindingTitle".AsLocale("Remove binding?"),
            "Settings.Controls.RemoveBindingMessage".AsLocale("Remove {0} from {1}? Other bindings will stay.", binding.Describe(), action.Label),
            "Settings.Controls.RemoveBinding".AsLocale("Remove binding"), () =>
            {
                if (IsDestroyed || _activeCategory != "controls")
                    return;
                var map = Engine.Current?.InputInterface?.Actions;
                if (map?.RemoveBinding(action, binding) != true)
                    return;
                PersistBindings();
                _controlsStatus = "Settings.Controls.RemovedBinding".AsLocale("Removed {0} from {1}.", binding.Describe(), action.Label);
                _entryView?.RefreshValues();
                OpenBindingEditor(action, devices);
            });
    }
}
