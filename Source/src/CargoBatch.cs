using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public static class CargoState
    {
        // Native delivery copies a box into storage/the world, then clears the NPC on a later tick.
        // Its old numeric fields in these cleanup states are no longer owned inventory.
        public static bool ActiveBoxAlreadyPlaced(int role, int state) => (role == 3 && state == 5) || (role == 2 && state == 6);
        public static bool MustReleaseBeforeIdle(int role, int state, int batchRole, bool dismissed, bool riot) =>
            dismissed || riot || role != batchRole || role == 0 || ((role == 2 || role == 3) && (state == 0 || state == 10));
    }

    public sealed class CargoBox
    {
        public int Product;
        public int Units;
        public long Source;
        public CargoBox(int product, int units, long source) { Product = product; Units = units; Source = source; }
    }

    // Exactly one active box remains in the game's NPC fields. This queue contains only additional boxes.
    public sealed class CargoBatch
    {
        private readonly List<CargoBox> boxes = new List<CargoBox>();
        public int Role;
        public int Count => boxes.Count;
        public IEnumerable<CargoBox> Boxes => boxes;
        public CargoBox First => boxes.Count > 0 ? boxes[0] : null;
        public bool Add(CargoBox box, int totalCapacity)
        {
            if (box == null || box.Product < 0 || box.Units <= 0 || totalCapacity < 2 || Count >= totalCapacity - 1 || boxes.Any(b => b.Source == box.Source)) return false;
            boxes.Add(box); return true;
        }
        public void Remove(CargoBox box) => boxes.Remove(box);
        public void ReleaseExcess(int totalCapacity, Action<CargoBox> destination)
        {
            if (totalCapacity < 1) throw new ArgumentOutOfRangeException(nameof(totalCapacity));
            while (Count > totalCapacity - 1)
            {
                var box = boxes[boxes.Count - 1];
                destination(box); boxes.RemoveAt(boxes.Count - 1);
            }
        }
        public void ReplaceForRestore(IEnumerable<CargoBox> restored)
        {
            var next = restored.ToList();
            if (next.Count > 5 || next.Any(box => box == null || box.Product < 0 || box.Units <= 0)) throw new ArgumentException("Carga restaurada no válida.");
            boxes.Clear(); boxes.AddRange(next.Select((box, i) => new CargoBox(box.Product, box.Units, -i - 1)));
        }
        public long UnitsFor(int product) => boxes.Where(b => b.Product == product).Sum(b => (long)b.Units);
        public void TransferFirst(Action<CargoBox> destination)
        {
            var box = First;
            if (box == null) return;
            destination(box); // On failure the source remains available for recovery.
            boxes.Remove(box);
        }
    }
}
