// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets.Poiyomi;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Assets;

// properties keep Poiyomi's names so imported materials and drives on "material._EmissionStrength" need no mapping -xlinka
[ComponentCategory("Assets/Materials/Toon")]
public class PoiyomiMaterial : MaterialProvider, ICommonMaterial, ICustomInspectorUI
{
    private sealed class PropertyObserver
    {
        public Action<float4> ValueChanged = _ => { };
        public Action<string> NameChanged = _ => { };
        public Action<ShaderUniformType> TypeChanged = _ => { };
        public ReferenceEvent<IAssetProvider<TextureAsset>> TextureChanged = _ => { };
        public ReferenceEvent<IAssetProvider<CubemapAsset>> CubemapChanged = _ => { };
        public Action<IChangeable> AssetArrived = _ => { };
    }

    // edited through PoiyomiMaterialInspector, not as a raw list
    [HideInInspector]
    public readonly SyncList<ShaderUniformParam> Properties;

    // -1 = queue from the render state
    public readonly Sync<int> RenderQueue;

    // draws the surface a second time after the first, the 2nd Pass properties pick its look and render state
    // any Poiyomi material can have one, an import of a Two Pass shader turns it on -xlinka
    public readonly Sync<bool> TwoPass;

    // Lil Fur shells after the surface, an import of a + Lil Fur shader turns it on, see PoiyomiFur
    public readonly Sync<PoiyomiFur> Fur;

    private readonly Dictionary<ShaderUniformParam, PropertyObserver> _observers = new();
    // name lookup over Properties, first of a name wins. rebuilt on any add, remove or rename
    private readonly Dictionary<string, ShaderUniformParam> _byName = new();
    private bool _indexDirty = true;
    private bool _isUpdatingMaterial;
    // the 2nd pass, outline and fur went out as a pass list, which has to be taken back before an outline chains alone
    private bool _passListSent;

    // a value Build didnt read through ReadForSource cant change the text
    // swapped whole cos changes can arrive on the sync thread -xlinka
    private HashSet<string>? _sourceReads;
    private HashSet<string>? _readsBuilding;
    private Func<string, float>? _readForSource;

    private readonly object _valuesGate = new();
    private List<ShaderUniformParam> _changedValues = new();
    private List<ShaderUniformParam> _pushing = new();
    private bool _valuesQueued;
    private Action? _pushValues;

    protected override MaterialType MaterialType => MaterialType.Poiyomi;

    public colorHDR Color
    {
        get => ToColor(GetVector("_Color"));
        set => SetVector("_Color", new float4(value.r, value.g, value.b, value.a));
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => GetTexture("_MainTex")!;
        set => SetTexture("_MainTex", value);
    }

    public IAssetProvider<TextureAsset> NormalMap
    {
        get => GetTexture("_BumpMap")!;
        set => SetTexture("_BumpMap", value);
    }

    public float NormalScale
    {
        get => GetFloat("_BumpScale");
        set => SetFloat("_BumpScale", value);
    }

    public float2 TextureScale
    {
        get { var st = GetVector("_MainTex_ST"); return new float2(st.x, st.y); }
        set { var st = GetVector("_MainTex_ST"); SetVector("_MainTex_ST", new float4(value.x, value.y, st.z, st.w)); }
    }

    public float2 TextureOffset
    {
        get { var st = GetVector("_MainTex_ST"); return new float2(st.z, st.w); }
        set { var st = GetVector("_MainTex_ST"); SetVector("_MainTex_ST", new float4(st.x, st.y, value.x, value.y)); }
    }

    // simplified rendering rereads values only on material change so later value pushes must signal it - xlinka
    public bool ShownSimplified { get; set; }

    // which toon source this compiles at full detail, handed over or not, and its pass count, 0 before the first
    // build
    // two materials with one key share one compiled shader so AvatarMemory counts it once
    public long ToonSourceKey { get; private set; }
    public int ToonPasses { get; private set; }
    // whole surface compiles among them, the main pass, a 2nd pass and one per fur coat however many shells it draws
    public int ToonSurfaceCompiles { get; private set; }
    public bool ToonOutline { get; private set; }
    public int ToonShells { get; private set; }

    public override bool HasShaderStandIn => true;

