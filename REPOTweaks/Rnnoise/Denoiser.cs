// C# port of RNNoise (https://github.com/xiph/rnnoise, commit bad0a75, the
// classic GRU model), so the mod needs no native library.
// Copyright (c) 2017, Mozilla
// Copyright (c) 2007-2017, Jean-Marc Valin
// Copyright (c) 2005-2017, Xiph.Org Foundation
// Copyright (c) 2003-2004, Mark Borgerding
// BSD-3-Clause, see COPYING in this folder.

using System;
using System.IO;

namespace REPOTweaks.Rnnoise
{
    /// <summary>
    /// Removes background noise from 48 kHz mono speech, 10 ms at a time.
    /// Holds the state of one audio stream; not thread safe.
    /// </summary>
    internal sealed unsafe class Denoiser
    {
        internal const int SampleRate = 48000;
        internal const int FrameSize = 480;

        private const int WindowSize = 2 * FrameSize;
        private const int FreqSize = FrameSize + 1;
        private const int PitchMinPeriod = 60;
        private const int PitchMaxPeriod = 768;
        private const int PitchFrameSize = 960;
        private const int PitchBufSize = PitchMaxPeriod + PitchFrameSize;
        private const int Bands = 22;
        private const int CepsMem = 8;
        private const int DeltaCeps = 6;
        private const int Features = Bands + 3 * DeltaCeps + 2;

        /// <summary>Band edges, in FFT bins.</summary>
        private static readonly int[] BandStart =
        {
            0, 4, 8, 12, 16, 20, 24, 28, 32, 40, 48, 56, 64, 80, 96, 112, 136, 160, 192, 240, 312, 400,
        };

        private static readonly int[] SecondCheck = { 0, 0, 3, 2, 3, 2, 5, 2, 3, 2, 3, 2, 5, 2, 3, 2 };

        private static readonly float[] HalfWindow = MakeHalfWindow();
        private static readonly float[] DctTable = MakeDctTable();

        private readonly Network network;
        private readonly Fft fft = new Fft(WindowSize);

        // Stream state
        private readonly float[] analysisMem = new float[FrameSize];
        private readonly float[] synthesisMem = new float[FrameSize];
        private readonly float[] pitchBuf = new float[PitchBufSize];
        private readonly float[][] cepstralMem = NewRows(CepsMem, Bands);
        private readonly float[] lastGains = new float[Bands];
        private int cepstralPos;
        private float lastPitchGain;
        private int lastPeriod;
        private float highPass0, highPass1;

        // Scratch, kept so that processing allocates nothing
        private readonly float[] filtered = new float[FrameSize];
        private readonly float[] window = new float[WindowSize];
        private readonly float[] xRe = new float[FreqSize], xIm = new float[FreqSize];
        private readonly float[] pRe = new float[FreqSize], pIm = new float[FreqSize];
        private readonly float[] fftRe = new float[WindowSize], fftIm = new float[WindowSize];
        private readonly float[] ex = new float[Bands], ep = new float[Bands], exp = new float[Bands];
        private readonly float[] gains = new float[Bands], bandScratch = new float[Bands], logEnergy = new float[Bands];
        private readonly float[] binGains = new float[FreqSize];
        private readonly float[] features = new float[Features];
        private readonly float[] pitchLp = new float[PitchBufSize / 2];
        private readonly float[] x4 = new float[PitchFrameSize / 4];
        private readonly float[] y4 = new float[(PitchFrameSize + PitchMaxPeriod) / 4];
        private readonly float[] xcorr = new float[PitchMaxPeriod / 2];
        private readonly float[] yyLookup = new float[PitchMaxPeriod / 2 + 1];

        internal Denoiser(Stream weights)
        {
            network = new Network(weights);
        }

