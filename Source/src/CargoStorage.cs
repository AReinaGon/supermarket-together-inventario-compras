using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public sealed class CargoStorageSlot
    {
        public int Container, Index, Product, Units;
        public bool Occupied;
    }
    public static class CargoStorage
    {
        // Empty cardboard is still a physical box. Never overwrite it or a
        // differently labelled row, even when its product count happens to be zero.
        public static CargoStorageSlot Destination(CargoBox box, IEnumerable<CargoStorageSlot> slots) => slots
            .Where(s => !s.Occupied && s.Units < 0 && (s.Product == box.Product || s.Product == -1))
            .OrderBy(s => s.Product == box.Product ? 0 : 1).FirstOrDefault();
        public static bool MultipleAllowed(int role) => role == 3;
    }
}
