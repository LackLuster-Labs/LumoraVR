// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components.UI.Boards;

// entries are synced and the look is built from them in local slots on every machine, so the open page, search and scroll
// are local to every user - xlinka
public abstract partial class WritingSurface : Component
{
    // canvas units, PanelScale metres each
    public readonly Sync<float2> Size = new();
    // empty shows what kind of board it is
    public readonly Sync<string> Caption = new(string.Empty);
    public readonly Sync<BoardAccess> Access = new();
    // account id or hashed machine id of the owner, see KeyOf
    public readonly Sync<string> OwnerKey = new(string.Empty);
    public readonly Sync<string> OwnerName = new(string.Empty);
    public readonly SyncRef<Slot> Store = new();

    private readonly Dictionary<string, BoardEntry> _entries = new(StringComparer.Ordinal);
    private readonly List<BoardEntry> _twins = new();
    private int _writing;

    // true while a write from this machine is still going through the fields
    internal bool IsWriting => _writing > 0;

    internal abstract float2 StartSize { get; }
    internal abstract float2 LeastSize { get; }
    protected abstract string StoreName { get; }
    protected abstract LocaleText KindName { get; }

    public string ShownName => string.IsNullOrWhiteSpace(Caption.Value) ? KindName.Resolve() : Caption.Value;

    public override void OnAttach()
    {
        base.OnAttach();
        Size.Value = StartSize;
        var me = World?.LocalUser;
        OwnerKey.Value = KeyOf(me);
        OwnerName.Value = me?.UserName.Value ?? string.Empty;
        if (Slot.GetComponent<Grabbable>() == null)
            Slot.AttachComponent<Grabbable>().Scalable.Value = true;
        if (TakesStickies)
        {
            var sheet = Slot.AttachComponent<MagnetSheet>();
            sheet.Size.Value = StartSize * PanelScale;
            sheet.Range.Value = StickyReach;
            // stuck notes go under the board slot so they move and save with it
            sheet.AttachUnder.Target = Slot;
        }
        Store.Target = MakeStore();
        FirstEntries();
    }

    private const float StickyReach = 0.08f;

    protected virtual bool TakesStickies => true;

    protected virtual Slot MakeStore() => Slot.AddSlot(StoreName);

    protected virtual void FirstEntries() { }

    internal void Took(BoardEntry entry)
    {
        string key = entry.Key.Value ?? string.Empty;
        if (_entries.TryGetValue(key, out var held) && held is { IsDestroyed: false } && !ReferenceEquals(held, entry))
            _twins.Add(held);
        _entries[key] = entry;
        NoteChanged(entry);
    }

    internal void Lost(BoardEntry entry)
    {
        _twins.Remove(entry);
        string key = entry.Key.Value ?? string.Empty;
        if (_entries.TryGetValue(key, out var held) && ReferenceEquals(held, entry))
            _entries.Remove(key);
        if (!IsDestroyed)
            NoteChanged(entry);
    }

    internal void Altered(BoardEntry entry)
    {
        // the key only arrived after the entry started, or it changed
        if (!_entries.TryGetValue(entry.Key.Value ?? string.Empty, out var held) || !ReferenceEquals(held, entry))
        {
            foreach (var pair in _entries)
            {
                if (!ReferenceEquals(pair.Value, entry))
                    continue;
                _entries.Remove(pair.Key);
                break;
            }
            _twins.Remove(entry);
            Took(entry);
            return;
        }
        NoteChanged(entry);
    }

    protected virtual void NoteChanged(BoardEntry entry) => Dirty();

    internal BoardEntry? Find(string? key)
        => key is { Length: > 0 } && _entries.TryGetValue(key, out var entry) && !entry.IsDestroyed ? entry : null;

    internal T? Find<T>(string? key) where T : BoardEntry => Find(key) as T;

