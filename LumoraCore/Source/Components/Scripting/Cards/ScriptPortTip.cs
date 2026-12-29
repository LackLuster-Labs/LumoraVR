// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

// text for the port or wire the node tools beam is on. goes through the beams own tooltip so nobody else sees it - xlinka
internal sealed class ScriptPortTip
{
    private const double ReadSeconds = 0.1;

    private readonly record struct Spot(ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port, bool Wire);

    private Spot _spot;
    private string? _text;
    private double _readAt;

    // identity of the port or wire under the beam, a new object for every new one. the text can change while it stays the same
    public object? Key { get; private set; }

    private static readonly LocaleText FlowLabel = LocaleText.Keyed("Loom.Tip.Flow", "flow");
    private static readonly LocaleText FromLabel = LocaleText.Keyed("Loom.Tip.From", "from {0}");
    private static readonly LocaleText RunsLabel =
        LocaleText.Keyed("Loom.Tip.Runs", "{0, plural, =0 {has not run here yet} one {ran once here} other {ran # times here}}");

    public string? Over(InteractionBeam laser, IInteractionTarget? target)
    {
        if (!TryFind(laser, target, out var spot))
        {
            Key = null;
            _text = null;
            return null;
        }
        double now = laser.World?.Time.TotalTime ?? 0.0;
        if (Key == null || spot != _spot)
        {
            Key = new object();
            _spot = spot;
            _readAt = double.NegativeInfinity;
        }
        if (now - _readAt >= ReadSeconds)
        {
            _readAt = now;
            _text = Write(spot);
        }
        return _text;
    }

    private static bool TryFind(InteractionBeam laser, IInteractionTarget? target, out Spot spot)
    {
        spot = default;
        if (target is ScriptWireTarget wires)
        {
            if (wires.HoveredBy(laser.PointerId) is not { Key: { Owner: { IsDestroyed: false } owner } key })
                return false;
            spot = new Spot(owner, key.Exit ? ScriptCardHandleKind.FlowOutput : ScriptCardHandleKind.DataInput, key.Port, true);
            return true;
        }
        if (target is not Canvas canvas || canvas.Slot?.GetComponentInParents<ScriptGraphNode>() is not { IsDestroyed: false } node
            || node.Board?.View?.CardOf(node) is not { } card || !ReferenceEquals(card.Canvas, canvas))
            return false;
        var at = node.Slot.GlobalPointToLocal(laser.CurrentHitPoint) / ScriptEditorStyle.CardScale;
        if (PortAt(card.Layout, at.x, -at.y) is not { } port)
            return false;
        spot = new Spot(node, port.Kind, port.Name, false);
        return true;
    }

    // x and y in canvas units from the cards top left, y down. anywhere on the row counts, not only the dot
    public static ScriptCardPort? PortAt(ScriptCardLayout layout, float x, float y)
    {
        float inputEnd = layout.Compact ? layout.Width * 0.5f : layout.EditorLeft + layout.EditorWidth;
        float outputStart = layout.Compact ? layout.Width * 0.5f : layout.OutputLeft - 8f;
        var column = x >= outputStart ? layout.Right : x <= inputEnd ? layout.Left : null;
        for (int i = 0; column != null && i < column.Count; i++)
        {
            if (OnRow(layout.RowTop(i), y))
                return column[i];
        }
        for (int i = 0; i < layout.Settings.Count; i++)
        {
            if (OnRow(layout.SettingTop(i), y))
                return layout.Settings[i];
        }
        return null;
    }

    private static bool OnRow(float top, float y) => y >= top && y < top + ScriptEditorStyle.RowHeight;

    private static string? Write(in Spot spot)
    {
        var node = spot.Node;
        var text = new StringBuilder();
        switch (spot.Kind)
        {
            case ScriptCardHandleKind.FlowInput:
                return Headed(text, spot.Port, FlowLabel.Resolve()).ToString();
            case ScriptCardHandleKind.FlowOutput:
                {
                    var next = node.FindExit(spot.Port) is { Node.Target: { IsDestroyed: false } to } ? to : null;
                    if (spot.Wire)
                        text.Append(node.Title).Append('.').Append(spot.Port).Append(" > ").Append(next?.Title).Append('\n').Append(FlowLabel.Resolve());
                    else
                        Headed(text, spot.Port, FlowLabel.Resolve());
                    if (RunsOf(node, spot.Port) is { } runs)
                        text.Append('\n').Append(RunsLabel.WithArgs(runs).Resolve());
                    return text.ToString();
                }
            case ScriptCardHandleKind.Variable:
                return Headed(text, spot.Port, node.FindValue(spot.Port)?.Reference.Target is { IsDestroyed: false } target
                    ? NameOf(target) : "Loom.Card.None".AsLocale("none").Resolve()).ToString();
            case ScriptCardHandleKind.DataOutput:
                Headed(text, spot.Port, TypeOf(node, spot.Port, output: true));
                Valued(text, ValueOut(node, spot.Port));
                return text.ToString();
            case ScriptCardHandleKind.DataInput:
                {
                    string type = TypeOf(node, spot.Port, output: false);
                    var wire = node.FindInput(spot.Port);
                    var from = wire?.Node.Target is { IsDestroyed: false } source ? source : null;
                    if (spot.Wire)
                        text.Append(from?.Title).Append('.').Append(wire?.NodePort.Value).Append(" > ").Append(node.Title).Append('.').Append(spot.Port)
                            .Append('\n').Append(type);
                    else
                        Headed(text, spot.Port, type);
                    if (from == null)
                    {
                        Valued(text, Typed(node, spot.Port));
                        return text.ToString();
                    }
                    if (!spot.Wire)
                        text.Append('\n').Append(FromLabel.WithArgs(from.Title + "." + wire!.NodePort.Value).Resolve());
                    Valued(text, ValueOut(from, wire!.NodePort.Value ?? string.Empty) ?? ShownBy(node));
                    return text.ToString();
                }
        }
        return null;
    }

