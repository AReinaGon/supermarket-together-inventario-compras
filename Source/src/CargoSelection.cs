namespace InventarioCompras
{
    public static class CargoSelection
    {
        public static int WheelSlot(int active, int steps) => ((active + steps % 6) % 6 + 6) % 6;
        public static int Next(int[] products, int[] quantities, int preferredProduct, bool allowEmpty)
        {
            if (products == null || quantities == null || products.Length != quantities.Length) return -1;
            for (int i = 0; i < products.Length; i++) if (products[i] == preferredProduct && quantities[i] > 0) return i;
            for (int i = 0; i < products.Length; i++) if (quantities[i] > 0) return i;
            return allowEmpty && products.Length > 0 ? 0 : -1;
        }
    }
}
