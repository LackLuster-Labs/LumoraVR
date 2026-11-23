// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Import;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// Clipboard imports must use the same permission gate as world Ctrl+V.
[ComponentCategory("Hidden")]
public sealed class PasteWidgetPreset : ActionWidgetPreset
{
    protected override string Title => WidgetLocale.Paste.Resolve();
    protected override string? Icon => "paste";
    protected override color IconTint => DashTheme.IconTeal;

    protected override string? Unavailable
    {
        get
        {
            if (ImportHandlers.Clipboard == null)
                return WidgetLocale.NoClipboard.Resolve();
            var world = FocusedWorld;
            if (world == null)
                return WidgetLocale.NoWorld.Resolve();
            if (world.State != World.WorldState.Running)
                return WidgetLocale.WorldLoading.Resolve();
            // the worlds spawn rule not hosting, a guest the world lets bring things in pastes like the host -xlinka
            return ImportDialog.SpawnRefusalLine(world) == null ? null : WidgetLocale.SpawningOff.Resolve();
        }
    }

    protected override void Invoke()
    {
        if (ClipboardImporter.Local is { IsDestroyed: false } local)
            local.Paste();
        else
            ImportHandlers.Clipboard?.Paste();
    }
}
