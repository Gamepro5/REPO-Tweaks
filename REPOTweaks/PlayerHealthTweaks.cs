using System;
using System.Collections.Generic;
using HarmonyLib;

namespace REPOTweaks
{
    /// <summary>
    /// 9. How much health dead players come back with, and an optional full heal
    /// at the start of every mission.
    ///
    /// Vanilla sets a dead player to 1 HP in two places: a revive during a mission
    /// (ReviveRPC heals the revived player by 1), and the next level's load
    /// (PlayerHealth.Fetch turns stored health of 0 into 1). The host covers the
    /// first by healing the revived player the rest of the way, and the second by
    /// rewriting stored health before it sends its stats out on the level change.
    /// </summary>
    internal static class PlayerHealthTweaks
    {
        /// <summary>
        /// Called on the host once the next level is picked, but before the game
        /// saves and sends its stats (see <see cref="SceneSwitchHealthPatch"/>).
        /// </summary>
        internal static void BeforeStatsAreSent()
        {
            StatsManager stats = StatsManager.instance;
            if (!stats)
            {
                return;
            }

            // Stored health is what the next level loads each player with, and the
            // host sends it to everyone during the level change. Fetch clamps it
            // to the player's max health.
            int respawn = Cfg.RespawnHealth.Value;
            foreach (string steamID in new List<string>(stats.playerHealth.Keys))
            {
                if (stats.playerHealth[steamID] <= 0)
                {
                    stats.playerHealth[steamID] = respawn;
                }
            }

            if (Cfg.StartMissionsAtFullHealth.Value && SemiFunc.RunIsLevel())
            {
                int healed = 0;
                foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
                {
                    string steamID = player ? SemiFunc.PlayerGetSteamID(player) : null;
                    if (string.IsNullOrEmpty(steamID)) continue;
                    stats.playerHealth[steamID] = 100 + stats.GetPlayerMaxHealth(steamID);
                    healed++;
                }
                Plugin.Log.LogInfo($"Player health: {healed} player(s) start the mission at full health.");
            }
        }
    }

    /// <summary>
    /// RunManager.ChangeLevel picks the next level and then calls OnSceneSwitch,
    /// which saves the run and sends the host's stats to everyone. That is the only
    /// time they are sent, and each player loads their health from their own copy,
    /// so a change made after ChangeLevel returns would only reach the host.
    /// </summary>
    [HarmonyPatch(typeof(SemiFunc), nameof(SemiFunc.OnSceneSwitch))]
    internal static class SceneSwitchHealthPatch
    {
        [HarmonyPrefix]
        private static void Prefix(bool _gameOver, bool _leaveGame)
        {
            if (_gameOver || _leaveGame || !Host.IsAuthority)
            {
                return;
            }
            try
            {
                PlayerHealthTweaks.BeforeStatsAreSent();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Player health on level change failed: {e}");
            }
        }
    }

    /// <summary>
    /// ReviveRPC runs on every machine, the host included. The revived player's
    /// own copy heals them to 1; the host then heals them the rest of the way to
    /// RespawnHealth. The heal reaches remote players through HealOther, which
    /// the vanilla client accepts from the master client, and arrives after the
    /// revive because both come from the host in order.
    /// </summary>
    [HarmonyPatch(typeof(PlayerAvatar), nameof(PlayerAvatar.ReviveRPC))]
    internal static class ReviveHealthPatch
    {
        [HarmonyPrefix]
        private static void Prefix(PlayerAvatar __instance, out bool __state)
        {
            __state = __instance.isDisabled;
        }

        [HarmonyPostfix]
        private static void Postfix(PlayerAvatar __instance, bool __state)
        {
            // Only a revive that went through (the player was dead and is not now).
            if (!__state || __instance.isDisabled || !Host.IsAuthority || !__instance.playerHealth)
            {
                return;
            }
            try
            {
                int extra = Cfg.RespawnHealth.Value - 1;
                if (extra > 0)
                {
                    __instance.playerHealth.HealOther(extra, effect: false);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Respawn health failed: {e}");
            }
        }
    }
}
