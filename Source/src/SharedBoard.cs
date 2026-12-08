using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mirror;
using Steamworks;
using TMPro;
using UnityEngine;

namespace InventarioCompras
{
    public sealed class SharedBoard : MonoBehaviour
    {
        internal static SharedBoard Instance;
        internal static int InternalCartDepth;
        internal static bool Mirroring;
        private const string Capability = "InventarioComprasBoard", Protocol = "1:0.9.0"; // Compatible 0.9.x board schema.
        private Plugin plugin;
        private GameBridge bridge;
        private NetworkConnection connection;
        private bool registered, supported;
        private string activeStore;
        private int gameIdentity, serial, transfer, sequence;
        private BoardVersions versions = new BoardVersions();
        private BoardAssembler clientAssembly = new BoardAssembler();
        private BoardSnapshot snapshot;
        private float nextHandshake, nextPublish, lastPublish, lastSnapshot, retry;
        private BoardCommand pending;
        private int completed;
        private int mirroredRevision = -1;
        private string mirroredSession;
        private string completedMessage;
        private readonly Dictionary<int, Subscriber> subscribers = new Dictionary<int, Subscriber>();
        private sealed class Subscriber
        {
            public NetworkConnectionToClient Connection;
            public BoardAssembler Assembly = new BoardAssembler();
            public int LastSequence;
            public BoardResult Result;
        }
        private string status = "Conectando con la tienda del anfitrión…";
        private float nextSnapshotRequest;
        public bool VersionMismatch { get; private set; }
        public string VersionHint => "Versiones del mod incompatibles. Actualizad ambos a " + Plugin.ModVersion + " y reiniciad el juego.";
        public string Status { get => VersionMismatch?VersionHint:snapshot != null && Time.unscaledTime - lastSnapshot > 5 ? "Actualizando la conexión… Tus ajustes abiertos se conservan." : status; private set => status = value; }
        public int SettingsRevision => NetworkServer.active ? versions.SettingsRevision : snapshot?.SettingsRevision ?? 0;
        public bool CanManage => snapshot != null && snapshot.CanManage && Time.unscaledTime - lastSnapshot < 10;
        public bool RemoteBusy => pending != null || snapshot == null || snapshot.Busy || Time.unscaledTime - lastSnapshot >= 10;
        internal static bool RemoteLinked => Instance && !NetworkServer.active && NetworkClient.active && Instance.supported;