    private static StringBuilder Headed(StringBuilder text, string name, string type) => text.Append(name).Append(": ").Append(type);

    private static void Valued(StringBuilder text, string? value)
    {
        if (!string.IsNullOrEmpty(value))
            text.Append("\n= ").Append(value);
    }

    private static string NameOf(IWorldElement element)
        => element is ScriptGraphNode named
            ? ScriptValueText.Display(named.FindValue("name")) is { Length: > 0 } given ? given : named.Title
            : ScriptValueText.NameOf(element);

    // settings like an event's source or a Stored Value's starting value are only on the card's layout, not the overload
    private static string TypeOf(ScriptGraphNode node, string port, bool output)
    {
        if (node.Overload is { } overload)
        {
            int index = output ? overload.OutputIndex(port) : overload.InputIndex(port);
            if (index >= 0)
                return (output ? overload.Outputs[index] : overload.Inputs[index]).Type.Name;
        }
        if (node.Board?.View?.CardOf(node)?.Layout is { } layout)
        {
            foreach (var each in output ? layout.Right : layout.Settings)
            {
                if (each.Name == port && each.Type != null)
                    return each.Type.Name;
            }
        }
        return "?";
    }

    private static int? RunsOf(ScriptGraphNode node, string exit)
    {
        if (node.Group?.Runtime is not { } runtime)
            return null;
        var traces = runtime.Runner.Compiled.Traces;
        for (int i = 0; i < traces.Count; i++)
        {
            if (traces[i].Exit == exit && traces[i].NodeId == node.RunId)
                return runtime.ReadTrace(i);
        }
        return null;
    }

    private static string? Typed(ScriptGraphNode node, string port)
    {
        var entry = node.FindValue(port);
        if (entry == null)
            return null;
        if (entry.Reference.Target is not { IsDestroyed: false } bound)
            return ScriptValueText.Display(entry);
        return bound is IField field ? $"{NameOf(bound)} = {ScriptValueText.Readout(field.BoxedValue)}" : NameOf(bound);
    }

    private static string? ShownBy(ScriptGraphNode node)
        => node.Overload?.Definition.Kind == NodeKind.Display && !string.IsNullOrEmpty(node.Shown) ? node.Shown : null;

    private static int NumberOn(ScriptGraphNode node)
        => int.TryParse(ScriptValueText.Display(node.FindValue("number")), out int number) ? number : 1;

    // only values that are kept anyway, a stored one or one typed on a card. anything else is worked out inside a flow
    // and gone after it, and nothing runs just to fill this in
    private static string? ValueOut(ScriptGraphNode node, string port)
    {
        for (int hops = 0; hops < 32 && node.Overload?.Definition.Kind == NodeKind.Relay; hops++)
        {
            if (node.Inputs.Count == 0 || node.Inputs[0].Node.Target is not { IsDestroyed: false } before)
                return null;
            port = node.Inputs[0].NodePort.Value ?? string.Empty;
            node = before;
        }
        if (node.Overload is not { } overload)
            return null;
        if (node.Group?.Runtime is { CanRun: true } runtime)
        {
            foreach (var variable in runtime.Runner.Compiled.Variables)
            {
                if (variable.NodeId == node.RunId)
                    return ScriptValueText.Readout(runtime.Runner.Instance.ReadVariable(node.RunId));
            }
        }
        if (overload.Inputs.Count == 1 && overload.Outputs.Count == 1 && overload.Inputs[0].IsSetting)
            return ScriptValueText.Display(node.FindValue(overload.Inputs[0].Name));
        // vehicle inputs read live whether a flow runs or not, so moving the stick shows which port it is
        return ScriptVehicles.Preview(node.World, overload.Definition.ClrType, port, NumberOn(node)) is { } live
            ? ScriptValueText.Readout(live) : null;
    }
}
