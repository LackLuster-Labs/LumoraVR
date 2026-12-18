// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Warden;

namespace Helio.UI;

// one static focus reads the local keyboard, desktop and VR share the caret helpers
// Text carries the replicated value and typing opens LocalUse itself since no button press sets up authority
// fields in Social and Event worlds take typing like a button press, stored actions keep the maker rule - xlinka
[ComponentCategory("UI/Helio/Interaction")]
public sealed class TextInput : PointerElement, IGripSource, IGripReceiver
{
    public readonly Sync<string> Text;
    public readonly Sync<string> Placeholder;
    public readonly Sync<bool> Multiline;
    public readonly Sync<bool> SubmitOnEnter;
    public readonly Sync<int> MaxLength;
    // mask each character as a bullet, password field
    public readonly Sync<bool> Mask;
    // display-only, cant be focused or edited
    public readonly Sync<bool> ReadOnly;
    // applied when focus goes
    public readonly Sync<TextFinishHandling> FinishHandling;
    // commit on focus loss like Enter does, click away, another field, on-screen keyboard closing. Escape still drops the edit
    public readonly Sync<bool> SubmitOnBlur;

    public readonly SyncDelegate<Action<TextInput, string>> ChangeAction;
    public readonly SyncDelegate<Action<TextInput, string>> SubmitAction;

    public event Action<TextInput>? EditingStarted;
    public event Action<TextInput, string>? EditingChanged;
    public event Action<TextInput, string>? EditingFinished;
    // fires on any focus loss, enter, escape, click-away, destroy. EditingFinished is submit-only, enter or blur on a
    // SubmitOnBlur field
    // editors use this to close a typing session exactly once. runs before EditingFinished
    public event Action<TextInput, string>? FocusLost;

    // drives the child Text's content. declared member, the target replicates and saves
    public readonly FieldDrive<string> ContentDrive = new();

    private static TextInput? _focused;

    private Helio.UI.Text? _text;
    private int _caret;
    private int _selStart = -1; // selection anchor, -1 = no selection
    private KeyRepeat _backspaceRepeat;
    private KeyRepeat _deleteRepeat;
    private KeyRepeat _leftRepeat;
    private KeyRepeat _rightRepeat;
    private KeyRepeat _upRepeat;
    private KeyRepeat _downRepeat;
    // the text as focus came in, a blur that typed nothing submits nothing
    private string _focusText = string.Empty;
    private ulong _focusedAt;

    public bool IsFocused => ReferenceEquals(_focused, this);

    public ILineHolder? Lines { get; set; }

    // true during an Enter from any source. FocusLost runs first, and a phone or Steam keyboard Enter has no key for
    // the handler to check
    public bool Submitting { get; private set; }

    // game-input readers like the menu key and tool hotkeys stand down while this is non-null
    public static TextInput? Focused => _focused;

    // caret index into the current value, for custom views of the field like the VR keyboard preview strip
    // the child Texts CaretPosition is relative to the masked string and only written while focused
    public int CaretIndex => _caret;

    // other end of the selection from the caret, -1 with nothing selected
    public int SelectionAnchor => HasSelection() ? _selStart : -1;

    public TextInput()
    {
        Text = new Sync<string>(this, string.Empty);
        // typed text is what the field holds, other things read it, so it gets judged as an edit like any value
        Placeholder = new Sync<string>(this, string.Empty);
        Multiline = new Sync<bool>(this, false);
        SubmitOnEnter = new Sync<bool>(this, false);
        MaxLength = new Sync<int>(this, 0);
        Mask = new Sync<bool>(this, false);
        ReadOnly = new Sync<bool>(this, false);
        FinishHandling = new Sync<TextFinishHandling>(this, TextFinishHandling.Keep);
        SubmitOnBlur = new Sync<bool>(this, false);
        ChangeAction = new SyncDelegate<Action<TextInput, string>>(this);
        SubmitAction = new SyncDelegate<Action<TextInput, string>>(this);
    }

    public void SetChangeAction(Action<TextInput, string>? action)
    {
        if (action == null) return;
        if (action.Target is IWorldElement) ChangeAction.Target = action;
        else EditingChanged += action;
    }

