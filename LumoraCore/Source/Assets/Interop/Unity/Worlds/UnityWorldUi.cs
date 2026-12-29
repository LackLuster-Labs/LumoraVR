// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// canvas layout ignores slot scale so fold scale into rects text and borders
// screen canvases bind to each local view - xlinka
internal static class UnityWorldUi
{
    public const int CanvasClass = 223;
    public const int CanvasGroupClass = 225;

    // the pictures every UI has built in, never in a package
    public const string BuiltinGuid = "0000000000000000f000000000000000";
    private const long BuiltinKnob = 10913;
    private const long BuiltinCheck = 10901;
    private const long BuiltinArrow = 10915;
    // the built in tick and arrow are pictures and not plain shapes, so ours stand in for them. the originals are dark
    // grey before the tint, BuiltinInk is that grey
    public const string CheckPicture = "~check";
    public const string ArrowPicture = "~arrow";
    private const float BuiltinInk = 0.032f;
    private const long RectMaskId = -146154839;
    private const string RectMaskGuid = "3312d7739989d2b4e91e6319e9a96d76";

    private static readonly float2 Half = new(0.5f, 0.5f);

    private static bool Mono(UnityDocument d) => d.ClassId == UnityWorldObjects.MonoBehaviourClass;

    // over the window or against the camera, not in the room
    public static bool IsScreenCanvas(UnityDocument d) => d.ClassId == CanvasClass && (d["m_RenderMode"]?.Int() ?? 0) is 0 or 1;

    // how many units the view is, on the canvas root beside it
    public static bool IsScaler(UnityDocument d) => Mono(d) && d["m_UiScaleMode"] != null && d["m_ReferenceResolution"] != null;

    public static bool IsImage(UnityDocument d) => Mono(d) && d["m_Sprite"] != null && d["m_FillMethod"] != null;

    // a picture drawn straight from a texture, no sprite
    public static bool IsRawImage(UnityDocument d) => Mono(d) && d["m_Texture"] != null && d["m_UVRect"] != null;

    public static bool IsText(UnityDocument d) => Mono(d) && d["m_FontData"] != null && d["m_Text"] != null;

    public static bool IsRichText(UnityDocument d) => Mono(d) && d["m_text"] != null && d["m_fontSize"] != null;

    public static bool IsButton(UnityDocument d) => Mono(d) && d["m_OnClick"] != null && d["m_Transition"] != null;

    public static bool IsToggle(UnityDocument d) => Mono(d) && d["m_IsOn"] != null && d["onValueChanged"] != null;

    public static bool IsSlider(UnityDocument d) => Mono(d) && d["m_MaxValue"] != null && d["m_HandleRect"] != null;

    public static bool IsGroup(UnityDocument d) => d.ClassId == CanvasGroupClass;

    public static bool IsMask(UnityDocument d) => Mono(d) && d["m_ShowMaskGraphic"] != null;

    public static bool IsRectMask(UnityDocument d)
        => Mono(d) && d["m_Script"]?.Ref is { } script && (string.Equals(script.Guid, RectMaskGuid, StringComparison.OrdinalIgnoreCase) || script.FileId == RectMaskId);

    public static bool IsUi(UnityDocument d) => d.ClassId == CanvasClass || IsImage(d) || IsRawImage(d) || IsText(d) || IsRichText(d) || IsButton(d) || IsToggle(d) || IsSlider(d)
        || IsGroup(d) || IsMask(d) || IsRectMask(d) || UnityWorldUiLayout.IsLayout(d) || UnityWorldUiControls.IsControl(d);

    // the calls a control makes when pressed or changed, read while the package is open
    public static UnitySeq? Calls(UnityDocument d)
        => (d["m_OnClick"] ?? d["onValueChanged"] ?? d["m_OnValueChanged"])?["m_PersistentCalls"]?["m_Calls"] as UnitySeq;

    // root canvas layout reads from the back so child 3d placements can keep their saved rotation - xlinka
    public static Helio.UI.Canvas AddCanvas(UnityWorldNode node, Slot slot)
    {
        Order(node);
        if (node.Canvas != null && IsScreenCanvas(node.Canvas))
            return AddScreen(node.Canvas, node.Scaler, slot);
        return AddWorld(node, slot, Vector2(node.Rect?["m_SizeDelta"], new float2(100f, 100f)));
    }

    private static Helio.UI.Canvas AddWorld(UnityWorldNode node, Slot slot, float2 size)
    {
        var root = slot.GetComponent<Helio.UI.RectTransform>() ?? slot.AttachComponent<Helio.UI.RectTransform>();
        var canvas = slot.AttachComponent<Helio.UI.Canvas>();
        canvas.PerMetricPriority.Value = true;
        canvas.FaceBackward.Value = true;
        var pivot = Vector2(node.Rect?["m_Pivot"], Half);
        root.AnchorMin.Value = Half;
        root.AnchorMax.Value = Half;
        root.Pivot.Value = pivot;
        root.OffsetMin.Value = -size * pivot;
        root.OffsetMax.Value = size * (float2.One - pivot);
        return canvas;
    }

