// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Import;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// clipboard imports have to go through the same permission gate as Ctrl+V in the world
[ComponentCategory("Hidden")]
public sealed class PasteWidgetPreset : ActionWidgetPreset
{
    protected override string Title => WidgetLocale.Paste.Resolve();
    protected override string? Icon => "paste";
    protected override color IconTint => ActionColour.Of(ActionColour.Paste);

    protected override string? Unavailable => Why(FocusedWorld);

    protected override void Invoke() => Run();

    // the quick menu's paste asks the same, so both refuse alike
    internal static string? Why(World? world)
    {
        if (ImportHandlers.Clipboard == null)
            return WidgetLocale.NoClipboard.Resolve();
        if (world == null)
            return WidgetLocale.NoWorld.Resolve();
        if (world.State != World.WorldState.Running)
            return WidgetLocale.WorldLoading.Resolve();
        // the worlds spawn rule not hosting, a guest the world lets bring things in pastes like the host -xlinka
        return ImportPanel.SpawnRefusalLine(world) == null ? null : WidgetLocale.SpawningOff.Resolve();
    }

    internal static void Run()
    {
        if (ClipboardImporter.Local is { IsDestroyed: false } local)
            local.Paste();
        else
            ImportHandlers.Clipboard?.Paste();
    }
}
