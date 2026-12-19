// UnityMCP execute_code용 메서드 본문 (C# 6). 설정값만 바꿔서 실행한다.
string emoteId = "emote_example";
string assetName = "Emote_Example";              // EmoteSO 파일 이름이자 번역 키
string mainFbx = "Example.fbx";                  // FolderFbx 기준 파일 이름
string introFbx = "";                            // 없으면 빈 문자열
string outroFbx = "";
bool loop = false;
bool isFree = false;
bool copyAvatar = true;                          // Mixamo 골격이 아니면 false
bool bakeRotation = false;                       // 몸이 도는 동작이면 true
Vector2 previewAngle = new Vector2(8f, 20f);     // 눕는 동작은 (50, 60)

const string FolderFbx = "Assets/Rig/Player1/Emotion/";
const string FolderSO = "Assets/4_ScriptableObjects/Emote/";

if (Application.isPlaying || UnityEditor.EditorApplication.isCompiling) return "중단: 플레이 모드이거나 컴파일 중입니다.";
if (!System.Text.RegularExpressions.Regex.IsMatch(emoteId, "^[a-zA-Z0-9_-]{1,64}$")) return "중단: 사용할 수 없는 EmoteId입니다.";
if (loop && outroFbx != "") return "중단: 반복 이모트에는 Outro를 쓸 수 없습니다.";

UnityEditor.AssetDatabase.Refresh();
var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<EmoteCatalogSO>(FolderSO + "EmoteCatalogSO.asset");
string assetPath = FolderSO + assetName + ".asset";
var emote = UnityEditor.AssetDatabase.LoadAssetAtPath<EmoteSO>(assetPath);

foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:EmoteSO"))
{
    var other = UnityEditor.AssetDatabase.LoadAssetAtPath<EmoteSO>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
    if (other != emote && other.EmoteId == emoteId) return "중단: " + other.name + "이(가) 이미 이 ID를 씁니다.";
}
if (emote != null && emote.EmoteId != emoteId) return "중단: " + assetName + "의 기존 ID는 " + emote.EmoteId + "입니다. ID는 바꾸지 않습니다.";
foreach (string file in new[] { mainFbx, introFbx, outroFbx })
    if (file != "" && !(UnityEditor.AssetImporter.GetAtPath(FolderFbx + file) is UnityEditor.ModelImporter)) return "중단: FBX가 없습니다: " + FolderFbx + file;

var reference = (UnityEditor.ModelImporter)UnityEditor.AssetImporter.GetAtPath(FolderFbx + "Salute.fbx");
System.Func<string, bool, AnimationClip> import = (file, loopTime) =>
{
    if (file == "") return null;
    string path = FolderFbx + file;
    var importer = (UnityEditor.ModelImporter)UnityEditor.AssetImporter.GetAtPath(path);
    importer.animationType = UnityEditor.ModelImporterAnimationType.Human;
    importer.avatarSetup = copyAvatar ? UnityEditor.ModelImporterAvatarSetup.CopyFromOther : UnityEditor.ModelImporterAvatarSetup.CreateFromThisModel;
    if (copyAvatar) importer.sourceAvatar = reference.sourceAvatar;
    importer.animationCompression = UnityEditor.ModelImporterAnimationCompression.Optimal;
    importer.SaveAndReimport();

    // 이미 잘라 둔 구간이 있으면 유지한다.
    var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
    if (clips.Length == 0) throw new System.Exception("애니메이션이 없는 FBX입니다: " + path);
    clips[0].name = System.IO.Path.GetFileNameWithoutExtension(file);
    clips[0].loopTime = loopTime;
    clips[0].lockRootHeightY = true;
    clips[0].keepOriginalPositionY = true;
    if (bakeRotation) { clips[0].lockRootRotation = true; clips[0].keepOriginalOrientation = false; }
    importer.clipAnimations = clips;
    importer.SaveAndReimport();

    foreach (var sub in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path))
        if (sub is AnimationClip && sub.name == clips[0].name) return (AnimationClip)sub;
    throw new System.Exception("클립을 찾지 못했습니다: " + path);
};
AnimationClip main = import(mainFbx, loop), intro = import(introFbx, false), outro = import(outroFbx, false);

bool created = emote == null;
if (created)
{
    emote = ScriptableObject.CreateInstance<EmoteSO>();
    UnityEditor.AssetDatabase.CreateAsset(emote, assetPath);
}
var so = new UnityEditor.SerializedObject(emote);
so.FindProperty("emoteId").stringValue = emoteId;
so.FindProperty("displayName.tableType").intValue = (int)CSV_Type.Emote;
so.FindProperty("displayName.textID").stringValue = assetName;
so.FindProperty("intro").objectReferenceValue = intro;
so.FindProperty("main").objectReferenceValue = main;
so.FindProperty("outro").objectReferenceValue = outro;
so.FindProperty("loop").boolValue = loop;
so.FindProperty("previewAngle").vector2Value = previewAngle;
so.ApplyModifiedPropertiesWithoutUndo();
UnityEditor.EditorUtility.SetDirty(emote);

var catalogSO = new UnityEditor.SerializedObject(catalog);
System.Action<string> add = listName =>
{
    var list = catalogSO.FindProperty(listName);
    for (int i = 0; i < list.arraySize; i++)
        if (list.GetArrayElementAtIndex(i).objectReferenceValue == emote) return;
    list.arraySize++;
    list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = emote;
};
add("emotes");
if (isFree) add("freeEmotes");
catalogSO.ApplyModifiedPropertiesWithoutUndo();
UnityEditor.EditorUtility.SetDirty(catalog);
UnityEditor.AssetDatabase.SaveAssetIfDirty(emote);
UnityEditor.AssetDatabase.SaveAssetIfDirty(catalog);

var errors = catalog.CollectErrors();
string csv = System.IO.File.ReadAllText("Assets/Localization/EMOTE_CSV.csv");
if (!System.Text.RegularExpressions.Regex.IsMatch(csv, "(?m)^" + assetName + ",")) errors.Add("EMOTE_CSV.csv에 '" + assetName + "' 줄이 없습니다.");
return (created ? "생성" : "갱신") + ": " + assetPath + " | main " + main.length.ToString("0.0") + "초, loop " + main.isLooping
    + ", humanoid " + main.isHumanMotion + " | free " + catalog.IsFree(emoteId) + " | errors: " + errors.Count + "\n" + string.Join("\n", errors);