        /// <summary>Forget the stream so far, as if newly created.</summary>
        internal void Reset()
        {
            Array.Clear(analysisMem, 0, analysisMem.Length);
            Array.Clear(synthesisMem, 0, synthesisMem.Length);
            Array.Clear(pitchBuf, 0, pitchBuf.Length);
            foreach (float[] row in cepstralMem)
            {
                Array.Clear(row, 0, row.Length);
            }
            Array.Clear(lastGains, 0, lastGains.Length);
            cepstralPos = 0;
            lastPitchGain = 0f;
            lastPeriod = 0;
            highPass0 = highPass1 = 0f;
            network.Reset();
        }

        /// <summary>
        /// Denoise <see cref="FrameSize"/> samples in place. Samples use the 16-bit
        /// range (-32768..32767). The output lags the input by one frame. Returns
        /// the probability that the frame contains speech, 0..1.
        /// </summary>
        internal float Process(float[] frame)
        {
            for (int i = 0; i < FrameSize; i++)
            {
                float x = frame[i];
                float y = x + highPass0;
                highPass0 = (float)(highPass1 + (-2.0 * x - -1.99599f * (double)y));
                highPass1 = (float)(x - 0.99600f * (double)y);
                filtered[i] = y;
            }

            float voice = 0f;
            if (ComputeFeatures(filtered))
            {
                network.Run(features, gains, out voice);
                PitchFilter();
                for (int i = 0; i < Bands; i++)
                {
                    gains[i] = Math.Max(gains[i], 0.6f * lastGains[i]);
                    lastGains[i] = gains[i];
                }
                InterpolateBands(binGains, gains);
                for (int i = 0; i < FreqSize; i++)
                {
                    xRe[i] *= binGains[i];
                    xIm[i] *= binGains[i];
                }
            }

            Synthesize(frame);
            return voice;
        }

        // ---- Analysis and synthesis ----------------------------------------

        /// <summary>Fills the spectra, band energies and features. False on silence.</summary>
        private bool ComputeFeatures(float[] input)
        {
            Array.Copy(analysisMem, 0, window, 0, FrameSize);
            Array.Copy(input, 0, window, FrameSize, FrameSize);
            Array.Copy(input, 0, analysisMem, 0, FrameSize);
            ApplyWindow(window);
            ForwardTransform(window, xRe, xIm);
            BandCorrelation(ex, xRe, xIm, xRe, xIm);

            Array.Copy(pitchBuf, FrameSize, pitchBuf, 0, PitchBufSize - FrameSize);
            Array.Copy(input, 0, pitchBuf, PitchBufSize - FrameSize, FrameSize);
            int period = FindPitch(out float pitchGain);
            lastPeriod = period;
            lastPitchGain = pitchGain;

            Array.Copy(pitchBuf, PitchBufSize - WindowSize - period, window, 0, WindowSize);
            ApplyWindow(window);
            ForwardTransform(window, pRe, pIm);
            BandCorrelation(ep, pRe, pIm, pRe, pIm);
            BandCorrelation(exp, xRe, xIm, pRe, pIm);
            for (int i = 0; i < Bands; i++)
            {
                exp[i] = (float)(exp[i] / Math.Sqrt(.001 + ex[i] * ep[i]));
            }

            Dct(bandScratch, exp);
            const int pitchFeatures = Bands + 2 * DeltaCeps;
            for (int i = 0; i < DeltaCeps; i++)
            {
                features[pitchFeatures + i] = bandScratch[i];
            }
            features[pitchFeatures] -= 1.3f;
            features[pitchFeatures + 1] -= 0.9f;
            features[Bands + 3 * DeltaCeps] = .01f * (period - 300);

            float logMax = -2f, follow = -2f, energy = 0f;
            for (int i = 0; i < Bands; i++)
            {
                float level = (float)Math.Log10(1e-2 + ex[i]);
                level = Math.Max(logMax - 7f, Math.Max(follow - 1.5f, level));
                logEnergy[i] = level;
                logMax = Math.Max(logMax, level);
                follow = Math.Max(follow - 1.5f, level);
                energy += ex[i];
            }
            if (energy < 0.04f)
            {
                return false; // Silence: leave the network's state alone.
            }

            float[] ceps0 = cepstralMem[cepstralPos];
            float[] ceps1 = cepstralMem[(cepstralPos + CepsMem - 1) % CepsMem];
            float[] ceps2 = cepstralMem[(cepstralPos + CepsMem - 2) % CepsMem];
            Dct(ceps0, logEnergy);
            ceps0[0] -= 12f;
            ceps0[1] -= 4f;
            Array.Copy(ceps0, features, Bands);
            for (int i = 0; i < DeltaCeps; i++)
            {
                features[i] = ceps0[i] + ceps1[i] + ceps2[i];
                features[Bands + i] = ceps0[i] - ceps2[i];
                features[Bands + DeltaCeps + i] = ceps0[i] - 2f * ceps1[i] + ceps2[i];
            }
            cepstralPos = (cepstralPos + 1) % CepsMem;

            float variability = 0f;
            for (int i = 0; i < CepsMem; i++)
            {
                float nearest = 1e15f;
                for (int j = 0; j < CepsMem; j++)
                {
                    if (j == i) continue;
                    float distance = 0f;
                    for (int k = 0; k < Bands; k++)
                    {
                        float d = cepstralMem[i][k] - cepstralMem[j][k];
                        distance += d * d;
                    }
                    nearest = Math.Min(nearest, distance);
                }
                variability += nearest;
            }
            features[Bands + 3 * DeltaCeps + 1] = variability / CepsMem - 2.1f;
            return true;
        }