    public void SetSubmitAction(Action<TextInput, string>? action)
    {
        if (action == null) return;
        if (action.Target is IWorldElement) SubmitAction.Target = action;
        else EditingFinished += action;
    }

    public override void OnStart()
    {
        base.OnStart();
        RebindVisuals();
        if (Slot != null)
        {
            Slot.ActiveChanged -= OnSlotActiveChanged;
            Slot.ActiveChanged += OnSlotActiveChanged;
            HearSiblingPresses(true);
        }
    }

    // imported fields carry their own button on the same slot, the button takes the pointer and the field opens off
    // its press. without this a field whose button sat after it never focused, the URL box among them -xlinka
    private void HearSiblingPresses(bool hear)
    {
        var components = Slot?.Components;
        if (components == null)
            return;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is not PointerElement sibling || ReferenceEquals(sibling, this))
                continue;
            sibling.Pressed -= OnSiblingPressed;
            if (hear)
                sibling.Pressed += OnSiblingPressed;
        }
    }

    private void OnSiblingPressed(UIInteractionContext context)
    {
        if (IsDestroyed || ReadOnly.Value || !CanInteract || context.Actor is { IsLocal: false })
            return;
        Focus();
    }

    // a hidden field stops updating so the OnUpdate check never runs and focus outlives it. keyboard stays taken,
    // every hotkey stays down and theres nothing on screen to type into, proper fucked
    // a dialog closed or screen switched mid-edit drops focus here like a click away -xlinka
    private void OnSlotActiveChanged(Slot slot)
    {
        if (IsFocused && (slot == null || !slot.IsActive))
            Unfocus();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        UpdateDisplay();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
        {
            Slot.ActiveChanged -= OnSlotActiveChanged;
            HearSiblingPresses(false);
        }
        if (ReferenceEquals(_focused, this))
        {
            _focused = null;
            // destroyed mid-edit by a pane rebuild, close the session and release the keyboard
            FocusLost?.Invoke(this, Text.Value ?? string.Empty);
        }
        _text = null;
        base.OnDestroy();
    }

    private void RebindVisuals()
    {
        // _text is a per-peer handle, the content link is a real member. default it only when no target is set and
        // only on the machine that made the field, other peers get the link replicated -xlinka
        _text = Slot?.FindChild("Text", recursive: false)?.GetComponent<Helio.UI.Text>();
        if (_text != null && ContentDrive.ShouldApplyDefault && IsMintedHere)
        {
            using var keep = World?.DataModelPermissions?.EnterUiUpkeep(this);
            ContentDrive.DriveTarget(_text.Content);
        }
        UpdateDisplay();
    }

    protected override void OnPress(in UIInteractionContext context)
    {
        if (!ReadOnly.Value)
            Focus();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!IsFocused)
            return;
        using var use = new LocalUse(this);
        if (!CanInteract || ReadOnly.Value)
        {
            Unfocus();
            return;
        }

        // raw key reads on purpose, the action maps keyboard source is gated off while this field holds focus -xlinka
        var kb = Engine.Current?.InputInterface?.Keyboard;
        if (kb == null)
            return;
        // the key that moved on from the line above is still down this update and isnt this line's
        if (Lines != null && _focusedAt == World.Time.UpdateIndex)
            return;

        string value = Text.Value ?? string.Empty;
        ClampCaret(value);

        bool shift = kb.IsKeyPressed(Key.LeftShift) || kb.IsKeyPressed(Key.RightShift);
        bool changed = false;
        bool caretMoved = false;

        bool shortcut = (kb.IsKeyPressed(Key.LeftControl) || kb.IsKeyPressed(Key.RightControl))
            && !kb.IsKeyPressed(Key.LeftAlt) && !kb.IsKeyPressed(Key.RightAlt);
        if (shortcut)
        {
            if (kb.IsKeyJustPressed(Key.A)) { SelectRange(0, value.Length); return; }
            if (kb.IsKeyJustPressed(Key.C)) { CopySelection(); return; }
            if (kb.IsKeyJustPressed(Key.X)) { CutSelection(); return; }
            if (kb.IsKeyJustPressed(Key.V)) { PasteClipboard(); return; }
            if (kb.IsKeyJustPressed(Key.Z) || kb.IsKeyJustPressed(Key.Y))
            {
                var undo = Lumora.Core.Components.UndoManager.ForLocalUser(World.IsUserspace
                    ? Engine.Current?.WorldManager?.FocusedWorld : World);
                // undo history is the user's own, never the field's
                using (PermissionEngine.PauseControlUse())
                {
                    if (kb.IsKeyJustPressed(Key.Y) || shift) undo?.Redo(); else undo?.Undo();
                }
                return;
            }
        }

        string typed = shortcut ? string.Empty : kb.GetTypedText();
        if (!string.IsNullOrEmpty(typed))
            changed |= InsertText(ref value, typed);

        // Ctrl steps by words, arrows hop, Backspace and Delete eat a word
        // arrows repeat on the same clock as Backspace -xlinka
        bool word = shortcut;
        double now = World?.Time?.TotalTime ?? 0.0;
        int backs = Presses(kb, Key.Backspace, ref _backspaceRepeat, now);
        int deletes = Presses(kb, Key.Delete, ref _deleteRepeat, now);
        if (Lines != null && !changed && (backs > 0 && Leaves(value, LineExit.Back) || deletes > 0 && Leaves(value, LineExit.Delete)))
            return;
        for (int i = 0; i < backs; i++) changed |= word ? DeleteWordBack(ref value) : DeleteBack(ref value);
        for (int i = 0; i < deletes; i++) changed |= word ? DeleteWordForward(ref value) : DeleteForward(ref value);

        int lefts = Presses(kb, Key.LeftArrow, ref _leftRepeat, now);
        int rights = Presses(kb, Key.RightArrow, ref _rightRepeat, now);
        int ups = Presses(kb, Key.UpArrow, ref _upRepeat, now);
        int downs = Presses(kb, Key.DownArrow, ref _downRepeat, now);
        if (Lines != null && !changed && !shift && (lefts > 0 && Leaves(value, LineExit.Left) || rights > 0 && Leaves(value, LineExit.Right)
            || ups > 0 && Leaves(value, LineExit.Up) || downs > 0 && Leaves(value, LineExit.Down)))
            return;
        for (int i = 0; i < lefts; i++) { MoveCaret(StepLeft(value, shift, word), shift); caretMoved = true; }
        for (int i = 0; i < rights; i++) { MoveCaret(StepRight(value, shift, word), shift, value.Length); caretMoved = true; }
        // Home/End are line relative, single line has no newlines so nothing changes there
        // with Ctrl the whole texts ends. Up/Down keep the column and hop to the same spot on the neighbour line, the
        // caret moves a multi-line editor needs -xlinka
        if (kb.IsKeyJustPressed(Key.Home)) { MoveCaret(word ? 0 : LineStartOf(value, _caret), shift, value.Length); caretMoved = true; }
        if (kb.IsKeyJustPressed(Key.End)) { MoveCaret(word ? value.Length : LineEndOf(value, _caret), shift, value.Length); caretMoved = true; }
        for (int i = 0; i < ups; i++) { MoveCaret(CaretLineStep(value, _caret, up: true), shift, value.Length); caretMoved = true; }
        for (int i = 0; i < downs; i++) { MoveCaret(CaretLineStep(value, _caret, up: false), shift, value.Length); caretMoved = true; }

        // multi-line Tab indents with spaces. Tab is stripped from typed text so it's handled here
        if (Multiline.Value && kb.IsKeyJustPressed(Key.Tab))
            changed |= InsertLiteral(ref value, IndentText);

        bool enter = kb.IsKeyJustPressed(Key.Return) || kb.IsKeyJustPressed(Key.KeypadEnter);
        bool escape = kb.IsKeyJustPressed(Key.Escape);

        if (enter && BreaksLine(shift))
        {
            changed |= InsertLiteral(ref value, "\n");
            enter = false;
        }

        if (changed)
            ApplyValue(value);
        if (changed || caretMoved)
            UpdateDisplay();

        if (enter && IsFocused && Leaves(Text.Value ?? string.Empty, LineExit.Enter)) return;
        if (enter) { Submit(); return; }
        if (escape) { Cancel(); return; }
    }

    // true when Lines took the key. up and down always get offered since only Lines knows where the drawn rows of a
    // wrapped line are
    private bool Leaves(string value, LineExit exit)
    {
        if (Lines is not { } lines)
            return false;
        bool atEnd = exit switch
        {
            LineExit.Back or LineExit.Left => _caret <= 0 && !HasSelection(),
            LineExit.Delete or LineExit.Right => _caret >= value.Length && !HasSelection(),
            _ => true,
        };
        return atEnd && lines.Leave(this, exit);
    }

    private void ResetRepeats()
    {
        _backspaceRepeat.Reset();
        _deleteRepeat.Reset();
        _leftRepeat.Reset();
        _rightRepeat.Reset();
        _upRepeat.Reset();
        _downRepeat.Reset();
    }

    private static int Presses(Keyboard keyboard, Key key, ref KeyRepeat repeat, double now)
    {
        if (keyboard.IsKeyJustPressed(key)) { repeat.Begin(now); return 1; }
        return repeat.Advance(keyboard.IsKeyPressed(key), now);
    }

    // bare arrow with a selection just drops the caret on the selection's near edge
    private int StepLeft(string value, bool shift, bool word)
    {
        if (!shift && HasSelection())
            return System.Math.Min(_selStart, _caret);
        return word ? WordStartBefore(value, _caret) : TextElements.Previous(value, _caret);
    }

    private int StepRight(string value, bool shift, bool word)
    {
        if (!shift && HasSelection())
            return System.Math.Max(_selStart, _caret);
        return word ? WordStartAfter(value, _caret) : TextElements.Next(value, _caret);
    }

    // a word is letters, digits and underscores. left lands on the start of the word before the caret, right on the start
    // of the next. a masked field is one word so its gaps stay hidden
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private int WordStartBefore(string s, int caret)
    {
        int i = System.Math.Clamp(caret, 0, s.Length);
        if (Mask.Value)
            return 0;
        while (i > 0 && !IsWordChar(s[i - 1])) i--;
        while (i > 0 && IsWordChar(s[i - 1])) i--;
        return TextElements.Floor(s, i);
    }

    private int WordStartAfter(string s, int caret)
    {
        int i = System.Math.Clamp(caret, 0, s.Length);
        if (Mask.Value)
            return s.Length;
        while (i < s.Length && IsWordChar(s[i])) i++;
        while (i < s.Length && !IsWordChar(s[i])) i++;
        return TextElements.Floor(s, i);
    }

    private static int LineStartOf(string s, int caret)
    {
        int i = System.Math.Clamp(caret, 0, s.Length) - 1;
        while (i >= 0 && s[i] != '\n') i--;
        return i + 1;
    }

    // index of the newline ending the caret's line, s.Length on the last line
    private static int LineEndOf(string s, int caret)
    {
        int i = System.Math.Clamp(caret, 0, s.Length);
        while (i < s.Length && s[i] != '\n') i++;
        return i;
    }

    private static int CaretLineStep(string s, int caret, bool up)
    {
        int lineStart = LineStartOf(s, caret);
        int column = caret - lineStart;
        if (up)
        {
            if (lineStart == 0)
                return 0; // already on the first line
            int prevEnd = lineStart - 1; // the '\n' before this line
            int prevStart = LineStartOf(s, prevEnd);
            return System.Math.Min(prevStart + column, prevEnd);
        }
        int lineEnd = LineEndOf(s, caret);
        if (lineEnd >= s.Length)
            return s.Length; // already on the last line
        int nextStart = lineEnd + 1;
        int nextEnd = LineEndOf(s, nextStart);
        return System.Math.Min(nextStart + column, nextEnd);
    }

    // EDITING PRIMITIVES
    // every insert and delete goes through these three, hardware keys in OnUpdate and VR keys through the public
    // surface below -xlinka

    private const string IndentText = "    ";

    private void ClampCaret(string value)
    {
        _caret = TextElements.Floor(value, System.Math.Clamp(_caret, 0, value.Length));
        if (_selStart >= 0) _selStart = TextElements.Floor(value, _selStart);
    }

    // printable chars only, control codes and DEL dropped, which keeps stray newlines out of single-line fields
    // newlines and indents go through InsertLiteral
    private bool InsertText(ref string value, string typed)
    {
        int max = MaxLength.Value;
        bool changed = false;
        var characters = StringInfo.GetTextElementEnumerator(typed);
        while (characters.MoveNext())
        {
            string character = characters.GetTextElement();
            if (character[0] < ' ' || character[0] == (char)127)
                continue;
            if (HasSelection())
            {
                DeleteSelection(ref value);
                changed = true;
            }
            if (max > 0 && value.Length + character.Length > max)
                break;
            value = value.Insert(_caret, character);
            _caret += character.Length;
            changed = true;
        }
        return changed;
    }

    // verbatim insert for what the printable filter eats, newline and tab indent
    private bool InsertLiteral(ref string value, string literal)
    {
        int max = MaxLength.Value;
        int selected = HasSelection()
            ? System.Math.Abs(System.Math.Clamp(_caret, 0, value.Length) - System.Math.Clamp(_selStart, 0, value.Length)) : 0;
        if (literal.Length == 0 || max > 0 && value.Length - selected + literal.Length > max)
            return false;
        if (HasSelection())
            DeleteSelection(ref value);
        value = value.Insert(_caret, literal);
        _caret += literal.Length;
        return true;
    }

    private bool DeleteBack(ref string value)
    {
        if (HasSelection())
        {
            DeleteSelection(ref value);
            return true;
        }
        if (_caret <= 0)
            return false;
        int start = TextElements.Previous(value, _caret);
        value = value.Remove(start, _caret - start);
        _caret = start;
        return true;
    }

    private bool DeleteForward(ref string value)
    {
        if (HasSelection()) { DeleteSelection(ref value); return true; }
        if (_caret >= value.Length) return false;
        int end = TextElements.Next(value, _caret);
        value = value.Remove(_caret, end - _caret);
        return true;
    }

    private bool DeleteWordBack(ref string value)
    {
        if (HasSelection()) { DeleteSelection(ref value); return true; }
        int start = WordStartBefore(value, _caret);
        if (start >= _caret) return false;
        value = value.Remove(start, _caret - start);
        _caret = start;
        return true;
    }

    private bool DeleteWordForward(ref string value)
    {
        if (HasSelection()) { DeleteSelection(ref value); return true; }
        int end = WordStartAfter(value, _caret);
        if (end <= _caret) return false;
        value = value.Remove(_caret, end - _caret);
        return true;
    }

    private bool HasSelection() => _selStart >= 0 && _selStart != _caret;

    private void DeleteSelection(ref string value)
    {
        int s = _selStart < _caret ? _selStart : _caret;
        int e = _selStart < _caret ? _caret : _selStart;
        s = System.Math.Clamp(s, 0, value.Length);
        e = System.Math.Clamp(e, 0, value.Length);
        if (e > s)
            value = value.Remove(s, e - s);
        _caret = s;
        _selStart = -1;
    }

    private void MoveCaret(int target, bool extendSelection, int limit = 0)
    {
        if (extendSelection)
        {
            if (_selStart < 0) _selStart = _caret; // start a selection from the old caret
        }
        else
        {
            _selStart = -1;
        }

        if (target < 0) target = 0;
        if (limit > 0 && target > limit) target = limit;
        _caret = TextElements.Floor(Text.Value ?? string.Empty, target);
    }

    private void ApplyValue(string value)
    {
        if (value == (Text.Value ?? string.Empty))
            return;
        Text.Value = value; // OnChanges -> UpdateDisplay
        EditingChanged?.Invoke(this, value);
        if (ChangeAction.Target is { } changed)
        {
            using (ForeignActionScope(this, changed.Target))
                changed.Invoke(this, value);
        }
    }

    // TYPING SURFACE -xlinka

    private bool CanType => CanInteract && IsFocused && !ReadOnly.Value;

    public void TypeString(string text)
    {
        if (!CanType || string.IsNullOrEmpty(text))
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (InsertText(ref value, text))
            ApplyValue(value);
        UpdateDisplay();
    }

    public void PressBackspace()
    {
        if (!CanType)
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (Leaves(value, LineExit.Back))
            return;
        if (DeleteBack(ref value))
            ApplyValue(value);
        UpdateDisplay();
    }

    public void PressDelete()
    {
        if (!CanType) return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (Leaves(value, LineExit.Delete))
            return;
        if (DeleteForward(ref value)) ApplyValue(value);
        UpdateDisplay();
    }

    internal bool BreaksLine(bool shift)
        => Multiline.Value && (!SubmitOnEnter.Value || shift)
           || shift && Slot?.GetComponentInParents<EditorRow>() is { TakesLineBreaks: true };

    public void PressEnter(bool shift = false)
    {
        if (!CanType)
            return;
        using var use = new LocalUse(this);
        if (Leaves(Text.Value ?? string.Empty, LineExit.Enter))
            return;
        if (!BreaksLine(shift))
        {
            Submit();
            return;
        }
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (InsertLiteral(ref value, "\n"))
            ApplyValue(value);
        UpdateDisplay();
    }

    // indent, multi-line fields only. single-line Tab does nothing on the hardware keyboard either
    // a focus hop just for the virtual key would make the two keyboards disagree on the same field -xlinka
    public void PressTab()
    {
        if (!CanType || !Multiline.Value)
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (InsertLiteral(ref value, IndentText))
            ApplyValue(value);
        UpdateDisplay();
    }

    public void MoveCaretBy(int delta)
    {
        if (IsDestroyed || !IsFocused || delta == 0)
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (Leaves(value, delta < 0 ? LineExit.Left : LineExit.Right))
            return;
        int target = _caret;
        for (int i = 0; i < System.Math.Min(System.Math.Abs((long)delta), value.Length); i++)
            target = delta < 0 ? TextElements.Previous(value, target) : TextElements.Next(value, target);
        MoveCaret(target, false, value.Length);
        UpdateDisplay();
    }

    // same helper as the Up/Down keys in OnUpdate. single-line fields have no neighbour line, lands on the document edge
    public void MoveCaretLine(bool up)
    {
        if (IsDestroyed || !IsFocused)
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        if (Leaves(value, up ? LineExit.Up : LineExit.Down))
            return;
        MoveCaret(CaretLineStep(value, _caret, up), false, value.Length);
        UpdateDisplay();
    }

    // Home/End, line-relative, same helpers as the hardware keys
    public void MoveCaretToLineEdge(bool start)
    {
        if (IsDestroyed || !IsFocused)
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        MoveCaret(start ? LineStartOf(value, _caret) : LineEndOf(value, _caret), false, value.Length);
        UpdateDisplay();
    }

    public void SelectRange(int anchor, int caret)
    {
        if (IsDestroyed || !IsFocused)
            return;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        _caret = System.Math.Clamp(caret, 0, value.Length);
        int start = System.Math.Clamp(anchor, 0, value.Length);
        _selStart = start == _caret ? -1 : start;
        ClampCaret(value);
        UpdateDisplay();
    }

    // CLIPBOARD
    // the platform clipboard is injected by the runner, null on a headless build, so everything here no-ops instead
    // of throwing -xlinka

    private static IClipboardText? Clipboard => Engine.Current?.InputInterface?.ClipboardText;

    public static bool ClipboardAvailable => Clipboard != null;

    private string SelectedText(string value)
    {
        if (!HasSelection())
            return string.Empty;
        int s = System.Math.Clamp(_selStart < _caret ? _selStart : _caret, 0, value.Length);
        int e = System.Math.Clamp(_selStart < _caret ? _caret : _selStart, 0, value.Length);
        return e > s ? value.Substring(s, e - s) : string.Empty;
    }

    // selection, or the whole value with no selection
    // returns what went on the clipboard so callers don't read the OS clipboard back
    public string CopySelection()
    {
        if (IsDestroyed || !IsFocused)
            return string.Empty;
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        string copied = HasSelection() ? SelectedText(value) : value;
        if (copied.Length == 0)
            return string.Empty;
        Clipboard?.SetText(copied);
        return copied;
    }

    // copy then delete, only with a selection. a bare cut emptying the field bins everything typed on one mis-hit and
    // text fields have no undo, so fuck that -xlinka
    public string CutSelection()
    {
        if (!CanType || !HasSelection())
            return string.Empty;
        using var use = new LocalUse(this);
        string value = Text.Value ?? string.Empty;
        ClampCaret(value);
        string copied = SelectedText(value);
        if (copied.Length == 0)
            return string.Empty;
        Clipboard?.SetText(copied);
        DeleteSelection(ref value);
        ApplyValue(value);
        UpdateDisplay();
        return copied;
    }

    // InsertText's printable filter drops control codes, which strips newlines from a single-line field.
    // a multi-line field puts the breaks back with the literal insert Enter uses -xlinka
    public bool PasteClipboard()
    {
        if (!CanType)
            return false;
        using var use = new LocalUse(this);
        string text = Clipboard?.GetText() ?? string.Empty;
        if (text.Length == 0)
            return false;

        PasteText(text);
        return true;
    }

    public void PasteText(string text)
    {
        if (!CanType || string.IsNullOrEmpty(text))
            return;
        using var use = new LocalUse(this);
        if (Lines?.Paste(this, text) == true)
            return;
        if (!Multiline.Value)
        {
            TypeString(text);
            return;
        }

        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                string value = Text.Value ?? string.Empty;
                ClampCaret(value);
                if (InsertLiteral(ref value, "\n"))
                    ApplyValue(value);
                UpdateDisplay();
            }
            TypeString(lines[i]);
        }
    }

    // focus only gates the action maps keyboard source, InputInterface raises TextFocusHeld off Focused
    // holding the whole desktop channel would freeze mouse look, orbit and free camera and park the VR sticks -xlinka
    public void Focus()
    {
        if (ReferenceEquals(_focused, this))
            return;
        _focused?.Unfocus();
        using var use = new LocalUse(this);
        ResetRefusalNotice();
        _focused = this;
        _focusedAt = World?.Time.UpdateIndex ?? 0UL;
        ResetRepeats();
        _caret = (Text.Value ?? string.Empty).Length;
        _selStart = -1;
        UpdateDisplay();
        EditingStarted?.Invoke(this);
        // the text a blur is held against is taken after the hooks, one may swap a rounded number for the full one
        _focusText = Text.Value ?? string.Empty;
    }

    // a press anywhere but the field ends the edit like a click away. the field, anything inside it and a surface
    // that types into it like the on-screen keyboard keep it
    // canvases report the element a press lands on, the laser what it hit in the world, or null -xlinka
    public static void PressedAt(Slot? at, User? by)
    {
        var field = _focused;
        if (field == null || field.IsDestroyed || field.Slot == null)
            return;
        if (by != null && !by.IsLocal)
            return;
        for (var slot = at; slot != null; slot = slot.Parent)
        {
            if (ReferenceEquals(slot, field.Slot) || KeepsFocus(slot))
                return;
        }
        field.Unfocus();
    }

    internal static bool KeepsFocus(Slot slot)
    {
        foreach (var component in slot.Components)
        {
            if (component is IKeepsTextFocus)
                return true;
        }
        return false;
    }

    // blur path, drop focus, release the keyboard, fire FocusLost. click-away, another field and the VR keyboards
    // Close land here
    // SubmitOnBlur fields submit what was typed if anything was, other fields commit nothing
    public void Unfocus()
    {
        using var use = new LocalUse(this);
        if (EndFocus(out string text) && SubmitOnBlur.Value && !string.Equals(text, _focusText, StringComparison.Ordinal))
            RaiseSubmitted(text);
    }

    // Escape from either keyboard, drops the edit on every field, SubmitOnBlur or not
    public void Cancel()
    {
        using var use = new LocalUse(this);
        EndFocus(out _);
    }

    private bool EndFocus(out string text)
    {
        ResetRepeats();
        bool was = ReferenceEquals(_focused, this);
        if (was)
        {
            _focused = null;
            ApplyFinishHandling();
        }
        _selStart = -1;
        UpdateDisplay();
        text = Text.Value ?? string.Empty;
        if (was)
            FocusLost?.Invoke(this, text);
        return was;
    }

    // per FinishHandling, an empty or blank value becomes null
    private void ApplyFinishHandling()
    {
        string? value = Text.Value;
        if (value == null || ReadOnly.Value)
            return;
        bool clear = FinishHandling.Value switch
        {
            TextFinishHandling.EmptyBecomesNull => value.Length == 0,
            TextFinishHandling.BlankBecomesNull => string.IsNullOrWhiteSpace(value),
            _ => false,
        };
        if (clear)
            Text.Value = null!;
    }

    private void Submit()
    {
        Submitting = true;
        try
        {
            EndFocus(out string value);
            RaiseSubmitted(value);
        }
        finally
        {
            Submitting = false;
        }
    }

    private void RaiseSubmitted(string value)
    {
        EditingFinished?.Invoke(this, value);
        if (SubmitAction.Target is { } submitted)
        {
            using (ForeignActionScope(this, submitted.Target))
                submitted.Invoke(this, value);
        }
    }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        // one line of a longer text isnt a card by itself, gripping it carries the whole board
        if (Mask.Value || World == null || !CanInteract || Lines != null)
            return null;
        var editor = Slot?.GetComponentInParents<EditorRow>();
        return editor != null
            ? editor.CopyValue(this, spawnPoint)
            : ValueGrip.Spawn(World, Text, spawnPoint);
    }

    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        if (!CanInteract || ReadOnly.Value)
            return false;
        using var use = new LocalUse(this);
        if (Slot?.GetComponentInParents<EditorRow>() is { } editor)
            return editor.ReceiveValue(held, grabber, this);
        foreach (var item in held)
        {
            if (item is not Component { Slot: { } slot } || slot.GetComponent<ValueGrip>() is not { } card
                || !card.TryGetValue(out var value, out _))
                continue;
            Focus();
            _selStart = 0;
            _caret = (Text.Value ?? string.Empty).Length;
            string copied = Text.Value ?? string.Empty;
            DeleteSelection(ref copied);
            ApplyValue(copied);
            PasteText(ValueCardConversion.Display(value));
            Submit();
            card.Consume(item, grabber);
            return true;
        }
        return false;
    }

    private void UpdateDisplay()
    {
        string? raw = Text.Value;
        string value = raw ?? string.Empty;
        string masked = Mask.Value && value.Length > 0 ? new string('•', value.Length) : value;

        // no text and no placeholder leaves the shown text empty so the Text shows its own null hint
        string? content;
        if (IsFocused)
            content = masked;
        else if (value.Length == 0)
            content = string.IsNullOrEmpty(Placeholder.Value) ? raw : Placeholder.Value;
        else
            content = masked;

        ContentDrive.SetValue(content!);

        // caret goes on whatever Text the content drive targets, not necessarily the child named Text
        if (ContentDrive.Target is Lumora.Core.Networking.Sync.SyncElement { Parent: Helio.UI.Text driven }
            && !driven.IsDestroyed && !ReferenceEquals(driven, _text))
            _text = driven;

        if (_text != null)
        {
            int length = content?.Length ?? 0;
            if (IsFocused)
            {
                _text.ResetCaretBlink();
                _text.CaretPosition.Value = System.Math.Clamp(_caret, 0, length);
                _text.SelectionStart.Value = HasSelection() ? System.Math.Clamp(_selStart, 0, length) : -1;
            }
            else
            {
                if (_text.CaretPosition.Value != -1) _text.CaretPosition.Value = -1;
                if (_text.SelectionStart.Value != -1) _text.SelectionStart.Value = -1;
            }
        }
    }
}
