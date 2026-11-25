// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Threading.Tasks;

namespace Lumora.Core.Components.Import;

public sealed class ModelImportRequest
{
    public float Scale = 1f;
    public bool AutoScale;
    public ModelMaterialType Material = ModelMaterialType.Lit;
    public bool Colliders = true;

    // whether generated colliders block a walking body. off by default cos an import is a prop way more often than a
    // floor
    // and a prop you cant walk through is a wall shaped like a chair. on for buildings
    public bool SolidToPeople;
    public bool Grabbable = true;
    public bool Scalable = true;
    public bool ImportAtOrigin;
    public bool ImportVertexColors;
    public bool ImportAlbedoColor = true;
    public bool ImportEmissive = true;
    public bool MakeDualSided;
    public int MaxTextureSize = -1;
    public bool ForceNoMipMaps;

    // on by default, a model with no animation channels extracts nothing so it costs those files nothing
    public bool ImportAnimations = true;

    public bool FitColliders;
    public bool ImportLights;
    public bool ImportCameras;
    public bool AssetsOnly;
    public bool MatchTexturesByName;
    public bool AvatarSetup;
    public ModelAssetPlacement AssetPlacement = ModelAssetPlacement.WithParts;
    public bool ShareAssets;

    // material kind per material by the files material name, unnamed ones take Material
    public Dictionary<string, ModelMaterialType>? MaterialTypes;

    // if set the handler imports with exactly these instead of mapping the fields above
    public Lumora.Core.Assets.ModelImportSettings? Settings;

    // slot scale = the chosen unit unless the import fits to a height, Auto Scale, Humanoid, any .vrm
    // scaling the slot as well stands a "Humanoid" model 1.8 x 1.8 = 3.24 m bloody tall -xlinka
    public float TargetScaleFor(string path)
    {
        bool vrm = string.Equals(System.IO.Path.GetExtension(path), ".vrm", System.StringComparison.OrdinalIgnoreCase);
        return AutoScale || vrm ? 1f : Scale;
    }

    public Lumora.Core.Assets.ModelImportSettings ToSettings(string path)
    {
        bool vrm = string.Equals(System.IO.Path.GetExtension(path), ".vrm", System.StringComparison.OrdinalIgnoreCase);
        return new Lumora.Core.Assets.ModelImportSettings
        {
            // AutoScale -> rescale to a standard height, else take the unit scale verbatim
            Scale = Scale,
            PreferFileUnits = true,
            Rescale = vrm || AutoScale,
            Center = vrm || AutoScale,
            TargetHeight = vrm ? 1.7f : 1.8f,
            GenerateColliders = Colliders,
            FitColliders = FitColliders,
            SolidToPeople = SolidToPeople,
            Grabbable = Grabbable,
            Scalable = Scalable,
            Material = Material,
            MaterialTypes = MaterialTypes,
            VertexColors = ImportVertexColors,
            MakeDualSided = MakeDualSided,
            ImportAlbedoColor = ImportAlbedoColor,
            ImportEmissive = ImportEmissive,
            ForceNoMipMaps = ForceNoMipMaps,
            MaxTextureSize = MaxTextureSize,
            ImportAnimations = !vrm && ImportAnimations,
            IsAvatarImport = vrm,
            SetupIK = vrm || AvatarSetup,
            OpenAvatarStudio = AvatarSetup,
            ImportLights = ImportLights,
            ImportCameras = ImportCameras,
            AssetsOnly = AssetsOnly,
            MatchTexturesByName = MatchTexturesByName,
            AssetPlacement = AssetPlacement,
            ShareAssets = ShareAssets,
        };
    }
}

public interface IImageImportHandler
{
    Task ImportAsync(Slot slot, string path);
}

public interface IModelImportHandler
{
    Task ImportAsync(Slot slot, string path, ModelImportRequest request);
}

// source is a file path OR a URL, a video plays from either, so the handler never gets a path that had to download first
public interface IVideoImportHandler
{
    Task ImportAsync(Slot slot, string source, VideoImportOptions options);
}

public interface IClipboardPasteHandler
{
    // OS clipboard into the focused world
    void Paste();
}

public static class ImportHandlers
{
    public static IImageImportHandler? Image { get; set; }
    public static IModelImportHandler? Model { get; set; }
    public static IVideoImportHandler? Video { get; set; }

    // platform clipboard bridge, null until the platform layer registers it -xlinka
    public static IClipboardPasteHandler? Clipboard { get; set; }
}