    public PoiyomiMaterial()
    {
        Properties = new SyncList<ShaderUniformParam>();
        RenderQueue = new Sync<int>(this, -1);
        TwoPass = new Sync<bool>(this, false);
        Fur = new Sync<PoiyomiFur>(this, PoiyomiFur.Off);
        Properties.ElementsAdded += OnPropertiesAdded;
        Properties.ElementsRemoving += OnPropertiesRemoving;
        Properties.ElementsRemoved += OnPropertiesRemoved;
    }

    public ShaderUniformParam? Find(string name)
    {
        if (_indexDirty)
        {
            _byName.Clear();
            foreach (var param in Properties)
            {
                if (!string.IsNullOrEmpty(param.Name.Value))
                    _byName.TryAdd(param.Name.Value, param);
            }
            _indexDirty = false;
        }
        return _byName.TryGetValue(name, out var found) && !found.IsDestroyed ? found : null;
    }

    // makes the entry with Poiyomi's type and default if missing. null for a name Poiyomi doesn't have
    public ShaderUniformParam? Ensure(string name)
    {
        if (Find(name) is { } existing)
            return existing;
        if (!PoiyomiProperties.TryGet(name, out var property))
            return null;
        var param = Properties.Add();
        param.Name.Value = name;
        _indexDirty = true;
        param.Type.Value = property.Type;
        param.IsColor.Value = property.IsColor;
        param.Value.Value = property.Default;
        return param;
    }

    public float4 GetVector(string name)
    {
        if (Find(name) is { } param)
            return param.Value.Value;
        return PoiyomiProperties.TryGet(name, out var property) ? property.Default : float4.Zero;
    }

    public float GetFloat(string name) => GetVector(name).x;

    public void SetVector(string name, float4 value)
    {
        if (Ensure(name) is { } param)
            param.Value.Value = value;
    }

    public void SetFloat(string name, float value) => SetVector(name, new float4(value, 0f, 0f, 0f));

    public void SetColor(string name, colorHDR value) => SetVector(name, new float4(value.r, value.g, value.b, value.a));

    public IAssetProvider<TextureAsset>? GetTexture(string name) => Find(name)?.Texture.Target;

    public void SetTexture(string name, IAssetProvider<TextureAsset>? texture)
    {
        if (texture == null && Find(name) == null)
            return;
        if (Ensure(name) is { } param)
            param.Texture.Target = texture!;
    }

    public IAssetProvider<CubemapAsset>? GetCubemap(string name) => Find(name)?.Cubemap.Target;

