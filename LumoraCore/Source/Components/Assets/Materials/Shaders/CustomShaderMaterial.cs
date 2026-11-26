// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Assets;

[ComponentCategory("Assets/Materials")]
public sealed class CustomShaderMaterial : MaterialProvider, ICustomInspectorUI
{
    private sealed class UniformObserver
    {
        public Action<float4> ValueChanged = _ => { };
        public Action<ShaderUniformType> TypeChanged = _ => { };
        public Action<bool> IsColorChanged = _ => { };
        public Action<bool> HasRangeChanged = _ => { };
        public Action<float2> RangeChanged = _ => { };
        public ReferenceEvent<IAssetProvider<TextureAsset>> TextureChanged = _ => { };
        public Action<IChangeable> TextureArrived = _ => { };
    }

    public readonly AssetRef<ShaderSourceAsset> Shader;

    // built-in res:// .gdshader path, overrides Shader for engine shaders
    public readonly Sync<string> ShaderPath;

    public readonly SyncList<ShaderUniformParam> Parameters;

    public readonly Sync<BlendMode> BlendMode;

    public readonly Sync<Culling> Culling;

    // -1 = default
    public readonly Sync<int> RenderQueue;

    // drawn after the main pass in this order, each reads the same Parameters by name
    public readonly SyncList<CustomShaderPass> Passes;

    private sealed class PassObserver
    {
        public ReferenceEvent<IAssetProvider<ShaderSourceAsset>> ShaderChanged = _ => { };
        public Action<IChangeable> ShaderArrived = _ => { };
        public Action<BlendMode> BlendChanged = _ => { };
        public Action<Culling> CullingChanged = _ => { };
    }

    private enum PassVerdict
    {
        Waiting,
        Passed,
        Rejected,
        OverCount,
        OverUniforms,
    }

    // Local pass validation cache, keyed by shader text including render modes.
    private sealed class PassCheck
    {
        public string? Text;
        public string Hash = string.Empty;
        public ShaderSourceValidator.Result? Validation;
        public readonly List<string> Uniforms = new();
        public PassVerdict Verdict;
        public int UnionWith;
        private string? _modesFor;
        private BlendMode _modesBlend;
        private Culling _modesCulling;
        private string _withModes = string.Empty;

        public ShaderSourceValidator.Result Check(string text, string? slotName)
        {
            if (Validation != null && ReferenceEquals(text, Text))
                return Validation;
            Text = text;
            var hash = ContentHash.FromString(text);
            if (Validation != null && hash == Hash)
                return Validation;
            Hash = hash;
            Validation = ShaderSourceValidator.Validate(text);
            Uniforms.Clear();
            foreach (var def in ShaderUniformParser.Parse(text))
            {
                if (!Uniforms.Contains(def.Name))
                    Uniforms.Add(def.Name);
            }
            if (!Validation.IsValid)
            {
                LumoraLogger.Warn($"CustomShaderMaterial: a pass shader rejected by sandbox on '{slotName}': {Validation.Errors[0]}"
                    + (Validation.Errors.Count > 1 ? $" (+{Validation.Errors.Count - 1} more)" : ""));
            }
            return Validation;
        }

        public string WithModes(string text, BlendMode blend, Culling culling)
        {
            if (!ReferenceEquals(text, _modesFor) || _modesBlend != blend || _modesCulling != culling)
            {
                _modesFor = text;
                _modesBlend = blend;
                _modesCulling = culling;
                _withModes = ShaderRenderModes.Apply(text, blend, culling);
            }
            return _withModes;
        }
    }

    private readonly Dictionary<CustomShaderPass, PassObserver> _passObservers = new();
    private readonly Dictionary<CustomShaderPass, PassCheck> _passChecks = new();
    // what the hook draws after the main pass and the raw texts they came from, rebuilt only when an input moves
    private readonly List<string> _passSources = new();
    private readonly List<string> _drawnPassTexts = new();
    private readonly List<(string? Text, BlendMode Blend, Culling Culling)> _passInputs = new();
    private readonly List<CustomShaderPass> _passElements = new();
    private string? _passesMain;
    private bool _passesMainDraws;
    private readonly HashSet<string> _passUnion = new(StringComparer.Ordinal);
    private string? _mainUniformsFor;
    private readonly List<string> _mainUniforms = new();
    private readonly List<string> _ensuredPassTexts = new();

