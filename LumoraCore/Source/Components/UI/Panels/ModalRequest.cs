// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public enum ModalOptionStyle
{
    Neutral,
    Accent,
    Destructive,
}

public sealed class ModalOption
{
    public LocaleText Label;
    public ModalOptionStyle Style;

    public ModalOption(LocaleText label, ModalOptionStyle style = ModalOptionStyle.Neutral)
    {
        Label = label;
        Style = style;
    }
}

// Index -1 when dismissed. branch on Confirmed never on non-empty Text, an empty prompt result is valid
public readonly struct ModalResult
{
    public readonly int Index;
    public readonly string Text;

    // chosen pick list row, -1 with no list
    public readonly int Choice;

    public ModalResult(int index, string text, int choice)
    {
        Index = index;
        Text = text ?? string.Empty;
        Choice = choice;
    }

    public ModalResult(int index, string text)
    {
        Index = index;
        Text = text ?? string.Empty;
        Choice = -1;
    }

    public bool Confirmed => Index >= 0;
}

// modals are local UI, these never go into the synced data model
public sealed class ModalChoice
{
    public LocaleText Label;
    public LocaleText Detail;

    public ModalChoice(LocaleText label, LocaleText detail = default)
    {
        Label = label;
        Detail = detail;
    }
}

public sealed class ModalRequest
{
    public LocaleText Title;
    public LocaleText Message;
    // extra height past the usual three or four lines, for messages that always run long
    public float ExtraMessageHeight;
    public readonly List<ModalOption> Options = new();

    // A VERTICAL PICK LIST -xlinka
    public readonly List<ModalChoice> Choices = new();

    // starting row, also what comes back if confirmed untouched
    public int SelectedChoice = -1;

    // raised on row pick, before any button press, for previewing pickers
    public Action<int>? ChoiceChanged;

    // compact pickers filter by name/detail and commit through ChoiceChanged on one click, dismissing never calls it
    public bool SearchChoices;
    public bool CloseOnChoice;

    public ModalRequest AddChoice(LocaleText label, LocaleText detail = default)
    {
        Choices.Add(new ModalChoice(label, detail));
        return this;
    }

    // custom widgets between message and buttons. runs again on rebuild, so their state lives with the caller
    public Action<Slot, ModalHost>? BuildBody;
    public float BodyHeight;

    // text field between message and buttons
    public bool Prompt;
    public LocaleText PromptPlaceholder;
    public string PromptInitial = string.Empty;

    // option a scrim click or screen close counts as. -1 reports a plain dismiss, for confirm dialogs
    public int CancelIndex = -1;

    // option fired by Enter in the prompt field, -1 = Enter only commits the text
    public int DefaultIndex = -1;

    public bool DismissOnScrim = true;

    // only an option closes it, a screen switch leaves it up. for a question someone else is waiting on - xlinka
    public bool StaysUntilChosen;

    // each answer as wide as its words and the card as wide as the row needs, up to the screen. for a row of answers
    // too long to share equal widths
    public bool FitOptions;

    public Slot? Invoker;

    public Action<ModalResult>? Completed;

    public ModalRequest AddOption(LocaleText label, ModalOptionStyle style = ModalOptionStyle.Neutral)
    {
        Options.Add(new ModalOption(label, style));
        return this;
    }
}
