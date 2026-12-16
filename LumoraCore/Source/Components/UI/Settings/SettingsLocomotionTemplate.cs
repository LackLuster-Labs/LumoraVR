// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsLocomotionTemplate : SettingsRowTemplate
{
    private readonly SettingsScreen _screen;

    // modules arrive with the avatar after the first list measure, a new line count re-measures
    private int _measuredFor;

    public SettingsLocomotionTemplate(SettingsFonts fonts, SettingsScreen screen) : base(fonts) => _screen = screen;

    protected override float ControlHeight(ListingItem item)
    {
        _measuredFor = Pickable(_screen, null);
        return SettingsSegments.BlockHeight(Fit, _measuredFor);
    }

    private static int Pickable(SettingsScreen screen, List<LocomotionModule>? into)
    {
        into?.Clear();
        var locomotion = screen.GetLocalLocomotionController();
        if (locomotion == null)
            return 0;
        int count = 0;
        foreach (var module in locomotion.Modules)
        {
            if (module == null || module.IsDestroyed)
                continue;
            if (string.IsNullOrEmpty(module.DisplayName) || module.DisplayName == "None")
                continue;
            into?.Add(module);
            count++;
        }
        return count;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        return new LocomotionRow
        {
            Shell = shell,
            Segments = new SettingsSegments(SettingsSegments.Strip(shell.Control), Fonts),
            Screen = _screen,
            Template = this,
        };
    }

    private sealed class LocomotionRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required SettingsSegments Segments;
        public required SettingsScreen Screen;
        public required SettingsLocomotionTemplate Template;

        private readonly List<LocomotionModule> _modules = new();

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);

            Pickable(Screen, _modules);
            var locomotion = Screen.GetLocalLocomotionController();
            var fit = Template.Fit;
            if (fit != null && SettingsSegments.BlockHeight(fit, _modules.Count) != SettingsSegments.BlockHeight(fit, Template._measuredFor))
                fit.MarkStale();

            ListingStyle.SetActive(Segments.Slot, _modules.Count > 0);
            Segments.Grow(_modules.Count, Pick);
            Segments.Layout(fit, _modules.Count);
            for (int i = 0; i < _modules.Count; i++)
            {
                var module = _modules[i];
                bool usable = locomotion != null && locomotion.IsModuleUsable(module);
                bool active = usable && locomotion != null && ReferenceEquals(locomotion.ActiveModule, module);
                Segments.Paint(i, LocomotionContextActions.NameOf(module), active, usable);
            }
        }

        public override void Unbind() => Shell.Unbind();

        private void Pick(int index)
        {
            if (index >= 0 && index < _modules.Count)
                Screen.SelectLocomotionModule(_modules[index]);
        }
    }
}
