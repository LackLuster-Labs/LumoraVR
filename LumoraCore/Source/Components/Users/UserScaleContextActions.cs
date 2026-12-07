// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;

namespace Lumora.Core.Components;

// default scale comes from the worn avatar if theres one
[ComponentCategory("Users")]
public class UserScaleContextActions : ContextMenuOffer
{
    private const float ScaleTolerance = 0.01f;

    private static readonly float[] EnabledFill = { 0.10f, 0.28f, 0.14f, 0.92f };
    private static readonly float[] DisabledFill = { 0.32f, 0.10f, 0.10f, 0.92f };

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var userRoot = Slot?.ActiveUserRoot;
        if (userRoot == null)
            return;

        // like locomotion, hidden on a VR hand holding a tool, always there on desktop
        if (Engine.Current?.InputInterface?.IsVRActive == true && context?.HandHasTool(userRoot.Slot) == true)
            return;

        float defaultScale = AvatarScale.DefaultFor(userRoot);
        if (MathF.Abs(userRoot.GlobalScale - defaultScale) <= ScaleTolerance)
        {
            var locomotion = userRoot.GetRegisteredComponent<LocomotionController>()
                             ?? userRoot.Slot?.GetComponent<LocomotionController>();
            if (locomotion == null)
                return;

            var toggle = new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Colour = ActionColour.Scaling,
                IsToggle = true,
                KeepsOpen = true,
                OnPressed = _ =>
                {
                    if (!locomotion.IsDestroyed)
                        locomotion.ScalingEnabled.Value = !locomotion.ScalingEnabled.Value;
                },
                Refresh = item => ShowScaling(item, locomotion),
            };
            ShowScaling(toggle, locomotion);
            page.AddItem(toggle);
            return;
        }

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Colour = ActionColour.ResetScale,
            Label = UsersLocale.ResetScale.Resolve(),
            FillColor = new[] { 0.32f, 0.19f, 0.10f, 0.92f },
            OnPressed = _ =>
            {
                float before = userRoot.GlobalScale;
                // same clamp as the gesture, a role whose bounds exclude the default gets the nearest allowed scale
                // not a reset that snaps straight back
                var locomotion = userRoot.GetRegisteredComponent<LocomotionController>()
                                 ?? userRoot.Slot?.GetComponent<LocomotionController>();
                float target = locomotion?.ClampUserScale(defaultScale) ?? defaultScale;
                userRoot.ScaleTo(target, ResetSeconds);
                var undo = Slot?.GetComponent<UndoManager>()
                           ?? OwnParts.Component<UndoManager>(Slot?.ActiveUserRoot?.Slot);
                undo?.Record(new UserScaleUndoBatch(userRoot, before, target));
            },
        });
    }

    private const float ResetSeconds = 0.25f;

    private static bool ShowScaling(ContextMenuItem item, LocomotionController locomotion)
    {
        if (locomotion.IsDestroyed)
            return false;
        bool enabled = locomotion.ScalingEnabled.Value;
        string? detail = enabled && Engine.Current?.InputInterface?.IsVRActive == true ? UsersLocale.ScalingHint.Resolve() : null;
        if (item.Label.Length > 0 && item.IsToggled == enabled && item.Detail == detail)
            return false;
        item.IsToggled = enabled;
        item.Label = (enabled ? UsersLocale.ScalingOn : UsersLocale.ScalingOff).Resolve();
        item.FillColor = enabled ? EnabledFill : DisabledFill;
        item.Detail = detail;
        return true;
    }
}