    internal IEnumerable<T> All<T>() where T : BoardEntry
    {
        foreach (var entry in _entries.Values)
        {
            if (entry is T { IsDestroyed: false } wanted)
                yield return wanted;
        }
    }

    private static string NewKey() => Guid.NewGuid().ToString("N")[..16];

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static object?[] Read(IEnumerable<IField> fields)
    {
        var values = new List<object?>();
        foreach (var field in fields)
            values.Add(field.BoxedValue);
        return values.ToArray();
    }

    private static void Put(IEnumerable<IField> fields, object?[] values)
    {
        int i = 0;
        foreach (var field in fields)
        {
            if (i >= values.Length)
                return;
            if (!Equals(field.BoxedValue, values[i]))
                field.BoxedValue = values[i]!;
            i++;
        }
    }

    private void Stamp(BoardEntry entry)
    {
        entry.EditedAt.Value = Now;
        string name = World?.LocalUser?.UserName.Value ?? string.Empty;
        if (entry.EditedBy.Value != name)
            entry.EditedBy.Value = name;
    }

    // writes with the rights a press on that entry has
    internal void Set<T>(BoardEntry entry, Sync<T> field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field.Value, value))
            return;
        using (UseOf(entry))
            field.Value = value;
    }

    // for hold and typing marks, no undo step and a refusal stays quiet
    internal void Mark(WrittenEntry entry, Action write)
    {
        if (entry.IsDestroyed || !MayWrite)
            return;
        try
        {
            using (UseOf(entry))
                write();
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // the slot goes in its makers byte so the maker can delete it later. named after the kind and never the text, slot names
    // end up in the bloody logs. on the worlds board its made with the worlds rights, on a users board with the rights of
    // the user making it, see DataModelPermissions.EnterControlUse - xlinka
    private BoardEntry Add(Type kind, string key)
    {
        var store = Store.Target ?? throw new InvalidOperationException("this board has lost its store");
        using var use = ReferenceID.IsAuthorityID ? UseOf(this) : default;
        using var own = World!.EnterLocalUserAllocation();
        return Add(store, kind, key);
    }

    private static BoardEntry Add(Slot store, Type kind, string key)
        => (BoardEntry)store.AddSlot(kind == typeof(KanbanColumn) ? "Column" : kind == typeof(KanbanCard) ? "Card" : "Note")
            .AttachComponent(kind, runOnAttachBehavior: false, made => ((BoardEntry)made).Key.Value = key);

    internal T Make<T>(Action<T> fill) where T : BoardEntry, new()
    {
        var made = (T)Add(typeof(T), NewKey());
        using (UseOf(made))
        {
            fill(made);
            Stamp(made);
        }
        made.Join(this);
        return made;
    }

    internal void Remove(BoardEntry entry)
    {
        using (UseOf(entry))
            entry.Slot.Destroy();
        if (!entry.IsDestroyed)
            throw new UnauthorizedAccessException("the entry stayed");
    }

    // touched is every entry act writes to or takes away, what act makes it hands back. a refused change says why and
    // leaves no step
    internal BoardStep? Do(LocaleText what, IReadOnlyList<BoardEntry> touched, Func<BoardEntry?> act, string? merge = null)
    {
        if (!Allowed())
            return null;
        var changes = new List<BoardStep.Change>(touched.Count + 1);
        foreach (var entry in touched)
        {
            changes.Add(new BoardStep.Change
            {
                Kind = entry.GetType(),
                Key = entry.Key.Value,
                Before = Read(entry.Fields()),
                Stamps = Read(entry.Stamps()),
            });
        }
        _writing++;
        try
        {
            var made = act();
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                var entry = touched[i];
                if (entry.IsDestroyed)
                    continue;
                var after = Read(entry.Fields());
                if (Same(changes[i].Before!, after))
                {
                    changes.RemoveAt(i);
                    continue;
                }
                using (UseOf(entry))
                    Stamp(entry);
                changes[i].After = after;
            }
            if (made != null)
            {
                changes.Add(new BoardStep.Change
                {
                    Kind = made.GetType(),
                    Key = made.Key.Value,
                    After = Read(made.Fields()),
                    Stamps = Read(made.Stamps()),
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            Logging.Logger.Log($"{GetType().Name}: a change was refused: {ex.Message}");
            TellRefused(BoardLocale.RefusedHere);
            return null;
        }
        finally
        {
            _writing--;
        }
        Dirty();
        if (changes.Count == 0)
            return null;
        var manager = UndoManager.ForLocalUser(World);
        if (manager?.CurrentBatch is BoardStep last && last.TakeIn(this, merge, changes))
            return last;
        var step = new BoardStep(this, what, changes, merge);
        manager?.Record(step);
        return step;
    }

    internal BoardStep? Do(LocaleText what, BoardEntry touched, Action act)
        => Do(what, new[] { touched }, () => { act(); return null; });

    internal bool Type(BoardEntry entry, Sync<string> field, string text, LocaleText what, string session)
    {
        Do(what, new[] { entry }, () => { Set(entry, field, text); return null; }, session);
        return field.Value == text;
    }

    internal static void CopyOnto(BoardEntry from, BoardEntry to) => Put(to.Fields(), Read(from.Fields()));

    internal void CopyText(WrittenEntry entry)
    {
        // copying the words out counts as saving a copy, a sealed board may not allow that
        if (ItemSeals.Refuses(Slot, SealRule.SaveCopy, out string? reason))
        {
            ToolNotice.Say(World, BoardLocale.CopyText.Resolve(), reason ?? BoardLocale.Sealed.Resolve());
            return;
        }
        string title = entry.Title.Value ?? string.Empty, words = entry.Text.Value ?? string.Empty;
        Engine.Current?.InputInterface?.ClipboardText?.SetText(title.Length == 0 ? words : words.Length == 0 ? title : title + "\n" + words);
        ToolNotice.Say(World, BoardWords.Title(entry), BoardLocale.Copied.Resolve(), DashTheme.Positive);
    }

    private static bool Same(object?[] a, object?[] b)
    {
        for (int i = 0; i < a.Length; i++)
        {
            if (!Equals(a[i], b[i]))
                return false;
        }
        return true;
    }

    // false when there is nothing left to do it to
    internal bool PutBack(BoardStep.Change change, bool back)
    {
        var from = back ? change.After : change.Before;
        var to = back ? change.Before : change.After;
        var entry = Find(change.Key);
        if (!Allowed())
            return false;
        _writing++;
        try
        {
            if (to == null)
            {
                if (entry == null)
                    return false;
                change.Stamps = Read(entry.Stamps());
                Remove(entry);
                return true;
            }
            if (entry == null)
            {
                // deleted since, undoing a text change must not bring the whole entry back
                if (from != null)
                    return false;
                entry = Add(change.Kind, change.Key);
                using (UseOf(entry))
                {
                    Put(entry.Fields(), to);
                    Put(entry.Stamps(), change.Stamps);
                }
                entry.Join(this);
                return true;
            }
            if (from == null)
                return false;
            using (UseOf(entry))
            {
                int i = 0;
                foreach (var field in entry.Fields())
                {
                    if (i < to.Length && !Equals(from[i], to[i]))
                    {
                        field.BoxedValue = field is Sync<string> words && (ReferenceEquals(words, entry.Words) || ReferenceEquals(words, entry.Title))
                            ? TextMerge.Onto((string?)from[i] ?? string.Empty, (string?)to[i] ?? string.Empty, words.Value ?? string.Empty)
                            : to[i]!;
                    }
                    i++;
                }
                Stamp(entry);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            Logging.Logger.Log($"{GetType().Name}: a step was refused: {ex.Message}");
            TellRefused(BoardLocale.RefusedHere);
            return false;
        }
        finally
        {
            _writing--;
            Dirty();
        }
    }
}
