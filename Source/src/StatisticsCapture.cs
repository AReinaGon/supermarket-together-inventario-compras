using System.Collections.Generic;
using HarmonyLib;
using Mirror;

namespace InventarioCompras
{
    [HarmonyPatch(typeof(StatisticsManager), "ClearTodaysValues")]
    internal static class StatisticsCapture
    {
        // The game clears these indexed lists at day end. Empty lists make subsequent
        // product-index increments impossible until another load initializes them.
        // Pad zero entries after reset, preserving every existing count and the native save path.
        [HarmonyPostfix]
        private static void AfterDailyReset() => EnsureCounters();

        internal static void EnsureCounters()
        {
            if (!NetworkServer.active || !StatisticsManager.Instance || !ProductListing.Instance || ProductListing.Instance.productsData == null) return;
            int count = ProductListing.Instance.productsData.Length;
            var stats = StatisticsManager.Instance;
            Pad(stats.productsSold, count);
            Pad(stats.revenuePerProductSold, count);
            Pad(stats.productsAcquired, count);
            Pad(stats.costPerProductAcquired, count);
        }
        private static void Pad(List<int> list, int count)
        {
            if (list == null) return;
            while (list.Count < count) list.Add(0);
        }
    }
}
