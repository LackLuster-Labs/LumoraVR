// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Assets;

// local:// clips are gathered by content hash on join - xlinka
[ComponentCategory("Assets")]
public sealed class AnimationProvider : StaticAssetProvider<AnimationAsset>, ICustomInspectorUI, IInspectorActionContextHandler
{
    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorUI.FixedRow(ui.Root, "Curves", InspectorUI.RowHeight, out var row, ui.Root);
        InspectorUI.RelayButton(row, this, "curves", AssetStatsLocale.EditCurves, 0f);
    }

    public void HandleInspectorAction(string argument, UIInteractionContext context)
    {
        if (argument == "curves")
            CurveStudioPanel.Open(this, null);
    }
}
