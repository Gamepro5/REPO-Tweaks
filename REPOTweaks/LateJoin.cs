using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using Hashtable = ExitGames.Client.Photon.Hashtable;
using Object = UnityEngine.Object;

namespace REPOTweaks
{
    /// <summary>
    /// 3. Players can join a run in progress, while the team is in the shop.
    ///
    /// Vanilla closes the Photon room and the Steam lobby when the run starts. The
    /// game can already bring a late avatar into a generated level; what stops it is
    /// the closed room and the network cache, which keeps every level's objects and
    /// buffered RPCs, so a joiner would replay all of them. This:
    ///  - reopens the room once the shop has finished loading and closes it again
    ///    for every level change (missions stay closed: the game cannot hand a
    ///    joiner a mission's state reliably);
    ///  - clears the previous level's cached instantiations and buffered RPCs on
    ///    every level change, the same way the game itself cleans up at game over;
    ///  - spawns a late joiner without moving everyone else back to the spawn;
    ///  - sends the joiner the run's stats, which vanilla only sends on level change.
    /// </summary>
    internal static class LateJoin
    {
        private static bool roomOpenedByUs;

        internal static bool AnyEnabled => Cfg.LateJoinInShop.Value;

        // ---- Room open / closed -------------------------------------------------

        internal static void Tick()
        {
            if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient || !SemiFunc.IsMultiplayer())
            {
                roomOpenedByUs = false;
                return;
            }

            bool want = WantRoomOpen();
            if (want && !roomOpenedByUs)
            {
                SetJoinable(true);
                roomOpenedByUs = true;
                Plugin.Log.LogInfo("Late join: lobby opened.");
            }
            else if (!want && roomOpenedByUs)
            {
                SetJoinable(false);
                roomOpenedByUs = false;
                Plugin.Log.LogInfo("Late join: lobby closed.");
            }
        }

        private static bool WantRoomOpen()
        {
            RunManager run = RunManager.instance;
            if (!run || run.restarting || run.allPlayersDead)
            {
                return false;
            }
            LevelGenerator generator = LevelGenerator.Instance;
            if (!generator || !generator.Generated)
            {
                return false;
            }
            // Missions, truck and arena stay closed. Main menu, lobby menu and
            // tutorial are left to the game.
            return SemiFunc.RunIsShop() && Cfg.LateJoinInShop.Value;
        }

        private static void SetJoinable(bool open)
        {
            bool isPublic = GameManager.instance && GameManager.instance.connectRandom;
            PhotonNetwork.SetRoomOpen(open);
            if (PhotonNetwork.CurrentRoom != null)
            {
                PhotonNetwork.CurrentRoom.IsVisible = open && isPublic;
            }

            SteamLobbyManager steam = SteamLobbyManager.instance;
            if (!steam || !steam.currentLobby.Id.IsValid)
            {
                return;
            }
            if (open)
            {
                steam.UnlockLobby(isPublic);
            }
            else
            {
                steam.LockLobby();
            }
        }

        // ---- Level change cleanup ---------------------------------------------

        internal static void BeforeChangeLevel(RunManager.ChangeLevelType changeLevelType)
        {
            if (!AnyEnabled || !Host.IsMultiplayerHost)
            {
                return;
            }

            // Nobody joins while a level loads.
            if (roomOpenedByUs)
            {
                SetJoinable(false);
                roomOpenedByUs = false;
            }

            if (changeLevelType == RunManager.ChangeLevelType.MainMenu || changeLevelType == RunManager.ChangeLevelType.Tutorial)
            {
                return;
            }

            try
            {
                ClearStaleNetworkCache();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Late join: cache cleanup failed: {e}");
            }
        }

        /// <summary>
        /// Drop everything the server would replay to a joiner from the level being
        /// left: its network-instantiated objects and the RPCs buffered on its views.
        /// Objects made to persist across levels (voice chat) are left alone.
        /// </summary>
        private static void ClearStaleNetworkCache()
        {
            // Every cached instantiation not flagged to persist across scene resets.
            // This is the event PhotonNetwork.DestroyNonPersistent raises.
            var nonPersistent = new Hashtable { { (byte)9, false } };
            PhotonNetwork.RaiseEventInternal(0, nonPersistent, new RaiseEventOptions
            {
                CachingOption = EventCaching.RemoveFromRoomCache,
                Receivers = ReceiverGroup.MasterClient,
            }, SendOptions.SendReliable);

            // Level and death state: only the newest one should reach a joiner.
            PhotonView runView = RunManager.instance.runManagerPUN ? RunManager.instance.runManagerPUN.photonView : null;
            if (runView)
            {
                PhotonNetwork.RemoveBufferedRPCs(runView.ViewID, "UpdateLevelRPC");
                PhotonNetwork.RemoveBufferedRPCs(runView.ViewID, "AllPlayersDeadRPC");
            }

            // Buffered RPCs on this level's views. View IDs are reused by the next
            // level, so these would otherwise land on the wrong objects.
            foreach (PhotonView view in Object.FindObjectsByType<PhotonView>(FindObjectsSortMode.None))
            {
                if (!view || view.ViewID == 0 || view == runView) continue;
                if (view.gameObject.scene.buildIndex == -1) continue; // DontDestroyOnLoad
                if (view.isRuntimeInstantiated && view.PersistAcrossSceneReset) continue;
                PhotonNetwork.RemoveBufferedRPCs(view.ViewID);
            }
        }

