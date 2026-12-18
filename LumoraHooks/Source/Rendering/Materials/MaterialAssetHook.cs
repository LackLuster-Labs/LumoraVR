// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(MaterialAsset))]
public partial class MaterialAssetHook : AssetHook, IMaterialAssetHook
{
    private StandardMaterial3D _standardMaterial = null!;
    private ShaderMaterial _shaderMaterial = null!;
    // second material chained onto the first. godot 4 shaders have no multi-pass, of course, so an effect needing two
    // passes like the toon outlines inverted hull gets one here -xlinka
    private ShaderMaterial _nextPassMaterial = null!;
    private MaterialType _materialType;
    private bool _uiZWriteOn;
    private bool _uiZTestOff;
    private bool _usesShaderMaterial;

    // one shader per (blend, cull), both are compile-time render_modes cheers godot. separate setters so the second
    // keeps the firsts choice or it swaps back to the default -xlinka
    private Culling _culling = Culling.Back;
    private BlendMode _blendMode = BlendMode.Opaque;
    // the panorama's depth write, the second axis of its variants. arrives through SetBool
    private bool _depthWrite = true;
    private string _customShaderPath = null!;
    private string? _customSource;
    private string? _nextPassSource;
    private int _renderQueue = -1;
    // a file shader a pass waits on while a builder draws it off the main thread, see WearFile
    private string? _holdMain, _holdNext;

    private readonly Dictionary<string, object> _pendingProperties = new();

    // an unchanged value reuses the applied box so every material property isnt boxed every frame, ApplyChanges
    // skips identical boxes - xlinka
    private void Stage<T>(string property, T value) where T : struct, IEquatable<T>
    {
        if (_applied.TryGetValue(property, out var was) && was is T old && old.Equals(value))
            _pendingProperties[property] = was;
        else
            _pendingProperties[property] = value;
    }

