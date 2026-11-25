// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Globalization;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Utility;

// Filled locally; language readouts never sync.
[ComponentCategory("Utility/Locale")]
public sealed class LanguageInfo : Component, ILocaleListener
{
    // de, pt-BR
    public readonly Sync<string> Code;
    // de, pt
    public readonly Sync<string> Language;
    // Deutsch
    public readonly Sync<string> NativeName;
    // German
    public readonly Sync<string> EnglishName;

    private readonly FieldDrive<string> _code;
    private readonly FieldDrive<string> _language;
    private readonly FieldDrive<string> _nativeName;
    private readonly FieldDrive<string> _englishName;
    private bool _listening;

    public LanguageInfo()
    {
        Code = new Sync<string>(this, string.Empty);
        Language = new Sync<string>(this, string.Empty);
        NativeName = new Sync<string>(this, string.Empty);
        EnglishName = new Sync<string>(this, string.Empty);
        _code = new FieldDrive<string>(this) { LocalValueOnly = true };
        _language = new FieldDrive<string>(this) { LocalValueOnly = true };
        _nativeName = new FieldDrive<string>(this) { LocalValueOnly = true };
        _englishName = new FieldDrive<string>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        DriveOwn(_code, Code);
        DriveOwn(_language, Language);
        DriveOwn(_nativeName, NativeName);
        DriveOwn(_englishName, EnglishName);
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

    private static void DriveOwn(FieldDrive<string> drive, Sync<string> field)
    {
        if (!ReferenceEquals(drive.Target, field))
            drive.DriveTarget(field);
    }

    private void Apply()
    {
        if (IsDestroyed)
            return;
        string code = LocaleManager.CurrentLocale;
        int at = LocaleManager.IndexOf(code);
        string native = at >= 0 ? LocaleManager.Available[at].NativeName : code;
        _code.SetValue(code);
        _language.SetValue(LocaleManager.MainLanguage(code));
        _nativeName.SetValue(native);
        _englishName.SetValue(EnglishNameOf(code, native));
    }

    // machines without culture data know no names, the native one stands in
    private static string EnglishNameOf(string code, string native)
    {
        if (string.Equals(code, PseudoLocale.Code, System.StringComparison.OrdinalIgnoreCase))
            return native;
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            if (!string.IsNullOrEmpty(culture.Name) && !string.IsNullOrEmpty(culture.EnglishName))
                return culture.EnglishName;
        }
        catch (CultureNotFoundException)
        {
        }
        return native;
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
