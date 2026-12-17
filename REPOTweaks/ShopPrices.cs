using HarmonyLib;
using UnityEngine;

namespace REPOTweaks
{
    /// <summary>
    /// 6. Configurable upgrade and health pack prices. Prices are rolled on the
    /// host and sent to clients by the game, so this is host-only as well.
    /// </summary>
    [HarmonyPatch(typeof(ShopManager), nameof(ShopManager.UpgradeValueGet))]
    internal static class UpgradePricePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(float _value, Item item, ref float __result)
        {
            if (!Cfg.ShopPrices.Value)
            {
                return true;
            }
            float value = _value;
            if (Cfg.UpgradePlayerCountDiscount.Value)
            {
                int players = Mathf.Min(6, GameDirector.instance.PlayerList.Count);
                value -= value * 0.1f * (players - 1);
            }
            value += value * Cfg.UpgradePriceIncreasePerPurchase.Value * StatsManager.instance.GetItemsUpgradesPurchased(item.name);
            value *= Cfg.UpgradeCostMultiplier.Value;
            __result = Mathf.Max(0f, Mathf.Ceil(value));
            return false;
        }
    }

    [HarmonyPatch(typeof(ShopManager), nameof(ShopManager.HealthPackValueGet))]
    internal static class HealthPackPricePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ref float __result)
        {
            if (Cfg.ShopPrices.Value)
            {
                __result = Mathf.Max(0f, Mathf.Ceil(__result * Cfg.HealthPackCostMultiplier.Value));
            }
        }
    }
}