        /// <summary>Sharpens voiced speech by mixing in the previous pitch period.</summary>
        private void PitchFilter()
        {
            for (int i = 0; i < Bands; i++)
            {
                float r = 1f;
                if (exp[i] <= gains[i])
                {
                    double e2 = exp[i] * exp[i], g2 = gains[i] * gains[i];
                    r = (float)(e2 * (1 - g2) / (.001 + g2 * (1 - e2)));
                    r = (float)Math.Sqrt(Math.Min(1f, Math.Max(0f, r)));
                }
                bandScratch[i] = (float)(r * Math.Sqrt(ex[i] / (1e-8 + ep[i])));
            }
            InterpolateBands(binGains, bandScratch);
            for (int i = 0; i < FreqSize; i++)
            {
                xRe[i] += binGains[i] * pRe[i];
                xIm[i] += binGains[i] * pIm[i];
            }

            BandCorrelation(bandScratch, xRe, xIm, xRe, xIm);
            for (int i = 0; i < Bands; i++)
            {
                bandScratch[i] = (float)Math.Sqrt(ex[i] / (1e-8 + bandScratch[i]));
            }
            InterpolateBands(binGains, bandScratch);
            for (int i = 0; i < FreqSize; i++)
            {
                xRe[i] *= binGains[i];
                xIm[i] *= binGains[i];
            }
        }

        private void Synthesize(float[] output)
        {
            // The conjugate spectrum through a forward FFT gives the inverse; the
            // result is real, so only the real part is kept.
            for (int i = 0; i < FreqSize; i++)
            {
                fftRe[i] = xRe[i];
                fftIm[i] = -xIm[i];
            }
            for (int i = FreqSize; i < WindowSize; i++)
            {
                fftRe[i] = xRe[WindowSize - i];
                fftIm[i] = xIm[WindowSize - i];
            }
            fft.Forward(fftRe, fftIm);
            Array.Copy(fftRe, window, WindowSize);
            ApplyWindow(window);
            for (int i = 0; i < FrameSize; i++)
            {
                output[i] = window[i] + synthesisMem[i];
            }
            Array.Copy(window, FrameSize, synthesisMem, 0, FrameSize);
        }

        private void ForwardTransform(float[] input, float[] re, float[] im)
        {
            Array.Copy(input, fftRe, WindowSize);
            Array.Clear(fftIm, 0, WindowSize);
            fft.Forward(fftRe, fftIm);
            const float scale = 1f / WindowSize;
            for (int i = 0; i < FreqSize; i++)
            {
                re[i] = fftRe[i] * scale;
                im[i] = fftIm[i] * scale;
            }
        }

