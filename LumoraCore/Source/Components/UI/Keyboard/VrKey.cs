// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Input;

namespace Lumora.Core.Components.UI;

// key owns repeat, Button only gives edges so read the live press state each frame next to the timer
// key slots go inactive with the panel, the default Slot.IsActive gate stops a hidden keyboard repeating -xlinka
[ComponentCategory("UI")]
public sealed class VrKey : Component
{
    public readonly Sync<string> Glyph;
    public readonly Sync<string> ShiftGlyph;
    public readonly Sync<VrKeyRole> Role;
    public readonly SyncRef<VrKeyboard> Keyboard;
    // keyboard rewrites every Label in one pass when shift flips
    public readonly SyncRef<Text> Label;
    // corner glyph showing whichever face is NOT active, only on keys with two different faces. null on letters and
    // modifiers, see VrKeyboard.BuildKey
    public readonly SyncRef<Text> AltLabel;

    private Button? _button;
    // per-peer repeat timing, holding a key is local input, not synced
    private KeyRepeat _repeat;
    private TextInput? _pressedField;

    public VrKey()
    {
        Glyph = new Sync<string>(this, string.Empty);
        ShiftGlyph = new Sync<string>(this, string.Empty);
        Role = new Sync<VrKeyRole>(this, VrKeyRole.Character);
        Keyboard = new SyncRef<VrKeyboard>(this);
        Label = new SyncRef<Text>(this);
        AltLabel = new SyncRef<Text>(this);
    }

    // Shift/Enter/Escape/Close/Copy/Paste never repeat, a held Enter resubmits a form over and over and a held Close
    // is
    // just Close -xlinka
    public bool Repeats => Role.Value switch
    {
        VrKeyRole.Character => true,
        VrKeyRole.Space => true,
        VrKeyRole.Backspace => true,
        VrKeyRole.Tab => true,
        VrKeyRole.ArrowLeft => true,
        VrKeyRole.ArrowRight => true,
        VrKeyRole.ArrowUp => true,
        VrKeyRole.ArrowDown => true,
        _ => false,
    };

    public override void OnStart()
    {
        base.OnStart();
        _button = Slot?.GetComponent<Button>();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var keyboard = Keyboard.Target;
        _button ??= Slot?.GetComponent<Button>();
        bool held = Repeats && Enabled.Value && Slot is { IsActive: true }
            && keyboard is { IsDestroyed: false }
            && keyboard.Slot.IsActive && !keyboard.IsGrabbed
            && ReferenceEquals(_pressedField, TextInput.Focused)
            && _button is { IsDestroyed: false, CanInteract: true }
            && _button.PushedNow;
        int count = _repeat.Advance(held, Now, keyboard?.RepeatInterval.Value ?? KeyRepeat.DefaultInterval);
        for (int i = 0; i < count; i++) keyboard!.HandleKey(this);
    }

    // no shifted face like space, enter, specials = same glyph either way
    public string ActiveGlyph(bool shift)
    {
        string shifted = ShiftGlyph.Value ?? string.Empty;
        if (shift && shifted.Length > 0)
            return shifted;
        return Glyph.Value ?? string.Empty;
    }

    // faces differ by more than case ('1' and '!', ',' and '<'). a letter key is one glyph twice, stays a single big
    // letter
    public bool HasDualFace
    {
        get
        {
            string glyph = Glyph.Value ?? string.Empty;
            string shifted = ShiftGlyph.Value ?? string.Empty;
            return shifted.Length > 0 && !string.Equals(glyph, shifted, StringComparison.OrdinalIgnoreCase);
        }
    }

    // caps lock only flips these, digits and symbols stay on shift
    public bool IsLetter => Role.Value == VrKeyRole.Character && Glyph.Value is { Length: 1 } glyph && char.IsLetter(glyph[0]);

    public void ApplyShiftState(bool shift)
    {
        if (Role.Value != VrKeyRole.Character)
            return;
        // retext never rebuild, runs over every key on each shift flip and a rebuild would re-mesh the
        // row AND drop its color driver, a right mess
        SetContent(Label.Target, ActiveGlyph(shift));
        SetContent(AltLabel.Target, ActiveGlyph(!shift));
    }

    private static void SetContent(Text? text, string content)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (text.Content.Value != content)
            text.Content.Value = content;
    }

    [SyncMethod]
    public void OnPressed(Button button, UIInteractionContext context)
    {
        _button = button;
        _pressedField = TextInput.Focused;
        _repeat.Begin(Now, Keyboard.Target?.RepeatDelay.Value ?? KeyRepeat.DefaultDelay);
        Keyboard.Target?.HandleKey(this);
    }

    private double Now => World?.Time?.TotalTime ?? 0.0;

    public override void OnDisabled()
    {
        _repeat.Reset();
        base.OnDisabled();
    }
}