        public void Initialize(Plugin owner, GameBridge gameBridge) { Instance = this; plugin = owner; bridge = gameBridge; BoardWire.Register(); }
        private void Update()
        {
            if (bridge == null) return;
            if (NetworkServer.active && !registered)
            { BoardWire.Register(); NetworkServer.ReplaceHandler<BoardRequestFrame>(OnRequestFrame); registered = true; activeStore = null; }
            if (!NetworkServer.active && registered) { subscribers.Clear(); registered = false; activeStore = null; }
            if (!ReferenceEquals(connection, NetworkClient.connection))
            {
                connection = NetworkClient.connection; snapshot = null; pending = null; supported = false; VersionMismatch=false; mirroredSession = null; mirroredRevision = -1;
                clientAssembly = new BoardAssembler(); sequence = completed = 0;
                if (connection != null) { BoardWire.Register(); NetworkClient.ReplaceHandler<BoardReplyFrame>(OnReplyFrame); }
            }
            if (Time.unscaledTime >= nextHandshake)
            {
                nextHandshake = Time.unscaledTime + 1;
                supported = false;
                VersionMismatch=false;
                if (SteamManager.Initialized && SteamLobby.Instance && SteamLobby.Instance.CurrentLobbyID != 0)
                {
                    var lobby = new CSteamID(SteamLobby.Instance.CurrentLobbyID);
                    if (NetworkServer.active && SteamMatchmaking.GetLobbyOwner(lobby) == SteamUser.GetSteamID())
                    { string value = Protocol + ":" + SteamUser.GetSteamID().m_SteamID; if (SteamMatchmaking.GetLobbyData(lobby, Capability) != value) SteamMatchmaking.SetLobbyData(lobby, Capability, value); }
                    else
                    {
                        string advertised=SteamMatchmaking.GetLobbyData(lobby, Capability);
                        string owner=":"+SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID;
                        supported=advertised==Protocol+owner;
                        VersionMismatch=!supported && !string.IsNullOrEmpty(advertised) && advertised.EndsWith(owner,StringComparison.Ordinal);
                        if(VersionMismatch) Status=VersionHint;
                    }
                }
                if (!NetworkServer.active && supported && NetworkClient.ready && NetworkClient.localPlayer && (snapshot == null || Time.unscaledTime - lastSnapshot > 5))
                    SendCommand(new BoardCommand { Action = 0 });
                foreach (var old in subscribers.Where(p => !NetworkServer.connections.ContainsKey(p.Key)).Select(p => p.Key).ToArray()) subscribers.Remove(old);
            }
            if (!NetworkServer.active && pending != null && NetworkClient.ready && Time.unscaledTime >= retry)
            { retry = Time.unscaledTime + 3; SendCommand(pending); Status = "Esperando confirmación del anfitrión…"; }
            if (!NetworkServer.active && snapshot != null && (mirroredSession != snapshot.Session || mirroredRevision != snapshot.CartRevision))
            {
                try { MirrorCart(); }
                catch (Exception ex) { Plugin.Log.LogWarning("No se pudo reflejar la lista de pedidos: " + ex.Message); snapshot = null; }
            }
            if (NetworkServer.active && subscribers.Count > 0 && Time.unscaledTime >= nextPublish && Time.unscaledTime >= lastPublish + .25f && EnsureSession())
            {
                nextPublish = Time.unscaledTime + 2; lastPublish = Time.unscaledTime;
                foreach (var subscriber in subscribers.Values.ToArray()) Send(subscriber, new BoardResult { Snapshot = MakeSnapshot(subscriber) });
            }
        }

        private bool EnsureSession()
        {
            if (!NetworkServer.active || !bridge.Refresh()) return false;
            int identity = GameData.Instance.GetInstanceID();
            if (activeStore != bridge.Store || identity != gameIdentity)
            {
                activeStore = bridge.Store; gameIdentity = identity; versions = new BoardVersions();
                foreach (var subscriber in subscribers.Values) { subscriber.LastSequence = 0; subscriber.Result = null; }
            }
            return true;
        }

        public bool TrySnapshot(out BoardSnapshot current)
        { current = snapshot; return supported && current != null && Time.unscaledTime - lastSnapshot < 10; }
        public void RequestSnapshot()
        {
            // Read-only refresh does not depend on shopping permission or mutate
            // the cart/settings command currently awaiting confirmation.
            if(NetworkServer.active || !supported || !NetworkClient.ready || !NetworkClient.localPlayer || Time.unscaledTime<nextSnapshotRequest) return;
            nextSnapshotRequest=Time.unscaledTime+1;
            SendCommand(new BoardCommand { Action=0 });
        }

        public void SettingsChanged() { versions.SettingsChanged(); bridge.Invalidate(); nextPublish = 0; }
        internal void CartChanged() { versions.CartChanged(); bridge.Invalidate(); nextPublish = 0; }

        private static PlayerNetwork Player(NetworkIdentity identity) => identity ? identity.GetComponent<PlayerNetwork>() ?? identity.GetComponentInChildren<PlayerNetwork>() : null;
        private static bool MayManage(NetworkConnectionToClient client)
        {
            var player = Player(client.identity);
            var permissions = player ? player.GetComponent<PlayerPermissions>() : null;
            return player && (!permissions || permissions.RequestGP());
        }

