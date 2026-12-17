using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace REPOTweaks
{
    /// <summary>
    /// 8. The team votes on the next mission's map.
    ///
    /// Voting is open while the team is in the shop and in the truck ride after
    /// it (and in the truck before a run's first mission). Players vote in normal
    /// chat ("vote 2" or "vote manor"); the host reads every player's chat because
    /// chat is an RPC sent to everyone. The ballot and the running tally are posted
    /// on the truck screen as the taxman, the same way the game posts its own
    /// truck-screen notices from the host, so players need no copy of the mod.
    ///
    /// When the game picks the next map (RunManager.SetRunLevel) the most-voted
    /// map replaces its random pick. Ties are broken at random; with no votes the
    /// game's own random pick stands.
    /// </summary>
    internal static class MapVote
    {
        private static List<Level> ballot;
        private static readonly Dictionary<string, Level> votes = new Dictionary<string, Level>();
        private static LevelGenerator ballotPostedIn;

        // Truck screen messages wait until the screen is not typing one of its
        // own pages, because the screen drops messages that arrive while it types.
        private static readonly Queue<string> screenQueue = new Queue<string>();
        private static float nextScreenPostAt;
        private static float tallyPostAt = -1f;

        private static bool Active => Cfg.MapVote.Value && Host.IsMultiplayerHost;

        private static bool WindowOpen
        {
            get
            {
                RunManager run = RunManager.instance;
                return run && !run.restarting && (SemiFunc.RunIsShop() || SemiFunc.RunIsLobby());
            }
        }

        // ---- Per-frame ----------------------------------------------------------

        internal static void Tick()
        {
            if (!Active || !WindowOpen)
            {
                Reset();
                return;
            }

            LevelGenerator generator = LevelGenerator.Instance;
            if (!generator || !generator.Generated)
            {
                return;
            }

            if (ballot == null)
            {
                ballot = BuildBallot();
            }
            if (ballot.Count < 2)
            {
                return; // Nothing to choose between.
            }

            if (ballotPostedIn != generator)
            {
                // Each truck has its own screen: post the ballot again in each one.
                ballotPostedIn = generator;
                screenQueue.Clear();
                nextScreenPostAt = Time.realtimeSinceStartup + 3f;
                screenQueue.Enqueue(BallotText());
                if (votes.Count > 0)
                {
                    screenQueue.Enqueue(TallyText());
                }
            }

            if (tallyPostAt > 0f && Time.realtimeSinceStartup >= tallyPostAt)
            {
                tallyPostAt = -1f;
                screenQueue.Enqueue(TallyText());
            }

            FlushScreen();
        }

        private static void FlushScreen()
        {
            if (screenQueue.Count == 0 || Time.realtimeSinceStartup < nextScreenPostAt)
            {
                return;
            }
            TruckScreenText screen = TruckScreenText.instance;
            if (!screen || screen.isTyping)
            {
                return;
            }
            try
            {
                screen.MessageSendCustom("", screenQueue.Dequeue(), 0);
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Map vote: could not post to the truck screen: {e.Message}");
            }
            nextScreenPostAt = Time.realtimeSinceStartup + 1.5f;
        }

        private static void Reset()
        {
            ballot = null;
            ballotPostedIn = null;
            votes.Clear();
            screenQueue.Clear();
            tallyPostAt = -1f;
        }

        // ---- Chat ---------------------------------------------------------------

        /// <summary>Called on the host for every chat message any player sends.</summary>
        internal static void OnChat(PlayerAvatar player, string message)
        {
            if (!Active || !WindowOpen || ballot == null || ballot.Count < 2 || !player || string.IsNullOrEmpty(player.steamID))
            {
                return;
            }

            string text = message.Trim().TrimStart('/', '!').Trim();
            if (!text.StartsWith("vote", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (text.Length > 4 && !char.IsWhiteSpace(text[4]))
            {
                return; // "voters", "voted", ...
            }
            string choice = text.Substring(4).Trim();

            if (choice.Length == 0)
            {
                screenQueue.Enqueue(BallotText());
                return;
            }

            if (choice.Equals("random", StringComparison.OrdinalIgnoreCase) || choice.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                if (votes.Remove(player.steamID))
                {
                    Plugin.Log.LogInfo($"Map vote: {player.playerName} withdrew their vote.");
                    ScheduleTally();
                }
                return;
            }

            Level level = Match(choice);
            if (!level)
            {
                Plugin.Log.LogInfo($"Map vote: {player.playerName} voted for '{choice}', which matches no map.");
                return;
            }
            votes[player.steamID] = level;
            Plugin.Log.LogInfo($"Map vote: {player.playerName} voted for {DisplayName(level)}.");
            ScheduleTally();
        }

        private static void ScheduleTally()
        {
            // A burst of votes becomes one tally on the screen.
            tallyPostAt = Time.realtimeSinceStartup + 2f;
        }

        private static Level Match(string choice)
        {
            if (int.TryParse(choice.TrimStart('#'), out int number))
            {
                return number >= 1 && number <= ballot.Count ? ballot[number - 1] : null;
            }
            string wanted = choice.ToLowerInvariant();
            Level exact = ballot.FirstOrDefault(l => DisplayName(l).ToLowerInvariant() == wanted);
            if (exact)
            {
                return exact;
            }
            List<Level> partial = ballot.Where(l => DisplayName(l).ToLowerInvariant().Contains(wanted)).ToList();
            return partial.Count == 1 ? partial[0] : null;
        }

        // ---- Picking the map ----------------------------------------------------

        /// <summary>Called on the host right after the game picked the next map at random.</summary>
        internal static void AfterSetRunLevel(RunManager run)
        {
            if (!Active || votes.Count == 0)
            {
                return;
            }

            // Only count players who are still here.
            var present = new HashSet<string>(SemiFunc.PlayerGetList().Where(p => p).Select(p => p.steamID));
            var counts = votes.Where(v => present.Contains(v.Key) && v.Value)
                .GroupBy(v => v.Value)
                .Select(g => new { Level = g.Key, Count = g.Count() })
                .ToList();
            if (counts.Count == 0)
            {
                return;
            }
            int top = counts.Max(c => c.Count);
            List<Level> leaders = counts.Where(c => c.Count == top).Select(c => c.Level).ToList();
            Level winner = leaders[UnityEngine.Random.Range(0, leaders.Count)];

            string tie = leaders.Count > 1 ? $" (tie broken at random between {string.Join(", ", leaders.Select(DisplayName))})" : "";
            Plugin.Log.LogInfo($"Map vote: next map is {DisplayName(winner)} with {top} vote(s){tie}.");
            run.levelCurrent = winner;
            Reset();
        }

        // ---- Text ---------------------------------------------------------------

        private static List<Level> BuildBallot()
        {
            List<Level> levels = RunManager.instance.levels;
            if (levels == null)
            {
                return new List<Level>();
            }
            return levels.Where(l => l).Distinct().ToList();
        }

        private static string BallotText()
        {
            var lines = new List<string> { "<b>VOTE FOR THE NEXT MAP!</b>", "Type in chat: <b>vote 1</b>, <b>vote 2</b>, ..." };
            for (int i = 0; i < ballot.Count; i++)
            {
                lines.Add($"<b>{i + 1}.</b> {DisplayName(ballot[i])}");
            }
            return string.Join("\n", lines);
        }

        private static string TallyText()
        {
            if (votes.Count == 0)
            {
                return "No map votes. The next map will be random.";
            }
            var lines = new List<string> { "<b>MAP VOTES:</b>" };
            foreach (var group in votes.Values.Where(l => l).GroupBy(l => l).OrderByDescending(g => g.Count()))
            {
                lines.Add($"{DisplayName(group.Key)}: <b>{group.Count()}</b>");
            }
            return string.Join("\n", lines);
        }

        internal static string DisplayName(Level level)
        {
            if (!level) return "?";
            string name = !string.IsNullOrWhiteSpace(level.NarrativeName) ? level.NarrativeName : level.name;
            if (name.StartsWith("Level - ", StringComparison.Ordinal))
            {
                name = name.Substring("Level - ".Length);
            }
            // The truck screen turns {...} into emoji.
            return name.Replace("{", "").Replace("}", "").Trim();
        }
    }

    /// <summary>Every player's chat message reaches the host as this RPC.</summary>
    [HarmonyPatch(typeof(PlayerAvatar), nameof(PlayerAvatar.ChatMessageSendRPC))]
    internal static class MapVoteChatPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PlayerAvatar __instance, string _message, PhotonMessageInfo _info)
        {
            if (!Host.IsMultiplayerHost || !__instance || string.IsNullOrEmpty(_message))
            {
                return;
            }
            // Same check the game makes: a player can only speak as themselves.
            if (__instance.photonView == null || _info.Sender != __instance.photonView.Owner)
            {
                return;
            }
            try
            {
                MapVote.OnChat(__instance, _message);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Map vote: reading a chat message failed: {e}");
            }
        }
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.SetRunLevel))]
    internal static class MapVoteSetRunLevelPatch
    {
        [HarmonyPostfix]
        private static void Postfix(RunManager __instance)
        {
            if (!Host.IsAuthority)
            {
                return;
            }
            try
            {
                MapVote.AfterSetRunLevel(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Map vote: picking the voted map failed: {e}");
            }
        }
    }
}