    public void SetCubemap(string name, IAssetProvider<CubemapAsset>? cubemap)
    {
        if (cubemap == null && Find(name) == null)
            return;
        if (Ensure(name) is { } param)
            param.Cubemap.Target = cubemap!;
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        _isUpdatingMaterial = true;
        try
        {
            var textures = new List<string>();
            foreach (var param in Properties)
            {
                if ((param.Type.Value == ShaderUniformType.Texture2D && param.Texture.Target != null)
                    || (param.Type.Value == ShaderUniformType.TextureCube && param.Cubemap.Target != null))
                    textures.Add(param.Name.Value);
            }
            var reads = _readsBuilding = new HashSet<string>(StringComparer.Ordinal);
            var sources = PoiyomiShaderSource.Build(_readForSource ??= ReadForSource, textures, TwoPass.Value, Fur.Value);
            _sourceReads = reads;
            var (main, second, outline) = (sources.Main, sources.Second, sources.Outline);
            long key = ((long)StringComparer.Ordinal.GetHashCode(main) << 32) ^ (uint)(outline == null ? 0 : StringComparer.Ordinal.GetHashCode(outline)) ^ main.Length;
            if (second != null)
                key ^= unchecked((long)StringComparer.Ordinal.GetHashCode(second) * -7046029254386353131L);
            if (sources.FurPre != null)
                key ^= unchecked((long)StringComparer.Ordinal.GetHashCode(sources.FurPre) * 6364136223846793005L);
            if (sources.Fur != null)
                key ^= unchecked((long)StringComparer.Ordinal.GetHashCode(sources.Fur) * 1442695040888963407L);
            ToonSourceKey = key;
            ToonPasses = 1 + (second == null ? 0 : 1) + (outline == null ? 0 : 1) + sources.FurPreShells + sources.FurShells;
            ToonSurfaceCompiles = 1 + (second == null ? 0 : 1) + (sources.FurPre == null ? 0 : 1) + (sources.Fur == null ? 0 : 1);
            ToonOutline = outline != null;
            ToonShells = sources.FurPreShells + sources.FurShells;
            bool shells = sources.Fur != null;
            // standalone GPUs burn minutes and gigabytes of driver memory on one toon source, a joke, so they never
            // get one
            // and draw the stand-in which only needs the values. reads stay so a feature change still refreshes it
            // same for another users avatar on the stand-in here, AvatarBudget.WantsToon -xlinka
            if (Engine.UseConstrainedResources || !Components.Avatar.AvatarBudget.WantsToon(Slot))
            {
                main = string.Empty;
                second = null;
                outline = null;
                shells = false;
            }
            if (shells)
            {
                // fur coats after the outline like Poiyomi's pass order, a shell a pass, one source per coat with each
                // shell's height as its own uniform so the coat compiles once
                var list = new List<string>();
                var layers = new List<float>();
                if (second != null)
                {
                    list.Add(second);
                    layers.Add(0f);
                }
                if (outline != null)
                {
                    list.Add(outline);
                    layers.Add(0f);
                }
                for (int i = 1; i <= sources.FurPreShells; i++)
                {
                    list.Add(sources.FurPre!);
                    layers.Add(i / (float)sources.FurPreShells);
                }
                for (int i = 1; i <= sources.FurShells; i++)
                {
                    list.Add(sources.Fur!);
                    layers.Add(i / (float)sources.FurShells);
                }
                asset.SetCustomShaderSource(main);
                asset.SetCustomPassSources(list, layers);
                _passListSent = true;
            }
            else if (second == null)
            {
                // the list goes first, emptying it unchains whatever hangs off the main pass, the outline included
                if (_passListSent)
                {
                    asset.SetCustomPassSources(Array.Empty<string>());
                    _passListSent = false;
                }
                asset.SetCustomShaderSource(main);
                asset.SetNextPassShaderSource(outline ?? string.Empty);
            }
            else
            {
                // three passes is past the one chained pass, so the 2nd pass and the outline go as a pass list in
                // Poiyomi's pass order, each a priority step above the last
                asset.SetCustomShaderSource(main);
                asset.SetCustomPassSources(outline == null ? new[] { second } : new[] { second, outline });
                _passListSent = true;
            }
            asset.SetFloat("RenderQueue", RenderQueue.Value);

            // everything is pushed below, so pending values are already covered
            lock (_valuesGate)
                _changedValues.Clear();
            foreach (var param in Properties)
            {
                var name = param.Name.Value;
                if (string.IsNullOrEmpty(name))
                    continue;
                Stage(asset, name, param);
            }
        }
        finally
        {
            _isUpdatingMaterial = false;
        }
    }

    private float ReadForSource(string name)
    {
        _readsBuilding?.Add(name);
        return GetFloat(name);
    }

    private static void Stage(MaterialAsset asset, string name, ShaderUniformParam param)
    {
        var v = param.Value.Value;
        switch (param.Type.Value)
        {
            case ShaderUniformType.Float:
                asset.SetFloat(name, v.x);
                break;
            case ShaderUniformType.Int:
            case ShaderUniformType.Bool:
                asset.SetInt(name, (int)MathF.Round(v.x));
                break;
            case ShaderUniformType.Vec2:
                asset.SetFloat2(name, new float2(v.x, v.y));
                break;
            case ShaderUniformType.Vec3:
                // colours go through SetColor cos godot only does the sRGB conversion on a source_color uniform that way
                if (param.IsColor.Value)
                    asset.SetColor(name, new colorHDR(v.x, v.y, v.z, 1f));
                else
                    asset.SetFloat3(name, new float3(v.x, v.y, v.z));
                break;
            case ShaderUniformType.Vec4:
                if (param.IsColor.Value)
                    asset.SetColor(name, ToColor(v));
                else
                    asset.SetFloat4(name, v);
                break;
            case ShaderUniformType.Texture2D:
                asset.SetTexture(name, param.Texture.Asset);
                break;
            case ShaderUniformType.TextureCube:
                asset.SetCubemap(name, param.Cubemap.Asset);
                break;
        }
    }

    private void ValueChanged(ShaderUniformParam param)
    {
        if (_isUpdatingMaterial || IsDestroyed)
            return;
        var reads = _sourceReads;
        if (reads == null || Asset == null || reads.Contains(param.Name.Value ?? string.Empty)
            || param.Type.Value is ShaderUniformType.Texture2D or ShaderUniformType.TextureCube)
        {
            MarkChangeDirty();
            return;
        }
        if (AssetReferenceCount == 0)
            return;
        lock (_valuesGate)
        {
            if (!_changedValues.Contains(param))
                _changedValues.Add(param);
            if (_valuesQueued)
                return;
            _valuesQueued = true;
        }
        var world = World;
        if (world != null)
            world.RunSynchronously(_pushValues ??= PushValues);
        else
            PushValues();
    }

