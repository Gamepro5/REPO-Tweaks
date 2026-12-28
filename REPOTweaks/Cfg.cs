using BepInEx.Configuration;

namespace REPOTweaks
{
    internal enum HealShareMode
    {
        /// <summary>Every hurt, living teammate gets the pack's full heal amount.</summary>
        Full,
        /// <summary>The pack's heal amount is divided between the hurt, living teammates.</summary>
        Split,
    }

    /// <summary>
    /// Every option is read at the moment it is used, so the in-game settings page
    /// (<see cref="SettingsMenu"/>) and edits to the .cfg file take effect during a
    /// match without a restart. New options need a row in SettingsMenu too.
    /// </summary>
    internal static class Cfg
    {
        // 1. Shared health
        internal static ConfigEntry<bool> SharedHealth;
        internal static ConfigEntry<HealShareMode> SharedHealthMode;

        // 2. Shared upgrades
        internal static ConfigEntry<bool> SharedUpgrades;
        internal static ConfigEntry<bool> SharedUpgradesLateJoiners;

        // 3. Late join
        internal static ConfigEntry<bool> LateJoinInShop;

        // 4. Mission retry
        internal static ConfigEntry<bool> MissionRetry;
        internal static ConfigEntry<int> MissionRetryLimit;
        internal static ConfigEntry<bool> MissionRetryRestoreHaul;
        internal static ConfigEntry<bool> MissionRetryRefillHealth;

        // 5. Valuable safety net
        internal static ConfigEntry<bool> ValuableSafetyNet;
        internal static ConfigEntry<float> ValuableSafetyNetMargin;
        internal static ConfigEntry<float> ValuableSafetyNetInterval;
        internal static ConfigEntry<int> ValuableSafetyNetMaxItems;

        // 6. Shop prices
        internal static ConfigEntry<bool> ShopPrices;
        internal static ConfigEntry<float> UpgradeCostMultiplier;
        internal static ConfigEntry<float> UpgradePriceIncreasePerPurchase;
        internal static ConfigEntry<bool> UpgradePlayerCountDiscount;
        internal static ConfigEntry<float> HealthPackCostMultiplier;

        // 7. Testing
        internal static ConfigEntry<bool> TestCommands;

        // 8. Map vote
        internal static ConfigEntry<bool> MapVote;

        // 9. Player health
        internal static ConfigEntry<int> RespawnHealth;
        internal static ConfigEntry<bool> StartMissionsAtFullHealth;

        // 10. Field of view
        internal static ConfigEntry<int> FieldOfView;

        // 11. Noise cancellation
        internal static ConfigEntry<bool> NoiseCancellation;
        internal static ConfigEntry<int> VoiceGatePercent;

