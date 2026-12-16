// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

// the drawer under a cards dots. every page lays out top down and returns its height, the card grows to it - xlinka
internal sealed class ScriptCardDrawer
{
    private const float Row = ScriptEditorStyle.RowHeight;
    private const float Gap = 6f;
    private const float Small = ScriptEditorStyle.FontSize - 4f;
    private const float CaptionHeight = 36f;
    private const float LineHeight = 32f;
    private const float PressSize = 42f;
    private const float PagerWidth = 150f;
    private const float TypeWidth = 130f;
    private const int TypeRows = 6;
    private const int TypeColumns = 2;
    private const float TypeRow = 46f;
    private const int FunctionRows = 5;
    private const float FunctionRow = 62f;
    private const double ListSeconds = 0.5;

    private static readonly LocaleText Inputs = LocaleText.Keyed("Loom.Card.Inputs", "Inputs");
    private static readonly LocaleText Outputs = LocaleText.Keyed("Loom.Card.Outputs", "Outputs");
    private static readonly LocaleText None = LocaleText.Keyed("Loom.Card.None", "none");
    private static readonly LocaleText AsText = LocaleText.Keyed("Loom.Ports.AsText", "As text");
    internal static readonly LocaleText NameHint = LocaleText.Keyed("Loom.Ports.Name", "name");
    private static readonly LocaleText TypeOf = LocaleText.Keyed("Loom.Types.Of", "Type of {0}");
    private static readonly LocaleText OneType = LocaleText.Keyed("Loom.Types.One", "Pick a type");
    private static readonly LocaleText Holds = LocaleText.Keyed("Loom.Types.Holds", "{0}: what it holds");
    private static readonly LocaleText KeyOf = LocaleText.Keyed("Loom.Types.Key", "{0}: what it is looked up by");
    private static readonly LocaleText Search = LocaleText.Keyed("Loom.Types.Search", "Search types...");
    private static readonly LocaleText NoType = LocaleText.Keyed("Loom.Types.NoMatch", "no type by that name");
    private static readonly LocaleText FunctionsHere = LocaleText.Keyed("Loom.Function.Here", "Functions here");
    private static readonly LocaleText HandOver = LocaleText.Keyed("Loom.Function.HandOver", "Function for {0}");
    private static readonly LocaleText PickOne = LocaleText.Keyed("Loom.Function.PickOne", "Pick a function");
    private static readonly LocaleText SameAs = LocaleText.Keyed("Loom.Function.SameAs", "Same inputs and outputs as...");
    private static readonly LocaleText NoFunctions = LocaleText.Keyed("Loom.Function.NoneHere", "no Function is out here yet, place one first");
    private static readonly LocaleText Unnamed = LocaleText.Keyed("Loom.Function.Unnamed", "(no name)");
    private static readonly LocaleText NoShape = LocaleText.Keyed("Loom.Function.NoPorts", "takes and gives nothing");

    private readonly ScriptNodeCard _card;
    private readonly ScriptGraphNode _node;
    private readonly FontProvider _font;
    private Slot _slot = null!;
    private Slot? _grid;
    private readonly List<Button> _shelves = new();
    private Text? _pageText;
    private Slot? _pager;
    private float _width;
    private bool _stale;
    private double _listedAt = double.NegativeInfinity;
    private int _listed;

    public ScriptDrawerState State { get; }

    public ScriptCardDrawer(ScriptNodeCard card, ScriptGraphNode node, FontProvider font, ScriptDrawerState state)
    {
        _card = card;
        _node = node;
        _font = font;
        State = state;
    }

    // opens by itself for a call that points at nothing or a Function Value with no name, until its shut by hand
    public static bool Asks(ScriptGraphNode node)
    {
        if (node.Overload?.Definition is not { } definition || node.ShaderSpace != null)
            return false;
        if (FunctionSignature.FollowsFunction(definition.Kind))
            return ScriptGraphEditing.FunctionOf(node) == null;
        return definition.ClrType == typeof(FunctionValue) && node.FindInput("name")?.Node.Target == null
            && string.IsNullOrEmpty(ScriptGraphEditing.FunctionName(node));
    }

    private static bool ListsFunctions(ScriptGraphNode node)
        => ScriptGraphEditing.PortOwner(node) == null && node.Overload?.Definition is { IsGeneric: false } && ScriptGraphEditing.PicksFunction(node);

    public static bool HasPage(ScriptGraphNode node) => ScriptGraphEditing.PortOwner(node) != null || ListsFunctions(node);

