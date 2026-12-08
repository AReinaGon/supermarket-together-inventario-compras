using System;
using System.Globalization;

namespace InventarioCompras
{
    public static class InventoryPresentation
    {
        private static readonly CultureInfo ES = CultureInfo.GetCultureInfo("es-ES");
        public static string Number(double n) => n.ToString("0.#", ES);
        public static string Coverage(ProductStock p) => p.HistoryDays == 0 ? "Sin historial" : p.AverageSold <= 0 ? "Sin ventas" : Number(p.Stock / p.AverageSold) + " días";
        public static string Arrival(ProductStock p) => p.IncomingUnits == 0 && p.CartBoxes == 0 ? "—" :
            p.IncomingUnits + " u. / " + p.CartBoxes + " cajas";
        public static string Purchase(PlanRow row) => row.Boxes > 0 ? row.Boxes + (row.Boxes == 1 ? " caja" : " cajas") :
            row.Triggered ? row.RequestedBoxes == 0 ? "Máximo en lista" : row.Reason.Contains("1.000") ? "Lista completa" : "Sin presupuesto" : !row.Tracked ? "No incluido" : row.Product.HistoryDays == 0 && row.TargetUnits == 0 ? "Ver detalle" : "Cubierto";
        public static double Available(Settings settings, double funds, double cart) => Math.Max(0, Math.Min(
            funds - settings.CashReserve - cart, settings.OrderBudget > 0 ? settings.OrderBudget - cart : double.MaxValue));
        public static string Rule(Settings settings) => settings.OrderMode == OrderMode.FillShelves ? "Cubrir los estantes asignados" :
            "Avisar bajo " + Number(settings.Minimum) + " · reponer hasta " + Number(settings.Target) + " " + (settings.Unit == RuleUnit.Days ? "días" : settings.Unit == RuleUnit.Boxes ? "cajas" : "unidades");
    }
}
