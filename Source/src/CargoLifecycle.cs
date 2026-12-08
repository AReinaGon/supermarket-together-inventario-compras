using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirror;
using UnityEngine;

namespace InventarioCompras
{
    internal static class WorldBoxOwnership
    {
        internal static bool Available(BoxData box)
        {
            if (!box || !box.gameObject.activeSelf) return false;
            return Registered(box);
        }
        private static bool Registered(BoxData box)
        {
            if (!box) return false;
            var identity = box.GetComponent<NetworkIdentity>();
            return identity && identity.netId != 0 && NetworkServer.spawned.TryGetValue(identity.netId, out var current) && current == identity;
        }
        internal static void Consume(BoxData box)
        {
            if (!Available(box)) throw new InvalidOperationException("Esa caja ya ha sido recogida.");
            var parent = box.transform.parent;
            CargoOperations.RemoveSource(() => GameData.Instance.GetComponent<NetworkSpawner>().EmployeeDestroyBox(box.gameObject),
                () => Registered(box), () => { box.transform.SetParent(parent); box.gameObject.SetActive(true); },
                ex => Plugin.Log.LogWarning("Caja retirada; se conserva en la carga tras un error visual: " + ex.Message));
        }
    }
    [HarmonyPatch]
    internal static class CargoWorldRemovalPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(NetworkSpawner), "EmployeeDestroyBox");
            yield return AccessTools.Method(typeof(NetworkSpawner), "UserCode_CmdDestroyBox__GameObject");
        }
        private static void Prefix(GameObject __0)
        {
            if (!NetworkServer.active || !__0 || !__0.GetComponent<BoxData>()) return;
            // Destroy is deferred; detach now so another worker/save scan cannot
            // treat the consumed source as a second available box this frame.
            __0.SetActive(false); __0.transform.SetParent(null);
        }
    }
    [HarmonyPatch(typeof(PlayerNetwork), "ChangeEquipment")]
    internal static class PlayerHeldVisualGenerationPatch
    {
        private static readonly Dictionary<PlayerNetwork, int> generations = new Dictionary<PlayerNetwork, int>();
        private static void Postfix(PlayerNetwork __instance, ref IEnumerator __result)
        {
            foreach (var old in new List<PlayerNetwork>(generations.Keys)) if (!old) generations.Remove(old);
            generations.TryGetValue(__instance, out int generation);
            generations[__instance] = ++generation;
            __result = CargoOperations.WhileCurrent(__result, () => __instance && generations.TryGetValue(__instance, out int current) && current == generation);
        }
    }
}