    public void OpenTypes(int argument)
    {
        State.GoHome();
        State.Page = ScriptDrawerPage.Types;
        State.Argument = argument;
        _stale = true;
    }

    public void OpenFunctions(string port)
    {
        State.GoHome();
        State.Page = ScriptDrawerPage.Functions;
        State.Use = ScriptFunctionUse.Port;
        State.Port = port;
        _stale = true;
    }

    // polled every frame. a changed page gets rebuilt here and never inside the press that changed it, the press would
    // be pulling the buttons out from under itself - xlinka
    public bool TakeStale(double now)
    {
        if (!_stale && Listing && now - _listedAt >= ListSeconds)
        {
            _listedAt = now;
            _stale = Stamp(ScriptGraphEditing.FunctionsFor(_node)) != _listed;
        }
        bool stale = _stale;
        _stale = false;
        return stale;
    }

    private bool Listing => State.Page == ScriptDrawerPage.Functions || (State.Page == ScriptDrawerPage.Home && ListsFunctions(_node));

    public float Build(Slot slot, float width, Func<Slot, float> settings)
    {
        _slot = slot;
        _width = width;
        _grid = null;
        _pager = null;
        _pageText = null;
        return State.Page switch
        {
            ScriptDrawerPage.Types => BuildTypes(),
            ScriptDrawerPage.Functions => BuildFunctions(),
            _ when ScriptGraphEditing.PortOwner(_node) is { } owner => BuildPorts(owner),
            _ when ListsFunctions(_node) => BuildFunctions(),
            _ => settings(slot),
        };
    }

    private float BuildPorts(ScriptGraphNode owner)
    {
        float y = 0f;
        bool own = ReferenceEquals(owner, _node);
        if (own)
            y = BuildSide(owner, false, y);
        y = BuildSide(owner, true, y);
        if (!own)
            return y;
        var definition = _node.Overload!.Definition;
        if (definition.IsValueCall || definition.IsScriptRun || definition.IsScriptCall)
        {
            var same = Press(_slot, (definition.IsValueCall ? SameAs : PickOne).Resolve(), 0f, y + Gap * 0.5f, _width, Row - Gap, DashTheme.Field, () =>
            {
                State.GoHome();
                State.Page = ScriptDrawerPage.Functions;
                State.Use = definition.IsValueCall ? ScriptFunctionUse.Shape : ScriptFunctionUse.Card;
                _stale = true;
            });
            same.Slot.Name.Value = "Same as";
            y += Row;
        }
        // ports as one line of text, also the way to copy a whole set over to another node
        ScriptNodeCard.Label(_slot, _font, AsText.Resolve(), 2f, y, 92f, Row, DashTheme.TextMuted, size: Small);
        _card.PortsAsText(_slot, _font, 98f, y, _width - 98f);
        return y + Row;
    }

    private float BuildSide(ScriptGraphNode owner, bool gives, float y)
    {
        var ports = ScriptGraphEditing.PortsOf(owner, gives)!;
        ScriptNodeCard.Label(_slot, _font, (gives ? Outputs : Inputs).Resolve(), 2f, y, _width * 0.6f, CaptionHeight, DashTheme.TextDim, size: Small);
        // method calls get no add buttons on the card face so they go here
        bool adds = _node.Overload!.Definition.IsMethodCall;
        if (adds)
        {
            var add = Press(_slot, "+", _width - PressSize, y + 1f, PressSize, CaptionHeight - 4f, DashTheme.Field, () =>
            {
                _card.AddPort(_node, gives);
                _stale = true;
            });
            add.Slot.Name.Value = gives ? "Add output" : "Add input";
        }
        if (ports.Count == 0)
            ScriptNodeCard.Label(_slot, _font, None.Resolve(), _width * 0.6f, y, _width * 0.4f - 4f - (adds ? PressSize + Gap : 0f), CaptionHeight,
                DashTheme.TextMuted, TextHorizontalAlignment.Right, Small);
        y += CaptionHeight;
        for (int i = 0; i < ports.Count; i++)
        {
            BuildRow(owner, ports, gives, i, y);
            y += Row;
            if (State.RefusedRow != i || State.RefusedGives != gives || State.Refusal.Length == 0)
                continue;
            Say(State.Refusal, 4f, y - 2f, _width - 8f);
            y += LineHeight;
        }
        return y;
    }

