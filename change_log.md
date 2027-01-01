# Change Log

## Unreleased — VR hand & laser calibration offsets

Two new setting blocks under Settings → Controls → VR Controllers: **Hand offset** and
**Laser offset**. Each has an enable toggle and location (±100 mm) and rotation (±90°)
sliders. Hand offset moves the avatar hand relative to the tracked hand/controller.
Laser offset then fine-tunes the beam on top of that. Turning a block off applies no
offset and keeps its values. Both blocks save on this machine and survive restarts.

Hierarchy after this change:

```
Controller slot (raw tracked pose)
└─ OffsetMiddleMan (hand offset slot, identity while off)
   ├─ Hand slot
   ├─ HandTool slot: Grabber, Tool Holder, Laser
   ├─ Touch Probes
   └─ BodyNode socket slot (controller model)
```

### Design notes

**1. The hand offset sits on OffsetMiddleMan, and also on the wrist pose.**
The hand slot's transform is solved from the wrist pose every frame, so an offset placed
on any ancestor of the hand slot is divided back out and the hand does not move. The
wrist pose itself therefore carries the offset. Everything else under the controller
inherits the same offset once through OffsetMiddleMan. Putting the offset on the
controller slot was avoided because the laser would then receive it twice: once by
inheritance and once at its anchor. Putting the middleman above the controller was also
avoided: it would move the streamed controller pose itself, and every rig would need
restructuring to insert it.

**2. The laser anchor applies only the laser offset.**
The beam gets the hand offset by inheritance through OffsetMiddleMan. The anchor adds
only the laser offset. Applying both at the anchor on top of inheritance turned a 5°
hand pitch into a 10° beam pitch. The dash laser follows the same rule through its own
middleman and the published tip pose.

**3. Rotation offsets are applied in the device's own frame.**
Multiplying the offset after the device rotation (`rotation * offset`) keeps the offset
hand and beam rigidly attached to the physical controller, so they pitch about the
wrist's real hinge. Multiplying before it (`offset * rotation`) applied yaw around the
room's up axis instead, which swung the pitch hinge sideways by the yaw amount and
leaked yaw into roll when pitched.

**4. Location offsets are device-local, with axes permuted to match the device frame.**
Device-local means the offset turns with the hand: an up offset stays up along the hand
when the hand rolls sideways. The device frame is not aligned with the slider axes
(its −Z points toward the fingers and +Y toward the thumb, `HandDevice.cs:204`), so the
slider vector is permuted before use: right hand `(y, x, −z)`, left hand `(−y, x, −z)`.
Writing the slider numbers into the local transform verbatim put sideways down and up
sideways. The permuted mapping was checked in a simulation harness with level, rolled
and pitched presets for both hands before shipping.

**5. Right-hand mirroring is built into that permutation.**
At a neutral pose, a positive sideways slider moves the left hand toward the user's
right and the right hand toward the user's left, and up/forward behave the same on both
sides. There is no separate negation step; the per-side permutation handles it. Yaw and
roll rotation offsets are likewise sign-mirrored for the right hand.

**6. Slider commit timing.**
A: write on every drag tick. Rejected: the offset would fight the user's aim mid-drag
and spam settings changes. B (shipped): `applyOnRelease` — the drag only previews the
value; the setting is written once on release (`SettingsSliderTemplate` pending-value
path). Typed entry still commits immediately.

**7. Greyed-out sliders while the toggle is off.**
A: leave the sliders live. Rejected on UX grounds. B (shipped): captured slider rows get
`Interactable = toggle` each poll tick (following the existing tooltip-delay gating
precedent). No entry rebuild is needed: the items already live in `_entries`, and the
per-tick `RefreshValues()` rebind re-reads `Interactable` on the same item instances
(bar disabled, typed entry locked, label/value greyed).

