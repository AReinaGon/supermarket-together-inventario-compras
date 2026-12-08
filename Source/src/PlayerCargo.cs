using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mirror;
using StarterAssets;
using Steamworks;
using UnityEngine;

namespace InventarioCompras
{
    [DefaultExecutionOrder(-10000)]
    public sealed partial class PlayerCargo : MonoBehaviour
    {
        internal static PlayerCargo Instance;
        private const string Capability = "InventarioComprasCargo";
        private const string Protocol = "3:0.9.0"; // Wire-compatible 0.9.x patches share this family.
        private readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
        private NetworkConnection clientConnection;
        private bool serverRegistered, clientReady, applying;
        private readonly CargoSaveSession saveSession = new CargoSaveSession();
        private bool saveFrozen => saveSession.Frozen;
        private int sequence, revision, completedSequence, appliedEpoch, handGeneration;
        private int confirmedSequence = -1, confirmedEpoch = -1;
        private int[] products = Array.Empty<int>(), quantities = Array.Empty<int>();
        private int activeSlot;
        private int[] cargoSlots = Array.Empty<int>();
        private Pending pending;
        private string notice = "Recoge varias cajas con el clic habitual.";
        private float nextHandshake, nextRetry, nextServerAudit;
        private bool hostSupported;
        private int saveEpoch;
        private uint localIdentity;
        private int serverWorld;
        internal static bool BlockLocalInput => Instance && (Instance.pending != null || Instance.applying || Instance.saveFrozen ||
            (Instance.hostSupported && !Instance.clientReady && Plugin.PlayerCarryEnabled.Value));

        private sealed class Pending { public CargoRequest Request; }
        private sealed class Peer
        {
            public NetworkConnectionToClient Connection;
            public PlayerNetwork Player;
            public readonly PlayerCargoInventory Inventory = new PlayerCargoInventory();
            public Vector3 Position;
            public int LastSequence;
            public CargoReply LastReply;
            public bool Transition, SnapshotReceived, SavePrepared;
            public int HandEquipped, HandProduct, HandUnits, AwaitEpoch;
            public CargoBox Snapshot;
            public readonly List<Transfer> RecoverStored = new List<Transfer>();
            public Transfer RecoverHand;
        }
        private sealed class Transfer { public GameObject Physical; public CargoBox Box; public int Slot; }

        private void Awake() { Instance = this; PlayerCargoMessages.Register(); }
        private static PlayerNetwork FindPlayer(NetworkIdentity identity) => identity ? identity.GetComponent<PlayerNetwork>() ?? identity.GetComponentInChildren<PlayerNetwork>() : null;
        private static PlayerNetwork LocalPlayer => FindPlayer(NetworkClient.localPlayer);
        private static bool ValidBox(int id, int units) => ProductListing.Instance && id >= 0 && id < ProductListing.Instance.productsData.Length && units >= 0 && units <= ProductListing.Instance.productsData[id].maxItemsPerBox;