        private BoardSnapshot MakeSnapshot(Subscriber subscriber) => new BoardSnapshot {
            Session = versions.Session, Serial = ++serial, SettingsRevision = versions.SettingsRevision, CartRevision = versions.CartRevision,
            StoreName = bridge.StoreName, Day = bridge.Day, Funds = bridge.Funds, CartCost = bridge.CartCost, HistoryWarning = bridge.HistoryWarning,
            Busy = bridge.Busy, CanManage = MayManage(subscriber.Connection), Settings = bridge.CopySettings(),
            Products = bridge.Rows.Select(r => r.Product).ToArray(), Cart = NativeCart(bridge.Board)
        };

        private void Send(Subscriber subscriber, BoardResult result)
        {
            if (!NetworkServer.connections.ContainsKey(subscriber.Connection.connectionId)) return;
            foreach (var part in BoardWire.Split(++transfer, BoardWire.Encode(result))) subscriber.Connection.Send(part);
        }
        private void SendCommand(BoardCommand command)
        {
            foreach (var part in BoardWire.Split(++transfer, BoardWire.Encode(command)))
                NetworkClient.Send(new BoardRequestFrame { Transfer = part.Transfer, Part = part.Part, Count = part.Count, Data = part.Data });
        }
        private void Submit(BoardCommand command)
        {
            if (!RemoteLinked || !TrySnapshot(out var current)) throw new InvalidOperationException("Espera a que se sincronice la pizarra del anfitrión.");
            if (!CanManage) throw new InvalidOperationException("El anfitrión debe habilitar tu permiso de compras.");
            if (RemoteBusy) throw new InvalidOperationException("Hay una operación de compra en curso. Espera un momento.");
            command.Sequence = ++sequence; command.Session = current.Session; command.CartRevision = current.CartRevision;
            pending = command; retry = Time.unscaledTime + 3; Status = "Enviando cambio a la pizarra compartida…"; SendCommand(command);
        }
        public void SaveRemoteSettings(Settings settings) => Submit(new BoardCommand { Action = 2, Settings = settings, SettingsRevision = settings.SharedEditRevision });
        public IEnumerator AddRemoteSuggestion(Action<string> complete)
        {
            var command = new BoardCommand { Action = 1 }; Submit(command);
            while (NetworkClient.active && ReferenceEquals(connection, NetworkClient.connection) && pending != null && pending.Sequence == command.Sequence) yield return null;
            complete(completed == command.Sequence ? completedMessage : "Se interrumpió la conexión con la pizarra.");
        }

