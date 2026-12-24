using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>이모트 클립의 한 장면을 촬영해 투명 배경 아이콘으로 저장한다.</summary>
public static class EmoteIconCapture
{
    private const string OutputFolder = "Assets/96_Sprites/UIs/Emotes";
    private const string CharacterPath = "Assets/4_ScriptableObjects/ShopItems/CharacterSkins/Skins/BasicCharacter.asset";
    private const int Size = 256;

    [MenuItem("Tools/Emotes/Generate Missing Icons")]
    public static void GenerateMissingIcons()
    {
        foreach (string guid in AssetDatabase.FindAssets("t:EmoteSO"))
        {
            var emote = AssetDatabase.LoadAssetAtPath<EmoteSO>(AssetDatabase.GUIDToAssetPath(guid));
            if (emote.Icon == null && emote.Main != null) Capture(emote, 0.5f);
        }
    }

    /// <param name="normalizedTime">Main 클립에서 촬영할 시점 (0~1)</param>
    public static string Capture(EmoteSO emote, float normalizedTime)
    {
        byte[] png = Render(emote.Main, normalizedTime, emote.PreviewAngle);
        Directory.CreateDirectory(OutputFolder);
        string path = $"{OutputFolder}/{emote.name}.png";
        File.WriteAllBytes(path, png);
        AssetDatabase.ImportAsset(path);

        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.SaveAndReimport();

        var serialized = new SerializedObject(emote);
        serialized.FindProperty("icon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        serialized.ApplyModifiedProperties();
        AssetDatabase.SaveAssetIfDirty(emote);
        return path;
    }

    /// <summary>클립의 한 시점을 투명 배경 PNG로 촬영한다. modelPrefab을 생략하면 기본 캐릭터를 쓴다.</summary>
    public static byte[] Render(AnimationClip clip, float normalizedTime, Vector2 angle, GameObject modelPrefab = null, int size = Size)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var graph = PlayableGraph.Create("EmoteIconCapture");
        RenderTexture target = null;
        Texture2D image = null;
        try
        {
            if (modelPrefab == null) modelPrefab = AssetDatabase.LoadAssetAtPath<CharacterSkinSO>(CharacterPath).LobbyPrefab;
            var model = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab, scene);
            var animator = model.GetComponentInChildren<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            var playable = AnimationClipPlayable.Create(graph, clip);
            AnimationPlayableOutput.Create(graph, "Pose", animator).SetSourcePlayable(playable);
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            playable.SetTime(clip.length * Mathf.Clamp01(normalizedTime));
            graph.Evaluate(0f);

            // 스킨 메시의 기본 bounds는 포즈를 반영하지 않으므로 실제 정점으로 화면을 맞춘다.
            var points = model.GetComponentsInChildren<SkinnedMeshRenderer>().SelectMany(renderer =>
            {
                var mesh = new Mesh();
                renderer.BakeMesh(mesh, true);
                var vertices = mesh.vertices.Select(renderer.transform.TransformPoint).ToArray();
                Object.DestroyImmediate(mesh);
                return vertices;
            }).ToArray();

            var rotation = model.transform.rotation * Quaternion.Euler(angle.x, 180f + angle.y, 0f);
            var inverse = Quaternion.Inverse(rotation);
            var view = new Bounds(inverse * points[0], Vector3.zero);
            foreach (Vector3 point in points) view.Encapsulate(inverse * point);

            AddLight(scene, rotation * Quaternion.Euler(25f, 35f, 0f), 3.4f);
            AddLight(scene, rotation * Quaternion.Euler(10f, -50f, 0f), 2f);

            var camera = EditorUtility.CreateGameObjectWithHideFlags("Camera", HideFlags.HideAndDontSave, typeof(Camera)).GetComponent<Camera>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
            camera.scene = scene;
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(view.extents.x, view.extents.y) * 1.06f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = view.size.z + 10f;
            camera.transform.SetPositionAndRotation(
                rotation * new Vector3(view.center.x, view.center.y, view.min.z - 5f), rotation);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;

            target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
            camera.targetTexture = target;
            camera.Render();

            RenderTexture.active = target;
            image = new Texture2D(size, size, TextureFormat.RGBA32, false);
            image.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            image.Apply();
            RenderTexture.active = null;
            camera.targetTexture = null;
            return image.EncodeToPNG();
        }
        finally
        {
            graph.Destroy();
            EditorSceneManager.ClosePreviewScene(scene);
            if (target != null) Object.DestroyImmediate(target);
            if (image != null) Object.DestroyImmediate(image);
        }
    }

    private static void AddLight(UnityEngine.SceneManagement.Scene scene, Quaternion rotation, float intensity)
    {
        var light = new GameObject("Light").AddComponent<Light>();
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(light.gameObject, scene);
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.transform.rotation = rotation;
    }
}
