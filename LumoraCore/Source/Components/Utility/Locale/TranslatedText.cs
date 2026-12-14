// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

// localise through a local drive while preserving English fallback for saves and replication
// external target writes become unlocalised text - xlinka
[ComponentCategory("Utility/Locale")]
public sealed class TranslatedText : Component, ILocaleListener
{
    public readonly LocalShowDrive<string> Target;
    public readonly Sync<string> Key;
    // shown when no table has the key, and the text itself when there is no key
    public readonly Sync<string> Fallback;
    // {0} {1} and so on, numbers written plainly like 3 or 0.5 so plural forms and number formats work
    public readonly SyncFieldList<string> Arguments;
    // a key here shows that argument translated too, its Arguments entry is the English
    public readonly SyncFieldList<string> ArgumentKeys;
    // looked up before the game's own tables
    public readonly SyncRef<Phrasebook> Phrasebook;

    private Phrasebook? _book;
    private SyncField<string>? _watched;
    private string? _shown;
    private bool _listening;
    private readonly Action<IChangeable> _argumentChanged;
    private readonly Action<IChangeable> _targetChanged;
    private readonly Action<Phrasebook> _bookChanged;

    public TranslatedText()
    {
        Target = new LocalShowDrive<string>(this);
        Key = new Sync<string>(this, string.Empty);
        Fallback = new Sync<string>(this, string.Empty);
        Arguments = new SyncFieldList<string>();
        ArgumentKeys = new SyncFieldList<string>();
        Phrasebook = new SyncRef<Phrasebook>(this);
        _argumentChanged = _ => Dirty();
        _targetChanged = OnTargetChanged;
        _bookChanged = _ => Dirty();
        HookList(Arguments);
        HookList(ArgumentKeys);
        // a phrasebook turning up after the link to it raises no change pass, only this
        Phrasebook.OnObjectAvailable += _ => Dirty();
    }

    // UI code goes through LocaleTextRegistry.Bind, it picks this for anything other machines see
    // plain text on a field nothing translates yet is just a write, a TranslatedText only comes for a key
    public static TranslatedText? Bind(IField<string> field, in LocaleText text)
    {
        if (field == null || field.IsDestroyed)
            return null;
        var slot = Helio.UI.LocaleTextRegistry.SlotOf(field);
        if (slot == null || slot.IsDestroyed)
            return null;

        var existing = slot.GetComponent<TranslatedText>(t => ReferenceEquals(t.Target.Target, field));
        if (existing == null)
        {
            if (!text.IsKey)
            {
                string plain = text.Resolve();
                if (field.Value != plain)
                    field.Value = plain;
                return null;
            }
            // what the field holds until the drive takes it, the same English every machine keeps under it after
            string english = LocaleManager.ResolveEnglish(in text);
            if (field.Value != english)
                field.Value = english;
            existing = slot.AttachComponent<TranslatedText>();
            existing.Target.DriveTarget(field);
        }
        existing.Set(in text);
        return existing;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Target.SetupValueSetHook(OnTargetWritten);
    }

    public override void OnStart()
    {
        base.OnStart();
        if (!_listening)
        {
            _listening = true;
            LocaleWatch.Add(World, this);
        }
        Show();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Show();
    }

    public void LocaleChanged()
    {
        if (!IsDestroyed)
            Show();
    }

    // the one write path, builds the text for this machine and the English kept underneath
    public void Show()
    {
        if (IsDestroyed)
            return;
        WatchBook(Phrasebook.Target);
        if (!Target.IsLinkValid || Target.Target is not SyncField<string> field)
        {
            Watch(null);
            return;
        }
        Watch(field);
        Target.Stored = Render(english: true);
        string shown = Render(english: false);
        _shown = shown;
        Target.SetValue(shown);
    }

    // sets what the field shows on every machine. Bind keeps the arguments in place so a count ticking over is one
    // field write, not a list rebuilt
    public void Set(in LocaleText text)
    {
        bool changed = _shown == null;
        string key = text.Key ?? string.Empty;
        if (Key.Value != key)
        {
            Key.Value = key;
            changed = true;
        }
        string fallback = text.Fallback ?? string.Empty;
        if (Fallback.Value != fallback)
        {
            Fallback.Value = fallback;
            changed = true;
        }

        var args = text.Args;
        int count = args?.Length ?? 0;
        bool anyKeyed = false;
        for (int i = 0; i < count; i++)
        {
            if (args![i] is LocaleText { IsKey: true, Args: null })
            {
                anyKeyed = true;
                break;
            }
        }
        changed |= Resize(Arguments, count);
        changed |= Resize(ArgumentKeys, anyKeyed ? count : 0);
        for (int i = 0; i < count; i++)
        {
            object? arg = args![i];
            string written;
            string argKey = string.Empty;
            if (arg is LocaleText nested)
            {
                if (nested.IsKey && nested.Args == null)
                {
                    argKey = nested.Key!;
                    written = nested.Fallback ?? string.Empty;
                }
                else
                {
                    // a keyed argument with its own arguments goes in as this machine reads it
                    written = nested.Resolve();
                }
            }
            else
            {
                written = ArgumentText(arg);
            }
            if (Arguments.GetElement(i).Value != written)
            {
                Arguments.GetElement(i).Value = written;
                changed = true;
            }
            if (anyKeyed && ArgumentKeys.GetElement(i).Value != argKey)
            {
                ArgumentKeys.GetElement(i).Value = argKey;
                changed = true;
            }
        }
        if (changed)
            Show();
    }

