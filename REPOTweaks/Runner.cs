using System;
using UnityEngine;

namespace REPOTweaks
{
    /// <summary>Per-frame host work that is not tied to a game method.</summary>
    internal sealed class Runner : MonoBehaviour
    {
        private float nextLobbyTick;

        private void OnApplicationQuit() => Plugin.SavePendingOptions();

        private void Update()
        {
            Plugin.PollConfigFile();

            if (!RunManager.instance || !GameDirector.instance)
            {
                return;
            }

            try
            {
                if (Time.realtimeSinceStartup >= nextLobbyTick)
                {
                    nextLobbyTick = Time.realtimeSinceStartup + 1f;
                    LateJoin.Tick();
                    LateJoin.TrackJoiners(this);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Late join tick failed: {e}");
            }

            ValuableSafetyNet.Tick();

            try
            {
                MapVote.Tick();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Map vote tick failed: {e}");
            }
        }
    }
}