    // by index and not by name, pressing a button next to a name field makes the field lose focus and rename the port
    // before the bloody button even acts - xlinka
    private void BuildRow(ScriptGraphNode owner, PortList ports, bool gives, int index, float y)
    {
        var port = ports[index];
        float top = y + Gap * 0.5f;
        float height = Row - Gap;
        float right = _width - PressSize * 3f - Gap * 2f;
        float typeLeft = right - Gap - TypeWidth;

        var name = ScriptNodeCard.Builder(_slot, _font).TextInput(port.Name, NameHint.Resolve(), null, false, DashTheme.Field);
        name.Slot.Name.Value = (gives ? "Output name " : "Input name ") + index;
        ScriptNodeCard.Place(name.Slot, 0f, top, typeLeft - Gap, height);
        ScriptNodeCard.ClipField(name);
        name.MaxLength.Value = NodePort.MaxNameLength;
        name.EditingStarted += _ => _card.BeginEdit();
        name.FocusLost += (_, text) =>
        {
            _card.EndEdit();
            if (text != port.Name)
                Change(gives, index, (out string? error) => ScriptGraphEditing.RenamePort(owner, gives, index, text, out error));
        };

        var type = TypeButton(_slot, port.Type.Name, port.Type, typeLeft, top, TypeWidth, height, () =>
        {
            State.GoHome();
            State.Page = ScriptDrawerPage.Types;
            State.Gives = gives;
            State.Index = index;
            _stale = true;
        });
        type.Slot.Name.Value = (gives ? "Output type " : "Input type ") + index;

        string side = gives ? "Output " : "Input ";
        if (index > 0)
            Press(_slot, "↑", right, top, PressSize, height, DashTheme.Field,
                () => Change(gives, index, (out string? error) => ScriptGraphEditing.MovePort(owner, gives, index, -1, out error)))
                .Slot.Name.Value = side + "up " + index;
        if (index < ports.Count - 1)
            Press(_slot, "↓", right + PressSize + Gap, top, PressSize, height, DashTheme.Field,
                () => Change(gives, index, (out string? error) => ScriptGraphEditing.MovePort(owner, gives, index, 1, out error)))
                .Slot.Name.Value = side + "down " + index;
        var away = Press(_slot, "×", right + (PressSize + Gap) * 2f, top, PressSize, height, DashTheme.Field,
            () => Change(gives, index, (out string? error) => ScriptGraphEditing.RemovePort(owner, gives, index, out error)), DashTheme.Negative);
        away.Slot.Name.Value = side + "away " + index;
    }

    private delegate bool Edit(out string? error);

    private void Change(bool gives, int index, Edit edit)
    {
        State.ClearRefusal();
        if (!Try(edit, out string? error))
        {
            State.Refusal = error ?? ScriptNodeCard.MayNotChange;
            State.RefusedGives = gives;
            State.RefusedRow = index;
        }
        _stale = true;
    }

    private static bool Try(Edit edit, out string? error)
    {
        try
        {
            return edit(out error);
        }
        catch (UnauthorizedAccessException)
        {
            error = ScriptNodeCard.MayNotChange;
            return false;
        }
    }

    private float BuildTypes()
    {
        float y = Head(TypesTitle(), () =>
        {
            if (State.Families.Count > 0)
            {
                State.Families.RemoveAt(State.Families.Count - 1);
                State.At = 0;
                State.ClearRefusal();
            }
            else
                State.GoHome();
        });

        var search = ScriptNodeCard.Builder(_slot, _font).TextInput(State.Query, Search.Resolve(), null, false, DashTheme.Field);
        search.Slot.Name.Value = "Search types";
        ScriptNodeCard.Place(search.Slot, 0f, y + Gap * 0.5f, _width, Row - Gap);
        ScriptNodeCard.ClipField(search);
        search.EditingStarted += _ => _card.BeginEdit();
        search.EditingChanged += (_, text) =>
        {
            State.Query = text ?? string.Empty;
            State.At = 0;
            FillTypes();
        };
        search.FocusLost += (_, _) => _card.EndEdit();
        y += Row;

        _shelves.Clear();
        const int across = 3;
        float tab = (_width - Gap * (across - 1)) / across;
        for (int i = 0; i < ScriptTypeShelves.Names.Length; i++)
        {
            int shelf = i;
            bool lit = State.Shelf == i && State.Query.Length == 0;
            var button = Press(_slot, ScriptTypeShelves.Names[i].Resolve(), i % across * (tab + Gap), y + i / across * (40f + Gap), tab, 40f,
                lit ? DashTheme.Accent : DashTheme.Surface, () =>
                {
                    State.Shelf = shelf;
                    State.Query = string.Empty;
                    State.At = 0;
                    _stale = true;
                }, size: Small);
            button.Slot.Name.Value = "Shelf " + i;
            _shelves.Add(button);
        }
        y += (ScriptTypeShelves.Names.Length + across - 1) / across * (40f + Gap) + Gap;

        _grid = _slot.AddSlot("Types");
        ScriptNodeCard.Place(_grid, 0f, y, _width, TypeRows * TypeRow);
        Pager(FillTypes);
        FillTypes();
        return y + TypeRows * TypeRow;
    }

