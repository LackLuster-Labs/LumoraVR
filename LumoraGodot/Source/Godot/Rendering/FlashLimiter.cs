// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Godot;

namespace Lumora.Source.Godot.Rendering;

// Runs after transparent surfaces, before tonemapping. Each eye has its own history.
// Never blend old imagery into a new view. Only attenuate sudden rises in the current colour.
internal sealed class FlashLimiter
{
    private const string Compute = """
        #version 450
        layout(local_size_x=8, local_size_y=8) in;
        layout(rgba16f, set=0, binding=0) uniform image2D scene;
        layout(rgba16f, set=0, binding=1) uniform image2D history;
        layout(push_constant, std430) uniform Params { float stepSize; float reset; float measure; } params;
        shared float sums[64];

        // Sample the whole view in one workgroup. Only the mean brightness survives a frame.
        void measureView() {
            ivec2 size = imageSize(scene);
            float sum = 0.0;
            for (int y = 0; y < 64; y += 8)
            for (int x = 0; x < 64; x += 8) {
                ivec2 cell = ivec2(gl_LocalInvocationID.xy) + ivec2(x, y);
                ivec2 p = ((cell * 2 + 1) * size) / 128;
                vec3 rgb = clamp(imageLoad(scene, p).rgb, vec3(0.0), vec3(1.0));
                if (!any(isnan(rgb))) sum += sqrt(dot(rgb, vec3(0.2126, 0.7152, 0.0722)));
            }
            uint id = gl_LocalInvocationIndex;
            sums[id] = sum;
            barrier();
            for (uint stride = 32u; stride > 0u; stride >>= 1u) {
                if (id < stride) sums[id] += sums[id + stride];
                barrier();
            }
            if (id != 0u) return;
            float level = sums[0] / 4096.0;
            float previous = params.reset > 0.0 ? level : imageLoad(history, ivec2(0)).r;
            float excess = max(0.0, level - previous - params.stepSize);
            float allowed = level - excess * smoothstep(0.03, 0.15, excess);
            float gain = level > 0.0 ? allowed / level : 1.0;
            imageStore(history, ivec2(0), vec4(allowed, gain * gain, 0.0, 0.0));
        }

        void main() {
            if (params.measure > 0.0) {
                measureView();
                return;
            }
            float gain = imageLoad(history, ivec2(0)).g;
            if (gain >= 1.0) return;
            ivec2 p = ivec2(gl_GlobalInvocationID.xy);
            if (any(greaterThanEqual(p, imageSize(scene)))) return;
            vec4 current = imageLoad(scene, p);
            // Roll off HDR peaks during a flash without changing the pixel's colour ratios.
            float peak = max(current.r, max(current.g, current.b));
            float scale = gain / (1.0 + max(0.0, peak - 1.0) * (1.0 - gain));
            imageStore(scene, p, vec4(current.rgb * scale, current.a));
        }
        """;

    private readonly StringName _context = new("lumora_flash_limiter");
    private readonly StringName _history = new("view_brightness");
    private readonly RDUniform _input = new() { UniformType = RenderingDevice.UniformType.Image, Binding = 0 };
    private readonly RDUniform _state = new() { UniformType = RenderingDevice.UniformType.Image, Binding = 1 };
    private readonly global::Godot.Collections.Array<RDUniform> _uniforms = new();
    private Rid _shader, _pipeline;
    private long _lastFrame;
    private bool _failed;
    private int _generation, _lastGeneration;

    public void Reset() => System.Threading.Interlocked.Increment(ref _generation);

    public void Render(int stage, RenderData data)
    {
        if (_failed || data.GetRenderSceneBuffers() is not RenderSceneBuffersRD buffers) return;
        var rd = RenderingServer.GetRenderingDevice();
        var size = buffers.GetInternalSize();
        if (rd == null || size.X < 1 || size.Y < 1) return;
        if (!_pipeline.IsValid)
        {
            _uniforms.Add(_input);
            _uniforms.Add(_state);
            using var source = new RDShaderSource { SourceCompute = Compute };
            using var spirv = rd.ShaderCompileSpirVFromSource(source);
            string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
            if (string.IsNullOrEmpty(error))
            {
                _shader = rd.ShaderCreateFromSpirV(spirv);
                if (_shader.IsValid) _pipeline = rd.ComputePipelineCreate(_shader);
            }
            if (!_pipeline.IsValid)
            {
                _failed = true;
                GD.PushError($"Reduce Flashing: cannot initialise scene filter. {error}");
                return;
            }
        }

        uint views = buffers.GetViewCount();
        int generation = System.Threading.Volatile.Read(ref _generation);
        bool fresh = !buffers.HasTexture(_context, _history);
        if (fresh)
        {
            var texture = buffers.CreateTexture(_context, _history, RenderingDevice.DataFormat.R16G16B16A16Sfloat,
                (uint)RenderingDevice.TextureUsageBits.StorageBit, RenderingDevice.TextureSamples.Samples1,
                new Vector2I(1, 1), views, 1, false, false);
            if (!texture.IsValid) return;
        }

        long now = Stopwatch.GetTimestamp();
        float dt = (float)((now - _lastFrame) / (double)Stopwatch.Frequency);
        Span<float> parameters = stackalloc float[3] { Math.Clamp(dt, 0.002f, 0.05f) * 5f,
            fresh || generation != _lastGeneration || _lastFrame == 0 ? 1f : 0f, 0f };
        _lastFrame = now;
        _lastGeneration = generation;
        for (uint eye = 0; eye < views; eye++)
        {
            var color = buffers.GetColorLayer(eye, false);
            var history = buffers.GetTextureSlice(_context, _history, eye, 0, 1, 1);
            if (!color.IsValid || !history.IsValid) continue;
            _input.ClearIds();
            _state.ClearIds();
            _input.AddId(color);
            _state.AddId(history);
            var set = UniformSetCacheRD.GetCache(_shader, 0, _uniforms);
            if (!set.IsValid) continue;
            long list = rd.ComputeListBegin();
            rd.ComputeListBindComputePipeline(list, _pipeline);
            rd.ComputeListBindUniformSet(list, set, 0);
            parameters[2] = 1f;
            rd.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(parameters), 12);
            rd.ComputeListDispatch(list, 1, 1, 1);
            rd.ComputeListAddBarrier(list);
            parameters[2] = 0f;
            rd.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(parameters), 12);
            rd.ComputeListDispatch(list, (uint)(size.X + 7) / 8, (uint)(size.Y + 7) / 8, 1);
            rd.ComputeListEnd();
        }
    }

    public void Release()
    {
        if (_shader.IsValid) RenderingServer.GetRenderingDevice()?.FreeRid(_shader);
        _shader = _pipeline = default;
        _uniforms.Clear();
        _input.Dispose();
        _state.Dispose();
        _context.Dispose();
        _history.Dispose();
    }
}
