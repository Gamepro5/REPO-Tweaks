using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace REPOTweaks
{
    /// <summary>
    /// 5. Make sure a mission can always be finished.
    ///
    /// Every extraction point asks for haulGoal / extractionPoints, and money
    /// left over from one point carries to the next. If the valuables still in the
    /// level are worth less than what the remaining points need, new valuables are
    /// spawned at random valuable spots, away from players, worth just the
    /// shortfall (plus a small configurable margin).
    ///
    /// Vanilla has a narrower version of this that only covers the extraction
    /// point currently open; this one looks at the whole mission.
    /// </summary>
    internal static class ValuableSafetyNet
    {
        private static float nextCheck;
        private static float cooldownUntil;
        private static int shortStreak;
        private static bool loggedShortThisLevel;
        private static LevelGenerator trackedLevel;

        internal static void Tick()
        {
            if (!Cfg.ValuableSafetyNet.Value || !Host.IsAuthority || Time.time < nextCheck)
            {
                return;
            }
            nextCheck = Time.time + Cfg.ValuableSafetyNetInterval.Value;

            try
            {
                Check();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Valuable safety net failed: {e}");
            }
        }

        /// <summary>
        /// The haul the remaining extraction points still need, and the value of
        /// everything left in the level. False when not on a mission that has
        /// finished loading.
        /// </summary>
        internal static bool TryGetHaul(out float needed, out float available)
        {
            needed = 0f;
            available = 0f;
            if (!SemiFunc.RunIsLevel()) return false;

            LevelGenerator generator = LevelGenerator.Instance;
            RoundDirector round = RoundDirector.instance;
            ValuableDirector valuables = ValuableDirector.instance;
            if (!generator || !generator.Generated || !round || !valuables || !valuables.setupComplete) return false;
            if (!round.extractionPointsFetched || round.haulGoal <= 0 || round.extractionPoints <= 0) return false;

            int remainingPoints = round.extractionPoints - round.extractionPointsCompleted;
            if (remainingPoints <= 0) return false;

            needed = remainingPoints * (round.haulGoal / round.extractionPoints) - round.extractionPointSurplus;
            available = CountAvailable();
            return true;
        }

        private static void Check()
        {
            if (!SemiFunc.RunIsLevel()) return;

            LevelGenerator generator = LevelGenerator.Instance;
            RoundDirector round = RoundDirector.instance;
            if (!generator || !generator.Generated || !round) return;
            // GameDirector's state is per machine: it is Death while the host is
            // dead and spectating, and the mission goes on for everyone else.
            GameDirector.gameState state = GameDirector.instance ? GameDirector.instance.currentState : GameDirector.gameState.Load;
            if (state != GameDirector.gameState.Main && state != GameDirector.gameState.Death) return;
            if (RunManager.instance.allPlayersDead) return;

            if (trackedLevel != generator)
            {
                trackedLevel = generator;
                shortStreak = 0;
                loggedShortThisLevel = false;
                // Let the level settle before the first count.
                cooldownUntil = Time.time + 15f;
            }
            if (Time.time < cooldownUntil) return;

            // While money is being counted, extracted or paid out the numbers move
            // in steps; only judge the level while it is at rest.
            ExtractionPoint current = round.extractionPointCurrent;
            if (current && current.currentState != ExtractionPoint.State.Active)
            {
                shortStreak = 0;
                return;
            }

            if (!TryGetHaul(out float needed, out float available)) return;
            if (available >= needed)
            {
                shortStreak = 0;
                return;
            }

            if (!loggedShortThisLevel)
            {
                loggedShortThisLevel = true;
                Plugin.Log.LogInfo($"Valuable safety net: ${available:0} left but ${needed:0} still needed; topping up if it stays short.");
            }

            // Ask twice in a row before acting, to step over one-frame blips.
            if (++shortStreak < 2) return;
            shortStreak = 0;

            float shortfall = needed - available;
            float target = shortfall * (1f + Cfg.ValuableSafetyNetMargin.Value / 100f);
            float spawned = Spawn(ValuableDirector.instance, target);
            cooldownUntil = Time.time + 15f;

            Plugin.Log.LogInfo($"Valuable safety net: ${available:0} left but ${needed:0} still needed; spawned ${spawned:0} of valuables.");
            if (spawned > 0f)
            {
                // Shown on the host's screen only.
                ShowHost($"EXTRA VALUABLES SPAWNED: ${spawned:N0}");
            }
        }

        internal static void ShowHost(string message)
        {
            try
            {
                SemiFunc.UIFocusText(message, Color.white, new Color(0.95f, 0.7f, 0.15f), 4f);
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Could not show on-screen message: {e.Message}");
            }
        }

        private static float CountAvailable()
        {
            float total = 0f;
            foreach (ValuableObject valuable in Object.FindObjectsByType<ValuableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (valuable && (!valuable.physGrabObject || !valuable.physGrabObject.dead))
                {
                    total += valuable.dollarValueCurrent;
                }
            }
            foreach (ItemValuableBox box in Object.FindObjectsByType<ItemValuableBox>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (box) total += box.CurrentValue;
            }
            return total;
        }

        private static float Spawn(ValuableDirector director, float target)
        {
            List<ValuableVolume> volumes = Object.FindObjectsByType<ValuableVolume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(v => v && v.VolumeType <= ValuableVolume.Type.Big)
                .OrderBy(_ => UnityEngine.Random.value)
                .ToList();

            int maxItems = Cfg.ValuableSafetyNetMaxItems.Value;
            int count = 0;
            float left = target;

            // Prefer spots well away from everyone, as vanilla does; relax if the
            // level is small or crowded.
            foreach (float minPlayerDistance in new[] { 20f, 8f, 0f })
            {
                for (int i = 0; i < volumes.Count && left > 0f && count < maxItems; i++)
                {
                    ValuableVolume volume = volumes[i];
                    if (!volume || NearPlayer(volume.transform.position, minPlayerDistance)) continue;
                    if (volume.OverlapBoxCheck(SemiFunc.LayerMaskGetPhysGrabObject()).Length != 0) continue;

                    PrefabRef prefab = PickValuable(director, volume.VolumeType);
                    if (prefab == null) continue;

                    ValuableObject spawned = director.SpawnValuable(prefab, volume);
                    if (!spawned) continue;
                    volumes[i] = null;
                    count++;

                    // Keep the item's own price unless that overshoots; the last
                    // item allowed carries whatever is left.
                    float value = count >= maxItems ? left : Mathf.Min(spawned.dollarValueCurrent, left);
                    value = Mathf.Max(100f, Mathf.Ceil(value / 100f) * 100f);
                    spawned.dollarValueOriginal = value;
                    spawned.dollarValueCurrent = value;
                    left -= value;
                }
                if (left <= 0f || count >= maxItems) break;
            }

            if (left > 0f)
            {
                Plugin.Log.LogWarning($"Valuable safety net: found no free spot for the last ${left:0}; will try again.");
            }
            return target - Mathf.Max(0f, left);
        }

        private static PrefabRef PickValuable(ValuableDirector director, ValuableVolume.Type type)
        {
            List<PrefabRef> list = type switch
            {
                ValuableVolume.Type.Tiny => director.tinyValuables,
                ValuableVolume.Type.Small => director.smallValuables,
                ValuableVolume.Type.Medium => director.mediumValuables,
                ValuableVolume.Type.Big => director.bigValuables,
                _ => null,
            };
            if (list == null || list.Count == 0) return null;
            return list[UnityEngine.Random.Range(0, list.Count)];
        }

        private static bool NearPlayer(Vector3 position, float distance)
        {
            if (distance <= 0f) return false;
            foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
            {
                // A dead player's avatar stays where they died; nobody is there to see a spawn.
                if (player && !player.isDisabled && Vector3.Distance(player.transform.position, position) < distance) return true;
            }
            return false;
        }
    }
}
