using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public enum RuleUnit { Days, Units, Boxes }
    public enum Tracking { Automatic, Included, Excluded }
    public enum OrderMode { Thresholds, FillShelves }

    public sealed class ProductRule
    {
        public Tracking Tracking = Tracking.Automatic;
        public bool UseGlobal = true;
        public RuleUnit Unit = RuleUnit.Days;
        public double Minimum = 1;
        public double Target = 3;
    }

    public sealed class Settings
    {
        public int Schema = 1;
        public OrderMode OrderMode = OrderMode.Thresholds;
        public int LookbackDays = 7;
        public RuleUnit Unit = RuleUnit.Days;
        public double Minimum = 1;
        public double Target = 3;
        public int MaxBoxesPerProduct = 20;
        public double CashReserve = 0;
        public double OrderBudget = 0;
        public Dictionary<int, ProductRule> Rules = new Dictionary<int, ProductRule>();
        [Newtonsoft.Json.JsonIgnore] public int SharedEditRevision;

        public void Validate()
        {
            if (LookbackDays < 1 || LookbackDays > 30) throw new ArgumentException("El historial debe estar entre 1 y 30 días.");
            ValidateRule(Unit, Minimum, Target);
            if (!Enum.IsDefined(typeof(OrderMode), OrderMode)) throw new ArgumentException("Modo de pedido no válido.");
            if (MaxBoxesPerProduct < 1 || MaxBoxesPerProduct > 500) throw new ArgumentException("El límite debe estar entre 1 y 500 cajas por producto.");
            if (!Finite(CashReserve) || CashReserve < 0 || !Finite(OrderBudget) || OrderBudget < 0) throw new ArgumentException("El presupuesto y la reserva deben ser números positivos o cero.");
            if (Rules == null) Rules = new Dictionary<int, ProductRule>();
            foreach (var r in Rules.Values)
            {
                if (r == null || !Enum.IsDefined(typeof(Tracking), r.Tracking)) throw new ArgumentException("Regla de seguimiento no válida.");
                if (!r.UseGlobal) ValidateRule(r.Unit, r.Minimum, r.Target);
            }
        }

        public static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        public static void ValidateRule(RuleUnit unit, double min, double target)
        {
            if (!Enum.IsDefined(typeof(RuleUnit), unit) || !Finite(min) || !Finite(target) || min < 0 || target <= 0 || target < min || target > 1000000)
                throw new ArgumentException("Usa un mínimo ≥ 0 y un objetivo positivo, igual o mayor que el mínimo.");
        }
    }

    public sealed class ProductStock
    {
        public int Id;
        public string Name = "";
        public string Brand = "";
        public bool Unlocked;
        public bool Assortment;
        public int Shelf;
        public long ShelfCapacity;
        public long ShelfMissing => Math.Max(0, ShelfCapacity - Shelf);
        public int Storage;
        public int Loose;
        public int InVehicles;
        public int Carried;
        public int IncomingUnits;
        public int CartBoxes;
        public int UnitsPerBox;
        public double BoxPrice;
        public int SoldToday;
        public double AverageSold;
        public int HistoryDays;
        public int FirstHistoryDay;
        public int LastHistoryDay;
        public long Stock => (long)Shelf + Storage + Loose + InVehicles + Carried;
        public long Committed => Stock + IncomingUnits + (long)CartBoxes * UnitsPerBox;
    }

    public sealed class PlanRow
    {
        public ProductStock Product;
        public ProductRule Rule;
        public bool Tracked;
        public bool Triggered;
        public int RequestedBoxes;
        public int Boxes;
        public double Cost => Math.Round(Boxes * Product.BoxPrice, 2);
        public double? Coverage => Product.HistoryDays > 0 && Product.AverageSold > 0 ? (double?)(Product.Stock / Product.AverageSold) : null;
        public double? CommittedCoverage => Product.HistoryDays > 0 && Product.AverageSold > 0 ? (double?)(Product.Committed / Product.AverageSold) : null;
        public string Reason = "";
        public double MinimumUnits;
        public double TargetUnits;
    }

    public static class Planner
    {
        public static List<PlanRow> Calculate(IEnumerable<ProductStock> products, Settings settings, double funds, double existingCartCost)
        {
            settings.Validate();
            var rows = new List<PlanRow>();
            foreach (var p in products)
            {
                settings.Rules.TryGetValue(p.Id, out var saved);
                var rule = saved ?? new ProductRule();
                var row = new PlanRow { Product = p, Rule = rule };
                rows.Add(row);
                row.Tracked = rule.Tracking == Tracking.Included || (rule.Tracking == Tracking.Automatic && p.Assortment);
                if (!p.Unlocked) { row.Reason = "Producto bloqueado"; continue; }
                if (!row.Tracked) { row.Reason = rule.Tracking == Tracking.Excluded ? "Excluido" : "Sin etiquetas ni existencias"; continue; }
                if (p.UnitsPerBox <= 0 || !Settings.Finite(p.BoxPrice) || p.BoxPrice <= 0) { row.Reason = "Caja o precio no disponible"; continue; }
                double needed;
                if (settings.OrderMode == OrderMode.FillShelves)
                {
                    if (p.ShelfCapacity <= 0) { row.Reason = "Sin estantes asignados a este producto"; continue; }
                    row.MinimumUnits = row.TargetUnits = p.ShelfCapacity;
                    if (p.Committed >= p.ShelfCapacity)
                    {
                        row.Reason = p.ShelfMissing == 0 ? "Estantes llenos" : p.Stock >= p.ShelfCapacity ? "Hay existencias para reponer" : "Cubierto por mercancía pendiente o lista";
                        continue;
                    }
                    needed = p.ShelfCapacity - p.Committed;
                    row.Reason = "Falta mercancía para llenar los estantes";
                }
                else
                {
                var unit = rule.UseGlobal ? settings.Unit : rule.Unit;
                double min = rule.UseGlobal ? settings.Minimum : rule.Minimum;
                double target = rule.UseGlobal ? settings.Target : rule.Target;
                double multiplier = 1;
                if (unit == RuleUnit.Days)
                {
                    if (p.HistoryDays == 0) { row.Reason = "Sin historial: configura unidades o cajas"; continue; }
                    if (p.AverageSold <= 0) { row.Reason = "Sin ventas en los días observados"; continue; }
                    multiplier = p.AverageSold;
                }
                else if (unit == RuleUnit.Boxes) multiplier = p.UnitsPerBox;
                // The threshold is strictly below X; quantities already paid or in the cart count.
                row.MinimumUnits = min * multiplier;
                row.TargetUnits = target * multiplier;
                if (p.Committed >= row.MinimumUnits) { row.Reason = "Por encima del mínimo de compra"; continue; }
                needed = Math.Max(0, row.TargetUnits - p.Committed);
                row.Reason = "Bajo mínimo";
                }
                row.Triggered = true;
                int allowance = Math.Max(0, settings.MaxBoxesPerProduct - p.CartBoxes);
                row.RequestedBoxes = (int)Math.Min(allowance, Math.Ceiling(needed / p.UnitsPerBox - 1e-10));
                if (row.RequestedBoxes >= allowance && needed > allowance * (double)p.UnitsPerBox) row.Reason = "Límite de cajas en la lista";
            }

            double available = Math.Max(0, funds - settings.CashReserve - Math.Max(0, existingCartCost));
            if (settings.OrderBudget > 0) available = Math.Min(available, Math.Max(0, settings.OrderBudget - Math.Max(0, existingCartCost)));
            // Money is allocated in cents. One box per product per pass prevents a single SKU using the entire budget.
            long cents = (long)Math.Min(long.MaxValue / 2.0, Math.Floor(available * 100 + 1e-6));
            var candidates = rows.Where(r => r.RequestedBoxes > 0)
                .OrderBy(r => r.CommittedCoverage ?? (double)r.Product.Committed / Math.Max(1, r.Product.UnitsPerBox)).ThenBy(r => r.Product.Id).ToList();
            bool progress;
            int totalBoxes = (int)Math.Min(1000L, rows.Sum(r => (long)Math.Max(0, r.Product.CartBoxes)));
            do
            {
                progress = false;
                foreach (var row in candidates)
                {
                    if (row.Boxes >= row.RequestedBoxes || totalBoxes >= 1000) continue;
                    long price = (long)Math.Round(row.Product.BoxPrice * 100, MidpointRounding.AwayFromZero);
                    if (price <= 0 || cents < price) continue;
                    cents -= price;
                    row.Boxes++;
                    totalBoxes++;
                    progress = true;
                }
            } while (progress && totalBoxes < 1000);
            foreach (var row in candidates)
                if (row.Boxes < row.RequestedBoxes) row.Reason = totalBoxes >= 1000 ? "Límite de 1.000 cajas por propuesta" : "Presupuesto o reserva";
            return rows;
        }
    }
}
