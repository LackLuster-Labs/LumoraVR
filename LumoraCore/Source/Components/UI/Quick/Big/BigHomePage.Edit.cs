// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class BigHomePage
{
    private const float LandingHeight = 62f;
    private const float EdgeRoom = 36f;
    private const float EdgeSpeed = 320f;

    private sealed class Cover
    {
        public Slot Slot = null!;
        public RoundedPanel Wash = null!;
        public DashedRim Rim = null!;
        public QuickEditHandle Handle = null!;
        public Slot Off = null!;
        // backing for a part while its dragged, the gaps between its cards would show whatever is underneath - xlinka
        public Slot Ground = null!;
        public bool Hovered;
    }

    private Part? _hand;
    private float _grip;
    private int _over = -1;
    private string? _picked;
    private string? _kept;
    private bool _startingOver;
    private Slot? _landing;
    private Slot? _foot;
    private Text? _footText;
    private Slot? _footRow;
    private readonly Dictionary<string, QuickButton> _putBack = new(StringComparer.Ordinal);
    private QuickButton? _bringBack;

    public bool Editing { get; private set; }

    internal string? PickedId => _picked;
    internal bool InHand => _hand != null;
    internal Slot? CrossOf(string id) => _parts.GetValueOrDefault(id)?.Cover?.Off;
    internal Slot? PutBackSlot(string id) => _putBack.GetValueOrDefault(id)?.Slot;
    internal Slot? BringBackSlot => _bringBack?.Slot;
    internal Slot? EditSlot => _restButtons?.FindChild("Edit", recursive: false);
    internal Slot? DoneSlot => _editButtons?.FindChild("Done", recursive: false);
    internal Slot? StartOverSlot => _startOver?.Slot;
    internal string FootShown => _footText?.Content.Value ?? string.Empty;

    public void SetEditing(bool on)
    {
        if (on == Editing || _content == null || Dash is not { } dash || on && _signedIn != true)
            return;
        Editing = on;
        _picked = null;
        _kept = null;
        if (on)
        {
            BuildEditing(dash);
            foreach (var id in First)
                CoverUp(_parts[id], dash);
        }
        else
        {
            if (_hand != null)
                LetGo();
            foreach (var part in _parts.Values)
            {
                if (part.Cover != null)
                    ListingStyle.SetActive(part.Cover.Slot, false);
            }
        }
        PaintButtons();
        PaintEditing();
        Lay(instant: !Slot.ActiveSelf.Value);
    }

    private bool BackInEditing()
    {
        if (!Editing)
            return false;
        if (_picked != null)
            Pick(null);
        else
            SetEditing(false);
        return true;
    }

    public void StartOver()
    {
        if (!Editing || !QuickLayout.HomeCustom)
            return;
        _picked = null;
        QuickLayout.ReadHome(_read, First);
        string kept = string.Join(",", _read);
        _startingOver = true;
        QuickLayout.StartHomeOver();
        _startingOver = false;
        _kept = kept;
        Changed();
    }

    internal void BringBack()
    {
        if (_kept is not { } kept)
            return;
        _kept = null;
        QuickLayout.WriteHome(kept.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Changed();
    }

    private void Changed()
    {
        Lay(instant: false);
        PaintButtons();
        PaintEditing();
    }

    private void BuildEditing(Dashboard dash)
    {
        if (_foot != null)
            return;
        _landing = SettingsUI.Child(_content!, "Landing", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(_landing, BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.1f), color.Transparent, DashTheme.RadiusCard);
        QuickHomePage.Dashes(_landing, DashTheme.AccentHover);
        _landing.ActiveSelf.Value = false;

        _foot = SettingsUI.Child(_content!, "Foot", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _foot.AttachComponent<DrawBatchRoot>();
        _footText = SettingsUI.Label(_foot, "Text", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -20f), float2.Zero, shrinkToFit: true);
        _footText.AutoSizeFloor.Value = LeastText;
        _footText.HitTarget.Value = false;
        _footRow = QuickCentre.Row(SettingsUI.Child(_foot, "Buttons", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -60f), new float2(0f, -28f)),
            "Row", 8f, MainAxisAlignment.Start);
        _bringBack = QuickButton.InRow(dash, _footRow, "BringBack", "undo", QuickEditLocale.BringBack, QuickButton.Look.Accent, BringBack);
        foreach (var id in First)
        {
            string put = id;
            _putBack[id] = QuickButton.InRow(dash, _footRow, "Put " + id, "plus", _parts[id].Name, QuickButton.Look.Plain, () => PutBack(put));
        }
        _foot.ActiveSelf.Value = false;
    }

    private void CoverUp(Part part, Dashboard dash)
    {
        if (part.Cover is { } had)
        {
            ListingStyle.SetActive(had.Slot, true);
            return;
        }
        var cover = part.Cover = new Cover { Slot = SettingsUI.Fill(part.Slot, "Edit", -14f, -7f, -10f, -7f) };
        cover.Ground = SettingsUI.Fill(part.Slot, "Ground", -14f, -7f, -10f, -7f);
        cover.Ground.OrderOffset.Value = -10;
        SettingsUI.Panel(cover.Ground, BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.06f), color.Transparent, DashTheme.RadiusCard);
        cover.Ground.ActiveSelf.Value = false;
        // one level over the part because the pieces in it draw in layers of their own
        cover.Slot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        cover.Wash = SettingsUI.Panel(cover.Slot, color.Transparent, color.Transparent, DashTheme.RadiusCard);
        cover.Rim = QuickHomePage.Dashes(cover.Slot, RimRest);
        cover.Handle = cover.Slot.AttachComponent<QuickEditHandle>();
        cover.Handle.Lifted = context => Lift(part, context);
        cover.Handle.Moved = context => Carry(part, context);
        cover.Handle.Dropped = () => Drop(part);
        cover.Handle.Picked = () => Pressed(part);
        cover.Handle.HoverEntered += _ => { cover.Hovered = true; Paint(part); };
        cover.Handle.HoverExited += _ => { cover.Hovered = false; Paint(part); };
        cover.Off = QuickHomePage.CrossOn(cover.Slot, dash, () => TakeOff(part));
    }

    private static readonly color RimRest = BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.62f);

    private void PaintEditing()
    {
        if (!Editing)
            return;
        foreach (var id in First)
            Paint(_parts[id]);
        bool away = _shown.Count < First.Length;
        LocaleTextRegistry.Bind(_footText, _picked != null ? QuickEditLocale.PickedHint(_parts[_picked].Name.Resolve())
            : _kept != null ? BigHomeLocale.StartedOver : away ? BigHomeLocale.EditHintAway : BigHomeLocale.EditHint);
        ListingStyle.SetTextColor(_footText!, _picked != null ? DashTheme.AccentHover : DashTheme.TextDim);
        foreach (var (id, button) in _putBack)
            ListingStyle.SetActive(button.Slot, !_shown.Contains(id));
        ListingStyle.SetActive(_bringBack!.Slot, _kept != null);
    }

    private void Paint(Part part)
    {
        if (part.Cover is not { } cover || cover.Slot.IsDestroyed)
            return;
        bool held = part.Id == _picked || ReferenceEquals(part, _hand);
        bool place = _picked != null && !held;
        SettingsUI.SetPaint(cover.Wash, held ? DashTheme.AccentHover.WithAlpha(0.05f) : color.Transparent, held ? DashTheme.AccentHover : color.Transparent, 1.5f);
        ListingStyle.SetActive(cover.Rim.Slot, !held);
        ListingStyle.SetActive(cover.Ground, ReferenceEquals(part, _hand));
        var rim = cover.Hovered || place ? DashTheme.AccentHover : RimRest;
        if (!cover.Rim.Tint.Value.Equals(rim))
            cover.Rim.Tint.Value = rim;
        LocaleTextRegistry.Bind(cover.Handle.Tip, place ? QuickEditLocale.PutLast : LocaleText.Empty);
        LocaleTextRegistry.Bind(cover.Off.GetComponent<RoundedButton>()!.Tip, QuickEditLocale.TakeOff(part.Name.Resolve()));
        ListingStyle.SetActive(cover.Off, _picked == null && _hand == null);
    }

    private float LayLanding(float top)
    {
        if (_landing == null)
            return top;
        float height = _hand?.Height ?? LandingHeight;
        SettingsUI.SetOffsets(SettingsUI.Rect(_landing), new float2(PadSide, -(top + height)), new float2(-PadSide, -top));
        return top + height + PartGap;
    }

    private float LayEditing(float top)
    {
        if (_foot == null)
            return top;
        ListingStyle.SetActive(_landing!, Editing && _hand != null);
        ListingStyle.SetActive(_foot, Editing);
        if (!Editing)
            return top;
        bool buttons = _shown.Count < First.Length || _kept != null;
        float height = buttons ? 60f : 20f;
        top += _shown.Count > 0 ? 12f : 0f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_foot), new float2(PadSide, -(top + height)), new float2(-PadSide, -top));
        return top + height;
    }

    // every card has its own DrawBatchRoot, all of them shift by the same amount so the
    // order between them stays - xlinka
    private static void Raise(Part part, int by)
    {
        foreach (var layer in part.Slot.GetComponentsInChildren<DrawBatchRoot>())
            layer.OverlayLevel += by;
    }

    private float DownPage(in UIInteractionContext context)
        => SettingsUI.Rect(_content!).ArrangedRect.yMax - context.PointIn(_content).y;

    private void Lift(Part part, in UIInteractionContext context)
    {
        if (_hand != null || !Editing)
            return;
        _picked = null;
        _hand = part;
        _grip = DownPage(context) - part.At;
        _over = _shown.IndexOf(part.Id);
        Raise(part, 3);
        PaintEditing();
        Lay(instant: false);
    }

    private void Carry(Part part, in UIInteractionContext context)
    {
        if (!ReferenceEquals(part, _hand))
            return;
        ScrollAlong(context);
        part.At = System.Math.Clamp(DownPage(context) - _grip, PadTop, MathF.Max(PadTop, _height - part.Height));
        Place(part);
        // two parts swap once the leading edge is past the middle of the neighbour
        _read.Clear();
        _read.AddRange(_shown);
        _read.Remove(part.Id);
        int over = _over;
        while (over < _read.Count && part.At + part.Height > Middle(_parts[_read[over]]))
            over++;
        if (over == _over)
        {
            while (over > 0 && part.At < Middle(_parts[_read[over - 1]]))
                over--;
        }
        if (over == _over)
            return;
        _over = over;
        Lay(instant: false);
    }

    private static float Middle(Part part) => part.Goal + part.Height * 0.5f;

    private void ScrollAlong(in UIInteractionContext context)
    {
        if (_scroll == null || _page == null || _scroll.ScrollRange.y <= 0f || World == null)
            return;
        var view = SettingsUI.Rect(_page).ArrangedRect;
        float way = context.LocalPoint.y > view.yMax - EdgeRoom ? -1f : context.LocalPoint.y < view.yMin + EdgeRoom ? 1f : 0f;
        if (way == 0f)
            return;
        float now = _scroll.AbsolutePosition.y;
        float next = System.Math.Clamp(now + way * EdgeSpeed * World.Time.WallDelta, 0f, _scroll.ScrollRange.y);
        if (next != now)
            _scroll.AbsolutePosition = new float2(0f, next);
    }

    private void Drop(Part part)
    {
        if (ReferenceEquals(part, _hand))
            LetGo();
    }

    private void LetGo()
    {
        if (_hand is not { } part)
            return;
        _hand = null;
        Raise(part, -3);
        int from = _shown.IndexOf(part.Id);
        int over = _over;
        _over = -1;
        if (over >= 0 && over != from)
            Send(part.Id, over);
        Changed();
    }

    // index doesnt count the part being moved. ids stored by another version keep the place they have in the list
    private void Send(string id, int index)
    {
        var others = new List<string>(_shown);
        others.Remove(id);
        string? before = index < others.Count ? others[index] : null;
        QuickLayout.ReadHome(_read, First);
        _read.Remove(id);
        int at = before == null ? -1 : _read.IndexOf(before);
        if (at < 0)
            _read.Add(id);
        else
            _read.Insert(at, id);
        QuickLayout.WriteHome(_read);
    }

    private void Pick(string? id)
    {
        _picked = id;
        PaintEditing();
    }

    private void Pressed(Part part)
    {
        if (!Editing)
            return;
        if (_picked == null || _picked == part.Id)
        {
            Pick(_picked == null ? part.Id : null);
            return;
        }
        string id = _picked;
        _picked = null;
        Send(id, _shown.IndexOf(part.Id));
        Changed();
    }

    private void TakeOff(Part part)
    {
        if (_hand != null)
            return;
        _picked = null;
        QuickLayout.ReadHome(_read, First);
        if (_read.Remove(part.Id))
            QuickLayout.WriteHome(_read);
        Changed();
    }

    private void PutBack(string id)
    {
        _picked = null;
        QuickLayout.ReadHome(_read, First);
        if (!_read.Contains(id))
            _read.Add(id);
        QuickLayout.WriteHome(_read);
        Changed();
    }
}