    // drawn over the world and by the eyes only so no mirror or camera catches a hud floating in front of someones face
    // the file keeps the root at zero scale cause the view drives it - xlinka
    private static Helio.UI.Canvas AddScreen(UnityDocument d, UnityDocument? scaler, Slot slot)
    {
        slot.LocalScale.Value = float3.One;
        var root = slot.GetComponent<Helio.UI.RectTransform>() ?? slot.AttachComponent<Helio.UI.RectTransform>();
        var canvas = slot.AttachComponent<Helio.UI.Canvas>();
        canvas.Overlay.Value = true;
        canvas.AcceptFingertipTouch.Value = false;
        canvas.PerMetricPriority.Value = true;
        root.AnchorMin.Value = Half;
        root.AnchorMax.Value = Half;
        root.Pivot.Value = Half;
        slot.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.EyesOnlyLayer;
        var screen = slot.AttachComponent<Lumora.Core.Components.UI.ScreenCanvas>();
        screen.ShowInHeadset.Value = (d["m_RenderMode"]?.Int() ?? 0) == 1;
        screen.ReferenceSize.Value = Vector2(scaler?["m_ReferenceResolution"], new float2(800f, 600f));
        screen.MatchHeight.Value = scaler?["m_MatchWidthOrHeight"]?.Float() ?? 0f;
        switch (scaler?["m_UiScaleMode"]?.Int() ?? 0)
        {
            case 1:
                screen.Fit.Value = (scaler!["m_ScreenMatchMode"]?.Int() ?? 0) switch
                {
                    1 => Lumora.Core.Components.UI.ScreenCanvasFit.Expand,
                    2 => Lumora.Core.Components.UI.ScreenCanvasFit.Shrink,
                    _ => Lumora.Core.Components.UI.ScreenCanvasFit.WidthOrHeight,
                };
                break;
            case 2:
                {
                    // a physical size is a unit per inch at the screen's dots per inch, the fallback one as we have no say
                    float perInch = (scaler!["m_PhysicalUnit"]?.Int() ?? 3) switch { 0 => 2.54f, 1 => 25.4f, 2 => 1f, 4 => 6f, _ => 72f };
                    screen.Fit.Value = Lumora.Core.Components.UI.ScreenCanvasFit.Pixels;
                    screen.PixelScale.Value = (scaler["m_FallbackScreenDPI"]?.Float(96f) ?? 96f) / perInch;
                    break;
                }
            default:
                screen.Fit.Value = Lumora.Core.Components.UI.ScreenCanvasFit.Pixels;
                screen.PixelScale.Value = MathF.Max(0.01f, scaler?["m_ScaleFactor"]?.Float(1f) ?? 1f);
                break;
        }
        return canvas;
    }

    // frame axes support quarter turns and mirroring only because rects cannot shear - xlinka
    public readonly record struct Frame(int XAxis, float X, int YAxis, float Y)
    {
        public static readonly Frame Identity = new(0, 1f, 1, 1f);

        public int Axis(int local) => local == 0 ? XAxis : YAxis;

        public float Factor(int local) => local == 0 ? X : Y;

        public float2 Units => new(MathF.Abs(X), MathF.Abs(Y));

        // an object's own turn and scale, under this frame
        public Frame Then(Frame own) => new(Axis(own.XAxis), Factor(own.XAxis) * own.X, Axis(own.YAxis), Factor(own.YAxis) * own.Y);
    }

    // the file's own turn, ours is mirrored for the room
    private static floatQ FileRotation(UnityWorldNode node) => new(node.Rotation.x, -node.Rotation.y, -node.Rotation.z, node.Rotation.w);

    // one that tips out of the plane keeps only its scale, a child often tips it back anyway - xlinka
    private static Frame Own(UnityWorldNode node)
    {
        var q = FileRotation(node);
        var x = q * new float3(1f, 0f, 0f);
        var y = q * new float3(0f, 1f, 0f);
        float sx = node.Scale.x, sy = node.Scale.y;
        if (MathF.Abs(x.z) > 0.01f || MathF.Abs(y.z) > 0.01f)
            return new Frame(0, sx, 1, sy);
        int xAxis = MathF.Abs(x.x) >= MathF.Abs(x.y) ? 0 : 1, yAxis = MathF.Abs(y.x) >= MathF.Abs(y.y) ? 0 : 1;
        float xLen = xAxis == 0 ? x.x : x.y, yLen = yAxis == 0 ? y.x : y.y;
        // a slant that is no quarter turn stays upright
        if (xAxis == yAxis || MathF.Abs(xLen) < 0.999f || MathF.Abs(yLen) < 0.999f)
            return new Frame(0, sx, 1, sy);
        return new Frame(xAxis, MathF.Sign(xLen) * sx, yAxis, MathF.Sign(yLen) * sy);
    }

    // a canvas root's own units are canvas units, its scale is the slot's
    public static Frame FrameOf(UnityWorldNode? node)
    {
        if (node == null || !node.InUi || node.Canvas != null)
            return Frame.Identity;
        if (Hinge(node) is { } hinge)
            return Hung(node, hinge).Frame;
        return FrameOf(node.Parent).Then(Own(node));
    }

    // tipped out of its parent's plane by its own turn
    private static bool Tipped(UnityWorldNode node) => MathF.Abs((FileRotation(node) * new float3(0f, 0f, 1f)).z) < 0.999f;

    // a tip often gets turned back further down, the power bars on the desktop hud do, so everything under the hinge
    // gets placed in 3d against it. null when the whole way down lies flat - xlinka
    private static UnityWorldNode? Hinge(UnityWorldNode node)
    {
        UnityWorldNode? hinge = null;
        for (var n = node; n != null && n.InUi && n.Canvas == null; n = n.Parent)
            if (Tipped(n))
                hinge = n.Parent;
        return hinge;
    }

    private static float3 Raw(float3 p) => new(-p.x, p.y, p.z);

    // a rect in a rect goes by its anchors, the file leaves local x and y at zero there and only depth is real - xlinka
    private static float3 LocalPosition(UnityWorldNode node)
    {
        var raw = Raw(node.Position);
        if (node.Rect is not { } d || node.Parent?.Rect is not { } parent)
            return raw;
        var parentSize = Size(node.Parent);
        var parentPivot = Vector2(parent["m_Pivot"], Half);
        var anchorMin = Vector2(d["m_AnchorMin"], Half);
        var anchorMax = Vector2(d["m_AnchorMax"], Half);
        var pivot = Vector2(d["m_Pivot"], Half);
        var anchored = Vector2(d["m_AnchoredPosition"], float2.Zero);
        var at = parentSize * (anchorMin + (anchorMax - anchorMin) * pivot - parentPivot) + anchored;
        return new float3(at.x, at.y, raw.z);
    }

