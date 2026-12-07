using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Mirror;
using Newtonsoft.Json;

namespace InventarioCompras
{
    public sealed class CartLine { public int Product; public float Price; }
    public sealed class BoardSnapshot
    {
        public string Session, StoreName, HistoryWarning;
        public int Serial, SettingsRevision, CartRevision, Day;
        public double Funds, CartCost;
        public bool Busy, CanManage;
        public Settings Settings;
        public ProductStock[] Products;
        public CartLine[] Cart;
    }
    public sealed class BoardCommand
    {
        public byte Action; // 0 subscribe, 1 suggest, 2 settings, 3 add product, 4 remove line, 5 clear cart, 6 buy
        public int Sequence, SettingsRevision, CartRevision, Product, Index;
        public string Session;
        public Settings Settings;
    }
    public sealed class BoardResult { public int Sequence; public string Message; public BoardSnapshot Snapshot; }
    public struct BoardRequestFrame : NetworkMessage { public int Transfer, Part, Count; public byte[] Data; }
    public struct BoardReplyFrame : NetworkMessage { public int Transfer, Part, Count; public byte[] Data; }

    public sealed class BoardVersions
    {
        public readonly string Session = Guid.NewGuid().ToString("N");
        public int SettingsRevision { get; private set; }
        public int CartRevision { get; private set; }
        public void SettingsChanged() => SettingsRevision++;
        public void CartChanged() => CartRevision++;
        public string Validate(BoardCommand command)
        {
            if (command.Session != Session) return "Has cambiado de partida. Espera a recibir la pizarra actual.";
            if (command.Action == 2 && command.SettingsRevision != SettingsRevision) return "Los ajustes han cambiado en el otro PC. Vuelve a abrirlos antes de guardar.";
            if ((command.Action == 4 || command.Action == 5 || command.Action == 6) && command.CartRevision != CartRevision)
                return "La lista de pedidos ha cambiado. Revísala antes de continuar.";
            return null;
        }
    }

    public static class BoardWire
    {
        public const int ChunkSize = 1024, MaximumParts = 512, MaximumJson = 2 * 1024 * 1024;
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings { MaxDepth = 24, TypeNameHandling = TypeNameHandling.None };
        public static byte[] Encode<T>(T value)
        {
            byte[] json = System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, JsonSettings));
            if (json.Length > MaximumJson) throw new InvalidDataException("La pizarra supera el tamaño permitido.");
            using (var output = new MemoryStream())
            {
                using (var zip = new GZipStream(output, CompressionLevel.Fastest, true)) zip.Write(json, 0, json.Length);
                if (output.Length > ChunkSize * MaximumParts) throw new InvalidDataException("Demasiados datos para sincronizar la pizarra.");
                return output.ToArray();
            }
        }
        public static T Decode<T>(byte[] value)
        {
            using (var input = new MemoryStream(value))
            using (var zip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[4096]; int count;
                while ((count = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + count > MaximumJson) throw new InvalidDataException("Pizarra recibida demasiado grande.");
                    output.Write(buffer, 0, count);
                }
                return JsonConvert.DeserializeObject<T>(System.Text.Encoding.UTF8.GetString(output.ToArray()), JsonSettings) ?? throw new InvalidDataException("Pizarra vacía.");
            }
        }
        public static IEnumerable<BoardReplyFrame> Split(int transfer, byte[] data)
        {
            int count = (data.Length + ChunkSize - 1) / ChunkSize;
            if (count < 1 || count > MaximumParts) throw new InvalidDataException("Número de fragmentos no válido.");
            for (int i = 0; i < count; i++) yield return new BoardReplyFrame { Transfer = transfer, Part = i, Count = count, Data = data.Skip(i * ChunkSize).Take(ChunkSize).ToArray() };
        }
        private static void Write(NetworkWriter w, int transfer, int part, int count, byte[] data)
        {
            if (count < 1 || count > MaximumParts || part < 0 || part >= count || data == null || data.Length < 1 || data.Length > ChunkSize) throw new InvalidDataException("Fragmento de pizarra no válido.");
            w.WriteInt(transfer); w.WriteUShort((ushort)part); w.WriteUShort((ushort)count); w.WriteUShort((ushort)data.Length); w.WriteBytes(data, 0, data.Length);
        }
        private static BoardReplyFrame Read(NetworkReader r)
        {
            int transfer = r.ReadInt(), part = r.ReadUShort(), count = r.ReadUShort(), size = r.ReadUShort();
            if (count < 1 || count > MaximumParts || part >= count || size < 1 || size > ChunkSize) throw new InvalidDataException("Fragmento recibido no válido.");
            return new BoardReplyFrame { Transfer = transfer, Part = part, Count = count, Data = r.ReadBytes(new byte[size], size) };
        }
        public static void Register()
        {
            Writer<BoardReplyFrame>.write = (w, m) => Write(w, m.Transfer, m.Part, m.Count, m.Data);
            Reader<BoardReplyFrame>.read = Read;
            Writer<BoardRequestFrame>.write = (w, m) => Write(w, m.Transfer, m.Part, m.Count, m.Data);
            Reader<BoardRequestFrame>.read = r => { var m = Read(r); return new BoardRequestFrame { Transfer = m.Transfer, Part = m.Part, Count = m.Count, Data = m.Data }; };
        }
    }

    public sealed class BoardAssembler
    {
        private sealed class Assembly { public byte[][] Parts; public int Received; public DateTime Started = DateTime.UtcNow; }
        private readonly Dictionary<int, Assembly> assemblies = new Dictionary<int, Assembly>();
        public byte[] Accept(int transfer, int part, int count, byte[] data)
        {
            if (count < 1 || count > BoardWire.MaximumParts || part < 0 || part >= count || data == null || data.Length < 1 || data.Length > BoardWire.ChunkSize) throw new InvalidDataException("Fragmento de pizarra no válido.");
            foreach (var old in assemblies.Where(p => (DateTime.UtcNow - p.Value.Started).TotalSeconds > 10).Select(p => p.Key).ToArray()) assemblies.Remove(old);
            if (!assemblies.TryGetValue(transfer, out var item))
            {
                if (assemblies.Count >= 4) throw new InvalidDataException("Demasiadas pizarras incompletas.");
                assemblies[transfer] = item = new Assembly { Parts = new byte[count][] };
            }
            if (item.Parts.Length != count) throw new InvalidDataException("Fragmentos incompatibles.");
            if (item.Parts[part] == null) { item.Parts[part] = data; item.Received++; }
            if (item.Received < count) return null;
            assemblies.Remove(transfer);
            return item.Parts.SelectMany(bytes => bytes).ToArray();
        }
    }
}
