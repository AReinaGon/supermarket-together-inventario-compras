using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace InventarioCompras
{
    [HarmonyPatch(typeof(NPC_Info), "UserCode_RpcEquipNPCItem__Int32__Int32")]
    internal static class EmployeeHeldVisualPatch
    {
        private static bool Prefix(NPC_Info __instance, int equippedIndex, int productID)
        {
            if (!__instance.isEmployee) return true;
            var root = __instance.transform.Find("EquippedItem");
            if (!root) return true;
            var previous = __instance.instantiatedOBJ;
            bool reuse = equippedIndex == 1 && previous && previous.transform.parent == root && previous.transform.Find("BoxMesh") &&
                !previous.transform.Find("Bale") && !previous.transform.Find("OrderBox") && !previous.transform.Find("ManufacturedBox") && !previous.transform.Find("Tray");
            var children = new List<Transform>(); foreach (Transform child in root) children.Add(child);
            HeldVisualSlot.Clean(children, reuse ? previous.transform : null, child => { child.gameObject.SetActive(false); child.SetParent(null); Object.Destroy(child.gameObject); });
            if (equippedIndex == 0)
            { __instance.instantiatedOBJ = null; __instance.equippedItem = 0; return false; }
            if (!reuse) { __instance.instantiatedOBJ = null; return true; }
            __instance.equippedItem = 1;
            if (ProductListing.Instance) ProductListing.Instance.SetBoxColor(previous, productID);
            return false;
        }
    }
}
