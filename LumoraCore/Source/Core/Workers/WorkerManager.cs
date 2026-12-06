// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Networking;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public class WorkerManager
{
    public readonly World World;

    private SyncArray<string> indexTable;
    private Dictionary<string, int> nameToIndex;
    private List<Type> types;
    private HashSet<string> typesToRegister;

    // a joiner holds this table as of its slice, a later type reaches it in a delta replayed only once running
    // while a slice encodes an index at or past this goes out by name. sync thread only, reset after the slice -xlinka
    internal int NameIndexesFrom = int.MaxValue;
    internal SyncElement TypeTable => indexTable;
    internal int TypeCount => types.Count;

    public WorkerManager(World world)
    {
        World = world;
        nameToIndex = new Dictionary<string, int>();
        types = new List<Type>();
        typesToRegister = new HashSet<string>();
        
        indexTable = new SyncArray<string>();
        indexTable.Initialize(world, world.RootSlot);
        indexTable.EndInitPhase();
        indexTable.DataWritten += NewIndexes;
        
        if (world.IsAuthority)
        {
            // Index 0 is reserved for null/unknown types
            indexTable.Append("");
        }
    }

    // authority bookkeeping not a world edit, freeze-exempt or every new type throws every bloody frame -xlinka
    public void RegisterTypes()
    {
        if (!World.IsAuthority || typesToRegister.Count == 0)
        {
            return;
        }

        using (World.DataModelPermissions?.EnterSystemBypass())
        {
            foreach (string typeName in typesToRegister)
            {
                RegisterType(typeName);
            }
        }
        typesToRegister.Clear();
    }

    public void InformOfTypeUse(Type type)
    {
        if (World.IsAuthority && !nameToIndex.ContainsKey(type.FullName!))
        {
            typesToRegister.Add(type.FullName!);
        }
    }

    private void NewIndexes(SyncArray<string> sender, int startIndex, int length)
    {
        for (int i = 0; i < length; i++)
        {
            int index = startIndex + i;

            // known indices skip, a full-snapshot delta resends all entries
            if (index < types.Count)
                continue;

            if (index == 0)
            {
                types.Add(null!);
                continue;
            }

            string typeName = sender[index];
            Type type = GetType(typeName);
            nameToIndex[typeName] = index;
            types.Add(type);
        }
    }

    public int GetIndex(Type type)
    {
        int value = 0;
        nameToIndex.TryGetValue(type.FullName!, out value);
        if (value == 0)
        {
            InformOfTypeUse(type);
        }
        return value;
    }

    private int RegisterType(string typeName)
    {
        int count = indexTable.Count;
        indexTable.Append(typeName);
        return count;
    }

    public void EncodeType(BinaryWriter writer, Type type)
    {
        int index = GetIndex(type);
        if (index >= NameIndexesFrom)
            index = 0;
        writer.Write7BitEncoded((ulong)index);
        if (index == 0)
        {
            // Type not in index table yet, write full name
            writer.Write(type.FullName!);
        }
    }

    public Type DecodeType(BinaryReader reader)
    {
        int index = (int)reader.Read7BitEncoded();

        // record arrived before the table entry it names. not corrupt, early, throw the kind of failure a pending
        // record waits out, it decodes once the entry lands -xlinka
        if (index >= types.Count)
        {
            throw new InvalidOperationException($"Unknown type index: {index}, total known indexes: {types.Count}");
        }

        if (index > 0)
        {
            Type resolved = types[index];
            if (resolved == null)
            {
                // null here usually means the assembly wasnt loaded at type table sync. retry, one early miss drops
                // every component of that type for the worlds life and orphans child slots. still null = a host type
                // absent here -xlinka
                string name = indexTable[index];
                resolved = GetType(name);
                if (resolved != null)
                    types[index] = resolved;
            }
            return resolved!;
        }

        // Index 0 means type name follows
        string typeName = reader.ReadString();
        Type type = GetType(typeName);
        InformOfTypeUse(type);
        return type;
    }

    public static T Instantiate<T>() where T : IWorker, new()
    {
        return new T();
    }

    public static IWorker Instantiate(Type type)
    {
        try
        {
            return (IWorker)Activator.CreateInstance(type)!;
        }
        catch (Exception ex)
        {
            throw new Exception($"Could not make an instance: {ex}", ex);
        }
    }

    public static IWorker Instantiate(string typename)
    {
        try
        {
            return Instantiate(GetType(typename));
        }
        catch (Exception innerException)
        {
            throw new Exception($"Could not make an instance of {typename}", innerException);
        }
    }

    // process-wide cache, hits only. a miss may resolve once its assembly loads so null is never cached -xlinka
    private static readonly Dictionary<string, Type> _typeCache = new();

    // add an entry whenever a persisted component class is renamed
    // guarded by _typeCache's lock, a rename decides which cache key a lookup lands on
    private static readonly Dictionary<string, string> _renamedTypes = new()
    {
        ["Lumora.Core.Components.Assets.VideoTextureProvider"] = "Lumora.Core.Components.Assets.VideoProvider",
        ["Lumora.Core.Components.CameraPortal"] = "Lumora.Core.Components.PlanarView",
        ["Lumora.Core.Components.CameraPortal+Mode"] = "Lumora.Core.Components.PlanarView+ViewKind",
        ["Lumora.Core.Components.Meshes.ConstrainedDelaunayMesh"] = "Lumora.Core.Components.Meshes.PolygonMesh",
        ["Lumora.Core.Components.Meshes.TubeBoxMesh"] = "Lumora.Core.Components.Meshes.BoxEdgesMesh",
        ["Lumora.Core.Components.Meshes.SlotSegmentMesh"] = "Lumora.Core.Components.Meshes.SlotLinkMesh",
        ["Lumora.Core.Components.Meshes.MultiSegmentMesh"] = "Lumora.Core.Components.Meshes.SegmentListMesh",
        ["Lumora.Core.Assets.GradientStripTexture"] = "Lumora.Core.Assets.GradientRampTexture",
        ["Lumora.Core.Assets.GradientStripTexture+StripOrientation"] = "Lumora.Core.Assets.GradientRampTexture+StripOrientation",
        ["Lumora.Core.Components.MeshRendererMaterialRelay"] = "Lumora.Core.Components.RendererMaterialLink",
        ["Lumora.Core.Components.ParticleBirthSubEmitter"] = "Lumora.Core.Components.ParticleSpawnOnBirth",
        ["Lumora.Core.Components.ParticleDeathSubEmitter"] = "Lumora.Core.Components.ParticleSpawnOnDeath",
        ["Lumora.Core.Components.ParticleImpactSubEmitter"] = "Lumora.Core.Components.ParticleSpawnOnImpact",
        ["Lumora.Core.Components.ParticleLifetimeSubEmitter"] = "Lumora.Core.Components.ParticleSpawnWhileAlive",
        ["Lumora.Simulation.Particles.Emitters.CircleEmitterAlignment"] = "Lumora.Simulation.Particles.Emitters.CirclePlane",
        ["Lumora.Simulation.Particles.Emitters.MeshEmissionSource"] = "Lumora.Simulation.Particles.Emitters.MeshEmitSource",
        ["Lumora.Simulation.Particles.Emitters.MeshEmitterDirection"] = "Lumora.Simulation.Particles.Emitters.MeshEmitDirection",
        ["Lumora.Simulation.Particles.Emitters.CircleEmitterDirection"] = "Lumora.Core.Components.CircleEmitDirection",
        ["Lumora.Simulation.Particles.Emitters.CylinderEmitterDirection"] = "Lumora.Core.Components.CylinderEmitDirection",
        ["Lumora.Simulation.Particles.Emitters.CylinderEmitterCapsDirection"] = "Lumora.Core.Components.CylinderCapDirection",
        ["Lumora.Simulation.Particles.Emitters.LineEmitterDirection"] = "Lumora.Core.Components.LineEmitDirection",
        ["Lumora.Simulation.Particles.Emitters.ConeEmitterDirection"] = "Lumora.Core.Components.ConeEmitDirection",
        ["Lumora.Simulation.Particles.Modules.ParticleForceMode"] = "Lumora.Core.Components.ForceApply",
        ["Lumora.Simulation.Particles.Modules.RadialForceMode"] = "Lumora.Core.Components.ForceFalloff",
        ["Lumora.Simulation.Particles.Modules.FlipbookLayout"] = "Lumora.Core.Components.FlipbookFrames",
        ["Lumora.Simulation.Particles.Modules.SubEmissionDirectionMode"] = "Lumora.Core.Components.SpawnDirection",
        ["Lumora.Core.Components.Avatar.AvatarObjectSlot"] = "Lumora.Core.Components.Avatar.AvatarSocket",
        ["Lumora.Core.Components.Avatar.AvatarPoseSmoothLerp"] = "Lumora.Core.Components.Avatar.PoseSmoother",
        ["Lumora.Core.Components.Avatar.AvatarPoseNode"] = "Lumora.Core.Components.Avatar.AvatarPoseDriver",
        ["Lumora.Core.Components.Avatar.AvatarManager"] = "Lumora.Core.Components.Avatar.AvatarEquipManager",
        ["Lumora.Core.Components.Avatar.AvatarRoot"] = "Lumora.Core.Components.Avatar.AvatarForm",
        ["Lumora.Core.Components.Avatar.BipedRig"] = "Lumora.Core.Components.Avatar.HumanoidRig",
        ["Lumora.Core.Components.Avatar.HandPoser"] = "Lumora.Core.Components.Avatar.HandPoseDriver",
        ["Lumora.Core.Components.Avatar.AvatarFingerPoseInfo"] = "Lumora.Core.Components.Avatar.UserHandPoseInfo",
        ["Lumora.Core.Components.Avatar.AvatarHandDataAssigner"] = "Lumora.Core.Components.Avatar.HandPoseBinder",
        ["Lumora.Core.Components.Avatar.FingerPoseStreamManager"] = "Lumora.Core.Components.Avatar.HandPoseStreamManager",
        ["Lumora.Core.Components.Avatar.FingerPoseLerp"] = "Lumora.Core.Components.Avatar.HandPoseBlend",
        ["Lumora.Core.Components.Avatar.FingerPosePreset"] = "Lumora.Core.Components.Avatar.HandPosePreset",
        ["Lumora.Core.Components.Avatar.FingerPoseModifier"] = "Lumora.Core.Components.Avatar.HandPoseModifier",
        ["Lumora.Core.Components.Avatar.FingerPoseMultiplexer"] = "Lumora.Core.Components.Avatar.HandPoseMultiplexer",
        ["Lumora.Core.Components.Avatar.FingerSplayModifier"] = "Lumora.Core.Components.Avatar.HandSplayModifier",
        ["Lumora.Core.Components.Avatar.AvatarDestroyOnDequip"] = "Lumora.Core.Components.Avatar.DiscardOnUnequip",
        ["Lumora.Core.Components.Avatar.DiscardOnDequip"] = "Lumora.Core.Components.Avatar.DiscardOnUnequip",
        ["Lumora.Core.Components.Avatar.AvatarNameTagAssigner"] = "Lumora.Core.Components.Avatar.NameBadgeDriver",
        ["Lumora.Core.Components.Avatar.CommonAvatarBuilder"] = "Lumora.Core.Components.Avatar.AvatarAssembler",
        ["Lumora.Core.Components.Avatar.AvatarCreator"] = "Lumora.Core.Components.Avatar.AvatarStudio",
        ["Lumora.Core.Components.Avatar.DirectVisemeDriver"] = "Lumora.Core.Components.Avatar.VisemeWeightDriver",
        ["Lumora.Core.Components.Avatar.VisemeAnalyzer"] = "Lumora.Core.Components.Avatar.LipSyncAnalyzer",
        ["Lumora.Core.Components.Avatar.EyeRotationDriver"] = "Lumora.Core.Components.Avatar.EyeGazeDriver",
        ["Lumora.Core.Components.Avatar.EyeTrackingStreamManager"] = "Lumora.Core.Components.Avatar.EyeStreamManager",
        ["Lumora.Core.Components.Avatar.MouthTrackingStreamManager"] = "Lumora.Core.Components.Avatar.MouthStreamManager",
        ["Lumora.Core.Components.Avatar.ExpressionDriver"] = "Lumora.Core.Components.Avatar.MouthExpressionDriver",
        ["Lumora.Core.Components.UI.CurrentDateTimeTextDriver"] = "Lumora.Core.Components.Utility.ClockText",
        // PBS_DualSided saves have Metallic, Smoothness and the metallic shader, so they load as
        // LitFrontBackMaterial -xlinka
        ["Lumora.Core.Assets.PBS_DualSided"] = "Lumora.Core.Assets.LitFrontBackMaterial",
        ["Lumora.Core.Components.ItemSeal"] = "Lumora.Core.Components.AvatarProtection",
        ["Lumora.Core.Components.ColliderUserTracker"] = "Lumora.Core.Components.ColliderOccupancy",
        ["Lumora.Core.Components.TrackedDevicePositioner"] = "Lumora.Core.Components.TrackedDeviceDriver",
        ["Lumora.Core.Components.ValueGraphRecorder"] = "Lumora.Core.Components.ValuePlotter",
        ["Lumora.Core.Components.CirclePointGenerator"] = "Lumora.Core.Components.RingPointSource",
        ["Lumora.Core.Components.PositionAtUser"] = "Lumora.Core.Components.AboveUserHead",
        ["Lumora.Core.Components.CommonSpawnArea"] = "Lumora.Core.Components.SpawnZone",
        ["Lumora.Core.Components.TransformStreamDriver"] = "Lumora.Core.Components.StreamedTransform",
        ["Lumora.Core.Components.CharacterControllerModifier"] = "Lumora.Core.Components.MovementModifier",
        ["Lumora.Core.Components.ConstantCharacterControllerModifier"] = "Lumora.Core.Components.ConstantMovementModifier",
        ["Lumora.Core.Components.CharacterControllerParameter"] = "Lumora.Core.Components.MovementParameter",
        ["Lumora.Core.Components.DynamicBoneChain"] = "Lumora.Core.Components.SpringChain",
        ["Lumora.Core.Components.DynamicBoneSphereCollider"] = "Lumora.Core.Components.SpringSphereCollider",
        ["Lumora.Core.Components.DynamicBoneCapsuleCollider"] = "Lumora.Core.Components.SpringCapsuleCollider",
        ["Lumora.Core.Components.DynamicBoneBoxCollider"] = "Lumora.Core.Components.SpringBoxCollider",
        ["Lumora.Core.Components.DynamicBonePlaneCollider"] = "Lumora.Core.Components.SpringPlaneCollider",
        ["Lumora.Core.Components.DynamicBonePlayerColliders"] = "Lumora.Core.Components.SpringPlayerColliders",
        ["Lumora.Core.Components.DynamicBoneFork"] = "Lumora.Core.Components.SpringChainFork",
        ["Lumora.Core.Components.DynamicBoneLimit"] = "Lumora.Core.Components.SpringChainLimit",
        ["Lumora.Core.Components.Utility.CircleAligner"] = "Lumora.Core.Components.Utility.ArrangeInRing",
        ["Lumora.Core.Components.Utility.SphereAligner"] = "Lumora.Core.Components.Utility.ArrangeOnSphere",
        ["Lumora.Core.Components.Utility.AxisAligner"] = "Lumora.Core.Components.Utility.ArrangeInLine",
        ["Lumora.Core.Components.Utility.ObjectGridAligner"] = "Lumora.Core.Components.Utility.ArrangeInGrid",
        ["Lumora.Core.Components.Utility.CurrentDateTimeTextDriver"] = "Lumora.Core.Components.Utility.ClockText",
        ["Lumora.Core.Components.Utility.StringConcatenationDriver"] = "Lumora.Core.Components.Utility.JoinText",
        ["Lumora.Core.Components.Utility.TextCountdownClock"] = "Lumora.Core.Components.Utility.CountdownText",
        ["Lumora.Core.Components.Utility.ValueTextFormatDriver`1"] = "Lumora.Core.Components.Utility.ValueToText`1",
        ["Lumora.Core.Components.Utility.UVAtlasAnimator"] = "Lumora.Core.Components.Utility.AtlasFrameDriver",
        ["Lumora.Core.Components.Utility.CopyGlobalTransform"] = "Lumora.Core.Components.Utility.CopyWorldTransform",
        ["Lumora.Core.Components.Utility.RelativePositioner"] = "Lumora.Core.Components.Utility.RelativePlacement",
        ["Lumora.Core.Components.Utility.ValueMultiDriver`1"] = "Lumora.Core.Components.Utility.ValueFanOut`1",
        ["Lumora.Core.Components.Utility.ReferenceMultiDriver`1"] = "Lumora.Core.Components.Utility.ReferenceFanOut`1",
        ["Lumora.Core.Components.UI.MultiValueTextFormatDriver"] = "Lumora.Core.Components.UI.ValuesToText",
        ["Lumora.Core.Components.Media.ButtonPlaybackAction"] = "Lumora.Core.Components.Media.PressPlayback",
        ["Lumora.Core.Components.Media.ButtonPlaybackSeeker"] = "Lumora.Core.Components.Media.PressSeek",
        ["Lumora.Core.Components.Media.PlaybackStateDriver"] = "Lumora.Core.Components.Media.PlaybackFlags",
        ["Lumora.Core.Components.Media.PlaybackSynchronizer"] = "Lumora.Core.Components.Media.PlaybackFollower",
        ["Lumora.Core.Components.Media.PlaybackPositionDriver"] = "Lumora.Core.Components.Media.PlaybackTimeDriver",
        ["Lumora.Core.Components.Media.StoppedPlayableCleaner"] = "Lumora.Core.Components.Media.DiscardWhenStopped",
        ["Lumora.Core.Components.Audio.AvatarAudioOutputManager"] = "Lumora.Core.Components.Audio.AvatarVoiceOutput",
        ["Lumora.Core.Components.Audio.AvatarAudioConfiguration"] = "Lumora.Core.Components.Audio.AvatarVoiceSettings",
        ["Lumora.Core.Components.Audio.AvatarVoiceInfo"] = "Lumora.Core.Components.Audio.AvatarVoiceSource",
        ["Lumora.Core.Components.Audio.ButtonAudioClipPlayer"] = "Lumora.Core.Components.Audio.PressPlayClip",
        ["Lumora.Core.Components.Interaction.GrabValueSet`1"] = "Lumora.Core.Components.Interaction.GrabSetValue`1",
        ["Lumora.Core.Components.Interaction.GrabReferenceSet`1"] = "Lumora.Core.Components.Interaction.GrabSetReference`1",
        ["Lumora.Core.Components.Interaction.DestroyBlock"] = "Lumora.Core.Components.Interaction.DestroyGuard",
        ["Lumora.Core.Components.Interaction.DuplicateBlock"] = "Lumora.Core.Components.Interaction.DuplicateGuard",
        ["Lumora.Core.Components.Interaction.GrabBlock"] = "Lumora.Core.Components.Interaction.GrabGuard",
        ["Lumora.Core.Components.Interaction.SearchBlock"] = "Lumora.Core.Components.Interaction.SearchStop",
        ["Lumora.Core.Components.Interaction.InteractionLaser"] = "Lumora.Core.Components.Interaction.InteractionBeam",
        ["Lumora.Core.Components.Interaction.LaserHitClass"] = "Lumora.Core.Components.Interaction.BeamHitKind",
        ["Lumora.Core.Audio.AudioTypeGroup"] = "Lumora.Core.Audio.AudioMixGroup",
        ["Lumora.Core.Audio.AudioDistanceSpace"] = "Lumora.Core.Audio.AudioRangeSpace",
        ["Lumora.Core.Components.Avatar.LocomotionAnimationSuppressor"] = "Lumora.Core.Components.Avatar.WalkAnimationHold",
        ["Lumora.Core.Components.Interaction.GrabTransformReset"] = "Lumora.Core.Components.Interaction.GrabReturnHome",
        ["Lumora.Core.Components.SimpleUserSpawn"] = "Lumora.Core.Components.UserSpawnPoint",
        ["Helio.UI.TiledRawImage"] = "Helio.UI.TiledImage",
        ["Helio.UI.TiledRawImage+TileSizeBasis"] = "Helio.UI.TiledImage+TileMeasure",
        ["Helio.UI.Layout.OverlappingLayout"] = "Helio.UI.Layout.LayeredLayout",
        ["Helio.UI.Layout.ContentSizeFitter"] = "Helio.UI.Layout.SizeToContent",
        ["Helio.UI.Layout.SizeFit"] = "Helio.UI.Layout.ContentFit",
        ["Helio.UI.Layout.IgnoreLayout"] = "Helio.UI.Layout.SkipLayout",
        ["Helio.UI.HoverArea"] = "Helio.UI.HoverSensor",
        ["Helio.UI.InteractionBlock"] = "Helio.UI.PointerBlocker",
        ["Helio.UI.GraphicChunkRoot"] = "Helio.UI.DrawBatchRoot",
        ["Helio.UI.InteractionElement"] = "Helio.UI.PointerElement",
        ["Helio.UI.ColorDriver"] = "Helio.UI.StateTint",
        ["Helio.UI.InteractionColorMode"] = "Helio.UI.TintBlend",
        ["Lumora.Core.Components.PrimitiveMemberEditor"] = "Lumora.Core.Components.PrimitiveEditor",
        ["Lumora.Core.Components.QuaternionMemberEditor"] = "Lumora.Core.Components.RotationEditor",
        ["Lumora.Core.Components.EnumMemberEditor"] = "Lumora.Core.Components.EnumEditor",
        ["Lumora.Core.Components.NullableMemberEditor"] = "Lumora.Core.Components.OptionalEditor",
        ["Lumora.Core.Components.BooleanMemberEditor"] = "Lumora.Core.Components.BoolEditor",
        ["Lumora.Core.Components.ColorMemberEditor"] = "Lumora.Core.Components.ColorEditor",
        ["Lumora.Core.Components.SliderMemberEditor"] = "Lumora.Core.Components.SliderEditor",
        ["Lumora.Core.Components.FloatChoiceMemberEditor"] = "Lumora.Core.Components.FloatChoiceEditor",
        ["Lumora.Core.Components.FloatToggleMemberEditor"] = "Lumora.Core.Components.FloatToggleEditor",
        ["Lumora.Core.Components.ListMemberEditor"] = "Lumora.Core.Components.CollectionEditor",
        ["Lumora.Core.Components.PlaybackMemberEditor"] = "Lumora.Core.Components.PlaybackEditor",
        ["Lumora.Core.Components.TextureRefMemberEditor"] = "Lumora.Core.Components.TextureEditor",
        ["Lumora.Core.Components.RefMemberEditor"] = "Lumora.Core.Components.ReferenceEditor",
        ["Lumora.Core.Components.ReferenceProxySource"] = "Lumora.Core.Components.ReferenceGripSource",
        ["Lumora.Core.Components.ReferenceProxy"] = "Lumora.Core.Components.ReferenceGrip",
        ["Lumora.Core.Components.ValueProxySource"] = "Lumora.Core.Components.ValueGripSource",
        ["Lumora.Core.Components.ValueProxy"] = "Lumora.Core.Components.ValueGrip",
        ["Lumora.Core.Components.ReflectionProbeWizard"] = "Lumora.Core.Components.ReflectionWizard",
        ["Lumora.Core.Components.UI.WizardForm"] = "Lumora.Core.Components.UI.WizardSheet",
        ["Lumora.Core.Components.UI.RootContextMenuItem"] = "Lumora.Core.Components.UI.ContextMenuRootEntry",
        ["Lumora.Core.Components.UI.ContextMenuItemSource"] = "Lumora.Core.Components.UI.ContextMenuOffer",
        ["Lumora.Core.Components.UI.LineGraphMesh"] = "Lumora.Core.Components.UI.LineGraph",
        ["Lumora.Core.Components.Import.AudioImportDialog"] = "Lumora.Core.Components.Import.AudioImportPanel",
        ["Lumora.Core.Components.Import.FolderImportDialog"] = "Lumora.Core.Components.Import.FolderImportPanel",
        ["Lumora.Core.Components.Import.ImageImportDialog"] = "Lumora.Core.Components.Import.ImageImportPanel",
        ["Lumora.Core.Components.Import.ModelImportDialog"] = "Lumora.Core.Components.Import.ModelImportPanel",
        ["Lumora.Core.Components.Import.PackageImportDialog"] = "Lumora.Core.Components.Import.PackageImportPanel",
        ["Lumora.Core.Components.Import.RawFileImportDialog"] = "Lumora.Core.Components.Import.RawFileImportPanel",
        ["Lumora.Core.Components.Import.ShaderImportDialog"] = "Lumora.Core.Components.Import.ShaderImportPanel",
        ["Lumora.Core.Components.Import.TextImportDialog"] = "Lumora.Core.Components.Import.TextImportPanel",
        ["Lumora.Core.Components.Import.UnityPackageImportDialog"] = "Lumora.Core.Components.Import.UnityPackageImportPanel",
        ["Lumora.Core.Components.Import.VideoImportDialog"] = "Lumora.Core.Components.Import.VideoImportPanel",
        ["Lumora.Core.Components.Import.AssetClass"] = "Lumora.Core.Components.Import.AssetKind",
        ["Lumora.Core.Assets.PBS_Metallic"] = "Lumora.Core.Assets.LitMaterial",
        ["Lumora.Core.Assets.PBS_Specular"] = "Lumora.Core.Assets.LitSpecularMaterial",
        ["Lumora.Core.Assets.PBS_SurfaceBase"] = "Lumora.Core.Assets.LitSurfaceBase",
        ["Lumora.Core.Assets.PBS_TwoSided"] = "Lumora.Core.Assets.LitTwoSidedMaterial",
        ["Lumora.Core.Assets.PBS_DualSidedMaterial"] = "Lumora.Core.Assets.LitFrontBackBase",
        ["Lumora.Core.Assets.PBS_MetallicDualSided"] = "Lumora.Core.Assets.LitFrontBackMaterial",
        ["Lumora.Core.Assets.PBS_SpecularDualSided"] = "Lumora.Core.Assets.LitFrontBackSpecularMaterial",
        ["Lumora.Core.Assets.PBS_Triplanar"] = "Lumora.Core.Assets.LitTriplanarMaterial",
        ["Lumora.Core.Assets.PBS_TriplanarSurface"] = "Lumora.Core.Assets.LitTriplanarSurfaceMaterial",
        ["Lumora.Core.Assets.PBS_VertexColor"] = "Lumora.Core.Assets.LitVertexColorMaterial",
        ["Lumora.Core.Assets.PBS_ColorMaskMetallic"] = "Lumora.Core.Assets.LitTintMaskMaterial",
        ["Lumora.Core.Assets.PBS_ColorMaskSpecular"] = "Lumora.Core.Assets.LitTintMaskSpecularMaterial",
        ["Lumora.Core.Assets.PBS_DisplaceMaterial"] = "Lumora.Core.Assets.LitDisplaceBase",
        ["Lumora.Core.Assets.PBS_DisplaceMetallic"] = "Lumora.Core.Assets.LitDisplaceMaterial",
        ["Lumora.Core.Assets.PBS_DisplaceSpecular"] = "Lumora.Core.Assets.LitDisplaceSpecularMaterial",
        ["Lumora.Core.Assets.PBS_DistanceLerpMaterial"] = "Lumora.Core.Assets.LitProximityBase",
        ["Lumora.Core.Assets.PBS_DistanceLerpMetallic"] = "Lumora.Core.Assets.LitProximityMaterial",
        ["Lumora.Core.Assets.PBS_DistanceLerpSpecular"] = "Lumora.Core.Assets.LitProximitySpecularMaterial",
        ["Lumora.Core.Assets.PBS_Slice"] = "Lumora.Core.Assets.LitSliceBase",
        ["Lumora.Core.Assets.PBS_SliceMetallic"] = "Lumora.Core.Assets.LitSliceMaterial",
        ["Lumora.Core.Assets.PBS_SliceSpecular"] = "Lumora.Core.Assets.LitSliceSpecularMaterial",
        ["Lumora.Core.Assets.PBS_StencilMaterial"] = "Lumora.Core.Assets.LitStencilBase",
        ["Lumora.Core.Assets.PBS_StencilMaterialMetallic"] = "Lumora.Core.Assets.LitStencilMaterial",
        ["Lumora.Core.Assets.PBS_StencilMaterialSpecular"] = "Lumora.Core.Assets.LitStencilSpecularMaterial",
        ["Lumora.Core.Assets.PBS_VoronoiCrystal"] = "Lumora.Core.Assets.LitVoronoiMaterial",
        ["Lumora.Core.Assets.PBS_Foliage"] = "Lumora.Core.Assets.LitFoliageMaterial",
        ["Lumora.Core.Assets.PBS_MultiUV"] = "Lumora.Core.Assets.LitMultiUVMaterial",
        ["Lumora.Core.Assets.PBS_Splatmap"] = "Lumora.Core.Assets.LitSplatMaterial",
        ["Lumora.Core.Assets.PBS_Terrain"] = "Lumora.Core.Assets.LitTerrainMaterial",
        ["Lumora.Core.Assets.PBS_TopCover"] = "Lumora.Core.Assets.LitTopCoverMaterial",
        ["Lumora.Core.Assets.PBS_TwoLayer"] = "Lumora.Core.Assets.LitTwoLayerMaterial",
        ["Lumora.Core.Assets.PBS_RimLit"] = "Lumora.Core.Assets.LitRimMaterial",
        ["Lumora.Core.Assets.PBS_IntersectGlow"] = "Lumora.Core.Assets.LitIntersectGlowMaterial",
        ["Lumora.Core.Assets.OverlayUnlitMaterial"] = "Lumora.Core.Assets.UnlitOverlayMaterial",
        ["Lumora.Core.Assets.UnlitDistanceLerpMaterial"] = "Lumora.Core.Assets.UnlitProximityMaterial",
        ["Lumora.Core.Assets.DistanceLerpPoint"] = "Lumora.Core.Assets.ProximityPoint",
        ["Lumora.Core.Assets.FresnelMaterial"] = "Lumora.Core.Assets.UnlitFresnelMaterial",
        ["Lumora.Core.Assets.OverlayFresnelMaterial"] = "Lumora.Core.Assets.UnlitFresnelOverlayMaterial",
        ["Lumora.Core.Assets.FresnelLerpMaterial"] = "Lumora.Core.Assets.UnlitFresnelBlendMaterial",
        ["Lumora.Core.Assets.MatcapMaterial"] = "Lumora.Core.Assets.UnlitMatcapMaterial",
        ["Lumora.Core.Assets.WireframeMaterial"] = "Lumora.Core.Assets.UnlitWireframeMaterial",
        ["Lumora.Core.Assets.DepthProjectionMaterial"] = "Lumora.Core.Assets.UnlitDepthImageMaterial",
        ["Lumora.Core.Assets.Projection360Material"] = "Lumora.Core.Assets.PanoramaMaterial",
        ["Lumora.Core.Assets.Projection360Mode"] = "Lumora.Core.Assets.PanoramaMapping",
        ["Lumora.Core.Assets.Projection360Outside"] = "Lumora.Core.Assets.PanoramaOutside",
        ["Lumora.Core.Assets.Projection360TintMode"] = "Lumora.Core.Assets.PanoramaTintMode",
        ["Lumora.Core.Assets.Projection360PropertyBlock"] = "Lumora.Core.Assets.PanoramaPropertyBlock",
        ["Lumora.Core.Assets.MainTexturePropertyBlock"] = "Lumora.Core.Assets.BaseTexturePropertyBlock",
        ["Lumora.Core.Assets.MainAndMaskTexturePropertyBlock"] = "Lumora.Core.Assets.BaseAndMaskPropertyBlock",
        ["Lumora.Core.Assets.ReflectionMaterial"] = "Lumora.Core.Assets.MirrorMaterial",
        ["Lumora.Core.Assets.RefractMaterial"] = "Lumora.Core.Assets.ScreenRefractMaterial",
        ["Lumora.Core.Assets.BlurMaterial"] = "Lumora.Core.Assets.ScreenBlurMaterial",
        ["Lumora.Core.Assets.ChannelMatrixMaterial"] = "Lumora.Core.Assets.ScreenColorMatrixMaterial",
        ["Lumora.Core.Assets.DepthMaterial"] = "Lumora.Core.Assets.ScreenDepthMaterial",
        ["Lumora.Core.Assets.GammaMaterial"] = "Lumora.Core.Assets.ScreenGammaMaterial",
        ["Lumora.Core.Assets.GrayscaleMaterial"] = "Lumora.Core.Assets.ScreenGrayscaleMaterial",
        ["Lumora.Core.Assets.HSVMaterial"] = "Lumora.Core.Assets.ScreenHSVMaterial",
        ["Lumora.Core.Assets.InvertMaterial"] = "Lumora.Core.Assets.ScreenInvertMaterial",
        ["Lumora.Core.Assets.LUTMaterial"] = "Lumora.Core.Assets.ScreenLUTMaterial",
        ["Lumora.Core.Assets.PixelateMaterial"] = "Lumora.Core.Assets.ScreenPixelateMaterial",
        ["Lumora.Core.Assets.PosterizeMaterial"] = "Lumora.Core.Assets.ScreenPosterizeMaterial",
        ["Lumora.Core.Assets.ThresholdMaterial"] = "Lumora.Core.Assets.ScreenThresholdMaterial",
        ["Lumora.Core.Assets.FurMaterial"] = "Lumora.Core.Assets.ShellFurMaterial",
        ["Lumora.Core.Assets.FogBoxVolumeMaterial"] = "Lumora.Core.Assets.BoxFogMaterial",
        ["Lumora.Core.Assets.FogBoxAccumulation"] = "Lumora.Core.Assets.BoxFogBuildup",
        ["Lumora.Core.Assets.FogBoxColorMode"] = "Lumora.Core.Assets.BoxFogColorSource",
        ["Lumora.Core.Assets.FogBoxSaturation"] = "Lumora.Core.Assets.BoxFogSaturation",
        ["Lumora.Core.Assets.GradientSkyMaterial"] = "Lumora.Core.Assets.SkyGradientMaterial",
        ["Lumora.Core.Assets.AtmosphereSkyMaterial"] = "Lumora.Core.Assets.SkyAtmosphereMaterial",
        ["Lumora.Core.Assets.XiexeToonMaterial"] = "Lumora.Core.Assets.ToonExtendedMaterial",
    };

    public static KeyValuePair<string, string>[] RenamedTypeNames()
    {
        lock (_typeCache)
        {
            return new List<KeyValuePair<string, string>>(_renamedTypes).ToArray();
        }
    }

    public static void RegisterRenamedType(string oldTypeName, string currentTypeName)
    {
        if (string.IsNullOrEmpty(oldTypeName) || string.IsNullOrEmpty(currentTypeName))
            throw new ArgumentException("A rename alias needs both names.");

        lock (_typeCache)
        {
            _renamedTypes[oldTypeName] = currentTypeName;
        }
    }

    // every name a type was saved under before a rename, for lookups that match a type by its name -xlinka
    public static List<string> OldNamesOf(Type type)
    {
        var found = new List<string>();
        string? now = (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName;
        if (now == null)
            return found;
        lock (_typeCache)
        {
            foreach (var (old, current) in _renamedTypes)
            {
                if (current == now)
                    found.Add(old);
            }
        }
        return found;
    }

    public static Type GetType(string typename)
    {
        if (TryGetType(typename, out var type))
            return type;

        // host type unresolved here, the component is skipped on this client and its whole subtree goes missing so
        // log loud -xlinka
        LumoraLogger.Error($"WorkerManager.GetType: UNRESOLVED TYPE '{typename}' - a host component of this type will be SKIPPED on this client (assembly not loaded or name mismatch). Joined world will be incomplete.");
        return null!;
    }

    // no per-miss error log, saves can legit name types this build doesnt have and persistence reports once -xlinka
    public static bool TryGetType(string typename, out Type type)
    {
        type = null!;
        if (string.IsNullOrEmpty(typename))
            return false;

        lock (_typeCache)
        {
            if (_renamedTypes.TryGetValue(typename, out var currentName))
                typename = currentName;

            if (_typeCache.TryGetValue(typename, out var cached))
            {
                type = cached;
                return true;
            }
        }

        type = Type.GetType(typename)!;
        if (type == null)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                type = assemblies[i].GetType(typename)!;
                if (type != null)
                    break;
            }
        }

        if (type == null && typename.IndexOf('[') > 0)
        {
            string renamed = RenameGenericParts(typename);
            if (!ReferenceEquals(renamed, typename) && TryGetType(renamed, out type))
            {
                lock (_typeCache)
                {
                    _typeCache[typename] = type;
                }
                return true;
            }
            type = null!;
        }

        if (type == null)
            return false;

        lock (_typeCache)
        {
            _typeCache[typename] = type;
        }
        return true;
    }

    // a generic name holds its definition and every argument in one string, each part goes through the alias table
    // on its own - xlinka
    private static string RenameGenericParts(string typename)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(typename, @"([\[\],])");
        bool changed = false;
        lock (_typeCache)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (trimmed.Length == 0 || !_renamedTypes.TryGetValue(trimmed, out var current))
                    continue;
                parts[i] = parts[i].Replace(trimmed, current);
                changed = true;
            }
        }
        return changed ? string.Concat(parts) : typename;
    }
}

