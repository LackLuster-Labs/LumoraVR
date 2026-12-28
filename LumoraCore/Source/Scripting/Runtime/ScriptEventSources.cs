// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Physics;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal sealed class ScriptEventSources
{
    public const double TriggerSeconds = 0.05;

    private readonly ScriptGroupRuntime _runtime;
    private readonly List<Action> _undo = new();
    private readonly Dictionary<Slot, List<ScriptEventEntry>> _heard = new();
    private readonly List<Trigger> _triggers = new();
    private readonly List<SyncedWatch> _synced = new();
    private readonly Dictionary<IField, ulong> _fieldFrame = new();
    private readonly List<Slot> _hits = new();
    private readonly List<User> _people = new();
    private double _nextTriggers;

    // current contacts per watched slot with the frame each began, for On Collision Stay
    private readonly List<ContactStays> _stays = new();
    private readonly List<Slot> _stayScratch = new();

    private sealed class ContactStays
    {
        public Slot Slot = null!;
        public List<ScriptEventEntry> Entries = null!;
        public readonly Dictionary<Slot, ulong> Touching = new();
    }

    // pending text per field, a key burst fires once with the last text
    private readonly Dictionary<Slot, EditText> _editWaiting = new();

    private sealed class EditText
    {
        public string Text = string.Empty;
    }

    private readonly Dictionary<Slot, Dictionary<User, ulong>> _hovering = new();
    private readonly List<User> _goneScratch = new();

    private readonly List<ScriptEventEntry> _footsteps = new();
    private Action<Components.Avatar.AvatarIK, Components.Avatar.AvatarFootstep>? _onFootstep;

    // spawns, saves, scoped variables and stream chat
    private readonly ScriptWorldEventSources _world;

    private readonly ScriptPersonContacts _persons;

    private readonly List<(InteractionBeam Laser, Action<IInteractionTarget?> Changed, Action<IInteractionTarget, float3> Activated)> _beams = new();
    private readonly Dictionary<Slot, HashSet<InteractionBeam>> _beamsOver = new();
    private double _nextBeamLook = double.NegativeInfinity;

    private sealed class Trigger
    {
        public Slot Slot = null!;
        public readonly List<ScriptEventEntry> Entries = new();
        public HashSet<Slot> Inside = new();
    }

    private sealed class SyncedWatch
    {
        public Slot Slot = null!;
        public readonly List<ScriptEventEntry> Entries = new();
        public Dictionary<string, (string Type, string Value)> Seen = new(StringComparer.Ordinal);
        public Dictionary<string, (string Type, string Value)> Now = new(StringComparer.Ordinal);
    }

    public ScriptEventSources(ScriptGroupRuntime runtime)
    {
        _runtime = runtime;
        _world = new ScriptWorldEventSources(runtime);
        _persons = new ScriptPersonContacts(runtime);
    }

    public void Subscribe(IEnumerable<ScriptEventEntry> events, Func<ScriptEventEntry, object?> sourceOf)
    {
        Unsubscribe();
        var grabs = new Dictionary<Slot, List<ScriptEventEntry>>();
        var fields = new Dictionary<IField, List<ScriptEventEntry>>();
        var deletes = new Dictionary<Slot, List<ScriptEventEntry>>();
        var collisions = new Dictionary<Slot, List<ScriptEventEntry>>();
        var seats = new Dictionary<Slot, List<ScriptEventEntry>>();
        var tools = new Dictionary<Slot, List<ScriptEventEntry>>();
        var beams = new HashSet<Slot>();
        foreach (var entry in events)
        {
            var type = entry.PayloadType;
            var source = sourceOf(entry);
            if (EventListeners.TryListen(_runtime, entry, source, _undo))
                continue;
            if (type == typeof(GrabStarted) || type == typeof(GrabEnded))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    Add(grabs, slot, entry);
            }
            else if (type == typeof(FieldChanged))
            {
                if (source is IField field && !field.IsDestroyed)
                    Add(fields, field, entry);
            }
            else if (type == typeof(SlotDestroyed))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    Add(deletes, slot, entry);
            }
            else if (type == typeof(HoverStarted) || type == typeof(HoverEnded) || type == typeof(BeamClicked) || type == typeof(HoverStaying)
                || type == typeof(EditStarted) || type == typeof(TextEdited) || type == typeof(EditEnded) || type == typeof(TextSubmitted)
                || type == typeof(DropReceived) || type == typeof(ToolPressed) || type == typeof(ToolReleased))
            {
                if (source is Slot { IsDestroyed: false } slot)
                {
                    Add(_heard, slot, entry);
                    if (IsBeamEvent(type))
                        beams.Add(slot);
                }
            }
            else if (type == typeof(ButtonPressed))
            {
                // bound or on the scripts own slot, presses come through Button.Broadcast and
                // ScriptGroupRuntime.EnqueuePress keyed by slot
                // so a button added late works with no extra hookup
            }
            else if (IsPressStep(entry))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    Add(_heard, slot, entry);
            }
            else if (type == typeof(TriggerEntered) || type == typeof(TriggerExited) || type == typeof(TriggerStaying))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    AddTrigger(slot, entry);
            }
            else if (type == typeof(CollisionEntered) || type == typeof(CollisionExited) || type == typeof(CollisionStaying))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    Add(collisions, slot, entry);
            }
            else if (type == typeof(ToolEquipped) || type == typeof(ToolUnequipped))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    Add(tools, slot, entry);
            }
            else if (type == typeof(Footstep))
            {
                _footsteps.Add(entry);
            }
            else if (type == typeof(SyncedChanged))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    AddSynced(slot, entry);
            }
            else if (type == typeof(SeatTaken) || type == typeof(SeatLeft))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    Add(seats, slot, entry);
            }
            else if (type == typeof(PersonEntered) || type == typeof(PersonStaying) || type == typeof(PersonExited))
            {
                if (source is Slot { IsDestroyed: false } slot)
                    _persons.Add(slot, entry);
            }
            else
            {
                _world.Add(entry, source);
            }
        }
        _world.Start();
        // the beam stops on what a graph hears it on, triggers and all
        foreach (var slot in beams)
            _undo.Add(BeamListener.Listen(slot));
        foreach (var (slot, entries) in grabs)
            Follow<Grabbable>(slot, entries, WatchGrab);
        foreach (var (field, entries) in fields)
            WatchField(field, entries);
        foreach (var (slot, entries) in deletes)
            WatchDelete(slot, entries);
        foreach (var (slot, entries) in collisions)
            WatchCollisions(slot, entries);
        foreach (var (slot, entries) in seats)
            Follow<Components.Avatar.Seat>(slot, entries, WatchSeat);
        foreach (var (slot, entries) in tools)
            Follow<ToolItem>(slot, entries, WatchTool);
        if (_footsteps.Count > 0)
        {
            _onFootstep = HeardFootstep;
            Components.Avatar.AvatarIK.Footstep += _onFootstep;
        }
        ListenHere();
    }

    public void Unsubscribe()
    {
        foreach (var undo in _undo)
            undo();
        _undo.Clear();
        _heard.Clear();
        _triggers.Clear();
        _synced.Clear();
        _fieldFrame.Clear();
        _stays.Clear();
        _editWaiting.Clear();
        _hovering.Clear();
        if (_onFootstep != null)
            Components.Avatar.AvatarIK.Footstep -= _onFootstep;
        _onFootstep = null;
        _footsteps.Clear();
        _world.Stop();
        _persons.Clear();
        foreach (var (laser, changed, activated) in _beams)
        {
            laser.TargetChanged -= changed;
            laser.Activated -= activated;
        }
        _beams.Clear();
        _beamsOver.Clear();
        _nextBeamLook = double.NegativeInfinity;
    }

    private static bool IsBeamEvent(Type type)
        => type == typeof(BeamClicked) || type == typeof(HoverStarted) || type == typeof(HoverEnded) || type == typeof(HoverStaying);

    internal static bool IsPressStep(ScriptEventEntry entry)
        => entry.PayloadType == typeof(PressBegan) || entry.PayloadType == typeof(PressHeld) || entry.PayloadType == typeof(PressEnded);

    // press point in the element's layout space, and normalized across its rect
    internal static (float2 Local, float2 Normalized) PointsOn(PointerElement element, in UIInteractionContext context)
    {
        var local = context.PointIn(element.Slot);
        var rect = element.RectTransform?.ArrangedRect ?? default;
        var size = rect.Size;
        var from = local - rect.Min;
        return (local, new float2(size.x != 0f ? from.x / size.x : 0f, size.y != 0f ? from.y / size.y : 0f));
    }

    // a button can switch itself off on press to hand the drag down, so only refuse hidden or non-interactable
    // an ending never gets refused while the button is there -xlinka
    private void HeardPressStep(User? user, Slot source, ScriptSourceKind kind, float3 point, float2 local, float2 normalized)
    {
        if (!_heard.TryGetValue(source, out var entries) || source.IsDestroyed)
            return;
        if (source.GetComponent<Button>() is not { IsDestroyed: false } button
            || (kind != ScriptSourceKind.PressEnd && (!button.Interactable.Value || !source.IsActive)))
            return;
        if (source.World?.DataModelPermissions?.AllowsDomain(user, DataModelPermissionDomain.Touch) == false)
            return;
        foreach (var entry in entries)
        {
            var node = entry.NodeId;
            var type = entry.PayloadType;
            if (kind == ScriptSourceKind.PressBegin && type == typeof(PressBegan))
                _runtime.Enqueue(runner => runner.Raise(node, new PressBegan(user, point, local, normalized)));
            else if (kind == ScriptSourceKind.PressHold && type == typeof(PressHeld))
                _runtime.Enqueue(runner => runner.Raise(node, new PressHeld(user, point, local, normalized)));
            else if (kind == ScriptSourceKind.PressEnd && type == typeof(PressEnded))
                _runtime.Enqueue(runner => runner.Raise(node, new PressEnded(user, point, local, normalized)));
        }
    }

    // set while a relayed event is heard so its runs go in as relayed
    private bool _relayed;

    // someone else's own graph hearing what the local user did to that person's own thing, only that person's machine
    // can change it so it goes there like a press. a tool they made is in the local user's hand by then -xlinka
    private bool SendsToWearer(User? user, Slot source, ScriptSourceKind kind)
    {
        if (!Lumora.Warden.PermissionEngine.OwnContent || _relayed || user == null || !ReferenceEquals(user, source.World?.LocalUser)
            || ScriptEventRules.WearerOf(_runtime.Group) is not { } wearer || ReferenceEquals(wearer, user))
            return false;
        if (kind is ScriptSourceKind.ToolPrimaryDown or ScriptSourceKind.ToolPrimaryUp or ScriptSourceKind.ToolSecondaryDown
            or ScriptSourceKind.ToolSecondaryUp)
            return wearer.HoldsByte(source.ReferenceID.GetUserByte());
        return ReferenceEquals(WornPress.WearerOf(source), wearer);
    }

    // another user's doing on the local user's own thing, sent from the doer's machine, same checks as a local one
    internal void HeardWorn(User presser, Slot source, ScriptSourceKind kind, float3 point, string? text, Slot? other)
    {
        if (!_heard.ContainsKey(source))
            return;
        if (text != null && source.GetComponent<TextInput>() is { } field && field.MaxLength.Value is > 0 and var most && text.Length > most)
            text = text[..most];
        _relayed = true;
        try
        {
            Heard(presser, source, kind, point, text, other);
        }
        finally
        {
            _relayed = false;
        }
    }

    private void Fire<T>(string node, T payload) where T : struct
    {
        bool relayed = _relayed;
        _runtime.Enqueue(runner => relayed ? runner.RaiseWorn(node, payload) : runner.Raise(node, payload));
    }

    private void Heard(User? user, Slot source, ScriptSourceKind kind, float3 point)
    {
        if (!_heard.TryGetValue(source, out var entries))
            return;
        if (SendsToWearer(user, source, kind))
        {
            WornPress.SendHeard(source, kind, point, null, null);
            return;
        }
        if (kind == ScriptSourceKind.Click
            && source.World?.DataModelPermissions?.AllowsDomain(user, DataModelPermissionDomain.Touch) == false)
            return;
        if (kind is ScriptSourceKind.HoverEnter or ScriptSourceKind.HoverExit && entries.Exists(entry => entry.PayloadType == typeof(HoverStaying)))
            TrackHover(user, source, kind);
        foreach (var entry in entries)
        {
            var node = entry.NodeId;
            var type = entry.PayloadType;
            if (kind == ScriptSourceKind.HoverEnter && type == typeof(HoverStarted))
                Fire(node, new HoverStarted(user));
            else if (kind == ScriptSourceKind.HoverExit && type == typeof(HoverEnded))
                Fire(node, new HoverEnded(user));
            else if (kind == ScriptSourceKind.Click && type == typeof(BeamClicked))
                Fire(node, new BeamClicked(user, point));
        }
    }

    private void Heard(User? user, Slot source, ScriptSourceKind kind, float3 point, string? text, Slot? other)
    {
        if (kind < ScriptSourceKind.EditStart)
        {
            Heard(user, source, kind, point);
            return;
        }
        if (!_heard.TryGetValue(source, out var entries))
            return;
        if (SendsToWearer(user, source, kind))
        {
            WornPress.SendHeard(source, kind, point, text, other);
            return;
        }
        var permissions = source.World?.DataModelPermissions;
        bool typing = kind is ScriptSourceKind.EditStart or ScriptSourceKind.EditChange or ScriptSourceKind.EditEnd or ScriptSourceKind.EditSubmit;
        bool pressing = kind is ScriptSourceKind.ToolPrimaryDown or ScriptSourceKind.ToolPrimaryUp
            or ScriptSourceKind.ToolSecondaryDown or ScriptSourceKind.ToolSecondaryUp;
        // a field being destroyed has left its slot by the time it ends its edit
        if (typing && ((kind != ScriptSourceKind.EditEnd && source.GetComponent<TextInput>() == null)
                || permissions?.AllowsDomain(user, DataModelPermissionDomain.Touch) == false))
            return;
        if (pressing && (source.GetComponent<ScriptedTool>() is not { ActiveTool: HandTool { IsDestroyed: false } hand }
                || !ReferenceEquals(hand.Slot?.ActiveUser, user)
                || permissions?.AllowsDomain(user, DataModelPermissionDomain.ToolUse) == false))
            return;
        if (kind == ScriptSourceKind.Received && (source.GetComponent<DropSurface>() == null || other is not { IsDestroyed: false }
                || ScriptHands.GrabbableAt(other) is not { Droppable: true }))
            return;
        string said = text ?? string.Empty;
        EditText? edit = null;
        if (kind == ScriptSourceKind.EditChange)
        {
            if (_editWaiting.TryGetValue(source, out var waiting))
            {
                waiting.Text = said;
                return;
            }
            if (!entries.Exists(entry => entry.PayloadType == typeof(TextEdited)))
                return;
            edit = new EditText { Text = said };
            _editWaiting[source] = edit;
        }
        bool secondary = kind is ScriptSourceKind.ToolSecondaryDown or ScriptSourceKind.ToolSecondaryUp;
        foreach (var entry in entries)
        {
            var node = entry.NodeId;
            var type = entry.PayloadType;
            if (kind == ScriptSourceKind.EditStart && type == typeof(EditStarted))
                Fire(node, new EditStarted(user));
            else if (kind == ScriptSourceKind.EditChange && type == typeof(TextEdited) && edit != null)
            {
                var heard = edit;
                bool relayed = _relayed;
                _runtime.Enqueue(runner =>
                {
                    if (_editWaiting.TryGetValue(source, out var waiting) && ReferenceEquals(waiting, heard))
                        _editWaiting.Remove(source);
                    return relayed ? runner.RaiseWorn(node, new TextEdited(user, heard.Text)) : runner.Raise(node, new TextEdited(user, heard.Text));
                });
            }
            else if (kind == ScriptSourceKind.EditEnd && type == typeof(EditEnded))
                Fire(node, new EditEnded(user, said));
            else if (kind == ScriptSourceKind.EditSubmit && type == typeof(TextSubmitted))
                Fire(node, new TextSubmitted(user, said));
            else if (kind == ScriptSourceKind.Received && type == typeof(DropReceived))
                Fire(node, new DropReceived(other, user));
            else if (kind is ScriptSourceKind.ToolPrimaryDown or ScriptSourceKind.ToolSecondaryDown && type == typeof(ToolPressed))
                Fire(node, new ToolPressed(user, secondary));
            else if (kind is ScriptSourceKind.ToolPrimaryUp or ScriptSourceKind.ToolSecondaryUp && type == typeof(ToolReleased))
                Fire(node, new ToolReleased(user, secondary));
        }
    }

    public void PollTriggers(double now)
    {
        _persons.Poll(now);
        if (_triggers.Count == 0 || now < _nextTriggers)
            return;
        _nextTriggers = now + TriggerSeconds;
        var physics = _runtime.Group.World?.Physics;
        if (physics == null)
            return;
        foreach (var watch in _triggers)
        {
            var slot = watch.Slot;
            if (slot.IsDestroyed)
                continue;
            // a switched off object holds nothing, same as a disabled collider, so everything inside exits
            var inside = new HashSet<Slot>();
            foreach (var collider in slot.GetComponents<Collider>())
            {
                if (!collider.Enabled.Value || !slot.IsActive)
                    continue;
                Overlap(physics, collider, _hits, _people);
                foreach (var hit in _hits)
                {
                    if (hit is { IsDestroyed: false } && !ReferenceEquals(hit, slot) && !hit.IsDescendantOf(slot)
                        && !ScriptReads.IsWornPart(hit))
                        inside.Add(hit);
                }
                foreach (var user in _people)
                {
                    var body = ScriptReads.RootOf(user)?.Slot;
                    if (body is { IsDestroyed: false } && !OwnParts.IsUnder(slot, body))
                        inside.Add(body);
                }
            }
            foreach (var hit in inside)
            {
                if (!watch.Inside.Contains(hit))
                {
                    var user = ScriptReads.BodyOf(hit);
                    Raise(watch.Entries, typeof(TriggerEntered), node => runner => runner.Raise(node, new TriggerEntered(hit, user)));
                }
            }
            foreach (var old in watch.Inside)
            {
                if (!inside.Contains(old))
                {
                    var user = ScriptReads.BodyOf(old);
                    Raise(watch.Entries, typeof(TriggerExited), node => runner => runner.Raise(node, new TriggerExited(old, user)));
                }
            }
            foreach (var hit in inside)
            {
                if (watch.Inside.Contains(hit))
                {
                    var user = ScriptReads.BodyOf(hit);
                    Raise(watch.Entries, typeof(TriggerStaying), node => runner => runner.Raise(node, new TriggerStaying(hit, user)));
                }
            }
            watch.Inside = inside;
        }
    }

    public void PollSynced()
    {
        foreach (var watch in _synced)
        {
            ScriptObjectState.ReadAll(watch.Slot, watch.Now);
            foreach (var (name, now) in watch.Now)
            {
                if (!watch.Seen.TryGetValue(name, out var seen) || seen != now)
                    RaiseSynced(watch.Entries, name);
            }
            foreach (var name in watch.Seen.Keys)
            {
                if (!watch.Now.ContainsKey(name))
                    RaiseSynced(watch.Entries, name);
            }
            (watch.Seen, watch.Now) = (watch.Now, watch.Seen);
        }
    }

    public void PollWorld() => _world.Poll();

    private void RaiseSynced(List<ScriptEventEntry> entries, string name)
        => Raise(entries, typeof(SyncedChanged), node => runner => runner.Raise(node, new SyncedChanged(name)));

    private void AddSynced(Slot slot, ScriptEventEntry entry)
    {
        var watch = _synced.Find(w => ReferenceEquals(w.Slot, slot));
        if (watch == null)
        {
            watch = new SyncedWatch { Slot = slot };
            ScriptObjectState.ReadAll(slot, watch.Seen);
            _synced.Add(watch);
        }
        watch.Entries.Add(entry);
    }

    private static void Overlap(WorldPhysics physics, Collider collider, List<Slot> into, List<User> people)
    {
        physics.OverlapEntering(collider, into);
        physics.OverlapPeople(collider, people);
    }

    // physics hook contacts for the watched slot, from either side. two moving bodies that meet both report it
    // so contact begins on the first report and ends on the last -xlinka
    private void WatchCollisions(Slot slot, List<ScriptEventEntry> entries)
    {
        var physics = slot.World?.Physics;
        if (physics == null)
            return;
        ContactStays? stays = null;
        if (entries.Exists(entry => entry.PayloadType == typeof(CollisionStaying)))
        {
            stays = new ContactStays { Slot = slot, Entries = entries };
            _stays.Add(stays);
        }
        var reports = new Dictionary<Slot, int>();
        var stop = physics.WatchContacts(slot,
            contact =>
            {
                if (contact.Other is { } other)
                {
                    reports.TryGetValue(other, out int count);
                    reports[other] = count + 1;
                    if (count > 0)
                        return;
                }
                var user = ScriptReads.BodyOf(contact.Other);
                if (stays != null && contact.Other != null)
                    stays.Touching[contact.Other] = slot.World?.Time.UpdateIndex ?? 0;
                Raise(entries, typeof(CollisionEntered), node => runner => runner.Raise(node,
                    new CollisionEntered(contact.Other, user, contact.Point, contact.Normal, contact.Impulse)));
            },
            contact =>
            {
                // a touch begun before the watch never fired begin, so its end doesn't fire either
                if (contact.Other is { } other)
                {
                    if (!reports.TryGetValue(other, out int count))
                        return;
                    if (count > 1)
                    {
                        reports[other] = count - 1;
                        return;
                    }
                    reports.Remove(other);
                }
                var user = ScriptReads.BodyOf(contact.Other);
                if (stays != null && contact.Other != null)
                    stays.Touching.Remove(contact.Other);
                Raise(entries, typeof(CollisionExited), node => runner => runner.Raise(node, new CollisionExited(contact.Other, user)));
            });
        _undo.Add(stop);
    }

    public void PollStays()
    {
        ulong frame = _runtime.Group.World?.Time.UpdateIndex ?? 0;
        PollHovers(frame);
        foreach (var stays in _stays)
        {
            _stayScratch.Clear();
            foreach (var (other, began) in stays.Touching)
            {
                if (other.IsDestroyed)
                    _stayScratch.Add(other);
                else if (began < frame)
                {
                    var user = ScriptReads.BodyOf(other);
                    var touching = other;
                    Raise(stays.Entries, typeof(CollisionStaying), node => runner => runner.Raise(node, new CollisionStaying(touching, user)));
                }
            }
            foreach (var gone in _stayScratch)
                stays.Touching.Remove(gone);
        }
    }

    private void PollHovers(ulong frame)
    {
        if (_hovering.Count == 0)
            return;
        foreach (var (slot, people) in _hovering)
        {
            if (slot.IsDestroyed || !_heard.TryGetValue(slot, out var entries))
                continue;
            _goneScratch.Clear();
            foreach (var (user, began) in people)
            {
                if (user.IsDestroyed)
                    _goneScratch.Add(user);
                else if (began < frame)
                {
                    var who = user;
                    // only a relayed hover tracks anyone but the local user
                    if (ReferenceEquals(who, _runtime.Group.World?.LocalUser))
                        Raise(entries, typeof(HoverStaying), node => runner => runner.Raise(node, new HoverStaying(who)));
                    else
                        Raise(entries, typeof(HoverStaying), node => runner => runner.RaiseWorn(node, new HoverStaying(who)));
                }
            }
            foreach (var gone in _goneScratch)
                people.Remove(gone);
        }
    }

    // which users have a laser on each watched object and since what frame, for On Hover Stay
    private void TrackHover(User? user, Slot source, ScriptSourceKind kind)
    {
        if (user == null)
            return;
        if (!_hovering.TryGetValue(source, out var people))
        {
            if (kind != ScriptSourceKind.HoverEnter)
                return;
            people = new Dictionary<User, ulong>();
            _hovering[source] = people;
        }
        if (kind == ScriptSourceKind.HoverEnter)
            people[user] = _runtime.Group.World?.Time.UpdateIndex ?? 0;
        else
            people.Remove(user);
    }

    private void HeardFootstep(Components.Avatar.AvatarIK ik, Components.Avatar.AvatarFootstep step)
    {
        var world = _runtime.Group.World;
        if (ik == null || world == null || !ReferenceEquals(ik.World, world) || ik.UserRoot.Target is not { IsDestroyed: false } root)
            return;
        var user = root.ActiveUser;
        if (user == null || user.IsDestroyed)
            return;
        Slot? ground = null;
        var exclude = new List<Slot>(1) { root.Slot };
        var up = root.PersonUp;
        if (world.Physics.Raycast(step.Position + up * 0.1f, -up, exclude, 0.35f) is { } hit
            && ScriptReads.Visible(_runtime.Runner.Context, hit.Slot))
            ground = hit.Slot;
        var footstep = new Footstep(user, step.Side, step.Position, step.Rotation, step.Speed, step.Landing, ground);
        foreach (var entry in _footsteps)
        {
            var node = entry.NodeId;
            _runtime.Enqueue(runner => runner.Raise(node, footstep));
        }
    }

    // the component behind a sourced event can turn up after the script starts, like its own On Start attaching it
    // watches one at a time, the slots first, so nothing fires twice. the next takes over once that ones gone
    private void Follow<T>(Slot slot, List<ScriptEventEntry> entries, Action<T, List<ScriptEventEntry>> watch) where T : Component
    {
        T? watched = null;
        void Look()
        {
            if (watched is { IsDestroyed: false } || slot.GetComponent<T>() is not { IsDestroyed: false } part)
                return;
            watched = part;
            watch(part, entries);
        }
        Look();
        Action<Slot, Component> arrived = (_, component) =>
        {
            if (component is T)
                Look();
        };
        slot.OnComponentAdded += arrived;
        _undo.Add(() => slot.OnComponentAdded -= arrived);
    }

    private void WatchTool(ToolItem item, List<ScriptEventEntry> entries)
    {
        var held = item.OverrideActiveTool.Target;
        ReferenceEvent<Tool> changed = reference =>
        {
            if (reference.IsInInitPhase)
                return;
            var now = reference.Target;
            if (ReferenceEquals(now, held))
                return;
            if (held != null)
            {
                var from = held.IsDestroyed ? null : held.Slot?.ActiveUser;
                var side = held.IsDestroyed ? Chirality.None : held.Side.Value;
                Raise(entries, typeof(ToolUnequipped), node => runner => runner.Raise(node, new ToolUnequipped(from, side)));
            }
            if (now != null)
            {
                var by = now.Slot?.ActiveUser;
                var side = now.Side.Value;
                Raise(entries, typeof(ToolEquipped), node => runner => runner.Raise(node, new ToolEquipped(by, side)));
            }
            held = now;
        };
        item.OverrideActiveTool.OnTargetChange += changed;
        _undo.Add(() => item.OverrideActiveTool.OnTargetChange -= changed);
    }

    // a guests grab comes in as a replicated change applied while the ref reads as loading, of course, so only the
    // init phase is skipped
    // comparing with the last holder drops repeats -xlinka
    private void WatchGrab(Grabbable grab, List<ScriptEventEntry> entries)
    {
        var held = grab.Grabber;
        ReferenceEvent<Grabber> changed = reference =>
        {
            if (reference.IsInInitPhase)
                return;
            var now = reference.Target;
            if (ReferenceEquals(now, held))
                return;
            if (held != null)
            {
                var from = held.OwningUser;
                Raise(entries, typeof(GrabEnded), node => runner => runner.Raise(node, new GrabEnded(from)));
            }
            if (now != null)
            {
                var by = now.OwningUser;
                Raise(entries, typeof(GrabStarted), node => runner => runner.Raise(node, new GrabStarted(by)));
            }
            held = now;
        };
        grab.GrabberRef.OnTargetChange += changed;
        _undo.Add(() => grab.GrabberRef.OnTargetChange -= changed);
    }

    // hosts seat holder is the one value every machine shares. moved off a user = left, onto a user = took, a direct
    // swap fires both
    private void WatchSeat(Components.Avatar.Seat seat, List<ScriptEventEntry> entries)
    {
        var ruled = seat.Occupant.Target;
        ReferenceEvent<User> changed = reference =>
        {
            if (reference.IsInInitPhase)
                return;
            var now = reference.Target;
            if (ReferenceEquals(now, ruled))
                return;
            if (ruled != null)
            {
                var left = ruled;
                Raise(entries, typeof(SeatLeft), node => runner => runner.Raise(node, new SeatLeft(left)));
            }
            if (now != null)
            {
                var took = now;
                Raise(entries, typeof(SeatTaken), node => runner => runner.Raise(node, new SeatTaken(took)));
            }
            ruled = now;
        };
        seat.Occupant.OnTargetChange += changed;
        _undo.Add(() => seat.Occupant.OnTargetChange -= changed);
    }

    // fires once a frame at most, however many writes
    private void WatchField(IField field, List<ScriptEventEntry> entries)
    {
        Action<IChangeable> changed = _ =>
        {
            ulong frame = _runtime.Group.World?.Time.UpdateIndex ?? 0;
            if (_fieldFrame.TryGetValue(field, out ulong last) && last == frame)
                return;
            _fieldFrame[field] = frame;
            // report a writer only while decoding remote changes because local fields may retain an older writer - xlinka
            var by = field is ConflictingSyncElement { IsLoading: true } member ? member.DecodingWriter : null;
            Raise(entries, typeof(FieldChanged), node => runner => runner.Raise(node, new FieldChanged(by)));
        };
        field.Changed += changed;
        _undo.Add(() => field.Changed -= changed);
    }

    // destroyed or parked for undo both count as deleted. once restored it can fire again
    private void WatchDelete(Slot slot, List<ScriptEventEntry> entries)
    {
        bool gone = false;
        void Gone()
        {
            if (gone)
                return;
            gone = true;
            var name = slot.Name.Value ?? string.Empty;
            Raise(entries, typeof(SlotDestroyed), node => runner => runner.Raise(node, new SlotDestroyed(name)));
        }
        Action<Slot> destroyed = _ => Gone();
        ReferenceEvent<Slot> moved = reference =>
        {
            if (reference.IsInInitPhase)
                return;
            var graveyard = UndoGraveyard.Find(slot.World);
            if (graveyard != null && ReferenceEquals(reference.Target, graveyard))
                Gone();
            else
                gone = false;
        };
        slot.OnPrepareDestroy += destroyed;
        slot.ParentSlotRef.OnTargetChange += moved;
        _undo.Add(() =>
        {
            slot.OnPrepareDestroy -= destroyed;
            slot.ParentSlotRef.OnTargetChange -= moved;
        });
    }

    private void ListenHere()
    {
        foreach (var (slot, entries) in _heard)
        {
            if (entries.Exists(IsPressStep))
                Follow<Button>(slot, entries, (button, _) => ListenToSteps(slot, button));
        }
        foreach (var slot in _heard.Keys)
            ListenToParts(slot);
    }

    private void ListenToSteps(Slot slot, Button button)
    {
        void Step(ScriptSourceKind kind, in UIInteractionContext context)
        {
            var (local, normalized) = PointsOn(button, in context);
            HeardPressStep(context.Actor ?? slot.World?.LocalUser, slot, kind, context.WorldPoint, local, normalized);
        }
        Action<UIInteractionContext> began = context => Step(ScriptSourceKind.PressBegin, in context);
        Action<UIInteractionContext> held = context => Step(ScriptSourceKind.PressHold, in context);
        Action<UIInteractionContext> ended = context => Step(ScriptSourceKind.PressEnd, in context);
        button.Pressed += began;
        button.Dragged += held;
        button.Released += ended;
        _undo.Add(() =>
        {
            button.Pressed -= began;
            button.Dragged -= held;
            button.Released -= ended;
        });
    }

    private void ListenToParts(Slot slot)
    {
        foreach (var part in slot.Components)
            ListenToPart(slot, part);
        Action<Slot, Component> arrived = (_, part) => ListenToPart(slot, part);
        slot.OnComponentAdded += arrived;
        _undo.Add(() => slot.OnComponentAdded -= arrived);
    }

    private void ListenToPart(Slot slot, Component part)
    {
        var local = slot.World?.LocalUser;
        switch (part)
        {
            case TextInput field:
                Action<TextInput> started = _ => Heard(local, slot, ScriptSourceKind.EditStart, float3.Zero, string.Empty, null);
                Action<TextInput, string> changed = (_, text) => Heard(local, slot, ScriptSourceKind.EditChange, float3.Zero, text, null);
                Action<TextInput, string> ended = (_, text) => Heard(local, slot, ScriptSourceKind.EditEnd, float3.Zero, text, null);
                Action<TextInput, string> submitted = (_, text) => Heard(local, slot, ScriptSourceKind.EditSubmit, float3.Zero, text, null);
                field.EditingStarted += started;
                field.EditingChanged += changed;
                field.FocusLost += ended;
                field.EditingFinished += submitted;
                _undo.Add(() =>
                {
                    field.EditingStarted -= started;
                    field.EditingChanged -= changed;
                    field.FocusLost -= ended;
                    field.EditingFinished -= submitted;
                });
                break;
            case DropSurface surface:
                Action<IGrabbable, Grabber> received = (grabbable, grabber) =>
                    Heard(grabber?.OwningUser ?? local, slot, ScriptSourceKind.Received, float3.Zero, null, (grabbable as Component)?.Slot);
                surface.Received += received;
                _undo.Add(() => surface.Received -= received);
                break;
            case ScriptedTool tool:
                Action<ScriptedTool, bool, bool> pressed = (_, secondary, down) => Heard(local, slot,
                    secondary ? (down ? ScriptSourceKind.ToolSecondaryDown : ScriptSourceKind.ToolSecondaryUp)
                        : (down ? ScriptSourceKind.ToolPrimaryDown : ScriptSourceKind.ToolPrimaryUp),
                    float3.Zero, null, null);
                tool.Pressed += pressed;
                _undo.Add(() => tool.Pressed -= pressed);
                break;
        }
    }

    private int _beamsSearchedAt = -1;
    private Slot? _beamsUnder;

    public void FollowBeams(double now)
    {
        if (_heard.Count == 0 || now < _nextBeamLook)
            return;
        _nextBeamLook = now + 1.0;
        for (int i = _beams.Count - 1; i >= 0; i--)
        {
            if (!_beams[i].Laser.IsDestroyed)
                continue;
            foreach (var over in _beamsOver.Values)
                over.Remove(_beams[i].Laser);
            _beams.RemoveAt(i);
        }
        var root = _runtime.Group.World?.LocalUser?.Root?.Slot;
        if (root == null || root.IsDestroyed)
            return;
        int structure = Slot.StructureEpoch;
        if (structure == _beamsSearchedAt && ReferenceEquals(root, _beamsUnder))
            return;
        _beamsSearchedAt = structure;
        _beamsUnder = root;
        foreach (var laser in OwnParts.Components<InteractionBeam>(root))
        {
            if (_beams.Exists(beam => ReferenceEquals(beam.Laser, laser)))
                continue;
            var beam = laser;
            Action<IInteractionTarget?> changed = target => Hovered(beam, target);
            Action<IInteractionTarget, float3> activated = (target, point) =>
            {
                foreach (var slot in _heard.Keys)
                {
                    if (Covers(slot, target))
                        Heard(slot.World?.LocalUser, slot, ScriptSourceKind.Click, point);
                }
            };
            laser.TargetChanged += changed;
            laser.Activated += activated;
            _beams.Add((laser, changed, activated));
        }
    }

    private void Hovered(InteractionBeam laser, IInteractionTarget? target)
    {
        foreach (var slot in _heard.Keys)
        {
            if (!_beamsOver.TryGetValue(slot, out var over))
            {
                over = new HashSet<InteractionBeam>();
                _beamsOver[slot] = over;
            }
            bool before = over.Count > 0;
            if (Covers(slot, target))
                over.Add(laser);
            else
                over.Remove(laser);
            bool after = over.Count > 0;
            if (after != before)
                Heard(slot.World?.LocalUser, slot, after ? ScriptSourceKind.HoverEnter : ScriptSourceKind.HoverExit, float3.Zero);
        }
    }

    private static bool Covers(Slot slot, IInteractionTarget? target)
        => target switch { Component { Slot: { } part } => part, BeamListener heard => heard.Slot, _ => null } is { } hit
            && !slot.IsDestroyed && (ReferenceEquals(hit, slot) || hit.IsDescendantOf(slot));

    private void AddTrigger(Slot slot, ScriptEventEntry entry)
    {
        var watch = _triggers.Find(t => ReferenceEquals(t.Slot, slot));
        if (watch == null)
        {
            watch = new Trigger { Slot = slot };
            _triggers.Add(watch);
        }
        watch.Entries.Add(entry);
    }

    private void Raise(List<ScriptEventEntry> entries, Type payload, Func<string, Func<ScriptRunner, ScriptCallResult>> call)
    {
        foreach (var entry in entries)
        {
            if (entry.PayloadType == payload)
                _runtime.Enqueue(call(entry.NodeId));
        }
    }

    private static void Add<TKey>(Dictionary<TKey, List<ScriptEventEntry>> map, TKey key, ScriptEventEntry entry) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<ScriptEventEntry>();
            map[key] = list;
        }
        list.Add(entry);
    }
}
