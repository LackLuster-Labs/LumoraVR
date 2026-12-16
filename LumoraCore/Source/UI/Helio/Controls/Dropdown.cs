// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Helio.UI;

// the pick sits in plain synced fields so graphs, drives and dynamic variables use it like any other field
// the open list is only on the machine that opened it, the pick is everyones - xlinka
[ComponentCategory("UI/Helio/Interaction")]
public sealed class Dropdown : PointerElement, ILocaleListener
{
    private const int TypedLength = 256;
    private const float DefaultWidth = 240f;
    private const float DefaultHeight = 40f;

    public readonly SyncFieldList<string> Options;
    // place in Options, -1 for none. with Multiple on it is the first tick
    public readonly Sync<int> Selected;
    // the pick in words. ticks read as "One, Three", typed words stand here with Selected at -1
    // writing the name of an option here picks it
    public readonly Sync<string> Value;
    public readonly Sync<bool> Multiple;
    // one per option, only read with Multiple on
    public readonly SyncFieldList<bool> Ticked;
    public readonly Sync<bool> Searchable;
    // words that are not on the list can be used as they are, not with Multiple
    public readonly Sync<bool> AllowTyped;
    // shown while nothing is picked, empty uses the built in words
    public readonly Sync<string> Placeholder;
    public readonly Sync<int> RowsShown;
    public readonly Sync<float> RowHeight;
    public readonly Sync<color> ListTint;
    public readonly Sync<color> TextTint;
    public readonly Sync<color> PickTint;

    // the text that shows the pick, each machine fills in its own
    public readonly FieldDrive<string> Label = new();

    // the row that was picked, -1 for typed words
    public readonly SyncDelegate<Action<Dropdown, int>> ChangeAction;

    // words in the open list, in canvas units. all the rest of the list grows and shrinks with them
    public readonly Sync<float> TextSize;
    // the pick is an index and not a name. swapping the options leaves Selected where it is, and something is always picked
    // unless there is a Placeholder
    public readonly Sync<bool> HoldsPlace;
    // one per option, null for an option without a picture
    public readonly SyncRefList<Sprite> Pictures;
    public readonly Sync<color> PictureTint;

    // an image that shows the pick's picture, and the switch that hides it for a pick with none. each machine fills in
    // its own
    public readonly DriveRef<Sprite> Picture = new();
    public readonly FieldDrive<bool> PictureShown = new();

    public event Action<Dropdown, int>? ValueChanged;

    private static Dropdown? _open;

    private readonly Action<IChangeable> _entryChanged;
    private DropdownList? _list;
    private bool _listening;
    private bool _settled;
    private int _seenSelected = -1;
    private string _seenValue = string.Empty;

    private static readonly LocaleText PickOne = "Dropdown.PickOne".AsLocale("Pick one");
    private static readonly LocaleText PickAny = "Dropdown.PickAny".AsLocale("Pick any");

    public Dropdown()
    {
        Options = new SyncFieldList<string>(this);
        Selected = new Sync<int>(this, -1);
        Value = new Sync<string>(this, string.Empty);
        Multiple = new Sync<bool>(this, false);
        Ticked = new SyncFieldList<bool>(this);
        Searchable = new Sync<bool>(this, false);
        AllowTyped = new Sync<bool>(this, false);
        Placeholder = new Sync<string>(this, string.Empty);
        RowsShown = new Sync<int>(this, 8);
        RowHeight = new Sync<float>(this, 36f);
        ListTint = new Sync<color>(this, DashTheme.Surface);
        TextTint = new Sync<color>(this, DashTheme.Text);
        PickTint = new Sync<color>(this, DashTheme.Accent);
        ChangeAction = new SyncDelegate<Action<Dropdown, int>>(this);
        TextSize = new Sync<float>(this, DashTheme.FontBody);
        HoldsPlace = new Sync<bool>(this, false);
        Pictures = new SyncRefList<Sprite>(this);
        PictureTint = new Sync<color>(this, color.White);
        _entryChanged = _ => MarkChangeDirty();
        HookList(Options);
        HookList(Ticked);
        Pictures.OnChanged += _ => MarkChangeDirty();
    }