    private string _lastShaderHash = null!;
    private readonly Dictionary<ShaderUniformParam, UniformObserver> _uniformObservers = new();
    // values of properties the source stopped declaring, kept in case it declares them again
    // unwire and rewire a texture node and it keeps its texture. authority only, where the list is rebuilt, never saved
    private readonly Dictionary<string, ShaderUniformParamSnapshot> _setAside = new(StringComparer.Ordinal);
    private const int MaxSetAside = 64;
    private bool _isUpdatingMaterial;
    // sandbox verdict cached by content hash, validation is static analysis so no rerun per material update
    // local only, never synced -xlinka
    private ShaderSourceValidator.Result? _validation;
    private string? _validationHash;
    private string? _validatedText;
    private string? _ensuredText;
    private string _ensuredIdle = string.Empty;
    private string? _modesFor;
    private BlendMode _modesBlend;
    private Culling _modesCulling;
    private string _withModes = string.Empty;

    private ShaderSourceValidator.Result ValidateSource(string source)
    {
        // a value change runs a whole material update so looking at the same text again has to cost nothing
        if (_validation != null && ReferenceEquals(source, _validatedText))
        {
            return _validation;
        }
        _validatedText = source;
        var hash = ContentHash.FromString(source);
        if (_validation != null && hash == _validationHash)
        {
            return _validation;
        }
        _validationHash = hash;
        _validation = ShaderSourceValidator.Validate(source);
        if (!_validation.IsValid)
        {
            LumoraLogger.Warn($"CustomShaderMaterial: shader rejected by sandbox on '{Slot?.SlotName.Value}': {_validation.Errors[0]}"
                + (_validation.Errors.Count > 1 ? $" (+{_validation.Errors.Count - 1} more)" : ""));
        }
        return _validation;
    }

    protected override MaterialType MaterialType => MaterialType.Custom;

    public CustomShaderMaterial()
    {
        Shader = new AssetRef<ShaderSourceAsset>(this);
        ShaderPath = new Sync<string>(this, string.Empty);
        Parameters = new SyncList<ShaderUniformParam>();
        BlendMode = new Sync<BlendMode>(this, global::Lumora.Core.Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, global::Lumora.Core.Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);
        Passes = new SyncList<CustomShaderPass>();

        Parameters.ElementsAdded += OnParametersAdded;
        Parameters.ElementsRemoving += OnParametersRemoving;
        Passes.ElementsAdded += OnPassesAdded;
        Passes.ElementsRemoving += OnPassesRemoving;
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        _isUpdatingMaterial = true;
        try
        {
            asset.SetBlendMode(BlendMode.Value);
            asset.SetCulling(Culling.Value);
            asset.SetFloat("RenderQueue", RenderQueue.Value);

            var shaderPath = ShaderPath.Value;
            if (!string.IsNullOrWhiteSpace(shaderPath))
            {
                asset.SetCustomShader(shaderPath);
            }

            var shaderAsset = Shader.Asset;
            var shaderSource = shaderAsset?.Source;
            bool mainDraws = false, passesChecked = false;
            if (!string.IsNullOrWhiteSpace(shaderSource))
            {
                // runs on EVERY peer cos shader text syncs, a remote users material compiles on THIS client
                // an import-time check alone is fucking worthless. ShaderPath for built-in res:// shaders stays
                // trusted and unvalidated -xlinka
                var validation = ValidateSource(shaderSource!);
                if (validation.IsValid)
                {
                    if (string.IsNullOrWhiteSpace(shaderPath))
                    {
                        asset.SetCustomShaderSource(WithModes(shaderSource!));
                        mainDraws = true;
                    }
                    CheckPasses(shaderSource!, mainDraws);
                    passesChecked = true;
                    EnsureUniforms(shaderSource!);
                }
                else if (string.IsNullOrWhiteSpace(shaderPath))
                {
                    // rejected source, a prior update may have compiled an older valid version onto this asset
                    // never leave that rendering under a "REJECTED (not compiled)" verdict. empty source drops to the
                    // materials un-shaded default -xlinka
                    asset.SetCustomShaderSource(string.Empty);
                }
            }
            if (!passesChecked)
                CheckPasses(shaderSource, false);
            // before the values so a pass made now gets every one of them
            asset.SetCustomPassSources(_passSources);

            ApplyParameters(asset);
        }
        finally
        {
            _isUpdatingMaterial = false;
        }
    }

