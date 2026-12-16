// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickWorldPage
{
    private const float PadTop = 16f;
    private const float HeadHeight = 32f;
    private const float Side = 20f;
    private const float HeadGap = 12f;
    private const float ColumnGap = 14f;
    private const float LeftShare = 0.475f;
    private const float StackUnder = 600f;
    private const float Gap = 10f;
    private const float Foot = 16f;
    private const float LineHeight = 20f;
    private const float StatusHeight = 34f;
    private const float WordSide = 112f;
    private const float PinLeast = 180f;

    private float2 _laidFor;
    private bool _relay = true;
    private float _actionsHeight = BigAction.Height;

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        // a rect that was never laid out reports 100 by 100 for some reason, dont lay the page out with that - xlinka
        if (Built && RectTransform?.ArrangedRect is { width: > 101f } rect && (rect.width != _laidFor.x || rect.height != _laidFor.y))
            Lay(rect.width, rect.height);
    }

    private void Lay(float width, float height)
    {
        _laidFor = new float2(width, height);
        _relay = false;
        if (_entry == null || _pane == null)
            return;
        float room = width - Side * 2f;
        _head!.Layout(room);
        float tall = MathF.Max(60f, height - (PadTop + HeadHeight + HeadGap));
        float used = Rich ? LayRich(room, tall) : LayBody(room, tall);
        _pane.SetHeight(used, tall);
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private float LayBody(float width, float tall)
    {
        bool stacked = width < StackUnder;
        float left = stacked ? width : MathF.Round((width - ColumnGap) * LeftShare);
        float right = stacked ? width : width - ColumnGap - left;
        float x = stacked ? 0f : left + ColumnGap;

        // stacked the picture stops at 0.55 of the height so the button under it still fits
        float picture = MathF.Round(stacked ? MathF.Min(left * 9f / 16f, tall * 0.55f) : left * 9f / 16f);
        SettingsUI.Place(_art!, 0f, 0f, left, picture);
        float y = picture + 12f;
        if (stacked)
            y = Place(_go!.Slot, 0f, y, width, BigGoButton.Height);
        if (_by!.Content.Value.Length > 0)
        {
            SettingsUI.Place(_by.Slot, 2f, y, left - 2f, LineHeight);
            y += LineHeight + 4f;
        }
        if (_people!.Slot.ActiveSelf.Value)
        {
            SettingsUI.Place(_peopleGlyph!.Slot, 2f, y + 3f, 13f, 13f);
            SettingsUI.Place(_people.Slot, 21f, y, left - 21f, 19f);
            y += 19f + 5f;
        }
        if (_warnings!.Slot.ActiveSelf.Value)
        {
            SettingsUI.Place(_warnings.Slot, 2f, y, left - 2f, 18f);
            y += 18f + 5f;
        }
        y += 4f;
        float said = _description!.Content.Value.Length > 0 ? DescriptionHeight(left) : 0f;
        float words = stacked ? said : MathF.Max(said, tall - Foot - y);
        SettingsUI.Place(_description.Slot, 2f, y, left - 2f, MathF.Max(1f, words));
        float leftEnd = y + said;

        y = stacked ? leftEnd + Gap : 0f;
        if (!stacked)
            y = Place(_go!.Slot, x, y, right, BigGoButton.Height);
        if (_places!.ActiveSelf.Value)
            y = Place(_places, x, y, right, 10f + PlaceHead + PlacesShown * PlaceRow + 6f);
        if (_own!.ActiveSelf.Value)
            y = Place(_own, x, y, right, LayOwn(right));
        y = LayMore(x, y, right);
        if (_actions!.ActiveSelf.Value)
        {
            LayActions(right);
            y = Place(_actions, x, y, right, _actionsHeight);
        }
        if (_status!.Slot.ActiveSelf.Value)
            y = Place(_status.Slot, x + 2f, y, right - 2f, StatusHeight);
        return MathF.Max(leftEnd, y - Gap) + Foot;
    }

    private float LayOwn(float width)
    {
        bool own = _start!.Slot.ActiveSelf.Value;
        float inner = width - CardPad * 2f;
        float y = CardPad;
        if (own)
            y += 20f + 8f;
        SettingsUI.Place(_access!.Slot, CardPad, y, inner, QuickAccessPicker.Height);
        y += QuickAccessPicker.Height;
        if (own)
        {
            y += 8f;
            SettingsUI.Place(_start.Slot, CardPad, y, inner, BigAction.Height);
            y += BigAction.Height;
        }
        return y + (own ? CardPad : CardPad - 4f);
    }

    private void LayActions(float width)
    {
        bool save = _save!.Slot.ActiveSelf.Value;
        bool pin = _pin!.Slot.ActiveSelf.Value;
        bool more = _more!.Slot.ActiveSelf.Value;
        float middle = width - (save ? WordSide + 8f : 0f) - (more ? WordSide + 8f : 0f);
        if (!pin || middle >= PinLeast)
        {
            float x = 0f;
            void Put(Slot slot, bool shown, float wide)
            {
                if (!shown)
                    return;
                SettingsUI.Place(slot, x, 0f, wide, BigAction.Height);
                x += wide + 8f;
            }
            Put(_save.Slot, save, WordSide);
            Put(_pin.Slot, pin, middle);
            Put(_more.Slot, more, WordSide);
            _actionsHeight = BigAction.Height;
            return;
        }
        float under = BigAction.Height + 8f;
        float half = save && more ? (width - 8f) * 0.5f : width;
        SettingsUI.Place(_pin.Slot, 0f, 0f, width, BigAction.Height);
        SettingsUI.Place(_save.Slot, 0f, under, half, BigAction.Height);
        SettingsUI.Place(_more.Slot, save ? half + 8f : 0f, under, half, BigAction.Height);
        _actionsHeight = save || more ? under + BigAction.Height : BigAction.Height;
    }

    // an estimate, only used to place what comes after and to know when the page has to scroll
    private float DescriptionHeight(float width)
    {
        int lines = 0;
        foreach (var part in _description!.Content.Value.Split('\n'))
        {
            float long_ = 0f;
            foreach (char c in part)
                long_ += c >= 0x1100 ? 13.5f : 6.7f;
            lines += 1 + (int)(long_ / MathF.Max(60f, width));
        }
        return lines * 18f + 4f;
    }

    private static float Place(Slot slot, float x, float y, float width, float height)
    {
        SettingsUI.Place(slot, x, y, width, height);
        return y + height + Gap;
    }
}