        private void OnRequestFrame(NetworkConnectionToClient client, BoardRequestFrame part)
        {
            try
            {
                if (!client.identity) return;
                if (!subscribers.TryGetValue(client.connectionId, out var subscriber) || !ReferenceEquals(subscriber.Connection, client))
                    subscribers[client.connectionId] = subscriber = new Subscriber { Connection = client };
                byte[] data = subscriber.Assembly.Accept(part.Transfer, part.Part, part.Count, part.Data);
                if (data == null) return;
                var command = BoardWire.Decode<BoardCommand>(data);
                if (!EnsureSession()) return;
                if (command.Action == 0) { Send(subscriber, new BoardResult { Snapshot = MakeSnapshot(subscriber) }); return; }
                if (command.Sequence <= subscriber.LastSequence)
                { if (subscriber.Result != null && subscriber.Result.Sequence == command.Sequence) Send(subscriber, subscriber.Result); return; }
                subscriber.LastSequence = command.Sequence; subscriber.Result = null;
                string invalid = versions.Validate(command);
                if (invalid != null) { Finish(subscriber, command, invalid); return; }
                if (!MayManage(client)) { Finish(subscriber, command, "No tienes permiso de compras en esta partida."); return; }
                if (bridge.Busy) { Finish(subscriber, command, "Se está preparando otra propuesta. Espera y vuelve a calcular."); return; }
                if (command.Action == 1)
                { StartCoroutine(bridge.AddSuggestion(message => Finish(subscriber, command, message))); return; }
                if (command.Action == 2)
                {
                    if (command.Settings == null || command.Settings.Rules == null || command.Settings.Rules.Count > ProductListing.Instance.productsData.Length ||
                        command.Settings.Rules.Keys.Any(id => id < 0 || id >= ProductListing.Instance.productsData.Length)) throw new ArgumentException("Ajustes de productos no válidos.");
                    command.Settings.Validate(); command.Settings.SharedEditRevision = command.SettingsRevision; bridge.SaveSettings(command.Settings);
                    Finish(subscriber, command, "Ajustes guardados para los dos jugadores."); return;
                }
                var board = bridge.Board;
                if (command.Action == 3)
                {
                    var row = bridge.Rows.FirstOrDefault(r => r.Product.Id == command.Product && r.Product.Unlocked);
                    if (row == null) throw new ArgumentException("Producto no disponible.");
                    board.AddShoppingListProduct(row.Product.Id, (float)row.Product.BoxPrice);
                    Finish(subscriber, command, "Producto añadido a la lista compartida."); return;
                }
                if (command.Action == 4)
                {
                    var cart = NativeCart(board);
                    if (command.Index < 0 || command.Index >= cart.Length || cart[command.Index].Product != command.Product) throw new ArgumentException("Esa línea de pedido ya ha cambiado.");
                    board.RemoveShoppingListProduct(command.Index);
                    Finish(subscriber, command, "Producto quitado de la lista compartida."); return;
                }
                if (command.Action == 5)
                { board.RemoveAllShoppingList(); Finish(subscriber, command, "Lista compartida vaciada."); return; }
                if (command.Action == 6)
                {
                    int before = versions.CartRevision;
                    board.BuyCargo();
                    Finish(subscriber, command, before != versions.CartRevision ? "Compra confirmada. La mercancía está de camino." : "No se pudo comprar: revisa la lista y los fondos disponibles."); return;
                }
                Finish(subscriber, command, "Acción de pizarra no reconocida.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("No se pudo sincronizar la pizarra: " + ex);
                if (subscribers.TryGetValue(client.connectionId, out var subscriber) && EnsureSession())
                { subscriber.Result = new BoardResult { Sequence = subscriber.LastSequence, Message = ex.Message, Snapshot = MakeSnapshot(subscriber) }; Send(subscriber, subscriber.Result); }
            }
        }
        private void Finish(Subscriber subscriber, BoardCommand command, string message)
        {
            if (!EnsureSession()) return;
            subscriber.Result = new BoardResult { Sequence = command.Sequence, Message = message, Snapshot = MakeSnapshot(subscriber) };
            Send(subscriber, subscriber.Result); nextPublish = 0;
        }

        private void OnReplyFrame(BoardReplyFrame part)
        {
            if (NetworkServer.active) return;
            try
            {
                byte[] data = clientAssembly.Accept(part.Transfer, part.Part, part.Count, part.Data);
                if (data == null) return;
                var result = BoardWire.Decode<BoardResult>(data);
                if (pending != null && pending.Sequence == result.Sequence)
                { completed = result.Sequence; completedMessage = result.Message; Status = result.Message; pending = null; }
                var next = result.Snapshot;
                if (next == null || next.Products == null || next.Settings == null || next.Cart == null || next.Products.Length > 4096 || next.Cart.Length > 10000) throw new InvalidOperationException("La pizarra recibida no es válida.");
                next.Settings.Validate();
                if (string.IsNullOrEmpty(next.Session) || next.Products.Any(p => p == null) || next.Cart.Any(line => line == null || float.IsNaN(line.Price) || float.IsInfinity(line.Price) || line.Price < 0))
                    throw new InvalidOperationException("Hay datos no válidos en la pizarra recibida.");
                if (snapshot != null && next.Serial <= snapshot.Serial) return;
                bool cartChanged = snapshot == null || snapshot.Session != next.Session || snapshot.CartRevision != next.CartRevision;
                bool sessionChanged = snapshot != null && snapshot.Session != next.Session;
                snapshot = next; lastSnapshot = Time.unscaledTime;
                if (sessionChanged) { pending = null; Status = "Partida cambiada. Pizarra compartida actualizada."; }
                else if (result.Sequence == 0 && completed == 0) Status = "Pizarra compartida · datos y lista sincronizados con el anfitrión.";
                if (cartChanged) MirrorCart();
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Pizarra recibida pendiente de sincronizar: " + ex.Message); Status = "No se pudo actualizar la pizarra. Reintentando…"; }
        }

        private void MirrorCart()
        {
            if (!GameData.Instance || snapshot == null) return;
            var board = GameData.Instance.GetComponent<ManagerBlackboard>();
            if (!board || !board.shoppingListParent || !board.UIShoppingListPrefab) return;
            Mirroring = true;
            try
            {
                var existing = NativeCart(board); int prefix = 0;
                while (prefix < existing.Length && prefix < snapshot.Cart.Length && existing[prefix].Product == snapshot.Cart[prefix].Product && existing[prefix].Price == snapshot.Cart[prefix].Price) prefix++;
                var parent = board.shoppingListParent.transform;
                while (parent.childCount > prefix) { var child = parent.GetChild(parent.childCount - 1); child.SetParent(null); Destroy(child.gameObject); }
                foreach (var line in snapshot.Cart.Skip(prefix))
                    if (line.Product >= 0 && line.Product < ProductListing.Instance.productsData.Length && line.Price >= 0)
                        board.AddShoppingListProduct(line.Product, line.Price);
                SetTotal(board);
                mirroredSession = snapshot.Session; mirroredRevision = snapshot.CartRevision;
            }
            finally { Mirroring = false; }
        }

        internal static CartLine[] NativeCart(ManagerBlackboard board)
        {
            var result = new List<CartLine>();
            if (!board || !board.shoppingListParent) return result.ToArray();
            foreach (Transform child in board.shoppingListParent.transform)
            {
                var item = child.GetComponent<InteractableData>();
                var label = child.Find("BoxPrice")?.GetComponent<TMP_Text>();
                if (!item || !label) continue;
                string text = label.text.Trim().TrimStart('$').Trim();
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var price) || float.IsNaN(price) || float.IsInfinity(price) || price < 0)
                    throw new InvalidOperationException("No se pudo leer el precio de la lista de pedidos.");
                result.Add(new CartLine { Product = item.thisSkillIndex, Price = price });
            }
            return result.ToArray();
        }
        private static void SetTotal(ManagerBlackboard board)
        {
            board.shoppingTotalCharge = (float)Math.Round(NativeCart(board).Sum(line => (double)line.Price), 2, MidpointRounding.AwayFromZero);
            if (board.totalChargeOBJ && ProductListing.Instance) board.totalChargeOBJ.text = ProductListing.Instance.ConvertFloatToTextPrice(board.shoppingTotalCharge);
        }
        private static void RemoveNative(ManagerBlackboard board, int index)
        {
            var parent = board.shoppingListParent.transform;
            if (index < 0 || index >= parent.childCount) return;
            var child = parent.GetChild(index); child.SetParent(null); Destroy(child.gameObject); SetTotal(board);
        }
        private static void ClearNative(ManagerBlackboard board)
        {
            if (!board.shoppingListParent) return;
            var parent = board.shoppingListParent.transform;
            while (parent.childCount > 0) { var child = parent.GetChild(0); child.SetParent(null); Destroy(child.gameObject); }
            board.shoppingTotalCharge = 0;
            if (board.totalChargeOBJ) board.totalChargeOBJ.text = "$0,00";
        }
        internal static bool RouteGuest(byte action, int product = 0, int index = 0)
        {
            if (!RemoteLinked || Mirroring) return false;
            try { Instance.Submit(new BoardCommand { Action = action, Product = product, Index = index }); }
            catch (Exception ex) { Instance.Status = ex.Message; }
            return true;
        }
        internal static bool HostCartBlocked => Instance && NetworkServer.active && Instance.bridge.Busy && InternalCartDepth == 0;

