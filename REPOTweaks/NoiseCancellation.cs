using System;
using System.IO;
using HarmonyLib;
using Photon.Voice;
using REPOTweaks.Rnnoise;

namespace REPOTweaks
{
    /// <summary>
    /// Cleans the local microphone with RNNoise before it is sent, so everyone in
    /// the lobby hears the result without having the mod.
    /// </summary>
    [HarmonyPatch(typeof(PlayerVoiceChat), "PhotonVoiceCreated")]
    internal static class NoiseCancellation
    {
        /// <summary>Runs each time the game starts recording, including after a device change.</summary>
        [HarmonyPostfix]
        private static void Postfix(PlayerVoiceChat __instance)
        {
            // Only set for the local player's own microphone.
            LocalVoice voice = __instance.localVoice;
            if (voice == null)
            {
                return;
            }
            try
            {
                VoiceInfo info = voice.Info;
                if (!(voice is LocalVoiceAudioShort microphone) || info.SamplingRate != Denoiser.SampleRate ||
                    info.Channels != 1 || info.FrameSize % Denoiser.FrameSize != 0)
                {
                    Plugin.Log.LogWarning("Noise cancellation is unavailable: unexpected microphone format " +
                        $"({voice.GetType().Name}, {info.SamplingRate} Hz, {info.Channels} channel(s), {info.FrameSize} samples).");
                    return;
                }

                var processor = new Processor();
                lock (microphone.disposeLock)
                {
                    // Ahead of the game's own volume levelling and voice detection,
                    // so those work on the cleaned signal.
                    microphone.processors.Insert(microphone.preProcessorsCnt, processor);
                }
                Plugin.Log.LogInfo("Noise cancellation is attached to the microphone.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Noise cancellation could not attach to the microphone: {e}");
            }
        }

        /// <summary>Called on Photon's encoding thread.</summary>
        private sealed class Processor : IProcessor<short>
        {
            // The gate opens fast so the start of a word is not lost, and closes
            // slowly so speech does not flutter.
            private static readonly float GateOpen = (float)Math.Exp(-1.0 / (0.002 * Denoiser.SampleRate));
            private static readonly float GateClose = (float)Math.Exp(-1.0 / (0.120 * Denoiser.SampleRate));

            private readonly Denoiser denoiser;
            private readonly float[] frame = new float[Denoiser.FrameSize];
            private float gate = 1f;
            private bool running;
            private bool broken;

            internal Processor()
            {
                using Stream weights = typeof(NoiseCancellation).Assembly.GetManifestResourceStream("REPOTweaks.rnnoise.weights");
                denoiser = new Denoiser(weights);
            }

            public short[] Process(short[] samples)
            {
                if (broken || !Cfg.NoiseCancellation.Value)
                {
                    running = false;
                    return samples;
                }
                try
                {
                    if (!running)
                    {
                        denoiser.Reset();
                        gate = 1f;
                        running = true;
                    }
                    for (int start = 0; start + frame.Length <= samples.Length; start += frame.Length)
                    {
                        ProcessFrame(samples, start);
                    }
                }
                catch (Exception e)
                {
                    // An exception here would end the player's voice chat.
                    broken = true;
                    Plugin.Log.LogError($"Noise cancellation stopped: {e}");
                }
                return samples;
            }

            private void ProcessFrame(short[] samples, int start)
            {
                for (int i = 0; i < frame.Length; i++)
                {
                    frame[i] = samples[start + i];
                }
                float voice = denoiser.Process(frame);
                float target = voice * 100f >= Cfg.VoiceGatePercent.Value ? 1f : 0f;
                float smoothing = target > gate ? GateOpen : GateClose;
                for (int i = 0; i < frame.Length; i++)
                {
                    gate = target + (gate - target) * smoothing;
                    float sample = frame[i] * gate;
                    samples[start + i] = (short)Math.Round(Math.Max(-32768f, Math.Min(32767f, sample)));
                }
            }

            public void Dispose()
            {
            }
        }
    }
}
