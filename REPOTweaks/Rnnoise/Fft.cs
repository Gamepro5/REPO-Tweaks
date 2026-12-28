using System;
using System.Collections.Generic;

namespace REPOTweaks.Rnnoise
{
    /// <summary>
    /// Complex forward FFT (Stockham, unscaled) for lengths made of the factors
    /// 4, 3 and 5. RNNoise uses 960 = 4 * 4 * 4 * 3 * 5.
    /// </summary>
    internal sealed unsafe class Fft
    {
        private sealed class Stage
        {
            internal int Radix, Groups, Stride;
            // Twiddles for outputs 1..Radix-1 of each group.
            internal float[] Cos, Sin;
        }

        private readonly int size;
        private readonly Stage[] stages;
        private float[] workRe, workIm;

        internal Fft(int size)
        {
            this.size = size;
            workRe = new float[size];
            workIm = new float[size];

            var list = new List<Stage>();
            int n = size, stride = 1;
            foreach (int radix in new[] { 4, 3, 5 })
            {
                while (n % radix == 0)
                {
                    int groups = n / radix;
                    var stage = new Stage
                    {
                        Radix = radix,
                        Groups = groups,
                        Stride = stride,
                        Cos = new float[groups * (radix - 1)],
                        Sin = new float[groups * (radix - 1)],
                    };
                    for (int p = 0; p < groups; p++)
                    {
                        for (int k = 1; k < radix; k++)
                        {
                            double angle = -2.0 * Math.PI * p * k / n;
                            stage.Cos[p * (radix - 1) + k - 1] = (float)Math.Cos(angle);
                            stage.Sin[p * (radix - 1) + k - 1] = (float)Math.Sin(angle);
                        }
                    }
                    list.Add(stage);
                    n = groups;
                    stride *= radix;
                }
            }
            if (n != 1) throw new ArgumentException($"Unsupported FFT length {size}.");
            stages = list.ToArray();
        }

        /// <summary>Transforms in place.</summary>
        internal void Forward(float[] re, float[] im)
        {
            float[] fromRe = re, fromIm = im, toRe = workRe, toIm = workIm;
            foreach (Stage stage in stages)
            {
                fixed (float* xr = fromRe, xi = fromIm, yr = toRe, yi = toIm, c = stage.Cos, s = stage.Sin)
                {
                    switch (stage.Radix)
                    {
                        case 4: Radix4(stage, xr, xi, yr, yi, c, s); break;
                        case 3: Radix3(stage, xr, xi, yr, yi, c, s); break;
                        default: Radix5(stage, xr, xi, yr, yi, c, s); break;
                    }
                }
                (fromRe, toRe) = (toRe, fromRe);
                (fromIm, toIm) = (toIm, fromIm);
            }
            if (fromRe != re)
            {
                Array.Copy(fromRe, re, size);
                Array.Copy(fromIm, im, size);
            }
        }

        private static void Radix4(Stage stage, float* xr, float* xi, float* yr, float* yi, float* c, float* s)
        {
            int m = stage.Groups, stride = stage.Stride, step = stride * m;
            for (int p = 0; p < m; p++, c += 3, s += 3)
            {
                for (int q = 0; q < stride; q++)
                {
                    int i = q + stride * p, o = q + stride * 4 * p;
                    float r0 = xr[i], i0 = xi[i];
                    float r1 = xr[i + step], i1 = xi[i + step];
                    float r2 = xr[i + 2 * step], i2 = xi[i + 2 * step];
                    float r3 = xr[i + 3 * step], i3 = xi[i + 3 * step];
                    float ar = r0 + r2, ai = i0 + i2, br = r0 - r2, bi = i0 - i2;
                    float cr = r1 + r3, ci = i1 + i3, dr = r1 - r3, di = i1 - i3;
                    yr[o] = ar + cr;
                    yi[o] = ai + ci;
                    Store(yr, yi, o + stride, br + di, bi - dr, c[0], s[0]);
                    Store(yr, yi, o + 2 * stride, ar - cr, ai - ci, c[1], s[1]);
                    Store(yr, yi, o + 3 * stride, br - di, bi + dr, c[2], s[2]);
                }
            }
        }

        private static void Radix3(Stage stage, float* xr, float* xi, float* yr, float* yi, float* c, float* s)
        {
            const float sin60 = 0.8660254037844386f;
            int m = stage.Groups, stride = stage.Stride, step = stride * m;
            for (int p = 0; p < m; p++, c += 2, s += 2)
            {
                for (int q = 0; q < stride; q++)
                {
                    int i = q + stride * p, o = q + stride * 3 * p;
                    float r0 = xr[i], i0 = xi[i];
                    float sr = xr[i + step] + xr[i + 2 * step], si = xi[i + step] + xi[i + 2 * step];
                    float dr = sin60 * (xr[i + step] - xr[i + 2 * step]), di = sin60 * (xi[i + step] - xi[i + 2 * step]);
                    float ar = r0 - .5f * sr, ai = i0 - .5f * si;
                    yr[o] = r0 + sr;
                    yi[o] = i0 + si;
                    Store(yr, yi, o + stride, ar + di, ai - dr, c[0], s[0]);
                    Store(yr, yi, o + 2 * stride, ar - di, ai + dr, c[1], s[1]);
                }
            }
        }

        private static void Radix5(Stage stage, float* xr, float* xi, float* yr, float* yi, float* c, float* s)
        {
            const float c1 = 0.30901699437494745f, c2 = -0.8090169943749475f;
            const float s1 = 0.9510565162951535f, s2 = 0.5877852522924731f;
            int m = stage.Groups, stride = stage.Stride, step = stride * m;
            for (int p = 0; p < m; p++, c += 4, s += 4)
            {
                for (int q = 0; q < stride; q++)
                {
                    int i = q + stride * p, o = q + stride * 5 * p;
                    float r0 = xr[i], i0 = xi[i];
                    float ar = xr[i + step] + xr[i + 4 * step], ai = xi[i + step] + xi[i + 4 * step];
                    float br = xr[i + step] - xr[i + 4 * step], bi = xi[i + step] - xi[i + 4 * step];
                    float cr = xr[i + 2 * step] + xr[i + 3 * step], ci = xi[i + 2 * step] + xi[i + 3 * step];
                    float dr = xr[i + 2 * step] - xr[i + 3 * step], di = xi[i + 2 * step] - xi[i + 3 * step];
                    float er = r0 + c1 * ar + c2 * cr, ei = i0 + c1 * ai + c2 * ci;
                    float fr = r0 + c2 * ar + c1 * cr, fi = i0 + c2 * ai + c1 * ci;
                    float gr = s1 * br + s2 * dr, gi = s1 * bi + s2 * di;
                    float hr = s2 * br - s1 * dr, hi = s2 * bi - s1 * di;
                    yr[o] = r0 + ar + cr;
                    yi[o] = i0 + ai + ci;
                    Store(yr, yi, o + stride, er + gi, ei - gr, c[0], s[0]);
                    Store(yr, yi, o + 2 * stride, fr + hi, fi - hr, c[1], s[1]);
                    Store(yr, yi, o + 3 * stride, fr - hi, fi + hr, c[2], s[2]);
                    Store(yr, yi, o + 4 * stride, er - gi, ei + gr, c[3], s[3]);
                }
            }
        }

        private static void Store(float* yr, float* yi, int at, float re, float im, float cos, float sin)
        {
            yr[at] = re * cos - im * sin;
            yi[at] = re * sin + im * cos;
        }
    }
}
