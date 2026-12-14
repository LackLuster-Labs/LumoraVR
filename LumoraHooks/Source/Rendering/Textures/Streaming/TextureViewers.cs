// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;

namespace Lumora.Godot.Hooks;

// Unknown texture users count as visible. Follow mirror, portal and camera viewers up to MaxDepth so unobserved camera cycles eventually stop. Main thread. - xlinka
internal sealed class TextureViewers
{
    public const int MaxDepth = 3;

    private static readonly List<IViewCapture> Captures = new();

    public static void Watch(IViewCapture capture, bool on)
    {
        if (!on)
            Captures.Remove(capture);
        else if (!Captures.Contains(capture))
            Captures.Add(capture);
    }

    // every capture drawing now, for texture streaming
    public static void AddStreamViews(List<TextureStreamView> into)
    {
        for (int i = 0; i < Captures.Count; i++)
            Captures[i].AddStreamViews(into);
    }

    // 0 outside the view
    public static float ShareIn(in Transform3D camera, in Projection projection, float far, in Vector3 centre, float radius)
    {
        var view = camera.AffineInverse() * centre;
        if (view.LengthSquared() <= radius * radius)
            return 1f;
        if (-view.Z - radius > far)
            return 0f;
        var clip = projection * new Vector4(view.X, view.Y, view.Z, 1f);
        if (!(clip.W > 1e-5f))
            return 0f;
        float w = clip.W;
        float rx = radius * Mathf.Abs(projection.X.X) / w;
        float ry = radius * Mathf.Abs(projection.Y.Y) / w;
        float nx = clip.X / w;
        float ny = clip.Y / w;
        if (!float.IsFinite(nx) || !float.IsFinite(ny) || Mathf.Abs(nx) > 1f + rx || Mathf.Abs(ny) > 1f + ry)
            return 0f;
        return Mathf.Clamp(ry, 1e-4f, 1f);
    }

    // never counted as a watcher of itself
    public object? Self;

    // filmed views between the nearest watcher and an eye, 0 for an eye, int.MaxValue for none
    public int Depth { get; private set; } = int.MaxValue;

    private const double RescanSeconds = 0.5;
    // past this many radii away a screen is a few pixels
    private const float SmallestSeen = 0.004f;
    private const float AlwaysNearMetres = 2f;
    private const float ViewMarginDegrees = 12f;

    private readonly List<MeshRenderer> _renderers = new();
    private bool _unknown = true;
    private double _scannedAt = double.NegativeInfinity;

    // biggest share of view height any user takes, from the last InView that saw one
    public float LargestShare { get; private set; }

    public void Forget()
    {
        _renderers.Clear();
        _unknown = true;
        _scannedAt = double.NegativeInfinity;
    }

    // holders that only fill or play the texture and never show it
    public System.Func<Component, bool>? IgnoreHolder;

    public bool InView(IAsset? asset)
    {
        double now = global::Godot.Time.GetTicksMsec() / 1000.0;
        if (now >= _scannedAt + RescanSeconds)
        {
            _scannedAt = now;
            Find(asset);
        }
        LargestShare = 1f;
        Depth = 0;
        // no known holder shows it, still films but nothing gets watched through it
        if (_unknown)
        {
            Depth = MaxDepth;
            return true;
        }

        var viewer = Helpers.RenderHelper.ViewerCamera?.Invoke();
        if (viewer == null || !GodotObject.IsInstanceValid(viewer) || !viewer.IsInsideTree())
            viewer = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root?.GetCamera3D();
        if (viewer == null || !GodotObject.IsInstanceValid(viewer) || !viewer.IsInsideTree())
            return true;
        int depth = int.MaxValue;

        var eye = viewer.GlobalTransform;
        var forward = -eye.Basis.Z.Normalized();
        Helpers.ViewerLens.Watch();
        float halfView = Helpers.ViewerLens.HalfAngle + Mathf.DegToRad(ViewMarginDegrees);
        float tanHalfV = Helpers.ViewerLens.TanHalfHeight;

        bool seen = false;
        float largest = 0f;
        foreach (var renderer in _renderers)
        {
            if (renderer.IsDestroyed || !renderer.Enabled || renderer.Slot is not { IsActive: true })
                continue;
            var world = renderer.World;
            if (world == null || world.Focus == World.WorldFocus.Background)
                continue;
            // a dash or overlay has its own camera
            if (world.IsUserspace || world.Focus != World.WorldFocus.Focused)
            {
                LargestShare = 1f;
                return true;
            }
            if (renderer.Hook is not IDrawnInstance drawn || drawn.DrawnInstance is not { } instance)
            {
                LargestShare = 1f;
                return true;
            }
            if (!instance.IsVisibleInTree())
                continue;
            var box = instance.GlobalTransform * instance.GetAabb();
            var centre = box.GetCenter();
            float radius = box.Size.Length() * 0.5f;
            var toward = centre - eye.Origin;
            float distance = toward.Length();
            if (distance <= radius)
            {
                LargestShare = 1f;
                return true;
            }
            bool near = distance <= radius + AlwaysNearMetres;
            float off = Mathf.Acos(Mathf.Clamp(toward.Dot(forward) / distance, -1f, 1f));
            if ((!near && radius / distance < SmallestSeen) || off - Mathf.Asin(Mathf.Min(1f, radius / distance)) > halfView)
            {
                if (SeenElsewhere(centre, radius, instance.Layers, ref largest, ref depth))
                    seen = true;
                continue;
            }
            if (near)
            {
                LargestShare = 1f;
                return true;
            }
            seen = true;
            depth = 0;
            largest = Mathf.Max(largest, radius / (distance * tanHalfV));
        }
        LargestShare = seen ? Mathf.Min(1f, largest) : 0f;
        Depth = seen ? depth : int.MaxValue;
        return seen;
    }