        private void Update()
        {
            if (NetworkServer.active && !serverRegistered)
            {
                PlayerCargoMessages.Register();
                NetworkServer.ReplaceHandler<CargoRequest>(OnRequest);
                serverRegistered = true;
            }
            if (!NetworkServer.active && serverRegistered) { peers.Clear(); serverRegistered = false; }
            int currentWorld = NetworkServer.active && GameData.Instance ? GameData.Instance.GetInstanceID() : 0;
            if (serverWorld != currentWorld) { peers.Clear(); serverWorld = currentWorld; clientReady = false; localIdentity = uint.MaxValue; }
            uint identity = NetworkClient.localPlayer ? NetworkClient.localPlayer.netId : 0;
            if (!ReferenceEquals(clientConnection, NetworkClient.connection) || identity != localIdentity)
            {
                localIdentity = identity;
                clientConnection = NetworkClient.connection;
                clientReady = false; pending = null; applying = false; saveSession.Reset();
                handGeneration++;
                sequence = revision = completedSequence = appliedEpoch = 0;
                confirmedSequence = confirmedEpoch = -1;
                products = quantities = Array.Empty<int>();
                cargoSlots=Array.Empty<int>(); activeSlot=0;
                ResetControls();
                if (clientConnection != null) { PlayerCargoMessages.Register(); NetworkClient.ReplaceHandler<CargoReply>(OnReply); }
            }
            if (Time.unscaledTime >= nextServerAudit)
            {
                nextServerAudit = Time.unscaledTime + .5f;
                if (NetworkServer.active)
                    foreach (var pair in peers.ToArray())
                    {
                        var peer = pair.Value;
                        if (peer.Player) peer.Position = peer.Player.transform.position;
                        if (!NetworkServer.connections.ContainsKey(pair.Key) || !peer.Player)
                        { DropStored(peer); peers.Remove(pair.Key); }
                    }
            }
            if (Time.unscaledTime >= nextHandshake)
            {
                nextHandshake = Time.unscaledTime + 1;
                hostSupported = NetworkServer.active && Plugin.PlayerCarryEnabled.Value;
                if (SteamManager.Initialized && SteamLobby.Instance && SteamLobby.Instance.CurrentLobbyID != 0)
                {
                    var lobby = new CSteamID(SteamLobby.Instance.CurrentLobbyID);
                    if (NetworkServer.active && SteamMatchmaking.GetLobbyOwner(lobby) == SteamUser.GetSteamID())
                    {
                        string value = Plugin.PlayerCarryEnabled.Value ? Protocol + ":" + SteamUser.GetSteamID().m_SteamID : "";
                        if (SteamMatchmaking.GetLobbyData(lobby, Capability) != value) SteamMatchmaking.SetLobbyData(lobby, Capability, value);
                    }
                    else hostSupported = SteamMatchmaking.GetLobbyData(lobby, Capability) == Protocol + ":" + SteamMatchmaking.GetLobbyOwner(lobby).m_SteamID;
                }
                // Never send custom messages to an unmodded host: it has not advertised this protocol.
                if (hostSupported && !clientReady && NetworkClient.ready && LocalPlayer)
                    NetworkClient.Send(new CargoRequest { Action = 0, Sequence = ++sequence });
            }
            if (pending != null && Time.unscaledTime >= nextRetry && NetworkClient.ready)
            {
                nextRetry = Time.unscaledTime + 3;
                notice = "Esperando confirmación del anfitrión…";
                NetworkClient.Send(pending.Request); // Same sequence: the server returns the cached result.
            }
            UpdateControls();
        }

        private void RequestAction(byte action, PlayerNetwork player, int slot = 0, uint target = 0)
        {
            if (!hostSupported || !clientReady) { notice = "El anfitrión debe tener esta misma versión para usar la carga de seis cajas."; return; }
            if (player.equippedItem != 0 && player.equippedItem != 1) { notice = "Deja la herramienta antes de cambiar de caja."; return; }
            if (action == 1 && (player.equippedItem != 1 || !ValidBox(player.extraParameter1, player.extraParameter2))) { notice = "Primero recoge una caja de producto."; return; }
            var request = new CargoRequest { Action = action, Sequence = ++sequence, Revision = revision, Equipped = player.equippedItem, Product = player.extraParameter1, Units = player.extraParameter2, Slot = slot, BoxNetId = target };
            pending = new Pending { Request = request }; nextRetry = Time.unscaledTime + 3;
            nextAutoAdvance = Time.unscaledTime + .5f;
            notice = "Sincronizando carga…"; NetworkClient.Send(request);
        }

