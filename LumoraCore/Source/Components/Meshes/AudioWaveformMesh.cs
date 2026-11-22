// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// reads the mixers copy of its last block, never a stream, a streams Read advances and holes the bloody audio -xlinka
[ComponentCategory("Assets/Procedural Meshes")]
public class AudioWaveformMesh : ProceduralMesh
{
    // watch the output not the source, reading a source advances its cursor and nicks audio off the mixer
    // the output keeps a copy of its last block for this
    public readonly SyncRef<Lumora.Core.Components.Audio.AudioOutput> Source;

    public readonly Sync<WaveformStyle> Style;

    // points across, more is smoother but costs vertices
    [Range(8f, 512f, "0")]
    public readonly Sync<int> Resolution;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Width;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    // line thickness, same units as Height
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Thickness;

    // 0 holds the last frame, 1 follows instantly, in between looks alive and not noisy
    [Range(0f, 1f, "F2")]
    public readonly Sync<float> Smoothing;

    public readonly Sync<float> Gain;

    private const int MaxResolution = 512;
    private const int SampleWindow = 2048;

    private PhosTriangleSubmesh? _submesh;
    private int _builtResolution;
    private int _firstIndex;

    private readonly float[] _values = new float[MaxResolution];
    private readonly float[] _display = new float[MaxResolution];
    private readonly StereoSample[] _samples = new StereoSample[SampleWindow];
    private FourierTransform? _fft;
    private float[]? _real;
    private float[]? _imag;

    private int _resolution;
    private float _width, _height, _thickness;