    // names a textures right eye and stored profile ride under, built once per property
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Right, string Profile)> TextureSideNames = new(StringComparer.Ordinal);

    private static (string Right, string Profile) SideNames(string property)
        => TextureSideNames.GetOrAdd(property, static name => (name + "Right", name + "Profile"));

    private readonly Dictionary<string, (TextureFilter Filter, (TextureWrapMode U, TextureWrapMode V)? Wrap)> _samplerAsks = new(StringComparer.Ordinal);
    private readonly SamplerState _mainSampler = new(), _nextSampler = new();
    // bumped only when an ask really changes, see WearSamplerVariant
    private int _samplerAskVersion;

    private sealed class SamplerState
    {
        public Shader? Base;
        public Shader? Worn;
        public string? Key;
        public string? Source;
        // what the last full look saw. the same asks on the same worn shader skip the rebuild, a scrolling material
        // asked again every frame and built its key strings fresh each time
        public int SeenAsks = -1;
        public bool SeenLift;
        public MaterialType SeenType;
    }

    private readonly Dictionary<string, object> _applied = new();
    private ulong _appliedMaterial, _appliedShader, _appliedNextShader;
    private BlendMode? _blendApplied;
    private Culling? _cullingApplied;

    // handed out this way its pictures stay whole, whoever takes the material draws them where the streaming sweep
    // cant see. the renderers the sweep places take DrawnMaterial -xlinka
    public object GodotMaterial
    {
        get
        {
            KeepStreamTexturesWhole();
            return DrawnMaterial;
        }
    }

    // renderers only batch on the exact same material so identical content shares one copy
    // the components material takes every write, the shared copy never gets written
    public object SharedGodotMaterial
    {
        get
        {
            KeepStreamTexturesWhole();
            return DrawnSharedMaterial;
        }
    }

    public int RenderQueue => _renderQueue;

    public MaterialWear Wear => new(IdOf(DrawnMaterial as GodotObject), IdOf(DrawnSharedMaterial as GodotObject), _renderQueue,
        ShaderStillArriving, DepthTested, Batchable, DrawsSolid);

    public bool IsValid => _shaderMaterial != null || _standardMaterial != null;

    // a cards node preview builds behind every shader a material wears, see CustomShaderCache
    private bool BuildsLate => asset is Lumora.Core.Assets.Asset { Owner: Lumora.Core.Components.Assets.ShaderPreviewMaterial };

    public void SetMaterialType(MaterialType type)
    {
        ForgetStreamTilings();
        LeaveShared();
        DropCustomPasses();
        _keyStale = true;
        _materialType = type;
        _customSource = null;
        _nextPassSource = null;
        _holdMain = null;
        _holdNext = null;
        _applied.Clear();
        _blendApplied = null;
        _cullingApplied = null;

        _standardMaterial?.Dispose();
        _standardMaterial = null!;
        _shaderMaterial?.Dispose();
        _shaderMaterial = null!;
        _nextPassMaterial?.Dispose();
        _nextPassMaterial = null!;

        switch (type)
        {
            case MaterialType.Fresnel:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(FresnelShaderPath(_culling, _blendMode), MaterialType.Fresnel);
                break;

            case MaterialType.Mirror:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(ReflectionShaderPath(_culling, _blendMode), MaterialType.Mirror);
                break;

            case MaterialType.Lit:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(MetallicShaderPath(_culling, _blendMode), MaterialType.Lit);
                break;

            case MaterialType.Unlit:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(UnlitShaderPath(_culling, _blendMode), MaterialType.Unlit);
                break;

            case MaterialType.UnlitOverlay:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(OverlayUnlitShaderPath(_culling, _blendMode), MaterialType.UnlitOverlay);
                break;

            case MaterialType.UIUnlit:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_Unlit.gdshader", MaterialType.UIUnlit);
                break;

            case MaterialType.UIDualColor:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_DualColor.gdshader", MaterialType.UIDualColor);
                break;

            case MaterialType.UIStencilWrite:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_StencilWrite.gdshader", MaterialType.UIStencilWrite);
                break;

            case MaterialType.UIStencilTest:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_UnlitStencil.gdshader", MaterialType.UIStencilTest);
                break;

            case MaterialType.UIText:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_Text.gdshader", MaterialType.UIText);
                break;

            case MaterialType.UITextStencil:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_TextStencil.gdshader", MaterialType.UITextStencil);
                break;

            case MaterialType.Text:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Text_Unlit.gdshader", MaterialType.Text);
                break;

            case MaterialType.Custom:
                _usesShaderMaterial = true;
                _shaderMaterial = new ShaderMaterial();
                // custom shader is set via SetCustomShader
                break;

            case MaterialType.Metaball:
                _usesShaderMaterial = true;
                _shaderMaterial = new ShaderMaterial();
                const string metaballShaderPath = "res://Shaders/Metaball.gdshader";
                if (ShaderFiles.Load(metaballShaderPath) is { } metaballShader)
                    _shaderMaterial.Shader = metaballShader;
                else
                    LumoraLogger.Warn($"MaterialAssetHook: Metaball shader not found at {metaballShaderPath}");
                break;

            case MaterialType.GridSpaceGround:
                _usesShaderMaterial = true;
                _shaderMaterial = new ShaderMaterial();
                const string gridGroundShaderPath = "res://Shaders/GridSpaceGround.gdshader";
                if (ShaderFiles.Load(gridGroundShaderPath) is { } gridGroundShader)
                    _shaderMaterial.Shader = gridGroundShader;
                else
                    LumoraLogger.Warn($"MaterialAssetHook: Grid ground shader not found at {gridGroundShaderPath}");
                break;

            case MaterialType.LocalHomeRising:
                _usesShaderMaterial = true;
                _shaderMaterial = new ShaderMaterial();
                const string localHomeRisingShaderPath = "res://Shaders/LocalHomeRising.gdshader";
                if (ShaderFiles.Load(localHomeRisingShaderPath) is { } localHomeRisingShader)
                    _shaderMaterial.Shader = localHomeRisingShader;
                else
                    LumoraLogger.Warn($"MaterialAssetHook: LocalHomeRising shader not found at {localHomeRisingShaderPath}");
                break;

            case MaterialType.ScreenBlur:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Blur.gdshader", MaterialType.ScreenBlur);
                break;

            case MaterialType.UIColorGradient:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/UI_ColorGradient.gdshader", MaterialType.UIColorGradient);
                break;

            case MaterialType.Wireframe:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_Wireframe.gdshader", MaterialType.Wireframe);
                break;

            case MaterialType.Matcap:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_Matcap.gdshader", MaterialType.Matcap);
                break;

            case MaterialType.FlatToon:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_FlatToon.gdshader", MaterialType.FlatToon);
                // the outline hull is a separate material chained after the lit pass. at width 0 it collapses to a
                // point in the vertex stage, a vertex pass and no pixels
                _nextPassMaterial = CreateShaderMaterial("res://Shaders/Mat_FlatToonOutline.gdshader", MaterialType.FlatToon, nextPass: true);
                _shaderMaterial.NextPass = _nextPassMaterial;
                break;

            case MaterialType.LitTriplanar:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_PBS_Triplanar.gdshader", MaterialType.LitTriplanar);
                break;

            case MaterialType.LitFrontBack:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_PBS_DualSided.gdshader", MaterialType.LitFrontBack);
                break;

            case MaterialType.LitFrontBackSpecular:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_PBS_DualSidedSpecular.gdshader", MaterialType.LitFrontBackSpecular);
                break;

            case MaterialType.LitVertexColor:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_PBS_VertexColor.gdshader", MaterialType.LitVertexColor);
                break;

            case MaterialType.LitTintMask:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(ColorMaskShaderPath(_blendMode), MaterialType.LitTintMask);
                break;

            case MaterialType.ColorMatrix:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_ChannelMatrix.gdshader", MaterialType.ColorMatrix);
                break;

            // screen filters are one file each, blend and culling reach them as the blend_mode and cull_mode uniforms
            // in ScreenFilter_Core
            case MaterialType.Refract:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_Refract.gdshader", MaterialType.Refract);
                break;

            case MaterialType.HSV:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_HSV.gdshader", MaterialType.HSV);
                break;

            case MaterialType.LUT:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_LUT.gdshader", MaterialType.LUT);
                break;

            case MaterialType.Threshold:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_Threshold.gdshader", MaterialType.Threshold);
                break;

            case MaterialType.Panorama:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(PanoramaShaderPath(_blendMode, _depthWrite), MaterialType.Panorama);
                break;

            case MaterialType.BoxFog:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(FogBoxShaderPath(_blendMode), MaterialType.BoxFog);
                break;

            case MaterialType.FresnelBlend:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_FresnelLerp.gdshader", MaterialType.FresnelBlend);
                break;

            case MaterialType.FresnelOverlay:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_OverlayFresnel.gdshader", MaterialType.FresnelOverlay);
                break;

            case MaterialType.Portal:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_Portal.gdshader", MaterialType.Portal);
                break;

            case MaterialType.Toon:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(ToonShaderPath(Culling.Back), MaterialType.Toon);
                _nextPassMaterial = CreateShaderMaterial("res://Shaders/Mat_ToonOutline.gdshader", MaterialType.Toon, nextPass: true);
                _shaderMaterial.NextPass = _nextPassMaterial;
                break;

            case MaterialType.LitSpecular:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(SpecularShaderPath(Culling.Back, BlendMode.Opaque), MaterialType.LitSpecular);
                break;

            case MaterialType.Poiyomi:
                // both passes come as source from the material via SetCustomShaderSource and SetNextPassShaderSource
                // a 2nd pass takes the outline with it into SetCustomPassSources, see MaterialAssetHook.Passes
                _usesShaderMaterial = true;
                _shaderMaterial = new ShaderMaterial();
                _nextPassMaterial = new ShaderMaterial();
                break;

            // the material names its shader. slice, displace and distance lerp pick a variant file by workflow, blend
            // and culling via SetCustomShader
            // stencil generates its source per stencil state via SetCustomShaderSource -xlinka
            case MaterialType.LitSlice:
            case MaterialType.LitDisplace:
            case MaterialType.LitProximity:
            case MaterialType.LitStencil:
            case MaterialType.NamedShader:
                _usesShaderMaterial = true;
                _shaderMaterial = new ShaderMaterial();
                break;

            // the skin then the twenty shells chained behind it, see FurShells
            case MaterialType.ShellFur:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_Fur.gdshader", MaterialType.ShellFur);
                _nextPassMaterial = FurShells.Chain(_shaderMaterial);
                break;

            case MaterialType.ToonExtended:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial(XiexeShaderPath(Culling.Back), MaterialType.ToonExtended);
                _nextPassMaterial = CreateShaderMaterial("res://Shaders/Mat_XiexeOutline.gdshader", MaterialType.ToonExtended, nextPass: true);
                _shaderMaterial.NextPass = _nextPassMaterial;
                break;

            case MaterialType.SkyGradient:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/Mat_GradientSky.gdshader", MaterialType.SkyGradient);
                break;

            case MaterialType.AvatarArrival:
                _usesShaderMaterial = true;
                _shaderMaterial = CreateShaderMaterial("res://Shaders/AvatarArrival.gdshader", MaterialType.AvatarArrival);
                break;

            default:
                _usesShaderMaterial = false;
                _standardMaterial = new StandardMaterial3D();
                break;
        }

        ApplyRenderPriority(_renderQueue);
    }

    private ShaderMaterial CreateShaderMaterial(string shaderPath, MaterialType materialType, bool nextPass = false)
    {
        var material = new ShaderMaterial();
        if (!WearFile(material, shaderPath, materialType, nextPass))
            LumoraLogger.Warn($"MaterialAssetHook: {materialType} shader not found at {shaderPath}");
        return material;
    }

    // Eligible surface materials with UseLoadingPlaceholder enabled keep a loading skin while worker draws warm their pipelines. UI, sky, filters and text take the shader immediately. - xlinka
    private bool HoldsForWarm(MaterialType type) => type is MaterialType.Lit or MaterialType.LitSpecular
            or MaterialType.LitFrontBack or MaterialType.LitFrontBackSpecular or MaterialType.LitTriplanar
            or MaterialType.LitVertexColor or MaterialType.LitTintMask or MaterialType.Unlit or MaterialType.Fresnel
            or MaterialType.FresnelBlend or MaterialType.Mirror or MaterialType.Matcap or MaterialType.Wireframe
            or MaterialType.Toon or MaterialType.ToonExtended or MaterialType.FlatToon or MaterialType.UnlitOverlay
            or MaterialType.FresnelOverlay
        && asset is Lumora.Core.Assets.Asset { Owner: MaterialProvider { UseLoadingPlaceholder: true } };

    // false when there is no such file
    private bool WearFile(ShaderMaterial material, string path, MaterialType type, bool nextPass)
    {
        if (!HoldsForWarm(type))
        {
            if (ShaderFiles.Load(path) is not { } now)
                return false;
            Hold(nextPass, null);
            if (!ReferenceEquals(material.Shader, now))
                material.Shader = now;
            return true;
        }
        if (!ShaderFiles.TryLoadWarm(path, out var warm, landed => Landed(material, path, nextPass, landed)))
            return false;
        if (warm == null)
        {
            Hold(nextPass, path);
            return true;
        }
        Hold(nextPass, null);
        if (!ReferenceEquals(material.Shader, warm))
            material.Shader = warm;
        return true;
    }

    private void Hold(bool nextPass, string? path)
    {
        if (nextPass)
            _holdNext = path;
        else
            _holdMain = path;
    }

    private void Landed(ShaderMaterial material, string path, bool nextPass, Shader shader)
    {
        if ((nextPass ? _holdNext : _holdMain) != path || !GodotObject.IsInstanceValid(material)
            || !ReferenceEquals(nextPass ? _nextPassMaterial : _shaderMaterial, material))
            return;
        Hold(nextPass, null);
        material.Shader = shader;
        WearSamplerVariants();
        Reshare();
        if (_holdMain == null && _holdNext == null)
            _updated?.Invoke();
    }

    public void SetCustomShader(string shaderPath)
    {
        ForgetStreamTilings();
        _customShaderPath = NormalizeShaderPath(shaderPath);

        if (_customSource == null && _shaderMaterial?.Shader is { } worn && worn.ResourcePath == _customShaderPath)
            return;

        if (_shaderMaterial != null && !string.IsNullOrEmpty(_customShaderPath))
        {
            if (ShaderFiles.Load(_customShaderPath) is { } shader)
            {
                _shaderMaterial.Shader = shader;
                _customSource = null;
            }
            else
            {
                LumoraLogger.Warn($"MaterialAssetHook: Custom shader not found: {_customShaderPath}");
            }
        }
    }

    public bool ShaderStillArriving => (_customSource != null && _shaderMaterial != null && _shaderMaterial.Shader == null
        && CustomShaderCache.IsBuilding(_customSource)) || _holdMain != null || _holdNext != null;

    public bool DrawsWithoutShader => _usesShaderMaterial && _shaderMaterial != null && _shaderMaterial.Shader == null;

    public void SetCustomShaderSource(string shaderSource)
    {
        ForgetStreamTilings();
        // a source compiles late and lands on the component's own material, a shared copy would miss it
        LeaveShared();
        _keyStale = true;
        if (string.IsNullOrWhiteSpace(shaderSource))
        {
            // empty means clear, like a sandbox-rejected update, not keep the last compile. a rejected shader must
            // never keep rendering a stale compile
            // drop to the un-shaded state a fresh Custom material starts in -xlinka
            _customSource = null;
            if (_shaderMaterial != null)
            {
                _shaderMaterial.Shader = null;
            }
            return;
        }

        if (_shaderMaterial == null)
        {
            _usesShaderMaterial = true;
            _shaderMaterial = new ShaderMaterial();
        }

        // shader text arrives on every material update, slider tweaks and all, same text keeps its shader
        // same text still compiling = no second wait, each landing sets the shader and every set rebuilds the bloody
        // material -xlinka
        if (_customSource == shaderSource && (_shaderMaterial.Shader != null || CustomShaderCache.IsBuilding(shaderSource)))
            return;
        _customSource = shaderSource;
        var material = _shaderMaterial;
        var shader = CustomShaderCache.Get(shaderSource, ready =>
        {
            if (_customSource == shaderSource && ReferenceEquals(_shaderMaterial, material) && GodotObject.IsInstanceValid(material))
                WearMainSource(material, shaderSource, ready, landed: true, mayHold: true);
        }, BuildsLate);
        if (shader != null)
            WearMainSource(_shaderMaterial, shaderSource, shader, landed: false, mayHold: true);
    }

    // the chained pass from its own source, same cache as the main one. chained only once its shader exists so a
    // compiling pass never draws as a shaderless hull, empty unchains it -xlinka
    public void SetNextPassShaderSource(string shaderSource)
    {
        if (_shaderMaterial == null)
            return;
        if (string.IsNullOrWhiteSpace(shaderSource))
        {
            _nextPassSource = null;
            if (_shaderMaterial.NextPass != null)
                _shaderMaterial.NextPass = null;
            return;
        }

        // a new pass has none of the main pass values and only changes get pushed, so push the lot
        if (_nextPassMaterial == null)
        {
            _nextPassMaterial = new ShaderMaterial();
            _applied.Clear();
        }
        if (_nextPassSource == shaderSource && _nextPassMaterial.Shader != null)
        {
            if (!ReferenceEquals(_shaderMaterial.NextPass, _nextPassMaterial))
                _shaderMaterial.NextPass = _nextPassMaterial;
            return;
        }
        if (_nextPassSource == shaderSource && CustomShaderCache.IsBuilding(shaderSource))
            return;
        _nextPassSource = shaderSource;
        var owner = _shaderMaterial;
        var pass = _nextPassMaterial;
        var shader = CustomShaderCache.Get(shaderSource, ready =>
        {
            if (_nextPassSource != shaderSource || !ReferenceEquals(_nextPassMaterial, pass) || !GodotObject.IsInstanceValid(pass)
                || !ReferenceEquals(_shaderMaterial, owner) || !GodotObject.IsInstanceValid(owner))
                return;
            ChainNextSource(owner, pass, shaderSource, ready, landed: true, mayHold: true);
        }, BuildsLate);
        if (shader != null)
        {
            ChainNextSource(_shaderMaterial, _nextPassMaterial, shaderSource, shader, landed: false, mayHold: true);
        }
        else if (_shaderMaterial.NextPass != null)
        {
            _shaderMaterial.NextPass = null;
        }
    }

    public void SetCubemap(string property, CubemapAsset cubemap)
    {
        _pendingProperties[property] = cubemap?.Hook is CubemapAssetHook hook && hook.IsValid ? hook.GodotCubemap : null!;
    }

    private static string NormalizeShaderPath(string shaderPath)
    {
        if (string.IsNullOrWhiteSpace(shaderPath))
        {
            return shaderPath;
        }

        const string lumresPrefix = "lumres://";
        if (shaderPath.StartsWith(lumresPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var relative = shaderPath.Substring(lumresPrefix.Length).TrimStart('/');
            return $"res://{relative}";
        }

        return shaderPath;
    }

    public void SetBlendMode(BlendMode mode)
    {
        if (_blendApplied == mode && IsValid)
            return;
        _blendApplied = mode;
        _blendMode = mode;
        _keyStale = true;

        if (_standardMaterial != null)
        {
            _standardMaterial.Transparency = mode switch
            {
                BlendMode.Alpha => BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode.Transparent => BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode.Cutout => BaseMaterial3D.TransparencyEnum.AlphaScissor,
                BlendMode.Additive => BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode.Multiply => BaseMaterial3D.TransparencyEnum.Alpha,
                _ => BaseMaterial3D.TransparencyEnum.Disabled
            };

            if (mode == BlendMode.Additive)
            {
                _standardMaterial.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
            }
            else if (mode == BlendMode.Multiply)
            {
                _standardMaterial.BlendMode = BaseMaterial3D.BlendModeEnum.Mul;
            }
            else
            {
                _standardMaterial.BlendMode = BaseMaterial3D.BlendModeEnum.Mix;
            }

            _standardMaterial.NoDepthTest = false;
        }
        else if (_shaderMaterial != null)
        {
            // blend mode is a compile-time render_mode in gdshader NOT a uniform, so a blend parameter does fuck all
            // a generated unlit source with depth write, bias or billboard comes back from the material and a file
            // swap here would only overwrite it
            if (_materialType == MaterialType.Unlit && _customSource == null)
            {
                SwapShader(UnlitShaderPath(_culling, mode));
            }
            if (_materialType == MaterialType.Lit)
            {
                SwapShader(MetallicShaderPath(_culling, mode));
            }

            // opaque and cutout are files, blended modes come as generated source from the material, which a file
            // swap here would only overwrite
            if (_materialType == MaterialType.LitSpecular && _customSource == null)
            {
                SwapShader(SpecularShaderPath(_culling, mode));
            }

            if (_materialType == MaterialType.Fresnel)
            {
                SwapShader(FresnelShaderPath(_culling, mode));
            }

            if (_materialType == MaterialType.Mirror)
            {
                SwapShader(ReflectionShaderPath(_culling, mode));
            }

            // the colour-mask material has no Culling member, its only axis is the pass split
            if (_materialType == MaterialType.LitTintMask)
            {
                SwapShader(ColorMaskShaderPath(mode));
            }

            if (_materialType == MaterialType.Panorama)
            {
                SwapShader(PanoramaShaderPath(mode, _depthWrite));
            }

            if (_materialType == MaterialType.BoxFog)
            {
                SwapShader(FogBoxShaderPath(mode));
            }

            if (_materialType == MaterialType.UnlitOverlay)
            {
                SwapShader(OverlayUnlitShaderPath(_culling, mode));
            }

            // a custom materials blend arrives as a render_mode already written into its source. a blend_mode uniform
            // does nothing there or stomps on one the shader declared
            if (_materialType is not (MaterialType.Custom or MaterialType.Poiyomi))
                _shaderMaterial.SetShaderParameter("blend_mode", (int)mode);
        }
    }

    public void SetCulling(Culling culling)
    {
        if (_cullingApplied == culling && IsValid)
            return;
        _cullingApplied = culling;
        _culling = culling;
        _keyStale = true;

        if (_standardMaterial != null)
        {
            _standardMaterial.CullMode = culling switch
            {
                Culling.Front => BaseMaterial3D.CullModeEnum.Front,
                Culling.None => BaseMaterial3D.CullModeEnum.Disabled,
                _ => BaseMaterial3D.CullModeEnum.Back
            };
        }
        else if (_shaderMaterial != null)
        {
            // Culling normally changes a compile-time render_mode, so the supported material families below swap shader variants. Panorama and ScreenRefract instead discard by uniform. - xlinka
            if (_materialType == MaterialType.UnlitOverlay)
            {
                SwapShader(OverlayUnlitShaderPath(culling, _blendMode));
                return;
            }

            if (_materialType == MaterialType.Unlit)
            {
                if (_customSource == null)
                    SwapShader(UnlitShaderPath(culling, _blendMode));
                return;
            }

            if (_materialType == MaterialType.Toon)
            {
                SwapShader(ToonShaderPath(culling));
                return;
            }

            if (_materialType == MaterialType.ToonExtended)
            {
                SwapShader(XiexeShaderPath(culling));
                return;
            }

            if (_materialType == MaterialType.LitSpecular)
            {
                if (_customSource == null)
                    SwapShader(SpecularShaderPath(culling, _blendMode));
                return;
            }

            if (_materialType == MaterialType.Lit)
            {
                SwapShader(MetallicShaderPath(culling, _blendMode));
                return;
            }

            if (_materialType == MaterialType.Fresnel)
            {
                SwapShader(FresnelShaderPath(culling, _blendMode));
                return;
            }

            if (_materialType == MaterialType.Mirror)
            {
                SwapShader(ReflectionShaderPath(culling, _blendMode));
                return;
            }

            // these two discard the culled side by the cull_mode uniform in ScreenFilter_Core and Projection360_Core,
            // every other type bakes its culling into its shader or source or has none
            if (_materialType is MaterialType.Panorama or MaterialType.Refract)
                _shaderMaterial.SetShaderParameter("cull_mode", (int)culling);
        }
    }

    private static string ColorMaskShaderPath(BlendMode blend)
        => blend is BlendMode.Alpha or BlendMode.Transparent
            ? "res://Shaders/Mat_PBS_ColorMaskAlpha.gdshader"
            : "res://Shaders/Mat_PBS_ColorMask.gdshader";

    private static string PanoramaShaderPath(BlendMode blend, bool depthWrite)
        => $"res://Shaders/Mat_Projection360{BlendFamily(blend)}{(depthWrite ? string.Empty : "NoZWrite")}.gdshader";

    // opaque, cutout and alpha share the mixed file, which holds alpha at one for the first two
    private static string FogBoxShaderPath(BlendMode blend)
        => $"res://Shaders/Mat_FogBoxVolume{(blend == BlendMode.Alpha ? string.Empty : BlendFamily(blend))}.gdshader";

    private static string BlendFamily(BlendMode blend) => blend switch
    {
        BlendMode.Additive => "Add",
        BlendMode.Multiply => "Mul",
        BlendMode.Alpha => "Alpha",
        BlendMode.Transparent => "Transparent",
        _ => string.Empty
    };

    private static string ReflectionShaderPath(Culling culling, BlendMode blend)
        => $"res://Shaders/Mat_Reflection{BlendVariant(blend)}{CullVariant(culling)}.gdshader";

    private static string FresnelShaderPath(Culling culling, BlendMode blend)
        => $"res://Shaders/Mat_Fresnel{BlendVariant(blend)}{CullVariant(culling)}.gdshader";

    // must match MaterialVariantSource.UnlitFile names, fragile. Cutout gets its own file so the discard stays out of
    // the opaque one
    private static string UnlitShaderPath(Culling culling, BlendMode blend)
        => $"res://Shaders/Mat_Unlit{blend switch { BlendMode.Cutout => "Cutout", BlendMode.Additive => "Add", BlendMode.Multiply => "Mul", BlendMode.Alpha or BlendMode.Transparent => "Alpha", _ => string.Empty }}{CullVariant(culling)}.gdshader";

    private static string OverlayUnlitShaderPath(Culling culling, BlendMode blend)
        => blend is BlendMode.Alpha or BlendMode.Transparent
            ? $"res://Shaders/Overlay_UnlitAlpha{CullVariant(culling)}.gdshader"
            : "res://Shaders/Overlay_Unlit.gdshader";

    // FOUR VARIANTS NOT THREE. opaque and cutout share the empty one, writing ALPHA at all means transparent pass, no
    // depth write, sorted per object, thanks godot -xlinka
    private static string BlendVariant(BlendMode blend) => blend switch
    {
        BlendMode.Additive => "Add",
        BlendMode.Multiply => "Mul",
        BlendMode.Alpha or BlendMode.Transparent => "Alpha",
        _ => string.Empty
    };

    private static string CullVariant(Culling culling) => culling switch
    {
        Culling.Front => "FrontCull",
        Culling.None => "DoubleSided",
        _ => string.Empty
    };

    // cutout gets its own files here so the discard stays out of the opaque ones. transparent too, its premultiplied
    // and Alpha is a plain fade -xlinka
    private static string MetallicShaderPath(Culling culling, BlendMode blend)
        => $"res://Shaders/Mat_PBS_Metallic{blend switch { BlendMode.Cutout => "Cutout", BlendMode.Transparent => "Transparent", _ => BlendVariant(blend) }}{CullVariant(culling)}.gdshader";

    private static string SpecularShaderPath(Culling culling, BlendMode blend)
        => $"res://Shaders/Mat_PBS_Specular{(blend == BlendMode.Cutout ? "Cutout" : string.Empty)}{CullVariant(culling)}.gdshader";

    private static string XiexeShaderPath(Culling culling) => culling switch
    {
        Culling.Front => "res://Shaders/Mat_XiexeFrontCull.gdshader",
        Culling.None => "res://Shaders/Mat_XiexeDoubleSided.gdshader",
        _ => "res://Shaders/Mat_Xiexe.gdshader"
    };

    private static string ToonShaderPath(Culling culling) => culling switch
    {
        Culling.Front => "res://Shaders/Mat_ToonFrontCull.gdshader",
        Culling.None => "res://Shaders/Mat_ToonDoubleSided.gdshader",
        _ => "res://Shaders/Mat_Toon.gdshader"
    };

    // the mobile renderer gets the opaque file for a solid albedo. the desktop renderer keeps the blended one, its
    // occlusion and indirect light only reach opaque surfaces and would change how a solid one looks - xlinka
    private static bool? _mobileRenderer;

    private static string FlatToonShaderPath(bool blended)
    {
        _mobileRenderer ??= RenderingServer.GetCurrentRenderingMethod() == "mobile";
        return blended || _mobileRenderer != true
            ? "res://Shaders/Mat_FlatToon.gdshader"
            : "res://Shaders/Mat_FlatToonOpaque.gdshader";
    }

    public void SetFloat(string property, float value)
    {
        if (property == "RenderQueue")
        {
            _renderQueue = (int)value;
        }

        Stage(property, value);
    }

    public void SetInt(string property, int value)
    {
        if (property == "RenderQueue")
        {
            _renderQueue = value;
        }

        // depth write/test are compile-time render_modes ffs so ZWrite.On or ZTest Always/Disabled swap UI_Unlit
        // variants
        // uniform values persist
        if (_materialType == MaterialType.UIUnlit && _shaderMaterial != null)
        {
            if (property == "ZWrite")
                _uiZWriteOn = value == 2; // ZWrite.On
            else if (property == "ZTest")
                _uiZTestOff = value == 0 || value == 8; // Disabled / Always
            // a material wearing source it wrote for a state the three files dont cover, other culling or depth bias,
            // names the file itself when it goes back to one, see UIUnlitMaterial
            if (property is "ZWrite" or "ZTest" && _customSource == null)
            {
                string shaderPath = _uiZTestOff
                    ? "res://Shaders/UI_UnlitOverlay.gdshader"
                    : _uiZWriteOn
                        ? "res://Shaders/UI_UnlitZWrite.gdshader"
                        : "res://Shaders/UI_Unlit.gdshader";
                var shader = UiShader(shaderPath);
                if (shader != null && _shaderMaterial.Shader != shader)
                    _shaderMaterial.Shader = shader;
            }
        }

        // same swap for UI text, overlay glyphs must skip the depth test too or world geometry cuts the labels
        // -xlinka
        if (_materialType == MaterialType.UIText && _shaderMaterial != null && property == "ZTest")
        {
            _uiZTestOff = value == 0 || value == 8; // Disabled / Always
            string shaderPath = _uiZTestOff
                ? "res://Shaders/UI_TextOverlay.gdshader"
                : "res://Shaders/UI_Text.gdshader";
            var shader = UiShader(shaderPath);
            if (shader != null && _shaderMaterial.Shader != shader)
                _shaderMaterial.Shader = shader;
        }

        Stage(property, value);
    }

    public void SetBool(string property, bool value)
    {
        if (_shaderMaterial != null)
        {
            if (_materialType == MaterialType.Wireframe && property == "DrawOverDepth")
            {
                SwapShader(value
                    ? "res://Shaders/Mat_WireframeOverlay.gdshader"
                    : "res://Shaders/Mat_Wireframe.gdshader");
                return;
            }

            if (_materialType == MaterialType.Panorama && property == "DepthWrite")
            {
                _depthWrite = value;
                SwapShader(PanoramaShaderPath(_blendMode, value));
                return;
            }

            if (_materialType == MaterialType.LitVertexColor && property == "UseVertexAlpha")
            {
                SwapShader(value
                    ? "res://Shaders/Mat_PBS_VertexColorTransparent.gdshader"
                    : "res://Shaders/Mat_PBS_VertexColor.gdshader");
                return;
            }

            if (_materialType == MaterialType.FlatToon && property == "Blended")
            {
                SwapShader(FlatToonShaderPath(value));
                return;
            }
        }

        Stage(property, value);
    }

    // Godot frees a shader nothing wears and the next canvas recompiles it, christ, so every file stays loaded in
    // ShaderFiles -xlinka
    private static Shader? UiShader(string path) => ShaderFiles.Load(path);

    private void SwapShader(string shaderPath)
    {
        WearFile(_shaderMaterial, shaderPath, _materialType, nextPass: false);
    }

    public void SetColor(string property, colorHDR value)
    {
        Stage(property, new Color(value.r, value.g, value.b, value.a));
    }

    public void SetFloat2(string property, float2 value)
    {
        Stage(property, new Vector2(value.x, value.y));
    }

    // SetFloat2 only stages, the shader param waits for ApplyChanges which re-pushes the lot. this flushes one for
    // per-frame scroll clip_offset -xlinka
    public void ApplyFloat2Now(string property, float2 value)
    {
        ForgetStreamTilings();
        // written outside the update so only the components own material sees it
        if (_shared != null)
        {
            _noShare = true;
            LeaveShared();
            _updated?.Invoke();
        }
        var v = new Vector2(value.x, value.y);
        _pendingProperties[property] = v;
        ApplyProperty(property, v);
        if (SameTargetAsApplied())
            _applied[property] = v;
    }

    // a renderer drawing a copy of this material with extra slot passes behind it keeps the copy in step through this
    internal event Action<string, object>? StagedApplied;

    public void ApplyStagedNow(string property)
    {
        if (!_pendingProperties.TryGetValue(property, out var value))
            return;
        ForgetStreamTilings();
        // written outside the update so only the components own material sees it
        if (_shared != null)
        {
            _noShare = true;
            LeaveShared();
            _updated?.Invoke();
        }
        bool same = SameTargetAsApplied();
        if (same && _applied.TryGetValue(property, out var was) && Equals(was, value))
            return;
        ApplyProperty(property, value);
        if (same)
            _applied[property] = value;
        StagedApplied?.Invoke(property, value);
    }

    public void SetFloat3(string property, float3 value)
    {
        Stage(property, new Vector3(value.x, value.y, value.z));
    }

    public void SetFloat4(string property, float4 value)
    {
        Stage(property, new Vector4(value.x, value.y, value.z, value.w));
    }

    // A TEXTURE THAT IS ASSIGNED BUT NOT YET ON THE GPU IS NOT THE SAME AS NO TEXTURE
    // GPU upload is deferred to main and can land after FullyLoaded with no further notification, cheers
    // track nulls written over a real assignment so the material can come back for it -xlinka
    private readonly HashSet<string> _texturesNotReady = new();

    public bool HasTexturesStillArriving => _texturesNotReady.Count > 0;

    public string TexturesStillArriving => string.Join(",", _texturesNotReady);

    public void SetTexture(string property, TextureAsset texture)
    {
        // a picture of ours binds without being kept whole, the sweep places every renderer wearing this material
        var picture = texture?.Hook as TextureAssetHook;
        StageStreamTexture(property, picture is { IsValid: true } ? picture : null);
        if (picture is { IsValid: true })
        {
            _pendingProperties[property] = picture.BoundTexture;
            _texturesNotReady.Remove(property);
        }
        else if (texture?.Hook is IGodotTexture textureHook && textureHook.IsValid)
        {
            _pendingProperties[property] = textureHook.GodotTexture2D!;
            _texturesNotReady.Remove(property);
        }
        else
        {
            _pendingProperties[property] = null!;
            if (texture != null)
                _texturesNotReady.Add(property);
            else
                _texturesNotReady.Remove(property);
        }

        // a texture with a second picture for the right eye binds it beside the first under <Property>Right which the
        // name mapping turns into <property>_right
        // everything else only reads the left one -xlinka
        var rightEye = texture?.Hook is IStereoGodotTexture stereo ? stereo.RightEyeTexture2D : null;
        var (rightName, profileName) = SideNames(property);
        _pendingProperties[rightName] = rightEye!;

        // how the picture was stored rides beside it as <property>_profile, for slots that read it
        Stage(profileName, (int)(texture?.Profile ?? TextureProfile.Slot));

        if (texture != null && (texture.Filter != TextureFilter.Slot || texture.SlotWrap != null))
        {
            var ask = (texture.Filter, texture.SlotWrap);
            if (!_samplerAsks.TryGetValue(property, out var had) || !had.Equals(ask))
            {
                _samplerAsks[property] = ask;
                _samplerAskVersion++;
            }
        }
        else if (_samplerAsks.Remove(property))
            _samplerAskVersion++;

        // a canvas material bound to a frame sheet plays it, the stencil-tested one under a round mask too. bound to
        // anything else it shows a still
        if ((_materialType is MaterialType.UIUnlit or MaterialType.UIStencilTest) && property == "Texture")
        {
            int frames = texture != null && texture.AnimationFrames > 1 ? texture.AnimationFrames : 1;
            Stage("FrameCount", frames);
            Stage("FrameColumns", frames > 1 ? texture!.AnimationColumns : 1);
            Stage("FrameRate", texture != null && frames > 1 && texture.AnimationFps > 0f ? texture.AnimationFps : 10f);
        }
    }

    // uniforms only a custom shader has, turned into the renderers own types when applied, see
    // MaterialPropertyApplicator.ToVariant. a run of pictures is bound here since only this side knows them - xlinka
    public void SetUniform(string property, object value)
    {
        if (value is not TextureAsset[] textures)
        {
            _pendingProperties[property] = value;
            return;
        }
        var bound = new Texture2D?[textures.Length];
        bool waiting = false;
        for (int i = 0; i < textures.Length; i++)
        {
            bound[i] = textures[i]?.Hook switch
            {
                TextureAssetHook { IsValid: true } own => own.BoundTexture,
                IGodotTexture { IsValid: true } other => other.GodotTexture2D,
                _ => null,
            };
            waiting |= textures[i] != null && bound[i] == null;
        }
        if (waiting)
            _texturesNotReady.Add(property);
        else
            _texturesNotReady.Remove(property);
        // the same pictures hand back the same array, the apply step skips it then
        if (_pictureRuns.TryGetValue(property, out var was) && SamePictures(was.Pictures, bound))
        {
            _pendingProperties[property] = was.Bound;
            return;
        }
        var run = new global::Godot.Collections.Array();
        foreach (var picture in bound)
            run.Add(picture == null ? default : Variant.From(picture));
        _pictureRuns[property] = (bound, run);
        _pendingProperties[property] = run;
    }

    private readonly Dictionary<string, (Texture2D?[] Pictures, global::Godot.Collections.Array Bound)> _pictureRuns = new(StringComparer.Ordinal);

    private static bool SamePictures(Texture2D?[] a, Texture2D?[] b)
    {
        if (a.Length != b.Length)
            return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (!ReferenceEquals(a[i], b[i]))
                return false;
        }
        return true;
    }

    // every material sets its RenderQueue on every update so priority comes through the property path
    // resetting it here writes 0 each update and since an unchanged queue property gets skipped a material with its
    // own queue sticks at 0 from its second update on, nasty one -xlinka
    public void Clear()
    {
        _pendingProperties.Clear();
        ClearStreamStaging();
    }

    public void ApplyChanges(Action callback)
    {
        LumoraLogger.Debug($"MaterialAssetHook.ApplyChanges: Applying {_pendingProperties.Count} properties, usesShader={_usesShaderMaterial}");
        WearSamplerVariants();
        bool moved = _keyStale;
        if (!SameTargetAsApplied())
        {
            _applied.Clear();
            _appliedMaterial = IdOf(DrawnMaterial as GodotObject);
            _appliedShader = IdOf(_shaderMaterial?.Shader);
            _appliedNextShader = IdOf(_nextPassMaterial?.Shader);
            moved = true;
        }
        bool written = false;
        foreach (var (property, value) in _pendingProperties)
        {
            if (_applied.TryGetValue(property, out var was) && Equals(was, value))
                continue;
            ApplyProperty(property, value);
            _applied[property] = value;
            moved = true;
            written = true;
        }

        if (callback != null)
            _updated = callback;
        // a material written update after update, a scroll or a pulse, draws its own copy and stays out of the shared
        // table. re-keying it every update hashed every property, built a new entry each time and, with twins moving
        // in step, cloned a fresh shared material every frame. its next write after a quiet spell shares it again
        // -xlinka
        if (written && StillMoving())
        {
            _keyStale = true;
            LeaveShared();
        }
        else if (moved)
            Reshare();

        BindStreamTextures();
        callback?.Invoke();
    }

    // SAMPLERS

    // Queues above the opaque band need an alpha-writing shader variant, combined with sampler variants. - xlinka
    // Poiyomi keeps its imported queue to avoid a separate cold shader compilation. - xlinka
    private bool Lifted => _materialType != MaterialType.Poiyomi && MaterialPropertyApplicator.WantsTransparentPass(_renderQueue);

    private void WearSamplerVariants()
    {
        if (!_usesShaderMaterial || _materialType == MaterialType.ShellFur)
            return;
        bool lift = Lifted;
        if (_samplerAsks.Count == 0 && _mainSampler.Key == null && _nextSampler.Key == null && !lift && !CustomPassSamplersWorn())
            return;
        if (_shaderMaterial != null)
            WearSamplerVariant(_shaderMaterial, _mainSampler, lift);
        if (_nextPassMaterial != null)
            WearSamplerVariant(_nextPassMaterial, _nextSampler, false);
        // a lifted main pass takes its passes with it or they draw in the opaque pass before it
        WearCustomPassSamplers(lift);
    }

    private void WearSamplerVariant(ShaderMaterial material, SamplerState state, bool lift)
    {
        var current = material.Shader;
        if (current == null)
            return;
        if (ReferenceEquals(current, state.Worn) && state.SeenAsks == _samplerAskVersion && state.SeenLift == lift
            && state.SeenType == _materialType)
            return;
        state.SeenAsks = _samplerAskVersion;
        state.SeenLift = lift;
        state.SeenType = _materialType;
        if (!ReferenceEquals(current, state.Worn))
        {
            if (!ReferenceEquals(current, state.Base))
            {
                state.Base = current;
                state.Key = null;
                state.Source = null;
            }
            state.Worn = current;
        }
        var shader = state.Base!;

        Dictionary<string, SamplerVariants.Wanted>? wanted = null;
        foreach (var (property, ask) in _samplerAsks)
        {
            string uniform = MaterialPropertyApplicator.UniformName(_materialType, property);
            if (!SamplerVariants.TryDeclared(shader, uniform, out var declared))
                continue;
            var want = SamplerVariants.Ask(ask.Filter, ask.Wrap, declared.Filter, declared.Repeat);
            // a sampler with no repeat hint repeats
            if ((want.Filter == null || want.Filter == declared.Filter) && (want.Repeat == null || want.Repeat == (declared.Repeat ?? "repeat_enable"))
                && !want.Remaps)
                continue;
            (wanted ??= new Dictionary<string, SamplerVariants.Wanted>(StringComparer.Ordinal))[uniform] = want;
        }

        if (wanted == null && !lift)
        {
            state.Key = null;
            state.Source = null;
            if (!ReferenceEquals(material.Shader, shader))
                material.Shader = shader;
            state.Worn = shader;
            return;
        }

        var parts = new List<string>(wanted?.Count ?? 0);
        if (wanted != null)
        {
            foreach (var (uniform, want) in wanted)
                parts.Add(uniform + ":" + want.Filter + ":" + want.Repeat + ":" + want.U + ":" + want.V);
        }
        parts.Sort(StringComparer.Ordinal);
        string key = string.Join(";", parts) + (lift ? "|transparent" : string.Empty);
        if (key != state.Key)
        {
            state.Key = key;
            string? built = wanted != null ? SamplerVariants.Build(shader, wanted) : null;
            // null from the lift, the shader already draws in the transparent pass
            if (lift)
                built = OverlayShaders.Lift(built ?? shader.Code) ?? built;
            state.Source = built;
        }
        if (state.Source == null)
        {
            if (!ReferenceEquals(material.Shader, shader))
                material.Shader = shader;
            state.Worn = shader;
            return;
        }
        string source = state.Source;
        var variant = CustomShaderCache.Get(source, ready =>
        {
            if (state.Source != source || !GodotObject.IsInstanceValid(material) || !ReferenceEquals(material.Shader, state.Worn))
                return;
            material.Shader = ready;
            state.Worn = ready;
            Reshare();
            _updated?.Invoke();
        }, BuildsLate);
        // until the copy compiles the pass wears its own shader
        var wear = variant ?? shader;
        if (!ReferenceEquals(material.Shader, wear))
            material.Shader = wear;
        state.Worn = wear;
    }

    // SHARING

    private static readonly object SharedLock = new();
    private static readonly Dictionary<string, object> NoProperties = new();
    private static readonly Dictionary<int, SharedMaterial> Shared = new();
    private SharedMaterial? _shared;
    // writes closer together than this count as one run, a quarter second holds a 4 Hz blink
    private static readonly long MovingGapTicks = System.Diagnostics.Stopwatch.Frequency / 4;
    private long _lastWrite;
    private int _writesInRow;

    private bool StillMoving()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        _writesInRow = _lastWrite != 0 && now - _lastWrite < MovingGapTicks ? _writesInRow + 1 : 0;
        _lastWrite = now;
        return _writesInRow >= 2;
    }
    private Action? _updated;
    private bool _keyStale = true;
    private bool _noShare;

    // draws the same whatever its drawn with or next to, a surface material nothing writes outside an update, opaque,
    // no second pass
    // a batch of moving objects can wear it, see MoverBatches
    internal bool Batchable => !_noShare && _usesShaderMaterial && _customSource == null && _nextPassMaterial == null && _holdMain == null
        && SharesSurfaces(_materialType) && _blendMode is BlendMode.Opaque or BlendMode.Cutout && !Lifted;

    // solid everywhere its drawn, our surface material, opaque, no cutouts, nothing chained after it
    // what it covers can be skipped, see StaticOccludersHook
    internal bool DrawsSolid => _usesShaderMaterial && _customSource == null && _nextPassMaterial == null && _holdMain == null
        && SharesSurfaces(_materialType) && _materialType != MaterialType.Wireframe && _blendMode == BlendMode.Opaque && !Lifted;

    internal bool DepthTested => _usesShaderMaterial && _customSource == null && SharesSurfaces(_materialType);

    // surface materials only, nothing outside an update writes to them and none chains a second pass
    private static bool SharesSurfaces(MaterialType type) => type is MaterialType.Lit
        or MaterialType.LitSpecular or MaterialType.LitFrontBack or MaterialType.LitFrontBackSpecular or MaterialType.LitTriplanar
        or MaterialType.LitVertexColor or MaterialType.LitTintMask or MaterialType.Unlit
        or MaterialType.Fresnel or MaterialType.FresnelBlend or MaterialType.Mirror
        or MaterialType.Matcap or MaterialType.Wireframe;

    private void Reshare()
    {
        _keyStale = false;
        var material = _shaderMaterial;
        if (_noShare || !_usesShaderMaterial || material == null || _nextPassMaterial != null || _customSource != null
            || !SharesSurfaces(_materialType) || material.NextPass != null)
        {
            LeaveShared();
            return;
        }

        ulong shader = IdOf(material.Shader);
        if (shader == 0)
        {
            LeaveShared();
            return;
        }

        int priority = material.RenderPriority;
        var hash = new HashCode();
        hash.Add(_materialType);
        hash.Add(shader);
        hash.Add(priority);
        hash.Add(_blendMode);
        hash.Add(_culling);
        foreach (var (property, value) in _applied)
        {
            hash.Add(property);
            hash.Add(value);
        }
        int key = hash.ToHashCode();

        if (_shared != null && _shared.Hash == key && _shared.Matches(this, shader, priority))
            return;
        LeaveShared();

        Action? founderUpdated = null;
        lock (SharedLock)
        {
            Shared.TryGetValue(key, out var head);
            for (var entry = head; entry != null; entry = entry.Next)
            {
                if (!entry.Matches(this, shader, priority))
                    continue;
                entry.Users++;
                _shared = entry;
                if (entry.Material == null)
                {
                    entry.Material = MaterialPropertyApplicator.CloneWithBlock(material, _materialType, NoProperties);
                    founderUpdated = entry.Founder?._updated;
                    entry.Founder = null;
                }
                break;
            }
            if (_shared == null)
            {
                _shared = new SharedMaterial(this, key, shader, priority) { Next = head };
                Shared[key] = _shared;
            }
        }
        founderUpdated?.Invoke();
    }

    private void LeaveShared()
    {
        var entry = _shared;
        if (entry == null)
            return;
        _shared = null;
        lock (SharedLock)
        {
            if (ReferenceEquals(entry.Founder, this))
                entry.Founder = null;
            if (--entry.Users > 0)
                return;
            if (!Shared.TryGetValue(entry.Hash, out var head))
                return;
            if (ReferenceEquals(head, entry))
            {
                if (entry.Next != null)
                    Shared[entry.Hash] = entry.Next;
                else
                    Shared.Remove(entry.Hash);
                return;
            }
            for (var at = head; at.Next != null; at = at.Next)
            {
                if (ReferenceEquals(at.Next, entry))
                {
                    at.Next = entry.Next;
                    return;
                }
            }
        }
    }

    private sealed class SharedMaterial
    {
        public readonly int Hash;
        public SharedMaterial? Next;
        public Material? Material;
        public MaterialAssetHook? Founder;
        public int Users = 1;
        private readonly MaterialType _type;
        private readonly ulong _shader;
        private readonly int _priority;
        private readonly BlendMode _blend;
        private readonly Culling _culling;
        private readonly string[] _names;
        private readonly object[] _values;

        public SharedMaterial(MaterialAssetHook founder, int hash, ulong shader, int priority)
        {
            Hash = hash;
            Founder = founder;
            _type = founder._materialType;
            _shader = shader;
            _priority = priority;
            _blend = founder._blendMode;
            _culling = founder._culling;
            _names = new string[founder._applied.Count];
            _values = new object[founder._applied.Count];
            int i = 0;
            foreach (var (property, value) in founder._applied)
            {
                _names[i] = property;
                _values[i++] = value;
            }
        }

        public bool Matches(MaterialAssetHook hook, ulong shader, int priority)
        {
            if (_type != hook._materialType || _shader != shader || _priority != priority || _blend != hook._blendMode
                || _culling != hook._culling || _names.Length != hook._applied.Count)
                return false;
            int i = 0;
            foreach (var (property, value) in hook._applied)
            {
                if (!string.Equals(_names[i], property, StringComparison.Ordinal) || !Equals(_values[i], value))
                    return false;
                i++;
            }
            return true;
        }
    }

    private bool SameTargetAsApplied()
        => _appliedMaterial != 0 && _appliedMaterial == IdOf(DrawnMaterial as GodotObject)
           && _appliedShader == IdOf(_shaderMaterial?.Shader) && _appliedNextShader == IdOf(_nextPassMaterial?.Shader);

    private static ulong IdOf(GodotObject? value)
        => value != null && GodotObject.IsInstanceValid(value) ? value.GetInstanceId() : 0UL;

    private void ApplyProperty(string property, object value)
    {
        if (_materialType == MaterialType.Poiyomi)
        {
            // the outline pass compiles the same includes as the surface, so it reads every property the surface does
            MaterialPropertyApplicator.Apply(_shaderMaterial, _materialType, property, value);
            if (_nextPassMaterial != null)
                MaterialPropertyApplicator.Apply(_nextPassMaterial, _materialType, property, value);
            // and a 2nd pass with its outline in the pass list, see MaterialAssetHook.Passes
            if (_customPasses.Count > 0)
                ApplyToCustomPasses(property, value);
            return;
        }

        // a blended two-sided surface draws its front faces on the next pass off the same inputs
        // written to the pass chained yet or not, it chains once its shader compiles and the values have to be there
        // already
        if (_materialType == MaterialType.NamedShader)
        {
            MaterialPropertyApplicator.Apply(_shaderMaterial, _materialType, property, value);
            if (_nextPassMaterial != null)
                MaterialPropertyApplicator.Apply(_nextPassMaterial, _materialType, property, value);
            return;
        }

        // a custom shaders passes read the same values by name, see MaterialAssetHook.Passes
        if (_customPasses.Count > 0)
        {
            ApplyCustomPassProperty(property, value);
            return;
        }

        // every fur shell reads every property the skin does
        if (_materialType == MaterialType.ShellFur)
        {
            for (var pass = _shaderMaterial as Material; pass != null; pass = pass.NextPass)
                MaterialPropertyApplicator.Apply(pass, _materialType, property, value);
            return;
        }

        // outline controls belong to the chained hull material, not the lit surface, the base shader has no such
        // uniforms and would swallow the write
        if (_nextPassMaterial != null
            && property is "OutlineWidth" or "OutlineColor" or "OutlineMask" or "UseOutlineMask"
                or "OutlineTexture" or "UseOutlineTexture" or "OutlineTextureScale" or "OutlineTextureOffset")
        {
            MaterialPropertyApplicator.Apply(_nextPassMaterial, _materialType, property, value);
            return;
        }

        MaterialPropertyApplicator.Apply(DrawnMaterial as Material, _materialType, property, value);
    }

    private void ApplyStandardMaterialProperty(string property, object value)
    {
        switch (property)
        {
            case "TintColor":
            case "AlbedoColor":
                if (value is Color c) _standardMaterial.AlbedoColor = c;
                break;
            case "Texture":
            case "AlbedoTexture":
                _standardMaterial.AlbedoTexture = value as Texture2D;
                break;

            case "Metallic":
                if (value is float m) _standardMaterial.Metallic = m;
                break;
            case "Smoothness":
                if (value is float s) _standardMaterial.Roughness = 1.0f - s;
                break;
            case "MetallicMap":
                if (value is Texture2D metallicTex)
                {
                    _standardMaterial.MetallicTexture = metallicTex;
                    _standardMaterial.MetallicTextureChannel = BaseMaterial3D.TextureChannel.Red;
                }
                else
                {
                    _standardMaterial.MetallicTexture = null;
                }
                break;

            case "NormalMap":
                _standardMaterial.NormalEnabled = value != null;
                _standardMaterial.NormalTexture = value as Texture2D;
                break;
            case "NormalScale":
                if (value is float ns) _standardMaterial.NormalScale = ns;
                break;

            case "EmissiveColor":
                if (value is Color ec)
                {
                    bool hasEmission = ec.R > 0 || ec.G > 0 || ec.B > 0;
                    _standardMaterial.EmissionEnabled = hasEmission;
                    if (hasEmission)
                    {
                        _standardMaterial.Emission = ec;
                        _standardMaterial.EmissionEnergyMultiplier = 1.0f;
                    }
                }
                break;
            case "EmissiveMap":
                if (value is Texture2D emissiveTex)
                {
                    _standardMaterial.EmissionEnabled = true;
                    _standardMaterial.EmissionTexture = emissiveTex;
                }
                else if (_standardMaterial.Emission == new Color(0, 0, 0))
                {
                    _standardMaterial.EmissionEnabled = false;
                }
                break;

            case "OcclusionMap":
                _standardMaterial.AOEnabled = value != null;
                _standardMaterial.AOTexture = value as Texture2D;
                break;

            // StandardMaterial3D takes detail tiling from bloody UV2 so detail scale/offset go on UV2Scale/UV2Offset
            case "DetailAlbedoTexture":
                _standardMaterial.DetailEnabled = value != null || _standardMaterial.DetailNormal != null;
                _standardMaterial.DetailAlbedo = value as Texture2D;
                if (value != null)
                {
                    _standardMaterial.DetailUVLayer = BaseMaterial3D.DetailUV.UV2;
                    // multiply is what detail albedo means, darken and tint the base, never replace it
                    _standardMaterial.DetailBlendMode = BaseMaterial3D.BlendModeEnum.Mul;
                }
                break;
            case "DetailNormalMap":
                _standardMaterial.DetailEnabled = value != null || _standardMaterial.DetailAlbedo != null;
                _standardMaterial.DetailNormal = value as Texture2D;
                if (value != null)
                    _standardMaterial.DetailUVLayer = BaseMaterial3D.DetailUV.UV2;
                break;
            // UV2Scale NOT Uv2Scale. godots binding generator capitalised the UV1 and UV2 pairs differently in this
            // build so the obvious spelling doesnt compile. fucking cursed
            case "DetailTextureScale":
                if (value is Vector2 dts) _standardMaterial.UV2Scale = new Vector3(dts.X, dts.Y, 1);
                break;
            case "DetailTextureOffset":
                if (value is Vector2 dto) _standardMaterial.UV2Offset = new Vector3(dto.X, dto.Y, 0);
                break;
            case "DetailNormalScale":
                // StandardMaterial3D has no separate detail normal strength, the one normal scale covers both so a
                // detail-only material still gets depth
                if (value is float dns && _standardMaterial.DetailNormal != null)
                    _standardMaterial.NormalScale = dns;
                break;

            case "HeightMap":
                _standardMaterial.HeightmapEnabled = value != null;
                _standardMaterial.HeightmapTexture = value as Texture2D;
                break;
            case "HeightScale":
                if (value is float hs) _standardMaterial.HeightmapScale = hs;
                break;

            // Godot has one depth offset, no factor/units pair, so anything non-zero turns the bias on and sign picks
            // direction
            case "OffsetFactor":
            case "OffsetUnits":
                if (value is float off && off != 0f)
                    _standardMaterial.RenderPriority = System.Math.Clamp(
                        _standardMaterial.RenderPriority + (off < 0f ? 1 : -1), -128, 127);
                break;

            case "AlphaCutoff":
                if (value is float ac) _standardMaterial.AlphaScissorThreshold = ac;
                break;
            case "RenderQueue":
                ApplyRenderPriority(value);
                break;

            case "TextureScale":
                if (value is Vector2 scale)
                {
                    _standardMaterial.Uv1Scale = new Vector3(scale.X, scale.Y, 1);
                }
                break;
            case "TextureOffset":
                if (value is Vector2 offset)
                {
                    _standardMaterial.Uv1Offset = new Vector3(offset.X, offset.Y, 0);
                }
                break;
        }
    }

    private void ApplyShaderMaterialProperty(string property, object value)
    {
        if (_shaderMaterial == null)
            return;

        if (property == "RenderQueue")
        {
            ApplyRenderPriority(value);
            return;
        }

        string shaderParam = ToSnakeCase(property);

        // UI/text shaders share Unlits albedo_* uniforms but keep alpha_cutoff, Unlit has alpha_scissor_threshold ffs
        bool isUnlit = _materialType == MaterialType.Unlit;
        bool isAlbedoShader = isUnlit || _materialType is MaterialType.UIUnlit or MaterialType.UIDualColor or MaterialType.UIText or MaterialType.Text;
        bool isMetaball = _materialType == MaterialType.Metaball;
        string mappedParam = property switch
        {
            "TintColor" => isAlbedoShader ? "albedo_color" : "tint_color",
            "Texture" => isAlbedoShader ? "albedo_texture" : "main_texture",
            "AlbedoColor" => "albedo_color",
            "AlbedoTexture" => "albedo_texture",
            "TextureScale" => isAlbedoShader ? "uv_scale" : "texture_scale",
            "TextureOffset" => isAlbedoShader ? "uv_offset" : "texture_offset",
            "AlphaCutoff" => isUnlit ? "alpha_scissor_threshold" : "alpha_cutoff",
            // Metaball uniforms. explicit map so renaming the C# fields doesnt break the shader binding -xlinka
            "TintA" when isMetaball => "tint_a",
            "TintB" when isMetaball => "tint_b",
            "BlobRadius" when isMetaball => "blob_radius",
            "BlobSmoothness" when isMetaball => "blob_smoothness",
            "BlobCount" when isMetaball => "blob_count",
            "RiseSpeed" when isMetaball => "rise_speed",
            "VolumeExtents" when isMetaball => "volume_extents",
            "VolumeHeight" when isMetaball => "volume_height",
            "VolumeOffset" when isMetaball => "volume_offset",
            "RimStrength" when isMetaball => "rim_strength",
            "RimFalloff" when isMetaball => "rim_falloff",
            "FresnelPower" when isMetaball => "fresnel_power",
            "AlphaScale" when isMetaball => "alpha_scale",
            "EmissionStrength" when isMetaball => "emission_strength",
            "TimeScale" when isMetaball => "time_scale",
            _ => shaderParam
        };

        if (value == null)
        {
            if (property == "Texture" && isAlbedoShader)
            {
                _shaderMaterial.SetShaderParameter("use_albedo_texture", false);
            }
            // a texture member gone null has to be pushed too or the shader keeps sampling the last one
            if (IsClearableTextureMember(property))
                _shaderMaterial.SetShaderParameter("use_" + mappedParam, false);
            return;
        }

        // shader maps take use_<name> flags. textures are spotted by value since ColorMask is also a channel write enum,
        // only null falls back to the name - xlinka
        if (value is Texture2D)
            _shaderMaterial.SetShaderParameter("use_" + mappedParam, true);

        Variant variantValue = value switch
        {
            float f => Variant.From(f),
            double d => Variant.From((float)d),
            int i => Variant.From(i),
            bool b => Variant.From(b),
            string s => Variant.From(s),
            Vector2 v2 => Variant.From(v2),
            Vector3 v3 => Variant.From(v3),
            Vector4 v4 => Variant.From(v4),
            Color c => Variant.From(c),
            Texture2D tex => Variant.From(tex),
            Lumora.Core.Math.float2 f2 => Variant.From(new Vector2(f2.x, f2.y)),
            Lumora.Core.Math.float3 f3 => Variant.From(new Vector3(f3.x, f3.y, f3.z)),
            Lumora.Core.Math.colorHDR hdr => Variant.From(new Color(hdr.r, hdr.g, hdr.b, hdr.a)),
            _ => default
        };

        if (variantValue.VariantType != Variant.Type.Nil)
        {
            LumoraLogger.Debug($"MaterialAssetHook.ApplyShaderMaterialProperty: Setting {mappedParam} = {value?.GetType().Name}");
            _shaderMaterial.SetShaderParameter(mappedParam, variantValue);
            if (property == "Texture" && isAlbedoShader)
            {
                _shaderMaterial.SetShaderParameter("use_albedo_texture", value is Texture2D);
            }
        }
        else
        {
            LumoraLogger.Debug($"MaterialAssetHook.ApplyShaderMaterialProperty: Skipping {mappedParam}, value is nil");
        }
    }

    private static bool IsTextureMember(string property)
        => property.EndsWith("Texture", StringComparison.Ordinal)
        || property.EndsWith("Map", StringComparison.Ordinal)
        || (property.EndsWith("Right", StringComparison.Ordinal) && IsTextureMember(property[..^5]))
        || property == "ColorMask";

    // only reached when the value is null, so the name is all there is to go on
    private static bool IsClearableTextureMember(string property) => IsTextureMember(property);

    private static string ToSnakeCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var result = new System.Text.StringBuilder();
        result.Append(char.ToLowerInvariant(text[0]));

        for (int i = 1; i < text.Length; i++)
        {
            if (char.IsUpper(text[i]))
            {
                result.Append('_');
                result.Append(char.ToLowerInvariant(text[i]));
            }
            else
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }

    private void ApplyRenderPriority(object value)
    {
        switch (value)
        {
            case float rqf:
                ApplyRenderPriority((int)rqf);
                break;
            case int rqi:
                ApplyRenderPriority(rqi);
                break;
        }
    }

    private void ApplyRenderPriority(int renderQueue)
    {
        _renderQueue = renderQueue;
        MaterialPropertyApplicator.ApplyRenderPriority(_standardMaterial, renderQueue);
        MaterialPropertyApplicator.ApplyRenderPriority(_shaderMaterial, renderQueue);
        if (_customPasses.Count > 0)
            LinkCustomPasses();
    }

    private static int NormalizeRenderQueue(int renderQueue)
    {
        return renderQueue < 0 ? 0 : System.Math.Clamp(renderQueue, -128, 127);
    }

    public override void Unload()
    {
        UnbindStreamTextures();
        LeaveShared();
        DropCustomPasses();
        _keyStale = true;
        _standardMaterial?.Dispose();
        _standardMaterial = null!;

        _shaderMaterial?.Dispose();
        _shaderMaterial = null!;

        _nextPassMaterial?.Dispose();
        _nextPassMaterial = null!;

        _customSource = null;
        _nextPassSource = null;
        _pendingProperties.Clear();
    }
}