        private Peer GetPeer(NetworkConnectionToClient connection)
        {
            var player = FindPlayer(connection.identity);
            if (!player) return null;
            if (peers.TryGetValue(connection.connectionId, out var peer) && peer.Player == player) return peer;
            if (peer != null) DropStored(peer);
            peer = new Peer { Connection = connection, Player = player, Position = player.transform.position };
            peers[connection.connectionId] = peer;
            if (EmployeeCargo.SaveDepth > 0)
            {
                peer.AwaitEpoch = saveEpoch;
                connection.Send(State(peer, 0, false, "Esperando confirmación de la carga para guardar…", 2, saveEpoch));
            }
            return peer;
        }

        private static CargoBox CurrentHand(Peer peer)
        {
            if (peer.Transition) return peer.HandEquipped == 1 ? new CargoBox(peer.HandProduct, peer.HandUnits, 0) : null;
            if (!peer.Player || peer.Player.equippedItem != 1) return null;
            var sync = peer.Player.GetComponent<PlayerSyncCharacter>();
            int id = peer.Player.isLocalPlayer ? peer.Player.extraParameter1 : sync.syncedProductID;
            int units = peer.Player.isLocalPlayer ? peer.Player.extraParameter2 : sync.syncedNumberOfProducts;
            return ValidBox(id, units) ? new CargoBox(id, units, 0) : null;
        }

        private static void SetHand(Peer peer, CargoBox hand)
        {
            peer.Transition = true;
            peer.HandEquipped = hand == null ? 0 : 1;
            peer.HandProduct = hand?.Product ?? -1; peer.HandUnits = hand?.Units ?? -1;
            var p = peer.Player;
            p.extraParameter1 = peer.HandProduct; p.extraParameter2 = peer.HandUnits;
            var sync = p.GetComponent<PlayerSyncCharacter>();
            sync.NetworksyncedProductID = peer.HandProduct; sync.NetworksyncedNumberOfProducts = peer.HandUnits;
            p.NetworkequippedItem = peer.HandEquipped;
        }

        private static CargoReply State(Peer peer, int seq, bool changed, string message, byte kind = 1, int epoch = 0) => new CargoReply {
            Kind = kind, Sequence = seq, Revision = peer.Inventory.Revision, HandChanged = changed,
            Equipped = peer.HandEquipped, Product = peer.HandProduct, Units = peer.HandUnits,
            Products = peer.Inventory.Boxes.Select(b => b.Product).ToArray(), Quantities = peer.Inventory.Boxes.Select(b => b.Units).ToArray(),
            ActiveSlot=peer.Inventory.ActiveSlot,Slots=peer.Inventory.BoxSlots.ToArray(),
            Message = message, Epoch = epoch
        };

