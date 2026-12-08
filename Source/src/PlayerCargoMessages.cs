using System;
using Mirror;

namespace InventarioCompras
{
    public struct CargoRequest : NetworkMessage
    {
        public byte Action; // 0 hello, 1 store, 2 FIFO indexed swap, 3 confirm, 4 frozen snapshot, 5 collect, 6 select fixed slot
        public int Sequence, Revision, Equipped, Product, Units, Epoch;
        public uint BoxNetId;
        public int Slot;
    }
    public struct CargoReply : NetworkMessage
    {
        public byte Kind; // 1 state, 2 freeze for save, 3 resume after save, 4 hand confirmed
        public int Sequence, Revision, Equipped, Product, Units, Epoch;
        public bool HandChanged;
        public int[] Products, Quantities;
        public int ActiveSlot;
        public int[] Slots;
        public string Message;
    }
    internal static class PlayerCargoMessages
    {
        internal static void Register()
        {
            Writer<CargoRequest>.write = (w, m) => { w.WriteByte(m.Action); w.WriteInt(m.Sequence); w.WriteInt(m.Revision); w.WriteInt(m.Equipped); w.WriteInt(m.Product); w.WriteInt(m.Units); w.WriteInt(m.Epoch); w.WriteUInt(m.BoxNetId); w.WriteInt(m.Slot); };
            Reader<CargoRequest>.read = r => new CargoRequest { Action = r.ReadByte(), Sequence = r.ReadInt(), Revision = r.ReadInt(), Equipped = r.ReadInt(), Product = r.ReadInt(), Units = r.ReadInt(), Epoch = r.ReadInt(), BoxNetId = r.ReadUInt(), Slot = r.ReadInt() };
            Writer<CargoReply>.write = (w, m) => {
                w.WriteByte(m.Kind); w.WriteInt(m.Sequence); w.WriteInt(m.Revision); w.WriteInt(m.Equipped); w.WriteInt(m.Product); w.WriteInt(m.Units); w.WriteInt(m.Epoch); w.WriteBool(m.HandChanged);
                int count = m.Products?.Length ?? 0;
                ValidateSlots(m.ActiveSlot,m.Slots,count);
                if (count > 5 || count != (m.Quantities?.Length ?? 0)) throw new InvalidOperationException("Inventario de carga no válido.");
                w.WriteByte((byte)m.ActiveSlot); w.WriteByte((byte)count); for (int i = 0; i < count; i++) { w.WriteInt(m.Products[i]); w.WriteInt(m.Quantities[i]); w.WriteByte((byte)m.Slots[i]); }
                w.WriteString(m.Message ?? "");
            };
            Reader<CargoReply>.read = r => {
                var m = new CargoReply { Kind = r.ReadByte(), Sequence = r.ReadInt(), Revision = r.ReadInt(), Equipped = r.ReadInt(), Product = r.ReadInt(), Units = r.ReadInt(), Epoch = r.ReadInt(), HandChanged = r.ReadBool() };
                m.ActiveSlot=r.ReadByte(); int count = r.ReadByte(); if (count > 5) throw new InvalidOperationException("Carga recibida demasiado grande.");
                m.Products = new int[count]; m.Quantities = new int[count]; m.Slots=new int[count];
                for (int i = 0; i < count; i++) { m.Products[i] = r.ReadInt(); m.Quantities[i] = r.ReadInt(); m.Slots[i]=r.ReadByte(); }
                ValidateSlots(m.ActiveSlot,m.Slots,count);
                m.Message = r.ReadString(); return m;
            };
        }
        private static void ValidateSlots(int active,int[] slots,int count)
        {
            if(active<0 || active>=6 || count>5 || (slots?.Length??0)!=count) throw new InvalidOperationException("Huecos de carga no válidos.");
            int seen=1<<active;
            for(int i=0;i<count;i++)
            {
                int slot=slots[i];
                if(slot<0 || slot>=6 || (seen&(1<<slot))!=0) throw new InvalidOperationException("Hueco de carga repetido o no válido.");
                seen|=1<<slot;
            }
        }
    }
}
