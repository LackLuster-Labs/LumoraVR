// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed class ImageImportPanel : ImportPanel
{
    protected override LocaleText TitleText => ImportLocale.ImageTitle;

    protected override void OpenRoot(UIBuilder ui)
    {
        var body = SetupSection(ui, ImportLocale.ImageQuestion, backButton: false);
        SetupGrid(body);
        GridButton(body, ImportLocale.Regular, RunImport, primary: true, icon: "image");
        GridButton(body, ImportLocale.ImageSkybox, AsSkybox, icon: "worlds");
        GridButton(body, ImportLocale.ImageCubemap, AsCubemap, icon: "material");
        GridButton(body, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
    }

    public void RunImport()
    {
        if (!CanInteract || RefuseSpawn()) return;
        Logger.Debug($"ImageImportPanel: importing {Paths.Count} file(s)");

        int rowSize = (int)MathF.Max(1f, MathF.Ceiling(MathF.Sqrt(Paths.Count)));
        int index = 0;
        var basePos = Slot.GlobalPosition;
        var baseRot = Slot.GlobalRotation;
        var handler = ImportHandlers.Image;
        var target = ResolveTargetWorld();

        foreach (var file in Paths)
        {
            var s = target.AddSpawnSlot(target.RootSlot, Path.GetFileName(file) ?? file);
            var offset = ImportDispatcher.GridOffset(ref index, rowSize);
            s.GlobalPosition = basePos + baseRot * offset;
            s.GlobalRotation = baseRot;
            s.GlobalScale = float3.One;

            if (handler != null)
            {
                var pathCaptured = file;
                _ = handler.ImportAsync(s, pathCaptured);
            }
            else
            {
                var label = s.AttachComponent<TextRenderer>();
                label.Text.Value = Path.GetFileName(file) ?? file;
                label.Size.Value = 0.08f;
                s.AttachComponent<Grabbable>().AllowGrab.Value = true;
            }
        }

        Slot.Destroy();
    }

    public void AsSkybox()
    {
        if (!CanInteract || RefuseSpawn()) return;
        if (Paths.Count == 0) { Slot.Destroy(); return; }

        var file = Paths[0];
        if (Paths.Count > 1)
            Logger.Log($"ImageImportPanel: a world has one sky; using {Path.GetFileName(file)} and ignoring {Paths.Count - 1} other file(s)");

        var target = ResolveTargetWorld();
        var slot = target.AddSpawnSlot(target.RootSlot, Path.GetFileNameWithoutExtension(file) ?? "Skybox");

        var cubemap = slot.AttachComponent<StaticCubemap>();
        cubemap.Layout.Value = CubemapLayout.Auto;
        var skybox = slot.AttachComponent<Skybox>();
        skybox.Cubemap.Target = cubemap;
        skybox.MakeActive();

        AssignPicture(cubemap, file);
        Slot.Destroy();
    }

    // a ball carrying the cubemap. held to a cubemap field it hands the cubemap over and shows the picture as a
    // window into it that turns with the ball -xlinka
    public void AsCubemap()
    {
        if (!CanInteract || RefuseSpawn()) return;

        int rowSize = (int)MathF.Max(1f, MathF.Ceiling(MathF.Sqrt(Paths.Count)));
        int index = 0;
        var basePos = Slot.GlobalPosition;
        var baseRot = Slot.GlobalRotation;
        var target = ResolveTargetWorld();

        foreach (var file in Paths)
        {
            var s = target.AddSpawnSlot(target.RootSlot, Path.GetFileNameWithoutExtension(file) ?? "Cubemap");
            var offset = ImportDispatcher.GridOffset(ref index, rowSize) * BallSpacing;
            s.GlobalPosition = basePos + baseRot * offset;
            s.GlobalRotation = baseRot;
            s.GlobalScale = float3.One;
            AssignPicture(BuildBall(s), file);
        }

        Slot.Destroy();
    }

    private const float BallRadius = 0.1f;
    private const float BallSpacing = 0.3f;

    private static StaticCubemap BuildBall(Slot slot)
    {
        var cubemap = slot.AttachComponent<StaticCubemap>();
        cubemap.Layout.Value = CubemapLayout.Auto;

        var mesh = slot.AttachComponent<SphereMesh>();
        mesh.Radius.Value = BallRadius;
        mesh.Segments.Value = 48;
        mesh.Rings.Value = 24;

        var collider = slot.AttachComponent<SphereCollider>();
        collider.Radius.Value = BallRadius;
        collider.Type.Value = ColliderType.Trigger;

        // seen from outside, so the inner faces are the culled ones
        var material = slot.AttachComponent<PanoramaMaterial>();
        material.Cubemap.Target = cubemap;
        material.Mapping.Value = PanoramaMapping.View;
        material.Culling.Value = Culling.Back;
        material.BlendMode.Value = BlendMode.Opaque;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;

        slot.AttachComponent<Grabbable>();
        return cubemap;
    }

    // the cubemap owns the task not this dialog, a deleted skybox cancels at the hop back so no destroyed check - xlinka
    private static void AssignPicture(StaticCubemap cubemap, string file)
    {
        cubemap.StartTask(async () =>
        {
            await WorldContext.ToBackground();

            string uri = file;
            var db = Engine.Current?.LocalDB;
            if (db != null)
            {
                var imported = await db.ImportLocalAssetAsync(file, LocalDB.ImportLocation.Copy);
                if (!string.IsNullOrEmpty(imported))
                    uri = imported;
            }

            await WorldContext.ToWorld();
            cubemap.URL.Value = new Uri(uri);
        });
    }
}
