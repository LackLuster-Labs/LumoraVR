// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Network;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;
using Lumora.Simulation.Particles.Emitters;
using Lumora.Script;

namespace Lumora.Core.Components;

// Authority alone destroys on the synced deadline. Crossing tests apply only to the local user.
[ComponentCategory("World")]
public sealed class WorldPortal : WorldLink
{
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> Lifetime;

    // session seconds not world seconds. World.Time starts at zero per peer so a replicated deadline on it differs
    // per
    // machine and a late joiner reads it as long gone, fucking useless for this. session clock is shared across peers -xlinka
    public readonly Sync<double> ExpiresAt;

    public readonly Sync<string> DroppedBy;

    // ellipse, narrower than tall like a doorway, standing on the floor point
    public const float FaceWidth = 1.9f;
    public const float FaceHeight = 2.5f;
    public const float FaceCentreHeight = 1.35f;

    private const float EnterRadiusXZ = 0.7f;
    private const float EnterHeight = 1.6f;
    private const float RearmDistance = 1.3f;
    private const float Cooldown = 3f;
    private const float ArmDelay = 1.5f;

    private const string VisualSlotName = "Portal Visual";
    private const string FaceSlotName = "Face";
    private const string SparksSlotName = "Sparks";
    private const string LabelsSlotName = "Labels";
    private const string FontSlotName = "PortalFont";
    private const string PictureSlotName = "Picture";

    private Slot? _visual;
    private PortalMaterial? _face;
    private ParticleSystem? _sparks;
    private ImageProvider? _picture;
    private TextRenderer? _nameText;
    private TextRenderer? _infoText;
    private TextRenderer? _statusText;

    private Uri? _appliedThumbnail;
    private string? _appliedName;
    private string? _appliedInfo;
    private string? _appliedStatus;
    private colorHDR _appliedRim = new colorHDR(0f, 0f, 0f, -1f);
    private float _armCountdown = ArmDelay;
    private float _cooldownRemaining;
    private float _statusCountdown;
    private bool _inside;

    public WorldPortal()
    {
        Lifetime = new Sync<float>(this, 60f);
        ExpiresAt = new Sync<double>(this, 0d);
        DroppedBy = new Sync<string>(this, string.Empty);
    }

    // seconds left, floored at zero
    public float SecondsLeft
    {
        get
        {
            double now = World?.SessionSeconds ?? 0d;
            double left = ExpiresAt.Value - now;
            return left <= 0d ? 0f : (float)left;
        }
    }

    // BUILD

    public override void OnAttach()
    {
        base.OnAttach();
        BuildVisual();
    }

    public override void OnStart()
    {
        base.OnStart();
        BuildVisual();
    }

    private void BuildVisual()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;

        if (_visual == null || _visual.IsDestroyed)
        {
            _visual = slot.FindChild(VisualSlotName, recursive: false);
            if (_visual == null || _visual.IsDestroyed)
            {
                _visual = slot.AddLocalSlot(VisualSlotName);
                _visual.Persistent.Value = false;
            }
        }

        var font = EnsureFont(_visual);

        // face is one upright quad, the shader draws the ellipse and everything on it
        // single sided on purpose, the shader does both faces and a second coplanar set of tris z-fights the first
        // and stipples the rim like shit
        var face = _visual.FindChild(FaceSlotName, recursive: false) ?? _visual.AddSlot(FaceSlotName);
        face.LocalPosition.Value = new float3(0f, FaceCentreHeight, 0f);
        var quad = face.GetComponent<QuadMesh>() ?? face.AttachComponent<QuadMesh>();
        quad.Size.Value = new float2(FaceWidth, FaceHeight);
        quad.DualSided.Value = false;
        _face = face.GetComponent<PortalMaterial>() ?? face.AttachComponent<PortalMaterial>();
        _face.QuadAspect.Value = FaceWidth / FaceHeight;
        // the procedural quads V is top-origin same as the decoded rows, so no flip
        _face.FlipPicture.Value = false;
        _face.Seed.Value = (ReferenceID.GetHashCode() & 0xffff) * 0.01f;
        var faceRenderer = face.GetComponent<MeshRenderer>() ?? face.AttachComponent<MeshRenderer>();
        faceRenderer.Mesh.Target = quad;
        faceRenderer.Material.Target = _face;

        BuildSparks(_visual);