    public AudioWaveformMesh()
    {
        Source = new SyncRef<Lumora.Core.Components.Audio.AudioOutput>(this);
        Style = new Sync<WaveformStyle>(this, WaveformStyle.Waveform);
        Resolution = new Sync<int>(this, 96);
        Width = new Sync<float>(this, 1f);
        Height = new Sync<float>(this, 0.25f);
        Thickness = new Sync<float>(this, 0.006f);
        Smoothing = new Sync<float>(this, 0.45f);
        Gain = new Sync<float>(this, 1f);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Resolution);
        SubscribeToChanges(Width);
        SubscribeToChanges(Height);
        SubscribeToChanges(Thickness);
        SubscribeToChanges(Style);
    }

    // sampled every frame, the audio changes every frame anyway. marking dirty here keeps the mesh following the sound
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (Sample())
            MarkChangeDirty();
    }

    private bool Sample()
    {
        int resolution = System.Math.Clamp(Resolution.Value, 8, MaxResolution);
        var output = Source.Target;

        int read = 0;
        if (output != null && !output.IsDestroyed)
            read = output.CopyMonitor(_samples);

        if (read <= 0)
        {
            bool moved = false;
            for (int i = 0; i < resolution; i++)
            {
                if (MathF.Abs(_display[i]) > 1e-4f)
                    moved = true;
                _display[i] *= 0.85f;
            }
            return moved;
        }

        var window = _samples.AsSpan(0, read);

        switch (Style.Value)
        {
            case WaveformStyle.Spectrum: FillSpectrum(window, resolution); break;
            case WaveformStyle.Stereo: FillStereo(window, resolution); break;
            default: FillWaveform(window, resolution); break;
        }

        float gain = Gain.Value;
        float blend = 1f - System.Math.Clamp(Smoothing.Value, 0f, 0.99f);
        for (int i = 0; i < resolution; i++)
            _display[i] += (_values[i] * gain - _display[i]) * blend;

        return true;
    }

    private void FillWaveform(ReadOnlySpan<StereoSample> window, int resolution)
    {
        int per = System.Math.Max(1, window.Length / resolution);
        for (int i = 0; i < resolution; i++)
        {
            int start = i * per;
            float peak = 0f;
            for (int j = 0; j < per && start + j < window.Length; j++)
            {
                var s = window[start + j];
                float v = (s.left + s.right) * 0.5f;
                if (MathF.Abs(v) > MathF.Abs(peak))
                    peak = v;
            }
            _values[i] = peak;
        }
    }

    private void FillStereo(ReadOnlySpan<StereoSample> window, int resolution)
    {
        int per = System.Math.Max(1, window.Length / resolution);
        for (int i = 0; i < resolution; i++)
        {
            int start = i * per;
            float sum = 0f;
            int count = 0;
            for (int j = 0; j < per && start + j < window.Length; j++)
            {
                var s = window[start + j];
                sum += s.left - s.right;
                count++;
            }
            _values[i] = count > 0 ? sum / count : 0f;
        }
    }

    private void FillSpectrum(ReadOnlySpan<StereoSample> window, int resolution)
    {
        _fft ??= new FourierTransform(1024);
        _real ??= new float[1024];
        _imag ??= new float[1024];

        for (int i = 0; i < 1024; i++)
        {
            float w = _fft.WindowAt(i);
            var s = i < window.Length ? window[i] : default;
            _real[i] = (s.left + s.right) * 0.5f * w * w;
            _imag[i] = 0f;
        }
        _fft.Forward(_real, _imag);

        int bins = 512;
        for (int i = 0; i < resolution; i++)
        {
            float t0 = i / (float)resolution;
            float t1 = (i + 1) / (float)resolution;
            int b0 = (int)(MathF.Pow(bins, t0));
            int b1 = System.Math.Max(b0 + 1, (int)(MathF.Pow(bins, t1)));
            if (b1 > bins) b1 = bins;

            float sum = 0f;
            for (int b = b0; b < b1; b++)
                sum += MathF.Sqrt(_real[b] * _real[b] + _imag[b] * _imag[b]);
            float magnitude = sum / MathF.Max(1, b1 - b0);
            // compress hard, a linear amplitude spectrum is one spike and a flat line
            _values[i] = MathF.Min(1f, MathF.Sqrt(magnitude * 8f));
        }
    }

    protected override void PrepareAssetUpdateData()
    {
        _resolution = System.Math.Clamp(Resolution.Value, 8, MaxResolution);
        _width = Width.Value;
        _height = Height.Value;
        _thickness = MathF.Max(Thickness.Value, 0.0005f);
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool rebuild = _submesh == null || _builtResolution != _resolution;
        uploadHint[MeshUploadHint.Flag.Geometry] = rebuild;

        if (rebuild)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasUV0s = true;

            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);

            // ribbon, two vertices per point and two triangles per span
            int vertices = _resolution * 2;
            mesh.IncreaseVertexCount(vertices);
            _firstIndex = mesh.VertexCount - vertices;

            for (int i = 0; i < _resolution - 1; i++)
            {
                int a = _firstIndex + i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                // winding for this engine's front faces, same as the rest of Phos
                _submesh.AddTriangle(a, c, b);
                _submesh.AddTriangle(b, c, d);
            }

            _builtResolution = _resolution;
        }

        var positions = mesh.RawPositions;
        var normals = mesh.RawNormals;
        var tangents = mesh.RawTangents;
        var uvs = mesh.RawUV0s;

        var normal = float3.Backward;
        var tangent = new float4(1f, 0f, 0f, -1f);
        bool spectrum = Style.Value == WaveformStyle.Spectrum;
        float half = _thickness * 0.5f;

        for (int i = 0; i < _resolution; i++)
        {
            float t = _resolution > 1 ? i / (float)(_resolution - 1) : 0f;
            float x = (t - 0.5f) * _width;
            float v = System.Math.Clamp(_display[i], -1f, 1f);

            // spectrum grows from the floor, waveform swings around the centre
            float centre = spectrum
                ? (-_height * 0.5f) + MathF.Abs(v) * _height * 0.5f
                : v * _height * 0.5f;

            int a = _firstIndex + i * 2;
            int b = a + 1;
            positions[a] = new float3(x, centre - half, 0f);
            positions[b] = new float3(x, centre + half, 0f);
            normals[a] = normals[b] = normal;
            tangents[a] = tangents[b] = tangent;
            uvs[a] = new float2(t, 0f);
            uvs[b] = new float2(t, 1f);
        }
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtResolution = 0;
    }
}
