using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Run: dotnet run --project Tools/Tests/EmoteShopFlow
public static class EmoteShopFlow
{
    public static readonly List<EmoteShopItemUI> Items = new();
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int passed;

    private static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Private).SetValue(obj, value);
    private static void Call(object obj, string name) => obj.GetType().GetMethod(name, Private).Invoke(obj, null);
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    private sealed class Fixture
    {
        public readonly UGSManager Server = new();
        public readonly EmoteShopController Shop = new();
        public readonly EmoteCatalogSO Catalog = new();
        public readonly EmoteSO[] Free = "abcdef".Select(c => Emote(c.ToString())).ToArray();
        public readonly EmoteSO Expensive = Emote("expensive"), Paid = Emote("paid");
        public readonly TextMeshProUGUI Status = new();
        public readonly EmotePreviewPopup Preview = new();
        public readonly Button Buy = new(), Retry = new();

        private static EmoteSO Emote(string id) => new() { name = id, EmoteId = id, DisplayName = new() { value = id } };

        public Fixture(params string[] savedLoadout)
        {
            Items.Clear();
            SaveManager.Saves = 0;
            UGSManager.Instance = Server;
            typeof(PlayerProfile).GetField("verifiedItems", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);
            PlayerProfile.Initialize(new PlayerSaveData { emoteLoadout = savedLoadout.ToList() });

            Server.Prices["paid"] = new("coins", 500);
            Server.Prices["expensive"] = new("coins", 900);
            Server.Purchase = _ => Task.FromResult(new UGSManager.PurchaseResponse { status = "purchased" });

            // The free emote f is listed last so sorting has something to move.
            Set(Catalog, "emotes", new List<EmoteSO>(Free[..5]) { Expensive, Paid, Free[5] });
            Set(Catalog, "freeEmotes", Free.ToList());
            Set(Catalog, "defaultLoadout", Free[..5].ToList());

            Set(Shop, "catalog", Catalog);
            Set(Shop, "itemPrefab", new EmoteShopItemUI());
            Set(Shop, "contentRoot", new Transform());
            Set(Shop, "wheel", new EmoteShopWheelUI());
            Set(Shop, "dragIcon", new Image());
            Set(Shop, "preview", Preview);
            Set(Shop, "selectedIcon", new Image());
            Set(Shop, "selectedName", new TextMeshProUGUI());
            Set(Shop, "selectedState", new TextMeshProUGUI());
            Set(Shop, "selectedCoinIcon", new GameObject());
            Set(Shop, "buyButton", Buy);
            Set(Shop, "statusText", Status);
            Set(Shop, "retryButton", Retry);
            Call(Shop, "Awake");
        }

        public void Open() { Shop.gameObject.SetActive(true); Call(Shop, "OnEnable"); }
        public void Close() { Shop.gameObject.SetActive(false); Call(Shop, "OnDisable"); }
        public string Slots => string.Join(",", Enumerable.Range(0, 5).Select(i => Shop.GetEquipped(i)?.EmoteId ?? "-"));
        public string Saved => string.Join(",", PlayerProfile.CreateSaveData().emoteLoadout);
        public void Drag(EmoteSO emote, int from, int to, bool insideWheel = false)
        {
            Shop.BeginDrag(emote, from, new PointerEventData());
            Shop.Drop(new PointerEventData { slot = to, insideWheel = insideWheel });
        }
    }

    public static void Main()
    {
        var f = new Fixture();
        Check(f.Catalog.CollectErrors().Count == 0, "catalog with free and paid emotes is valid");
        Check(f.Saved == "" && f.Slots == "a,b,c,d,e", "legacy save shows the default loadout without writing it");

        f.Open();
        Check(f.Shop.IsShopReady && !f.Shop.IsBusy && SaveManager.Saves == 0, "opening does not write an untouched loadout");
        Check(string.Join(",", Items.OrderBy(i => i.transform.sibling).Select(i => i.Emote.EmoteId)) == "a,b,c,d,e,f,paid,expensive",
            "owned emotes come first, then by price");

        var lockedItem = Items.First(i => i.Emote == f.Paid);
        f.Shop.BeginHover(lockedItem);
        Check(f.Preview.shown == f.Paid, "unowned emote can be previewed");
        f.Shop.BeginDrag(f.Free[0], 0, new PointerEventData());
        bool hidden = f.Preview.shown == null;
        f.Shop.BeginHover(lockedItem);
        Check(hidden && f.Preview.shown == null, "dragging closes and blocks the preview");
        f.Shop.Drop(new PointerEventData { insideWheel = true });

        f.Drag(f.Free[5], -1, 0);
        Check(f.Slots == "f,b,c,d,e" && SaveManager.Saves == 1, "dropping a new emote replaces the slot and saves");
        f.Drag(f.Free[5], -1, 2);
        Check(f.Slots == "c,b,f,d,e", "dropping an equipped emote from the list swaps slots");
        f.Drag(f.Free[1], 1, 4);
        Check(f.Slots == "c,e,f,d,b", "dragging slot to slot swaps");
        int saves = SaveManager.Saves;
        f.Drag(f.Free[1], 4, 4);
        f.Drag(f.Free[1], 4, -1, insideWheel: true);
        f.Drag(f.Free[0], -1, -1);
        Check(f.Slots == "c,e,f,d,b" && SaveManager.Saves == saves, "same slot, wheel gap and list-to-outside change nothing");
        f.Drag(f.Free[3], 3, -1);
        Check(f.Slots == "c,e,f,-,b", "dragging a slot outside clears it");

        var data = PlayerProfile.CreateSaveData();
        PlayerSaveDataValidator.ValidateAndRepair(data);
        PlayerProfile.Initialize(data);
        Check(f.Slots == "c,e,f,-,b", "an intentionally empty slot survives save and load");
        for (int i = 0; i < 5; i++) PlayerProfile.UnequipEmote(f.Catalog, i);
        data = PlayerProfile.CreateSaveData();
        PlayerSaveDataValidator.ValidateAndRepair(data);
        PlayerProfile.Initialize(data);
        Check(f.Slots == "-,-,-,-,-", "an all-empty wheel is not mistaken for a new save");

        f.Shop.HandleItemClicked(f.Free[0]); f.Shop.HandleSlotClicked(3);
        Check(f.Slots == "-,-,-,a,-" && f.Shop.Selected == null, "click emote then slot equips");
        f.Shop.HandleSlotClicked(3);
        Check(f.Shop.Selected == f.Free[0] && f.Slots == "-,-,-,a,-", "clicking a filled slot only selects it");

        Check(!f.Shop.BeginDrag(f.Paid, -1, new PointerEventData()) && f.Status.text == "구매 후 장착할 수 있습니다.", "unowned emote cannot be dragged");
        Check(!f.Shop.TryEquip(f.Paid, 0) && !PlayerProfile.EquipEmote(f.Catalog, "paid", 0), "unowned emote cannot be equipped");
        Check(f.Buy.gameObject.activeSelf && f.Buy.interactable, "selecting an affordable emote enables purchase");
        Check(!f.Shop.CanPurchase(f.Free[0]), "free emote is never purchasable");
        f.Server.PlayerData["coins"] = 499;
        Check(!f.Shop.CanPurchase(f.Paid), "insufficient coins block purchase");
        f.Server.PlayerData["coins"] = 500;
        f.Server.Prices["paid"] = new("sticks", 1);
        Check(!f.Shop.CanPurchase(f.Paid), "a price in another currency is rejected");
        f.Server.Prices["paid"] = new("coins", 500);

        var gate = new TaskCompletionSource<UGSManager.PurchaseResponse>();
        f.Server.Purchase = _ => gate.Task;
        f.Buy.onClick.Invoke(); f.Buy.onClick.Invoke();
        f.Drag(f.Free[1], -1, 0);
        Check(f.Server.PurchaseCalls == 1 && f.Shop.IsBusy && f.Slots == "-,-,-,a,-", "purchase locks repeated clicks and equip");
        gate.SetResult(new() { status = "purchased" });
        Check(f.Shop.Owns(f.Paid) && f.Slots == "-,-,-,a,-" && !f.Buy.gameObject.activeSelf, "purchase unlocks without auto equip");
        f.Drag(f.Paid, -1, 1);
        Check(f.Slots == "-,paid,-,a,-", "purchased emote can be equipped");
        f.Shop.BeginDrag(f.Paid, 1, new PointerEventData());
        f.Close();
        f.Shop.Drop(new PointerEventData());
        Check(f.Slots == "-,paid,-,a,-", "closing the tab cancels an active drag");

        foreach (var (status, text) in new[] { ("already_owned", "이미 보유한 이모트입니다."), ("insufficient_funds", "Coin이 부족합니다."), ("skin_not_found", "판매 정보가 없습니다.") })
        {
            f = new Fixture(); f.Open();
            f.Server.Purchase = _ => Task.FromResult(new UGSManager.PurchaseResponse { status = status });
            f.Shop.TryPurchase(f.Paid);
            Check(!f.Shop.IsBusy && f.Status.text == text, "purchase response: " + status);
            f.Close();
        }
        foreach (string recovery in new[] { "owned", "not_owned", "offline" })
        {
            f = new Fixture(); f.Open();
            f.Server.Purchase = _ => Task.FromException<UGSManager.PurchaseResponse>(new Exception("lost response"));
            f.Server.WalletLoad = () => { if (recovery == "offline") throw new Exception("offline"); if (recovery == "owned") f.Server.Owned.Add("paid"); return Task.CompletedTask; };
            f.Shop.TryPurchase(f.Paid);
            Check(f.Shop.Owns(f.Paid) == (recovery == "owned") && f.Shop.IsBusy == (recovery == "offline")
                && f.Retry.gameObject.activeSelf == (recovery == "offline"), "lost purchase response recovery: " + recovery);
            f.Close();
        }

        f = new Fixture("paid", "a", "", "a", "b");
        f.Server.WalletLoad = () => throw new Exception("offline");
        f.Open();
        Check(f.Retry.gameObject.activeSelf && f.Slots == "-,a,-,-,b" && f.Saved == "paid,a,,,b" && SaveManager.Saves == 0,
            "offline hides an unverified emote but keeps it saved; duplicates are dropped");
        f.Server.WalletLoad = () => Task.CompletedTask;
        f.Server.Owned.Add("paid");
        f.Retry.onClick.Invoke();
        Check(f.Slots == "paid,a,-,-,b" && SaveManager.Saves == 0, "retry restores the verified emote");
        f.Server.Owned.Clear();
        f.Server.Apply();
        Check(f.Saved == ",a,,,b" && SaveManager.Saves == 1, "only a server-confirmed unowned emote is removed");
        f.Close();

        f = new Fixture();
        var load = new TaskCompletionSource();
        f.Server.CatalogLoad = () => load.Task;
        f.Open();
        Check(f.Shop.IsBusy && !f.Shop.TryEquip(f.Free[5], 0), "loading locks equip");
        f.Close(); f.Open();
        load.SetResult();
        Check(f.Shop.IsShopReady && !f.Shop.IsBusy && Items.Count == 8, "reopening during load recovers without duplicate items");

        Console.WriteLine($"{passed} checks passed; no network, purchases or player-save writes.");
    }
}