    private void PushValues()
    {
        lock (_valuesGate)
        {
            _valuesQueued = false;
            (_pushing, _changedValues) = (_changedValues, _pushing);
        }
        var asset = Asset;
        if (IsDestroyed || asset == null)
        {
            _pushing.Clear();
            return;
        }
        foreach (var param in _pushing)
        {
            var name = param.Name.Value;
            if (param.IsDestroyed || string.IsNullOrEmpty(name))
                continue;
            Stage(asset, name, param);
            asset.ApplyStagedNow(name);
        }
        _pushing.Clear();
        if (ShownSimplified)
            AssetUpdated();
    }

    private static colorHDR ToColor(float4 v) => new colorHDR(v.x, v.y, v.z, v.w);

    public void BuildInspectorBody(UIBuilder ui)
    {
        var host = ui.Root.AddSlot("Poiyomi");
        host.AttachComponent<RectTransform>();
        var layout = host.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 2f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        host.AttachComponent<PoiyomiMaterialInspector>().Setup(this);
    }

    protected override IEnumerable<IAssetRef> NestedAssetRefs()
    {
        foreach (var param in Properties)
        {
            if (param.Texture.Target != null)
                yield return param.Texture;
            if (param.Cubemap.Target != null)
                yield return param.Cubemap;
        }
    }

    private void OnPropertiesAdded(SyncElementList<ShaderUniformParam> list, int index, int count)
    {
        _indexDirty = true;
        for (int i = 0; i < count; i++)
            Observe(list[index + i]);
        PropertyChanged();
    }

    private void OnPropertiesRemoving(SyncElementList<ShaderUniformParam> list, int index, int count)
    {
        _indexDirty = true;
        for (int i = 0; i < count; i++)
            Unobserve(list[index + i]);
        PropertyChanged();
    }

    private void OnPropertiesRemoved(SyncElementList<ShaderUniformParam> list, int index, int count) => _indexDirty = true;

    private void Observe(ShaderUniformParam param)
    {
        if (param == null || _observers.ContainsKey(param))
            return;
        var observer = new PropertyObserver
        {
            ValueChanged = _ => ValueChanged(param),
            NameChanged = _ =>
            {
                _indexDirty = true;
                PropertyChanged();
            },
            TypeChanged = _ => PropertyChanged(),
            TextureChanged = _ => PropertyChanged(),
            CubemapChanged = _ => PropertyChanged(),
            AssetArrived = _ => PropertyChanged(),
        };
        param.Value.OnChanged += observer.ValueChanged;
        param.Name.OnChanged += observer.NameChanged;
        param.Type.OnChanged += observer.TypeChanged;
        param.Texture.OnTargetChange += observer.TextureChanged;
        param.Cubemap.OnTargetChange += observer.CubemapChanged;
        // a textures asset arriving fires the refs Changed not its target change, sneaky. without this the material
        // keeps the shaders default textures -xlinka
        ((IChangeable)param.Texture).Changed += observer.AssetArrived;
        ((IChangeable)param.Cubemap).Changed += observer.AssetArrived;
        _observers[param] = observer;
    }

    private void Unobserve(ShaderUniformParam param)
    {
        if (param == null || !_observers.TryGetValue(param, out var observer))
            return;
        param.Value.OnChanged -= observer.ValueChanged;
        param.Name.OnChanged -= observer.NameChanged;
        param.Type.OnChanged -= observer.TypeChanged;
        param.Texture.OnTargetChange -= observer.TextureChanged;
        param.Cubemap.OnTargetChange -= observer.CubemapChanged;
        ((IChangeable)param.Texture).Changed -= observer.AssetArrived;
        ((IChangeable)param.Cubemap).Changed -= observer.AssetArrived;
        _observers.Remove(param);
    }

    private void PropertyChanged()
    {
        if (_isUpdatingMaterial || IsDestroyed)
            return;
        MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        Properties.ElementsAdded -= OnPropertiesAdded;
        Properties.ElementsRemoving -= OnPropertiesRemoving;
        Properties.ElementsRemoved -= OnPropertiesRemoved;
        foreach (var param in new List<ShaderUniformParam>(_observers.Keys))
            Unobserve(param);
        base.OnDestroy();
    }
}