    private string TypesTitle()
    {
        if (State.Families.Count > 0)
        {
            var open = State.Families[^1];
            return (ScriptTypes.FamilyArity(open.Name) > 1 && open.Picked.Count == 0 ? KeyOf : Holds).WithArgs(open.Name).Resolve();
        }
        if (State.Argument >= 0)
        {
            return _node.Overload is { Definition.GenericArity: > 1 } overload
                && NodeOverloadInference.PortOfArgument(overload, State.Argument) is { } port ? TypeOf.WithArgs(port).Resolve() : OneType.Resolve();
        }
        var ports = ScriptGraphEditing.PortsOf(ScriptGraphEditing.PortOwner(_node), State.Gives);
        return TypeOf.WithArgs(ports != null && State.Index < ports.Count ? ports[State.Index].Name : "?").Resolve();
    }

    private void FillTypes()
    {
        if (_grid is not { IsDestroyed: false } grid)
            return;
        grid.DestroyChildren();
        bool searching = State.Query.Trim().Length > 0;
        for (int i = 0; i < _shelves.Count; i++)
        {
            foreach (var tint in _shelves[i].StateTints)
                tint.SetColors(i == State.Shelf && !searching ? DashTheme.Accent : DashTheme.Surface);
        }
        var names = searching ? ScriptTypeShelves.Find(State.Query) : ScriptTypeShelves.On(State.Shelf);
        const int most = TypeRows * TypeColumns;
        ShowPage(names.Count, most);
        if (names.Count == 0)
            ScriptNodeCard.Label(grid, _font, NoType.Resolve(), 4f, 0f, _width - 8f, TypeRow, DashTheme.TextMuted);
        float wide = (_width - Gap * (TypeColumns - 1)) / TypeColumns;
        for (int i = 0; i < most && State.At * most + i < names.Count; i++)
        {
            string name = names[State.At * most + i];
            bool family = ScriptTypeShelves.IsFamily(name);
            ScriptType? type = !family && ScriptTypes.TryGet(name, out var plain) ? plain : null;
            TypeButton(grid, family ? name + "..." : name, type, i % TypeColumns * (wide + Gap), i / TypeColumns * TypeRow, wide, TypeRow - Gap,
                () => PickType(name, family), ScriptTypeShelves.Words(name), family);
        }
    }

    // a family like list or dict stays open until all its inner types are picked, then the finished name counts as one pick
    // for the family around it
    private void PickType(string name, bool family)
    {
        State.ClearRefusal();
        State.At = 0;
        State.Query = string.Empty;
        _stale = true;
        if (family)
        {
            State.Families.Add(new ScriptDrawerState.Family(name, new List<string>()));
            State.Shelf = 0;
            return;
        }
        while (State.Families.Count > 0)
        {
            var open = State.Families[^1];
            open.Picked.Add(name);
            if (open.Picked.Count < ScriptTypes.FamilyArity(open.Name))
                return;
            State.Families.RemoveAt(State.Families.Count - 1);
            string whole = open.Name + "<" + string.Join(",", open.Picked) + ">";
            if (!ScriptTypes.TryGet(whole, out _))
            {
                State.Refusal = ScriptNodeCard.DoesNotFit;
                return;
            }
            name = whole;
        }
        if (State.Argument >= 0)
        {
            PickArgument(name);
            return;
        }
        var owner = ScriptGraphEditing.PortOwner(_node);
        bool gives = State.Gives;
        int index = State.Index;
        State.GoHome();
        if (owner != null)
            Change(gives, index, (out string? error) => ScriptGraphEditing.SetPortType(owner, gives, index, name, out error));
    }