    private string WithModes(string source)
    {
        if (!ReferenceEquals(source, _modesFor) || _modesBlend != BlendMode.Value || _modesCulling != Culling.Value)
        {
            _modesFor = source;
            _modesBlend = BlendMode.Value;
            _modesCulling = Culling.Value;
            _withModes = ShaderRenderModes.Apply(source, _modesBlend, _modesCulling);
        }
        return _withModes;
    }

    // what draws after the main pass, in order, checked like the main source since every pass compiles on every
    // machine. one value per name serves all of them so the uniform cap counts the union, main pass first -xlinka
    private void CheckPasses(string? mainSource, bool mainDraws)
    {
        if (Passes.Count == 0)
        {
            if (_passInputs.Count > 0 || _passSources.Count > 0)
            {
                _passInputs.Clear();
                _passElements.Clear();
                _passSources.Clear();
                _drawnPassTexts.Clear();
            }
            _passesMain = null;
            return;
        }
        if (SamePassInputs(mainSource, mainDraws))
            return;
        _passesMain = mainSource;
        _passesMainDraws = mainDraws;
        _passInputs.Clear();
        _passElements.Clear();
        _passSources.Clear();
        _drawnPassTexts.Clear();
        _passUnion.Clear();
        if (mainSource != null)
        {
            if (!ReferenceEquals(mainSource, _mainUniformsFor))
            {
                _mainUniformsFor = mainSource;
                _mainUniforms.Clear();
                foreach (var def in ShaderUniformParser.Parse(mainSource))
                {
                    if (!_mainUniforms.Contains(def.Name))
                        _mainUniforms.Add(def.Name);
                }
            }
            _passUnion.UnionWith(_mainUniforms);
        }

        int accepted = 0;
        foreach (var pass in Passes)
        {
            var text = pass.Shader.Asset?.Source;
            _passInputs.Add((text, pass.BlendMode.Value, pass.Culling.Value));
            _passElements.Add(pass);
            var check = CheckOf(pass);
            if (string.IsNullOrWhiteSpace(text))
            {
                check.Verdict = PassVerdict.Waiting;
                continue;
            }
            if (!check.Check(text!, Slot?.SlotName.Value).IsValid)
            {
                check.Verdict = PassVerdict.Rejected;
                continue;
            }
            if (accepted >= ShaderSourceValidator.MaxExtraPasses)
            {
                check.Verdict = PassVerdict.OverCount;
                continue;
            }
            int union = _passUnion.Count;
            foreach (var name in check.Uniforms)
            {
                if (!_passUnion.Contains(name))
                    union++;
            }
            check.UnionWith = union;
            if (union > ShaderSourceValidator.MaxUniforms)
            {
                check.Verdict = PassVerdict.OverUniforms;
                continue;
            }
            _passUnion.UnionWith(check.Uniforms);
            check.Verdict = PassVerdict.Passed;
            accepted++;
            if (!mainDraws)
                continue;
            _drawnPassTexts.Add(text!);
            _passSources.Add(check.WithModes(text!, pass.BlendMode.Value, pass.Culling.Value));
        }
    }

    private bool SamePassInputs(string? mainSource, bool mainDraws)
    {
        if (!ReferenceEquals(mainSource, _passesMain) || mainDraws != _passesMainDraws || _passInputs.Count != Passes.Count)
            return false;
        int i = 0;
        foreach (var pass in Passes)
        {
            var was = _passInputs[i];
            if (!ReferenceEquals(pass, _passElements[i]) || !ReferenceEquals(pass.Shader.Asset?.Source, was.Text)
                || pass.BlendMode.Value != was.Blend || pass.Culling.Value != was.Culling)
                return false;
            i++;
        }
        return true;
    }

    private PassCheck CheckOf(CustomShaderPass pass)
    {
        if (!_passChecks.TryGetValue(pass, out var check))
        {
            check = new PassCheck();
            _passChecks[pass] = check;
        }
        return check;
    }

