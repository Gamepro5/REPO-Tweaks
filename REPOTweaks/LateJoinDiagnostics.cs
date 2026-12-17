using System;
using HarmonyLib;
using Photon.Pun;

namespace REPOTweaks
{
    /// <summary>
    /// Host-side logging of the loading checkpoints a late joiner's game reports
    /// back while it builds the level. Clients announce these to everyone, so the
    /// host can see how far a joiner got without the joiner having the mod:
    ///   ModulesReadyRPC   - the joiner received the level data and built every room
    ///   PlayerSpawnedRPC  - the joiner placed its player and finished its local setup
    /// A joiner that reports neither never received the level data at all.
    /// </summary>
    internal static class LateJoinDiagnostics
    {
        internal static void Report(string checkpoint, PhotonMessageInfo info)
        {
            try
            {
                LevelGenerator generator = LevelGenerator.Instance;
                if (!Host.IsMultiplayerHost || !generator || !generator.Generated || info.Sender == null || info.Sender.IsLocal)
                {
                    return; // Only interesting once the host's level is done: that is a late joiner.
                }
                Plugin.Log.LogInfo($"Late join diagnostics: {info.Sender.NickName} reported '{checkpoint}'.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Late join diagnostics failed: {e.Message}");
            }
        }

        internal static void LogJoinContext(string who)
        {
            try
            {
                object scene = PhotonNetwork.CurrentRoom?.CustomProperties?["curScn"];
                string level = RunManager.instance && RunManager.instance.levelCurrent ? RunManager.instance.levelCurrent.name : "?";
                Plugin.Log.LogInfo($"Late join diagnostics: {who} joined; room scene='{scene}', level='{level}', " +
                    $"room open={PhotonNetwork.CurrentRoom?.IsOpen}, players={PhotonNetwork.CurrentRoom?.PlayerCount}.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Late join diagnostics failed: {e.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(LevelGenerator), "ModulesReadyRPC")]
    internal static class DiagModulesReady
    {
        [HarmonyPrefix]
        private static void Prefix(PhotonMessageInfo _info) => LateJoinDiagnostics.Report("built the level rooms", _info);
    }

    [HarmonyPatch(typeof(LevelGenerator), "PlayerSpawnedRPC")]
    internal static class DiagPlayerSpawned
    {
        [HarmonyPrefix]
        private static void Prefix(PhotonMessageInfo _info) => LateJoinDiagnostics.Report("placed its player, local setup done", _info);
    }

    [HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.OnPlayerEnteredRoom))]
    internal static class DiagPlayerEntered
    {
        [HarmonyPostfix]
        private static void Postfix(Photon.Realtime.Player newPlayer)
        {
            if (Host.IsMultiplayerHost && LevelGenerator.Instance && LevelGenerator.Instance.Generated)
            {
                LateJoinDiagnostics.LogJoinContext(newPlayer?.NickName ?? "?");
            }
        }
    }
}
