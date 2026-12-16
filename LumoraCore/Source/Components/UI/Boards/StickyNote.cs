// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// shows and edits the original note while its board is there. it keeps a copy as well, so a sticky taken home or left
// without its board still has the words - xlinka
[ComponentCategory("UI/Boards")]
public sealed class StickyNote : WritingSurface
{
    private const float Inset = 14f;
    private const float Row = 32f;
    private const double CopyEvery = 1.0;

    public readonly SyncRef<NotesBoard> Board = new();
    public readonly Sync<string> NoteKey = new(string.Empty);

    private SharedField? _title;
    private LineSheet? _sheet;
    private BoardChip? _tick;
    private BoardChip? _away;
    private string _shown = string.Empty;
    private WrittenEntry? _on;
    private bool _typing;
    private double _nextCopy;
    private long _seen;

    internal override float2 StartSize => new(310f, 300f);
    internal override float2 LeastSize => new(220f, 180f);
    protected override string StoreName => "Note";
    protected override LocaleText KindName => BoardLocale.Sticky;
    protected override bool TakesStickies => false;
    protected override float Depth => 0.002f;
    protected override float Thickness => 0.004f;
    protected override WritingSurface Rules => Linked != null ? Board.Target! : this;
    protected override color Ground => BoardPaint.Sheet(Note?.Colour.Value ?? BoardColour.Plain);

    internal LineSheet? Sheet => _sheet;
    internal SharedField? Title => _title;

    internal NoteEntry? Linked => Board.Target is { IsDestroyed: false } board ? board.Find<NoteEntry>(NoteKey.Value) : null;

    internal NoteEntry? Own
    {
        get
        {
            foreach (var entry in All<NoteEntry>())
                return entry;
            return null;
        }
    }

    internal NoteEntry? Note => Linked ?? Own;

    private bool MayWriteNote => Linked is { } note ? note.Surface?.MayWrite == true : MayWrite;

    public override void OnAttach()
    {
        base.OnAttach();
        var magnet = Slot.AttachComponent<Magnet>();
        magnet.Radius.Value = 0.06f;
        magnet.SnapPoint.Value = new float3(0f, 0f, -(Depth + Thickness + 0.001f));
        magnet.UseSurfaces.Value = true;
    }

    protected override void FirstEntries() => Make<NoteEntry>(_ => { });