        internal static void Bind(ConfigFile c)
        {
            const string health = "1. Shared Health";
            SharedHealth = c.Bind(health, "Enabled", true,
                "Health packs heal every living teammate instead of only the player who used one.");
            SharedHealthMode = c.Bind(health, "Mode", HealShareMode.Full,
                "Full: every hurt teammate gets the pack's whole heal amount.\n" +
                "Split: the heal amount is divided between the hurt teammates.");

            const string upgrades = "2. Shared Upgrades";
            SharedUpgrades = c.Bind(upgrades, "Enabled", true,
                "When anyone uses an upgrade, everyone on the team gets it.");
            SharedUpgradesLateJoiners = c.Bind(upgrades, "IncludeLateJoiners", true,
                "Players who join later (or were away when an upgrade was used) are brought up to the team's upgrade levels.");

            const string join = "3. Late Join";
            LateJoinInShop = c.Bind(join, "AllowInShop", true,
                "Open the lobby while the team is in the shop, so players can join a run in progress. " +
                "It stays closed everywhere else; anyone invited during a mission gets in at the next shop.");

            const string retry = "4. Mission Retry";
            MissionRetry = c.Bind(retry, "Enabled", true,
                "If the whole team dies, restart the same mission instead of going to the arena and losing the run.");
            MissionRetryLimit = c.Bind(retry, "RetriesPerMission", 0,
                new ConfigDescription("How many retries a mission gets before the normal game over rules apply. 0 = unlimited.",
                    new AcceptableValueRange<int>(0, 100)));
            MissionRetryRestoreHaul = c.Bind(retry, "RestoreHaulOnRetry", true,
                "Money extracted during the failed attempt is taken back, so a retry cannot be used to farm cash.");
            MissionRetryRefillHealth = c.Bind(retry, "RefillHealthOnRetry", true,
                "Everyone starts the retry at full health. When off, dead players come back with RespawnHealth (section 9).");

            const string net = "5. Valuable Safety Net";
            ValuableSafetyNet = c.Bind(net, "Enabled", true,
                "If the valuables left in the level are worth less than the haul still needed to finish the mission " +
                "(because they broke or were lost), spawn just enough new valuables at random spots to make up the difference.");
            ValuableSafetyNetMargin = c.Bind(net, "SpareMarginPercent", 10f,
                new ConfigDescription("Spawn this much more than the exact shortfall, as a buffer for dents and scratches.",
                    new AcceptableValueRange<float>(0f, 200f)));
            ValuableSafetyNetInterval = c.Bind(net, "CheckIntervalSeconds", 5f,
                new ConfigDescription("How often the host recounts the level's valuables.",
                    new AcceptableValueRange<float>(1f, 60f)));
            ValuableSafetyNetMaxItems = c.Bind(net, "MaxValuablesPerTopUp", 5,
                new ConfigDescription("At most this many valuables are spawned per top-up; the last one carries whatever value is left.",
                    new AcceptableValueRange<int>(1, 30)));

            const string shop = "6. Shop Prices";
            ShopPrices = c.Bind(shop, "Enabled", true,
                "Use the prices below instead of the game's. The defaults match vanilla.");
            UpgradeCostMultiplier = c.Bind(shop, "UpgradeCostMultiplier", 1f,
                new ConfigDescription("Multiplies the price of every upgrade. 0 makes upgrades free.",
                    new AcceptableValueRange<float>(0f, 20f)));
            UpgradePriceIncreasePerPurchase = c.Bind(shop, "UpgradePriceIncreasePerPurchase", 0.5f,
                new ConfigDescription("How much an upgrade's price grows each time that upgrade is bought (0.5 = +50% of the base price). Vanilla is 0.5.",
                    new AcceptableValueRange<float>(0f, 10f)));
            UpgradePlayerCountDiscount = c.Bind(shop, "UpgradePlayerCountDiscount", true,
                "Vanilla makes upgrades 10% cheaper per extra player (up to 6). With shared upgrades on you may want this off, " +
                "since one purchase already upgrades the whole team.");
            HealthPackCostMultiplier = c.Bind(shop, "HealthPackCostMultiplier", 1f,
                new ConfigDescription("Multiplies the price of health packs.",
                    new AcceptableValueRange<float>(0f, 20f)));

            const string testing = "7. Testing";
            TestCommands = c.Bind(testing, "EnableTestCommands", false,
                "Host-only chat commands for trying the features out:\n" +
                "  /tweaks destroyvaluables [percent]  break that share of the level's valuables (default 100)\n" +
                "  /tweaks haul                        show the money left in the level vs. the money still needed\n" +
                "Chat only exists in multiplayer, so host a lobby (you can host one alone). Leave this off in real runs.");

            const string vote = "8. Map Vote";
            MapVote = c.Bind(vote, "Enabled", true,
                "While the team is in the shop or the truck, players vote for the next map in chat (\"vote 2\" or \"vote manor\"). " +
                "The ballot and the votes are shown on the truck screen. The most-voted map is played next; ties are broken at random, " +
                "and with no votes the map is random as usual. Multiplayer only, since singleplayer has no chat.");

            const string playerHealth = "9. Player Health";
            RespawnHealth = c.Bind(playerHealth, "RespawnHealth", 25,
                new ConfigDescription("Health a dead player comes back with, whether revived during a mission or brought back " +
                    "at the next level. Capped at the player's max health. Vanilla is 1.",
                    new AcceptableValueRange<int>(1, 500)));
            // Was FullHealAtMissionStart in 1.2.0, off by default. BepInEx keeps the
            // saved "false" of an existing .cfg, so the new default needs a new name.
            StartMissionsAtFullHealth = c.Bind(playerHealth, "StartMissionsAtFullHealth", true,
                "Everyone starts every mission at full health, including retries.");

            const string view = "10. Field Of View";
            FieldOfView = c.Bind(view, "FieldOfView", 70,
                new ConfigDescription("Your vertical field of view in degrees. Vanilla is 70. Only affects you, and works without hosting.",
                    new AcceptableValueRange<int>(50, 110)));

            const string noise = "11. Noise Cancellation";
            NoiseCancellation = c.Bind(noise, "Enabled", true,
                "Remove background noise (keyboard, fans) from your microphone before other players hear it. " +
                "Works without hosting, and the other players do not need the mod.");
            VoiceGatePercent = c.Bind(noise, "VoiceGatePercent", 0,
                new ConfigDescription("Also mute your microphone completely while the chance that you are speaking is below this. " +
                    "0 = off. Try 60 if keyboard noise still gets through between sentences.",
                    new AcceptableValueRange<int>(0, 95)));

            DropRetiredSettings(c);
        }

        /// <summary>
        /// BepInEx keeps settings that no longer exist in the file forever. Drop
        /// them so the .cfg only lists options that still do something.
        /// </summary>
        private static void DropRetiredSettings(ConfigFile c)
        {
            try
            {
                var orphans = HarmonyLib.Traverse.Create(c).Property("OrphanedEntries")
                    .GetValue<System.Collections.Generic.Dictionary<ConfigDefinition, string>>();
                if (orphans != null && orphans.Count > 0)
                {
                    orphans.Clear();
                    c.Save();
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log?.LogDebug($"Could not tidy old settings: {e.Message}");
            }
        }
    }
}
