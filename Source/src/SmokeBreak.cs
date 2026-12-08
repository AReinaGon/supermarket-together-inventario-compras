using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using Mirror;
using Rewired;
using StarterAssets;
using UnityEngine;

namespace InventarioCompras
{
    [DefaultExecutionOrder(10000)]
    public sealed class SmokeBreak : MonoBehaviour
    {
        private sealed class Peer
        {
            public NetworkConnectionToClient Connection;
            public PlayerNetwork Player;
            public SmokeBreakSequence Sequence;
            public double NextAllowed;
            public SmokeBreakReply LastReply;
            public SmokeBreakReply? Active;
        }
        private sealed class ExteriorSample { public Vector3 Position; public float Until; public bool Outside; }
        private readonly Dictionary<uint,ExteriorSample> exterior = new Dictionary<uint,ExteriorSample>();
        private static readonly Vector3[] ProbeDirections = { Vector3.forward,Vector3.back,Vector3.left,Vector3.right,
            new Vector3(.7071f,0,.7071f),new Vector3(-.7071f,0,.7071f),new Vector3(.7071f,0,-.7071f),new Vector3(-.7071f,0,-.7071f) };
        private readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
        private readonly Dictionary<uint, SmokeBreakVisual> visuals = new Dictionary<uint, SmokeBreakVisual>();
        private static readonly KeyCode[] Keys = { KeyCode.H, KeyCode.J, KeyCode.K, KeyCode.N, KeyCode.M, KeyCode.R, KeyCode.T, KeyCode.G, KeyCode.V, KeyCode.B, KeyCode.U, KeyCode.I, KeyCode.O, KeyCode.P, KeyCode.L, KeyCode.Y, KeyCode.F, KeyCode.C, KeyCode.X, KeyCode.Z, KeyCode.Q, KeyCode.E };
        private NetworkConnection connection;
        private int world, serverWorld, sequence;
        private uint identity;
        private bool registered, ready;
        private string serverSession, session, notice;
        private SmokeBreakRequest? pending;
        private float nextHello, nextRetry, nextKeyAudit, nextAudit, noticeUntil;
        private double localNextAllowed;
        private KeyCode key;
        private bool Supported => NetworkServer.active || SharedBoard.RemoteLinked;
        private static PlayerNetwork FindPlayer(NetworkIdentity id) => id ? id.GetComponent<PlayerNetwork>() ?? id.GetComponentInChildren<PlayerNetwork>() : null;
        private static PlayerNetwork LocalPlayer => FindPlayer(NetworkClient.localPlayer);
        private static bool WorldReady => FirstPersonController.Instance && FirstPersonController.Instance.allowPlayerInput &&
            !FsmVariables.GlobalVariables.GetFsmBool("InChat").Value && !FsmVariables.GlobalVariables.GetFsmBool("InOptions").Value;

