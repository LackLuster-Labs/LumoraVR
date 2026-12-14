// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

// opens under a world's buttons, every list of yours as a pill, ticked when the world is in it, a press puts it in or
// takes it out. a new list is named in place and the world goes straight into it. lists live on the account
internal sealed class SaveToListPanel
{
    private const float LabelHeight = 18f;
    private const int NameLength = 48;

    private static readonly LocaleText Heading = "Worlds.Save.Heading".AsLocale("SAVE TO A LIST");
    private static readonly LocaleText NewHint = "Worlds.Save.NewHint".AsLocale("New list name");
    private static readonly LocaleText CreateLabel = "Worlds.Save.Create".AsLocale("Make list");
    private static readonly LocaleText NoLists = "Worlds.Save.NoLists".AsLocale("No lists yet. Name one and this world goes in it.");
    private static readonly LocaleText SignedOut = "Worlds.Save.SignedOut".AsLocale("Sign in to keep lists of worlds.");
    private static readonly LocaleText Working = "Worlds.Save.Working".AsLocale("Saving…");
    private static readonly LocaleText DefaultName = "Worlds.Save.DefaultName".AsLocale("Saved worlds");

    private static LocaleText Problem(string code) => "Worlds.Save.Problem".AsLocale(
        "{0, select, too-many-lists {You have the most lists there can be.} list-full {That list is full.} bad-name {Give the list a name of 1 to 48 characters.} signed-out {Sign in to keep lists of worlds.} unreachable {The list service can't be reached. Try again soon.} other {That didn't work. Try again.}}", code);

    // the list service's refusal in words, the saved page says the same
    internal static string ProblemWords(string? code) => Problem(code ?? "other").Resolve();

    public readonly Slot Root;

    private readonly Worker _owner;
    private readonly BrowserParts _parts;
    private readonly Action _dirty;
    private readonly Slot _pills;
    private readonly TextInput _name;
    private readonly PillButton _create;
    private readonly Text _note;
    private readonly List<(string Id, PillButton Pill)> _listPills = new();
    private string _worldId = string.Empty;
    private string _signature = string.Empty;
    private int _busy;
    private string? _problem;