        private void OnRequest(NetworkConnectionToClient connection, CargoRequest request)
        {
            try
            {
                if (!NetworkServer.active || !GameData.Instance) return;
                var peer = GetPeer(connection); if (peer == null) return;
                if (request.Action == 0) { connection.Send(State(peer, request.Sequence, false, "Carga lista: rueda con huecos libres · Q para FIFO entre cajas.")); return; }
                if (request.Action == 3)
                {
                    if (request.Sequence == peer.LastReply.Sequence && request.Epoch == peer.LastReply.Epoch)
                    {
                        var sync = peer.Player.GetComponent<PlayerSyncCharacter>();
                        sync.NetworksyncedProductID = peer.HandProduct; sync.NetworksyncedNumberOfProducts = peer.HandUnits;
                        peer.Transition = false;
                        connection.Send(State(peer, request.Sequence, false, "Carga sincronizada.", 4, request.Epoch));
                    }
                    return;
                }
                if (request.Action == 4)
                {
                    if (request.Epoch == peer.AwaitEpoch && EmployeeCargo.SaveDepth > 0 && !peer.SnapshotReceived &&
                        (request.Equipped != 1 || ValidBox(request.Product, request.Units)))
                    {
                        peer.Snapshot = request.Equipped == 1 && ValidBox(request.Product, request.Units) ? new CargoBox(request.Product, request.Units, 0) : null;
                        peer.SnapshotReceived = true;
                    }
                    return;
                }
                if (request.Sequence <= peer.LastSequence) { connection.Send(peer.LastReply); return; }
                peer.LastSequence = request.Sequence;
                string message; bool changed = false;
                if (!Plugin.PlayerCarryEnabled.Value || EmployeeCargo.Saving) message = "Guardando o carga desactivada. Espera un momento.";
                else if (peer.Transition || request.Revision != peer.Inventory.Revision) message = "La carga se está actualizando. Espera un momento.";
                else if (peer.Player.equippedItem != request.Equipped || (request.Equipped != 0 && request.Equipped != 1)) message = "Espera a que se sincronice la caja que tienes en la mano.";
                else
                {
                    var hand = CurrentHand(peer);
                    if (request.Equipped == 1 && (hand == null || hand.Product != request.Product || hand.Units != request.Units)) message = "La caja aún se está sincronizando. Vuelve a intentarlo.";
                    else if (request.Action == 1)
                    {
                        if (hand == null) message = "Primero recoge una caja.";
                        else if (!peer.Inventory.Store(hand, request.Revision)) message = "Carga llena: seis cajas. Descarga alguna antes de recoger más.";
                        else { SetHand(peer, null); changed = true; message = "Caja guardada. Puedes recoger la siguiente."; }
                    }
                    else if (request.Action == 2)
                    {
                        if (!peer.Inventory.SwapAt(request.Slot, hand, request.Revision, out var next)) message = "Esa caja ya no está en la carga.";
                        else { SetHand(peer, next); changed = true; message = "Caja cambiada. Coloca sus productos con los controles normales."; }
                    }
                    else if (request.Action == 5)
                    {
                        if (!TryCollect(peer, request, hand, out var next, out message)) { }
                        else { SetHand(peer, next); changed = true; }
                    }
                    else if (request.Action == 6)
                    {
                        if (!peer.Inventory.SelectSlot(request.Slot,hand,request.Revision,out var next)) message="Ese hueco ya está seleccionado o no está disponible.";
                        else { SetHand(peer,next); changed=true; message=next==null?"Manos libres: puedes recoger otra caja.":"Caja seleccionada."; }
                    }
                    else message = "Acción no reconocida.";
                }
                peer.LastReply = State(peer, request.Sequence, changed, message);
                connection.Send(peer.LastReply);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error de carga de jugador: " + ex);
                if (NetworkServer.active && peers.TryGetValue(connection.connectionId, out var peer) && peer.Player)
                {
                    peer.LastReply = State(peer, request.Sequence, peer.Transition, "La operación se ha interrumpido. Revisa la carga y el registro del mod.");
                    connection.Send(peer.LastReply);
                }
            }
        }

        private void OnReply(CargoReply reply)
        {
            if (!LocalPlayer) return;
            clientReady = true;
            if (reply.Kind == 4) { confirmedSequence = reply.Sequence; confirmedEpoch = reply.Epoch; return; }
            if (reply.Kind == 2)
            {
                if (!saveSession.Begin(reply.Epoch)) return;
                notice = "Guardando la carga…";
                StartCoroutine(FreezeSnapshot(reply.Epoch)); return;
            }
            if (reply.Kind == 3) { if (saveSession.End(reply.Epoch)) notice = reply.Message; return; }
            if (reply.Revision < revision) return;
            revision = reply.Revision; products = reply.Products ?? Array.Empty<int>(); quantities = reply.Quantities ?? Array.Empty<int>();
            activeSlot=reply.ActiveSlot; cargoSlots=reply.Slots??Array.Empty<int>();
            bool matches = pending != null && pending.Request.Sequence == reply.Sequence;
            if (matches && !reply.HandChanged && pending.Request.Action == 5 && reply.Message != null && reply.Message.Contains("sincroniz"))
            {
                if (!pickupQueue.Contains(pending.Request.BoxNetId)) pickupQueue.Enqueue(pending.Request.BoxNetId);
                nextPickupAttempt = Time.unscaledTime + .2f;
            }
            bool freshHand = reply.HandChanged && (matches || (reply.Sequence == 0 && reply.Epoch > appliedEpoch));
            notice = reply.Message;
            if (matches || (reply.Sequence == 0 && reply.Epoch > 0)) pending = null;
            if (freshHand)
            {
                autoAdvance = false;
                completedSequence = Math.Max(completedSequence, reply.Sequence); appliedEpoch = Math.Max(appliedEpoch, reply.Epoch);
                StartCoroutine(ApplyHand(reply, ++handGeneration));
            }
        }