    private void PickArgument(string name)
    {
        if (_node.Overload is not { } overload)
            return;
        var types = new string[overload.TypeArguments.Count];
        for (int i = 0; i < types.Length; i++)
            types[i] = i == State.Argument ? name : overload.TypeArguments[i].Name;
        int next = State.Argument + 1;
        if (!Try((out string? error) => ScriptGraphEditing.TrySetSignature(_node, string.Join(",", types), out error), out string? refused))
        {
            State.Refusal = refused ?? ScriptNodeCard.DoesNotFit;
            return;
        }
        State.GoHome();
        if (next >= types.Length)
            return;
        State.Page = ScriptDrawerPage.Types;
        State.Argument = next;
    }

    private float BuildFunctions()
    {
        bool home = State.Page == ScriptDrawerPage.Home;
        string title = State.Use switch
        {
            ScriptFunctionUse.Port when State.Port == ScriptGraphEditing.FunctionPort => PickOne.Resolve(),
            ScriptFunctionUse.Port => HandOver.WithArgs(State.Port).Resolve(),
            ScriptFunctionUse.Shape => SameAs.Resolve(),
            _ => FunctionsHere.Resolve(),
        };
        float y = Head(title, home ? null : State.GoHome);
        var choices = ScriptGraphEditing.FunctionsFor(_node);
        _listed = Stamp(choices);
        _listedAt = _node.World?.Time.TotalTime ?? 0.0;
        if (choices.Count == 0)
        {
            var none = ScriptNodeCard.Label(_slot, _font, NoFunctions.Resolve(), 4f, y, _width - 8f, Row, DashTheme.TextMuted, size: Small);
            none.AutoSizeFloor.Value = 14f;
            return y + Row;
        }
        int pages = (choices.Count + FunctionRows - 1) / FunctionRows;
        State.At = System.Math.Clamp(State.At, 0, pages - 1);
        var current = ScriptGraphEditing.FunctionOf(_node) ?? ScriptGraphEditing.KnownFunction(_node);
        for (int i = State.At * FunctionRows; i < choices.Count && i < (State.At + 1) * FunctionRows; i++)
        {
            var choice = choices[i];
            bool lit = home && ReferenceEquals(choice.Node, current);
            var button = Press(_slot, string.Empty, 0f, y, _width, FunctionRow - Gap, lit ? DashTheme.SurfacePressed : DashTheme.Field, () => Pick(choice.Node));
            button.Slot.Name.Value = "Function " + (i - State.At * FunctionRows);
            var name = ScriptNodeCard.Label(button.Slot, _font, choice.Name.Length > 0 ? choice.Name : Unnamed.Resolve(), 14f, 4f, _width - 28f, 28f, DashTheme.Text);
            var shape = ScriptNodeCard.Label(button.Slot, _font, choice.Shape is { Length: > 0 } ports ? ports : NoShape.Resolve(), 14f, 30f,
                _width - 28f, 22f, DashTheme.TextDim, size: Small - 2f);
            shape.AutoSizeFloor.Value = 13f;
            shape.Ellipsis.Value = true;
            name.HitTarget.Value = false;
            shape.HitTarget.Value = false;
            y += FunctionRow;
        }
        Pager(() => _stale = true);
        ShowPage(choices.Count, FunctionRows);
        return y;
    }

    private void Pick(ScriptGraphNode function)
    {
        State.ClearRefusal();
        _stale = true;
        string port = State.Use == ScriptFunctionUse.Port ? State.Port : string.Empty;
        bool shape = State.Use == ScriptFunctionUse.Shape;
        if (!Try((out string? error) => shape ? ScriptGraphEditing.TakeShape(_node, function, out error)
            : ScriptGraphEditing.UseFunction(_node, function, port, out error), out string? refused))
        {
            State.Refusal = refused ?? ScriptNodeCard.MayNotChange;
            return;
        }
        bool shut = State.ForOnePick;
        State.GoHome();
        if (shut)
            _card.SetOptionsOpen(false);
    }

    private static int Stamp(List<ScriptFunctionChoice> choices)
    {
        var hash = new HashCode();
        foreach (var choice in choices)
        {
            hash.Add(choice.Node.ReferenceID);
            hash.Add(choice.Name);
            hash.Add(choice.Ports.Canonical);
        }
        return hash.ToHashCode();
    }

