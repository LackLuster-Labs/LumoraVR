// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles.Modules;

public enum ParticleDirectionSource
{
    Velocity,

    // its rotation applied to Axis
    Facing,
}

public enum ParticleHarmonicsMode
{
    // six colours, up down left right front back
    Directions,

    // sky overhead, horizon all round, ground below
    SkyHorizonGround,

    // raw coefficients, band by band
    Coefficients,
}

// both directions in sim space. output phase so it sees the rotation an orientation module ended the step on
public sealed class ColorByFacing : ParticleSimModule
{
    // the particle's own axis used as its facing
    public float3 Axis = float3.Forward;

    public float3 ReferenceDirection = float3.Forward;
    public colorHDR AlignedColor = colorHDR.White;
    public colorHDR OrthogonalColor = colorHDR.White;
    public colorHDR OppositeColor = colorHDR.White;

    public override ParticleSimPhase Phase => ParticleSimPhase.Output;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color | ParticleRenderChannel.Rotation;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        var rotations = SourceRotations.Slice(offset, count);
        var axis = Axis.Length > 1e-6f ? Axis.Normalized : float3.Forward;
        var reference = ReferenceDirection.Length > 1e-6f ? ReferenceDirection.Normalized : float3.Forward;
        var aligned = AlignedColor;
        var orthogonal = OrthogonalColor;
        var opposite = OppositeColor;
        for (int i = 0; i < count; i++)
        {
            float alignment = float3.Dot(rotations[i] * axis, reference);
            var tint = alignment >= 0f
                ? colorHDR.Lerp(orthogonal, aligned, alignment)
                : colorHDR.Lerp(orthogonal, opposite, -alignment);
            target[i] = source[i] * tint;
        }
    }
}

// spherical harmonic colour by direction, one colour per basis function over Order bands. order 1 is 4 colours, 2 is
// 9, 3 is 16, 4 is 25. negative lobes clamped at zero -xlinka
public sealed class ColorByDirectionHarmonics : PositionModuleBase
{
    private const float Band0 = 0.2820948f;

    private SphericalHarmonicsL4<colorHDR> _coefficients;
    private readonly colorHDR[] _flat = new colorHDR[SphericalHarmonicsL4<colorHDR>.Count];
    private int _order = 2;
    private int _used = 9;

    public ParticleDirectionSource Source = ParticleDirectionSource.Velocity;

    // Facing only, the particles own axis used as its facing
    public float3 Axis = float3.Forward;

    // bands past zero, 1 to 4
    public int Order
    {
        get => _order;
        set
        {
            _order = System.Math.Clamp(value, 1, 4);
            _used = (_order + 1) * (_order + 1);
        }
    }

    public int CoefficientCount => _used;

    public colorHDR GetCoefficient(int index) => _flat[index];

    public void SetHarmonics(in SphericalHarmonicsL1<colorHDR> harmonics)
    {
        Clear();
        for (int i = 0; i < SphericalHarmonicsL1<colorHDR>.Count; i++)
            _coefficients[i] = harmonics[i];
        Order = 1;
        Flatten();
    }

    public void SetHarmonics(in SphericalHarmonicsL2<colorHDR> harmonics)
    {
        Clear();
        for (int i = 0; i < SphericalHarmonicsL2<colorHDR>.Count; i++)
            _coefficients[i] = harmonics[i];
        Order = 2;
        Flatten();
    }

    public void SetHarmonics(in SphericalHarmonicsL3<colorHDR> harmonics)
    {
        Clear();
        for (int i = 0; i < SphericalHarmonicsL3<colorHDR>.Count; i++)
            _coefficients[i] = harmonics[i];
        Order = 3;
        Flatten();
    }

    public void SetHarmonics(in SphericalHarmonicsL4<colorHDR> harmonics)
    {
        _coefficients = harmonics;
        Order = 4;
        Flatten();
    }

    private void Clear() => _coefficients = default;

    // indexed array for the per particle sum, the struct indexer hits a span every bloody read
    private void Flatten()
    {
        for (int i = 0; i < _flat.Length; i++)
            _flat[i] = _coefficients[i];
    }

    public override ParticleSimPhase Phase => ParticleSimPhase.Output;
    public override ParticleRenderChannel Consumes => ParticleRenderChannel.Color | ParticleRenderChannel.Rotation;
    public override ParticleRenderChannel Produces => ParticleRenderChannel.Color;
    public override ParticleLookRole LookRole => ParticleLookRole.Color;