    private static bool SameTexts(List<string> a, List<string> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!ReferenceEquals(a[i], b[i]))
                return false;
        }
        return true;
    }

    private void EnsureUniforms(string shaderSource)
    {
        if (World == null || !World.IsAuthority)
        {
            return;
        }

        // graph properties the output doesn't reach yet stay listed so whatever holds one keeps holding it
        var idle = (Shader.Target as ShaderGraphSource)?.IdleDeclarations ?? string.Empty;
        if (ReferenceEquals(shaderSource, _ensuredText) && idle == _ensuredIdle && SameTexts(_ensuredPassTexts, _drawnPassTexts))
        {
            return;
        }
        _ensuredText = shaderSource;
        _ensuredPassTexts.Clear();
        _ensuredPassTexts.AddRange(_drawnPassTexts);
        var hash = ContentHash.FromString(shaderSource);
        foreach (var text in _drawnPassTexts)
            hash += "|" + ContentHash.FromString(text);
        if (hash == _lastShaderHash && idle == _ensuredIdle)
        {
            return;
        }
        _lastShaderHash = hash;
        _ensuredIdle = idle;

        // in place, a declared property keeps its element so undo steps and dropped textures survive a recompile
        // undeclared ones get set aside by name. a pass adds the names the main pass doesnt declare -xlinka
        var defs = ShaderUniformParser.Parse(shaderSource);
        if (idle.Length > 0)
        {
            defs.AddRange(ShaderUniformParser.Parse(idle));
        }
        foreach (var text in _drawnPassTexts)
        {
            defs.AddRange(ShaderUniformParser.Parse(text));
        }
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in defs)
        {
            declared.Add(def.Name);
        }

        var kept = new Dictionary<string, ShaderUniformParam>(StringComparer.Ordinal);
        var stale = new List<ShaderUniformParam>();
        foreach (var param in Parameters)
        {
            var name = param.Name.Value;
            if (string.IsNullOrEmpty(name) || !declared.Contains(name))
            {
                stale.Add(param);
                if (string.IsNullOrEmpty(name))
                    continue;
                if (_setAside.Count >= MaxSetAside)
                    _setAside.Clear();
                _setAside[name] = new ShaderUniformParamSnapshot(param);
                continue;
            }
            if (kept.TryGetValue(name, out var first))
            {
                // two machines adding the same property at once leave a duplicate, keep one and carry the texture over
                if (first.Texture.Target == null && param.Texture.Target != null && first.Type.Value == param.Type.Value)
                    first.Texture.Target = param.Texture.Target;
                stale.Add(param);
                continue;
            }
            kept.Add(name, param);
        }
        foreach (var param in stale)
        {
            Parameters.Remove(param);
        }

        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in defs)
        {
            if (!done.Add(def.Name))
                continue;
            if (kept.TryGetValue(def.Name, out var param))
            {
                if (param.Type.Value != def.Type)
                {
                    param.Type.Value = def.Type;
                    param.Value.Value = def.HasDefault ? def.DefaultValue : default;
                    if (param.Texture.Target != null)
                        param.Texture.Target = null!;
                }
                param.IsColor.Value = def.IsColor;
                param.HasRange.Value = def.HasRange;
                param.Range.Value = def.Range;
                continue;
            }

            param = Parameters.Add();
            param.Name.Value = def.Name;
            param.Type.Value = def.Type;
            param.IsColor.Value = def.IsColor;
            param.HasRange.Value = def.HasRange;
            param.Range.Value = def.Range;
            if (def.HasDefault)
            {
                param.Value.Value = def.DefaultValue;
            }

            if (_setAside.Remove(def.Name, out var snapshot))
            {
                snapshot.ApplyValue(param);
            }
        }

        LumoraLogger.Debug($"CustomShaderMaterial: Built {Parameters.Count} uniforms for shader");
    }

    private void OnParametersAdded(SyncElementList<ShaderUniformParam> list, int index, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var param = list[index + i];
            AttachUniformObserver(param);
        }

        NotifyUniformChanged();
    }

    private void OnParametersRemoving(SyncElementList<ShaderUniformParam> list, int index, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var param = list[index + i];
            DetachUniformObserver(param);
        }

        NotifyUniformChanged();
    }

    private void AttachUniformObserver(ShaderUniformParam param)
    {
        if (param == null || _uniformObservers.ContainsKey(param))
        {
            return;
        }

        var observer = new UniformObserver
        {
            ValueChanged = _ => NotifyUniformChanged(),
            TypeChanged = _ => NotifyUniformChanged(),
            IsColorChanged = _ => NotifyUniformChanged(),
            HasRangeChanged = _ => NotifyUniformChanged(),
            RangeChanged = _ => NotifyUniformChanged(),
            TextureChanged = _ => NotifyUniformChanged(),
            TextureArrived = _ => NotifyUniformChanged()
        };

        param.Value.OnChanged += observer.ValueChanged;
        param.Type.OnChanged += observer.TypeChanged;
        param.IsColor.OnChanged += observer.IsColorChanged;
        param.HasRange.OnChanged += observer.HasRangeChanged;
        param.Range.OnChanged += observer.RangeChanged;
        param.Texture.OnTargetChange += observer.TextureChanged;
        // texture asset arriving raises Changed on the ref, not a target change
        ((IChangeable)param.Texture).Changed += observer.TextureArrived;

        _uniformObservers[param] = observer;
    }

    private void DetachUniformObserver(ShaderUniformParam param)
    {
        if (param == null || !_uniformObservers.TryGetValue(param, out var observer))
        {
            return;
        }

        param.Value.OnChanged -= observer.ValueChanged;
        param.Type.OnChanged -= observer.TypeChanged;
        param.IsColor.OnChanged -= observer.IsColorChanged;
        param.HasRange.OnChanged -= observer.HasRangeChanged;
        param.Range.OnChanged -= observer.RangeChanged;
        param.Texture.OnTargetChange -= observer.TextureChanged;
        ((IChangeable)param.Texture).Changed -= observer.TextureArrived;

        _uniformObservers.Remove(param);
    }

    private void NotifyUniformChanged()
    {
        if (_isUpdatingMaterial || IsDestroyed)
        {
            return;
        }

        MarkChangeDirty();
    }

    private void OnPassesAdded(SyncElementList<CustomShaderPass> list, int index, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var pass = list[index + i];
            if (pass == null || _passObservers.ContainsKey(pass))
                continue;
            var observer = new PassObserver
            {
                ShaderChanged = _ => NotifyUniformChanged(),
                ShaderArrived = _ => NotifyUniformChanged(),
                BlendChanged = _ => NotifyUniformChanged(),
                CullingChanged = _ => NotifyUniformChanged(),
            };
            pass.Shader.OnTargetChange += observer.ShaderChanged;
            // the source arriving raises Changed on the ref, not a target change
            ((IChangeable)pass.Shader).Changed += observer.ShaderArrived;
            pass.BlendMode.OnChanged += observer.BlendChanged;
            pass.Culling.OnChanged += observer.CullingChanged;
            _passObservers[pass] = observer;
        }
        NotifyUniformChanged();
    }

    private void OnPassesRemoving(SyncElementList<CustomShaderPass> list, int index, int count)
    {
        for (int i = 0; i < count; i++)
            DetachPassObserver(list[index + i]);
        NotifyUniformChanged();
    }

    private void DetachPassObserver(CustomShaderPass pass)
    {
        if (pass == null)
            return;
        _passChecks.Remove(pass);
        if (!_passObservers.Remove(pass, out var observer))
            return;
        pass.Shader.OnTargetChange -= observer.ShaderChanged;
        ((IChangeable)pass.Shader).Changed -= observer.ShaderArrived;
        pass.BlendMode.OnChanged -= observer.BlendChanged;
        pass.Culling.OnChanged -= observer.CullingChanged;
    }

    private void ApplyParameters(MaterialAsset asset)
    {
        foreach (var param in Parameters)
        {
            var name = param.Name.Value;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            switch (param.Type.Value)
            {
                case ShaderUniformType.Float:
                    asset.SetFloat(name, param.Value.Value.x);
                    break;
                case ShaderUniformType.Vec2:
                    asset.SetFloat2(name, new float2(param.Value.Value.x, param.Value.Value.y));
                    break;
                case ShaderUniformType.Vec3:
                    asset.SetFloat3(name, new float3(param.Value.Value.x, param.Value.Value.y, param.Value.Value.z));
                    break;
                case ShaderUniformType.Vec4:
                    if (param.IsColor.Value)
                    {
                        asset.SetColor(name, new colorHDR(param.Value.Value.x, param.Value.Value.y, param.Value.Value.z, param.Value.Value.w));
                    }
                    else
                    {
                        asset.SetFloat4(name, new float4(param.Value.Value.x, param.Value.Value.y, param.Value.Value.z, param.Value.Value.w));
                    }
                    break;
                case ShaderUniformType.Int:
                    asset.SetInt(name, (int)param.Value.Value.x);
                    break;
                case ShaderUniformType.Bool:
                    asset.SetBool(name, param.Value.Value.x >= 0.5f);
                    break;
                case ShaderUniformType.Texture2D:
                    asset.SetTexture(name, param.Texture.Asset);
                    break;
            }
        }
    }

    protected override IEnumerable<IAssetRef> NestedAssetRefs()
    {
        foreach (var param in Parameters)
        {
            if (param.Texture.Target != null)
                yield return param.Texture;
        }
        foreach (var pass in Passes)
        {
            if (pass.Shader.Target != null)
                yield return pass.Shader;
        }
    }

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        foreach (var param in Parameters)
        {
            if (param.Type.Value != ShaderUniformType.Vec4 || !param.IsColor.Value)
            {
                continue;
            }
            var value = param.Value.Value;
            color = new colorHDR(value.x, value.y, value.z, value.w);
            return true;
        }

        color = colorHDR.White;
        return false;
    }

    private readonly struct ShaderUniformParamSnapshot
    {
        private readonly ShaderUniformType _type;
        private readonly float4 _value;
        private readonly IAssetProvider<TextureAsset>? _textureTarget;

        public ShaderUniformParamSnapshot(ShaderUniformParam param)
        {
            _type = param.Type.Value;
            _value = param.Value.Value;
            _textureTarget = param.Texture.Target;
        }

        // type, range and color hint belong to the shader source, carry them over and an edited slider range never arrives
        public void ApplyValue(ShaderUniformParam param)
        {
            if (param.Type.Value != _type)
                return;
            param.Value.Value = _value;
            if (_textureTarget != null)
            {
                param.Texture.Target = _textureTarget;
            }
        }
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var source = Shader.Asset?.Source;
        if (string.IsNullOrWhiteSpace(source))
        {
            AddStatRow(ui, AssetStatsLocale.Shader, string.IsNullOrWhiteSpace(ShaderPath.Value) ? AssetStatsLocale.NoShaderSource : AssetStatsLocale.BuiltIn(ShaderPath.Value));
            return;
        }

        var v = ValidateSource(source!);
        AddStatRow(ui, AssetStatsLocale.Sandbox, v.IsValid ? AssetStatsLocale.Passed : AssetStatsLocale.Rejected);
        for (int i = 0; i < v.Errors.Count && i < 3; i++)
            AddStatRow(ui, i == 0 ? AssetStatsLocale.Errors : LocaleText.Empty, v.Errors[i]);
        if (v.Errors.Count > 3)
            AddStatRow(ui, LocaleText.Empty, AssetStatsLocale.More(v.Errors.Count - 3));
        for (int i = 0; i < v.Warnings.Count && i < 2; i++)
            AddStatRow(ui, i == 0 ? AssetStatsLocale.Warnings : LocaleText.Empty, v.Warnings[i]);

        AddStatRow(ui, AssetStatsLocale.ShaderType, string.IsNullOrEmpty(v.ShaderType) ? AssetStatsLocale.Unknown : v.ShaderType);
        AddStatRow(ui, AssetStatsLocale.Source, $"{v.SourceBytes / 1024f:0.#} KB");
        AddStatRow(ui, AssetStatsLocale.Uniforms, v.UniformCount.ToString());
        AddStatRow(ui, AssetStatsLocale.TextureSamples, v.TextureSampleCount.ToString());
        if (v.LoopCount > 0)
            AddStatRow(ui, AssetStatsLocale.Loops, AssetStatsLocale.LoopCount(v.LoopCount, v.MaxLoopBoundSeen));
        BuildPassRows(ui, source!, v.IsValid && string.IsNullOrWhiteSpace(ShaderPath.Value));

        long vramBytes = 0;
        long cardBytes = 0;
        int boundTextures = 0;
        int unmeasured = 0;
        foreach (var param in Parameters)
        {
            var tex = param.Texture.Asset;
            if (tex == null || tex.Width <= 0 || tex.Height <= 0)
                continue;
            boundTextures++;

            // measured = the renderer said what it built. held = what streaming left of that on the card
            if (tex.Metadata is { GpuBytes: { } bytes } metadata)
            {
                vramBytes += bytes;
                cardBytes += metadata.CardBytes ?? bytes;
            }
            else
                unmeasured++;
        }
        if (boundTextures > 0)
        {
            string onCard = InspectorStats.OnCard(vramBytes, cardBytes);
            AddStatRow(ui, AssetStatsLocale.TextureVram, unmeasured == 0
                ? AssetStatsLocale.TexturesAll(onCard, boundTextures)
                : AssetStatsLocale.TexturesMeasured(onCard, boundTextures - unmeasured, boundTextures));
        }

        int refCount = 0;
        foreach (var _ in References)
            refCount++;
        AddStatRow(ui, AssetStatsLocale.ReferencedBy, refCount.ToString());
    }

    // the main pass counts as the first, so the listed ones start at two
    private void BuildPassRows(UIBuilder ui, string mainSource, bool mainDraws)
    {
        if (Passes.Count == 0)
            return;
        CheckPasses(mainSource, mainDraws);
        AddStatRow(ui, AssetStatsLocale.Passes, AssetStatsLocale.PassesDrawn(_passSources.Count, Passes.Count));
        int number = 1;
        foreach (var pass in Passes)
        {
            number++;
            var check = CheckOf(pass);
            var label = AssetStatsLocale.PassNumber(number);
            switch (check.Verdict)
            {
                case PassVerdict.Waiting:
                    AddStatRow(ui, label, pass.Shader.Target == null ? AssetStatsLocale.NoShaderSource : AssetStatsLocale.PassLoading);
                    break;
                case PassVerdict.Passed:
                    AddStatRow(ui, label, AssetStatsLocale.Passed);
                    break;
                case PassVerdict.OverCount:
                    AddStatRow(ui, label, AssetStatsLocale.PassOverCount(ShaderSourceValidator.MaxExtraPasses));
                    break;
                case PassVerdict.OverUniforms:
                    AddStatRow(ui, label, AssetStatsLocale.PassOverUniforms(check.UnionWith, ShaderSourceValidator.MaxUniforms));
                    break;
                default:
                    AddStatRow(ui, label, AssetStatsLocale.Rejected);
                    var errors = check.Validation?.Errors;
                    if (errors is { Count: > 0 })
                    {
                        AddStatRow(ui, LocaleText.Empty, errors[0]);
                        if (errors.Count > 1)
                            AddStatRow(ui, LocaleText.Empty, AssetStatsLocale.More(errors.Count - 1));
                    }
                    break;
            }
        }
    }

    private static void AddStatRow(UIBuilder ui, in LocaleText label, in LocaleText value)
    {
        // theme from the hosting panels UI tree NOT the materials slot, theres no UITheme above it there and Helio
        // text with no font renders bugger all
        InspectorUI.FixedRow(ui.Root, label.Fallback ?? string.Empty, 24f, out var rowUi, ui.Root);
        rowUi.PushStyle();
        rowUi.MinWidth(150f);
        rowUi.PreferredWidth(190f);
        rowUi.FlexibleWidth(0f);
        var labelText = rowUi.Text(in label, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(labelText.RectTransform!);
        labelText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        labelText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
        rowUi.PushStyle();
        rowUi.FlexibleWidth(1f);
        var valueText = rowUi.Text(in value, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(valueText.RectTransform!);
        valueText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        valueText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
    }

    public override void OnDestroy()
    {
        Parameters.ElementsAdded -= OnParametersAdded;
        Parameters.ElementsRemoving -= OnParametersRemoving;
        Passes.ElementsAdded -= OnPassesAdded;
        Passes.ElementsRemoving -= OnPassesRemoving;

        var keys = new List<ShaderUniformParam>(_uniformObservers.Keys);
        foreach (var param in keys)
        {
            DetachUniformObserver(param);
        }
        foreach (var pass in new List<CustomShaderPass>(_passObservers.Keys))
            DetachPassObserver(pass);

        base.OnDestroy();
    }
}