        private static void ApplyWindow(float[] x)
        {
            for (int i = 0; i < FrameSize; i++)
            {
                x[i] *= HalfWindow[i];
                x[WindowSize - 1 - i] *= HalfWindow[i];
            }
        }

        // ---- Bands ----------------------------------------------------------

        /// <summary>Per-band correlation of two spectra; of one with itself, its energy.</summary>
        private static void BandCorrelation(float[] bands, float[] aRe, float[] aIm, float[] bRe, float[] bIm)
        {
            Array.Clear(bands, 0, Bands);
            for (int i = 0; i < Bands - 1; i++)
            {
                int start = BandStart[i], size = BandStart[i + 1] - start;
                float low = 0f, high = 0f;
                for (int j = 0; j < size; j++)
                {
                    float share = (float)j / size;
                    float value = aRe[start + j] * bRe[start + j] + aIm[start + j] * bIm[start + j];
                    low += (1f - share) * value;
                    high += share * value;
                }
                bands[i] += low;
                bands[i + 1] += high;
            }
            bands[0] *= 2f;
            bands[Bands - 1] *= 2f;
        }

        private static void InterpolateBands(float[] bins, float[] bands)
        {
            Array.Clear(bins, 0, FreqSize);
            for (int i = 0; i < Bands - 1; i++)
            {
                int start = BandStart[i], size = BandStart[i + 1] - start;
                for (int j = 0; j < size; j++)
                {
                    float share = (float)j / size;
                    bins[start + j] = (1f - share) * bands[i] + share * bands[i + 1];
                }
            }
        }

        private static void Dct(float[] output, float[] input)
        {
            float scale = (float)Math.Sqrt(2.0 / Bands);
            for (int i = 0; i < Bands; i++)
            {
                float sum = 0f;
                for (int j = 0; j < Bands; j++)
                {
                    sum += input[j] * DctTable[j * Bands + i];
                }
                output[i] = sum * scale;
            }
        }

        // ---- Pitch ----------------------------------------------------------

        private int FindPitch(out float gain)
        {
            fixed (float* lp = pitchLp)
            {
                DownsamplePitch(lp);
                int lag = SearchPitch(lp + PitchMaxPeriod / 2, lp, PitchFrameSize, PitchMaxPeriod - 3 * PitchMinPeriod);
                int period = PitchMaxPeriod - lag;
                gain = RemoveDoubling(lp, ref period);
                return period;
            }
        }

        /// <summary>Half-rate copy of the pitch buffer, flattened by a short LPC filter.</summary>
        private void DownsamplePitch(float* lp)
        {
            const int n = PitchBufSize / 2;
            lp[0] = .5f * (.5f * pitchBuf[1] + pitchBuf[0]);
            for (int i = 1; i < n; i++)
            {
                lp[i] = .5f * (.5f * (pitchBuf[2 * i - 1] + pitchBuf[2 * i + 1]) + pitchBuf[2 * i]);
            }

            float* ac = stackalloc float[5];
            for (int k = 0; k <= 4; k++)
            {
                ac[k] = Dot(lp + k, lp, n - k);
            }
            ac[0] *= 1.0001f;
            for (int i = 1; i <= 4; i++)
            {
                ac[i] -= ac[i] * (.008f * i) * (.008f * i);
            }

            float* lpc = stackalloc float[4];
            LevinsonDurbin(lpc, ac, 4);
            float decay = 1f;
            for (int i = 0; i < 4; i++)
            {
                decay *= .9f;
                lpc[i] *= decay;
            }

            float c0 = lpc[0] + .8f;
            float c1 = lpc[1] + .8f * lpc[0];
            float c2 = lpc[2] + .8f * lpc[1];
            float c3 = lpc[3] + .8f * lpc[2];
            float c4 = .8f * lpc[3];
            float m0 = 0f, m1 = 0f, m2 = 0f, m3 = 0f, m4 = 0f;
            for (int i = 0; i < n; i++)
            {
                float x = lp[i];
                lp[i] = x + c0 * m0 + c1 * m1 + c2 * m2 + c3 * m3 + c4 * m4;
                m4 = m3;
                m3 = m2;
                m2 = m1;
                m1 = m0;
                m0 = x;
            }
        }