        var labels = _visual.FindChild(LabelsSlotName, recursive: false) ?? _visual.AddSlot(LabelsSlotName);
        labels.LocalPosition.Value = new float3(0f, FaceCentreHeight + FaceHeight * 0.5f + 0.36f, 0f);
        labels.GetOrAttachComponent<FaceLocalUser>();
        _nameText = EnsureLabel(labels, "Name", float3.Zero, 0.16f, font);
        _infoText = EnsureLabel(labels, "Info", new float3(0f, -0.17f, 0f), 0.09f, font);
        _statusText = EnsureLabel(labels, "Status", new float3(0f, -0.29f, 0f), 0.07f, font);
        _statusText.Color.Value = new color(0.78f, 0.80f, 0.86f, 1f);

        ApplyThumbnail();
        ApplyLabels();
        ApplyRimColor();
        ApplyStatus();
    }

    private float2 RimHalfSize()
    {
        float glow = _face != null && !_face.IsDestroyed ? _face.GlowWidth.Value : 0.14f;
        float rim = _face != null && !_face.IsDestroyed ? _face.RimWidth.Value : 0.16f;
        float fit = 1f + glow * 2f + 0.04f;
        float band = 1f - rim * 0.5f;
        return new float2(FaceWidth * 0.5f / fit * band, FaceHeight * 0.5f / fit * band);
    }

    private void BuildSparks(Slot visual)
    {
        var sparks = visual.FindChild(SparksSlotName, recursive: false) ?? visual.AddSlot(SparksSlotName);
        sparks.LocalPosition.Value = new float3(0f, FaceCentreHeight, 0.03f);
        sparks.LocalRotation.Value = floatQ.Identity;
        _sparks = sparks.GetComponent<ParticleSystem>() ?? sparks.AttachComponent<ParticleSystem>();
        _sparks.MaxParticles.Value = 128;
        _sparks.Lifetime.Value = 1.6f;
        _sparks.LifetimeVariance.Value = 0.5f;
        _sparks.StartSize.Value = 0.028f;
        _sparks.EndSize.Value = 0f;
        _sparks.InitialSpeed.Value = 0.07f;
        _sparks.SpeedVariance.Value = 0.05f;
        _sparks.Gravity.Value = -0.03f;
        _sparks.EmissionStrength.Value = 2.5f;
        _sparks.RenderQueue.Value = 3011;
        // the rim sparks belong to the portal frame and move with it
        _sparks.Space.Value = Lumora.Simulation.Particles.ParticleSpace.System;

        var rim = RimHalfSize();
        var emitter = sparks.GetComponent<CircleEmitter>() ?? sparks.AttachComponent<CircleEmitter>();
        emitter.System.Target = _sparks;
        emitter.Rate.Value = 28f;
        emitter.Radius.Value = 1f;
        emitter.Scale.Value = rim;
        emitter.FromShell.Value = true;
        emitter.Alignment.Value = CircleEmitterAlignment.XY;
        emitter.DirectionMode.Value = CircleEmitterDirection.RadialUniform;
        emitter.RandomDirectionWeight.Value = 0.6f;
    }

    // text with no font renders NOTHING, brilliant, so the portal carries its own. on the local visual root so its
    // never saved or sent
    private static FontProvider EnsureFont(Slot visual)
    {
        var fontSlot = visual.FindChild(FontSlotName, recursive: false) ?? visual.AddSlot(FontSlotName);
        var provider = fontSlot.GetComponent<FontProvider>() ?? fontSlot.AttachComponent<FontProvider>();
        if (provider.URL.Value == null)
        {
            var url = ImportDialog.ResolveFontUrl(visual.World);
            if (url != null)
            {
                provider.URL.Value = url;
                provider.FallbackURLs.Add(url);
            }
        }
        return provider;
    }

    private static TextRenderer EnsureLabel(Slot parent, string name, in float3 offset, float size,
        FontProvider? font)
    {
        var slot = parent.FindChild(name, recursive: false) ?? parent.AddSlot(name);
        slot.LocalPosition.Value = offset;
        var text = slot.GetComponent<TextRenderer>() ?? slot.AttachComponent<TextRenderer>();
        if (font != null)
            text.Font.Target = font;
        text.Size.Value = size;
        text.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        text.VerticalAlign.Value = TextVerticalAlignment.Middle;
        text.OutlineThickness.Value = 1.2f;
        return text;
    }

    // LIVE

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        float delta = World?.Time.Delta ?? 0f;

        if (_armCountdown > 0f)
            _armCountdown -= delta;
        if (_cooldownRemaining > 0f)
            _cooldownRemaining -= delta;

        ApplyThumbnail();
        ApplyLabels();
        ApplyRimColor();

        _statusCountdown -= delta;
        if (_statusCountdown <= 0f)
        {
            _statusCountdown = 1f;
            ApplyStatus();
        }

        CheckWalkThrough();
        CheckExpiry();
    }

    private void CheckWalkThrough()
    {
        var slot = Slot;
        var userSlot = World?.LocalUser?.Root?.Slot;
        if (slot == null || slot.IsDestroyed || userSlot == null || userSlot.IsDestroyed)
            return;

        var here = slot.GlobalPosition;
        var them = userSlot.GlobalPosition;
        float dx = them.x - here.x;
        float dz = them.z - here.z;
        float flat = MathF.Sqrt(dx * dx + dz * dz);
        float vertical = MathF.Abs(them.y - here.y);

        // re-arms once you step back past RearmDistance. the wider band stops rounding wobble refiring it right on the line
        if (_inside && flat > RearmDistance)
            _inside = false;

        if (_inside || _armCountdown > 0f || _cooldownRemaining > 0f)
            return;
        if (flat > EnterRadiusXZ || vertical > EnterHeight)
            return;

        _inside = true;
        _cooldownRemaining = Cooldown;
        Open();
    }

    // authority only, every peer sees the slot go when it's destroyed
    private void CheckExpiry()
    {
        if (World?.IsAuthority != true || ExpiresAt.Value <= 0d)
            return;
        if (World.SessionSeconds < ExpiresAt.Value)
            return;
        Slot?.Destroy();
    }

    // the mode can land after the face is built, on a guest over the wire, so reapply
    // equality gated since a material write is a hook round trip
    private void ApplyRimColor()
    {
        var wanted = ModeColor();
        if (_appliedRim.r == wanted.r && _appliedRim.g == wanted.g && _appliedRim.b == wanted.b && _appliedRim.a == wanted.a)
            return;
        _appliedRim = wanted;
        if (_face != null && !_face.IsDestroyed)
            _face.RimColor.Value = wanted;
        if (_sparks != null && !_sparks.IsDestroyed)
        {
            _sparks.StartColor.Value = new colorHDR(wanted.r * 1.6f + 0.4f, wanted.g * 1.6f + 0.4f, wanted.b * 1.6f + 0.4f, 1f);
            _sparks.EndColor.Value = new colorHDR(wanted.r, wanted.g, wanted.b, 0f);
        }
    }

    // name on top, then "3 / 16 users · Builder". only rewrite the count line when it changes, every TextRenderer
    // write rebuilds the geometry
    private void ApplyLabels()
    {
        string name = DisplayName.Value ?? string.Empty;
        if (_nameText != null && !_nameText.IsDestroyed && !string.Equals(_appliedName, name, StringComparison.Ordinal))
        {
            _appliedName = name;
            _nameText.Text.Value = name;
        }

        string info = DescribeOccupancy();
        if (_infoText != null && !_infoText.IsDestroyed && !string.Equals(_appliedInfo, info, StringComparison.Ordinal))
        {
            _appliedInfo = info;
            _infoText.Text.Value = info;
            var tint = ModeColor();
            _infoText.Color.Value = new color(0.55f + tint.r * 0.45f, 0.55f + tint.g * 0.45f, 0.55f + tint.b * 0.45f, 1f);
        }
    }

    private string DescribeOccupancy()
    {
        string mode = Mode.Value.ToString();
        if (Kind.Value != WorldLinkKind.Session)
            return DescribeState() + " · " + mode;
        int users = ActiveUsers.Value;
        int max = MaxUsers.Value;
        string count = (max > 0 ? WorldLinkLocale.UsersOf(users, max) : WorldLinkLocale.Users(users)).Resolve();
        return count + " · " + mode;
    }

    // "closes in 41 s · dropped by name", once a second
    private void ApplyStatus()
    {
        if (_statusText == null || _statusText.IsDestroyed)
            return;

        int seconds = (int)MathF.Ceiling(SecondsLeft);
        string status = (string.IsNullOrEmpty(DroppedBy.Value)
            ? WorldLinkLocale.ClosesIn(seconds)
            : WorldLinkLocale.ClosesInDropped(seconds, DroppedBy.Value)).Resolve();
        if (string.Equals(_appliedStatus, status, StringComparison.Ordinal))
            return;
        _appliedStatus = status;
        _statusText.Text.Value = status;
    }

    private void ApplyThumbnail()
    {
        if (_face == null || _face.IsDestroyed || _visual == null || _visual.IsDestroyed)
            return;

        var url = ThumbnailUrl.Value;
        if (url == null)
        {
            _appliedThumbnail = null;
            _face.Picture.Target = null;
            if (_picture != null && !_picture.IsDestroyed)
                _picture.URL.Value = null!;
            return;
        }
        if (Equals(url, _appliedThumbnail) && _picture != null && !_picture.IsDestroyed
            && ReferenceEquals(_face.Picture.Target, _picture))
            return;

        _appliedThumbnail = url;
        var slot = _visual.FindChild(PictureSlotName, recursive: false) ?? _visual.AddSlot(PictureSlotName);
        _picture = slot.GetComponent<ImageProvider>() ?? slot.AttachComponent<ImageProvider>();
        _picture.GenerateMipmaps.Value = false;
        _picture.MaxSizeOverride.Value = -1;
        _picture.URL.Value = url;
        _face.Picture.Target = _picture;
    }

    // DROP

    // door in front of the dropper, same destination as the source link
    public static bool Drop(World into, WorldLink source, User dropper, out string? reason)
    {
        if (source == null || source.IsDestroyed)
        {
            reason = WorldLinkLocale.NothingToLink.Resolve();
            return false;
        }
        if (source.Kind.Value == WorldLinkKind.Session && source.JoinUrl.Value == null)
        {
            reason = WorldLinkLocale.NoAddressYet.Resolve();
            return false;
        }

        return Place(into, dropper, portal =>
        {
            portal.CopyFrom(source);
            portal.Rename();
        }, out reason);
    }

    public static bool Drop(World into, SessionListEntry entry, User dropper, out string? reason)
    {
        if (!CanShareSession(entry, out reason))
            return false;

        return Place(into, dropper, portal =>
        {
            portal.FillFrom(entry);
            portal.Rename();
        }, out reason);
    }

    public static bool DropForWorld(World into, World target, User dropper, out string? reason)
    {
        if (!CanShareSession(target, out reason))
            return false;

        return Place(into, dropper, portal =>
        {
            portal.FillFrom(target);
            portal.Rename();
        }, out reason);
    }

    // made inside the target worlds update, writing from the userspace update races that worlds sync thread ffs
    // true means queued not that it stands yet -xlinka
    private static bool Place(World into, User dropper, Action<WorldPortal> fill, out string? reason)
    {
        if (!CanSpawnIn(into, out reason))
            return false;

        var root = into.RootSlot;
        if (root == null || root.IsDestroyed)
        {
            reason = WorldLinkLocale.NoWorld.Resolve();
            return false;
        }

        var userRoot = dropper?.Root;
        float3 eye = userRoot?.HeadSlot != null ? userRoot.HeadPosition : new float3(0f, 1.6f, 0f);
        // view direction is the heads MINUS Z, flattened so looking down doesnt put the door in the floor
        float3 ahead = float3.Backward;
        if (userRoot != null)
        {
            var forward = userRoot.HeadRotation * float3.Backward;
            forward.y = 0f;
            if (forward.LengthSquared > 1e-6f)
                ahead = forward.Normalized;
        }

        float3 point = eye + ahead * 1.8f;
        float floorY = userRoot?.Slot != null ? userRoot.Slot.GlobalPosition.y : point.y - 1.6f;
        // raycast down onto whatever's under the spot, from above the point so a door on top of a step doesn't sink into it
        if (into.Physics.Raycast(point + float3.Up * 1.5f, float3.Down, 4f, out var hit))
            floorY = hit.Point.y;

        var floorPoint = new float3(point.x, floorY, point.z);
        // face points back at the dropper not edge-on. done by hand because floatQ.LookRotation returns the fucking inverse
        bool hasFacing = UserFacing.TryLookRotation(floorPoint, eye, float3.Up, yawOnly: true, out var facing);
        string droppedBy = dropper?.UserName.Value ?? string.Empty;

        into.RunSynchronously(() =>
        {
            if (root.IsDestroyed)
                return;
            using var own = into.EnterSpawnAllocation();
            var slot = root.AddSlot("World Portal");
            // non-persistent, a door that lives a minute doesn't belong in a world save
            slot.Persistent.Value = false;
            slot.GlobalPosition = floorPoint;
            if (hasFacing)
                slot.GlobalRotation = facing;

            FavouriteSpawn.Fill<WorldPortal>(slot, FavouriteKind.Portal, favourite =>
            {
                if (slot.IsDestroyed)
                    return;
                using var mine = into.EnterSpawnAllocation();
                var portal = favourite ?? slot.AttachComponent<WorldPortal>();
                portal.DroppedBy.Value = droppedBy;
                portal.ExpiresAt.Value = into.SessionSeconds + portal.Lifetime.Value;
                fill(portal);
            });
        });
        return true;
    }

    private void Rename()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        string name = DisplayName.Value;
        slot.SlotName.Value = string.IsNullOrEmpty(name) ? "World Portal" : "World Portal: " + name;
    }
}