    public override void SimulateChunk(int offset, int count, float deltaTime)
    {
        var source = SourceColors.Slice(offset, count);
        var target = Simulation.RenderColors.Slice(offset, count);
        bool facing = Source == ParticleDirectionSource.Facing;
        if (!facing && PositionModule == null)
        {
            if (source != target)
                source.CopyTo(target);
            return;
        }

        var coefficients = _flat;
        int used = _used;
        Span<float> basis = stackalloc float[SphericalHarmonicsL4<colorHDR>.Count];
        basis = basis.Slice(0, used);
        var constant = coefficients[0] * Band0;
        var axis = Axis.Length > 1e-6f ? Axis.Normalized : float3.Forward;
        var rotations = facing ? SourceRotations.Slice(offset, count) : default;
        var velocities = facing ? default : PositionModule!.Velocities.Slice(offset, count);

        for (int i = 0; i < count; i++)
        {
            var direction = facing ? rotations[i] * axis : velocities[i];
            colorHDR tint;
            if (direction.LengthSquared < 1e-12f)
            {
                tint = constant;
            }
            else
            {
                SphericalHarmonics.Basis(direction, basis);
                float r = 0f, g = 0f, b = 0f, a = 0f;
                for (int k = 0; k < used; k++)
                {
                    float weight = basis[k];
                    var c = coefficients[k];
                    r += c.r * weight;
                    g += c.g * weight;
                    b += c.b * weight;
                    a += c.a * weight;
                }
                tint = new colorHDR(r, g, b, a);
            }
            tint.r = tint.r > 0f ? tint.r : 0f;
            tint.g = tint.g > 0f ? tint.g : 0f;
            tint.b = tint.b > 0f ? tint.b : 0f;
            tint.a = tint.a > 0f ? tint.a : 0f;
            target[i] = source[i] * tint;
        }
    }
}

// Fit named directions to SH: order 1 uses least squares; orders 2+ hit each named color exactly. - xlinka
// Use remaining degrees of freedom to approximate squared-cosine blends and reduce overshoot. Cache one double-precision matrix per mode/order. - xlinka
public static class HarmonicColorFit
{
    public const int MaxInputs = 6;

    private const int HorizonSamples = 8;
    private const int QuadratureNodes = 16;

    // up, down, left, right, front, back
    private static readonly float3[] Axes =
    {
        new(0f, 1f, 0f), new(0f, -1f, 0f), new(-1f, 0f, 0f), new(1f, 0f, 0f), new(0f, 0f, 1f), new(0f, 0f, -1f),
    };

    private static readonly float[]?[] _matrices = new float[]?[8];
    private static readonly object _building = new();

    public static int InputCount(ParticleHarmonicsMode mode) => mode == ParticleHarmonicsMode.SkyHorizonGround ? 3 : 6;

    // colors = up down left right front back for Directions, sky horizon ground for SkyHorizonGround
    // coefficients past the order come out black
    public static void Fit(ParticleHarmonicsMode mode, int order, ReadOnlySpan<colorHDR> colors, Span<colorHDR> coefficients)
    {
        if (mode == ParticleHarmonicsMode.Coefficients)
            throw new ArgumentOutOfRangeException(nameof(mode), "Coefficients has nothing to fit");
        int inputs = InputCount(mode);
        if (colors.Length < inputs)
            throw new ArgumentException($"{mode} takes {inputs} colours", nameof(colors));
        order = System.Math.Clamp(order, 1, 4);
        var matrix = Matrix(mode, order);
        int used = System.Math.Min((order + 1) * (order + 1), coefficients.Length);
        for (int i = 0; i < used; i++)
        {
            float r = 0f, g = 0f, b = 0f, a = 0f;
            int row = i * inputs;
            for (int j = 0; j < inputs; j++)
            {
                float weight = matrix[row + j];
                var c = colors[j];
                r += c.r * weight;
                g += c.g * weight;
                b += c.b * weight;
                a += c.a * weight;
            }
            coefficients[i] = new colorHDR(r, g, b, a);
        }
        coefficients.Slice(used).Clear();
    }

    private static float[] Matrix(ParticleHarmonicsMode mode, int order)
    {
        bool sky = mode == ParticleHarmonicsMode.SkyHorizonGround;
        int index = (sky ? 4 : 0) + order - 1;
        var matrix = Volatile.Read(ref _matrices[index]);
        if (matrix != null)
            return matrix;
        lock (_building)
        {
            matrix = _matrices[index];
            if (matrix == null)
            {
                matrix = Build(sky, order);
                Volatile.Write(ref _matrices[index], matrix);
            }
        }
        return matrix;
    }