        private static void LevinsonDurbin(float* lpc, float* ac, int order)
        {
            for (int i = 0; i < order; i++) lpc[i] = 0f;
            if (ac[0] == 0f) return;
            float error = ac[0];
            for (int i = 0; i < order; i++)
            {
                float rr = 0f;
                for (int j = 0; j < i; j++) rr += lpc[j] * ac[i - j];
                rr += ac[i + 1];
                float r = -rr / error;
                lpc[i] = r;
                for (int j = 0; j < (i + 1) >> 1; j++)
                {
                    float a = lpc[j], b = lpc[i - 1 - j];
                    lpc[j] = a + r * b;
                    lpc[i - 1 - j] = b + r * a;
                }
                error -= r * r * error;
                if (error < .001f * ac[0]) break;
            }
        }

        private int SearchPitch(float* x, float* y, int length, int maxPitch)
        {
            int n4 = length >> 2, lags4 = maxPitch >> 2, n2 = length >> 1, lags2 = maxPitch >> 1;
            int best0, best1;
            fixed (float* px4 = x4, py4 = y4, corr = xcorr)
            {
                // Coarse search at a quarter of the rate, then refine around the two best.
                for (int j = 0; j < n4; j++) px4[j] = x[2 * j];
                for (int j = 0; j < (length + maxPitch) >> 2; j++) py4[j] = y[2 * j];
                for (int i = 0; i < lags4; i++) corr[i] = Dot(px4, py4 + i, n4);
                BestPitches(corr, py4, n4, lags4, out best0, out best1);

                for (int i = 0; i < lags2; i++)
                {
                    corr[i] = 0f;
                    if (Math.Abs(i - 2 * best0) > 2 && Math.Abs(i - 2 * best1) > 2) continue;
                    corr[i] = Math.Max(-1f, Dot(x, y + i, n2));
                }
                BestPitches(corr, y, n2, lags2, out best0, out best1);

                int offset = 0;
                if (best0 > 0 && best0 < lags2 - 1)
                {
                    offset = PeakOffset(corr[best0 - 1], corr[best0], corr[best0 + 1]);
                }
                return 2 * best0 - offset;
            }
        }

        private static void BestPitches(float* corr, float* y, int length, int lags, out int best0, out int best1)
        {
            float num0 = -1f, num1 = -1f, den0 = 0f, den1 = 0f;
            best0 = 0;
            best1 = 1;
            float energy = 1f + Dot(y, y, length);
            for (int i = 0; i < lags; i++)
            {
                if (corr[i] > 0f)
                {
                    float c = corr[i] * 1e-12f;
                    float num = c * c;
                    if (num * den1 > num1 * energy)
                    {
                        if (num * den0 > num0 * energy)
                        {
                            num1 = num0;
                            den1 = den0;
                            best1 = best0;
                            num0 = num;
                            den0 = energy;
                            best0 = i;
                        }
                        else
                        {
                            num1 = num;
                            den1 = energy;
                            best1 = i;
                        }
                    }
                }
                energy += y[i + length] * y[i + length] - y[i] * y[i];
                energy = Math.Max(1f, energy);
            }
        }