    // where an object's own x, y and z land in the hinge's units, and where its pivot sits there
    private static (float3 X, float3 Y, float3 Z, float3 At) Into(UnityWorldNode node, UnityWorldNode hinge, int depth = 0)
    {
        if (ReferenceEquals(node, hinge) || node.Parent == null || depth > 64)
            return (new float3(1f, 0f, 0f), new float3(0f, 1f, 0f), new float3(0f, 0f, 1f), float3.Zero);
        var (px, py, pz, at) = Into(node.Parent, hinge, depth + 1);
        float3 Map(float3 v) => px * v.x + py * v.y + pz * v.z;
        var q = FileRotation(node);
        return (Map(q * new float3(node.Scale.x, 0f, 0f)), Map(q * new float3(0f, node.Scale.y, 0f)), Map(q * new float3(0f, 0f, node.Scale.z)),
            at + Map(LocalPosition(node)));
    }

    // the slot keeps the file's position which is stale under a rect, every menu button collider piled up on the
    // canvas pivot. null off a world canvas - xlinka
    internal static float3? PlacedPivot(UnityWorldNode node)
    {
        if (!node.InUi || node.Canvas != null)
            return null;
        var root = node.Parent;
        while (root is { Canvas: null, Parent: not null })
            root = root.Parent;
        if (root?.Canvas is not { } canvas || IsScreenCanvas(canvas) || root.Slot is not { } rootSlot)
            return null;
        return rootSlot.LocalPointToGlobal(Raw(Into(node, root).At));
    }

    // bounds use canvas units relative to the hinge pivot - xlinka
    private readonly record struct Hanging(Frame Frame, float2 Min, float2 Max, bool Facing);

    private static Hanging Hung(UnityWorldNode node, UnityWorldNode hinge)
    {
        var (x, y, z, at) = Into(node, hinge);
        var outer = FrameOf(hinge);
        float ToCanvas(float3 v, int axis) => outer.XAxis == axis ? v.x * outer.X : v.y * outer.Y;
        // the side each of its own axes runs along on the canvas, by the larger share
        (int Axis, float Length) Along(float3 v)
        {
            float cx = ToCanvas(v, 0), cy = ToCanvas(v, 1);
            return MathF.Abs(cx) >= MathF.Abs(cy) ? (0, cx) : (1, cy);
        }
        var (xAxis, xLength) = Along(x);
        var (yAxis, yLength) = Along(y);
        if (xAxis == yAxis)
            yAxis = 1 - xAxis;
        var frame = new Frame(xAxis, xLength, yAxis, yLength);
        float zLength = MathF.Sqrt(z.x * z.x + z.y * z.y + z.z * z.z);
        bool facing = zLength > 0f && MathF.Abs(z.z) > 0.5f * zLength;
        var size = node.Rect != null ? Size(node) : float2.Zero;
        var pivot = Vector2(node.Rect?["m_Pivot"], Half);
        var min = new float2(float.MaxValue, float.MaxValue);
        var max = new float2(float.MinValue, float.MinValue);
        foreach (var (cx, cy) in new[] { (-pivot.x, -pivot.y), (1f - pivot.x, -pivot.y), (-pivot.x, 1f - pivot.y), (1f - pivot.x, 1f - pivot.y) })
        {
            var corner = at + x * (cx * size.x) + y * (cy * size.y);
            var c = new float2(ToCanvas(corner, 0), ToCanvas(corner, 1));
            min = new float2(MathF.Min(min.x, c.x), MathF.Min(min.y, c.y));
            max = new float2(MathF.Max(max.x, c.x), MathF.Max(max.y, c.y));
        }
        return new Hanging(frame, min, max, facing);
    }

    // a hung rect sits from its hinge's pivot, or from the corner of the hung rect over it
    private static void HangRect(UnityWorldNode node, Slot slot, UnityWorldNode hinge)
    {
        var rect = slot.GetComponent<Helio.UI.RectTransform>() ?? slot.AttachComponent<Helio.UI.RectTransform>();
        var hung = Hung(node, hinge);
        float2 anchor, from;
        if (ReferenceEquals(node.Parent, hinge))
        {
            anchor = hinge.Slot?.GetComponent<Helio.UI.RectTransform>()?.Pivot.Value ?? Half;
            from = float2.Zero;
        }
        else
        {
            anchor = float2.Zero;
            from = Hung(node.Parent!, hinge).Min;
        }
        rect.AnchorMin.Value = anchor;
        rect.AnchorMax.Value = anchor;
        rect.OffsetMin.Value = hung.Min - from;
        rect.OffsetMax.Value = hung.Max - from;
        rect.Pivot.Value = Half;
    }

    // how many canvas units one unit of this object's parent is, along the parent's own x and y
    public static float2 ParentScale(UnityWorldNode node) => FrameOf(node.Parent).Units;

    // how many canvas units one unit of this object's own is
    public static float2 UnitsOf(UnityWorldNode node) => FrameOf(node).Units;

    // turned edge on to the canvas by everything over it, so the package never shows it
    private static bool EdgeOn(UnityWorldNode node) => Hinge(node) is { } hinge && !Hung(node, hinge).Facing;

    // our rects cant lean so a tipped one gets its own canvas, the colour pickers standing up off a flat menu - xlinka
    private static UnityDocument? TippedCanvas(UnityWorldNode node)
    {
        if (node.Components == null || node.Rect == null)
            return null;
        UnityDocument? canvas = null;
        foreach (var d in node.Components)
            if (d.ClassId == CanvasClass && !d.Stripped && (d["m_Enabled"]?.Int(1) ?? 1) != 0)
                canvas = d;
        if (canvas == null)
            return null;
        var normal = FileRotation(node) * new float3(0f, 0f, 1f);
        return MathF.Abs(normal.z) < 0.999f ? canvas : null;
    }

