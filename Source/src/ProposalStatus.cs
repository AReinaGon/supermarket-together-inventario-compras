using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public sealed class ProposalStatus
    {
        public bool CanAdd;
        public string Button = "";
        public string Explanation = "";
        public static ProposalStatus From(IEnumerable<PlanRow> input, bool busy, OrderMode mode)
        {
            var rows = input.ToList();
            int boxes = rows.Sum(r => r.Boxes);
            if (busy) return new ProposalStatus { Button = "Añadiendo al pedido…", Explanation = "Preparando la lista; espera a que termine." };
            if (boxes > 0) return new ProposalStatus { CanAdd = true, Button = "Añadir " + boxes + " cajas al pedido", Explanation = "Propuesta recalculada con el stock y el pedido actual. Puedes revisarla en Productos." };
            if (rows.Sum(r => (long)r.Product.CartBoxes) >= 1000) return new ProposalStatus { Button = "La lista ya tiene 1.000 cajas", Explanation = "Revisa y compra la lista actual antes de preparar más." };
            if (rows.Any(r => r.Triggered) && rows.Where(r => r.Triggered).All(r => r.RequestedBoxes == 0))
                return new ProposalStatus { Button = "Máximo por producto en la lista", Explanation = "Ya has preparado el máximo de cajas por producto. Puedes comprar la lista o ajustar ese límite." };
            if (rows.Any(r => r.Triggered)) return new ProposalStatus { Button = "Sin presupuesto disponible", Explanation = "Hay productos por comprar, pero no cabe una caja más en el presupuesto o la reserva configurados." };
            if (rows.Any(r => r.Product.CartBoxes > 0)) return new ProposalStatus { Button = "Ya cubierto por la lista", Explanation = "Las cajas añadidas ya cuentan. Compra o edita la lista en Productos; se recalcula automáticamente." };
            if (rows.Any(r => r.Product.IncomingUnits > 0)) return new ProposalStatus { Button = "Mercancía pendiente de llegar", Explanation = "Los pedidos pagados ya cubren lo necesario. Se recalcula al vender o cambiar las reglas." };
            if (mode == OrderMode.Thresholds && rows.Any(r => r.Tracked && r.Product.Unlocked && r.TargetUnits > 0))
                return new ProposalStatus { Button = "Stock por encima del mínimo", Explanation = "El mínimo activa la compra; el objetivo indica hasta dónde reponer. No se compra de nuevo hasta bajar del mínimo." };
            if (mode == OrderMode.FillShelves && rows.Any(r => r.Tracked && r.Product.ShelfCapacity > 0))
                return new ProposalStatus { Button = "Hay stock para llenar estantes", Explanation = "Se descuenta también lo que hay en almacén, cajas y manos de empleados. No necesitas comprar esas unidades otra vez." };
            return new ProposalStatus { Button = "Sin propuesta: revisa los datos", Explanation = "Revisa el detalle: faltan ventas válidas, etiquetas o productos incluidos. Puedes usar unidades, cajas o Llenar estantes." };
        }
    }
}