**8. Replication of the middleman.**
Silent writes (`SetValueSilently`) produce no network traffic, so a middleman written
that way would exist only on the owning machine and remote lasers/tools would lose the
offset. B (shipped): the middleman carries its own `StreamedTransform`
(`<Side>HandOffset.Pos/.Rot` streams, same pattern as the body-node slots);
`TrackedDeviceDriver` writes it silently each input frame and the stream samples it —
peers reconstruct the same inherited offset. The controller's own stream stays the raw
device pose, so nothing double-counts on the wire.

**9. Persistence (this change).**
A: session-only static fields in the settings screen — values were lost on relaunch.
B (shipped): moved into `EngineSettings` with catalog ranges
(`HandOffsetPosition/Rotation`, `LaserOffsetPosition/Rotation` in `SettingsCatalog`),
keys `Engine.Input.HandOffset*` / `Engine.Input.LaserOffset*` wired through Load and
the save iterator (`Current()`), so they round-trip through the machine settings store
(`config.dat`) like every other setting. They are deliberately **not** in `AccountKeys`:
like tracker smoothing, calibration is tied to this headset/controllers, so it persists
per-machine and does not sync to the account or reset on account swap.

**10. Offsets apply in controller mode only.**
While a side is free-hand tracked, both offsets read as zero at every apply site (wrist
pose, OffsetMiddleMan, laser anchor). The toggles and values are untouched, so the
offsets return by themselves when a controller is picked up again. The gate signal is
the camera flag (`HandDevice.CameraHand`: runtime skeleton from the headset cameras).
Skeleton alone is not enough, controllers emit skeletons too, and `ControllerInHand`
stays true on camera skeletons (the stand-in controller at the palm passes its distance
check) — all verified against session logs before this mask was adopted. Per side: a
tracked left hand does not disable the right hand's offsets.

### Known consequences / limitations

- Because *all* former controller children sit under the middleman, the controller
  model and touch probes inherit the hand offset too (design decision, not an accident).
- Tool Holder/Grabber *position* is additionally hand-anchored when the worn avatar
  authors grip/tool anchors (`ApplyAvatarAnchor` solves their locals from the hand
  global), while their *rotation* in VR remains controller-based. The middleman offset
  applies on top via inheritance.
- Authored rigs without an `OffsetMiddleMan` fall back to parenting under the controller
  directly; the laser still gets its laser offset, but not the hand offset by inheritance.
- Rotation slider naming follows device-frame axes (X = pitch about local X, etc.),
  unchanged from the shipped behaviour.

### Files touched

- `LumoraCore/Source/Components/Tracking/TrackedDeviceDriver.cs` — middleman writer,
  `HandOffsetPose` (permuted device-local mapping, mirrored sides), BodyNode slot under middleman.
- `LumoraCore/Source/Components/Tracking/HandTrackingDriver.cs` — hand offset on wrist socket pose.
- `LumoraCore/Source/Components/Interaction/Tools/HandTool.cs` — laser offset at the beam anchor only;
  body-node slot resolution walks up past the middleman.
- `LumoraCore/Source/Components/Avatar/Rigging/AvatarAssembler.cs` — OffsetMiddleMan creation +
  streams, HandTool/Touch Probes under it.
- `LumoraCore/Source/Templates/Userspace.cs`,
  `LumoraCore/Source/Components/Interaction/Pointers/UserspacePointer.cs` — middleman in the dash rig.
- `LumoraCore/Source/Components/UI/Settings/SettingsScreen.VRControllers.cs` — toggle/slider blocks,
  grey-out gating, reads from `EngineSettings`.
- `LumoraCore/Source/Components/UI/Settings/SettingsScreen.cs` — gating poll call; range-slider
  `applyOnRelease` passthrough.
- `LumoraCore/Source/Components/UI/Settings/SettingsSliderTemplate.cs` — apply-on-release preview/commit.
- `LumoraCore/Source/Core/Settings/EngineSettings.cs` + `SettingsCatalog.cs` — persisted
  hand/laser offset settings (14 keys, machine-local).
