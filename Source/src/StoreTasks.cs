using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public enum InventoryView { ToBuy, Restock, All }
    public enum RestockPriority { Empty, Low, Routine }

    public sealed class RestockTask
    {
        public ProductStock Product { get; internal set; }
        public long Units { get; internal set; }
        public double FillRatio { get; internal set; }
        public double? ShelfDays { get; internal set; }
        public RestockPriority Priority { get; internal set; }
        public string Reason => Priority == RestockPriority.Empty ? "Estante vacío" : ShelfDays.HasValue ?
            "En estantes: aprox. " + InventoryPresentation.Number(ShelfDays.Value) + " días" :
            "Estante al " + Math.Round(FillRatio * 100) + "%";
    }

    // Advice only. Paid deliveries, carts and carried boxes are not warehouse
    // inventory that the player can pick up; no simulation state is modified.
    public static class StoreTasks
    {
        public static RestockTask For(ProductStock product, int currentDay = 0)
        {
            if (product == null || product.Id < 0 || !product.Unlocked || product.ShelfCapacity <= 0) return null;
            long shelf = Math.Max(0, product.Shelf);
            long missing = Math.Max(0, product.ShelfCapacity - shelf);
            long units = Math.Min(missing, Math.Max(0, product.Storage));
            if (units == 0) return null;
            double? days = product.HistoryDays >= 3 && Settings.Finite(product.AverageSold) && product.AverageSold > 0 &&
                (currentDay <= 0 || (product.LastHistoryDay >= currentDay - 2 && product.LastHistoryDay < currentDay)) ?
                (double?)(shelf / product.AverageSold) : null;
            double ratio = (double)shelf / product.ShelfCapacity;
            return new RestockTask { Product = product, Units = units, FillRatio = ratio, ShelfDays = days,
                Priority = shelf == 0 ? RestockPriority.Empty : ratio <= .25 || (days.HasValue && days.Value < .5) ? RestockPriority.Low : RestockPriority.Routine };
        }

        public static List<RestockTask> Replenishment(IEnumerable<PlanRow> rows, int currentDay = 0) => rows
            .Select(row => For(row.Product, currentDay)).Where(task => task != null)
            .OrderBy(task => task.Priority).ThenBy(task => task.ShelfDays ?? double.MaxValue)
            .ThenBy(task => task.FillRatio).ThenBy(task => task.Product.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(task => task.Product.Id).ToList();
    }
}
