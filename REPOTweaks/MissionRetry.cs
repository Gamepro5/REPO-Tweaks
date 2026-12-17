namespace REPOTweaks
{
    /// <summary>
    /// 4. When the whole team dies on a mission, reload the same mission instead of
    /// sending everyone to the arena (where losing ends the run).
    ///
    /// RunManager.ChangeLevel is redirected to its "not completed, not failed"
    /// path, which reloads the current level as a fresh layout. Because the level
    /// is no longer marked as failed, the save file is kept.
    /// </summary>
    internal static class MissionRetry
    {
        private static int retriesUsed;

        // Run money at the moment the current mission was entered.
        private static int snapshotLevelsCompleted = -1;
        private static int snapshotCurrency;
        private static int snapshotTotalHaul;

        internal static void BeforeChangeLevel(ref bool completedLevel, ref bool levelFailed, ref RunManager.ChangeLevelType changeLevelType)
        {
            if (!SemiFunc.RunIsLevel())
            {
                return;
            }
            if (!levelFailed)
            {
                if (completedLevel)
                {
                    retriesUsed = 0;
                }
                return;
            }
            if (!Cfg.MissionRetry.Value)
            {
                return;
            }

            int limit = Cfg.MissionRetryLimit.Value;
            if (limit > 0 && retriesUsed >= limit)
            {
                Plugin.Log.LogInfo($"Mission retry: the limit of {limit} retries is used up; normal game over rules apply.");
                retriesUsed = 0;
                return;
            }
            retriesUsed++;

            completedLevel = false;
            levelFailed = false;
            changeLevelType = RunManager.ChangeLevelType.Normal;

            if (Cfg.MissionRetryRestoreHaul.Value && snapshotLevelsCompleted == RunManager.instance.levelsCompleted)
            {
                SemiFunc.StatSetRunCurrency(snapshotCurrency);
                SemiFunc.StatSetRunTotalHaul(snapshotTotalHaul);
            }

            if (Cfg.MissionRetryRefillHealth.Value)
            {
                // Stored health is what the next level loads each player with,
                // and the host sends it to everyone during the level change.
                foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
                {
                    string steamID = player ? SemiFunc.PlayerGetSteamID(player) : null;
                    if (string.IsNullOrEmpty(steamID)) continue;
                    StatsManager.instance.playerHealth[steamID] = 100 + StatsManager.instance.GetPlayerMaxHealth(steamID);
                }
            }

            string limitText = limit > 0 ? $"{retriesUsed}/{limit}" : $"{retriesUsed}";
            Plugin.Log.LogInfo($"Mission retry: everyone died, restarting the mission (retry {limitText}).");
        }

        internal static void AfterChangeLevel()
        {
            if (!SemiFunc.RunIsLevel())
            {
                return;
            }
            if (snapshotLevelsCompleted != RunManager.instance.levelsCompleted)
            {
                // A different mission (or a different run): start counting afresh.
                retriesUsed = 0;
            }
            snapshotLevelsCompleted = RunManager.instance.levelsCompleted;
            snapshotCurrency = SemiFunc.StatGetRunCurrency();
            snapshotTotalHaul = SemiFunc.StatGetRunTotalHaul();
        }
    }
}
