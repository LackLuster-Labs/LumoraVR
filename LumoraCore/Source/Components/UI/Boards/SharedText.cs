// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.UI.Boards;

// one text several people can type in at once. _shown is whats on this screen and _said is what the field last said, a
// remote change gets merged into _shown and whatever the field is still missing goes back out
internal sealed class SharedText
{
    // in letters. the whole text goes out on every write so anything longer only writes every LongWait seconds
    private const int LongText = 4000;
    private const double LongWait = 0.5;
    private const double Remembered = 2.0;
    private const int MostPast = 40;

    private readonly WritingSurface _surface;
    private readonly Action<string, string> _moved;
    private BoardEntry? _entry;
    private Sync<string>? _field;
    private Lumora.Core.Localization.LocaleText _step;
    private string _session = string.Empty;
    private string _shown = string.Empty;
    private string _said = string.Empty;
    // recent texts. a remote edit was made on top of one of these and when two writes cross its an older one than what is
    // here, merge against the wrong one and it fucking eats words - xlinka
    private readonly List<(string Text, double At)> _past = new();
    private double _next;
    private bool _writing;

    // moved gets the old and the new text, only for changes that didnt come from typing here
    public SharedText(WritingSurface surface, Action<string, string> moved)
    {
        _surface = surface;
        _moved = moved;
    }

    public string Shown => _shown;

    // a StickyNote edits an entry that lives on another board, writes have to go through that boards surface
    private WritingSurface Home => _entry?.Surface ?? _surface;

    public bool Behind => _field != null && _shown != _said;

    public void Bind(BoardEntry? entry, Sync<string>? field, Lumora.Core.Localization.LocaleText step)
    {
        if (ReferenceEquals(field, _field))
            return;
        Flush();
        Unbind();
        _entry = entry;
        _field = field;
        _step = step;
        _shown = _said = field?.Value ?? string.Empty;
        _past.Clear();
        Remember(_said);
        NewSession();
        if (field != null)
            field.OnChanged += Heard;
    }

    // an undo or the host can make the same entry again, typing carries on in the new one
    public void Swap(BoardEntry entry, Sync<string> field)
    {
        if (_field != null)
            _field.OnChanged -= Heard;
        _entry = entry;
        _field = field;
        field.OnChanged += Heard;
        Heard(field.Value);
    }

    public void Unbind()
    {
        if (_field != null)
            _field.OnChanged -= Heard;
        _field = null;
        _entry = null;
        _shown = _said = string.Empty;
        _past.Clear();
    }

    // keys after this are an undo step of their own
    public void NewSession() => _session = Guid.NewGuid().ToString("N");

    public bool Type(string text)
    {
        if (_field == null || _shown == text)
            return true;
        _shown = text;
        double now = Now;
        if (text.Length > LongText && now < _next)
            return true;
        return Say(now);
    }

    public void Update()
    {
        if (_field == null || _entry is not { IsDestroyed: false })
            return;
        if (Behind && Now >= _next)
            Say(Now);
    }

    public void Flush()
    {
        if (Behind && _entry is { IsDestroyed: false })
            Say(Now);
    }

    private bool Say(double now)
    {
        var field = _field!;
        string text = _shown;
        _next = now + (text.Length > LongText ? LongWait : 0.0);
        _writing = true;
        bool done;
        try
        {
            done = Home.Type(_entry!, field, text, _step, _session);
        }
        finally
        {
            _writing = false;
        }
        _said = field.Value ?? string.Empty;
        Remember(_said);
        if (done)
            return true;
        // refused, go back to what the field still holds
        string mine = _shown;
        _shown = _said;
        _moved(mine, _said);
        return false;
    }

    private double Now => _surface.World?.Time.TotalTime ?? 0.0;

    private void Remember(string text)
    {
        double now = Now;
        _past.Add((text, now));
        int old = 0;
        while (old < _past.Count - 1 && (_past.Count - old > MostPast || now - _past[old + 1].At > Remembered))
            old++;
        _past.RemoveRange(0, old);
    }

    // the recent text closest to theirs, the newest wins a tie. thats the base to merge from
    private string Known(string theirs)
    {
        string known = _said;
        int least = TextMerge.Apart(known, theirs);
        for (int i = _past.Count - 1; i >= 0 && least > 0; i--)
        {
            if (Now - _past[i].At > Remembered && i < _past.Count - 1)
                break;
            int apart = TextMerge.Apart(_past[i].Text, theirs);
            if (apart >= least)
                continue;
            least = apart;
            known = _past[i].Text;
        }
        return known;
    }

    private void Heard(string value)
    {
        if (_writing || _field == null)
            return;
        string theirs = value ?? string.Empty;
        if (theirs == _said)
            return;
        // an undo or redo played back here already knows all of it, no base to guess
        string known = Home.IsWriting ? _said : Known(theirs);
        string mine = _shown;
        _shown = TextMerge.Onto(known, mine, theirs);
        _said = theirs;
        Remember(theirs);
        if (_shown != mine)
            _moved(mine, _shown);
    }
}