        private void Awake() { SmokeBreakMessages.Register(); }
        private void Update()
        {
            foreach (var visual in visuals.Values) visual.RestorePose();
            if (NetworkServer.active && !registered)
            { SmokeBreakMessages.Register(); NetworkServer.ReplaceHandler<SmokeBreakRequest>(OnRequest); registered = true; }
            if (!NetworkServer.active && registered) { peers.Clear(); registered = false; }
            int currentWorld = NetworkServer.active && GameData.Instance ? GameData.Instance.GetInstanceID() : 0;
            if (serverWorld != currentWorld) { peers.Clear(); serverWorld = currentWorld; serverSession = Guid.NewGuid().ToString("N"); }
            int clientWorld = GameData.Instance ? GameData.Instance.GetInstanceID() : 0;
            uint playerId = NetworkClient.localPlayer ? NetworkClient.localPlayer.netId : 0;
            if (!ReferenceEquals(connection, NetworkClient.connection) || identity != playerId || world != clientWorld)
            {
                ClearVisuals(); connection = NetworkClient.connection; identity = playerId; world = clientWorld;
                ready = false; pending = null; session = null; sequence = 0; localNextAllowed = 0; nextHello = 0; exterior.Clear();
                if (connection != null) { SmokeBreakMessages.Register(); NetworkClient.ReplaceHandler<SmokeBreakReply>(OnReply); }
            }
            if (NetworkServer.active && Time.unscaledTime >= nextAudit)
            {
                nextAudit = Time.unscaledTime + .2f;
                foreach (var pair in peers.ToArray())
                {
                    var peer = pair.Value;
                    if (!NetworkServer.connections.ContainsKey(pair.Key) || !peer.Player)
                    { Stop(peer); peers.Remove(pair.Key); continue; }
                    var sync = peer.Player.GetComponent<PlayerSyncCharacter>();
                    if (peer.Active.HasValue && (!Plugin.SmokeEnabled.Value || EmployeeCargo.Saving || peer.Player.equippedItem != 0 ||
                        (sync && sync.inVehicle) || !IsExterior(peer.Player) || NetworkTime.time - peer.Active.Value.StartedAt >= SmokeBreakRules.Duration)) Stop(peer);
                }
            }
            var player = LocalPlayer;
            if (!player || !GameData.Instance || !NetworkClient.ready) return;
            AuditKey();
            if (Supported && !ready && Time.unscaledTime >= nextHello)
            { nextHello = Time.unscaledTime + 2; NetworkClient.Send(new SmokeBreakRequest { Action = 0 }); }
            if (pending.HasValue && Time.unscaledTime >= nextRetry && Supported)
            { nextRetry = Time.unscaledTime + 2; NetworkClient.Send(pending.Value); }
            bool active = visuals.ContainsKey(identity);
            bool canStay = Plugin.SmokeEnabled.Value && WorldReady && !FirstPersonController.Instance.inVehicle &&
                player.equippedItem == 0 && !PlayerCargo.BlockLocalInput && !PlayerCargo.SelectorOpen && !EmployeeCargo.Saving && IsExterior(player);
            if (active && !canStay) { Request(2); return; }
            if (!WorldReady || key == KeyCode.None || !Input.GetKeyDown(key)) return;
            if (active) { Request(2); return; }
            if (!Plugin.SmokeEnabled.Value) return;
            bool outside = IsExterior(player);
            Plugin.Log.LogInfo("Pausa solicitada: exterior=" + outside + ", mano=" + player.equippedItem + ", conexion lista=" + ready);
            var reason = SmokeBreakRules.Check(Plugin.SmokeEnabled.Value, !ready || pending.HasValue || PlayerCargo.BlockLocalInput || PlayerCargo.SelectorOpen || EmployeeCargo.Saving,
                player.equippedItem == 0, outside, FirstPersonController.Instance.inVehicle, NetworkTime.time, localNextAllowed);
            if (reason != SmokeBreakReason.Ready) { Notice(SmokeBreakRules.Explain(reason)); return; }
            Request(1);
        }