        /// <summary>Prefers a shorter period when the found one is a multiple of it.</summary>
        private float RemoveDoubling(float* buffer, ref int period)
        {
            const int maxPeriod = PitchMaxPeriod / 2;
            const int minPeriod = PitchMinPeriod / 2;
            const int n = PitchFrameSize / 2;
            int previous = lastPeriod / 2;
            float* x = buffer + maxPeriod;
            int t0 = Math.Min(period / 2, maxPeriod - 1);
            int t = t0;

            float xx = Dot(x, x, n);
            float xy = Dot(x, x - t0, n);
            float yy = xx;
            yyLookup[0] = xx;
            for (int i = 1; i <= maxPeriod; i++)
            {
                yy = yy + x[-i] * x[-i] - x[n - i] * x[n - i];
                yyLookup[i] = Math.Max(0f, yy);
            }
            yy = yyLookup[t0];
            float bestXy = xy, bestYy = yy;
            float g0 = PitchGain(xy, xx, yy);
            float g = g0;

            for (int k = 2; k <= 15; k++)
            {
                int t1 = (2 * t0 + k) / (2 * k);
                if (t1 < minPeriod) break;
                int t1b;
                if (k == 2)
                {
                    t1b = t1 + t0 > maxPeriod ? t0 : t0 + t1;
                }
                else
                {
                    t1b = (2 * SecondCheck[k] * t0 + k) / (2 * k);
                }
                xy = .5f * (Dot(x, x - t1, n) + Dot(x, x - t1b, n));
                yy = .5f * (yyLookup[t1] + yyLookup[t1b]);
                float g1 = PitchGain(xy, xx, yy);

                float continuity = 0f;
                int change = Math.Abs(t1 - previous);
                if (change <= 1) continuity = lastPitchGain;
                else if (change <= 2 && 5 * k * k < t0) continuity = .5f * lastPitchGain;

                // Very short periods need stronger evidence.
                float threshold = Math.Max(.3f, .7f * g0 - continuity);
                if (t1 < 3 * minPeriod) threshold = Math.Max(.4f, .85f * g0 - continuity);
                else if (t1 < 2 * minPeriod) threshold = Math.Max(.5f, .9f * g0 - continuity);
                if (g1 > threshold)
                {
                    bestXy = xy;
                    bestYy = yy;
                    t = t1;
                    g = g1;
                }
            }

            bestXy = Math.Max(0f, bestXy);
            float gain = bestYy <= bestXy ? 1f : bestXy / (bestYy + 1f);
            int offset = PeakOffset(Dot(x, x - (t - 1), n), Dot(x, x - t, n), Dot(x, x - (t + 1), n));
            period = Math.Max(2 * t + offset, PitchMinPeriod);
            return Math.Min(gain, g);
        }

        private static int PeakOffset(float before, float peak, float after)
        {
            if (after - before > .7f * (peak - before)) return 1;
            if (before - after > .7f * (peak - after)) return -1;
            return 0;
        }

        private static float PitchGain(float xy, float xx, float yy)
        {
            return (float)(xy / Math.Sqrt(1 + xx * yy));
        }

        private static float Dot(float* a, float* b, int n)
        {
            float s0 = 0f, s1 = 0f, s2 = 0f, s3 = 0f;
            int i = 0;
            for (; i + 3 < n; i += 4)
            {
                s0 += a[i] * b[i];
                s1 += a[i + 1] * b[i + 1];
                s2 += a[i + 2] * b[i + 2];
                s3 += a[i + 3] * b[i + 3];
            }
            for (; i < n; i++) s0 += a[i] * b[i];
            return s0 + s1 + s2 + s3;
        }

        // ---- Tables ---------------------------------------------------------

        private static float[] MakeHalfWindow()
        {
            var w = new float[FrameSize];
            for (int i = 0; i < FrameSize; i++)
            {
                double s = Math.Sin(.5 * Math.PI * (i + .5) / FrameSize);
                w[i] = (float)Math.Sin(.5 * Math.PI * s * s);
            }
            return w;
        }

        private static float[] MakeDctTable()
        {
            var table = new float[Bands * Bands];
            for (int i = 0; i < Bands; i++)
            {
                for (int j = 0; j < Bands; j++)
                {
                    double v = Math.Cos((i + .5) * j * Math.PI / Bands);
                    table[i * Bands + j] = (float)(j == 0 ? v * Math.Sqrt(.5) : v);
                }
            }
            return table;
        }

        private static float[][] NewRows(int rows, int columns)
        {
            var result = new float[rows][];
            for (int i = 0; i < rows; i++) result[i] = new float[columns];
            return result;
        }
    }
}