        // Host purchases must update paid arrivals/funds before the next request is calculated.
        // Calling the native server bodies avoids a round trip through the host's local command queue.
        private static void AddOrder(ManagerBlackboard board, int id) => AccessTools.Method(typeof(ManagerBlackboard), NetworkServer.active ? "UserCode_CmdAddProductToSpawnList__Int32" : "CmdAddProductToSpawnList").Invoke(board, new object[] { id });
        private static void AlterFunds(GameData data, float amount)
        {
            if (NetworkServer.active) AccessTools.Method(typeof(GameData), "UserCode_CmdAlterFunds__Single").Invoke(data, new object[] { amount });
            else data.CmdAlterFunds(amount);
        }
        private static void SpentFunds(GameData data, float amount)
        {
            if (NetworkServer.active) AccessTools.Method(typeof(GameData), "UserCode_CmdmoneySpentOnProducts__Single").Invoke(data, new object[] { amount });
            else data.CmdmoneySpentOnProducts(amount);
        }

        [HarmonyPatch(typeof(ManagerBlackboard), "AddShoppingListProduct")]
        private static class CartAddPatch
        {
            private static bool Prefix(int productID) => !RouteGuest(3, productID) && !HostCartBlocked;
            private static void Postfix(ManagerBlackboard __instance, bool __runOriginal)
            { if (__runOriginal && NetworkServer.active && Instance) { SetTotal(__instance); Instance.CartChanged(); } }
        }
        [HarmonyPatch(typeof(ManagerBlackboard), "RemoveShoppingListProduct")]
        private static class CartRemovePatch
        {
            private static bool Prefix(ManagerBlackboard __instance, int indexToRemove)
            {
                if (RemoteLinked && !Mirroring)
                { var cart = NativeCart(__instance); RouteGuest(4, indexToRemove >= 0 && indexToRemove < cart.Length ? cart[indexToRemove].Product : -1, indexToRemove); return false; }
                if (!NetworkServer.active || !Instance) return true;
                if (!HostCartBlocked) { RemoveNative(__instance, indexToRemove); Instance.CartChanged(); }
                return false;
            }
        }
        [HarmonyPatch(typeof(ManagerBlackboard), "RemoveAllShoppingList")]
        private static class CartClearPatch
        {
            private static bool Prefix(ManagerBlackboard __instance)
            {
                if (RouteGuest(5)) return false;
                if (!NetworkServer.active || !Instance) return true;
                if (!HostCartBlocked) { ClearNative(__instance); Instance.CartChanged(); }
                return false;
            }
        }
        [HarmonyPatch(typeof(ManagerBlackboard), "BuyCargo")]
        private static class CartBuyPatch
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                int replaced = 0;
                foreach (var code in instructions)
                {
                    if (code.operand is MethodInfo method)
                    {
                        string target = method.DeclaringType == typeof(ManagerBlackboard) && method.Name == "CmdAddProductToSpawnList" ? "AddOrder" :
                            method.DeclaringType == typeof(GameData) && method.Name == "CmdAlterFunds" ? "AlterFunds" :
                            method.DeclaringType == typeof(GameData) && method.Name == "CmdmoneySpentOnProducts" ? "SpentFunds" : null;
                        if (target != null) { code.opcode = OpCodes.Call; code.operand = AccessTools.Method(typeof(SharedBoard), target); replaced++; }
                    }
                    yield return code;
                }
                if (replaced != 3) throw new InvalidOperationException("La compra nativa ha cambiado: no se aplicará un parche incompatible.");
            }
            private static bool Prefix(ManagerBlackboard __instance, ref bool __state)
            {
                if (RouteGuest(6) || HostCartBlocked) return false;
                if (NetworkServer.active && Instance)
                { SetTotal(__instance); __state = __instance.shoppingTotalCharge > 0 && GameData.Instance.gameFunds >= __instance.shoppingTotalCharge; }
                return true;
            }
            private static void Postfix(ManagerBlackboard __instance, bool __state)
            { if (__state && __instance.shoppingTotalCharge == 0 && NetworkServer.active && Instance) { ClearNative(__instance); Instance.CartChanged(); } }
        }
        private void OnDestroy() { if (Instance == this) Instance = null; }
    }
}