        private IEnumerator ApplyHand(CargoReply reply, int generation)
        {
            applying = true;
            var player = LocalPlayer; var connection = clientConnection;
            try
            {
                if (!player) yield break;
                player.extraParameter1 = reply.Product; player.extraParameter2 = reply.Units;
                var sync = player.GetComponent<PlayerSyncCharacter>();
                sync.NetworksyncedProductID = reply.Product; sync.NetworksyncedNumberOfProducts = reply.Units;
                player.CmdChangeEquippedItem(reply.Equipped);
                while (player && ReferenceEquals(connection, clientConnection) && generation == handGeneration && player.equippedItem != reply.Equipped) yield return null;
                yield return null;
                if (!player || !ReferenceEquals(connection, clientConnection) || generation != handGeneration) yield break;
                player.extraParameter1 = reply.Product; player.extraParameter2 = reply.Units;
                if (reply.Equipped == 1)
                {
                    float repairAt = Time.unscaledTime + 2;
                    while (player && generation == handGeneration && (!player.instantiatedOBJ || !player.instantiatedOBJ.transform.Find("Canvas/Image")))
                    {
                        if (Time.unscaledTime >= repairAt)
                        {
                            repairAt = Time.unscaledTime + 3;
                            notice = "Recuperando la caja en mano… Puedes seguir caminando.";
                            player.StartCoroutine((IEnumerator)AccessTools.Method(typeof(PlayerNetwork), "ChangeEquipment").Invoke(player, new object[] { 1 }));
                        }
                        yield return null;
                    }
                    if (player && generation == handGeneration)
                    {
                        player.UpdateBoxContents(reply.Product);
                        var pinpoint = AccessTools.Field(typeof(PlayerNetwork), "instantiatedPinpointOBJ").GetValue(player) as GameObject;
                        if (pinpoint) pinpoint.GetComponent<PinpointShelf>().currentProductID = reply.Product;
                        AccessTools.Method(typeof(PlayerNetwork), "CmdSetBoxColorToEveryone").Invoke(player, new object[] { reply.Product });
                    }
                }
                RememberHand(player);
                if (generation == handGeneration)
                {
                    NetworkClient.Send(new CargoRequest { Action = 3, Sequence = reply.Sequence, Revision = revision, Epoch = reply.Epoch });
                    while (player && ReferenceEquals(connection, clientConnection) && generation == handGeneration &&
                        (confirmedSequence != reply.Sequence || confirmedEpoch != reply.Epoch || player.equippedItem != reply.Equipped))
                    {
                        // Retrying the same confirmation never transfers inventory again.
                        if (Time.unscaledTime >= nextRetry)
                        { nextRetry = Time.unscaledTime + 2; NetworkClient.Send(new CargoRequest { Action = 3, Sequence = reply.Sequence, Revision = revision, Epoch = reply.Epoch }); }
                        yield return null;
                    }
                    if (player && generation == handGeneration)
                    {
                        player.extraParameter1 = reply.Product; player.extraParameter2 = reply.Units;
                        if (reply.Equipped == 1 && player.instantiatedOBJ && player.instantiatedOBJ.transform.Find("Canvas/Image")) player.UpdateBoxContents(reply.Product);
                    }
                }
            }
            finally { if (generation == handGeneration) { applying = false; RememberHand(player); } }
        }