    // a list raises nothing on its owner when one entry is rewritten
    private void HookList<T>(SyncFieldList<T> list)
    {
        list.ElementsAdded += (l, index, count) =>
        {
            for (int i = index; i < index + count && i < l.Count; i++)
                l.GetElement(i).Changed += _entryChanged;
            MarkChangeDirty();
        };
        list.ElementsRemoving += (l, index, count) =>
        {
            for (int i = index; i < index + count && i < l.Count; i++)
                l.GetElement(i).Changed -= _entryChanged;
        };
        list.ElementsRemoved += (_, _, _) => MarkChangeDirty();
    }

    protected override bool ActsOnPress => !InReleaseList();
    protected override bool IsClickControl => true;

    public override bool PassDragToParent(in float2 dragDelta)
        => MathF.Abs(dragDelta.x) > DragPassThreshold || MathF.Abs(dragDelta.y) > DragPassThreshold;

    public bool IsOpen => _list != null;

    internal bool Types => Searchable.Value || AllowTyped.Value && !Multiple.Value;

    internal int MaxTyped => TypedLength;

    internal float ListScale => TextSize.Value is var size && float.IsFinite(size) && size > 0f
        ? System.Math.Clamp(size / DashTheme.FontBody, 0.001f, 100f) : 1f;

    internal Text? ShownIn => (Label.Target as Lumora.Core.Networking.Sync.SyncElement)?.Parent as Text;

    public bool IsPicked(int index)
        => index >= 0 && index < Options.Count
           && (Multiple.Value ? index < Ticked.Count && Ticked[index] : Selected.Value == index);

    public void SetAction(Action<Dropdown, int>? action)
    {
        if (action == null)
            return;
        if (action.Target is IWorldElement)
            ChangeAction.Target = action;
        else
            ValueChanged += action;
    }

    // attached to an empty slot it brings a plate, its words and an arrow. a slot that has any of its own is left alone,
    // point Label at the text to fill
    public override void OnAttach()
    {
        base.OnAttach();
        if (Slot.Children.Count > 0 || Slot.GetComponent<Graphic>() != null)
            return;
        bool sized = Slot.GetComponent<LayoutElement>() != null;
        var rect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        if (!sized && Slot.Parent?.GetComponent<LayoutController>() != null)
        {
            var element = Slot.AttachComponent<LayoutElement>();
            element.MinWidth.Value = DefaultWidth * 0.5f;
            element.PreferredWidth.Value = DefaultWidth;
            element.FlexibleWidth.Value = 1f;
            element.MinHeight.Value = DefaultHeight;
            element.PreferredHeight.Value = DefaultHeight;
            element.FlexibleHeight.Value = 0f;
        }
        else if (!sized && BuilderDefaults.IsStockBox(rect))
        {
            rect.OffsetMin.Value = new float2(-DefaultWidth * 0.5f, -DefaultHeight * 0.5f);
            rect.OffsetMax.Value = new float2(DefaultWidth * 0.5f, DefaultHeight * 0.5f);
        }

        var plate = SettingsUI.Panel(Slot, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        var tint = AddStateTint(plate.Color, DashTheme.Field, TintBlend.Replace);
        tint.HoverColor.Value = DashTheme.SurfaceHover;
        tint.PushedColor.Value = DashTheme.SurfacePressed;
        tint.DisabledColor.Value = DashTheme.Field;

        var font = Slot.AttachComponent<FontProvider>();
        font.URL.Value = DashTheme.FontRegular;
        var words = SettingsUI.Label(Slot, "Label", font, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(14f, 0f), new float2(-38f, 0f));
        words.HitTarget.Value = false;
        Label.DriveTarget(words.Content);

        var arrow = SettingsUI.Child(Slot, "Arrow", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-28f, -7f), new float2(-14f, 7f));
        Icon(arrow, "chevron-down", DashTheme.TextDim);
        ShowLabel();
    }

