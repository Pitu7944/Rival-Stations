using System;
using System.Globalization;
using HarmonyLib;

namespace RivalStations
{
    /// <summary>
    /// The entire Harmony surface of Rival Stations: ONE postfix.
    ///
    /// GetNormalCustomerCount() is vanilla's attractiveness→customer-count
    /// formula (Mathf.Clamp(0..6)). The server's tug-of-war allocation is
    /// stored in StationState ("traffic", 0..100) by the morning directive;
    /// this postfix scales the vanilla count toward that allocation.
    ///
    /// No directive → no scaling → 100% vanilla behavior.
    /// </summary>
    public static class Patches
    {
        [HarmonyPatch(typeof(StoreClientManager), "GetNormalCustomerCount")]
        [HarmonyPostfix]
        public static void AdjustCustomerCount(ref int __result)
        {
            int traffic = ReadTraffic();
            if (traffic < 0 || traffic == 100) return; // unset or neutral → vanilla

            // map traffic 0..100 onto a bonus/penalty band of ±2 customers,
            // then clamp into vanilla's own 0..6 bounds
            int delta = (traffic - 100) / 25;           // 100→0, 75→-1, 50→-2, 125→+1…
            int adjusted = __result + (delta > 0 ? Math.Min(2, delta) : Math.Max(-2, delta));
            __result = Math.Max(0, Math.Min(6, adjusted));
        }

        private static int ReadTraffic()
        {
            string raw = StationState.Get("traffic");
            int v;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : -1;
        }
    }
}
