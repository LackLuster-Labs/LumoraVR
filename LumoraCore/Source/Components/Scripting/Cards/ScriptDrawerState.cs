// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Scripting;

// what a card's drawer shows, kept with the node because every edit builds the card again. this machine's only -xlinka
internal sealed class ScriptDrawerState
{
    // half picked family, Name "dict" with "string" already in Picked
    internal sealed record Family(string Name, List<string> Picked);

    public ScriptDrawerPage Page;
    public bool Open;

    // types page. Gives and Index say which port row it was opened for, unless Argument isnt -1, then its that type argument
    public bool Gives;
    public int Index;
    public int Argument = -1;
    public readonly List<Family> Families = new();
    public int Shelf;
    public string Query = string.Empty;

    public ScriptFunctionUse Use;
    public string Port = string.Empty;

    // page index of the open list
    public int At;

    // why an edit was refused and the row it shows under, -1 = top of the page
    public string Refusal = string.Empty;
    public bool RefusedGives;
    public int RefusedRow = -1;

    // OpenedItself = it opened to ask for a missing name or Function. Shut = closed by hand, so it stays closed
    public bool OpenedItself;
    public bool Shut;

    public bool ForOnePick;

    public void GoHome()
    {
        Page = ScriptDrawerPage.Home;
        Families.Clear();
        Query = string.Empty;
        At = 0;
        Argument = -1;
        Use = ScriptFunctionUse.Card;
        Port = string.Empty;
        ClearRefusal();
    }

    public void ClearRefusal()
    {
        Refusal = string.Empty;
        RefusedRow = -1;
    }
}
