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

        var locomotion = Locomotion(userRoot);
        bool scaled = IsScaled(userRoot);
        if (!scaled)
        {
            if (locomotion == null)
                return;

            var toggle = new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Colour = RingColour.Scaling,
                IconPath = "scale",
                Word = UsersLocale.Scaling.Resolve(),
                Hint = RingHints.Scaling.Resolve(),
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
        }
        else
        {
            var reset = new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Colour = RingColour.ResetScale,
                IconPath = "refresh",
                Label = UsersLocale.ResetScale.Resolve(),
                FillColor = new[] { 0.32f, 0.19f, 0.10f, 0.92f },
                OnPressed = _ => ResetScale(userRoot),
                Refresh = item => ShowReset(item, locomotion),
            };
            ShowReset(reset, locomotion);
            page.AddItem(reset);
        }

        // beside them while theres a size of their own to keep, and always while locked so it can come off - xlinka
        if (locomotion != null && (locomotion.ScaleLocked.Value || scaled && locomotion.ScalingEnabled.Value))
        {
            var hold = new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Colour = RingColour.ScaleLock,
                IconPath = "lock",
                Word = UsersLocale.ScaleLock.Resolve(),
                Hint = RingHints.ScaleLock.Resolve(),
                IsToggle = true,
                KeepsOpen = true,
                OnPressed = _ =>
                {
                    if (!locomotion.IsDestroyed)
                        locomotion.ScaleLocked.Value = !locomotion.ScaleLocked.Value;
                },
                Refresh = item => ShowLock(item, locomotion),
            };
            ShowLock(hold, locomotion);
            page.AddItem(hold);
        }
    }

    public static bool IsScaled(UserRoot? userRoot)
        => userRoot is { IsDestroyed: false } && MathF.Abs(userRoot.GlobalScale - AvatarScale.DefaultFor(userRoot)) > ScaleTolerance;

    public static bool IsLocked(UserRoot? userRoot)
        => userRoot is { IsDestroyed: false } && Locomotion(userRoot) is { IsDestroyed: false } locomotion && locomotion.ScaleLocked.Value;

    private static LocomotionController? Locomotion(UserRoot userRoot)
        => userRoot.GetRegisteredComponent<LocomotionController>() ?? userRoot.Slot?.GetComponent<LocomotionController>();

    // call it on that user's own world update. a reset is a size of its own, so the lock on the old one comes off
    // with it - xlinka
    public static void ResetScale(UserRoot userRoot)
    {
        if (userRoot.IsDestroyed)
            return;
        float before = userRoot.GlobalScale;
        float defaultScale = AvatarScale.DefaultFor(userRoot);
        var locomotion = Locomotion(userRoot);
        if (locomotion is { IsDestroyed: false } && locomotion.ScaleLocked.Value)
            locomotion.ScaleLocked.Value = false;
        // same clamp as the gesture, a role whose bounds exclude the default gets the nearest allowed scale
        // not a reset that snaps straight back
        float target = locomotion?.ClampUserScale(defaultScale) ?? defaultScale;
        userRoot.ScaleTo(target, ResetSeconds);
        OwnParts.Component<UndoManager>(userRoot.Slot)?.Record(new UserScaleUndoBatch(userRoot, before, target));
    }

    private const float ResetSeconds = 0.25f;

    private static bool ShowScaling(ContextMenuItem item, LocomotionController locomotion)
    {
        if (locomotion.IsDestroyed)
            return false;
        bool enabled = locomotion.ScalingEnabled.Value;
        // a lock holds the grips, no grip both on the hub while its on
        string? detail = enabled && !locomotion.ScaleLocked.Value && Engine.Current?.InputInterface?.IsVRActive == true
            ? UsersLocale.ScalingHint.Resolve() : null;
        if (item.Label.Length > 0 && item.IsToggled == enabled && item.Detail == detail)
            return false;
        item.IsToggled = enabled;
        item.Label = (enabled ? UsersLocale.ScalingOn : UsersLocale.ScalingOff).Resolve();
        item.FillColor = enabled ? EnabledFill : DisabledFill;
        item.Detail = detail;
        return true;
    }

    private static bool ShowLock(ContextMenuItem item, LocomotionController locomotion)
    {
        if (locomotion.IsDestroyed)
            return false;
        bool locked = locomotion.ScaleLocked.Value;
        if (item.Label.Length > 0 && item.IsToggled == locked)
            return false;
        item.IsToggled = locked;
        item.Label = (locked ? UsersLocale.ScaleLocked : UsersLocale.ScaleUnlocked).Resolve();
        return true;
    }

    // the hub says a reset takes the lock off too, while there is one
    private static bool ShowReset(ContextMenuItem item, LocomotionController? locomotion)
    {
        bool locked = locomotion is { IsDestroyed: false } && locomotion.ScaleLocked.Value;
        string hint = (locked ? RingHints.ResetScaleLocked : RingHints.ResetScale).Resolve();
        if (item.Hint == hint)
            return false;
        item.Hint = hint;
        return true;
    }
}
