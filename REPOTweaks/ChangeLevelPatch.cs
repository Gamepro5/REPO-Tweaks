using System;
using HarmonyLib;

namespace REPOTweaks
{
    /// <summary>One hook on level changes, shared by mission retry, late join and player health.</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.ChangeLevel))]
    internal static class ChangeLevelPatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void Prefix(RunManager __instance, ref bool _completedLevel, ref bool _levelFailed, ref RunManager.ChangeLevelType _changeLevelType)
        {
            // Mirror vanilla's own guard: only the host changes levels, once.
            if (__instance.restarting || !Host.IsAuthority)
            {
                return;
            }
            try
            {
                MissionRetry.BeforeChangeLevel(ref _completedLevel, ref _levelFailed, ref _changeLevelType);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Mission retry failed: {e}");
            }
            LateJoin.BeforeChangeLevel(_changeLevelType);
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            if (!Host.IsAuthority)
            {
                return;
            }
            try
            {
                MissionRetry.AfterChangeLevel();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Mission retry snapshot failed: {e}");
            }
            try
            {
                PlayerHealthTweaks.AfterChangeLevel();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Player health on level change failed: {e}");
            }
        }
    }
}
