// Part of the C# port of RNNoise; see Denoiser.cs and COPYING.

using System;
using System.IO;

namespace REPOTweaks.Rnnoise
{
    /// <summary>
    /// RNNoise's recurrent network: audio features in, one gain per band and a
    /// speech probability out. weights.bin holds the signed bytes of rnn_data.c's
    /// arrays, in the order they appear there.
    /// </summary>
    internal sealed unsafe class Network
    {
        private const int Inputs = 42;
        private const int DenseSize = 24;
        private const int VadSize = 24;
        private const int NoiseSize = 48;
        private const int DenoiseSize = 96;
        private const int Outputs = 22;

        private static readonly float[] TanhTable = MakeTanhTable();

        private readonly Dense inputDense;
        private readonly Gru vadGru;
        private readonly Gru noiseGru;
        private readonly Gru denoiseGru;
        private readonly Dense denoiseOutput;
        private readonly Dense vadOutput;

        private readonly float[] denseOut = new float[DenseSize];
        private readonly float[] noiseIn = new float[DenseSize + VadSize + Inputs];
        private readonly float[] denoiseIn = new float[VadSize + NoiseSize + Inputs];
        private readonly float[] vadOut = new float[1];

        internal Network(Stream weights)
        {
            inputDense = new Dense(weights, Inputs, DenseSize, tanh: true);
            vadGru = new Gru(weights, DenseSize, VadSize);
            noiseGru = new Gru(weights, noiseIn.Length, NoiseSize);
            denoiseGru = new Gru(weights, denoiseIn.Length, DenoiseSize);
            denoiseOutput = new Dense(weights, DenoiseSize, Outputs, tanh: false);
            vadOutput = new Dense(weights, VadSize, 1, tanh: false);
            if (weights.ReadByte() != -1)
            {
                throw new InvalidDataException("The RNNoise weights are longer than expected.");
            }
        }

        internal void Reset()
        {
            vadGru.Reset();
            noiseGru.Reset();
            denoiseGru.Reset();
        }

        internal void Run(float[] features, float[] gains, out float voice)
        {
            inputDense.Run(features, denseOut);
            vadGru.Run(denseOut);
            vadOutput.Run(vadGru.State, vadOut);
            voice = vadOut[0];

            Array.Copy(denseOut, 0, noiseIn, 0, DenseSize);
            Array.Copy(vadGru.State, 0, noiseIn, DenseSize, VadSize);
            Array.Copy(features, 0, noiseIn, DenseSize + VadSize, Inputs);
            noiseGru.Run(noiseIn);

            Array.Copy(vadGru.State, 0, denoiseIn, 0, VadSize);
            Array.Copy(noiseGru.State, 0, denoiseIn, VadSize, NoiseSize);
            Array.Copy(features, 0, denoiseIn, VadSize + NoiseSize, Inputs);
            denoiseGru.Run(denoiseIn);
            denoiseOutput.Run(denoiseGru.State, gains);
        }

        private sealed class Dense
        {
            private readonly int inputs, neurons;
            private readonly bool tanh;
            private readonly float[] weights, bias;

            internal Dense(Stream s, int inputs, int neurons, bool tanh)
            {
                this.inputs = inputs;
                this.neurons = neurons;
                this.tanh = tanh;
                weights = ReadMatrix(s, inputs, neurons);
                bias = ReadMatrix(s, 1, neurons);
            }

            internal void Run(float[] input, float[] output)
            {
                fixed (float* w = weights, x = input)
                {
                    for (int i = 0; i < neurons; i++)
                    {
                        float sum = bias[i] + Dot(w + i * inputs, x, inputs);
                        output[i] = tanh ? Tanh(sum) : Sigmoid(sum);
                    }
                }
            }
        }

        /// <summary>Gated recurrent layer with a ReLU output.</summary>
        private sealed class Gru
        {
            internal readonly float[] State;

            private readonly int inputs, neurons;
            // One row per neuron: update gates, then reset gates, then outputs.
            private readonly float[] weights, recurrent, bias;
            private readonly float[] update, resetState, next;

            internal Gru(Stream s, int inputs, int neurons)
            {
                this.inputs = inputs;
                this.neurons = neurons;
                weights = ReadMatrix(s, inputs, 3 * neurons);
                recurrent = ReadMatrix(s, neurons, 3 * neurons);
                bias = ReadMatrix(s, 1, 3 * neurons);
                State = new float[neurons];
                update = new float[neurons];
                resetState = new float[neurons];
                next = new float[neurons];
            }

            internal void Reset() => Array.Clear(State, 0, neurons);

            internal void Run(float[] input)
            {
                int n = neurons;
                fixed (float* w = weights, r = recurrent, x = input, state = State, gated = resetState)
                {
                    for (int i = 0; i < n; i++)
                    {
                        update[i] = Sigmoid(bias[i] + Dot(w + i * inputs, x, inputs) + Dot(r + i * n, state, n));
                    }
                    for (int i = 0; i < n; i++)
                    {
                        int row = n + i;
                        gated[i] = state[i] *
                            Sigmoid(bias[row] + Dot(w + row * inputs, x, inputs) + Dot(r + row * n, state, n));
                    }
                    for (int i = 0; i < n; i++)
                    {
                        int row = 2 * n + i;
                        float sum = bias[row] + Dot(w + row * inputs, x, inputs) + Dot(r + row * n, gated, n);
                        next[i] = update[i] * state[i] + (1f - update[i]) * Math.Max(0f, sum);
                    }
                }
                Array.Copy(next, State, n);
            }
        }

        /// <summary>
        /// Reads an inputs-by-neurons matrix and turns it so that each neuron's
        /// weights are contiguous.
        /// </summary>
        private static float[] ReadMatrix(Stream s, int inputs, int neurons)
        {
            var result = new float[inputs * neurons];
            for (int j = 0; j < inputs; j++)
            {
                for (int i = 0; i < neurons; i++)
                {
                    int b = s.ReadByte();
                    if (b < 0) throw new EndOfStreamException("The RNNoise weights are cut short.");
                    result[i * inputs + j] = (sbyte)b / 256f;
                }
            }
            return result;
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

        private static float Sigmoid(float x) => .5f + .5f * Tanh(.5f * x);

        /// <summary>RNNoise's table-based tanh; the model was trained around it.</summary>
        private static float Tanh(float x)
        {
            if (!(x < 8f)) return 1f; // Also catches NaN.
            if (!(x > -8f)) return -1f;
            float sign = 1f;
            if (x < 0f)
            {
                x = -x;
                sign = -1f;
            }
            int i = (int)(.5f + 25f * x);
            x -= .04f * i;
            float y = TanhTable[i];
            float slope = 1f - y * y;
            return sign * (y + x * slope * (1f - y * x));
        }

        private static float[] MakeTanhTable()
        {
            var table = new float[201];
            for (int i = 0; i < table.Length; i++)
            {
                table[i] = (float)Math.Round(Math.Tanh(.04 * i), 6);
            }
            return table;
        }
    }
}
