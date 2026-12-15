// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Math;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// dotted path addresses one leaf inside the fields value, "x" or "r", "" = the whole value
// editors read/write the WHOLE boxed value through a StructFieldPath so one non-generic component edits any value type
public abstract class EditorRow : Component, IGripReceiver
{
    public readonly SyncRef<IWorldElement> TargetMember;
    public readonly Sync<string> MemberPath;
    // user typing in one of this editors fields, written by their own machine
    // the machine rebuilding the pane cant see another machines keyboard focus and mustnt rip the row out from under them -xlinka
    public readonly SyncRef<User> EditingUser;

    private IChangeable? _watched;
    private readonly List<TextInput> _typedIn = new();

    public EditorRow()
    {
        TargetMember = new SyncRef<IWorldElement>(this);
        MemberPath = new Sync<string>(this, "");
        EditingUser = new SyncRef<User>(this);
        EditingUser.MarkUiState();
    }

    // a user who leaves is destroyed, so their typing mark clears with them
    internal bool IsBeingEdited => EditingUser.Target is { IsDestroyed: false };

    protected IField? Field => TargetMember.Target as IField;

    protected StructFieldPath? Accessor
    {
        get
        {
            var field = Field;
            return field == null ? null : StructFieldPath.Get(field.ValueType, MemberPath.Value ?? "");
        }
    }

    protected Type? LeafType => Accessor?.LeafType;

    // shift+enter in this editor's single-line field types a line break, enter alone still finishes the edit
    public virtual bool TakesLineBreaks => false;

    public void Setup(IField field, string path, UIBuilder ui)
    {
        TargetMember.Target = field;
        MemberPath.Value = path ?? "";
        BuildUI(ui);
        WatchField();
        HookTyping();
        RefreshDisplay();
    }

    // focus is a local event so every machine hooks its own copy of the fields
    private void HookTyping()
    {
        if (Slot == null)
            return;
        foreach (var input in Slot.GetComponentsInChildren<TextInput>())
        {
            if (_typedIn.Contains(input) || !ReferenceEquals(input.Slot.GetComponentInParents<EditorRow>(), this))
                continue;
            _typedIn.Add(input);
            input.EditingStarted += OnTypingStarted;
            input.FocusLost += OnTypingEnded;
        }
    }

    private void UnhookTyping()
    {
        foreach (var input in _typedIn)
        {
            input.EditingStarted -= OnTypingStarted;
            input.FocusLost -= OnTypingEnded;
        }
        _typedIn.Clear();
    }

    private void OnTypingStarted(TextInput input) => MarkTyping(true);

    private void OnTypingEnded(TextInput input, string text) => MarkTyping(false);

    private void MarkTyping(bool typing)
    {
        var local = World?.LocalUser;
        if (IsDestroyed || local == null || EditingUser.IsDestroyed)
            return;
        if (typing ? ReferenceEquals(EditingUser.Target, local) : !ReferenceEquals(EditingUser.Target, local))
            return;
        if (EditingUser.IsWriteAllowedQuietly())
            EditingUser.Target = typing ? local : null!;
    }

    // copies the real leaf value at full precision, not the rounded display text -xlinka
    public virtual IGrabbable? CopyValue(TextInput input, in float3 spawnPoint)
    {
        if (World == null || Field is not { IsDestroyed: false } || LeafType is not { } type
            || InspectorAccessView.Refuses(TargetMember.Target, InspectorAccessView.Actor(World)))
            return null;
        return ValueGrip.Spawn(World, type, GetMemberValue(), spawnPoint);
    }

    protected abstract void BuildUI(UIBuilder ui);

    // also called on remote changes
    protected virtual void RefreshDisplay() { }

    public override void OnStart()
    {
        base.OnStart();
        WatchField();
        HookTyping();
        KeepDisplay();
    }

    // row text follows its field on the authority only, held panels included, other machines receive it
    // a write from every peer gets refused at the host for a panel picked up mid-change
    // an editor that drives its own display text shows it on every machine so a refresh from another machine never
    // overwrites local typing -xlinka
    private void KeepDisplay()
    {
        var world = World;
        if (world == null)
            return;
        if (world.IsAuthority)
        {
            using var keep = world.DataModelPermissions?.EnterUiUpkeep(this);
            RefreshDisplay();
        }
        else if (ShowsLocally)
        {
            RefreshDisplay();
        }
    }

    protected virtual bool ShowsLocally => false;

