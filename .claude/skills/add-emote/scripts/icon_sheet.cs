// UnityMCP execute_code용 메서드 본문 (C# 6). Main 클립을 8개 시점에서 찍어 Temp/emote_icon_sheet.png로 저장한다.
string assetName = "Emote_Example";

if (Application.isPlaying || UnityEditor.EditorApplication.isCompiling) return "중단: 플레이 모드이거나 컴파일 중입니다.";
const int Count = 8, Size = 256;
var emote = UnityEditor.AssetDatabase.LoadAssetAtPath<EmoteSO>("Assets/4_ScriptableObjects/Emote/" + assetName + ".asset");
if (emote == null) return "중단: EmoteSO가 없습니다: " + assetName;
var background = new Color(0.07f, 0.11f, 0.19f);
var sheet = new Texture2D(Size * Count, Size, TextureFormat.RGB24, false);
for (int i = 0; i < Count; i++)
{
    var shot = new Texture2D(2, 2);
    shot.LoadImage(EmoteIconCapture.Render(emote.Main, (i + 0.5f) / Count, emote.PreviewAngle));
    Color[] pixels = shot.GetPixels();
    for (int k = 0; k < pixels.Length; k++) pixels[k] = Color.Lerp(background, pixels[k], pixels[k].a);
    sheet.SetPixels(Size * i, 0, Size, Size, pixels);
    UnityEngine.Object.DestroyImmediate(shot);
}
sheet.Apply();
System.IO.File.WriteAllBytes("Temp/emote_icon_sheet.png", sheet.EncodeToPNG());
UnityEngine.Object.DestroyImmediate(sheet);
return "Temp/emote_icon_sheet.png (왼쪽부터 0~7번, 시점 = (번호 + 0.5) / 8)";
