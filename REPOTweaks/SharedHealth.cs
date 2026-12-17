using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace REPOTweaks
{
    /// <summary>
    /// 1. Health packs heal the whole team.
    ///
    /// Replaces the host branch of <see cref="ItemHealthPack"/>.Update. Healing a
    /// remote player goes through PlayerHealth.HealOther, which the vanilla
    /// client accepts from the master client, so clients need no mod.
    /// </summary>
    [HarmonyPatch(typeof(ItemHealthPack), "Update")]
    internal static class SharedHealthPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ItemHealthPack __instance)
        {
            if (!Cfg.SharedHealth.Value || !Host.IsMultiplayerHost)
            {
                return true;
            }
            if (SemiFunc.RunIsShop() || RunManager.instance.levelIsShop)
            {
                return true;
            }
            ItemToggle toggle = __instance.itemToggle;
            if (!toggle || !toggle.toggleState || __instance.used)
            {
                // Nothing to decide this frame; vanilla just runs its light effect.
                return true;
            }

            __instance.LightLogic();

            PlayerAvatar user = SemiFunc.PlayerAvatarGetFromPhotonID(toggle.playerTogglePhotonID);
            if (!user)
            {
                return false;
            }

            var hurt = new List<PlayerAvatar>();
            foreach (PlayerAvatar player in SemiFunc.PlayerGetList())
            {
                if (player && !player.isDisabled && player.playerHealth
                    && player.playerHealth.health < player.playerHealth.maxHealth)
                {
                    hurt.Add(player);
                }
            }

            if (hurt.Count == 0)
            {
                // Same as vanilla's "you are already at full health" rejection,
                // but only when the whole team is full.
                __instance.photonView.RPC("RejectRPC", RpcTarget.All);
                toggle.ToggleItem(toggle: false);
                Rigidbody rb = __instance.physGrabObject.rb;
                rb.AddForce(Vector3.up * 2f, ForceMode.Impulse);
                rb.AddTorque(-__instance.physGrabObject.transform.right * 0.05f, ForceMode.Impulse);
                return false;
            }

            int amount = __instance.healAmount;
            if (Cfg.SharedHealthMode.Value == HealShareMode.Split)
            {
                amount = Mathf.Max(1, Mathf.CeilToInt(amount / (float)hurt.Count));
            }
            foreach (PlayerAvatar player in hurt)
            {
                player.playerHealth.HealOther(amount, effect: true);
            }

            StatsManager.instance.ItemRemove(__instance.itemAttributes.instanceName);
            __instance.photonView.RPC("UsedRPC", RpcTarget.All);
            toggle.ToggleDisable(_disable: true);
            return false;
        }
    }
}
