using Mirror;

namespace InventarioCompras
{
    public struct SmokeBreakRequest : NetworkMessage
    {
        public byte Action; // hello, start, stop
        public int Sequence;
        public string Session;
    }
    public struct SmokeBreakReply : NetworkMessage
    {
        public byte Kind; // hello, start, stop, denied
        public int Sequence;
        public uint Player;
        public double StartedAt;
        public SmokeBreakReason Reason;
        public string Session;
    }
    internal static class SmokeBreakMessages
    {
        internal static void Register()
        {
            Writer<SmokeBreakRequest>.write = (w,m) => { w.WriteByte(m.Action); w.WriteInt(m.Sequence); w.WriteString(m.Session ?? ""); };
            Reader<SmokeBreakRequest>.read = r => new SmokeBreakRequest { Action=r.ReadByte(), Sequence=r.ReadInt(), Session=r.ReadString() };
            Writer<SmokeBreakReply>.write = (w,m) => { w.WriteByte(m.Kind); w.WriteInt(m.Sequence); w.WriteUInt(m.Player); w.WriteDouble(m.StartedAt); w.WriteByte((byte)m.Reason); w.WriteString(m.Session ?? ""); };
            Reader<SmokeBreakReply>.read = r => new SmokeBreakReply { Kind=r.ReadByte(), Sequence=r.ReadInt(), Player=r.ReadUInt(), StartedAt=r.ReadDouble(), Reason=(SmokeBreakReason)r.ReadByte(), Session=r.ReadString() };
        }
    }
}
