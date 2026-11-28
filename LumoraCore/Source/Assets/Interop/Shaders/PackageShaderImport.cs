// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Shaders;

// convert shaders before building materials and share results by shader and keyword set
// mapped shader families retain their native implementations - xlinka
public static class PackageShaderImport
{
    private const string Placeholder = "DummyShaderTextExporter";

    // a texture file's import settings as the sampler hints need them
    public static ShaderTextureInput TextureInput(UnityPackageArchive archive, UnityTextureSlot slot)
    {
        var asset = archive.Find(slot.Guid);
        bool bound = slot.Guid != null && asset?.File != null;
        bool normal = false, linear = false, mips = true, clampU = false, clampV = false;
        int filter = 1;
        if (asset?.Meta is { Length: > 0 } meta)
        {
            try
            {
                var importer = UnityYaml.ParseMapping(meta)["TextureImporter"];
                if (importer != null)
                {
                    normal = importer["textureType"]?.Int() == 1;
                    linear = importer["mipmaps"]?["sRGBTexture"]?.Int(1) == 0;
                    mips = importer["mipmaps"]?["enableMipMap"]?.Int(1) != 0;
                    var settings = importer["textureSettings"];
                    filter = settings?["filterMode"]?.Int(1) ?? 1;
                    if (filter < 0)
                        filter = 1;
                    int wrap = settings?["wrapMode"]?.Int(-1) ?? -1;
                    clampU = (settings?["wrapU"]?.Int(wrap) ?? wrap) == 1;
                    clampV = (settings?["wrapV"]?.Int(wrap) ?? wrap) == 1;
                }
            }
            catch (Exception ex)
            {
                Logger.Debug($"PackageShader: texture settings of {slot.Guid} unreadable: {ex.Message}");
            }
        }
        return new ShaderTextureInput(bound, linear, normal, filter, mips, clampU, clampV, slot.Scale, slot.Offset);
    }

    public static ShaderMaterialInput MaterialInput(UnityPackageArchive archive, UnityMaterialData mat)
    {
        var input = new ShaderMaterialInput { RenderQueue = mat.RenderQueue };
        input.Keywords.UnionWith(mat.Keywords);
        foreach (var (k, v) in mat.Floats)
            input.Floats[k] = v;
        foreach (var (k, v) in mat.Colors)
            input.Colors[k] = v;
        foreach (var (k, slot) in mat.Textures)
            input.Textures[k] = TextureInput(archive, slot);
        return input;
    }

    // null when the material should try its own shader, else why it keeps our mapping
    public static string? NativeReason(UnityPackageArchive archive, UnityMaterialData mat, string? shader, UnityShaderFamily family, bool world)
    {
        var asset = archive.Find(mat.Shader.Guid);
        if (asset?.File == null || asset.Extension != ".shader")
            return "not in the package";
        if (family == UnityShaderFamily.Poiyomi || mat.Tags.ContainsKey("OriginalShader"))
            return "our own port";
        if (UnityMaterialBuilder.Identify(new UnityMaterialData(), shader) != UnityShaderFamily.Unknown)
            return "mapped by name";
        if (world && UnityWorldMaterials.HasLook(shader))
            return "a world look of ours";
        return null;
    }

    private sealed class Prepared
    {
        public PackageShaderConverter? Converter;
        public string? Failure;
        public bool Placeholder;
    }

