// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

// lists live on the account, a new one takes the world straight away
internal sealed class SaveToListPanel
{
    private const float Pad = 14f;
    private const float LabelHeight = 18f;
    private const float FieldWidth = 280f;
    private const int NameLength = 48;

    private static readonly LocaleText Heading = "Worlds.Save.Heading".AsLocale("Save to a list");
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
    private readonly Dashboard _dash;
    private readonly Action _dirty;
    private readonly Slot _field;
    private readonly TextInput _name;
    private readonly BigAction _create;
    private readonly Text _note;
    private readonly List<(string Id, PickChip Chip)> _chips = new();
    private string _worldId = string.Empty;
    private string _signature = string.Empty;
    private int _busy;
    private string? _problem;

    public SaveToListPanel(Worker owner, Dashboard dash, Slot root, Action dirty)
    {
        _owner = owner;
        _dash = dash;
        _dirty = dirty;
        Root = root;
        Root.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(Root, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var head = SettingsUI.Label(Root, "Head", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(10f + LabelHeight)), new float2(-Pad, -10f)).Shrinks();
        head.HitTarget.Value = false;
        LocaleTextRegistry.Bind(head, Heading);

        _field = SettingsUI.Child(Root, "Name", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _field.AttachComponent<DrawBatchRoot>();
        _name = DashTextField.Attach(_field, dash.Font.Target, DashTheme.FontSmall, NewHint.Resolve(), NameLength);
        LocaleTextRegistry.Bind(_name.Placeholder, NewHint);
        _name.EditingFinished += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_name.Text.Value))
                CreatePressed();
        };
        _create = new BigAction(dash, SettingsUI.Child(Root, "Create", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero), "plus", CreateLabel,
            ActionColour.Of(ActionColour.Keep), BigAction.Look.Plain, CreatePressed, centred: true);
        _note = SettingsUI.Label(Root, "Note", dash.Font.Target, 12.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero).Shrinks();
        _note.HitTarget.Value = false;
    }

    public TextInput NameField => _name;
    public BigAction CreateButton => _create;
    public string NoteShown => _note.Slot.ActiveSelf.Value ? _note.Content.Value : string.Empty;

    public bool IsOpen { get; private set; }

    public string WorldId => _worldId;

    public IReadOnlyList<(string Id, PickChip Chip)> Chips => _chips;

    public void Open(string worldId)
    {
        _worldId = worldId;
        _signature = string.Empty;
        _problem = null;
        _name.Text.Value = string.Empty;
        IsOpen = true;
        Sync();
        _dirty();
    }

    public void Close()
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        _dirty();
    }

    public void Sync()
    {
        if (!IsOpen)
            return;
        bool signedIn = WorldDirectory.SignedIn;
        var lists = WorldDirectory.Lists;
        var holding = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in WorldDirectory.ListsHolding(_worldId))
            holding.Add(list.Id);

        var key = new System.Text.StringBuilder().Append(signedIn).Append('|');
        foreach (var list in lists)
            key.Append(list.Id).Append(':').Append(list.Name).Append(':').Append(list.Count).Append(holding.Contains(list.Id) ? '+' : '-').Append(';');
        string signature = key.ToString();
        if (signature != _signature)
        {
            _signature = signature;
            foreach (var (_, chip) in _chips)
                chip.Slot.Destroy();
            _chips.Clear();
            foreach (var list in lists)
            {
                string id = list.Id;
                var chip = new PickChip(_dash, Root, "List", BrowserParts.Truncate(list.Name, 28) + "  " + list.Count, ActionColour.Of(ActionColour.Keep), () => Toggle(id));
                chip.Pick(holding.Contains(id));
                _chips.Add((id, chip));
            }
            _dirty();
        }
        _name.ReadOnly.Value = !signedIn;
        _create.SetAvailable(signedIn && _busy == 0);
        string note = !signedIn ? SignedOut.Resolve()
            : _problem ?? (_busy > 0 ? Working.Resolve() : lists.Count == 0 ? NoLists.Resolve() : string.Empty);
        ListingStyle.SetTextColor(_note, _problem != null ? DashTheme.Warning : DashTheme.TextMuted);
        if (note == _note.Content.Value)
            return;
        ListingStyle.SetText(_note, note);
        _dirty();
    }

    public float Layout(float width)
    {
        float room = width - Pad * 2f;
        float y = 10f + LabelHeight + 8f;
        if (_chips.Count > 0)
        {
            var chips = new List<PickChip>(_chips.Count);
            foreach (var (_, chip) in _chips)
                chips.Add(chip);
            y += PickChip.Flow(chips, Pad, y, room) + 10f;
        }
        float button = BigAction.WidthFor(_create.Word) + 10f;
        bool stacked = room < button + 8f + 170f;
        float field = stacked ? room : MathF.Min(FieldWidth, room - button - 8f);
        SettingsUI.Place(_field, Pad, y, field, BigAction.Height);
        if (stacked)
            y += BigAction.Height + 8f;
        SettingsUI.Place(_create.Slot, stacked ? Pad : Pad + field + 8f, y, stacked ? room : button, BigAction.Height);
        y += BigAction.Height;
        bool noted = _note.Content.Value.Length > 0;
        ListingStyle.SetActive(_note.Slot, noted);
        if (noted)
        {
            SettingsUI.SetOffsets(SettingsUI.Rect(_note.Slot), new float2(Pad, -(y + 8f + LabelHeight)), new float2(-Pad, -(y + 8f)));
            y += 8f + LabelHeight;
        }
        return y + 12f;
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