        private bool IsExterior(PlayerNetwork player)
        {
            Vector3 position=player.transform.position;
            if(exterior.TryGetValue(player.netId,out var sample) && Time.unscaledTime<sample.Until && (position-sample.Position).sqrMagnitude<.25f) return sample.Outside;
            var controller=player.GetComponent<FirstPersonController>() ?? player.GetComponentInChildren<FirstPersonController>() ?? FirstPersonController.Instance;
            int mask=controller?controller.GroundLayers.value:Physics.DefaultRaycastLayers;
            Vector3 origin=position+Vector3.up*1.35f;
            bool covered=Physics.Raycast(origin,Vector3.up,30,mask,QueryTriggerInteraction.Ignore), reachableSky=false;
            if(covered)
                for(int radius=2;radius<=6 && !reachableSky;radius+=2)
                    foreach(var direction in ProbeDirections)
                    {
                        Vector3 target=origin+direction*radius;
                        if(!Physics.Linecast(origin,target,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) && !Physics.Raycast(target,Vector3.up,30,mask,QueryTriggerInteraction.Ignore))
                        { reachableSky=true; break; }
                    }
            bool outside=SmokeBreakRules.IsExterior(covered,reachableSky);
            exterior[player.netId]=new ExteriorSample { Position=position,Until=Time.unscaledTime+.25f,Outside=outside };
            return outside;
        }
        private void AuditKey()
        {
            bool conflict = key != KeyCode.None && key == PlayerCargo.ActiveSelectorKey;
            if (!ReInput.isReady || (Time.unscaledTime < nextKeyAudit && !conflict)) return;
            nextKeyAudit = Time.unscaledTime + 1;
            var used = new HashSet<KeyCode> { PlayerCargo.ActiveSelectorKey };
            foreach (var player in ReInput.players.AllPlayers.Concat(new[] { ReInput.players.SystemPlayer }).Distinct())
                foreach (var map in player.controllers.maps.GetAllMaps(ControllerType.Keyboard))
                    foreach (var binding in map.ElementMaps) used.Add(binding.keyCode);
            var requested = Plugin.SmokeKey.Value;
            var selected = (KeyCode)SmokeBreakRules.SelectKey((int)requested,Keys.Select(candidate => (int)candidate).ToArray(),new HashSet<int>(used.Select(candidate => (int)candidate)));
            if (key == selected) return;
            key = selected; Plugin.Log.LogInfo("Pausa en la puerta: " + (key == KeyCode.None ? "sin tecla libre; revisa los controles" : key + " (libre y diferente del selector de cajas)"));
        }
        private void Request(byte action)
        {
            if (!ready || !Supported) return;
            if (action == 2) RemoveVisual(identity);
            pending = new SmokeBreakRequest { Action = action, Sequence = ++sequence, Session = session };
            nextRetry = Time.unscaledTime + 2; NetworkClient.Send(pending.Value);
        }
        private void OnRequest(NetworkConnectionToClient client, SmokeBreakRequest request)
        {
            if (!NetworkServer.active || !GameData.Instance || request.Action > 2) return;
            var player = FindPlayer(client.identity); if (!player) return;
            if (!peers.TryGetValue(client.connectionId, out var peer) || peer.Player != player)
            { if (peer != null) Stop(peer); peer = new Peer { Connection = client, Player = player, Sequence = new SmokeBreakSequence(serverSession) }; peers[client.connectionId] = peer; }
            if (request.Action == 0)
            {
                client.Send(new SmokeBreakReply { Kind = 0, Session = serverSession });
                foreach (var other in peers.Values) if (other.Active.HasValue) client.Send(other.Active.Value);
                return;
            }
            var verdict = peer.Sequence.Accept(request.Session,request.Sequence);
            if (verdict == SmokeSequenceResult.Reject) return;
            if (verdict == SmokeSequenceResult.Replay) { client.Send(peer.LastReply); return; }
            if (request.Action == 2) { Stop(peer, request.Sequence); return; }
            var sync = player.GetComponent<PlayerSyncCharacter>();
            var reason = SmokeBreakRules.Check(Plugin.SmokeEnabled.Value, EmployeeCargo.Saving || peer.Active.HasValue, player.equippedItem == 0,
                IsExterior(player), sync && sync.inVehicle, NetworkTime.time, peer.NextAllowed);
            peer.LastReply = new SmokeBreakReply { Kind = 3, Sequence = request.Sequence, Player = client.identity.netId, Session = serverSession, Reason = reason };
            if (reason != SmokeBreakReason.Ready) { Plugin.Log.LogInfo("Pausa rechazada: " + reason); client.Send(peer.LastReply); return; }
            Plugin.Log.LogInfo("Pausa iniciada en el exterior.");
            peer.NextAllowed = NetworkTime.time + SmokeBreakRules.Cooldown;
            peer.LastReply.Kind = 1; peer.LastReply.StartedAt = NetworkTime.time; peer.Active = peer.LastReply;
            Broadcast(peer.LastReply);
        }
        private void Stop(Peer peer, int requestSequence = 0)
        {
            uint actor = peer.Active?.Player ?? (peer.Player ? peer.Player.netId : 0);
            var reply = new SmokeBreakReply { Kind = 2, Sequence = requestSequence > 0 ? requestSequence : peer.Sequence.Last, Player = actor, Session = serverSession };
            peer.Active = null; peer.LastReply = reply; Broadcast(reply);
        }
        private void Broadcast(SmokeBreakReply reply)
        {
            foreach (var peer in peers.Values.ToArray())
                if (NetworkServer.connections.ContainsKey(peer.Connection.connectionId)) peer.Connection.Send(reply);
        }
        private void OnReply(SmokeBreakReply reply)
        {
            if (reply.Kind == 0)
            {
                if (reply.Session != session) { ClearVisuals(); session = reply.Session; pending = null; }
                ready = true; return;
            }
            if (!ready || reply.Session != session) return;
            if (reply.Player == identity)
            {
                if (reply.Sequence < sequence) return;
                if (pending.HasValue && reply.Sequence == pending.Value.Sequence) pending = null;
                if (reply.Kind == 3) { Notice(SmokeBreakRules.Explain(reply.Reason)); return; }
            }
            if (reply.Kind == 2) { RemoveVisual(reply.Player); return; }
            if (reply.Kind != 1 || NetworkTime.time - reply.StartedAt >= SmokeBreakRules.Duration || reply.StartedAt > NetworkTime.time + 2) return;
            if (!Plugin.SmokeEnabled.Value || !NetworkClient.spawned.TryGetValue(reply.Player, out var id)) return;
            var actor = FindPlayer(id); if (!actor) return;
            if (visuals.TryGetValue(reply.Player, out var existing) && existing.StartedAt == reply.StartedAt) return;
            RemoveVisual(reply.Player);
            try { visuals[reply.Player] = new SmokeBreakVisual(actor, reply.StartedAt); }
            catch (Exception ex) { Plugin.Log.LogWarning("No se pudo dibujar la pausa: " + ex.Message); if (reply.Player == identity) Notice("No se pudo mostrar la pausa. Revisa el registro del mod."); }
            if (reply.Player == identity) localNextAllowed = reply.StartedAt + SmokeBreakRules.Cooldown;
        }
        private void LateUpdate()
        {
            if (!Plugin.SmokeEnabled.Value) { ClearVisuals(); return; }
            foreach (var pair in visuals.ToArray())
            {
                try { if (!pair.Value.Tick()) RemoveVisual(pair.Key); }
                catch (Exception ex) { RemoveVisual(pair.Key); Plugin.Log.LogWarning("Pausa visual retirada: " + ex.Message); }
            }
        }
        private void Notice(string text) { notice = text; noticeUntil = Time.unscaledTime + 4; }
        private void OnGUI()
        {
            var player = LocalPlayer;
            if (!Plugin.SmokeEnabled.Value || !player || !GameData.Instance || !WorldReady ||
                !SmokeBreakRules.HintVisible(IsExterior(player),Time.unscaledTime,noticeUntil)) return;
            string text = Time.unscaledTime < noticeUntil ? notice : !ready ? "Pausa en la puerta: conectando…" :
                key == KeyCode.None ? "Pausa: no hay tecla libre; revisa los controles." : visuals.ContainsKey(identity) ? key + ": terminar la pausa" :
                key + ": fumarse un porro · manos libres";
            GUI.Box(new Rect(18, Screen.height - 70, Math.Min(500, Screen.width - 36), 43), text);
        }
        private void RemoveVisual(uint id) { if (visuals.TryGetValue(id, out var visual)) { visual.Dispose(); visuals.Remove(id); } }
        private void ClearVisuals() { foreach (var visual in visuals.Values) visual.Dispose(); visuals.Clear(); }
        private void OnDestroy() { ClearVisuals(); peers.Clear(); }
    }
}