        private IEnumerator FreezeSnapshot(int epoch)
        {
            var connection = clientConnection;
            int generation = saveSession.Generation;
            while (pending != null || applying)
            {
                if (!saveSession.IsCurrent(epoch, generation) || !ReferenceEquals(connection, clientConnection)) yield break;
                yield return null;
            }
            var player = LocalPlayer;
            if (!player || !NetworkClient.ready || !saveSession.IsCurrent(epoch, generation) || !ReferenceEquals(connection, clientConnection)) yield break;
            NetworkClient.Send(new CargoRequest { Action = 4, Epoch = epoch, Equipped = player.equippedItem, Product = player.extraParameter1, Units = player.extraParameter2 });
        }

        internal static IEnumerator PrepareSave(Action<bool> completed)
        {
            var self = Instance;
            if (!self || !NetworkServer.active) { completed(true); yield break; }
            int epoch = ++self.saveEpoch;
            foreach (var peer in self.peers.Values.ToArray())
            {
                peer.AwaitEpoch = epoch; peer.SnapshotReceived = peer.SavePrepared = false; peer.Snapshot = null;
                peer.RecoverStored.Clear(); peer.RecoverHand = null;
                if (peer.Player) peer.Connection.Send(State(peer, 0, false, "Guardando la carga…", 2, epoch));
            }
            float deadline = Time.realtimeSinceStartup + 10;
            while (Time.realtimeSinceStartup < deadline && self.peers.Values.Any(p => p.AwaitEpoch == epoch && p.Player && !p.SnapshotReceived)) yield return null;
            if (!self || !NetworkServer.active) yield break;
            if (self.peers.Values.Any(p => p.AwaitEpoch == epoch && p.Player && !p.SnapshotReceived))
            {
                self.notice = "Guardado aplazado: esperando la carga de un jugador. Se reintentará.";
                Plugin.Log.LogWarning(self.notice);
                completed(false); yield break;
            }
            foreach (var peer in self.peers.Values.ToArray())
            {
                peer.SavePrepared = true;
                self.DropStored(peer, true);
                bool handChanged = peer.SnapshotReceived && peer.Snapshot != null && peer.Player;
                if (handChanged)
                {
                    peer.RecoverHand = new Transfer { Box = peer.Snapshot, Physical = SpawnTracked(peer.Player.transform.position + Vector3.up, peer.Snapshot) };
                    SetHand(peer, null);
                }
                peer.LastReply = State(peer, 0, handChanged, "Guardando la carga; se restaurará al terminar.", 1, epoch * 2);
                if (peer.Player) peer.Connection.Send(peer.LastReply);
            }
            completed(true);
        }

        internal static void EndSave()
        {
            if (!Instance || !NetworkServer.active) return;
            foreach (var peer in Instance.peers.Values)
            {
                if (!peer.Player) continue;
                bool wasPrepared = peer.SavePrepared;
                try
                {
                if (!peer.SavePrepared) continue; // An aborted handshake must not replace an in-flight hand reply.
                foreach (var transfer in peer.RecoverStored)
                    if (PhysicalMatches(transfer))
                        peer.Inventory.RestoreStored(transfer.Box, transfer.Slot, peer.Inventory.Revision, () => WorldBoxOwnership.Consume(transfer.Physical.GetComponent<BoxData>()));
                bool handChanged = peer.RecoverHand != null && peer.Player.equippedItem == 0 && PhysicalMatches(peer.RecoverHand);
                if (handChanged)
                {
                    WorldBoxOwnership.Consume(peer.RecoverHand.Physical.GetComponent<BoxData>());
                    SetHand(peer, peer.RecoverHand.Box);
                }
                peer.RecoverStored.Clear(); peer.RecoverHand = null;
                peer.LastReply = State(peer, 0, handChanged, "Guardado terminado; carga restaurada.", 1, Instance.saveEpoch * 2 + 1);
                peer.Connection.Send(peer.LastReply);
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("No se pudo restaurar toda la carga después de guardar: " + ex);
                    // Even a partial restoration must publish the new slot map.
                    // Remaining physical boxes stay recoverable in the world.
                    peer.LastReply=State(peer,0,peer.Transition,"Carga actualizada; las cajas no recuperadas siguen en el suelo.",1,Instance.saveEpoch*2+1);
                    if(peer.Player && NetworkServer.connections.ContainsKey(peer.Connection.connectionId)) peer.Connection.Send(peer.LastReply);
                }
                finally
                {
                    peer.SavePrepared = false;
                    if (peer.Player && NetworkServer.connections.ContainsKey(peer.Connection.connectionId))
                        peer.Connection.Send(State(peer, 0, false, wasPrepared ? "Guardado terminado; puedes continuar." : "Guardado aplazado: se reintentará. Puedes continuar.", 3, Instance.saveEpoch));
                }
            }
        }