    // a rect facing the back and standing behind it, a tablet's back cover, would draw over the face here so it gets
    // its own canvas facing its way. one turned round level with the face stays a mirrored picture - xlinka
    private static UnityWorldNode? BackFace(UnityWorldNode node)
    {
        if (node.Rect == null || node.Parent is not { InUi: true } parent || Hinge(node) != null)
            return null;
        var root = parent;
        while (root is { Canvas: null, Parent: not null })
            root = root.Parent;
        if (root?.Canvas is not { } canvas || IsScreenCanvas(canvas) || root.Slot == null)
            return null;
        var (_, _, facing, at) = Into(node, root);
        var (_, _, parentFacing, _) = Into(parent, root);
        return facing.z < 0f && parentFacing.z > 0f && at.z > 1e-5f ? root : null;
    }

    // a turned rect swaps width and height round its pivot, a mirrored one reads its anchors from the far side - xlinka
    public static void AddRect(UnityWorldNode node, Slot slot)
    {
        Order(node);
        if (TippedCanvas(node) is { } nested)
        {
            // stood where the rects over it put it on the canvas it leaves, the file's own position is stale there
            var root = node.Parent;
            while (root is { Canvas: null, Parent: not null })
                root = root.Parent;
            if (root?.Slot is { } rootSlot)
                slot.GlobalPosition = rootSlot.LocalPointToGlobal(Raw(Into(node, root).At));
            node.Canvas = nested;
            AddWorld(node, slot, Size(node));
            return;
        }
        if (BackFace(node) is { } front)
        {
            slot.GlobalPosition = front.Slot!.LocalPointToGlobal(Raw(Into(node, front).At));
            node.Canvas = front.Canvas;
            node.Scaler = front.Scaler;
            AddWorld(node, slot, Size(node));
            return;
        }
        if (Hinge(node) is { } hinge)
        {
            HangRect(node, slot, hinge);
            return;
        }
        var rect = slot.GetComponent<Helio.UI.RectTransform>() ?? slot.AttachComponent<Helio.UI.RectTransform>();
        var (anchorMin, anchorMax, pivot, position, size) = FileRect(node);
        var parent = FrameOf(node.Parent);
        var own = Own(node);
        float[] aMin0 = { anchorMin.x, anchorMin.y }, piv = { pivot.x, pivot.y }, sz = { size.x, size.y };
        float[] across = { anchorMax.x - anchorMin.x, anchorMax.y - anchorMin.y };
        float[] offMin = { position.x - size.x * pivot.x, position.y - size.y * pivot.y };
        float[] spread = { size.x, size.y };
        // a quarter turn of a rect that stretches with its parent cannot be anchored, it stays upright
        if ((own.XAxis != 0 && across[0] != 0f) || (own.YAxis != 1 && across[1] != 0f))
            own = new Frame(0, node.Scale.x, 1, node.Scale.y);
        float[] loA = new float[2], loO = new float[2], hiA = new float[2], hiO = new float[2];
        for (int l = 0; l < 2; l++)
        {
            int j = own.Axis(l);
            float f = own.Factor(l);
            float c1 = -f * piv[l], c2 = f * (1f - piv[l]);
            float lo = MathF.Min(c1, c2), hi = MathF.Max(c1, c2);
            float pivotA = aMin0[j] + piv[j] * across[j], pivotO = offMin[j] + piv[j] * spread[j];
            loA[j] = pivotA + lo * across[l];
            loO[j] = pivotO + lo * spread[l];
            hiA[j] = pivotA + hi * across[l];
            hiO[j] = pivotO + hi * spread[l];
        }
        float[] aMin = new float[2], aMax = new float[2], oMin = new float[2], oMax = new float[2], pivotOut = new float[2], drawn = new float[2];
        for (int j = 0; j < 2; j++)
        {
            int i = parent.Axis(j);
            float p = parent.Factor(j);
            if (p >= 0f)
            {
                aMin[i] = loA[j];
                oMin[i] = loO[j] * p;
                aMax[i] = hiA[j];
                oMax[i] = hiO[j] * p;
            }
            else
            {
                aMin[i] = 1f - hiA[j];
                oMin[i] = hiO[j] * p;
                aMax[i] = 1f - loA[j];
                oMax[i] = loO[j] * p;
            }
        }
        var frame = parent.Then(own);
        for (int l = 0; l < 2; l++)
        {
            pivotOut[frame.Axis(l)] = frame.Factor(l) >= 0f ? piv[l] : 1f - piv[l];
            drawn[frame.Axis(l)] = MathF.Abs(sz[l] * frame.Factor(l));
        }
        rect.AnchorMin.Value = new float2(aMin[0], aMin[1]);
        rect.AnchorMax.Value = new float2(aMax[0], aMax[1]);
        rect.OffsetMin.Value = new float2(oMin[0], oMin[1]);
        rect.OffsetMax.Value = new float2(oMax[0], oMax[1]);
        rect.Pivot.Value = new float2(pivotOut[0], pivotOut[1]);
        UnityWorldUiLayout.Place(node, slot, new float2(drawn[0], drawn[1]));
    }

    // a rect's size in its own units while sizes in the file fix it, the root's from its own size
    internal static float2 Size(UnityWorldNode node)
    {
        float Axis(UnityWorldNode n, string axis, int depth)
        {
            if (n.Rect is not { } r || depth > 64)
                return 0f;
            float size = r["m_SizeDelta"]?[axis]?.Float() ?? 0f;
            float stretch = (r["m_AnchorMax"]?[axis]?.Float() ?? 0f) - (r["m_AnchorMin"]?[axis]?.Float() ?? 0f);
            if (stretch == 0f || n.Parent == null || !n.Parent.InUi)
                return size;
            return Axis(n.Parent, axis, depth + 1) * stretch + size;
        }
        return new float2(Axis(node, "x", 0), Axis(node, "y", 0));
    }