    // skipped while this machines user types in it. without a live drive, not granted yet, the authority writes it plainly
    protected void ShowText(TextInput? input, FieldDrive<string> drive, string text)
    {
        if (input == null || input.IsDestroyed || input.IsFocused)
            return;
        FieldHint.Clear(input);
        if (drive.IsLinkValid && ReferenceEquals(drive.Target, input.Text))
            drive.SetValue(text);
        else if (World?.IsAuthority == true)
            input.Text.Value = text;
    }

    public override void OnDestroy()
    {
        UnwatchField();
        UnhookTyping();
        base.OnDestroy();
    }

    private void WatchField()
    {
        UnwatchField();
        if (TargetMember.Target is IChangeable changeable)
        {
            _watched = changeable;
            changeable.Changed += OnFieldChanged;
        }
    }

    private void UnwatchField()
    {
        if (_watched != null)
        {
            _watched.Changed -= OnFieldChanged;
            _watched = null;
        }
    }

    protected virtual void OnFieldChanged(IChangeable element)
    {
        if (!IsDestroyed)
            KeepDisplay();
    }

    // test the edited members drive and permissions using the presser rather than the panel owner - xlinka
    protected bool IsReadOnly
        => TargetMember.Target is SyncElement { IsDestroyed: false, IsHeldAgainstEdits: true } || IsShutBesidesDrive;

    // read-only reasons that apply whether or not anything drives the member
    private bool IsShutBesidesDrive
        => ImmutableComponent.IsProtected(TargetMember.Target)
           || TargetMember.Target is SyncElement { IsConfigLocked: true }
           || InspectorAccessView.Refuses(TargetMember.Target, InspectorAccessView.Actor(World))
           || UserPartProtectionRule.PartOf(TargetMember.Target) is { } part && UserPartProtectionRule.Refusal(part, InspectorAccessView.Actor(World)) != null;

    protected object? GetMemberValue()
    {
        var field = Field;
        if (field == null)
            return null;
        try { return Accessor?.GetValue(field.BoxedValue); }
        catch { return null; }
    }

    protected void SetMemberValue(object? leaf)
    {
        var field = Field;
        var accessor = Accessor;
        if (field == null || accessor == null || IsReadOnly)
            return;

        object? before = field.BoxedValue;
        // fresh box cos SetValue changes a leaf IN the box it gets, reusing `before` makes undos before and after one
        // object and undoing a vector lane edit does fuck all - xlinka
        object? after = accessor.SetValue(field.BoxedValue, leaf);
        FieldEdits.Put(field, after);
        InspectorUndo.RecordEdit(this, field, before, after);
    }

    // no undo record, live per-keystroke edits route here and the editor records ONE edit for the whole typing
    // session on focus loss instead
    protected void SetMemberValueSilent(object? leaf)
    {
        var field = Field;
        var accessor = Accessor;
        if (field == null || accessor == null || IsReadOnly)
            return;
        object? after = accessor.SetValue(field.BoxedValue, leaf);
        FieldEdits.Put(field, after);
    }

    // shared tint rule, a member thats gone away reads broken, a driven one magenta, a merely linked one cyan,
    // anything else normal
    protected color FieldStateColor(color? normal = null)
        => InspectorUI.FieldStateColor(TargetMember.Target, normal);

    protected void BindStateTint(IField<color>? widgetTint, color baseColor)
    {
        if (widgetTint == null || widgetTint.IsDestroyed)
            return;
        InspectorUI.ApplyStateTint(widgetTint, FieldStateColor(baseColor));
        var tint = Slot?.GetComponentInParent<MemberStateTint>();
        if (tint == null)
            return;
        if (tint.StateTint.Target is { IsDestroyed: false } first && !ReferenceEquals(first, widgetTint))
        {
            if (!tint.MoreTints.Contains(widgetTint))
                tint.MoreTints.Add(widgetTint);
            return;
        }
        tint.StateTint.Target = widgetTint;
        tint.TintBaseColor.Value = baseColor;
    }

    // non value cards go on outward, so a tree row still takes a slot card dropped on its Active box -xlinka
    bool IGripReceiver.TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
        => ReceiveValue(held, grabber, null);