    internal static Image Icon(Slot slot, string name, in color tint)
    {
        var picture = slot.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + name + ".svg");
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = tint;
        return image;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (!_listening)
        {
            _listening = true;
            LocaleWatch.Add(World, this);
        }
        ShowLabel();
    }

    public override void OnDestroy()
    {
        Close();
        if (_listening)
        {
            _listening = false;
            LocaleWatch.Remove(World, this);
        }
        base.OnDestroy();
    }

    public override void OnDisabled()
    {
        Close();
        base.OnDisabled();
    }

    public void LocaleChanged() => ShowLabel();

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority == true || IsLocalElement)
            Settle();
        ShowLabel();
        _list?.MarkStale();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _list?.Follow();
    }

    // whichever of Selected, Value and Ticked got written the other two follow, and only one machine does it
    private void Settle()
    {
        int count = Options.Count;
        int selected = Selected.Value;
        string value = Value.Value ?? string.Empty;
        bool named = selected >= 0 && selected < count;
        if (Multiple.Value)
        {
            while (Ticked.Count < count)
                Ticked.Add(false);
            while (Ticked.Count > count)
                Ticked.RemoveAt(Ticked.Count - 1);
            Put(Selected, FirstTick());
            Put(Value, TickedWords());
        }
        else if (HoldsPlace.Value && !(AllowTyped.Value && selected < 0 && value.Length > 0))
        {
            if (_settled && selected == _seenSelected && value != _seenValue && OptionNamed(value) is >= 0 and var written)
                selected = written;
            selected = System.Math.Max(selected, string.IsNullOrEmpty(Placeholder.Value) ? 0 : -1);
            // no options yet doesnt mean Selected is off the end, they can still be on the way
            if (count > 0)
                selected = System.Math.Min(selected, count - 1);
            Put(Selected, selected);
            Put(Value, selected >= 0 && selected < count ? Options[selected] ?? string.Empty : string.Empty);
        }
        else if (!_settled)
        {
            // a load keeps typed words, a name thats in the options gets picked
            if (named)
                Put(Value, Options[selected] ?? string.Empty);
            else if (value.Length > 0)
                Put(Selected, OptionNamed(value));
        }
        else if (selected != _seenSelected)
        {
            if (named)
                Put(Value, Options[selected] ?? string.Empty);
            else if (value == _seenValue)
                Put(Value, string.Empty);
        }
        else if (value != _seenValue)
        {
            Put(Selected, OptionNamed(value));
        }
        else if (selected >= 0 && !(named && Options[selected] == value))
        {
            // the options changed under the pick. Selected follows its name, a name thats gone was rewritten in place or removed
            int moved = OptionNamed(value);
            if (moved >= 0)
                Put(Selected, moved);
            else if (named)
                Put(Value, Options[selected] ?? string.Empty);
            else
            {
                Put(Selected, -1);
                Put(Value, string.Empty);
            }
        }
        _settled = true;
        _seenSelected = Selected.Value;
        _seenValue = Value.Value ?? string.Empty;
    }

    private static void Put<T>(Sync<T> field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field.Value, value) && field.IsWriteAllowedQuietly())
            field.Value = value;
    }

    internal int OptionNamed(string? words)
    {
        words = words?.Trim();
        if (string.IsNullOrEmpty(words))
            return -1;
        for (int i = 0; i < Options.Count; i++)
        {
            if (string.Equals(Options[i], words, StringComparison.Ordinal))
                return i;
        }
        for (int i = 0; i < Options.Count; i++)
        {
            if (string.Equals(Options[i], words, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private int FirstTick()
    {
        for (int i = 0; i < Options.Count && i < Ticked.Count; i++)
        {
            if (Ticked[i])
                return i;
        }
        return -1;
    }

    private string TickedWords()
    {
        var words = new StringBuilder();
        for (int i = 0; i < Options.Count && i < Ticked.Count; i++)
        {
            if (!Ticked[i])
                continue;
            if (words.Length > 0)
                words.Append(", ");
            words.Append(Options[i]);
        }
        return words.ToString();
    }

    public void Pick(int index)
    {
        if (index < 0 || index >= Options.Count)
            return;
        using var use = new LocalUse(this);
        if (Multiple.Value)
        {
            while (Ticked.Count < Options.Count)
                Ticked.Add(false);
            Ticked[index] = !Ticked[index];
            Selected.Value = FirstTick();
            Value.Value = TickedWords();
        }
        else
        {
            Selected.Value = index;
            Value.Value = Options[index] ?? string.Empty;
        }
        Tell(index);
    }

    public void UseTyped(string typed)
    {
        typed = typed.Trim();
        if (OptionNamed(typed) is >= 0 and var known)
        {
            Pick(known);
            return;
        }
        if (typed.Length == 0 || Multiple.Value || !AllowTyped.Value)
            return;
        using var use = new LocalUse(this);
        Selected.Value = -1;
        Value.Value = typed.Length > TypedLength ? typed[..TypedLength] : typed;
        Tell(-1);
    }

    private void Tell(int index)
    {
        ShowLabel();
        ValueChanged?.Invoke(this, index);
        if (ChangeAction.Target is { } action)
        {
            using (ForeignActionScope(this, action.Target))
                action.Invoke(this, index);
        }
    }

    internal Sprite? PictureOf(int index)
        => index >= 0 && index < Pictures.Count && Pictures[index] is { IsDestroyed: false } picture ? picture : null;

    private void ShowPicture()
    {
        var picture = PictureOf(Selected.Value);
        if (Picture.IsLinkValid && Picture.Target is { } shown && !ReferenceEquals(shown.Target, picture))
            Picture.SetValue(picture);
        if (PictureShown.IsLinkValid && PictureShown.Target is { } shows && shows.Value != (picture != null))
            PictureShown.SetValue(picture != null);
    }

    private void ShowLabel()
    {
        ShowPicture();
        if (!Label.IsLinkValid)
            return;
        int selected = Selected.Value;
        string words = Multiple.Value ? TickedWords()
            : selected >= 0 && selected < Options.Count ? Options[selected] ?? string.Empty : Value.Value ?? string.Empty;
        // an option with no text is still a pick, and an index waiting for its options shouldnt show the pick one prompt
        bool blank = HoldsPlace.Value && selected >= 0 && (selected < Options.Count || string.IsNullOrEmpty(Placeholder.Value));
        if (words.Length == 0 && !blank)
            words = !string.IsNullOrEmpty(Placeholder.Value) ? Placeholder.Value : (Multiple.Value ? PickAny : PickOne).Resolve();
        if (Label.Target is { } shown && shown.Value != words)
            Label.SetValue(words);
    }

    protected override void OnSubmit(in UIInteractionContext context)
    {
        if (context.Actor is { IsLocal: false })
            return;
        if (_list != null)
            Close();
        else
            Open();
    }

    public void Open()
    {
        if (_list != null || !CanInteract)
            return;
        _open?.Close();
        _list = DropdownList.Build(this);
        if (_list != null)
            _open = this;
    }

    public void Close()
    {
        if (ReferenceEquals(_open, this))
            _open = null;
        var list = _list;
        _list = null;
        list?.Destroy();
    }

    // a press anywhere but this control, its list or the on-screen keyboard closes the list
    // called from the same places as TextInput.PressedAt
    internal static void PressedAt(Slot? at, User? by)
    {
        if (_open is not { } open || by is { IsLocal: false })
            return;
        for (var slot = at; slot != null; slot = slot.Parent)
        {
            if (ReferenceEquals(slot, open.Slot) || open._list?.Holds(slot) == true || TextInput.KeepsFocus(slot))
                return;
        }
        open.Close();
    }
}