    // coefficients = P + A+ (E - A P) times the colours. A = the basis at the named directions, E = which colour each
    // shows, P = the blend projected onto the basis
    // exact where A can reach E, least squares where it cant, nearest the blend in whatever A leaves free
    private static float[] Build(bool sky, int order)
    {
        int n = (order + 1) * (order + 1);
        int k = sky ? 3 : 6;
        int m = sky ? 2 + HorizonSamples : 6;

        // horizon samples share one colour's weight between them, so order 1 weighs sky, horizon and ground alike
        var directions = new float3[m];
        var shows = new int[m];
        var share = new double[m];
        if (sky)
        {
            directions[0] = Axes[0];
            shows[0] = 0;
            share[0] = 1.0;
            directions[1] = Axes[1];
            shows[1] = 2;
            share[1] = 1.0;
            for (int i = 0; i < HorizonSamples; i++)
            {
                double angle = 2.0 * System.Math.PI * i / HorizonSamples;
                directions[2 + i] = new float3((float)System.Math.Cos(angle), 0f, (float)System.Math.Sin(angle));
                shows[2 + i] = 1;
                share[2 + i] = 1.0 / HorizonSamples;
            }
        }
        else
        {
            for (int i = 0; i < 6; i++)
            {
                directions[i] = Axes[i];
                shows[i] = i;
                share[i] = 1.0;
            }
        }

        var a = new double[m * n];
        var e = new double[m * k];
        Span<float> basis = stackalloc float[SphericalHarmonics.MaxCoefficients];
        basis = basis.Slice(0, n);
        for (int r = 0; r < m; r++)
        {
            double weight = System.Math.Sqrt(share[r]);
            SphericalHarmonics.Basis(directions[r], basis);
            for (int i = 0; i < n; i++)
                a[r * n + i] = weight * basis[i];
            e[r * k + shows[r]] = weight;
        }

        var p = Project(sky, n, k);
        var pinv = PseudoInverse(a, m, n);

        var residual = new double[m * k];
        for (int r = 0; r < m; r++)
        {
            for (int j = 0; j < k; j++)
            {
                double sum = e[r * k + j];
                for (int i = 0; i < n; i++)
                    sum -= a[r * n + i] * p[i * k + j];
                residual[r * k + j] = sum;
            }
        }

        var matrix = new float[n * k];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < k; j++)
            {
                double sum = p[i * k + j];
                for (int r = 0; r < m; r++)
                    sum += pinv[i * m + r] * residual[r * k + j];
                // float basis round off where the answer is zero, 1.5e-7 max while real entries start near 0.1
                // left in it shows up as junk in a baked list, cheers float
                matrix[i * k + j] = System.Math.Abs(sum) < 1e-5 ? 0f : (float)sum;
            }
        }
        return matrix;
    }

    // colour weight at a direction is the squared cosine to it, zero past 90 degrees. weights sum to 1 everywhere so
    // equal colours give a flat colour
    private static void Blend(bool sky, double x, double y, double z, Span<double> weights)
    {
        double up = y > 0.0 ? y * y : 0.0;
        double down = y < 0.0 ? y * y : 0.0;
        if (sky)
        {
            weights[0] = up;
            weights[1] = 1.0 - y * y;
            weights[2] = down;
            return;
        }
        weights[0] = up;
        weights[1] = down;
        weights[2] = x < 0.0 ? x * x : 0.0;
        weights[3] = x > 0.0 ? x * x : 0.0;
        weights[4] = z > 0.0 ? z * z : 0.0;
        weights[5] = z < 0.0 ? z * z : 0.0;
    }

    // Gauss-Legendre in both angles, one cell per octant. the weights bend where a coordinate crosses zero which is
    // exactly the octant walls so each cell integrates a smooth function
    private static double[] Project(bool sky, int n, int k)
    {
        var nodes = new double[QuadratureNodes];
        var nodeWeights = new double[QuadratureNodes];
        GaussLegendre(nodes, nodeWeights);
        var p = new double[n * k];
        Span<float> basis = stackalloc float[SphericalHarmonics.MaxCoefficients];
        basis = basis.Slice(0, n);
        Span<double> blend = stackalloc double[MaxInputs];
        double quarter = System.Math.PI * 0.5;
        for (int half = 0; half < 2; half++)
        {
            for (int quadrant = 0; quadrant < 4; quadrant++)
            {
                for (int ti = 0; ti < QuadratureNodes; ti++)
                {
                    double theta = quarter * (half + 0.5 * (nodes[ti] + 1.0));
                    double sinTheta = System.Math.Sin(theta);
                    double y = System.Math.Cos(theta);
                    for (int pi = 0; pi < QuadratureNodes; pi++)
                    {
                        double phi = quarter * (quadrant + 0.5 * (nodes[pi] + 1.0));
                        double x = sinTheta * System.Math.Cos(phi);
                        double z = sinTheta * System.Math.Sin(phi);
                        double area = nodeWeights[ti] * nodeWeights[pi] * quarter * quarter * 0.25 * sinTheta;
                        SphericalHarmonics.Basis(new float3((float)x, (float)y, (float)z), basis);
                        Blend(sky, x, y, z, blend);
                        for (int i = 0; i < n; i++)
                        {
                            double weighted = basis[i] * area;
                            for (int j = 0; j < k; j++)
                                p[i * k + j] += weighted * blend[j];
                        }
                    }
                }
            }
        }
        return p;
    }

    private static void GaussLegendre(double[] nodes, double[] weights)
    {
        int n = nodes.Length;
        for (int i = 0; i < n; i++)
        {
            double x = System.Math.Cos(System.Math.PI * (i + 0.75) / (n + 0.5));
            double slope = 1.0;
            for (int iteration = 0; iteration < 64; iteration++)
            {
                double previous = 1.0, current = x;
                for (int degree = 2; degree <= n; degree++)
                {
                    double next = ((2 * degree - 1) * x * current - (degree - 1) * previous) / degree;
                    previous = current;
                    current = next;
                }
                slope = n * (x * current - previous) / (x * x - 1.0);
                double step = current / slope;
                x -= step;
                if (System.Math.Abs(step) < 1e-15)
                    break;
            }
            nodes[i] = x;
            weights[i] = 2.0 / ((1.0 - x * x) * slope * slope);
        }
    }

    // (A^T A)+ A^T through an eigen split of A^T A so redundant rows like the horizon samples and too few of them
    // like order 1 both come out right
    private static double[] PseudoInverse(double[] a, int m, int n)
    {
        var g = new double[n * n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                double sum = 0.0;
                for (int r = 0; r < m; r++)
                    sum += a[r * n + i] * a[r * n + j];
                g[i * n + j] = sum;
            }
        }
        var v = new double[n * n];
        Eigen(g, v, n);

        double largest = 0.0;
        for (int i = 0; i < n; i++)
            largest = System.Math.Max(largest, System.Math.Abs(g[i * n + i]));
        double floor = largest * 1e-10;

        var projected = new double[n * m];
        for (int c = 0; c < n; c++)
        {
            for (int r = 0; r < m; r++)
            {
                double sum = 0.0;
                for (int i = 0; i < n; i++)
                    sum += v[i * n + c] * a[r * n + i];
                projected[c * m + r] = sum;
            }
        }

        var result = new double[n * m];
        for (int i = 0; i < n; i++)
        {
            for (int r = 0; r < m; r++)
            {
                double sum = 0.0;
                for (int c = 0; c < n; c++)
                {
                    double lambda = g[c * n + c];
                    if (lambda > floor)
                        sum += v[i * n + c] / lambda * projected[c * m + r];
                }
                result[i * m + r] = sum;
            }
        }
        return result;
    }

    // cyclic Jacobi, a ends diagonal = the eigenvalues, v holds the eigenvectors as columns
    private static void Eigen(double[] a, double[] v, int n)
    {
        for (int i = 0; i < n; i++)
            v[i * n + i] = 1.0;
        for (int sweep = 0; sweep < 64; sweep++)
        {
            double off = 0.0, total = 0.0;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    double square = a[i * n + j] * a[i * n + j];
                    total += square;
                    if (i != j)
                        off += square;
                }
            }
            if (off <= total * 1e-30)
                return;

            for (int p = 0; p < n - 1; p++)
            {
                for (int q = p + 1; q < n; q++)
                {
                    double apq = a[p * n + q];
                    if (apq == 0.0)
                        continue;
                    double theta = (a[q * n + q] - a[p * n + p]) / (2.0 * apq);
                    double t = (theta >= 0.0 ? 1.0 : -1.0) / (System.Math.Abs(theta) + System.Math.Sqrt(theta * theta + 1.0));
                    double c = 1.0 / System.Math.Sqrt(t * t + 1.0);
                    double s = t * c;
                    for (int row = 0; row < n; row++)
                    {
                        double akp = a[row * n + p], akq = a[row * n + q];
                        a[row * n + p] = c * akp - s * akq;
                        a[row * n + q] = s * akp + c * akq;
                    }
                    for (int column = 0; column < n; column++)
                    {
                        double apk = a[p * n + column], aqk = a[q * n + column];
                        a[p * n + column] = c * apk - s * aqk;
                        a[q * n + column] = s * apk + c * aqk;
                    }
                    for (int row = 0; row < n; row++)
                    {
                        double vkp = v[row * n + p], vkq = v[row * n + q];
                        v[row * n + p] = c * vkp - s * vkq;
                        v[row * n + q] = s * vkp + c * vkq;
                    }
                }
            }
        }
    }
}