        // ---- Late joiner stats -------------------------------------------------

        private static LevelGenerator trackedLevel;
        private static readonly HashSet<string> knownPlayers = new HashSet<string>();

        /// <summary>Detect players who appear after the current level finished loading.</summary>
        internal static void TrackJoiners(MonoBehaviour runner)
        {
            if (!Host.IsMultiplayerHost)
            {
                trackedLevel = null;
                return;
            }
            LevelGenerator generator = LevelGenerator.Instance;
            if (!generator || !generator.Generated || SemiFunc.MenuLevel())
            {
                return;
            }

            if (trackedLevel != generator)
            {
                trackedLevel = generator;
                knownPlayers.Clear();
                foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
                {
                    if (player && !string.IsNullOrEmpty(player.steamID)) knownPlayers.Add(player.steamID);
                }
                return;
            }

            foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
            {
                if (player && !string.IsNullOrEmpty(player.steamID) && knownPlayers.Add(player.steamID))
                {
                    Plugin.Log.LogInfo($"Late join: {player.playerName} joined mid-run.");
                    runner.StartCoroutine(WelcomeJoiner(player.steamID, generator));
                }
            }
        }

        private static IEnumerator WelcomeJoiner(string steamID, LevelGenerator level)
        {
            // Vanilla only sends run stats (upgrades, items, money) on level change.
            yield return new WaitForSeconds(2f);
            if (!StillHere(steamID, level)) yield break;
            UpgradeSync.SuppressEqualize = true;
            try
            {
                PunManager.instance.SyncAllDictionaries();
            }
            finally
            {
                UpgradeSync.SuppressEqualize = false;
            }

            // Then give team upgrades as live upgrades, once the joiner's own
            // player has finished reading its stored stats at spawn.
            yield return new WaitForSeconds(8f);
            if (!StillHere(steamID, level)) yield break;
            if (UpgradeSync.Active && Cfg.SharedUpgradesLateJoiners.Value)
            {
                UpgradeSync.TopUp(steamID);
            }
        }

        private static bool StillHere(string steamID, LevelGenerator level)
        {
            return Host.IsMultiplayerHost && LevelGenerator.Instance == level && level
                && SemiFunc.PlayerGetList().Any(p => p && p.steamID == steamID);
        }
    }

    /// <summary>
    /// When a late avatar shows up, vanilla calls PlayerSpawn, which moves every
    /// player to a spawn point. Only place the players who have not spawned yet.
    /// </summary>
    [HarmonyPatch(typeof(LevelGenerator), nameof(LevelGenerator.PlayerSpawn))]
    internal static class LateJoinSpawnPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(LevelGenerator __instance)
        {
            if (!LateJoin.AnyEnabled || !Host.IsMultiplayerHost || !__instance.Generated || SemiFunc.MenuLevel())
            {
                return true;
            }
            List<PlayerAvatar> players = GameDirector.instance.PlayerList;
            if (!players.Any(p => p && p.spawned))
            {
                return true; // Normal start of a level.
            }

            List<SpawnPoint> points = Object.FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None).Where(s => s && !s.debug).ToList();
            if (points.Count == 0)
            {
                points = Object.FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None).ToList();
            }

            foreach (PlayerAvatar player in players)
            {
                if (!player || player.spawned) continue;
                if (points.Count > 0)
                {
                    Transform point = points[UnityEngine.Random.Range(0, points.Count)].transform;
                    player.Spawn(point.position, point.rotation);
                }
                if (!player.playerDeathHead)
                {
                    GameObject head = PhotonNetwork.Instantiate(__instance.PlayerDeathHeadPrefab.name, AssetManager.instance.physDisabledPosition, Quaternion.identity, 0);
                    PlayerDeathHead deathHead = head.GetComponent<PlayerDeathHead>();
                    deathHead.playerAvatar = player;
                    player.playerDeathHead = deathHead;
                }
                if (!player.tumble)
                {
                    GameObject tumbleObject = PhotonNetwork.Instantiate(__instance.PlayerTumblePrefab.name, AssetManager.instance.physDisabledPosition, Quaternion.identity, 0);
                    PlayerTumble tumble = tumbleObject.GetComponent<PlayerTumble>();
                    tumble.playerAvatar = player;
                    player.tumble = tumble;
                }
                Plugin.Log.LogInfo($"Late join: spawned {player.playerName}.");
            }
            return false;
        }
    }
}
