using System;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;

namespace REPOTweaks
{
    /// <summary>
    /// 2. Upgrades are team-wide, including for players who join later.
    ///
    /// Upgrade levels live in StatsManager's "playerUpgrade*" dictionaries, keyed
    /// by Steam ID. Every client applies an upgrade item locally to the player who
    /// used it; the host then repeats it for everyone else through
    /// PunManager.TesterUpgradeCommandRPC, which release builds accept from the
    /// master client and which applies the effect immediately (max health, stamina,
    /// speed, ...) on the receiving player's own client.
    ///
    /// Working from the dictionaries rather than a fixed list means upgrades added
    /// by other mods are shared too, as long as they store their levels there.
    /// </summary>
    internal static class UpgradeSync
    {
        internal const string KeyPrefix = "playerUpgrade";

        /// <summary>Set while this mod sends its own stats sync, so it is not equalized twice.</summary>
        internal static bool SuppressEqualize;

        internal static bool Active => Cfg.SharedUpgrades.Value && Host.IsMultiplayerHost;

        internal static Dictionary<string, int> Read(string steamID)
        {
            var levels = new Dictionary<string, int>();
            foreach (KeyValuePair<string, Dictionary<string, int>> dict in StatsManager.instance.dictionaryOfDictionaries)
            {
                if (dict.Key.StartsWith(KeyPrefix, StringComparison.Ordinal) && dict.Value.TryGetValue(steamID, out int level))
                {
                    levels[dict.Key] = level;
                }
            }
            return levels;
        }

        /// <summary>The highest level anyone on this save has, per upgrade.</summary>
        internal static Dictionary<string, int> TeamLevels()
        {
            var team = new Dictionary<string, int>();
            foreach (KeyValuePair<string, Dictionary<string, int>> dict in StatsManager.instance.dictionaryOfDictionaries)
            {
                if (!dict.Key.StartsWith(KeyPrefix, StringComparison.Ordinal))
                {
                    continue;
                }
                int max = 0;
                foreach (int level in dict.Value.Values)
                {
                    if (level > max) max = level;
                }
                team[dict.Key] = max;
            }
            return team;
        }

        /// <summary>Add <paramref name="amount"/> levels of an upgrade to one player, on every client.</summary>
        internal static void Give(string steamID, string key, int amount)
        {
            if (amount <= 0 || string.IsNullOrEmpty(steamID)) return;
            string upgradeName = key.Substring(KeyPrefix.Length);
            PunManager.instance.photonView.RPC("TesterUpgradeCommandRPC", RpcTarget.All, steamID, upgradeName, amount);
        }

        /// <summary>Bring one player up to the team's levels, applying the effects right away.</summary>
        internal static void TopUp(string steamID)
        {
            Dictionary<string, int> mine = Read(steamID);
            foreach (KeyValuePair<string, int> team in TeamLevels())
            {
                mine.TryGetValue(team.Key, out int have);
                if (team.Value > have)
                {
                    Plugin.Log.LogInfo($"Shared upgrades: giving {steamID} {team.Value - have}x {team.Key}.");
                    Give(steamID, team.Key, team.Value - have);
                }
            }
        }

        /// <summary>
        /// Raise every present player's stored levels to the team's levels on the
        /// host only, just before the host sends its stats to everyone. Used at
        /// level changes, where the next level applies the stored levels itself.
        /// </summary>
        internal static void EqualizeHostDictionaries()
        {
            Dictionary<string, int> team = TeamLevels();
            foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
            {
                string steamID = player ? player.steamID : null;
                if (string.IsNullOrEmpty(steamID)) continue;
                foreach (KeyValuePair<string, int> upgrade in team)
                {
                    Dictionary<string, int> dict = StatsManager.instance.dictionaryOfDictionaries[upgrade.Key];
                    dict.TryGetValue(steamID, out int have);
                    if (upgrade.Value > have)
                    {
                        dict[steamID] = upgrade.Value;
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(ItemUpgrade), nameof(ItemUpgrade.PlayerUpgrade))]
    internal static class ItemUpgradePatch
    {
        internal sealed class Before
        {
            internal string SteamID;
            internal Dictionary<string, int> Levels;
        }

        [HarmonyPrefix]
        private static void Prefix(ItemUpgrade __instance, out Before __state)
        {
            __state = null;
            if (!UpgradeSync.Active) return;
            if (__instance.upgradeDone || !__instance.isPlayerUpgrade || !__instance.itemToggle || !__instance.itemToggle.toggleState) return;

            PlayerAvatar user = SemiFunc.PlayerAvatarGetFromPhotonID(__instance.itemToggle.playerTogglePhotonID);
            string steamID = user ? SemiFunc.PlayerGetSteamID(user) : null;
            if (string.IsNullOrEmpty(steamID)) return;

            __state = new Before { SteamID = steamID, Levels = UpgradeSync.Read(steamID) };
        }

        [HarmonyPostfix]
        private static void Postfix(Before __state)
        {
            if (__state == null) return;
            try
            {
                Dictionary<string, int> after = UpgradeSync.Read(__state.SteamID);
                foreach (KeyValuePair<string, int> upgrade in after)
                {
                    __state.Levels.TryGetValue(upgrade.Key, out int before);
                    int gained = upgrade.Value - before;
                    if (gained <= 0) continue;

                    foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
                    {
                        string other = player ? player.steamID : null;
                        if (string.IsNullOrEmpty(other) || other == __state.SteamID) continue;
                        UpgradeSync.Give(other, upgrade.Key, gained);
                    }
                    Plugin.Log.LogInfo($"Shared upgrades: {upgrade.Key} +{gained} shared with the team.");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Shared upgrades failed: {e}");
            }
        }
    }

    /// <summary>
    /// The host sends its stats to everyone on every level change. Equalizing just
    /// before that covers anyone who missed an upgrade while away.
    /// </summary>
    [HarmonyPatch(typeof(PunManager), "SyncAllDictionaries", typeof(bool))]
    internal static class SyncAllDictionariesPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            if (UpgradeSync.SuppressEqualize || !UpgradeSync.Active || !Cfg.SharedUpgradesLateJoiners.Value) return;
            try
            {
                UpgradeSync.EqualizeHostDictionaries();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Shared upgrades equalize failed: {e}");
            }
        }
    }
}
