using System;
using System.Collections.Generic;
using System.Linq;

namespace InventarioCompras
{
    public sealed class PlayerCargoInventory
    {
        private readonly List<CargoBox> boxes = new List<CargoBox>();
        public int Revision { get; private set; }
        public int Count => boxes.Count;
        public IEnumerable<CargoBox> Boxes => boxes;
        private static bool Valid(CargoBox box) => box != null && box.Product >= 0 && box.Units >= 0;
        public bool Store(CargoBox hand, int revision, Action removeSource = null)
        {
            if (revision != Revision || !Valid(hand) || boxes.Count >= 5) return false;
            removeSource?.Invoke();
            boxes.Add(new CargoBox(hand.Product, hand.Units, hand.Source)); Revision++; return true;
        }
        public bool Swap(CargoBox hand, int revision, out CargoBox next)
            => SwapAt(0, hand, revision, out next);
        public bool SwapAt(int index, CargoBox hand, int revision, out CargoBox next)
        {
            next = null;
            if (revision != Revision || index < 0 || index >= boxes.Count || (hand != null && !Valid(hand))) return false;
            next = boxes[index]; boxes.RemoveAt(index);
            if (hand != null) boxes.Add(new CargoBox(hand.Product, hand.Units, hand.Source));
            Revision++; return true;
        }
        // The physical source is removed only after capacity/revision validation. A failed
        // removal leaves the hand and every stored slot untouched.
        public bool Collect(CargoBox hand, CargoBox incoming, int revision, Action removeSource)
        {
            if (revision != Revision || !Valid(incoming) || (hand != null && (!Valid(hand) || boxes.Count >= 5))) return false;
            removeSource();
            if (hand != null) boxes.Add(new CargoBox(hand.Product, hand.Units, hand.Source));
            Revision++; return true;
        }
        public void TransferFirst(Action<CargoBox> destination)
        {
            if (boxes.Count == 0) return;
            var box = boxes[0]; destination(box); boxes.RemoveAt(0); Revision++;
        }
        public long UnitsFor(int product) => boxes.Where(b => b.Product == product).Sum(b => (long)b.Units);
    }
}
