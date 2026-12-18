// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.Touch;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class ScriptNodeTool : EquippableTool
{
    private const float NoticeSeconds = 2.5f;
    private const double DoublePressSeconds = 0.5;
    private const float TipReach = 0.075f;
    private const float GraphReach = 2.5f;

    // desktop node placement distance along the pointer, metres at the user's size
    private const float PlaceDistance = 0.5f;

    // how close a wire end has to come to a fitting port before it's pulled on, metres at the user's own size
    public const float SnapReach = 0.035f;

    // press travel before it becomes a cutting swipe, metres at the user's size
    public const float CutStartDistance = 0.02f;

    // how close a hand cut must pass a wire to cut it, metres at the user's size
    public const float CutReach = 0.015f;

    // swipe margin outside a graph's cards, metres
    private const float GraphMargin = 0.15f;

    // secondary hold on a node before it toggles the node's set, seconds
    public const double SelectHoldSeconds = 0.5;

    // selected nodes, a wired set at a time. synced so every machine tints the cards
    public readonly SyncRefList<ScriptGraphNode> Selected = new();
    public readonly Sync<bool> OwnLook = new();

    private ScriptGraphNode? _holding;
    private HashSet<ScriptGraphNode>? _holdSet;
    private double _holdStart;
    private bool _holdSelects;
    private bool _holdDone;

    private ScriptCardHandle? _wireFrom;
    private ScriptCardHandle? _pointFrom;
    private ScriptGraphNode? _moving;
    private float3 _moveStart;
    private float3 _moveNormal;
    private float3 _grabOffset;
    private NodeBoard? _lastSpace;
    private string? _readyType;
    private string? _readySignature;
    private GraphKind _readyKind;
    private double _lastEmptyPress = double.NegativeInfinity;
    private ScriptNodeBrowser? _browser;
    private Slot? _previewSlot;
    private ScriptWireMesh? _preview;
    private Slot? _noticeSlot;
    private TextRenderer? _notice;
    private double _noticeUntil;
    private Slot? _readySlot;
    private TextRenderer? _readyLabel;

    // swipe in world space. by hand a line from press start to the tip, start held in the users space so walking
    // doesnt drag it
    // by pointer it stays in the plane it began in, facing the eye
    private float3 _cutFrom;
    private float3 _cutTo;
    private float3 _cutFacing;
    private bool _cutByHand;
    private Slot? _cutSpace;
    private float3 _cutFromLocal;
    private (NodeBoard Space, ScriptWireHit Hit)? _cutOnWire;
    private bool _cutArmed;
    private bool _cutting;
    private readonly List<ScriptWireKey> _cutWires = new();
    private readonly List<ScriptWireKey> _crossing = new();
    private readonly List<NodeBoard> _spaces = new();
    private readonly HashSet<NodeBoard> _marked = new();
    private Slot? _cutSlot;
    private ScriptWireMesh? _cutLine;

    private readonly ScriptPortTip _tip = new();
    private ScriptPortSnap? _snap;
    private Slot? _snapMarkSlot;
    private ScriptPulseMesh? _snapMark;

    private bool _showWrites;
    private ScriptWriteMarks? _writeMarks;
    private readonly List<ScriptGraphNode> _writeFocus = new();

    // how near a graph's cards a placed node has to be to join them, metres at the user's own size
    private const float FieldNodeReach = 0.75f;

    public static readonly Localization.LocaleText ShowWritesLabel = Localization.LocaleText.Keyed("Loom.Tool.ShowWrites", "Show writes");
    public static readonly Localization.LocaleText OverviewLabel = Localization.LocaleText.Keyed("Loom.Tool.Overview", "Overview");
    public static readonly Localization.LocaleText FlashFlowLabel = Localization.LocaleText.Keyed("Loom.Tool.FlashFlow", "Flash flow");
    public static readonly Localization.LocaleText NoDriveMade = Localization.LocaleText.Keyed("Loom.Tool.NoDrive", "no drive was made");
    public static readonly Localization.LocaleText PackInPlaceLabel = Localization.LocaleText.Keyed("Loom.Tool.PackInPlace", "Pack in place");
    public static readonly Localization.LocaleText PackIntoHint = Localization.LocaleText.Keyed("Loom.Tool.PackIntoHint", "Pack into...");
    public static readonly Localization.LocaleText TextLabel = Localization.LocaleText.Keyed("Loom.Tool.Text", "Text");
    private static readonly Localization.LocaleText NoText = Localization.LocaleText.Keyed("Loom.Tool.NoText", "those nodes are gone");
    public static readonly Localization.LocaleText SelectFirst =
        Localization.LocaleText.Keyed("Loom.Tool.SelectFirst", "select nodes first (hold secondary on one), then open this menu with the card in hand");
    public static readonly Localization.LocaleText HoldCardFirst =
        Localization.LocaleText.Keyed("Loom.Tool.HoldCardFirst", "hold the object's card first (grab its row in the inspector), then open this menu");
    public static readonly Localization.LocaleText DrivenAlready =
        Localization.LocaleText.Keyed("Loom.Tool.DrivenAlready", "another drive holds that field: this one takes it when that one lets go");
    public static readonly Localization.LocaleText WriteDriven =
        Localization.LocaleText.Keyed("Loom.Tool.WriteDriven", "a drive holds that field: writes to it are refused until it lets go");
    private static readonly Localization.LocaleText NotConverted = Localization.LocaleText.Keyed("Loom.Tool.NotConverted", "the conversion was not made");
    private static readonly Localization.LocaleText NoJoin = Localization.LocaleText.Keyed("Loom.Tool.NoJoin", "those do not join");
    private static readonly Localization.LocaleText ConvertToJoin = Localization.LocaleText.Keyed("Loom.Tool.ConvertToJoin", "Convert to join");
    private static readonly Localization.LocaleText CancelLabel = Localization.LocaleText.Keyed("Loom.Tool.Cancel", "Cancel");
    private static readonly Localization.LocaleText NothingMade = Localization.LocaleText.Keyed("Loom.Tool.NothingMade", "nothing was made");
    private static readonly Localization.LocaleText CloseBrowser = Localization.LocaleText.Keyed("Loom.Tool.CloseBrowser", "Close node browser");
    private static readonly Localization.LocaleText OpenBrowser = Localization.LocaleText.Keyed("Loom.Tool.OpenBrowser", "Node browser");
    private static readonly Localization.LocaleText OpenBrowserDetail = Localization.LocaleText.Keyed("Loom.Tool.OpenBrowser.Detail", "Every node there is, to pick from");
    private static readonly Localization.LocaleText ShowWritesDetail = Localization.LocaleText.Keyed("Loom.Tool.ShowWrites.Detail", "Lines to what a graph changes");
    private static readonly Localization.LocaleText OverviewDetail = Localization.LocaleText.Keyed("Loom.Tool.Overview.Detail", "Big titles, readable from afar");
    private static readonly Localization.LocaleText FlashFlowDetail = Localization.LocaleText.Keyed("Loom.Tool.FlashFlow.Detail", "Green worked, red failed");
    private static readonly Localization.LocaleText PackInPlaceDetail = Localization.LocaleText.Keyed("Loom.Tool.PackInPlace.Detail", "Folds the nodes away right here");
    private static readonly Localization.LocaleText TextDetail = Localization.LocaleText.Keyed("Loom.Tool.Text.Detail", "This graph written as code");
    private static readonly Localization.LocaleText StopPlacing = Localization.LocaleText.Keyed("Loom.Tool.StopPlacing", "Stop placing {0}");
    private static readonly Localization.LocaleText CloseShader = Localization.LocaleText.Keyed("Loom.Tool.CloseShader", "Close shader graph");
    private static readonly Localization.LocaleText MayNotClose = Localization.LocaleText.Keyed("Loom.Tool.MayNotClose", "you may not close that graph");
    private static readonly Localization.LocaleText DeleteNode = Localization.LocaleText.Keyed("Loom.Tool.DeleteNode", "Delete node");
    private static readonly Localization.LocaleText NotDeleted = Localization.LocaleText.Keyed("Loom.Tool.NotDeleted", "not deleted");
    private static readonly Localization.LocaleText EditShader = Localization.LocaleText.Keyed("Loom.Tool.EditShader", "Edit shader graph");
    private static readonly Localization.LocaleText MayNotOpen = Localization.LocaleText.Keyed("Loom.Tool.MayNotOpen", "you may not open that graph");
    private static readonly Localization.LocaleText NoBuilding = Localization.LocaleText.Keyed("Loom.Tool.NoBuilding", "building is not allowed here");
    private static readonly Localization.LocaleText NotAdded = Localization.LocaleText.Keyed("Loom.Tool.NotAdded", "that node could not be added");
    private static readonly Localization.LocaleText ClearSelectionLabel = Localization.LocaleText.Keyed("Loom.Tool.ClearSelection", "Clear selection");
    private static readonly Localization.LocaleText DeleteSelected = Localization.LocaleText.Keyed("Loom.Tool.DeleteSelected", "Delete selected");
    private static readonly Localization.LocaleText MayNotChange = Localization.LocaleText.Keyed("Loom.Tool.MayNotChange", "you may not change that graph");
    private static readonly Localization.LocaleText NoRelay = Localization.LocaleText.Keyed("Loom.Tool.NoRelay", "no relay was made");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, List<ScriptNodeTool>> InWorld = new();

    protected override colorHDR VisualTint => new(0.86f, 0.52f, 0.25f, 1f);
    protected override bool KeepsOwnLook => OwnLook.Value;

    public string? ReadyType => _readyType;

    // script or shader node, the two lists share names
    public GraphKind ReadyKind => _readyKind;

    // last graph worked on while it's shown, one joined into another is parked
    public NodeBoard? CurrentSpace => _lastSpace is { IsDestroyed: false, IsShown: true } space ? space : null;

    public (ScriptGraphNode Node, ScriptCardHandleKind Kind, string Port)? SnappedPort => _snap?.Snapped;

    // wires the current cut has crossed so far
    public IReadOnlyList<ScriptWireKey> CutWires => _cutWires;

    public bool IsCutting => _cutting;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Loom Tool";
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (World != null)
        {
            ScriptNodeSelection.For(World).Watch(Selected);
            var tools = InWorld.GetValue(World, static _ => new List<ScriptNodeTool>());
            lock (tools)
                tools.Add(this);
        }
    }

    public static bool Drives(InteractionBeam? laser) => On(laser) != null;

    private static ScriptNodeTool? On(InteractionBeam? laser)
    {
        if (laser?.World is not { } world || !InWorld.TryGetValue(world, out var tools))
            return null;
        lock (tools)
        {
            foreach (var tool in tools)
            {
                if (!tool.IsDestroyed && ReferenceEquals(tool.ActiveTool?.Laser, laser))
                    return tool;
            }
        }
        return null;
    }

    // name and type of the port or wire the tool's beam is on, null for a beam without the tool. about stays the same
    // object for as long as it stays the same port
    internal static string? TipUnder(InteractionBeam laser, IInteractionTarget? target, out object? about)
    {
        about = null;
        if (target is not (Canvas or ScriptWireTarget) || On(laser)?._tip is not { } tip)
            return null;
        var text = tip.Over(laser, target);
        about = text != null ? tip.Key : null;
        return text;
    }

    public static ScriptNodeTool? ForLocalUser(World world)
    {
        if (!InWorld.TryGetValue(world, out var tools)) return null;
        lock (tools)
            foreach (var tool in tools)
                if (!tool.IsDestroyed && tool.IsEquipped && tool.Slot.ActiveUserRoot?.ActiveUser == world.LocalUser)
                    return tool;
        return null;
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        EnsureBead(visual, "Bead", float3.Up * 0.05f, 0.011f, VisualTint);
    }

    public override bool OnPrimaryPress()
    {
        if (EditingBlocked)
            return false;

        var handle = HandleUnderLaser();
        if (handle?.Node is { IsDestroyed: false } node)
        {
            _lastSpace = node.Board ?? _lastSpace;
            if (handle.Kind == ScriptCardHandleKind.Material)
            {
                _pointFrom = handle;
                return true;
            }
            if (handle.Kind == ScriptCardHandleKind.Header)
            {
                _moving = node;
                BeginMove(node);
                return true;
            }
            _wireFrom = handle;
            BeginSnap(handle);
            return true;
        }

        if (Engine.Current?.InputInterface?.IsVRActive == true)
            return PressByHand();
        return PressByPointer();
    }

    // a pointer press anywhere but on something to press or grab starts a cut in the plane it began in, facing the
    // eye
    // let go without moving and on a wire it branches that wire, on nothing its a tap
    private bool PressByPointer()
    {
        var laser = ActiveTool?.Laser;
        var wire = WireUnderLaser();
        // a node's body is for the hand to grab, and a panel's presses are the panel's
        if (laser == null || (wire == null && (NodeUnderLaser() != null || SomethingToPress(laser))))
        {
            _lastEmptyPress = double.NegativeInfinity;
            return false;
        }
        float3 start;
        if (wire is { Space.Frame: { } frame } on)
            start = frame.LocalPointToGlobal(on.Hit.Point);
        else if (!CardsUnderRay(out start))
            start = laser.RayOrigin + laser.RayDirection * (PlaceDistance * UserSize);
        _cutByHand = false;
        _cutFrom = _cutTo = start;
        _cutFacing = (start - Eye(laser)).Normalized;
        _cutOnWire = wire;
        _cutArmed = true;
        _cutting = false;
        return true;
    }

    // by hand the press belongs to the tip wherever the beam lands, anywhere but on something to press it starts a
    // cut
    // released without moving on a wire under the beam, it branches that wire instead
    private bool PressByHand()
    {
        var laser = ActiveTool?.Laser;
        var wire = WireUnderLaser();
        if (laser == null || ActiveTool is HandTool { IsHoldingObjects: true } || (wire == null && SomethingToPress(laser)))
        {
            _lastEmptyPress = double.NegativeInfinity;
            return false;
        }
        if (_readyType != null && TapEmpty())
            return true;
        var space = UserSpace;
        if (space == null)
            return false;
        _cutByHand = true;
        _cutSpace = space;
        _cutFromLocal = space.GlobalPointToLocal(Tip);
        _cutFrom = _cutTo = Tip;
        _cutOnWire = wire;
        _cutArmed = true;
        _cutting = false;
        return true;
    }

    // panels and buttons keep their presses. a card's bare face or anything grab-only counts as air
    private static bool SomethingToPress(InteractionBeam laser)
    {
        if (laser.CurrentRayTarget != null || laser.CurrentTarget is TouchControl)
            return true;
        if (laser.CurrentTarget is not Canvas canvas)
            return laser.CurrentPointerTarget != null;
        if (canvas.Slot.GetComponentInParents<ScriptGraphNode>() == null)
            return true;
        return canvas.TryHitTest(laser.RayOrigin, laser.RayDirection, out var hit) && hit.Interactable != null;
    }

    private Slot? UserSpace => World?.LocalUser?.Root?.Slot?.Parent ?? World?.RootSlot;

    private float UserSize
    {
        get
        {
            float size = World?.LocalUser?.Root?.GlobalScale ?? 1f;
            return size > 1e-3f && float.IsFinite(size) ? size : 1f;
        }
    }

    // wire under the beam and the hit point, from the wire's last hit test
    private (NodeBoard Space, ScriptWireHit Hit)? WireUnderLaser()
    {
        var laser = ActiveTool?.Laser;
        return laser?.CurrentPointerTarget is ScriptWireTarget { Space: { IsDestroyed: false } space } wires
            && wires.HoveredBy(laser.PointerId) is { } hit
            ? (space, hit)
            : null;
    }

    // double press on empty space places the readied node
    private bool TapEmpty()
    {
        double now = World?.Time.TotalTime ?? 0.0;
        if (now - _lastEmptyPress <= DoublePressSeconds)
        {
            _lastEmptyPress = double.NegativeInfinity;
            PlaceReady(PlacementPoint());
            return true;
        }
        _lastEmptyPress = now;
        return false;
    }

    public override bool OnPrimaryHold()
    {
        if (_pointFrom != null)
        {
            ShowPoint();
            return true;
        }
        if (_moving is { IsDestroyed: false } moving)
        {
            if (RayOnPlane(moving.Slot.Parent, _moveStart, _moveNormal, out var local))
            {
                var target = local - _grabOffset;
                if (moving.Slot.LocalPosition.Value != target)
                    Guarded(() => moving.Slot.LocalPosition.Value = target);
            }
            return true;
        }
        if (_wireFrom != null)
        {
            ShowPreview();
            return true;
        }
        if (_cutArmed)
        {
            UpdateCut();
            return true;
        }
        return false;
    }

    public override bool OnPrimaryRelease()
    {
        if (_pointFrom != null)
        {
            var pointed = _pointFrom;
            _pointFrom = null;
            HidePreview();
            PaintPointed(pointed);
            return true;
        }
        if (_moving != null)
        {
            var moving = _moving;
            _moving = null;
            if (!moving.IsDestroyed && moving.Slot.LocalPosition.Value != _moveStart)
                RecordUndo(new FieldEditUndoBatch(moving.Slot.LocalPosition, _moveStart, moving.Slot.LocalPosition.Value, ScriptGraphEditing.ValueStep));
            return true;
        }

        if (_cutArmed)
            return FinishCut();

        var from = _wireFrom;
        _wireFrom = null;
        var snapped = _snap?.SnappedHandle();
        EndSnap();
        HidePreview();
        if (from == null)
            return false;

        // a pointer lands where it's put so the port under it wins, a hand's pull wins over whatever its shaky beam is
        // on
        var under = HandleUnderLaser();
        if (DropOnShaderProperty(from, under?.Node ?? NodeUnderLaser() ?? CardUnderRay()))
            return true;
        if (DropOnFunctionTitle(from, under))
            return true;
        bool takesUnder = under != null && (under.IsPort || from.Kind == ScriptCardHandleKind.Variable) && !ReferenceEquals(under, from);
        var to = Engine.Current?.InputInterface?.IsVRActive != true && takesUnder ? under : snapped ?? under;
        // a Write Value's or call's pointer also takes a node when dropped on its header, not only a port
        if (to != null && (to.IsPort || from.Kind == ScriptCardHandleKind.Variable) && !ReferenceEquals(to, from))
            Join(from, to);
        else if (to == null && InOpenAir())
            ScriptGraphEditing.Unwire(from);
        return true;
    }

    // a script output let go anywhere on a property's card becomes a Drive Field beside the script card holding that
    // property. one let go on any other shader input goes through Connect, which makes the property first
    private bool DropOnShaderProperty(ScriptCardHandle from, ScriptGraphNode? onto)
    {
        if (from.Kind != ScriptCardHandleKind.DataOutput || from.Node is not { IsDestroyed: false, ShaderSpace: null } producer
            || onto is not { IsDestroyed: false, ShaderSpace: not null } property || !ShaderPropertyLinks.TakesLoom(property))
            return false;
        ScriptGraphNode? made = null;
        string? error = null;
        if (!Guarded(() => made = ShaderPropertyLinks.DriveFrom(producer, from.Port, property, out error)) || made == null)
            Notice(error ?? NoDriveMade.Resolve());
        else if (made.Board is { } joined)
            _lastSpace = joined;
        return true;
    }

    // a value wire let go on the title of a Function, a Return or a call gives the Function a port of that type and
    // wires it, so its inputs and outputs get made without typing ports. the title wins over a port the snap found
    private bool DropOnFunctionTitle(ScriptCardHandle from, ScriptCardHandle? under)
    {
        if (under is not { Kind: ScriptCardHandleKind.Header, Node: { IsDestroyed: false } titled } || from.Node is not { IsDestroyed: false } source
            || ReferenceEquals(titled, source) || !ScriptGraphEditing.TakesPortByWire(titled, from.Kind))
            return false;
        string? error = null;
        bool made = false;
        if (!Guarded(() => made = ScriptGraphEditing.AddPortByWire(titled, source, from.Port, from.Kind, out _, out error)) || !made)
            Notice(error ?? NoJoin.Resolve());
        else if (titled.Board is { } joined)
            _lastSpace = joined;
        return true;
    }

    // a drop that missed a port keeps the wire, only one pulled right off into open air clear of every card and
    // anything the beam is on lets go of it -xlinka
    private bool InOpenAir()
    {
        if (ActiveTool?.Laser is not { } laser || CardsUnderRay(out _))
            return false;
        // a hand's press keeps the card it began on as its target, and a panel is its whole face (labels and gaps
        // between rows too, not only where something presses) so every panel along the beam gets hit-tested by the
        // laser's rule
        if (laser.CurrentTarget is Canvas canvas)
            return !canvas.TryHitTest(laser.RayOrigin, laser.RayDirection, out _) && laser.NearestPanelOnBeam() == null;
        return laser.CurrentPointerTarget == null;
    }

    private void Join(ScriptCardHandle from, ScriptCardHandle to)
    {
        var conversions = ScriptGraphEditing.ConversionsFor(from, to);
        // nothing lost and no prompt needed, the To node goes in by itself
        if (ScriptGraphEditing.WideningFor(from, to, conversions) is { } widening)
        {
            ScriptGraphNode? made = null;
            string? refused = null;
            if (!Guarded(() => made = ScriptGraphEditing.ConnectThrough(from, to, widening, out refused)) || made == null || refused != null)
                Notice(refused ?? NotConverted.Resolve());
            else if (made.Board is { } widened)
                _lastSpace = widened;
            return;
        }
        if (conversions.Count > 0 && OfferConversions(from, to, conversions))
            return;
        var node = from.Node;
        if (!ScriptGraphEditing.Connect(from, to, out var error))
            Notice(error ?? NoJoin.Resolve());
        else if (node?.Board is { } joined)
            _lastSpace = joined;
    }

    private bool OfferConversions(ScriptCardHandle from, ScriptCardHandle to, List<ScriptConversion> conversions)
    {
        var world = World;
        var menu = ContextMenuSystem.Of(world?.LocalUser?.Root?.Slot);
        if (menu == null || menu.IsShown)
            return false;

        // re-read the ends, cards can rebuild before a pick
        var output = from.Kind == ScriptCardHandleKind.DataOutput ? from : to;
        var input = ReferenceEquals(output, from) ? to : from;
        var producer = output.Node!;
        var consumer = input.Node!;
        string outputPort = output.Port;
        string inputPort = input.Port;

        var page = new ContextMenuPage(ConvertToJoin.Resolve());
        foreach (var conversion in conversions)
        {
            var picked = conversion;
            page.AddItem(new ContextMenuItem
            {
                Label = picked.Title,
                IconPath = "refresh",
                FillColor = ArmFill,
                OnPressed = _ =>
                {
                    menu.Close();
                    ScriptGraphNode? made = null;
                    string? error = null;
                    if (!Guarded(() => made = ScriptGraphEditing.ConnectThrough(producer, outputPort, consumer, inputPort, picked, out error))
                        || made == null || error != null)
                        Notice(error ?? NotConverted.Resolve());
                    else if (made.Board is { } joined)
                        _lastSpace = joined;
                },
            });
        }
        page.AddItem(new ContextMenuItem
        {
            Label = CancelLabel.Resolve(),
            IconPath = "close",
            Colour = RingColour.Cancel,
            FillColor = ItemFill,
            OnPressed = _ => menu.Close(),
        });
        var laser = ActiveTool?.Laser;
        menu.OpenPage(page, new ContextMenuContext { Pointer = laser?.Slot ?? ActiveTool?.Slot, Side = ActiveTool?.Side.Value });
        return true;
    }

    public override bool OnSecondaryPress()
    {
        // held-object actions belong to the radial menu - xlinka
        if (ActiveTool is HandTool { IsHoldingObjects: true })
            return false;

        if (_wireFrom is { Node: { IsDestroyed: false } dragged } from)
        {
            _wireFrom = null;
            EndSnap();
            HidePreview();
            var at = DroppedEndPoint();
            ScriptGraphNode? made = null;
            string? error = null;
            if (!Guarded(() => made = ScriptGraphEditing.AddHelper(from, at, out error)) || made == null)
                Notice(error ?? NothingMade.Resolve());
            return true;
        }

        // on a node the press is a hold, held long enough it toggles the nodes set and released sooner it readies the nodes type
        var node = HandleUnderLaser()?.Node ?? NodeUnderLaser();
        if (node is { IsDestroyed: false })
        {
            BeginHold(node);
            return true;
        }
        if (Engine.Current?.InputInterface?.IsVRActive == true)
            return false;
        ToggleBrowser();
        return true;
    }

    public override bool OnSecondaryHold()
    {
        if (_holding == null)
            return false;
        // grabbing something meanwhile cancels the hold
        if (_holding.IsDestroyed || ActiveTool is HandTool { IsHoldingObjects: true })
        {
            EndHold();
            return true;
        }
        if (_holdDone)
            return true;
        double held = (World?.Time.TotalTime ?? 0.0) - _holdStart;
        if (held >= SelectHoldSeconds)
        {
            _holdDone = true;
            ToggleSet(_holding);
            ShowHold(null, 0f);
        }
        else
        {
            ShowHold(_holdSet, (float)(held / SelectHoldSeconds));
        }
        return true;
    }

    public override bool OnSecondaryRelease()
    {
        var node = _holding;
        if (node == null)
            return false;
        bool done = _holdDone;
        // checked by the clock too, in case no frame caught the hold finishing
        if (!done && !node.IsDestroyed && (World?.Time.TotalTime ?? 0.0) - _holdStart >= SelectHoldSeconds)
        {
            ToggleSet(node);
            done = true;
        }
        EndHold();
        // a retired node's card still works but its type isnt picked up for new ones -xlinka
        if (!done && !node.IsDestroyed && node.Overload?.Definition.Hidden != true)
            Ready(node.NodeType.Value ?? string.Empty, node.Signature.Value, node.ShaderSpace != null ? GraphKind.Shader : GraphKind.Script);
        return true;
    }

    public override void OnUnequipped()
    {
        _wireFrom = null;
        _pointFrom = null;
        _moving = null;
        _writeMarks?.Hide();
        EndSnap();
        HidePreview();
        CancelCut();
        ShowReady(false);
        EndHold();
        ClearSelection();
        base.OnUnequipped();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        double now = World?.Time.TotalTime ?? 0.0;
        if (_notice != null && now > _noticeUntil && _noticeSlot is { IsDestroyed: false } slot && slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = false;
        if (_readyType != null && IsEquipped)
            ShowReady(true);
        UpdateWriteMarks();
    }

    private void UpdateWriteMarks()
    {
        var world = World;
        bool mine = IsEquipped && world != null && Slot.ActiveUserRoot?.ActiveUser == world.LocalUser;
        _writeFocus.Clear();
        if (mine && !_showWrites)
        {
            if ((HandleUnderLaser()?.Node ?? NodeUnderLaser()) is { IsDestroyed: false } under && ScriptWriteTargets.Writes(under))
                _writeFocus.Add(under);
            foreach (var node in Selected)
            {
                if (node is { IsDestroyed: false } && ScriptWriteTargets.Writes(node) && !_writeFocus.Contains(node))
                    _writeFocus.Add(node);
            }
        }
        if (!mine || (!_showWrites && _writeFocus.Count == 0))
        {
            _writeMarks?.Hide();
            return;
        }
        if (_writeMarks == null || _writeMarks.IsDestroyed)
            _writeMarks = ScriptWriteMarks.Make(world!);
        _writeMarks.Show(_showWrites, _writeFocus);
    }

    public bool ShowWrites
    {
        get => _showWrites;
        set => _showWrites = value;
    }

    public ScriptWriteMarks? WriteMarks => _writeMarks;

    public override void OnDestroy()
    {
        if (_writeMarks is { IsDestroyed: false } marks)
            marks.Slot.Destroy();
        EndSnap();
        EndHold();
        if (World != null && InWorld.TryGetValue(World, out var tools))
        {
            lock (tools)
                tools.Remove(this);
        }
        // selection goes with the tool, its nodes lose the tint everywhere
        ScriptNodeSelection.Of(World)?.Forget(Selected);
        foreach (var slot in new[] { _previewSlot, _noticeSlot, _readySlot, _cutSlot, _snapMarkSlot })
        {
            if (slot is { IsDestroyed: false })
                slot.Destroy();
        }
        if (_browser is { IsDestroyed: false } browser)
            Guarded(() => browser.Slot.Destroy());
        base.OnDestroy();
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        PruneSelection();
        // field, list or method card in hand, its nodes go first in the menu
        if (HeldCall(context) is { } call)
            PopulateCallActions(page, call.Component, call.Method);
        else if (HeldMember(context) is { } member)
            PopulateFieldActions(page, member);
        else if (HeldList(context) is { } list)
            PopulateListActions(page, list);
        bool browsing = _browser is { IsDestroyed: false };
        page.AddItem(new ContextMenuItem
        {
            Label = (browsing ? CloseBrowser : OpenBrowser).Resolve(),
            Word = OpenBrowser.Resolve(),
            Hint = browsing ? null : OpenBrowserDetail.Resolve(),
            IconPath = "panes",
            Colour = RingColour.NodeBrowser,
            FillColor = ActiveFill,
            IsToggle = browsing,
            IsToggled = browsing,
            OnPressed = _ => ToggleBrowser(),
        });
        // menu stays open so the lines can be compared on and off
        page.AddItem(new ContextMenuItem
        {
            Label = ShowWritesLabel.Resolve(),
            Hint = ShowWritesDetail.Resolve(),
            IconPath = "eye",
            Colour = RingColour.ShowWrites,
            FillColor = _showWrites ? ActiveFill : ItemFill,
            IsToggle = true,
            IsToggled = _showWrites,
            KeepsOpen = true,
            OnPressed = _ => _showWrites = !_showWrites,
            Refresh = item =>
            {
                if (item.IsToggled == _showWrites)
                    return false;
                item.IsToggled = _showWrites;
                item.FillColor = _showWrites ? ActiveFill : ItemFill;
                return true;
            },
        });
        // big titles only for reading a large graph from a distance, a per-person choice kept with the account
        page.AddItem(new ContextMenuItem
        {
            Label = OverviewLabel.Resolve(),
            Hint = OverviewDetail.Resolve(),
            IconPath = "desktop",
            Colour = RingColour.Overview,
            FillColor = ScriptCardOverview.On ? ActiveFill : ItemFill,
            IsToggle = true,
            IsToggled = ScriptCardOverview.On,
            KeepsOpen = true,
            OnPressed = _ => ScriptCardOverview.On = !ScriptCardOverview.On,
            Refresh = item =>
            {
                bool on = ScriptCardOverview.On;
                if (item.IsToggled == on)
                    return false;
                item.IsToggled = on;
                item.FillColor = on ? ActiveFill : ItemFill;
                return true;
            },
        });
        page.AddItem(new ContextMenuItem
        {
            Label = FlashFlowLabel.Resolve(),
            Hint = FlashFlowDetail.Resolve(),
            IconPath = "media-play",
            Colour = RingColour.FlashFlow,
            FillColor = ScriptFlowFlash.On ? ActiveFill : ItemFill,
            IsToggle = true,
            IsToggled = ScriptFlowFlash.On,
            KeepsOpen = true,
            OnPressed = _ => ScriptFlowFlash.On = !ScriptFlowFlash.On,
            Refresh = item =>
            {
                bool on = ScriptFlowFlash.On;
                if (item.IsToggled == on)
                    return false;
                item.IsToggled = on;
                item.FillColor = on ? ActiveFill : ItemFill;
                return true;
            },
        });
        if (_readyType != null)
        {
            page.AddItem(new ContextMenuItem
            {
                Label = StopPlacing.WithArgs(_readyType).Resolve(),
                IconPath = "close",
                Colour = RingColour.StopPlacing,
                FillColor = ItemFill,
                OnPressed = _ => Ready(null, null),
            });
        }

        var under = HandleUnderLaser()?.Node ?? NodeUnderLaser();
        var space = under?.Board ?? CurrentSpace;
        var held = HeldSlot(context);
        var pointed = under is { IsDestroyed: false, Board: not null } ? under : null;
        if (held != null)
            PopulateSlotCardActions(page, held, pointed);
        else if (pointed != null || Selected.Count > 0)
        {
            AddPackInPlace(page, pointed);
            if (pointed?.Group != null)
                AddText(page, pointed);
        }
        if (Selected.Count > 0)
            PopulateSelectionActions(page, held != null);
        // a material's graph closes back onto its orb, the material keeps what it built
        if ((held != null || pointed == null) && space is { IsDestroyed: false } && space.ShaderSource is { IsDestroyed: false } material)
        {
            page.AddItem(new ContextMenuItem
            {
                Label = CloseShader.Resolve(),
                IconPath = "material",
                Colour = RingColour.ShaderGraph,
                FillColor = ItemFill,
                OnPressed = _ =>
                {
                    if (!ShaderGraphMaterials.SetOpen(material, false))
                        Notice(MayNotClose.Resolve());
                },
            });
        }
        if (under is { IsDestroyed: false } node)
        {
            page.AddItem(new ContextMenuItem
            {
                Destructive = true,
                Label = DeleteNode.Resolve(),
                IconPath = "trash",
                FillColor = ClearFill,
                OnPressed = _ =>
                {
                    if (!ScriptGraphEditing.DeleteNode(node, out var error))
                        Notice(error ?? NotDeleted.Resolve());
                },
            });
        }
        else if (ResolveObjectRoot(ActiveTool?.Laser?.CurrentHitSlot) is { } target && !IsOutOfBounds(target)
                 && ShaderGraphMaterials.FindOn(target) is { IsGraphOpen: false } shader)
        {
            page.AddItem(new ContextMenuItem
            {
                Label = EditShader.Resolve(),
                Hint = RingHints.ShaderGraph.Resolve(),
                IconPath = "material",
                Colour = RingColour.ShaderGraph,
                FillColor = ArmFill,
                OnPressed = _ =>
                {
                    if (ShaderGraphMaterials.SetOpen(shader, true))
                        _lastSpace = shader.Graph.Target?.Board;
                    else
                        Notice(MayNotOpen.Resolve());
                },
            });
        }
    }

    // on a selected node every selected group packs in place, else only the pointed node's group
    private void AddPackInPlace(ContextMenuPage page, ScriptGraphNode? pointed)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = PackInPlaceLabel.Resolve(),
            Hint = PackInPlaceDetail.Resolve(),
            IconPath = "package",
            Colour = RingColour.PackHere,
            FillColor = ItemFill,
            OnPressed = _ =>
            {
                bool selection = pointed == null || Selected.Contains(pointed);
                var going = selection ? SelectedGroups() : new List<ScriptGraphNode> { pointed! };
                string? error = ScriptGraphEditing.PackInPlace(going);
                if (selection && error == null)
                    ClearSelection();
                Report(error);
            },
        });
    }

    // the pointed nodes group as LoomSharp text, on a panel only this machine has
    private void AddText(ContextMenuPage page, ScriptGraphNode pointed)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = TextLabel.Resolve(),
            Hint = TextDetail.Resolve(),
            IconPath = "prompt",
            Colour = RingColour.GraphText,
            FillColor = ItemFill,
            OnPressed = _ =>
            {
                if (ScriptTextPanel.Open(pointed) == null)
                    Notice(NoText.Resolve());
            },
        });
    }

    private void AddUnpack(ContextMenuPage page, Slot root)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = Localization.LocaleText.Keyed("Loom.Tool.Unpack", "Unpack {0}", CardName(root)).Resolve(),
            Hint = RingHints.Unpack.Resolve(),
            IconPath = "pop-out",
            Colour = RingColour.Unpack,
            FillColor = ArmFill,
            OnPressed = _ =>
            {
                var opened = ScriptGraphEditing.UnpackAll(root, out var error);
                if (opened.Count > 0)
                    _lastSpace = opened[0].Board;
                if (error != null)
                    Notice(error);
            },
        });
    }

    // null type clears it
    public void Ready(string? type, string? signature, GraphKind kind = GraphKind.Script)
    {
        _readyType = string.IsNullOrEmpty(type) ? null : type;
        _readySignature = string.IsNullOrEmpty(signature) ? null : signature;
        _readyKind = kind;
        _lastEmptyPress = double.NegativeInfinity;
        ShowReady(_readyType != null);
    }

    // browser opens on the last graph's list, else the readied node's
    public void ToggleBrowser()
    {
        if (_browser is { IsDestroyed: false } open)
        {
            Guarded(() => open.Slot.Destroy());
            _browser = null;
            if (open.Slot.IsDestroyed)
                return;
        }
        if (World != null)
            _browser = ScriptNodeBrowser.Open(World, this, CurrentSpace?.Kind ?? _readyKind);
    }

    public ScriptGraphNode? PlaceReady(float3 point)
    {
        var world = World;
        if (world == null || _readyType == null)
            return null;
        if (EditingBlocked || SpawnBlocked)
        {
            Notice(NoBuilding.Resolve());
            return null;
        }

        var facing = Viewer(world, point);
        var near = _readyKind == GraphKind.Script ? SpaceNear(point) : null;
        ScriptGraphNode? node = null;
        string? error = null;
        if (!Guarded(() => node = _readyKind == GraphKind.Script && _readyType == nameof(Function)
                ? ScriptGraphEditing.PlaceFunction(world, _readySignature, point, facing, out error, near, UserSize, PlacementTurn(world, point))
                : ScriptGraphEditing.PlaceNode(world, _readyType, _readySignature, point, facing, out error, _readyKind, near, UserSize,
                    turn: PlacementTurn(world, point)))
            || node == null)
        {
            Notice(error ?? NotAdded.Resolve());
            return null;
        }
        _lastSpace = node.Board;
        return node;
    }

    // place at the hand in VR and third person rather than the distant camera or beam hit - xlinka
    private float3 PlacementPoint()
    {
        if (Engine.Current?.InputInterface?.IsVRActive == true || (World is { } behind && InspectorSpawnPose.ThirdPerson(behind)))
            return Tip;
        if (World is { } world && InspectorSpawnPose.TryScreenPoint(world, out var point, out _))
            return point;
        return DroppedEndPoint();
    }

    // a new cards turn. on a monitor the cameras own, pitch and all, so it sits square to the screen. in a headset it
    // looks back up the tool at whoever holds it, tilting with where the tool points -xlinka
    private floatQ PlacementTurn(World world, float3 point)
    {
        var fallback = InspectorSpawnPose.Facing(world, point, floatQ.Identity);
        if (Engine.Current?.InputInterface?.IsVRActive != true)
            return InspectorSpawnPose.TryDesktopRay(world, out _, out _, out var view) ? view : fallback;
        var up = (UserSpace?.GlobalRotation ?? floatQ.Identity) * float3.Up;
        return InspectorSpawnPose.FacingAlong(point, -TipForward, up, fallback);
    }

    // where a dragged wire end hangs when it is let go in the air, the helper made there stays on it -xlinka
    private float3 DroppedEndPoint()
    {
        if (Engine.Current?.InputInterface?.IsVRActive == true)
            return Tip + TipForward * (TipReach * UserSize);
        var laser = ActiveTool?.Laser;
        if (laser == null)
            return Tip;
        return laser.RayOrigin + laser.RayDirection * (PlaceDistance * UserSize);
    }

    // what a new node turns to, the eyes in a headset and the camera on a monitor -xlinka
    private static float3 Viewer(World world, float3 point)
        => InspectorSpawnPose.TryDesktopRay(world, out var eye, out _, out _) ? eye
            : world.LocalUser?.Root?.HeadPosition ?? point + float3.Backward;

    private void Report(string? refused)
    {
        if (refused != null)
            Notice(refused);
    }

    // slot a card in the summoning hand refers to (a slot grabbed off its inspector row)
    // another users things count like any here, the gate lets the owner or a user with their consent through and
    // refusals come back as a notice -xlinka
    private Slot? HeldSlot(ContextMenuContext? context)
    {
        if (context?.Grabber is not { IsDestroyed: false } grabber)
            return null;
        foreach (var grabbed in grabber.GrabbedObjects)
        {
            var slot = (grabbed as Component)?.Slot;
            var card = slot?.GetComponent<ReferenceGrip>() ?? slot?.GetComponentInChildren<ReferenceGrip>();
            if (card is { IsDestroyed: false } && card.Target.Target is Slot { IsDestroyed: false } target && !IsOutOfBounds(target))
                return target;
        }
        return null;
    }

    private void PopulateSlotCardActions(ContextMenuPage page, Slot held, ScriptGraphNode? pointed)
    {
        string name = CardName(held);
        var going = SelectedGroups();
        if (going.Count == 0 && ScriptGraphEditing.GraphsUnder(held).AnyPacked)
        {
            AddUnpack(page, held);
            return;
        }
        if (going.Count == 0 && pointed != null)
            going.Add(pointed);
        if (going.Count > 0)
        {
            page.AddItem(new ContextMenuItem
            {
                Label = PackIntoLabel(name),
                Group = ContextMenuGroup.Held,
                IconPath = "package",
                Colour = RingColour.PackInto,
                FillColor = ArmFill,
                Hint = RingHints.PackInto.Resolve(),
                OnPressed = _ =>
                {
                    string? error = ScriptGraphEditing.PackInto(going, held);
                    if (error == null)
                        ClearSelection();
                    Report(error);
                },
            });
        }
        else
        {
            page.AddItem(new ContextMenuItem
            {
                Label = PackIntoLabel(name),
                Group = ContextMenuGroup.Held,
                IconPath = "package",
                Colour = RingColour.PackInto,
                FillColor = ItemFill,
                OnPressed = _ => Notice(SelectFirst.Resolve()),
            });
        }
    }

    // one node per board, a material board has no node group for the packer to go by
    private List<ScriptGraphNode> SelectedGroups()
    {
        var going = new List<ScriptGraphNode>();
        var groups = new HashSet<NodeBoard>();
        foreach (var node in SelectedNodes())
        {
            if (node.Board is { } board && groups.Add(board))
                going.Add(node);
        }
        return going;
    }

    private static string PackIntoLabel(string name) => Localization.LocaleText.Keyed("Loom.Tool.PackInto", "Pack into {0}", name).Resolve();

    // FIELDS
    // what a card in the summoning hand stands for, a value or reference field gripped off its inspector row or a
    // slot or component which gets a Reference
    private static IWorldElement? HeldMember(ContextMenuContext? context)
    {
        if (context?.Grabber is not { IsDestroyed: false } grabber)
            return null;
        foreach (var grabbed in grabber.GrabbedObjects)
        {
            var slot = (grabbed as Component)?.Slot;
            var card = slot?.GetComponent<ReferenceGrip>() ?? slot?.GetComponentInChildren<ReferenceGrip>();
            if (card is { IsDestroyed: false } && string.IsNullOrEmpty(card.Method.Value) && card.Target.Target is { IsDestroyed: false } target
                && ScriptFieldNodes.Offers(target).Count > 0)
                return target;
        }
        return null;
    }

    // a card pulled off a method row, the component and the method it presses
    private static (Component Component, string Method)? HeldCall(ContextMenuContext? context)
    {
        if (context?.Grabber is not { IsDestroyed: false } grabber)
            return null;
        foreach (var grabbed in grabber.GrabbedObjects)
        {
            var slot = (grabbed as Component)?.Slot;
            var card = slot?.GetComponent<ReferenceGrip>() ?? slot?.GetComponentInChildren<ReferenceGrip>();
            if (ScriptFieldNodes.CallOf(card) is { } call)
                return call;
        }
        return null;
    }

    // a card pulled off a list rows dot, the whole list
    private static Networking.Sync.ISyncList? HeldList(ContextMenuContext? context)
    {
        if (context?.Grabber is not { IsDestroyed: false } grabber)
            return null;
        foreach (var grabbed in grabber.GrabbedObjects)
        {
            var slot = (grabbed as Component)?.Slot;
            var card = slot?.GetComponent<ReferenceGrip>() ?? slot?.GetComponentInChildren<ReferenceGrip>();
            // a shader array or matrix row stands for its entries
            if (card is { IsDestroyed: false } && string.IsNullOrEmpty(card.Method.Value) && ScriptFieldNodes.ListOf(card.Target.Target) is { } list
                && ScriptFieldNodes.ListOffers(list as IWorldElement).Count > 0)
                return list;
        }
        return null;
    }

    public void PopulateCallActions(ContextMenuPage page, Component component, string method, Action? picked = null)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = ScriptFieldNodes.CallLabel(method),
            Hint = RingHints.NodeCall.Resolve(),
            Group = ContextMenuGroup.Held,
            IconPath = "media-play",
            Colour = RingColour.NodeCall,
            FillColor = ActiveFill,
            OnPressed = _ =>
            {
                picked?.Invoke();
                SpawnCallNode(component, method);
            },
        });
    }

    // a Call Method where menu picks go, joining the last graph when it lands there like a field node -xlinka
    public ScriptGraphNode? SpawnCallNode(Component component, string method)
    {
        var world = World;
        if (world == null)
            return null;
        if (EditingBlocked || SpawnBlocked)
        {
            Notice(NoBuilding.Resolve());
            return null;
        }
        var point = PlacementPoint();
        var facing = Viewer(world, point);
        var near = SpaceNear(point);
        ScriptGraphNode? node = null;
        string? error = null;
        if (!Guarded(() => node = ScriptFieldNodes.SpawnCall(world, component, method, point, facing, near, out error, UserSize, PlacementTurn(world, point))) || node == null)
        {
            Notice(error ?? NotAdded.Resolve());
            return null;
        }
        _lastSpace = node.Board;
        return node;
    }

    public void PopulateFieldActions(ContextMenuPage page, IWorldElement member, Action? picked = null)
    {
        foreach (var kind in ScriptFieldNodes.Offers(member))
        {
            var chosen = kind;
            page.AddItem(new ContextMenuItem
            {
                Label = ScriptFieldNodes.Label(chosen),
                Hint = FieldLook(chosen).Hint.Resolve(),
                Group = ContextMenuGroup.Held,
                IconPath = FieldLook(chosen).Icon,
                Colour = FieldLook(chosen).Colour,
                FillColor = chosen == ScriptFieldNodeKind.Drive ? ArmFill : ActiveFill,
                OnPressed = _ =>
                {
                    picked?.Invoke();
                    SpawnFieldNode(member, chosen);
                },
            });
        }
    }

    private static (string? Icon, int Colour, Localization.LocaleText Hint) FieldLook(ScriptFieldNodeKind kind) => kind switch
    {
        ScriptFieldNodeKind.Drive => ("forward", RingColour.NodeDrive, RingHints.NodeDrive),
        ScriptFieldNodeKind.Write => ("edit-widgets", RingColour.NodeWrite, RingHints.NodeWrite),
        ScriptFieldNodeKind.Read => ("eye", RingColour.NodeRead, RingHints.NodeRead),
        _ => ("pin", RingColour.NodeReference, RingHints.NodeReference),
    };

    private static (string? Icon, int Colour, Localization.LocaleText Hint) ListLook(ScriptListNodeKind kind) => kind switch
    {
        ScriptListNodeKind.Write => ("edit-widgets", RingColour.ListWrite, RingHints.ListWrite),
        ScriptListNodeKind.Read => ("eye", RingColour.ListRead, RingHints.ListRead),
        ScriptListNodeKind.Add => ("plus", RingColour.ListAdd, RingHints.ListAdd),
        ScriptListNodeKind.InsertAt => ("plus", RingColour.ListInsert, RingHints.ListInsert),
        ScriptListNodeKind.SetAt => ("edit-widgets", RingColour.ListSet, RingHints.ListSet),
        ScriptListNodeKind.RemoveAt => ("minus", RingColour.ListRemoveAt, RingHints.ListRemoveAt),
        ScriptListNodeKind.Remove => ("minus", RingColour.ListRemove, RingHints.ListRemove),
        ScriptListNodeKind.RemoveAll => ("minus", RingColour.ListRemoveAll, RingHints.ListRemoveAll),
        ScriptListNodeKind.Clear => ("close", RingColour.ListClear, RingHints.ListClear),
        ScriptListNodeKind.GetAt => ("eye", RingColour.ListGet, RingHints.ListGet),
        ScriptListNodeKind.IndexOf => ("inspect", RingColour.ListIndex, RingHints.ListIndex),
        ScriptListNodeKind.Contains => ("inspect", RingColour.ListContains, RingHints.ListContains),
        ScriptListNodeKind.Count => (null, RingColour.ListCount, RingHints.ListCount),
        ScriptListNodeKind.IsEmpty => (null, RingColour.ListEmpty, RingHints.ListEmpty),
        _ => ("pin", RingColour.NodeReference, RingHints.NodeReference),
    };

    // field node where menu picks go, into the last graph if it lands there, else its own group that joins a
    // graph once wired in -xlinka
    public ScriptGraphNode? SpawnFieldNode(IWorldElement member, ScriptFieldNodeKind kind)
    {
        var world = World;
        if (world == null)
            return null;
        if (EditingBlocked || SpawnBlocked)
        {
            Notice(NoBuilding.Resolve());
            return null;
        }
        var point = PlacementPoint();
        var facing = Viewer(world, point);
        var near = SpaceNear(point);
        ScriptGraphNode? node = null;
        string? error = null;
        if (!Guarded(() => node = ScriptFieldNodes.Spawn(world, member, kind, point, facing, near, out error, UserSize, PlacementTurn(world, point))) || node == null)
        {
            Notice(error ?? NotAdded.Resolve());
            return null;
        }
        _lastSpace = node.Board;
        if (member is ILinkable { IsDriven: true } driven)
        {
            // a face part's claim showing in the field steps aside for the new drive
            if (kind == ScriptFieldNodeKind.Drive && driven.ActiveLink is not IYieldingLink)
                Notice(DrivenAlready.Resolve());
            else if (kind == ScriptFieldNodeKind.Write)
                Notice(WriteDriven.Resolve());
        }
        return node;
    }

    // Write List and Read List on the ring, the entry nodes on two topic pages so the ring stays readable
    public void PopulateListActions(ContextMenuPage page, Networking.Sync.ISyncList list, Action? picked = null)
    {
        ContextMenuPage? change = null, lookUp = null;
        foreach (var kind in ScriptFieldNodes.ListOffers(list as IWorldElement))
        {
            var chosen = kind;
            var item = new ContextMenuItem
            {
                Label = ScriptFieldNodes.ListLabel(chosen),
                Hint = ListLook(chosen).Hint.Resolve(),
                Group = ContextMenuGroup.Held,
                IconPath = ListLook(chosen).Icon,
                Colour = ListLook(chosen).Colour,
                FillColor = ActiveFill,
                OnPressed = _ =>
                {
                    picked?.Invoke();
                    SpawnListNode(list, chosen);
                },
            };
            if (ScriptFieldNodes.ListChanges(chosen))
                (change ??= new ContextMenuPage(ScriptFieldNodes.ListChangeLabel)).AddItem(item);
            else if (ScriptFieldNodes.ListLooksUp(chosen))
                (lookUp ??= new ContextMenuPage(ScriptFieldNodes.ListLookUpLabel)).AddItem(item);
            else
                page.AddItem(item);
        }
        if (change != null)
            page.AddItem(new ContextMenuItem { Label = ScriptFieldNodes.ListChangeLabel, Hint = RingHints.ListChange.Resolve(), Group = ContextMenuGroup.Held, IconPath = "edit-widgets", Colour = RingColour.ListChange, FillColor = ItemFill, SubPage = change });
        if (lookUp != null)
            page.AddItem(new ContextMenuItem { Label = ScriptFieldNodes.ListLookUpLabel, Hint = RingHints.ListLookUp.Resolve(), Group = ContextMenuGroup.Held, IconPath = "inspect", Colour = RingColour.ListLookUp, FillColor = ItemFill, SubPage = lookUp });
    }

    public ScriptGraphNode? SpawnListNode(Networking.Sync.ISyncList list, ScriptListNodeKind kind)
    {
        var world = World;
        if (world == null)
            return null;
        if (EditingBlocked || SpawnBlocked)
        {
            Notice(NoBuilding.Resolve());
            return null;
        }
        var point = PlacementPoint();
        var facing = Viewer(world, point);
        var near = SpaceNear(point);
        ScriptGraphNode? node = null;
        string? error = null;
        if (!Guarded(() => node = ScriptFieldNodes.SpawnList(world, list, kind, point, facing, near, out error, UserSize, PlacementTurn(world, point))) || node == null)
        {
            Notice(error ?? NotAdded.Resolve());
            return null;
        }
        _lastSpace = node.Board;
        return node;
    }

    private NodeBoard? SpaceNear(float3 point)
    {
        float reach = FieldNodeReach * UserSize;
        if (CurrentSpace is { Kind: GraphKind.Script } current && NearCards(current, point, reach))
            return current;
        if (World == null)
            return null;
        ScriptNodeGroups.AllBoards(World, _spaces);
        NodeBoard? best = null;
        float nearest = float.MaxValue;
        foreach (var space in _spaces)
        {
            if (space.IsDestroyed || !space.IsShown || space.Kind != GraphKind.Script)
                continue;
            foreach (var node in space.NodeList)
            {
                if (!OnCardOf(space, node, point, reach))
                    continue;
                float distance = float3.DistanceSquared(node.Slot.GlobalPosition, point);
                if (distance < nearest)
                {
                    nearest = distance;
                    best = space;
                }
            }
        }
        return best;
    }

    private static string CardName(Slot slot)
    {
        var name = slot.Name.Value?.Trim();
        if (string.IsNullOrEmpty(name))
            return "slot";
        return name.Length > 22 ? name[..21] + "..." : name;
    }

    // SELECTION
    // with nothing in hand Pack into is only here to explain how it works
    private void PopulateSelectionActions(ContextMenuPage page, bool holdingCard)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = ClearSelectionLabel.Resolve(),
            IconPath = "close",
            Colour = RingColour.ClearSelection,
            FillColor = ItemFill,
            OnPressed = _ => ClearSelection(),
        });
        page.AddItem(new ContextMenuItem
        {
            Destructive = true,
            Label = DeleteSelected.Resolve(),
            IconPath = "trash",
            FillColor = ClearFill,
            OnPressed = _ =>
            {
                var nodes = SelectedNodes();
                ClearSelection();
                string? error = null;
                if (Guarded(() => ScriptGraphEditing.DeleteNodes(nodes, out error)) && error != null)
                    Notice(error);
            },
        });
        if (holdingCard || SelectedGroups().Count == 0)
            return;
        page.AddItem(new ContextMenuItem
        {
            Label = PackIntoHint.Resolve(),
            IconPath = "package",
            Colour = RingColour.PackInto,
            FillColor = ItemFill,
            OnPressed = _ => Notice(HoldCardFirst.Resolve()),
        });
    }

    private List<ScriptGraphNode> SelectedNodes()
    {
        PruneSelection();
        var nodes = new List<ScriptGraphNode>();
        foreach (var node in Selected)
        {
            if (node != null)
                nodes.Add(node);
        }
        return nodes;
    }

    // drops selected nodes that are gone, deleted, parked or in a graph packed away or closed
    private void PruneSelection()
    {
        for (int i = Selected.Count - 1; i >= 0; i--)
        {
            if (Selected[i] is { IsDestroyed: false, IsShown: true })
                continue;
            int at = i;
            Guarded(() => Selected.RemoveAt(at));
        }
    }

    public void ClearSelection()
    {
        if (!IsDestroyed && Selected.Count > 0)
            Guarded(() => Selected.Clear());
    }

    // adds the node's whole wired set, or removes it if the node was already selected
    private void ToggleSet(ScriptGraphNode node)
    {
        PruneSelection();
        var set = new HashSet<ScriptGraphNode>(ScriptGraphEditing.ConnectedSet(node));
        if (Selected.Contains(node))
        {
            Guarded(() =>
            {
                for (int i = Selected.Count - 1; i >= 0; i--)
                {
                    if (Selected[i] is { } each && set.Contains(each))
                        Selected.RemoveAt(i);
                }
            });
            return;
        }
        var had = new HashSet<ScriptGraphNode>(SelectedNodes());
        Guarded(() =>
        {
            foreach (var each in set)
            {
                if (had.Add(each))
                    Selected.Add(each);
            }
        });
    }

    private void BeginHold(ScriptGraphNode node)
    {
        EndHold();
        _holding = node;
        _holdStart = World?.Time.TotalTime ?? 0.0;
        _holdSelects = !Selected.Contains(node);
        _holdSet = new HashSet<ScriptGraphNode>(ScriptGraphEditing.ConnectedSet(node));
        _holdDone = false;
    }

    private void EndHold()
    {
        _holding = null;
        _holdSet = null;
        _holdDone = false;
        ShowHold(null, 0f);
    }

    private void ShowHold(HashSet<ScriptGraphNode>? set, float progress)
    {
        if (World != null)
            ScriptNodeSelection.Of(World)?.SetHold(this, set, _holdSelects, progress);
    }

    // grabbing a selected node takes every other selected node too, in place, so the selection moves as one
    public override IEnumerable<IGrabbable>? GrabCompanions(Grabber grabber, IGrabbable grabbed)
    {
        if ((grabbed as Component)?.Slot?.GetComponent<ScriptGraphNode>() is not { } node || !Selected.Contains(node))
            return null;
        var companions = new List<IGrabbable>();
        foreach (var other in SelectedNodes())
        {
            if (!ReferenceEquals(other, node) && other.Slot.GetComponent<Grabbable>() is { IsDestroyed: false, IsGrabbed: false } grab
                && grab.Enabled.Value)
                companions.Add(grab);
        }
        return companions;
    }

    private ScriptCardHandle? HandleUnderLaser()
    {
        var laser = ActiveTool?.Laser;
        if (laser?.CurrentTarget is not Canvas canvas)
            return null;
        // the element the beam presses, not the topmost rect, a port's label sits over its hit area
        return canvas.TryHitTest(laser.RayOrigin, laser.RayDirection, out var hit) && hit.Interactable is Component pressed
            ? ScriptCardHandle.Find(pressed.Slot)
            : null;
    }

    private ScriptGraphNode? NodeUnderLaser()
    {
        for (var slot = ActiveTool?.Laser?.CurrentHitSlot; slot != null; slot = slot.Parent)
        {
            if (slot.GetComponent<ScriptGraphNode>() is { IsDestroyed: false } node)
                return node;
        }
        return null;
    }

    // header drag slides the node in its own card plane, so a node in front of its graph or turned keeps its depth and rotation
    private void BeginMove(ScriptGraphNode node)
    {
        var slot = node.Slot;
        _moveStart = slot.LocalPosition.Value;
        _moveNormal = slot.LocalRotation.Value * float3.Forward;
        _grabOffset = RayOnPlane(slot.Parent, _moveStart, _moveNormal, out var local) ? local - _moveStart : float3.Zero;
    }

    // laser crossing on the node's card plane, world space
    private bool RayOnCard(ScriptGraphNode node, out float3 point)
    {
        point = default;
        var laser = ActiveTool?.Laser;
        if (laser == null || node.Slot is not { } slot)
            return false;
        return RayMeets(laser, slot.GlobalPosition, slot.GlobalRotation * float3.Forward, out point);
    }

    private static bool RayMeets(InteractionBeam laser, in float3 point, in float3 normal, out float3 hit)
    {
        hit = default;
        float across = float3.Dot(laser.RayDirection, normal);
        if (MathF.Abs(across) < 1e-5f)
            return false;
        float t = float3.Dot(point - laser.RayOrigin, normal) / across;
        if (t < 0f)
            return false;
        hit = laser.RayOrigin + laser.RayDirection * t;
        return true;
    }

    // laser crossing on the plane (point, normal), both in the slot's space
    private bool RayOnPlane(Slot? space, float3 point, float3 normal, out float3 local)
    {
        local = default;
        var laser = ActiveTool?.Laser;
        if (laser == null || space == null)
            return false;
        var origin = space.GlobalPointToLocal(laser.RayOrigin);
        var direction = space.GlobalDirectionToLocal(laser.RayDirection);
        float across = float3.Dot(direction, normal);
        if (MathF.Abs(across) < 1e-5f)
            return false;
        float t = float3.Dot(point - origin, normal) / across;
        if (t < 0f)
            return false;
        local = origin + direction * t;
        return true;
    }

    private void ShowPreview()
    {
        var from = _wireFrom;
        var space = from?.Node?.Board;
        var view = space?.View;
        if (from?.Node == null || space == null || view == null || !view.TryPortPoint(from.Node, from.Kind, from.Port, out var portPoint))
            return;
        // pulled onto a port in reach, else the port the pointer is on, else the pointer's crossing on the source
        // card's plane
        // a pointer on a port takes it, otherwise it's pulled by how near its ray passes a port, so depth and
        // rotation don't change the pull
        bool onCard = RayOnCard(from.Node, out var end);
        bool byHand = Engine.Current?.InputInterface?.IsVRActive == true;
        float3? pulled = byHand ? (onCard ? Snap(space, end) : null) : SnapAlong(space);
        var port = PortUnderLaser(from);
        if (port != null && !byHand)
        {
            ShowSnapMark(space, null);
            end = port.Value;
        }
        else if (pulled is { } snapped)
            end = snapped;
        else if (port is { } under)
            end = under;
        else if (!onCard)
            return;

        var frame = space.Frame!;
        if (_previewSlot == null || _previewSlot.IsDestroyed || !ReferenceEquals(_previewSlot.Parent, frame))
        {
            if (_previewSlot is { IsDestroyed: false })
                _previewSlot.Destroy();
            _previewSlot = frame.AddLocalSlot("Wire preview");
            _preview = _previewSlot.AttachComponent<ScriptWireMesh>();
            ScriptGraphView.DrawPipe(_previewSlot, _preview);
        }
        _previewSlot.ActiveSelf.Value = true;

        var start = frame.GlobalPointToLocal(portPoint);
        var finish = frame.GlobalPointToLocal(end);
        var way = frame.GlobalDirectionToLocal(from.Node.Slot.GlobalRotation * float3.Right);
        var tint = from.Kind is ScriptCardHandleKind.FlowInput or ScriptCardHandleKind.FlowOutput
            ? ScriptEditorStyle.Flow
            : from.Kind == ScriptCardHandleKind.Variable ? DashTheme.Warning : ScriptEditorStyle.Type(PortType(from));
        bool leavesRight = from.Kind is ScriptCardHandleKind.DataOutput or ScriptCardHandleKind.FlowOutput;
        float width = MathF.Abs(from.Node.Slot.GlobalScale.x) / MathF.Max(1e-6f, MathF.Abs(frame.GlobalScale.x));
        _preview!.SetWires(new[] { leavesRight
            ? new ScriptWireCurve(start, finish, tint, tint, Width: width, Size: width, FromWay: way, ToWay: way)
            : new ScriptWireCurve(finish, start, tint, tint, Width: width, Size: width, FromWay: way, ToWay: way) });
    }

    // drag from a Material Output well = line from the well to the beam end, on release the surface under the beam
    // gets the graphs material same as the material tools Ray mode
    private void ShowPoint()
    {
        var from = _pointFrom;
        var space = from?.Node?.ShaderSpace;
        var view = space?.View;
        if (from?.Node == null || space == null || view == null || !view.TryPortPoint(from.Node, from.Kind, from.Port, out var wellPoint))
            return;
        float3 end;
        if (TryGetAim(out var aim) && aim.HitSlot != null)
            end = aim.Point;
        else if (ActiveTool?.Laser is { } laser)
            end = laser.RayOrigin + laser.RayDirection * 1.5f;
        else
            return;
        if (_previewSlot == null || _previewSlot.IsDestroyed || !ReferenceEquals(_previewSlot.Parent, space.Slot))
        {
            if (_previewSlot is { IsDestroyed: false })
                _previewSlot.Destroy();
            _previewSlot = space.Slot.AddLocalSlot("Wire preview");
            _preview = _previewSlot.AttachComponent<ScriptWireMesh>();
            ScriptGraphView.DrawPipe(_previewSlot, _preview);
        }
        _previewSlot.ActiveSelf.Value = true;
        var tint = DashTheme.Accent;
        _preview!.SetWires(new[] { new ScriptWireCurve(space.Slot.GlobalPointToLocal(wellPoint), space.Slot.GlobalPointToLocal(end), tint, tint) });
    }

    private void PaintPointed(ScriptCardHandle from)
    {
        if (from.Node is not { IsDestroyed: false } node || !TryGetAim(out var aim) || aim.HitSlot is not { IsDestroyed: false } hit)
            return;
        if (hit.GetComponentInParents<ScriptGraphNode>() != null || hit.GetComponentInParents<ScriptGraphSpace>() != null)
            return;
        int painted = 0;
        Localization.LocaleText message = default;
        Guarded(() => painted = ShaderGraphOutput.ApplyAt(node, hit, aim.Point, out message));
        ShaderOutputWell.Say(node, message, painted == 0);
        Notice(message.Resolve());
    }

    private void HidePreview()
    {
        if (_previewSlot is { IsDestroyed: false })
            _previewSlot.ActiveSelf.Value = false;
    }

    // wire attach point of the port under the pointer, only on another node
    private float3? PortUnderLaser(ScriptCardHandle from)
    {
        if (HandleUnderLaser() is not { IsPort: true, Node: { IsDestroyed: false } node } handle || ReferenceEquals(node, from.Node))
            return null;
        return node.Board?.View is { } view && view.TryPortPoint(node, handle.Kind, handle.Port, out var point) ? point : null;
    }

    // SNAPPING
    // small ports are a bastard to land on by hand at arms length or with a pointer at a distance. a pointer right on
    // a port still takes that one
    private void BeginSnap(ScriptCardHandle from)
    {
        EndSnap();
        _snap = ScriptPortSnap.Begin(from, SnapReach * UserSize);
    }

    // point a loose end gets pulled to, null when no fitting port is in reach. world space
    private float3? Snap(NodeBoard space, float3 end)
    {
        if (_snap?.Pull(end) is not { } port)
        {
            ShowSnapMark(space, null);
            return null;
        }
        ShowSnapMark(space, space.Frame!.GlobalPointToLocal(port));
        return port;
    }

    private float3? SnapAlong(NodeBoard space)
    {
        if (ActiveTool?.Laser is not { } laser || _snap?.PullAlong(laser.RayOrigin, laser.RayDirection.Normalized) is not { } port)
        {
            ShowSnapMark(space, null);
            return null;
        }
        ShowSnapMark(space, space.Frame!.GlobalPointToLocal(port));
        return port;
    }

    private void EndSnap()
    {
        _snap?.Dispose();
        _snap = null;
        if (_snapMarkSlot is { IsDestroyed: false } mark && mark.ActiveSelf.Value)
            mark.ActiveSelf.Value = false;
    }

    private void ShowSnapMark(NodeBoard space, float3? at)
    {
        if (at == null)
        {
            if (_snapMarkSlot is { IsDestroyed: false } hidden && hidden.ActiveSelf.Value)
                hidden.ActiveSelf.Value = false;
            return;
        }
        if (_snapMarkSlot == null || _snapMarkSlot.IsDestroyed || !ReferenceEquals(_snapMarkSlot.Parent, space.Frame))
        {
            if (_snapMarkSlot is { IsDestroyed: false } old)
                old.Destroy();
            _snapMarkSlot = space.Frame!.AddLocalSlot("Snap mark");
            _snapMark = _snapMarkSlot.AttachComponent<ScriptPulseMesh>();
            ScriptGraphView.Draw(_snapMarkSlot, _snapMark);
        }
        _snapMarkSlot.ActiveSelf.Value = true;
        _snapMark!.SetBeads(new[] { (at.Value, ScriptWireMesh.Radius * 3.5f, ScriptEditorStyle.Snap) });
    }

    // CUTTING
    private float3 Eye(InteractionBeam laser) => World?.LocalUser?.Root?.HeadPosition ?? laser.RayOrigin;

    private void UpdateCut()
    {
        if (_cutByHand)
        {
            // user space changed mid-cut, nothing to measure from
            if (!ReferenceEquals(UserSpace, _cutSpace) || _cutSpace is not { IsDestroyed: false } space)
            {
                CancelCut();
                return;
            }
            _cutFrom = space.LocalPointToGlobal(_cutFromLocal);
            _cutTo = Tip;
        }
        else
        {
            var laser = ActiveTool?.Laser;
            if (laser == null || !RayMeets(laser, _cutFrom, _cutFacing, out var point))
                return;
            _cutTo = point;
        }
        if (!_cutting)
        {
            if ((_cutTo - _cutFrom).Length / UserSize < CutStartDistance)
                return;
            _cutting = true;
            _lastEmptyPress = double.NegativeInfinity;
        }
        FindCut();
        ShowCutLine();
    }

    // every wire the swipe crosses from the eye's view, on every board in reach
    private void FindCut()
    {
        _cutWires.Clear();
        var laser = ActiveTool?.Laser;
        if (laser == null)
            return;
        var eye = Eye(laser);
        ScriptNodeGroups.AllBoards(World, _spaces);
        foreach (var space in _spaces)
        {
            if (space.IsDestroyed || space.View is not { } view)
                continue;
            _crossing.Clear();
            if (space.IsShown)
            {
                if (_cutByHand)
                    view.WiresTouching(_cutFrom, _cutTo, CutReach * UserSize, _crossing);
                else
                    view.WiresCrossing(eye, _cutFrom, _cutTo, GraphReach, _crossing);
                // a pointer's swipe begun on a wire starts on it, which no crossing sees
                if (!_cutByHand && _cutOnWire is { } on && ReferenceEquals(on.Space, space) && !_crossing.Contains(on.Hit.Key))
                    _crossing.Add(on.Hit.Key);
            }
            if (_crossing.Count > 0)
            {
                _cutWires.AddRange(_crossing);
                view.SetCutMarks(_crossing);
                _marked.Add(space);
            }
            else if (_marked.Remove(space))
            {
                view.SetCutMarks(null);
            }
        }
    }

    private bool FinishCut()
    {
        bool cutting = _cutting;
        bool byHand = _cutByHand;
        var onWire = _cutOnWire;
        if (cutting)
            FindCut();
        var wires = new List<ScriptWireKey>(_cutWires);
        CancelCut();
        _cutWires.Clear();
        if (!cutting)
        {
            // relays are a script's, a material's wire is only there to read and cut
            if (onWire is { Space.Kind: GraphKind.Script } clicked)
                Branch(clicked.Space, clicked.Hit);
            else if (!byHand && _readyType != null)
                TapEmpty();
            return true;
        }
        if (World is { } world && wires.Count > 0)
        {
            string? error = null;
            Guarded(() => ScriptGraphEditing.CutWires(world, wires, out error));
            if (error != null)
                Notice(error);
        }
        return true;
    }

    // a wire clicked by hand gets a relay at the beam point, left there to be picked up
    private void Branch(NodeBoard space, ScriptWireHit hit)
    {
        if (space.IsDestroyed || space.Frame is not { } frame)
            return;
        string? error = null;
        ScriptGraphNode? relay = null;
        if (!Guarded(() => relay = ScriptGraphEditing.InsertRelay(hit.Key, frame.LocalPointToGlobal(hit.Point), out error)))
        {
            Notice(MayNotChange.Resolve());
            return;
        }
        if (relay == null)
            Notice(error ?? NoRelay.Resolve());
        else
            _lastSpace = relay.Board;
    }

    private void CancelCut()
    {
        foreach (var marked in _marked)
        {
            if (!marked.IsDestroyed)
                marked.View?.SetCutMarks(null);
        }
        _marked.Clear();
        _cutArmed = false;
        _cutting = false;
        _cutByHand = false;
        _cutSpace = null;
        _cutOnWire = null;
        if (_cutSlot is { IsDestroyed: false } slot && slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = false;
    }

    private void ShowCutLine()
    {
        if (World?.Scripts.Groups.Frame is not { } frame)
            return;
        if (_cutSlot == null || _cutSlot.IsDestroyed)
        {
            _cutSlot = frame.AddLocalSlot("Cut line");
            _cutLine = _cutSlot.AttachComponent<ScriptWireMesh>();
            ScriptGraphView.Draw(_cutSlot, _cutLine);
        }
        _cutSlot.ActiveSelf.Value = true;
        _cutLine!.SetWires(new[] { new ScriptWireCurve(_cutFrom, _cutTo, ScriptEditorStyle.Cut, ScriptEditorStyle.Cut, Straight: true, Width: UserSize) });
    }

    // beam point near a card with nothing pressable under it, nearest first, within reach
    private bool CardsUnderRay(out float3 point)
    {
        point = default;
        var laser = ActiveTool?.Laser;
        if (laser == null || World == null)
            return false;
        float best = GraphReach;
        bool found = false;
        ScriptNodeGroups.AllBoards(World, _spaces);
        foreach (var space in _spaces)
        {
            if (space.IsDestroyed || !space.IsShown)
                continue;
            foreach (var node in space.NodeList)
            {
                if (!RayOnCard(node, out var hit))
                    continue;
                float distance = (hit - laser.RayOrigin).Length;
                if (distance > best || !OnCardOf(space, node, hit, GraphMargin))
                    continue;
                best = distance;
                point = hit;
                found = true;
            }
        }
        return found;
    }

    private ScriptGraphNode? CardUnderRay()
    {
        var laser = ActiveTool?.Laser;
        if (laser == null || World == null)
            return null;
        float best = GraphReach;
        ScriptGraphNode? found = null;
        ScriptNodeGroups.AllBoards(World, _spaces);
        foreach (var space in _spaces)
        {
            if (space.IsDestroyed || !space.IsShown)
                continue;
            foreach (var node in space.NodeList)
            {
                if (!RayOnCard(node, out var hit))
                    continue;
                float distance = (hit - laser.RayOrigin).Length;
                if (distance < best && OnCardOf(space, node, hit, 0f))
                {
                    best = distance;
                    found = node;
                }
            }
        }
        return found;
    }

    private static bool NearCards(NodeBoard space, float3 point, float reach)
    {
        foreach (var node in space.NodeList)
        {
            if (OnCardOf(space, node, point, reach))
                return true;
        }
        return false;
    }

    // within reach metres of the card, any card orientation
    private static bool OnCardOf(NodeBoard space, ScriptGraphNode node, float3 point, float reach)
    {
        var slot = node.Slot;
        if (node.IsDestroyed || slot == null)
            return false;
        float margin = slot.GlobalScaleToLocal(reach);
        var at = slot.GlobalPointToLocal(point);
        var layout = space.View?.CardOf(node)?.Layout ?? ScriptCardLayout.For(node, 0);
        float width = layout.Width * ScriptEditorStyle.CardScale;
        float height = layout.Height * ScriptEditorStyle.CardScale;
        return MathF.Abs(at.z) <= margin && at.x >= -margin && at.x <= width + margin && at.y <= margin && at.y >= -height - margin;
    }

    private static ScriptType? PortType(ScriptCardHandle handle)
    {
        var overload = handle.Node?.Overload;
        if (overload == null)
            return null;
        if (handle.Kind == ScriptCardHandleKind.DataInput)
        {
            int index = overload.InputIndex(handle.Port);
            return index >= 0 ? overload.Inputs[index].Type : null;
        }
        int output = overload.OutputIndex(handle.Port);
        return output >= 0 ? overload.Outputs[output].Type : null;
    }

    private void ShowReady(bool show)
    {
        var world = World;
        if (world == null)
            return;
        if (!show)
        {
            if (_readySlot is { IsDestroyed: false } hidden && hidden.ActiveSelf.Value)
                hidden.ActiveSelf.Value = false;
            return;
        }
        if (_readySlot == null || _readySlot.IsDestroyed)
        {
            _readySlot = world.RootSlot.AddLocalSlot("Script tool ready node");
            _readyLabel = MakeLabel(world, _readySlot, DashTheme.Text);
        }
        if (!_readySlot.ActiveSelf.Value)
            _readySlot.ActiveSelf.Value = true;
        string name = GraphLanguage.For(_readyKind).Registry.TryGetDefinition(_readyType!, out var definition)
            ? definition.Path[(definition.Path.LastIndexOf('/') + 1)..]
            : _readyType!;
        string text = _readySignature == null ? name : $"{name} ({_readySignature})";
        if (_readyLabel!.Text.Value != text)
            _readyLabel.Text.Value = text;
        Face(_readySlot, Tip + new float3(0f, 0.035f, 0f));
    }

    private void Notice(string text)
    {
        LumoraLogger.Debug($"Script Node Tool: {text}");
        var world = World;
        var laser = ActiveTool?.Laser;
        if (world == null || laser == null)
            return;

        if (_noticeSlot == null || _noticeSlot.IsDestroyed)
        {
            _noticeSlot = world.RootSlot.AddLocalSlot("Script tool notice");
            _notice = MakeLabel(world, _noticeSlot, DashTheme.Warning);
        }
        var at = laser.HasAimPoint ? laser.AimPoint : laser.RayOrigin + laser.RayDirection * 0.5f;
        Face(_noticeSlot, at + new float3(0f, 0.04f, 0f));
        _noticeSlot.ActiveSelf.Value = true;
        _notice!.Text.Value = text;
        _noticeUntil = world.Time.TotalTime + NoticeSeconds;
    }

    private static TextRenderer MakeLabel(World world, Slot slot, color tint)
    {
        var label = slot.AttachComponent<TextRenderer>();
        var font = slot.AddSlot("Font").AttachComponent<FontProvider>();
        font.URL.Value = ImportPanel.ResolveFontUrl(world) ?? DashTheme.FontRegular;
        label.Font.Target = font;
        label.Size.Value = 0.018f;
        label.Color.Value = tint;
        label.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        label.OutlineThickness.Value = 2f;
        label.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 1f);
        return label;
    }

    private void Face(Slot slot, float3 at)
    {
        slot.GlobalPosition = at;
        var head = World?.LocalUser?.Root?.HeadPosition;
        if (head == null)
            return;
        var toward = head.Value - at;
        toward.y = 0f;
        if (toward.LengthSquared > 1e-6f)
            slot.GlobalRotation = floatQ.LookRotation(toward.Normalized, float3.Up).Inverse;
    }
}
