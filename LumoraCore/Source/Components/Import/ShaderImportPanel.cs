// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed class ShaderImportPanel : ImportPanel
{
    protected override LocaleText TitleText => ImportLocale.ShaderTitle;

    protected override void OpenRoot(UIBuilder ui)
    {
        var body = SetupSection(ui, ImportLocale.ShaderQuestion, backButton: false);
        SetupGrid(body);
        GridButton(body, ImportLocale.ShaderOrb, RunImport, primary: true, icon: "material");
        GridButton(body, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
    }

    public void RunImport()
    {
        if (!CanInteract || RefuseSpawn()) return;
        Logger.Debug($"ShaderImportPanel: importing {Paths.Count} shader file(s) as material orbs");
        ImportDispatcher.SpawnShaderOrbs(Paths, ResolveTargetWorld(), Slot.GlobalPosition, Slot.GlobalRotation);
        Slot.Destroy();
    }
}