    // ByPath lookups for include files, a name index built once
    private static Func<string, string?> PathByName(UnityPackageArchive archive)
    {
        Dictionary<string, string>? index = null;
        return name =>
        {
            if (index == null)
            {
                index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var asset in archive.ByGuid.Values.OrderBy(a => a.Path.Length))
                {
                    if (asset.File == null)
                        continue;
                    var file = asset.Path[(asset.Path.LastIndexOf('/') + 1)..];
                    index.TryAdd(file, asset.Path);
                }
            }
            return index.TryGetValue(name, out var path) ? path : null;
        };
    }

    public static async Task PlanAsync(UnityPackageArchive archive, IEnumerable<(UnityMaterialData Data, UnityShaderFamily Family, string? Shader)> materials,
        LocalDB? localDB, List<string> notes, IDictionary<string, bool> textureWants, bool world)
    {
        var prepared = new Dictionary<string, Prepared>(StringComparer.OrdinalIgnoreCase);
        var variants = new Dictionary<string, PackageShaderOutcome>(StringComparer.Ordinal);
        var stored = new Dictionary<string, Uri>(StringComparer.Ordinal);
        var byName = PathByName(archive);
        string? ReadPath(string path) => archive.ByPath.TryGetValue(path, out var a) && a.File != null ? archive.ReadText(a) : null;
        int own = 0, fell = 0, multiPass = 0;
        var fallbacks = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var approximated = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var (mat, family, shader) in materials.ToList())
        {
            if (mat.OwnShader != null || NativeReason(archive, mat, shader, family, world) != null)
                continue;
            var guid = mat.Shader.Guid!;
            if (!prepared.TryGetValue(guid, out var p))
            {
                p = new Prepared();
                try
                {
                    var asset = archive.Find(guid)!;
                    var text = archive.ReadText(asset);
                    if (text == null)
                        p.Failure = PackageShaderLocale.Unreadable.Resolve();
                    else if (text.Contains(Placeholder, StringComparison.Ordinal))
                        p.Placeholder = true;
                    else
                        p.Converter = PackageShaderConverter.Prepare(text, asset.Path, ReadPath, byName);
                }
                catch (ShaderConversionException ex)
                {
                    p.Failure = ex.Message;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    p.Failure = "the converter tripped over it (" + ex.Message + ")";
                }
                prepared[guid] = p;
            }
            // a placeholder program draws nothing of its author's, our mapping reads the saved values instead
            if (p.Placeholder)
                continue;
            var name = shader ?? p.Converter?.Name ?? guid;
            PackageShaderOutcome outcome;
            if (p.Converter == null)
                outcome = new PackageShaderOutcome { ShaderName = name, Reason = p.Failure ?? "" };
            else
            {
                var input = MaterialInput(archive, mat);
                var key = guid + "|" + p.Converter.Key(input);
                if (!variants.TryGetValue(key, out var shared))
                {
                    var conversion = await Task.Run(() => p.Converter.Convert(input)).ConfigureAwait(false);
                    shared = new PackageShaderOutcome { ShaderName = name, Converted = conversion.Converted, Reason = conversion.Reason, Conversion = conversion };
                    // a lit program whose values read like a family we draw natively looks better under real lights
                    if (conversion.Converted && conversion.Notes.Contains("its own lighting is drawn without our lights")
                        && UnityMaterialBuilder.Identify(mat, null) != UnityShaderFamily.Unknown)
                    {
                        shared.Converted = false;
                        shared.Reason = PackageShaderLocale.LitNative.Resolve();
                    }
                    if (shared.Converted)
                    {
                        // every pass stored once by its text, a pass two variants share is one file
                        var uri = await StoreOnceAsync(conversion.Source, name, stored, localDB).ConfigureAwait(false);
                        foreach (var pass in conversion.Passes)
                        {
                            if (uri == null)
                                break;
                            var passUri = await StoreOnceAsync(pass.Source, name, stored, localDB).ConfigureAwait(false);
                            if (passUri == null)
                                uri = null;
                            else
                                shared.PassSources.Add(passUri);
                        }
                        if (uri == null)
                        {
                            shared.Converted = false;
                            shared.Reason = PackageShaderLocale.Unstored.Resolve();
                            shared.PassSources.Clear();
                        }
                        shared.Source = uri;
                    }
                    variants[key] = shared;
                }
                outcome = shared;
            }
            mat.OwnShader = outcome;
            if (outcome.Converted)
            {
                own++;
                foreach (var n in outcome.Conversion!.Notes)
                    approximated.Add(n);
                if (outcome.PassSources.Count > 0)
                    multiPass++;
                foreach (var u in outcome.Conversion.Uniforms.Concat(outcome.Conversion.Passes.SelectMany(p => p.Uniforms)))
                {
                    if (!u.Sampler || mat.Texture(u.Property) is not { Guid: { } tex })
                        continue;
                    bool normal = TextureInput(archive, mat.Textures[u.Property]).Normal;
                    textureWants[tex] = textureWants.TryGetValue(tex, out var was) && was || normal;
                }
            }
            else
            {
                fell++;
                fallbacks.TryAdd(name, outcome.Reason);
            }
        }
        if (own + fell == 0)
            return;
        notes.Add(PackageShaderLocale.Summary(own, fell).Resolve());
        if (multiPass > 0)
            notes.Add(PackageShaderLocale.MultiPass(multiPass).Resolve());
        if (fallbacks.Count > 0)
            notes.Add(PackageShaderLocale.FellBack(string.Join("; ", fallbacks.Take(8).Select(f => f.Key + " (" + f.Value + ")"))).Resolve());
        if (approximated.Count > 0)
            notes.Add(PackageShaderLocale.Approximated(string.Join("; ", approximated.Take(6))).Resolve());
        Logger.Log($"PackageShader: {own} materials keep their own shader, {fell} fall back; {stored.Count} sources stored");
    }

    private static async Task<Uri?> StoreOnceAsync(string source, string shader, Dictionary<string, Uri> stored, LocalDB? localDB)
    {
        if (stored.TryGetValue(source, out var known))
            return known;
        try
        {
            var uri = await StoreAsync(source, localDB).ConfigureAwait(false);
            stored[source] = uri;
            return uri;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Logger.Warn($"PackageShader: the converted source of '{shader}' could not be stored: {ex.Message}");
            return null;
        }
    }

    private static async Task<Uri> StoreAsync(string source, LocalDB? localDB)
    {
        var bytes = new UTF8Encoding(false).GetBytes(source);
        if (localDB != null)
            return new Uri(await localDB.SaveAssetAsync(bytes, ShaderBundle.Extension).ConfigureAwait(false));
        var path = System.IO.Path.Combine(Lumora.Core.Persistence.PathResolver.TempPath, "shader-" + ContentHash(bytes) + ShaderBundle.Extension);
        await System.IO.File.WriteAllBytesAsync(path, bytes).ConfigureAwait(false);
        return new Uri(path);
    }

    private static string ContentHash(byte[] bytes)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(bytes);
        return System.Convert.ToHexString(hash, 0, 12).ToLowerInvariant();
    }
}
