// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.Chat;
using Lumora.Core.Components.UI;

namespace Lumora.Core.Input;

// phone keyboard lift for flat panels, as a share of window height
// panel image and pointer plane both read it, so taps on a raised field still land
public static class KeyboardLift
{
    // gap kept above the keyboard and below the window top
    public const float Margin = 0.03f;
    private const float EaseRate = 14f;

    public static float Share { get; set; }

    // top/bottom as shares of window height from the top
    // a field too tall for the space left keeps its top in view, the first line is there
    public static float For(float fieldTop, float fieldBottom, float keyboardShare)
    {
        if (!(keyboardShare > 0f) || !float.IsFinite(fieldTop) || !float.IsFinite(fieldBottom))
            return 0f;
        float over = fieldBottom + Margin - (1f - keyboardShare);
        if (over <= 0f)
            return 0f;
        return System.MathF.Min(over, System.MathF.Max(0f, fieldTop - Margin));
    }

    public static float Ease(float current, float target, float delta)
    {
        float step = 1f - System.MathF.Exp(-EaseRate * System.MathF.Max(delta, 0f));
        float next = current + (target - current) * step;
        return System.MathF.Abs(target - next) < 0.001f ? target : next;
    }

    // rest span of a dash or chat box field with no lift
    // false for world fields, nothing can move a panel in the room
    public static bool TryRestingSpan(TextInput field, out float top, out float bottom)
    {
        top = bottom = 0f;
        var chat = DesktopChatBox.LocalInstance;
        if (chat != null && !chat.IsDestroyed && ReferenceEquals(chat.Input, field))
            return chat.TryFieldSpan(out top, out bottom);
        return field.Slot != null && TryRestingSpan(field.Slot, out top, out bottom);
    }

    public static bool TryRestingSpan(Slot field, out float top, out float bottom)
    {
        top = bottom = 0f;
        var dash = UserspaceDashboard.LocalInstance;
        if (dash == null || dash.IsDestroyed || !dash.IsOpen.Value || field.IsDestroyed)
            return false;
        var canvas = dash.Dashboard?.Canvas;
        if (canvas == null || !ReferenceEquals(field.GetComponentInParents<Canvas>(), canvas))
            return false;
        var root = canvas.Slot?.GetComponent<RectTransform>();
        var rect = field.GetComponent<RectTransform>();
        if (root == null || rect == null)
            return false;
        var whole = root.LocalComputeRect;
        if (!(whole.height > 0f))
            return false;
        var shown = rect.LocalComputeRect;
        var scroll = canvas.ScrollOffsetOf(field);
        float wholeTop = whole.y + whole.height;
        top = (wholeTop - (shown.y + shown.height + scroll.y)) / whole.height;
        bottom = (wholeTop - (shown.y + scroll.y)) / whole.height;
        return true;
    }
}