    // the rect's child list is the draw order, the objects come in whatever order the file holds them. one the list
    // cant name stays after the sibling it followed - xlinka
    private static void Order(UnityWorldNode node)
    {
        if (node.Children.Count < 2 || node.Rect?["m_Children"] is not UnitySeq listed || listed.Items.Count == 0)
            return;
        var index = new Dictionary<long, int>(listed.Items.Count);
        for (int i = 0; i < listed.Items.Count; i++)
            index.TryAdd(listed.Items[i].Ref.FileId, i);
        var keyed = new List<(float Key, int Was, UnityWorldNode Child)>(node.Children.Count);
        float last = -1f;
        for (int i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            last = child.Rect != null && index.TryGetValue(child.Rect.FileId, out int at) ? at : last + 0.001f;
            keyed.Add((last, i, child));
        }
        keyed.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Was.CompareTo(b.Was));
        for (int i = 0; i < keyed.Count; i++)
            node.Children[i] = keyed[i].Child;
    }

    // no rect = a point at its position off the parent's pivot, a grid child sits in the cell it gets - xlinka
    private static (float2 AnchorMin, float2 AnchorMax, float2 Pivot, float2 Position, float2 Size) FileRect(UnityWorldNode node)
    {
        var d = node.Rect;
        if (d == null)
        {
            var at = node.Parent?.Rect is { } parent ? Vector2(parent["m_Pivot"], Half) : Half;
            return (at, at, Half, new float2(-node.Position.x, node.Position.y), float2.Zero);
        }
        var pivot = Vector2(d["m_Pivot"], Half);
        if (UnityWorldUiLayout.Cell(node) is { } cell)
        {
            var corner = new float2(0f, 1f);
            var position = new float2(cell.Position.x + cell.Size.x * pivot.x, -cell.Position.y - cell.Size.y * (1f - pivot.y));
            return (corner, corner, pivot, position, cell.Size);
        }
        return (Vector2(d["m_AnchorMin"], Half), Vector2(d["m_AnchorMax"], Half), pivot, Vector2(d["m_AnchoredPosition"], float2.Zero),
            Vector2(d["m_SizeDelta"], new float2(100f, 100f)));
    }

    // a group that ignores the ones above it stops the walk - xlinka
    internal static (float Alpha, bool Interactable) Groups(UnityWorldNode node)
    {
        float alpha = 1f;
        bool interactable = true;
        for (var n = node; n != null && n.InUi; n = n.Parent)
        {
            bool stop = false;
            if (n.Components != null)
                foreach (var g in n.Components)
                {
                    if (!IsGroup(g) || g.Stripped || (g["m_Enabled"]?.Int(1) ?? 1) == 0)
                        continue;
                    alpha *= System.Math.Clamp(g["m_Alpha"]?.Float(1f) ?? 1f, 0f, 1f);
                    interactable &= (g["m_Interactable"]?.Int(1) ?? 1) != 0 && (g["m_BlocksRaycasts"]?.Int(1) ?? 1) != 0;
                    stop |= (g["m_IgnoreParentGroups"]?.Int() ?? 0) != 0;
                }
            if (stop || n.Canvas != null)
                break;
        }
        return (alpha, interactable);
    }

    // one of the package's UI pieces on slot, true when it became something of ours
    public static bool Add(UnityWorldNode node, UnityDocument d, Slot slot, Func<string?, IAssetProvider<TextureAsset>?> picture,
        Func<IAssetProvider<FontSet>> font, UnityUiSprites? sprites)
    {
        if (IsImage(d))
        {
            AddImage(node, d, slot, picture, sprites);
            return true;
        }
        if (IsRawImage(d))
        {
            AddRawImage(node, d, slot, picture);
            return true;
        }
        if (IsText(d) || IsRichText(d))
        {
            AddText(node, d, slot, font);
            return true;
        }
        if (IsButton(d))
        {
            var button = slot.AttachComponent<Helio.UI.Button>();
            button.Interactable.Value = (d["m_Interactable"]?.Int(1) ?? 1) != 0 && Groups(node).Interactable;
            return true;
        }
        if (IsToggle(d))
        {
            var toggle = slot.AttachComponent<Helio.UI.Checkbox>();
            toggle.IsChecked.Value = (d["m_IsOn"]?.Int() ?? 0) != 0;
            toggle.Interactable.Value = (d["m_Interactable"]?.Int(1) ?? 1) != 0 && Groups(node).Interactable;
            return true;
        }
        if (IsSlider(d))
        {
            var slider = slot.AttachComponent<Helio.UI.Slider>();
            slider.Min.Value = d["m_MinValue"]?.Float() ?? 0f;
            slider.Max.Value = d["m_MaxValue"]?.Float(1f) ?? 1f;
            slider.Value.Value = d["m_Value"]?.Float() ?? 0f;
            slider.Direction.Value = (d["m_Direction"]?.Int() ?? 0) >= 2 ? Helio.UI.Layout.LayoutDirection.Vertical : Helio.UI.Layout.LayoutDirection.Horizontal;
            slider.Interactable.Value = (d["m_Interactable"]?.Int(1) ?? 1) != 0 && Groups(node).Interactable;
            return true;
        }
        if (IsMask(d) || IsRectMask(d))
        {
            if ((d["m_Enabled"]?.Int(1) ?? 1) == 0)
                return true;
            // ours puts a plain picture on a slot with none, a rect mask has nothing of its own to show
            bool drawn = slot.GetComponent<Helio.UI.Graphic>() != null || Drawn(node);
            var mask = slot.GetComponent<Helio.UI.Mask>() ?? slot.AttachComponent<Helio.UI.Mask>();
            mask.ShowShape.Value = drawn && (IsRectMask(d) || (d["m_ShowMaskGraphic"]?.Int(1) ?? 1) != 0);
            return true;
        }
        return UnityWorldUiLayout.Add(node, d, slot);
    }

    // picture colour times the control's resting colour, or its disabled one when it takes no press - xlinka
    internal static color Tinted(UnityWorldNode node, UnityDocument graphic, color colour)
    {
        for (var n = node; n != null && n.InUi; n = n.Parent)
        {
            if (n.Components != null)
                foreach (var c in n.Components)
                {
                    if (!Mono(c) || c.Stripped || (c["m_Transition"]?.Int() ?? 0) != 1 || c["m_Colors"] is not { } colours
                        || c["m_TargetGraphic"]?.Ref.FileId is not long id || id == 0 || id != graphic.FileId)
                        continue;
                    bool takes = (c["m_Interactable"]?.Int(1) ?? 1) != 0 && Groups(n).Interactable;
                    var state = Colour(colours[takes ? "m_NormalColor" : "m_DisabledColor"]);
                    float k = colours["m_ColorMultiplier"]?.Float(1f) ?? 1f;
                    return new color(colour.r * MathF.Min(1f, state.r * k), colour.g * MathF.Min(1f, state.g * k), colour.b * MathF.Min(1f, state.b * k),
                        colour.a * MathF.Min(1f, state.a * k));
                }
            if (n.Canvas != null)
                break;
        }
        return colour;
    }

    internal static color Inked(UnityDocument graphic, color tint)
        => graphic["m_Sprite"]?.Ref is { FileId: BuiltinCheck or BuiltinArrow } sprite && string.Equals(sprite.Guid, BuiltinGuid, StringComparison.OrdinalIgnoreCase)
            ? new color(tint.r * BuiltinInk, tint.g * BuiltinInk, tint.b * BuiltinInk, tint.a) : tint;

    internal static float FontSize(UnityDocument text) => (IsRichText(text) ? text["m_fontSize"] : text["m_FontData"]?["m_FontSize"])?.Float(14f) ?? 14f;

    internal static color TextColour(UnityDocument text) => Colour(IsRichText(text) ? text["m_fontColor"] ?? text["m_Color"] : text["m_Color"]);

    private static bool Drawn(UnityWorldNode node)
    {
        if (node.Components != null)
            foreach (var c in node.Components)
                if (IsImage(c) || IsRawImage(c) || IsText(c) || IsRichText(c))
                    return true;
        return false;
    }

    // a sliced one keeps its border at the package's size, texels over the texels a unit holds, and stretches the
    // middle. the built in rounded one is our rounded rect and the built in knob a circle - xlinka
    private static void AddImage(UnityWorldNode node, UnityDocument d, Slot slot, Func<string?, IAssetProvider<TextureAsset>?> picture, UnityUiSprites? sprites)
    {
        // a mask put a plain picture here first, this is the one it stands for
        var image = slot.GetComponent<Helio.UI.Image>() ?? slot.AttachComponent<Helio.UI.Image>();
        var (alpha, _) = Groups(node);
        var tint = Tinted(node, d, Colour(d["m_Color"]));
        image.Tint.Value = new color(tint.r, tint.g, tint.b, tint.a * alpha);
        image.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0 && !EdgeOn(node);
        image.HitTarget.Value = (d["m_RaycastTarget"]?.Int(1) ?? 1) != 0;
        var frame = FrameOf(node);
        var units = frame.Units;
        // a turned or mirrored picture reads the other way, a quarter turn of a picture stays upright
        bool turned = frame.XAxis != 0;
        image.FlipHorizontal.Value = !turned && frame.X < 0f;
        image.FlipVertical.Value = !turned && frame.Y < 0f;
        var reference = d["m_Sprite"]?.Ref ?? default;
        int type = d["m_Type"]?.Int() ?? 0;
        if (string.Equals(reference.Guid, BuiltinGuid, StringComparison.OrdinalIgnoreCase))
        {
            // a rounded built in has a corner about a third of its ten texel border, the knob is round
            if (reference.FileId == BuiltinKnob)
                image.CornerRadius.Value = 1e6f;
            else if (reference.FileId is 10905 or 10907 or 10911)
                image.CornerRadius.Value = 4f * MathF.Min(units.x, units.y) / PixelsMultiplier(d);
            else if (reference.FileId is BuiltinCheck or BuiltinArrow && picture(reference.FileId == BuiltinCheck ? CheckPicture : ArrowPicture) is { } drawn)
            {
                image.Texture.Target = drawn;
                image.PreserveAspect.Value = true;
                image.Tint.Value = Inked(d, image.Tint.Value);
            }
            return;
        }
        // a picture its material shapes by brightness wears the white copy whose alpha is that brightness
        if ((sprites?.Bright(reference.Guid) == true ? picture(reference.Guid + UnityUiSprites.BrightSuffix) : null) is { } bright)
            image.Texture.Target = bright;
        else if (picture(reference.Guid) is { } texture)
            image.Texture.Target = texture;
        var sprite = sprites?.Find(reference);
        if (sprite != null && sprite.Uv != Rect.UnitRect)
            image.UVRect.Value = sprite.Uv;
        image.PreserveAspect.Value = type is 0 or 3 && (d["m_PreserveAspect"]?.Int() ?? 0) != 0;
        if (type is 1 or 2 && sprite != null && sprite.Share != float4.Zero && image.Texture.Target is { } shown)
        {
            var cut = slot.AttachComponent<Helio.UI.Sprite>();
            cut.Texture.Target = shown;
            cut.UVRect.Value = sprite.Uv;
            cut.Borders.Value = sprite.Share;
            cut.FractionalBorders.Value = true;
            cut.TexelSize.Value = sprite.Texels;
            cut.BorderScale.Value = ReferencePixels(node) / (sprite.PixelsPerUnit * PixelsMultiplier(d)) * MathF.Min(units.x, units.y);
            image.Sprite.Target = cut;
            image.NineSlice.Value = true;
        }
        else if (type == 3)
        {
            int method = d["m_FillMethod"]?.Int() ?? 4;
            int origin = d["m_FillOrigin"]?.Int() ?? 0;
            // a bar turned a quarter fills the other way on the canvas, backwards when its axis runs backwards
            image.FillMethod.Value = method switch
            {
                0 => turned ? Helio.UI.ImageFill.Up : Helio.UI.ImageFill.Across,
                1 => turned ? Helio.UI.ImageFill.Across : Helio.UI.ImageFill.Up,
                _ => Helio.UI.ImageFill.Round,
            };
            image.Fill.Value = System.Math.Clamp(d["m_FillAmount"]?.Float(1f) ?? 1f, 0f, 1f);
            bool backwards = method == 0 ? frame.X < 0f : method == 1 && frame.Y < 0f;
            image.FillReversed.Value = method <= 1 ? (origin == 1) != backwards : (d["m_FillClockwise"]?.Int(1) ?? 1) == 0;
        }
    }

    // the file's uv window counts up from the bottom and ours counts down of course. the pool menu toggle marks are
    // these and came in as nothing at all - xlinka
    private static void AddRawImage(UnityWorldNode node, UnityDocument d, Slot slot, Func<string?, IAssetProvider<TextureAsset>?> picture)
    {
        var image = slot.GetComponent<Helio.UI.RawImage>() ?? slot.AttachComponent<Helio.UI.RawImage>();
        var (alpha, _) = Groups(node);
        var tint = Tinted(node, d, Colour(d["m_Color"]));
        image.Tint.Value = new color(tint.r, tint.g, tint.b, tint.a * alpha);
        image.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0 && !EdgeOn(node);
        image.HitTarget.Value = (d["m_RaycastTarget"]?.Int(1) ?? 1) != 0;
        var frame = FrameOf(node);
        bool turned = frame.XAxis != 0;
        image.FlipHorizontal.Value = !turned && frame.X < 0f;
        image.FlipVertical.Value = !turned && frame.Y < 0f;
        if (d["m_Texture"]?.Ref.Guid is { Length: > 0 } guid && picture(guid) is { } texture)
            image.Texture.Target = texture;
        if (d["m_UVRect"] is { } uv)
        {
            float x = uv["x"]?.Float() ?? 0f, y = uv["y"]?.Float() ?? 0f, w = uv["width"]?.Float(1f) ?? 1f, h = uv["height"]?.Float(1f) ?? 1f;
            image.UVRect.Value = new Rect(x, 1f - y - h, w, h);
        }
    }

    private static float PixelsMultiplier(UnityDocument d) => MathF.Max(0.0001f, d["m_PixelsPerUnitMultiplier"]?.Float(1f) ?? 1f);

    // texels a canvas unit stands for, from the root's scaler
    private static float ReferencePixels(UnityWorldNode node)
    {
        var n = node;
        while (n.Parent != null && n.Canvas == null)
            n = n.Parent;
        return n.Scaler?["m_ReferencePixelsPerUnit"]?.Float(100f) ?? 100f;
    }

    // text at the size it draws at. one that sizes itself fits its rect between its smallest and largest size
    private static void AddText(UnityWorldNode node, UnityDocument d, Slot slot, Func<IAssetProvider<FontSet>> font)
    {
        bool rich = IsRichText(d);
        UnityNode? data = rich ? d.Body : d["m_FontData"];
        float units = UnitsOf(node).y;
        var text = slot.AttachComponent<Helio.UI.Text>();
        text.Font.Target = font();
        text.Content.Value = (rich ? d["m_text"] : d["m_Text"])?.Text ?? string.Empty;
        float size = FontSize(d);
        bool fits = (rich ? d["m_enableAutoSizing"] : data?["m_BestFit"])?.Int() is 1;
        if (fits)
        {
            float largest = (rich ? d["m_fontSizeMax"] : data?["m_MaxSize"])?.Float(size) ?? size;
            float smallest = (rich ? d["m_fontSizeMin"] : data?["m_MinSize"])?.Float(0f) ?? 0f;
            // a zero floor shrinks a long line to nothing so that one stops at a tenth of the largest. a set floor
            // is kept, a tablet label with a 600 ceiling and 18 floor drew at 60 and ran out of its row - xlinka
            smallest = System.Math.Clamp(smallest > 0f ? smallest : largest * 0.1f, 0f, largest);
            text.Size.Value = largest * units;
            text.AutoSizeFloor.Value = smallest * units;
            text.AutoSizeHorizontal.Value = true;
            text.AutoSizeVertical.Value = true;
        }
        else
        {
            text.Size.Value = size * units;
        }
        var colour = Tinted(node, d, TextColour(d));
        text.Color.Value = new color(colour.r, colour.g, colour.b, colour.a * Groups(node).Alpha);
        text.RichText.Value = rich || (data?["m_RichText"]?.Int(1) ?? 1) != 0;
        text.TrueTagColors.Value = true;
        if (rich)
        {
            // newer wrap mode, 0 none 1 normal 2 keep spaces 3 keep spaces without wrapping - xlinka
            text.WordWrap.Value = d["m_TextWrappingMode"]?.Int() is { } mode ? mode is 1 or 2 : (d["m_enableWordWrapping"]?.Int(1) ?? 1) != 0;
            int overflow = d["m_overflowMode"]?.Int() ?? 0;
            text.Ellipsis.Value = overflow == 1;
            text.ClipToRect.Value = overflow is 2 or 3;
        }
        else
        {
            text.WordWrap.Value = (data?["m_HorizontalOverflow"]?.Int() ?? 0) == 0;
            text.ClipToRect.Value = (data?["m_VerticalOverflow"]?.Int() ?? 0) == 0 && fits;
        }
        var (horizontal, vertical) = rich ? RichAlignment(d) : Alignment(data?["m_Alignment"]?.Int() ?? 0);
        text.HorizontalAlignment.Value = horizontal;
        text.VerticalAlignment.Value = vertical;
        text.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0 && !EdgeOn(node);
    }

    // slider handle anchors collapse to a point so offsets must take up the track width - xlinka
    public static void Link(UnityDocument d, Slot slot, Func<long, Slot?> slotOf, Func<long, UnityWorldNode?> nodeOf)
    {
        if (IsToggle(d) && slot.GetComponent<Helio.UI.Checkbox>() is { } toggle && slotOf(d["graphic"]?.Ref.FileId ?? 0) is { } check)
            toggle.CheckMark.DriveTarget(check.ActiveSelf);
        if (IsSlider(d) && slot.GetComponent<Helio.UI.Slider>() is { } slider)
        {
            long handleId = d["m_HandleRect"]?.Ref.FileId ?? 0;
            if (slotOf(handleId)?.GetComponent<Helio.UI.RectTransform>() is { } handle)
            {
                if (nodeOf(handleId) is { } handleNode && Across(handleNode, slider.Direction.Value == Helio.UI.Layout.LayoutDirection.Vertical) is { } across)
                {
                    bool vertical = slider.Direction.Value == Helio.UI.Layout.LayoutDirection.Vertical;
                    var min = handle.OffsetMin.Value;
                    var max = handle.OffsetMax.Value;
                    float half = across * 0.5f;
                    if (vertical)
                    {
                        min.x -= half;
                        max.x += half;
                    }
                    else
                    {
                        min.y -= half;
                        max.y += half;
                    }
                    handle.OffsetMin.Value = min;
                    handle.OffsetMax.Value = max;
                    slider.HandleBias.Value = vertical ? new float2(0.5f, 0f) : new float2(0f, 0.5f);
                }
                slider.HandleMinAnchor.DriveTarget(handle.AnchorMin);
                slider.HandleMaxAnchor.DriveTarget(handle.AnchorMax);
            }
            if (slotOf(d["m_FillRect"]?.Ref.FileId ?? 0)?.GetComponent<Helio.UI.RectTransform>() is { } fill)
                slider.FillMaxAnchor.DriveTarget(fill.AnchorMax);
        }
        UnityWorldUiControls.Link(d, slot, slotOf, nodeOf);
    }

    // the size of the handle's parent across the track, in canvas units, while it is fixed by sizes in the file
    private static float? Across(UnityWorldNode handle, bool vertical)
    {
        var area = handle.Parent;
        if (area?.Rect == null)
            return null;
        string axis = vertical ? "x" : "y";
        float? Local(UnityWorldNode n)
        {
            if (n.Rect is not { } r)
                return null;
            float size = r["m_SizeDelta"]?[axis]?.Float() ?? 0f;
            if (n.Canvas != null)
                return size;
            float stretch = (r["m_AnchorMax"]?[axis]?.Float() ?? 0f) - (r["m_AnchorMin"]?[axis]?.Float() ?? 0f);
            if (stretch == 0f)
                return size;
            return n.Parent != null && Local(n.Parent) is { } parent ? parent * stretch + size : null;
        }
        if (Local(area) is not { } local)
            return null;
        var units = UnitsOf(area);
        return local * (vertical ? units.x : units.y);
    }

    private static float2 Vector2(UnityNode? v, float2 fallback)
        => v == null ? fallback : new float2(v["x"]?.Float(fallback.x) ?? fallback.x, v["y"]?.Float(fallback.y) ?? fallback.y);

    // the files colours are sRGB numbers and canvas tints are linear, see DashTheme. left raw a dark panel comes in as
    // a light grey. scripts convert the same way where they read and write a tint - xlinka
    internal static color Colour(UnityNode? c)
        => c == null ? new color(1f, 1f, 1f, 1f)
            : new color(c["r"]?.Float(1f) ?? 1f, c["g"]?.Float(1f) ?? 1f, c["b"]?.Float(1f) ?? 1f, c["a"]?.Float(1f) ?? 1f).ToLinear();

    // the plain text's nine places, upper left to lower right
    private static (Helio.UI.TextHorizontalAlignment, Helio.UI.TextVerticalAlignment) Alignment(int anchor)
        => ((anchor % 3) switch { 1 => Helio.UI.TextHorizontalAlignment.Center, 2 => Helio.UI.TextHorizontalAlignment.Right, _ => Helio.UI.TextHorizontalAlignment.Left },
            (anchor / 3) switch { 1 => Helio.UI.TextVerticalAlignment.Middle, 2 => Helio.UI.TextVerticalAlignment.Bottom, _ => Helio.UI.TextVerticalAlignment.Top });

    // the rich text keeps its two halves as flags, an older file both in one number
    private static (Helio.UI.TextHorizontalAlignment, Helio.UI.TextVerticalAlignment) RichAlignment(UnityDocument d)
    {
        int h = d["m_HorizontalAlignment"]?.Int() ?? 0, v = d["m_VerticalAlignment"]?.Int() ?? 0;
        int both = d["m_textAlignment"]?.Int() ?? 65535;
        if (h == 0 && v == 0 && both != 65535)
        {
            h = both & 0xFF;
            v = both & 0xFF00;
        }
        var horizontal = h switch
        {
            2 => Helio.UI.TextHorizontalAlignment.Center,
            4 => Helio.UI.TextHorizontalAlignment.Right,
            8 or 16 => Helio.UI.TextHorizontalAlignment.Justify,
            32 => Helio.UI.TextHorizontalAlignment.Center,
            _ => Helio.UI.TextHorizontalAlignment.Left,
        };
        var vertical = v switch
        {
            512 or 4096 => Helio.UI.TextVerticalAlignment.Middle,
            1024 or 2048 => Helio.UI.TextVerticalAlignment.Bottom,
            _ => Helio.UI.TextVerticalAlignment.Top,
        };
        return (horizontal, vertical);
    }
}