    // nearest to an eye wins
    private bool SeenElsewhere(in Vector3 centre, float radius, uint layers, ref float largest, ref int depth)
    {
        bool any = false;
        for (int i = 0; i < Captures.Count; i++)
        {
            var capture = Captures[i];
            int at = capture.Depth;
            if (at >= MaxDepth || ReferenceEquals(capture, Self))
                continue;
            float share = capture.Share(centre, radius, layers, Self);
            if (!(share > 0f))
                continue;
            any = true;
            largest = Mathf.Max(largest, share);
            depth = System.Math.Min(depth, at + 1);
        }
        return any;
    }

    // any capture but the asker, watched or not, since a mirror filmed by a camera has to fill its whole glass
    public static bool DrawnElsewhere(in Vector3 centre, float radius, uint layers, IViewCapture asker)
    {
        for (int i = 0; i < Captures.Count; i++)
        {
            var capture = Captures[i];
            if (!ReferenceEquals(capture, asker) && capture.Share(centre, radius, layers, asker) > 0f)
                return true;
        }
        return false;
    }

    // the most pixels a glass spans in any capture but the asker
    public static float GlassPixelsElsewhere(in Transform3D glass, Vector2 size, uint layers, IViewCapture asker)
    {
        float most = 0f;
        for (int i = 0; i < Captures.Count; i++)
        {
            var capture = Captures[i];
            if (!ReferenceEquals(capture, asker))
                most = Mathf.Max(most, capture.GlassPixels(glass, size, layers, asker));
        }
        return most;
    }

    // renderers using a material that binds this texture
    private void Find(IAsset? asset)
    {
        _renderers.Clear();
        _unknown = true;
        if ((asset as Asset)?.Owner is not IAssetProvider provider)
            return;
        bool any = false;
        bool kept = false;
        // guest refs change on the bloody sync thread, a set caught mid-change is read again next time
        try
        {
            foreach (var reference in provider.References)
            {
                var holder = OwnerOf(reference);
                if (holder != null && IgnoreHolder?.Invoke(holder) == true)
                    continue;
                if (holder != null && OnlyKeeps(holder))
                {
                    kept = true;
                    continue;
                }
                if (holder is not IAssetProvider material)
                    return;
                foreach (var materialReference in material.References)
                {
                    var wearer = OwnerOf(materialReference);
                    // a UI graphic is drawn by its canvas chunk and the chunk's renderer has the material too
                    if (wearer is Helio.UI.Graphic)
                        continue;
                    if (wearer != null && OnlyKeeps(wearer))
                    {
                        kept = true;
                        continue;
                    }
                    if (wearer is not MeshRenderer renderer)
                        return;
                    if (!_renderers.Contains(renderer))
                        _renderers.Add(renderer);
                    any = true;
                }
            }
        }
        catch (System.InvalidOperationException)
        {
            _renderers.Clear();
            return;
        }
        _unknown = !any && !kept;
    }

    // holders that only keep a texture loaded or read its size, never show it
    private static bool OnlyKeeps(Component holder)
    {
        if (holder is TextureSizeValue)
            return true;
        var type = holder.GetType();
        if (!type.IsGenericType)
            return false;
        var open = type.GetGenericTypeDefinition();
        return open == typeof(AssetHolder<>) || open == typeof(AssetLoadTally<>);
    }

    public static Component? OwnerOf(IAssetRef reference)
    {
        IWorldElement? at = reference as IWorldElement;
        for (int i = 0; i < 4 && at != null; i++)
        {
            if (at is Component component)
                return component;
            at = (at as Lumora.Core.Networking.Sync.SyncElement)?.Parent ?? (at as Worker)?.Parent;
        }
        return null;
    }
}