    public bool ReceiveValue(IReadOnlyList<IGrabbable> held, Grabber grabber, TextInput? input)
    {
        LocaleText refusal = LocaleText.Empty;
        bool sawCard = false;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component { Slot: { IsDestroyed: false } slot } || slot.GetComponent<ValueGrip>() is not { } card)
                continue;
            sawCard = true;
            if (TryTakeValue(card, input, out var why))
            {
                card.Consume(held[i], grabber);
                return true;
            }
            if (refusal.IsEmpty)
                refusal = why;
        }
        if (!sawCard)
        {
            if (TryOfferDrive(held, grabber, out var driveRefusal))
                return true;
            if (!driveRefusal.IsEmpty)
            {
                ShowDropRefusal(driveRefusal.Resolve());
                return false;
            }
            if (PassOutward(held, grabber))
                return true;
            if (HoldsCard(held))
                ShowDropRefusal(ValueCardConversion.NotValue.Resolve());
            return false;
        }
        if (!refusal.IsEmpty)
            ShowDropRefusal(refusal.Resolve());
        return false;
    }

    // the card is spent once the offer is up
    private bool TryOfferDrive(IReadOnlyList<IGrabbable> held, Grabber grabber, out LocaleText refusal)
    {
        refusal = LocaleText.Empty;
        if (Field is not { IsDestroyed: false } field)
            return false;
        for (int i = 0; i < held.Count; i++)
        {
            if (FieldDriveOffer.CardField(held[i], out var card) is not { } source || card == null)
                continue;
            var why = FieldDriveOffer.RefusalFor(source, field);
            if (why.IsEmpty && IsShutBesidesDrive)
                why = field is SyncElement { IsConfigLocked: true } ? ValueCardConversion.Locked : ValueCardConversion.ReadOnly;
            if (!why.IsEmpty)
            {
                if (refusal.IsEmpty)
                    refusal = why;
                continue;
            }
            if (!FieldDriveOffer.Open(this, source, field))
                continue;
            card.Consume(held[i], grabber);
            return true;
        }
        return false;
    }

    // next receiver further out on this panel, the one the hand would hit without this editor
    private bool PassOutward(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        for (var current = Slot?.Parent; current != null; current = current.Parent)
        {
            foreach (var receiver in current.GetComponentsImplementing<IGripReceiver>())
            {
                if (receiver is Component { IsDestroyed: false } component && component.Enabled.Value)
                    return receiver.TryReceiveProxy(held, grabber);
            }
            if (current.GetComponent<Canvas>() != null)
                break;
        }
        return false;
    }

    public bool TryTakeValue(ValueGrip card, out LocaleText refusal)
        => TryTakeValue(card, null, out refusal);

    private bool TryTakeValue(ValueGrip card, TextInput? input, out LocaleText refusal)
    {
        refusal = LocaleText.Empty;
        var field = Field;
        if (field == null || field.IsDestroyed)
        {
            refusal = ValueCardConversion.Gone;
            return false;
        }
        if (!card.TryGetValue(out var value, out var type) || type == null)
        {
            refusal = ValueCardConversion.Empty;
            return false;
        }
        if (WriteRefusal(field) is { } locked)
        {
            refusal = locked;
            return false;
        }
        if (!TryFit(field, value, type, input, out var path, out var fitted, out refusal))
            return false;

        // an accepted drop cancels the pending edit before writing so a later blur can't put stale text back -xlinka
        if (TextInput.Focused is { } focused && (ReferenceEquals(focused.Slot, Slot) || focused.Slot.IsDescendantOf(Slot)))
            focused.Cancel();
        var accessor = StructFieldPath.Get(field.ValueType, path);
        object? before = field.BoxedValue;
        object? after = accessor.SetValue(field.BoxedValue, fitted);
        if (Equals(before, after))
        {
            RefreshDisplay();
            return true;
        }
        try
        {
            FieldEdits.Put(field, after);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            refusal = ValueCardConversion.Refused;
            return false;
        }
        object? landed = field.BoxedValue;
        // hooks handle writes their own way, anything else that didn't change refused the write
        if (Equals(landed, before) && field is not ILinkable { IsHooked: true } && field is not SyncElement { DriveTakingEdits: not null })
        {
            refusal = ValueCardConversion.Refused;
            return false;
        }
        if (!Equals(landed, before))
            InspectorUndo.RecordEditStep(this, field, before, landed);
        RefreshDisplay();
        return true;
    }

    // reason the local user can't write the member, null if they can. hooked fields skip it, the hook handles writes
    protected string? DropRefusal()
    {
        if (Field is { } field and not ILinkable { IsHooked: true } && WriteRefusal(field) is { } refused)
            return refused.Resolve();
        return IsReadOnly ? ValueCardConversion.ReadOnly.Resolve() : null;
    }

    protected static bool HoldsCard(IReadOnlyList<IGrabbable> held)
    {
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is Component { Slot: { IsDestroyed: false } slot }
                && (slot.GetComponent<ReferenceGrip>() != null || slot.GetComponent<ValueGrip>() != null))
                return true;
        }
        return false;
    }

    // a panel another user made won't take text from a user who can't edit it, so its rows can't show the reason
    // a refused write is silent and the card is gone, so the notice shows it -xlinka
    protected static bool RowCanSay(Text? text) => text is { IsDestroyed: false } && text.Content.IsWriteAllowedQuietly();

    protected void SayOnNotice(string reason) => ToolNotice.Say(World, ValueCardConversion.NotTaken.Resolve(), reason);

    // IsReadOnly rules as text, plus the permission gate a typed value hits in the setter
    private static LocaleText? WriteRefusal(IField field)
    {
        if (field is SyncElement { IsHeldAgainstEdits: true })
            return ValueCardConversion.Driven;
        if (field is SyncElement { IsConfigLocked: true })
            return ValueCardConversion.Locked;
        if (ImmutableComponent.IsProtected(field))
            return ValueCardConversion.ReadOnly;
        if (field is SyncElement element && !element.IsWriteAllowed())
            return ValueCardConversion.NoPermission;
        return null;
    }

    protected virtual bool TryFit(IField field, object? value, Type type, TextInput? input, out string path, out object? fitted, out LocaleText refusal)
    {
        fitted = null;
        refusal = LocaleText.Empty;
        var paths = PathsOutward(MemberPath.Value ?? "");
        foreach (var candidate in paths)
        {
            if (StructFieldPath.Get(field.ValueType, candidate).LeafType == type)
            {
                path = candidate;
                fitted = value;
                return true;
            }
        }
        foreach (var candidate in paths)
        {
            var leafType = StructFieldPath.Get(field.ValueType, candidate).LeafType;
            if (ValueCardConversion.TryConvert(value, type, leafType, out fitted, out var why))
            {
                path = candidate;
                return true;
            }
            if (refusal.IsEmpty)
                refusal = why;
        }
        path = "";
        if (refusal.IsEmpty)
            refusal = ValueCardConversion.NoFit.WithArgs(ValueCardConversion.TypeName(type), ValueCardConversion.TypeName(field.ValueType));
        return false;
    }

    // "a.x" -> "", "a", "a.x"
    private static List<string> PathsOutward(string path)
    {
        var paths = new List<string> { "" };
        if (path.Length == 0)
            return paths;
        int dot = path.IndexOf('.');
        while (dot >= 0)
        {
            paths.Add(path[..dot]);
            dot = path.IndexOf('.', dot + 1);
        }
        paths.Add(path);
        return paths;
    }

    // reason shows where the drop landed, in this editors text box as the red mistyped-value note, else in place of
    // the row label
    protected void ShowDropRefusal(string reason)
    {
        var input = Slot?.GetComponentInChildren<TextInput>();
        if (input != null && !input.IsDestroyed && ReferenceEquals(input.Slot.GetComponentInParent<EditorRow>(), this))
        {
            FieldHint.Show(input, input.Text.Value ?? "", reason, RefreshDisplay);
            return;
        }
        var tint = Slot?.GetComponentInParent<MemberStateTint>();
        if (tint?.Label.Target is { IsDestroyed: false } label && RowCanSay(label))
            ShowLabelNote(label, reason, TargetMember.Target, tint.BaseColor.Value);
        else
            SayOnNotice(reason);
    }

    private sealed class LabelNote
    {
        public bool Up;
        public int Serial;
        public string Content = "";
        public bool AutoSized;
        public float AutoSizeFloor;
    }

    private static readonly ConditionalWeakTable<Text, LabelNote> LabelNotes = new();
    private const float LabelNoteSeconds = 2.5f;

    private static void ShowLabelNote(Text label, string message, IWorldElement? member, color baseColor)
    {
        var note = LabelNotes.GetValue(label, _ => new LabelNote());
        if (!note.Up)
        {
            note.Content = label.Content.Value ?? "";
            note.AutoSized = label.AutoSizeHorizontal.Value;
            note.AutoSizeFloor = label.AutoSizeFloor.Value;
        }
        note.Up = true;
        int serial = ++note.Serial;
        label.Content.Value = message;
        label.Color.Value = DashTheme.Negative;
        label.AutoSizeHorizontal.Value = true;
        label.AutoSizeFloor.Value = 8f;
        label.RunInSeconds(LabelNoteSeconds, () =>
        {
            if (note.Serial != serial || !note.Up || label.IsDestroyed)
                return;
            note.Up = false;
            label.Content.Value = note.Content;
            label.AutoSizeHorizontal.Value = note.AutoSized;
            label.AutoSizeFloor.Value = note.AutoSizeFloor;
            label.Color.Value = InspectorUI.FieldStateColor(member, baseColor);
        });
    }
}