    public SaveToListPanel(Worker owner, BrowserParts parts, Slot parent, Action dirty)
    {
        _owner = owner;
        _parts = parts;
        _dirty = dirty;
        Root = parent.AddSlot("SaveToList");
        Root.AttachComponent<RectTransform>();
        BrowserParts.Panel(Root, DashTheme.Field, DashTheme.RadiusCard, DashTheme.Outline);
        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.PaddingLeft.Value = 14f;
        column.PaddingRight.Value = 14f;
        column.PaddingTop.Value = 12f;
        column.PaddingBottom.Value = 12f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var head = Root.AddSlot("Heading");
        head.AttachComponent<RectTransform>();
        BrowserParts.Height(head, LabelHeight);
        LocaleTextRegistry.Bind(parts.Label(head, Heading.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), Heading);

        _pills = Root.AddSlot("Lists");
        _pills.AttachComponent<RectTransform>();
        var wrap = _pills.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = 6f;
        wrap.LineSpacing.Value = 6f;
        wrap.RowAlignment.Value = LayoutAlignment.Start;

        var newRow = Root.AddSlot("New");
        newRow.AttachComponent<RectTransform>();
        BrowserParts.Height(newRow, DashTheme.ControlHeight);
        var newLayout = newRow.AttachComponent<HorizontalLayout>();
        newLayout.Spacing.Value = DashTheme.Gap;
        newLayout.StretchWidth.Value = false;
        newLayout.StretchHeight.Value = true;
        var field = newRow.AddSlot("Name");
        field.AttachComponent<RectTransform>();
        field.AttachComponent<DrawBatchRoot>();
        var fieldSize = BrowserParts.Flex(field, 0f, 1f);
        fieldSize.MinWidth.Value = fieldSize.PreferredWidth.Value = 280f;
        _name = DashTextField.Attach(field, parts.Regular, DashTheme.FontBody, NewHint.Resolve(), NameLength);
        _name.EditingFinished += (_, _) => CreatePressed();
        _create = parts.AddButton(newRow, CreateLabel.Resolve(), 112f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, CreatePressed);
        LocaleTextRegistry.Bind(_create.Text, CreateLabel);
        ActionPaint.Soft(_create, ActionColour.Keep);

        var noteSlot = Root.AddSlot("Note");
        noteSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(noteSlot, LabelHeight);
        _note = parts.Label(noteSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        Root.ActiveSelf.Value = false;
    }

    public bool IsOpen => Root.ActiveSelf.Value;

    public string WorldId => _worldId;

    public IReadOnlyList<(string Id, PillButton Pill)> ListPills => _listPills;

    public void Open(string worldId)
    {
        _worldId = worldId;
        _signature = string.Empty;
        _problem = null;
        _name.Text.Value = string.Empty;
        BrowserParts.SetActive(Root, true);
        Sync();
        _dirty();
    }

    public void Close()
    {
        BrowserParts.SetActive(Root, false);
        _dirty();
    }

    // true when pills came or went
    public bool Sync()
    {
        if (!IsOpen)
            return false;
        bool signedIn = WorldDirectory.SignedIn;
        var lists = WorldDirectory.Lists;
        var holding = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in WorldDirectory.ListsHolding(_worldId))
            holding.Add(list.Id);

        var key = new System.Text.StringBuilder().Append(signedIn).Append('|');
        foreach (var list in lists)
            key.Append(list.Id).Append(':').Append(list.Name).Append(':').Append(list.Count).Append(holding.Contains(list.Id) ? '+' : '-').Append(';');
        string signature = key.ToString();
        bool structural = false;
        if (signature != _signature)
        {
            _signature = signature;
            foreach (var (_, pill) in _listPills)
                pill.Root.Destroy();
            _listPills.Clear();
            foreach (var list in lists)
            {
                string id = list.Id;
                bool held = holding.Contains(id);
                string word = (held ? string.Empty : "+ ") + BrowserParts.Truncate(list.Name, 28) + "  " + list.Count;
                var pill = _parts.AddButton(_pills, word, SessionOptionsForm.PillWidth(word), DashTheme.ControlHeight, DashTheme.Surface,
                    DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, () => Toggle(id));
                if (held)
                    ActionPaint.Solid(pill, ActionColour.Keep);
                else
                    ActionPaint.Plain(pill);
                _listPills.Add((id, pill));
            }
            structural = true;
        }
        _name.ReadOnly.Value = !signedIn;
        _create.SetEnabled(signedIn && _busy == 0);
        string note = !signedIn ? SignedOut.Resolve()
            : _problem ?? (_busy > 0 ? Working.Resolve() : lists.Count == 0 ? NoLists.Resolve() : string.Empty);
        BrowserParts.SetText(_note, note);
        BrowserParts.SetColor(_note.Color, _problem != null ? DashTheme.Warning : DashTheme.TextMuted);
        return structural;
    }

    public void Toggle(string listId)
    {
        if (_worldId.Length == 0)
            return;
        bool held = false;
        foreach (var list in WorldDirectory.ListsHolding(_worldId))
            held |= list.Id == listId;
        string worldId = _worldId;
        Run(held ? WorldDirectory.UnsaveAsync(listId, worldId) : WorldDirectory.SaveAsync(listId, worldId));
    }

    private void CreatePressed()
    {
        if (_worldId.Length == 0 || !WorldDirectory.SignedIn)
            return;
        string name = _name.Text.Value?.Trim() ?? string.Empty;
        if (name.Length == 0)
            name = DefaultName.Resolve();
        string worldId = _worldId;
        _name.Text.Value = string.Empty;
        _busy++;
        _problem = null;
        _owner.StartTask(async () =>
        {
            var made = await WorldDirectory.CreateListAsync(name);
            ListAnswer? saved = null;
            if (made.Ok && made.List != null)
                saved = await WorldDirectory.SaveAsync(made.List.Id, worldId);
            await WorldContext.ToWorld();
            _busy--;
            var failed = !made.Ok ? made : saved is { Ok: false } ? saved : null;
            _problem = failed != null ? Problem(failed.Error ?? "other").Resolve() : null;
            _signature = string.Empty;
            Sync();
            _dirty();
        });
        Sync();
    }

    private void Run(System.Threading.Tasks.Task<ListAnswer> call)
    {
        _busy++;
        _problem = null;
        _owner.StartTask(async () =>
        {
            var answer = await call;
            await WorldContext.ToWorld();
            _busy--;
            _problem = answer.Ok ? null : Problem(answer.Error ?? "other").Resolve();
            _signature = string.Empty;
            Sync();
            _dirty();
        });
        Sync();
    }
}