    internal static void TakeOut(NotesBoard board, NoteEntry note)
    {
        var world = board.World;
        if (world == null)
            return;
        if (ImportPanel.SpawnRefusal(world) is { } refusal)
        {
            ToolNotice.Say(world, BoardLocale.TakeOut.Resolve(), refusal);
            return;
        }
        int before = 0;
        foreach (var other in world.RootSlot.GetComponentsInChildren<StickyNote>())
        {
            if (ReferenceEquals(other.Board.Target, board))
                before++;
        }
        Slot slot;
        using (world.EnterSpawnAllocation())
        {
            slot = world.RootSlot.AddSlot("Sticky Note");
            var sticky = slot.AttachComponent<StickyNote>();
            sticky.Board.Target = board;
            sticky.NoteKey.Value = note.Key.Value;
            if (sticky.Own is { } own)
                CopyOnto(note, own);
        }
        var scale = board.Slot.GlobalScale;
        slot.GlobalScale = scale;
        var size = board.Metres;
        var mine = new float2(310f, 300f) * PanelScale;
        float down = System.Math.Min(before % 5 * 0.05f, MathF.Max(0f, size.y - mine.y));
        slot.GlobalRotation = board.Slot.GlobalRotation;
        slot.GlobalPosition = board.Slot.LocalPointToGlobal(new float3(size.x * 0.5f + mine.x * 0.5f + 0.03f + before / 5 * 0.05f, size.y * 0.5f - mine.y * 0.5f - down, 0.02f));
        InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { slot }, BoardLocale.StepTakeOut));
    }

    private void PutAway()
    {
        var world = World;
        bool linked = Linked != null;
        if (world == null || !Slot.MayDestroy())
        {
            TellRefused(BoardLocale.NotYourRole);
            return;
        }
        // gets the last keys out to the note and clears the typing mark before the slot goes
        _title?.Drop();
        _sheet?.Drop();
        Mark(false);
        var step = SlotExistenceUndoBatch.Destroy(world, new[] { Slot }, BoardLocale.StepPutAway);
        if (step == null)
        {
            Rebuild();
            return;
        }
        InspectorUndo.Record(world, step);
        ToolNotice.Say(world, (linked ? BoardLocale.PutAwayDone : BoardLocale.StickyDeleted).Resolve(),
            (linked ? BoardLocale.StillOnBoard : BoardLocale.UndoBrings).Resolve(), DashTheme.Positive);
    }

    private void KeepCopy()
    {
        double now = World!.Time.TotalTime;
        if (now < _nextCopy)
            return;
        _nextCopy = now + CopyEvery;
        if (Linked is not { } note || Own is not { } own || Same(note, own))
            return;
        // only one machine writes the copy, the stickys owner or the host when it belongs to the world
        if (!Slot.HostSetsUp && World.LocalUser?.HoldsByte(own.ReferenceID.GetUserByte()) != true)
            return;
        if (!own.Text.IsWriteAllowedQuietly())
            return;
        try
        {
            CopyOnto(note, own);
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool Same(NoteEntry a, NoteEntry b)
        => a.Title.Value == b.Title.Value && a.Text.Value == b.Text.Value && a.Day.Value == b.Day.Value && a.Colour.Value == b.Colour.Value;

    protected override void BuildFace(Slot content, float2 size)
    {
        float width = size.x - Inset * 2f;
        var title = BoardParts.Box(content, "Title", Inset, 10f, width, 32f);
        _title = new SharedField(this, title, Parts, 18f, BoardLocale.TitleHint.Resolve(), strong: true, boxed: false);
        float foot = size.y - Row - 10f;
        _sheet = new LineSheet(this, Parts, content, Inset, 46f, width, foot - 46f - 6f) { Hint = BoardLocale.WordsHint.Resolve() };
        _title.Onward = _sheet.FocusStart;
        var field = _title.Input;
        _sheet.Before = () => field.Focus();
        // the 14 keeps clear of the resize corner
        float half = (width - BoardParts.Gap - 14f) * 0.5f;
        _tick = Parts.Chip(content, BoardLocale.TickBox, _sheet.ToggleTick, Inset, foot, half, Row).With("check");
        _tick.Inner.Button.UnfocusOnPress.Value = false;
        _tick.Slot.AttachComponent<KeepsTyping>();
        _away = Parts.Chip(content, BoardLocale.PutAway, PutAway, Inset + half + BoardParts.Gap, foot, half, Row).With("close");
        BoardChip.Group(new[] { _tick, _away }, stacked: false);
        _on = null;
        _shown = string.Empty;
    }

    protected override void DropFace()
    {
        Mark(false);
        _title?.Drop();
        _sheet?.Drop();
        _title = null;
        _sheet = null;
        base.DropFace();
    }

    protected override void LetGo()
    {
        _title?.LetGo();
        _sheet?.LetGo();
    }

    protected override void RefreshFace()
    {
        if (_sheet == null || Note is not { } note)
            return;
        if (!ReferenceEquals(note, _on))
        {
            bool same = note.Key.Value == _shown;
            _on = note;
            _shown = note.Key.Value;
            if (same)
            {
                _title!.Swap(note, note.Title);
                _sheet.Swap(note, note.Text);
            }
            else
            {
                _title!.Bind(note, note.Title, BoardLocale.StepEditNote);
                _sheet.Bind(note, note.Text, BoardLocale.StepEditNote);
            }
        }
        bool write = MayWriteNote;
        _title!.Let(write);
        _sheet.Let(write);
        _tick!.Paint(on: false, can: write);
        bool linked = Linked != null;
        _away!.Say((linked ? BoardLocale.PutAway : BoardLocale.DeleteSticky).Resolve());
        _away.With(linked ? "close" : "trash").Paint(on: false, can: true, warns: !linked);
        PaintGround();
    }

    protected override void TickFace()
    {
        if (_sheet == null)
            return;
        if (!ReferenceEquals(Note, _on) || _on is { } on && !ReferenceEquals(on.Surface, this) && on.EditedAt.Value != _seen)
        {
            _seen = _on?.EditedAt.Value ?? 0;
            Dirty();
        }
        KeepCopy();
        _title!.Update();
        _sheet.Update();
        bool typing = _title.Focused || _sheet.Focused;
        if (typing != _typing)
            Mark(typing);
    }

    private void Mark(bool on)
    {
        _typing = on;
        if (_on is not { IsDestroyed: false, Surface: { } surface } entry)
            return;
        var me = World!.LocalUser!;
        surface.Mark(entry, () =>
        {
            if (on)
                entry.WritingBy.Target = me;
            else if (ReferenceEquals(entry.WritingBy.Target, me))
                entry.WritingBy.Target = null!;
        });
    }
}
