// Used by .claude/skills/add-character. Aligns the axe pivot to a new rig and renders the grip for review.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class CharacterAxeGrip
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private const float Step = 1f / 30f;

    /// <summary>
    /// Right-hand bone axes differ between rigs, so the template's axe rotation can point elsewhere on a new model.
    /// Poses both characters with the same idle frame and gives the new axe the template's world rotation.
    /// The left-hand target, axe effect anchor and axe skin are children of the pivot and follow this one transform.
    /// Clears the stow pose and hand offset copied from the template; tune them per character afterwards.
    /// </summary>
    public static Vector3 Align(string prefabPath)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var player = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterOnboarding.Template);
            var idle = template.GetComponent<Animator>().runtimeAnimatorController.animationClips.First(c => c.name.Contains("2Loop"));
            Transform reference = PosedAxe(template, idle, scene);
            Transform posed = PosedAxe(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath), idle, scene);
            Quaternion toHand = Quaternion.Inverse(posed.parent.rotation);

            Transform axe = Axe(player);
            axe.localRotation = toHand * reference.rotation;
            axe.localPosition = posed.parent.InverseTransformPoint(posed.parent.position + reference.position - reference.parent.position);
            // The template's stow values are relative to its own chest bone and do not fit another rig.
            var animation = player.GetComponent<PlayerAnimationController>();
            Field("useAxeStowPose").SetValue(animation, false);
            Field("axeStowPosition").SetValue(animation, Vector3.zero);
            Field("axeStowRotation").SetValue(animation, Vector3.zero);
            Field("axeHandoffHandOffset").SetValue(animation, Vector3.zero);
            PrefabUtility.SaveAsPrefabAsset(player, prefabPath);
            return axe.localEulerAngles;
        }
        finally { PrefabUtility.UnloadPrefabContents(player); EditorSceneManager.ClosePreviewScene(scene); }
    }

    /// <summary>The objects that must move with the axe pivot.</summary>
    public static void Validate(GameObject player)
    {
        Transform axe = Axe(player);
        var effects = player.GetComponent<PlayerEffectPoints>();
        var animation = player.GetComponent<PlayerAnimationController>();
        var visual = new SerializedObject(player.GetComponent<PlayerAxeSkinController>()).FindProperty("axeVisualRoot").objectReferenceValue as Transform;
        var leftHand = (Transform)Field("leftHandTarget").GetValue(animation);
        if (!effects.Axe.IsChildOf(axe) || !leftHand.IsChildOf(axe) || visual == null || !visual.IsChildOf(axe))
            throw new InvalidOperationException("Axe effect anchor, left-hand target and axe visual must be children of the axe pivot.");
        if (effects.Foot.IsChildOf(player.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips)) || Mathf.Abs(player.transform.InverseTransformPoint(effects.Foot.position).y) > 0.05f)
            throw new InvalidOperationException("The foot effect anchor must stay at the player's ground point, not on a bone.");
    }

    /// <summary>
    /// Top row: template, bottom row: new character. Columns: right hand, raised, swing, stowed (back), stowed (side).
    /// Runs the real Animator, left-hand IK and stow code. Returns the idle distance between left hand and handle in meters.
    /// </summary>
    public static float RenderSheet(string prefabPath, string outputPath)
    {
        const int size = 420, columns = 5;
        var sheet = new Texture2D(size * columns, size * 2, TextureFormat.RGB24, false);
        try
        {
            RenderRow(CharacterOnboarding.Template, sheet, size, 1);
            float gap = RenderRow(prefabPath, sheet, size, 0);
            File.WriteAllBytes(outputPath, sheet.EncodeToPNG());
            return gap;
        }
        finally { Object.DestroyImmediate(sheet); }
    }

    private static float RenderRow(string prefabPath, Texture2D sheet, int size, int row)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var target = new RenderTexture(size, size, 24) { antiAliasing = 4 };
        var meshes = new List<Mesh>();
        var bodies = new List<GameObject>();
        PlayerAnimationController controller = null;
        try
        {
            var player = Spawn(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath), scene);
            foreach (var c in player.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            foreach (var r in player.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            AddDefaultAxe(player);
            var skins = BodySkins(player);

            controller = player.GetComponent<PlayerAnimationController>();
            controller.runInEditMode = true; // Required for OnAnimatorIK.
            if (Field("emoteOverride").GetValue(controller) == null) Call(controller, "InitializeEmote");
            var animator = player.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            foreach (float yaw in new[] { 200f, 20f })
            {
                var light = Create<Light>(scene);
                light.type = LightType.Directional; light.intensity = 1.3f; light.transform.rotation = Quaternion.Euler(35f, yaw, 0f);
            }
            var camera = Create<Camera>(scene);
            camera.scene = scene; camera.orthographic = true; camera.nearClipPlane = 0.01f; camera.farClipPlane = 50f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(0.3f, 0.35f, 0.42f); camera.targetTexture = target;

            Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand), leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest) ?? animator.GetBoneTransform(HumanBodyBones.Spine);
            var handle = (Transform)Field("leftHandTarget").GetValue(controller);

            void Play(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    animator.Update(Step); Call(controller, "OnAnimatorMove"); Call(controller, "LateUpdate");
                }
            }
            // Skinned meshes are not re-skinned between renders of one editor call, so every pose is baked.
            void Bake()
            {
                foreach (var old in bodies) Object.DestroyImmediate(old);
                bodies.Clear();
                foreach (var skin in skins)
                {
                    var mesh = new Mesh(); meshes.Add(mesh); skin.BakeMesh(mesh, true);
                    var body = Create<MeshFilter>(scene); body.sharedMesh = mesh;
                    body.gameObject.AddComponent<MeshRenderer>().sharedMaterials = skin.sharedMaterials;
                    body.transform.SetPositionAndRotation(skin.transform.position, skin.transform.rotation);
                    body.transform.localScale = skin.transform.lossyScale;
                    bodies.Add(body.gameObject);
                }
            }
            void Shot(int column, Vector3 center, Vector3 direction, float extent)
            {
                camera.orthographicSize = extent;
                camera.transform.position = center + direction.normalized * 10f;
                camera.transform.LookAt(center);
                camera.Render();
                RenderTexture.active = target;
                sheet.ReadPixels(new Rect(0, 0, size, size), column * size, row * size);
                RenderTexture.active = null;
            }

            Play(15);
            float gap = Vector3.Distance(leftHand.position, handle.position);
            Bake(); Shot(0, rightHand.position, new Vector3(0.2f, -0.5f, 1f), 0.24f);
            animator.SetBool(PlayerAnimationController.HashHitReady, true);
            Play(45); Bake(); Shot(1, chest.position, new Vector3(0.3f, 0.1f, 1f), 1.5f);
            animator.SetTrigger(PlayerAnimationController.HashHit);
            Play(14); Bake(); Shot(2, chest.position, new Vector3(0.5f, 0.1f, 1f), 1.5f);

            animator.SetBool(PlayerAnimationController.HashHitReady, false);
            animator.ResetTrigger(PlayerAnimationController.HashHit);
            animator.Play("Base Layer.Idle", 0, 0f);
            Play(10);
            var emote = ((EmoteCatalogSO)Field("emoteCatalog").GetValue(controller)).Emotes[0];
            if (!controller.TryPlayEmote(emote.EmoteId)) throw new InvalidOperationException("Could not play an emote to check the stowed axe.");
            for (int i = 0; i < 150 && !(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Emote.Main") && !animator.IsInTransition(0)); i++) Play(1);
            if (Axe(player).IsChildOf(rightHand)) throw new InvalidOperationException("The axe was not stowed on the back during an emote.");
            Bake(); Shot(3, chest.position, new Vector3(0f, 0.1f, -1f), 0.9f); Shot(4, chest.position, new Vector3(-1f, 0.1f, 0f), 0.9f);
            camera.targetTexture = null;
            return gap;
        }
        finally
        {
            var emoteOverride = controller == null ? null : Field("emoteOverride").GetValue(controller) as Object;
            if (emoteOverride != null) Object.DestroyImmediate(emoteOverride);
            EditorSceneManager.ClosePreviewScene(scene);
            foreach (var mesh in meshes) Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(target);
        }
    }

    private static Transform PosedAxe(GameObject prefab, AnimationClip clip, Scene scene)
    {
        var player = Spawn(prefab, scene);
        var animator = player.GetComponent<Animator>();
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var graph = PlayableGraph.Create("CharacterAxeGrip");
        try
        {
            AnimationPlayableOutput.Create(graph, "Pose", animator).SetSourcePlayable(AnimationClipPlayable.Create(graph, clip));
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            graph.Evaluate(0f);
        }
        finally { graph.Destroy(); }
        return Axe(player);
    }
    private static GameObject Spawn(GameObject prefab, Scene scene)
    {
        var player = Object.Instantiate(prefab);
        SceneManager.MoveGameObjectToScene(player, scene);
        player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        return player;
    }
    private static void AddDefaultAxe(GameObject player)
    {
        var skins = new SerializedObject(player.GetComponent<PlayerAxeSkinController>());
        var catalog = (AxeSkinCatalogSO)skins.FindProperty("axeSkinCatalog").objectReferenceValue;
        if (!catalog.TryGetSkin("axe_basic", out AxeSkinSO skin)) throw new InvalidOperationException("Default axe skin is missing.");
        var axe = Object.Instantiate(skin.AxePrefab, (Transform)skins.FindProperty("axeVisualRoot").objectReferenceValue, false);
        axe.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        axe.transform.localScale = Vector3.one;
    }
    private static List<SkinnedMeshRenderer> BodySkins(GameObject player)
    {
        var array = new SerializedObject(player.GetComponent<PlayerController>()).FindProperty("characterModelObjects");
        var list = new List<SkinnedMeshRenderer>();
        for (int i = 0; i < array.arraySize; i++)
            if (array.GetArrayElementAtIndex(i).objectReferenceValue is GameObject body) list.AddRange(body.GetComponentsInChildren<SkinnedMeshRenderer>(true));
        return list;
    }
    private static T Create<T>(Scene scene) where T : Component
    {
        var item = new GameObject(typeof(T).Name);
        SceneManager.MoveGameObjectToScene(item, scene);
        return item.AddComponent<T>();
    }
    private static Transform Axe(GameObject player) => (Transform)Field("axeTransform").GetValue(player.GetComponent<PlayerAnimationController>());
    private static FieldInfo Field(string name) => typeof(PlayerAnimationController).GetField(name, Fields)
        ?? throw new InvalidOperationException("PlayerAnimationController changed: " + name);
    private static void Call(PlayerAnimationController target, string name) => typeof(PlayerAnimationController).GetMethod(name, Fields).Invoke(target, null);
}