    // an argument as text every machine reads back the same, numbers in the invariant form
    public static string ArgumentText(object? arg) => arg switch
    {
        null => string.Empty,
        string s => s,
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => arg.ToString() ?? string.Empty,
    };

    // back to a number when it reads back exactly, so 3 picks a plural form and 0.5 shows as 0,5 in German
    public static object ArgumentValue(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole)
            && whole.ToString(CultureInfo.InvariantCulture) == text)
        {
            return whole;
        }
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
            && !double.IsNaN(real) && !double.IsInfinity(real)
            && (real.ToString("R", CultureInfo.InvariantCulture) == text || ((float)real).ToString("R", CultureInfo.InvariantCulture) == text))
        {
            return real;
        }
        return text!;
    }

    private string Render(bool english)
    {
        string key = Key.Value ?? string.Empty;
        string fallback = Fallback.Value ?? string.Empty;
        object?[]? args = BuildArgs(english);
        if (key.Length == 0)
            return LocaleFormat.Format(fallback, args, LocaleManager.BaseLocale);

        var book = Phrasebook.Target;
        if (book != null && book.IsDestroyed)
            book = null;
        if (english)
        {
            if (book != null && book.TryFind(key, LocaleManager.BaseLocale, out var bookLine, out var bookLanguage))
                return LocaleFormat.Format(bookLine, args, bookLanguage);
            // no arguments here so this is the English line as written
            string englishLine = LocaleManager.ResolveEnglish(new LocaleText(key, fallback, null));
            return LocaleFormat.Format(englishLine, args, LocaleManager.BaseLocale);
        }

        if (book != null && book.TryFind(key, LocaleManager.LookupLocale, out var line, out var lineLanguage))
            return LocaleManager.FormatLine(line, lineLanguage, args);
        if (LocaleManager.TryFindLine(key, out var pattern, out var language))
            return LocaleManager.FormatLine(pattern, language, args);
        return LocaleManager.FormatLine(fallback.Length > 0 ? fallback : key, LocaleManager.BaseLocale, args);
    }

    private object?[]? BuildArgs(bool english)
    {
        int count = Arguments.Count;
        if (count == 0)
            return null;
        var args = new object?[count];
        int keyed = ArgumentKeys.Count;
        for (int i = 0; i < count; i++)
        {
            string written = Arguments[i] ?? string.Empty;
            string? argKey = i < keyed ? ArgumentKeys[i] : null;
            if (!string.IsNullOrEmpty(argKey))
            {
                var nested = new LocaleText(argKey, written, null);
                args[i] = english ? LocaleManager.ResolveEnglish(nested) : nested.Resolve();
                continue;
            }
            args[i] = ArgumentValue(written);
        }
        return args;
    }

    // a write that isn't this drive's own. the English it already keeps, or what it shows, is a peer deriving the same
    // thing and changes nothing. anything else becomes plain text on every machine
    private void OnTargetWritten(SyncField<string> field, string value)
    {
        if (string.Equals(value, _shown, StringComparison.Ordinal) || string.Equals(value, Target.Stored, StringComparison.Ordinal))
            return;
        if (!Key.IsWriteAllowedQuietly() || !Fallback.IsWriteAllowedQuietly())
            return;
        Set(LocaleText.Plain(value));
    }

    // a full state or a write past the hook landed under the drive, show this machine's again
    private void OnTargetChanged(IChangeable changed)
    {
        if (_watched != null && !string.Equals(_watched.Value, _shown, StringComparison.Ordinal))
            Dirty();
    }

    private void Watch(SyncField<string>? field)
    {
        if (ReferenceEquals(field, _watched))
            return;
        if (_watched != null)
            _watched.Changed -= _targetChanged;
        _watched = field;
        if (field != null)
            field.Changed += _targetChanged;
    }

    private void WatchBook(Phrasebook? book)
    {
        if (ReferenceEquals(book, _book))
            return;
        if (_book != null)
            _book.LinesChanged -= _bookChanged;
        _book = book;
        if (book != null)
            book.LinesChanged += _bookChanged;
    }

    private void Dirty()
    {
        if (!IsDestroyed)
            MarkChangeDirty();
    }

    private void HookList(SyncFieldList<string> list)
    {
        list.ElementsAdded += (l, index, count) =>
        {
            for (int i = index; i < index + count && i < l.Count; i++)
                l.GetElement(i).Changed += _argumentChanged;
            Dirty();
        };
        list.ElementsRemoving += (l, index, count) =>
        {
            for (int i = index; i < index + count && i < l.Count; i++)
                l.GetElement(i).Changed -= _argumentChanged;
        };
        list.ElementsRemoved += (l, index, count) => Dirty();
    }

    private static bool Resize(SyncFieldList<string> list, int count)
    {
        if (list.Count == count)
            return false;
        while (list.Count > count)
            list.RemoveAt(list.Count - 1);
        while (list.Count < count)
            list.Add(string.Empty);
        return true;
    }

    // the field gets the English everyone else has under it back, unless something else drives it by now. a whole
    // panel closing skips it, laying out texts that are going anyway is wasted
    public override void OnPrepareDestroy()
    {
        if (Slot is { IsDestroyed: false } && Target.IsLinkValid && Target.Target is SyncField<string> { IsDestroyed: false } field
            && field.Parent is not Component { IsDestroyed: true } && Target.Stored != null)
        {
            Target.SetValue(Target.Stored);
        }
        base.OnPrepareDestroy();
    }

    public override void OnDestroy()
    {
        if (_listening)
        {
            _listening = false;
            LocaleWatch.Remove(World, this);
        }
        Watch(null);
        WatchBook(null);
        base.OnDestroy();
    }
}
