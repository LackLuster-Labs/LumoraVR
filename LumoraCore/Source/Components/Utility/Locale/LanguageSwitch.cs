// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Utility;

// Each peer sets the bool for its own language match; the output never syncs.
[ComponentCategory("Utility/Locale")]
public sealed class LanguageSwitch : Component, ILocaleListener
{
    public readonly FieldDrive<bool> Target;
    // de, pt-BR, several split by commas or spaces
    public readonly Sync<string> Languages;
    // de also takes de-AT and de-CH
    public readonly Sync<bool> IgnoreRegion;

    private bool _listening;

    private static readonly char[] Separators = { ',', ';', ' ', '\t', '\n', '\r' };

    public LanguageSwitch()
    {
        Target = new FieldDrive<bool>(this) { LocalValueOnly = true };
        Languages = new Sync<string>(this, string.Empty);
        IgnoreRegion = new Sync<bool>(this, true);
    }

    public override void OnStart()
    {
        base.OnStart();
        if (!_listening)
        {
            _listening = true;
            LocaleWatch.Add(World, this);
        }
        Apply();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Apply();
    }

    public void LocaleChanged()
    {
        if (!IsDestroyed)
            Apply();
    }

    public bool Matches(string? locale)
    {
        string current = (locale ?? string.Empty).Trim();
        if (current.Length == 0)
            return false;
        string currentMain = LocaleManager.MainLanguage(current);
        foreach (var part in (Languages.Value ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, current, StringComparison.OrdinalIgnoreCase))
                return true;
            if (IgnoreRegion.Value && string.Equals(LocaleManager.MainLanguage(part), currentMain, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void Apply()
    {
        if (IsDestroyed || !Target.IsLinkValid)
            return;
        Target.SetValue(Matches(LocaleManager.CurrentLocale));
    }

    public override void OnDestroy()
    {
        if (_listening)
        {
            _listening = false;
            LocaleWatch.Remove(World, this);
        }
        base.OnDestroy();
    }
}
