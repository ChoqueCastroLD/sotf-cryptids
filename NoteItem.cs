using Endnight.Rendering;
using HarmonyLib;
using Sons.Gameplay;
using Sons.Inventory;
using Sons.Items.Core;
using Sons.Player;
using Sons.Weapon;
using SonsSdk;
using TheForest.Items.Inventory;
using TheForest.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Cryptids;

// The note is a real paper item cloned from the game's scribbled old note, with our page printed on it:
// it is picked up, held and read like every other note.
public static class NoteItem
{
    public const int Id = 7420;
    const int Old = 674, Personal = 653;
    const string Title = "Torn Note", Text = "It was nailed to a tree marked with crossed sticks.";
    static Transform _store;
    static readonly Dictionary<IntPtr, Material> Mats = new();

    public static Transform Pickup => ItemDatabaseManager.ItemById(Id)?._pickupPrefab;

    public static void Register()
    {
        if (!ItemDatabaseManager._instance || ItemTools.IsItemRegistered(Id)) return;
        _store = new GameObject("CryptidsPrefabs").transform;
        _store.gameObject.SetActive(false);
        Object.DontDestroyOnLoad(_store.gameObject);
        var data = Object.Instantiate(ItemDatabaseManager.ItemById(Old));
        data.name = "CryptidsNoteItemData";
        data._id = Id;
        data._name = "CryptidsNote";
        data._editorName = Title;
        data._type = Sons.Items.Core.Types.Equippable;
        data._maxAmount = 5;
        data._canBeSpawned = false;
        data._uiData._itemId = Id;
        data._uiData._translationKey = null;
        data._uiData._title = data._uiData._titlePlural = Title;
        data._uiData._description = Text;
        data._heldPrefab = Tag(Object.Instantiate(data._heldPrefab, _store), "CryptidsNoteHeld");
        data._pickupPrefab = Tag(Object.Instantiate(ItemDatabaseManager.ItemById(Personal)._pickupPrefab, _store), "CryptidsNotePickup");
        ItemTools.RegisterItem(data);
    }

    static Transform Tag(Transform t, string name)
    {
        t.name = name;
        if (t.GetComponent<HeldItemIdentifier>() is { } h) h._itemId = Id;
        if (t.GetComponent<PickUp>() is { } p) p._itemId = Id;
        foreach (var r in t.GetComponentsInChildren<ItemRenderable>(true)) r._itemId = Id;
        return t;
    }

    public static void Init()
    {
        Register();
        if (!LocalPlayer.Inventory || !ItemTools.IsItemRegistered(Id)) return;
        Props(LocalPlayer.Inventory.InventoryProps);
        foreach (var (key, value) in new[] { ("", Title), ("_PLURAL", Title), ("_DESC", Text) }) LocalizationTools.ItemsTable.AddEntry($"I_{Id}{key}", value);
    }

    static void Props(InventoryProps props)
    {
        if (!props) return;
        var all = props._propDefinitions.ToArray();
        if (all.Any(d => d._itemId == Id) || !all.Any(d => d._itemId == Old)) return;
        props._propDefinitions.Add(new InventoryProps.PropDefinition { _heldLocator = all.First(d => d._itemId == Old)._heldLocator, _itemId = Id });
    }

    [HarmonyPatch(typeof(Sons.Multiplayer.Client.CoopPlayerRemoteSetup), nameof(Sons.Multiplayer.Client.CoopPlayerRemoteSetup.AddHeldItem))]
    static class RemoteProps
    {
        static void Prefix(Sons.Multiplayer.Client.CoopPlayerRemoteSetup __instance) => Props(__instance._inventoryProps);
    }

    [HarmonyPatch(typeof(AssetReferenceRenderable), "OnLoadDone")]
    static class Skin
    {
        static void Postfix(AssetReferenceRenderable __instance)
        {
            if (__instance.TryCast<ItemRenderable>() is not { } r || r._itemId != Id) return;
            Dress(r.transform.parent ? r.transform.parent : r.transform);
        }
    }

    // Our page goes on every paper renderer of the item (held and pickup).
    public static void Dress(Transform root)
    {
        foreach (var rend in root.GetComponentsInChildren<Renderer>(true))
        {
            var mats = rend.sharedMaterials;
            var changed = false;
            for (var i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (!m || !m.HasProperty("_BaseColorMap") || m.name.StartsWith("Cryptids")) continue;
                if (!Mats.TryGetValue(m.Pointer, out var c) || !c)
                {
                    var page = Assets.Tex("note_item.png", false);
                    c = new Material(m) { name = "Cryptids" + m.name };
                    c.SetTexture("_BaseColorMap", page);
                    if (c.HasProperty("_MainTex")) c.SetTexture("_MainTex", page);
                    Object.DontDestroyOnLoad(c);
                    Mats[m.Pointer] = c;
                }
                mats[i] = c;
                changed = true;
            }
            if (changed) rend.sharedMaterials = mats;
        }
    }

    // The player's arms pick the reading pose by item id: while our page is in hand, they read the old note's.
    [HarmonyPatch(typeof(EmailPageController), nameof(EmailPageController.Update))]
    static class Pose
    {
        static readonly int IdHash = Animator.StringToHash("RightHandHeldItemId"), IdFloatHash = Animator.StringToHash("RightHandHeldItemIdFloat");

        static void Postfix(EmailPageController __instance)
        {
            if (__instance._itemInstance is not { _itemID: Id } || __instance._playerAnimator is not { } an || an.GetInteger(IdHash) != Id) return;
            an.SetInteger(IdHash, Old);
            an.SetFloat(IdFloatHash, Old);
        }
    }

    [HarmonyPatch(typeof(PickUp), nameof(PickUp.Collect))]
    static class Taken
    {
        static void Postfix(PickUp __instance)
        {
            if (__instance && __instance._itemId == Id && Note.Root is { } root && __instance.transform.IsChildOf(root)) Note.Taken();
        }
    }
}