    private float Head(string title, Action? back)
    {
        float left = 2f;
        if (back != null)
        {
            var button = Press(_slot, "‹", 0f, Gap * 0.5f, PressSize, Row - Gap, DashTheme.Field, () =>
            {
                back();
                _stale = true;
            });
            button.Slot.Name.Value = "Back";
            left = PressSize + Gap + 4f;
        }
        ScriptNodeCard.Label(_slot, _font, title, left, 0f, _width - left - PagerWidth - Gap, Row, back != null ? DashTheme.Text : DashTheme.TextDim,
            size: back != null ? ScriptEditorStyle.FontSize : Small);
        if (State.Refusal.Length == 0 || State.RefusedRow >= 0)
            return Row;
        Say(State.Refusal, 4f, Row - 2f, _width - 8f);
        return Row + LineHeight;
    }

    private void Say(string words, float x, float y, float width)
    {
        var line = ScriptNodeCard.Label(_slot, _font, words, x, y, width, LineHeight, ScriptEditorStyle.Problem, size: Small);
        line.Slot.Name.Value = "Refusal";
        line.AutoSizeFloor.Value = 13f;
        line.HitTarget.Value = false;
    }

    private void Pager(Action turned)
    {
        const float middle = PagerWidth - PressSize * 2f;
        _pager = _slot.AddSlot("Pages");
        ScriptNodeCard.Place(_pager, _width - PagerWidth, 0f, PagerWidth, Row);
        var previous = Press(_pager, "‹", 0f, Gap * 0.5f, PressSize, Row - Gap, DashTheme.Field, () => Turn(-1));
        var next = Press(_pager, "›", PressSize + middle, Gap * 0.5f, PressSize, Row - Gap, DashTheme.Field, () => Turn(1));
        previous.Slot.Name.Value = "Previous page";
        next.Slot.Name.Value = "Next page";
        _pageText = ScriptNodeCard.Label(_pager, _font, string.Empty, PressSize, 0f, middle, Row, DashTheme.TextMuted,
            TextHorizontalAlignment.Center, Small);

        void Turn(int step)
        {
            State.At = (State.At + step + _pages) % _pages;
            turned();
        }
    }

    private int _pages = 1;

    private void ShowPage(int count, int most)
    {
        _pages = System.Math.Max(1, (count + most - 1) / most);
        State.At = System.Math.Clamp(State.At, 0, _pages - 1);
        if (_pager is not { IsDestroyed: false } pager || _pageText == null)
            return;
        pager.ActiveSelf.Value = _pages > 1;
        _pageText.Content.Value = $"{State.At + 1}/{_pages}";
    }

    private Button Press(Slot parent, string label, float x, float y, float width, float height, color fill, Action pressed, color? ink = null,
        float size = ScriptEditorStyle.FontSize)
    {
        var button = ScriptNodeCard.Builder(parent, _font).FontSize(size).TextColor(ink ?? DashTheme.Text).Button(label, (_, _) => pressed(), fill);
        ScriptNodeCard.Place(button.Slot, x, y, width, height);
        ScriptNodeCard.FitLabel(button);
        return button;
    }

    private Button TypeButton(Slot parent, string name, ScriptType? type, float x, float y, float width, float height, Action pressed,
        string words = "", bool family = false)
    {
        var button = ScriptNodeCard.Builder(parent, _font).Button(string.Empty, (_, _) => pressed(), DashTheme.Field);
        button.Slot.Name.Value = "Type " + name;
        ScriptNodeCard.Place(button.Slot, x, y, width, height);
        var dot = button.Slot.AddSlot("Dot");
        ScriptNodeCard.Place(dot, 10f, (height - 14f) * 0.5f, 14f, 14f);
        var image = dot.AttachComponent<Image>();
        image.Tint.Value = type != null || !family ? ScriptEditorStyle.Type(type) : ScriptEditorStyle.Type(ScriptTypes.TryGet("list<int>", out var list) ? list : null);
        image.CornerRadius.Value = 7f;
        image.HitTarget.Value = false;
        float room = width - 32f - 8f;
        float first = words.Length > 0 ? MathF.Min(room * 0.55f, name.Length * ScriptEditorStyle.FontSize * 0.5f + 8f) : room;
        var label = ScriptNodeCard.Label(button.Slot, _font, name, 32f, 0f, first, height, DashTheme.Text, size: ScriptEditorStyle.FontSize - 2f);
        label.AutoSizeFloor.Value = 13f;
        label.HitTarget.Value = false;
        if (words.Length == 0)
            return button;
        var plain = ScriptNodeCard.Label(button.Slot, _font, words, 32f + first, 0f, room - first, height, DashTheme.TextMuted,
            TextHorizontalAlignment.Right, Small - 2f);
        plain.AutoSizeFloor.Value = 11f;
        plain.HitTarget.Value = false;
        return button;
    }
}
