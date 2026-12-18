// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// the real plate for a page, no person behind it. Show hands it a look and it builds through the same NameplateBody
// the room uses, so what the profile page shows is what everyone else sees. only the account's own chips, nothing
// from a room like host or voice. meshes only change when Show gets a different look -xlinka
[ComponentCategory("Hidden")]
public sealed class NameplatePreview : Component
{
    private const string PlateSlotName = "Plate";

    // same default as a worn plate, sizes and gaps all hang off it
    public const float DefaultTextSize = 0.06f;

    private Slot? _plate;
    private NameplateBody? _body;
    private NameplateLook _shown;
    private bool _hasLook;
    private readonly List<NameplateBadge> _badges = new();

    public Slot? PlateSlot => _plate;

    // panel size in the plate's own space, widest part across and panel height
    public float2 FaceSize => _body?.FaceSize ?? float2.Zero;

    // the left reach of the picture past the panel, for framing the whole plate in a camera
    public float PictureRadius => _body?.PictureRadius ?? 0f;

    public void Show(in NameplateLook look)
    {
        if (_hasLook && look.Equals(_shown))
            return;
        _shown = look;
        _hasLook = true;
        var body = Body();
        if (body == null)
            return;
        body.Apply(look);
        _badges.Clear();
        StaffBadgeSource.Add(look.IsGuest, look.IsStaff, _badges);
        SupporterBadgeSource.Add(look.IsGuest, look.IsSupporter, look.IsStaff, look.SupporterColor, _badges);
        body.SetBadges(_badges);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_hasLook || World == null)
            return;
        if (_plate == null || _plate.IsDestroyed)
        {
            // something took the plate away, build it again with the last look
            _body = null;
            _hasLook = false;
            Show(_shown);
        }
        _body?.Update(World.Time.TotalTime);
    }

    private NameplateBody? Body()
    {
        if (_body != null && _plate != null && !_plate.IsDestroyed)
            return _body;
        if (Slot == null || Slot.IsDestroyed || World == null)
            return null;
        var theme = NameplateTheme.For(World);
        if (theme == null)
            return null;

        Slot.FindChild(PlateSlotName, recursive: false)?.Destroy();
        var plate = Slot.AddLocalSlot(PlateSlotName);
        plate.Persistent.Value = false;
        _plate = plate;
        _body = new NameplateBody(plate, theme, DefaultTextSize);
        _body.SetViewDistance(0f);
        return _body;
    }

    public override void OnDestroy()
    {
        if (_plate != null && !_plate.IsDestroyed)
            _plate.Destroy();
        _plate = null;
        _body = null;
        base.OnDestroy();
    }
}
