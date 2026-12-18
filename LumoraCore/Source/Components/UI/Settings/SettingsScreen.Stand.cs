// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// where the simple menu stands in a headset. a screen has nowhere to put it, so there these rows are not there at all
public sealed partial class SettingsScreen
{
    private const long StandOrder = -10;

    private readonly List<ListingItem> _standRows = new();
    private ListingAction? _standBack;

    private static bool StandMatters => EngineSettings.UiMode == EngineSettings.InterfaceMode.Simple
        && Engine.Current?.InputInterface?.IsVRActive == true;

    private void FollowStandRows()
    {
        if (_standBack != null)
            _standBack.Interactable = EngineSettings.MenuMoved;
        if (StandMatters == _standRows.Count > 0)
            return;
        if (_standRows.Count > 0)
        {
            foreach (var row in _standRows)
                _entries.Remove(InterfacePath, row.Key);
            _standRows.Clear();
            _standBack = null;
            return;
        }
        StandRow(new ListingChoice("smallmenuplace", "Settings.Interface.SmallMenu".AsLocale("Small menu"))
        {
            Options = new[]
            {
                "Settings.Interface.SmallMenu.OnHand".AsLocale("On my hand").Resolve(),
                "Settings.Interface.SmallMenu.InFront".AsLocale("In front of me").Resolve(),
            },
            Read = () => (int)EngineSettings.SmallMenuPlace,
            Write = index => EngineSettings.SmallMenuPlace = (EngineSettings.MenuPlace)index,
            DetailText = "Settings.Interface.SmallMenu.Hint".AsLocale("It opens on the hand you press the menu button with and the other hand points at it"),
        });
        StandRow(new ListingSlider("smallmenusize", "Settings.Interface.SmallMenuSize".AsLocale("Small menu size"))
        {
            Min = SettingsCatalog.SmallMenuSize.Min,
            Max = SettingsCatalog.SmallMenuSize.Max,
            Step = SettingsCatalog.SmallMenuSize.Step,
            Read = () => EngineSettings.SmallMenuSize,
            Write = v => EngineSettings.SmallMenuSize = v,
            Format = v => $"{v * 100f:0}%",
        });
        _standBack = new ListingAction("menuback", "Settings.Interface.BigMenuPlace".AsLocale("Place of the big menu"))
        {
            ButtonLabel = "Settings.Interface.BigMenuPlace.Back".AsLocale("Put it back"),
            DetailText = "Settings.Interface.BigMenuPlace.Hint".AsLocale(
                "Grip it to move it, grip it with both hands to change its size. This undoes both"),
            Interactable = EngineSettings.MenuMoved,
            Invoke = () =>
            {
                EngineSettings.PutMenuBack();
                FollowStandRows();
                _entryView?.RefreshValues();
            },
        };
        StandRow(_standBack);
    }

    private void StandRow(ListingItem row)
    {
        row.Order = StandOrder + _standRows.Count;
        _entries.Add(InterfacePath, row);
        _standRows.Add(row);
    }
}
