using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace REPOTweaks
{
    /// <summary>
    /// 7. Host-only chat commands for trying features out, registered with the
    /// game's own chat command system. Off unless enabled in the config.
    /// </summary>
    [HarmonyPatch(typeof(DebugCommandHandler), "Start")]
    internal static class TestCommands
    {
        [HarmonyPostfix]
        private static void Postfix(DebugCommandHandler __instance)
        {
            try
            {
                __instance.Register(new DebugCommandHandler.ChatCommand(
                    "tweaks",
                    "REPOTweaks test commands: destroyvaluables [percent], haul",
                    (_, args) => Run(__instance, args),
                    (_, _, args) => args.Length <= 1
                        ? new[] { "destroyvaluables", "haul" }.Where(s => args.Length == 0 || s.StartsWith(args[0])).ToList()
                        : new System.Collections.Generic.List<string>(),
                    () => Cfg.TestCommands.Value && Host.IsAuthority && __instance.IsInGame(),
                    debugOnly: false));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not register test commands: {e.Message}");
            }
        }

        private static void Run(DebugCommandHandler handler, string[] args)
        {
            string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            switch (sub)
            {
                case "destroyvaluables":
                    DestroyValuables(handler, args);
                    break;
                case "haul":
                    ShowHaul(handler);
                    break;
                default:
                    ValuableSafetyNet.ShowHost("/tweaks destroyvaluables [percent] | /tweaks haul");
                    handler.CommandFailedEffect();
                    break;
            }
        }

        private static void DestroyValuables(DebugCommandHandler handler, string[] args)
        {
            if (!SemiFunc.RunIsLevel())
            {
                ValuableSafetyNet.ShowHost("ONLY DURING A MISSION");
                handler.CommandFailedEffect();
                return;
            }

            float percent = 100f;
            if (args.Length > 1 && !float.TryParse(args[1].TrimEnd('%'), out percent))
            {
                ValuableSafetyNet.ShowHost("USAGE: /tweaks destroyvaluables [percent]");
                handler.CommandFailedEffect();
                return;
            }
            percent = Mathf.Clamp(percent, 0f, 100f);

            var valuables = Object.FindObjectsByType<ValuableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(v => v && (!v.physGrabObject || !v.physGrabObject.dead))
                .OrderBy(_ => UnityEngine.Random.value)
                .ToList();
            int count = Mathf.RoundToInt(valuables.Count * percent / 100f);
            float value = 0f;
            int destroyed = 0;
            foreach (ValuableObject valuable in valuables.Take(count))
            {
                PhysGrabObjectImpactDetector detector = valuable.GetComponent<PhysGrabObjectImpactDetector>();
                if (!detector) continue;
                value += valuable.dollarValueCurrent;
                detector.DestroyObject(effects: true, forced: true);
                destroyed++;
            }

            Plugin.Log.LogInfo($"Test command: destroyed {destroyed} valuables worth ${value:0}.");
            ValuableSafetyNet.ShowHost($"DESTROYED {destroyed} VALUABLES (${value:N0})");
            handler.CommandSuccessEffect();
        }

        private static void ShowHaul(DebugCommandHandler handler)
        {
            if (!ValuableSafetyNet.TryGetHaul(out float needed, out float available))
            {
                ValuableSafetyNet.ShowHost("NO MISSION HAUL TO COUNT");
                handler.CommandFailedEffect();
                return;
            }
            string verdict = available >= needed ? "ENOUGH" : "SHORT";
            ValuableSafetyNet.ShowHost($"LEFT ${available:N0} / NEEDED ${Mathf.Max(0f, needed):N0} - {verdict}");
            Plugin.Log.LogInfo($"Test command: ${available:0} of valuables left, ${needed:0} still needed.");
            handler.CommandSuccessEffect();
        }
    }
}