        private static GameObject SpawnTracked(Vector3 position, CargoBox cargo)
        {
            var board = GameData.Instance.GetComponent<ManagerBlackboard>();
            int before = board.boxParent.childCount;
            board.SpawnBoxFromEmployee(position, cargo.Product, cargo.Units);
            for (int i = before; i < board.boxParent.childCount; i++)
            {
                var box = board.boxParent.GetChild(i).GetComponent<BoxData>();
                if (box && box.productID == cargo.Product && box.numberOfProducts == cargo.Units) return box.gameObject;
            }
            throw new InvalidOperationException("No se pudo identificar la caja materializada para el guardado.");
        }
        private static bool PhysicalMatches(Transfer transfer)
        {
            if (transfer == null || !transfer.Physical) return false;
            var box = transfer.Physical.GetComponent<BoxData>();
            return WorldBoxOwnership.Available(box) && box.productID == transfer.Box.Product && box.numberOfProducts == transfer.Box.Units;
        }

        private void DropStored(Peer peer, bool recover = false)
        {
            if (!GameData.Instance || !NetworkServer.active) return;
            int offset = 0;
            while (peer.Inventory.Count > 0)
            {
                Vector3 position = (peer.Player ? peer.Player.transform.position : peer.Position) + new Vector3((offset % 3 - 1) * .5f, 1, offset / 3 * .5f);
                peer.Inventory.TransferFirst(box => {
                    if (recover) peer.RecoverStored.Add(new Transfer { Box = box, Slot=peer.Inventory.FirstSlot, Physical = SpawnTracked(position, box) });
                    else GameData.Instance.GetComponent<ManagerBlackboard>().SpawnBoxFromEmployee(position, box.Product, box.Units);
                }); offset++;
            }
        }

        internal static int[] AdditionalUnits(int count)
        {
            var result = new int[count]; if (!Instance) return result;
            foreach (var peer in Instance.peers.Values) foreach (var box in peer.Inventory.Boxes)
                if (box.Product >= 0 && box.Product < count) result[box.Product] += box.Units;
            return result;
        }

        internal static bool TryGetTransitionHand(PlayerSyncCharacter sync, out int product, out int units)
        {
            product = -1; units = 0;
            if (!Instance) return false;
            foreach (var peer in Instance.peers.Values)
                if (peer.Transition && peer.Player && peer.Player.GetComponent<PlayerSyncCharacter>() == sync)
                { product = peer.HandEquipped == 1 ? peer.HandProduct : -1; units = peer.HandEquipped == 1 ? peer.HandUnits : 0; return true; }
            return false;
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }
    }

    [HarmonyPatch(typeof(PlayerNetwork), "Update")]
    internal static class PlayerCargoHeldInputPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(PlayerNetwork __instance) => !__instance.isLocalPlayer || !PlayerCargo.BlockLocalInput;
    }
}
