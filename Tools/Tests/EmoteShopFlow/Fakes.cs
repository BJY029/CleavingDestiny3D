// Offline collaborators for the production emote shop, loadout and save sources linked by the project.
// No Unity session, account, network requests, purchases, or player saves are used.
using Microsoft.VisualBasic.FileIO;

public enum CSV_Type { Shop }
public sealed class LocalizationManager
{
    public static LocalizationManager Instance { get; } = new();
    public event Action OnLanguageChanged;
    private readonly Dictionary<string, string> texts = new();
    private LocalizationManager()
    {
        using var parser = new TextFieldParser(Path.Combine(AppContext.BaseDirectory, "Shop_CSV.csv"));
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        int columns = parser.ReadFields().Length;
        while (!parser.EndOfData)
        {
            var row = parser.ReadFields();
            if (row.Length != columns) throw new InvalidOperationException("Malformed Shop CSV row: " + row[0]);
            texts[row[0]] = row[1];
        }
    }
    public string GetText(CSV_Type type, string id) => texts.TryGetValue(id, out var text)
        ? text : throw new InvalidOperationException("Missing Shop CSV key: " + id);
}

namespace UnityEngine
{
    public struct Vector2 { }
    public class Object
    {
        public string name = "";
        public static T Instantiate<T>(T original, Transform parent) where T : Object, new() => new();
    }
    public class ScriptableObject : Object { }
    public class Sprite : Object { }
    public class GameObject : Object
    {
        public bool activeSelf = true;
        public void SetActive(bool active) => activeSelf = active;
    }
    public class Transform : Object
    {
        public int sibling;
        public void SetSiblingIndex(int index) => sibling = index;
    }
    public class RectTransform : Transform { public Transform parent; public Vector2 localPosition; }
    public class Camera { }
    public class AnimationClip : Object { public bool isLooping, isHumanMotion = true; }
    public static class RectTransformUtility
    {
        public static bool ScreenPointToLocalPointInRectangle(RectTransform rect, Vector2 p, Camera c, out Vector2 local) { local = default; return false; }
    }
    public class MonoBehaviour : Object
    {
        public GameObject gameObject = new();
        public Transform transform = new();
        public bool isActiveAndEnabled => gameObject.activeSelf;
        public T GetComponentInChildren<T>(bool includeInactive) where T : class => null;
    }
    public class SerializeField : Attribute { }
    public class HeaderAttribute(string name) : Attribute { }
    public class TooltipAttribute(string text) : Attribute { }
    public class CreateAssetMenuAttribute : Attribute { public string fileName, menuName; }
    public static class Debug
    {
        public static void LogException(Exception e) { }
        public static void LogError(string message, Object context = null) { }
    }
}
namespace UnityEngine.EventSystems
{
    public class PointerEventData
    {
        public enum InputButton { Left, Right }
        public InputButton button;
        public int pointerId;
        public Vector2 position;
        public Camera pressEventCamera;
        // Test-only: where the pointer is released.
        public int slot = -1;
        public bool insideWheel;
    }
}
namespace TMPro
{
    public class TextMeshProUGUI : UnityEngine.MonoBehaviour { public string text; public float alpha; }
}
namespace UnityEngine.UI
{
    public class Image : MonoBehaviour { public Sprite sprite; public bool enabled; public RectTransform rectTransform = new(); }
    public class Button : MonoBehaviour
    {
        public bool interactable = true;
        public ClickEvent onClick = new();
        public class ClickEvent
        {
            private event Action Click;
            public void AddListener(Action action) => Click += action;
            public void Invoke() => Click?.Invoke();
        }
    }
}
public struct LocalizedName { public string value; public override readonly string ToString() => value; }
public class EmoteSO : UnityEngine.ScriptableObject
{
    public string EmoteId;
    public LocalizedName DisplayName;
    public UnityEngine.Sprite Icon = new();
    public UnityEngine.AnimationClip Intro, Main = new(), Outro;
    public bool Loop;
}
public class EmoteShopItemUI : UnityEngine.MonoBehaviour
{
    public EmoteShopItemUI() => transform = new UnityEngine.RectTransform();
    public EmoteSO Emote { get; private set; }
    public void Initialize(EmoteSO emote, EmoteShopController controller) { Emote = emote; EmoteShopFlow.Items.Add(this); }
    public void Refresh() { }
}
public class EmoteShopWheelUI : UnityEngine.MonoBehaviour
{
    public int highlighted = -1;
    public void Initialize(EmoteShopController controller) { }
    public void Refresh() { }
    public void Highlight(int slot) => highlighted = slot;
    public int GetSlotAt(UnityEngine.EventSystems.PointerEventData e) => e.slot;
    public bool Contains(UnityEngine.EventSystems.PointerEventData e) => e.slot >= 0 || e.insideWheel;
}
public class CharacterSkinSO { public string SkinId; }
public class CharacterSkinCatalogSO
{
    public CharacterSkinSO DefaultSkin;
    public bool TryGetSkin(string id, out CharacterSkinSO skin) { skin = null; return false; }
}
public sealed class AxeShopPrice(string currency, int price)
{
    public string Currency => currency;
    public int Price => price;
}
public class UGSManager
{
    public static UGSManager Instance;
    public bool IsWalletReady;
    public Dictionary<string, int> PlayerData = new() { ["sticks"] = 5000, ["coins"] = 1000 };
    public List<string> Owned = new();
    public Dictionary<string, AxeShopPrice> Prices = new();
    public event Action WalletChanged;
    public Func<Task> CatalogLoad = () => Task.CompletedTask;
    public Func<Task> WalletLoad = () => Task.CompletedTask;
    public Func<string, Task<PurchaseResponse>> Purchase;
    public int PurchaseCalls;
    public void Apply() { IsWalletReady = true; PlayerProfile.ApplyServerWallet(PlayerData["sticks"], Owned); WalletChanged?.Invoke(); }
    public async Task LoadPlayerData() { await WalletLoad(); Apply(); }
    public async Task LoadShopDataAsync(bool refreshWallet = false)
    {
        await CatalogLoad();
        if (refreshWallet || !IsWalletReady) await LoadPlayerData();
    }
    public bool TryGetSkinPrice(string id, out AxeShopPrice price) => Prices.TryGetValue(id, out price);
    public async Task<PurchaseResponse> PurchaseSkinAsync(string id)
    {
        PurchaseCalls++;
        var result = await Purchase(id);
        if (result.status == "purchased") { Owned.Add(id); Apply(); }
        return result;
    }
    public class PurchaseResponse { public string status; }
}
public static class SaveManager { public static int Saves; public static void Save() => Saves++; }
public class AudioManager
{
    public static AudioManager Instance = new();
    public void PlaySfx2D(string id) { }
}
public enum MatchResultType { None, Win, Loss, Draw }
public enum MatchResultReason { None, TreeDestroyed, VillageDestroyed, PlayerLeft, Draw }
public class EmotePreviewPopup : UnityEngine.MonoBehaviour
{
    public EmoteSO shown;
    public void Show(EmoteSO emote, UnityEngine.RectTransform item) => shown = emote;
    public void Leave(EmoteSO emote) { if (shown == emote) shown = null; }
    public void Hide() => shown = null;
}
