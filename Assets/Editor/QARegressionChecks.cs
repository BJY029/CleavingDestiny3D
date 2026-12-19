#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using Option;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

/// <summary>Isolated Editor checks: no player preferences, accounts, or save files.</summary>
public static class QARegressionChecks
{
    private static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Fields).GetValue(target);
    private static void Check(bool value, string name, List<string> passed)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + name);
        passed.Add(name);
    }

    public static List<string> KeyBindings()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Run outside Play Mode.");
        var passed = new List<string>();
        var root = new GameObject("QA isolated key bindings") { hideFlags = HideFlags.HideAndDontSave };
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var asset = ScriptableObject.CreateInstance<InputActionAsset>();
        InputActionReference reference = null;
        try
        {
            var map = asset.AddActionMap("QA");
            var action = map.AddAction("Interact", InputActionType.Button, "<Keyboard>/f");
            reference = InputActionReference.Create(action);
            var element = root.AddComponent<KeyBindElement>();
            var option = root.AddComponent<KeyBindOption>();
            var item = new KeyBindItem { actionReference = reference, element = element };
            option.KeyBindItems.Add(item);
            action.Enable();
            string before = asset.SaveBindingOverridesAsJson();
            option.StartRebinding(item);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            InputSystem.Update();
            Check(Get<InputActionRebindingExtensions.RebindingOperation>(option, "_rebindOperation") == null,
                "ESC cancels the real Input System operation", passed);
            Check(action.enabled && action.bindings[0].effectivePath == "<Keyboard>/f"
                && asset.SaveBindingOverridesAsJson() == before, "ESC preserves enabled state and overrides", passed);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            for (int i = 0; i < 20; i++)
            {
                option.StartRebinding(item);
                option.CancelRebinding();
                option.CancelRebinding();
            }
            Check(action.enabled && action.bindings[0].effectivePath == "<Keyboard>/f",
                "twenty repeated cancellations are idempotent", passed);
            action.Disable();
            option.StartRebinding(item); option.CancelRebinding();
            Check(!action.enabled, "cancel preserves originally disabled action", passed);
            action.Enable();
            option.StartRebinding(item);
            option.SendMessage("OnDisable"); option.SendMessage("OnDestroy");
            Check(action.enabled && Get<InputActionRebindingExtensions.RebindingOperation>(option, "_rebindOperation") == null,
                "disable then destroy cleans up once", passed);
            option.StartRebinding(item);
            Get<InputActionRebindingExtensions.RebindingOperation>(option, "_rebindOperation").OnMatchWaitForAnother(0);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G)); InputSystem.Update();
            Check(Get<InputActionRebindingExtensions.RebindingOperation>(option, "_rebindOperation") == null
                && action.bindings[0].effectivePath == "<Keyboard>/g", "normal key completes without anyKey override", passed);
            string changed = asset.SaveBindingOverridesAsJson();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            option.StartRebinding(item);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape)); InputSystem.Update();
            Check(asset.SaveBindingOverridesAsJson() == changed && action.enabled,
                "cancel preserves a previously customized key", passed);
            action.RemoveAllBindingOverrides(); asset.LoadBindingOverridesFromJson(changed);
            Check(action.bindings[0].effectivePath == "<Keyboard>/g", "custom override round trips through saved JSON", passed);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            if (reference != null) UnityEngine.Object.DestroyImmediate(reference);
            UnityEngine.Object.DestroyImmediate(asset);
            InputSystem.RemoveDevice(keyboard);
        }
        return passed;
    }

    /// <summary>Plays every catalog emote through the real player prefabs and the shared animator template.</summary>
    public static List<string> Emotes()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Run outside Play Mode.");
        var passed = new List<string>();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        var players = new List<PlayerAnimationController>();
        try
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/Player" }))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (!prefab.TryGetComponent<PlayerController>(out _)) continue;
                var catalog = Get<EmoteCatalogSO>(prefab.GetComponent<PlayerAnimationController>(), "emoteCatalog");
                Check(catalog != null && catalog.CollectErrors().Count == 0, prefab.name + " has a valid emote catalog", passed);
                var first = SpawnEmotePlayer(prefab, scene, players);
                foreach (EmoteSO emote in catalog.Emotes)
                {
                    string expected = "Disarm" + (emote.Intro != null ? ">Intro" : "") + ">Main"
                        + (emote.Loop ? "" : (emote.Outro != null ? ">Outro" : "") + ">Equip>Idle");
                    string actual = PlayEmote(first, emote);
                    Check(actual == expected, $"{prefab.name} {emote.EmoteId}: {actual}", passed);
                }
                Check(!first.TryPlayEmote("missing_emote"), prefab.name + " rejects an unknown emote", passed);
            }

            EmoteCatalogSO shared = Get<EmoteCatalogSO>(players[0], "emoteCatalog");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Player/Player1.prefab");
            var a = SpawnEmotePlayer(model, scene, players);
            var b = SpawnEmotePlayer(model, scene, players);
            Call(a, "ApplyEmote", shared.Emotes[0]);
            Call(b, "ApplyEmote", shared.Emotes[1]);
            Check(MainClip(a) == shared.Emotes[0].Main && MainClip(b) == shared.Emotes[1].Main,
                "two players with the same model keep separate emote clips", passed);
        }
        finally
        {
            foreach (var player in players)
            {
                var controller = Get<AnimatorOverrideController>(player, "emoteOverride");
                if (controller != null) UnityEngine.Object.DestroyImmediate(controller);
            }
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
        }
        return passed;
    }

    private static object Call(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, Fields).Invoke(target, args);

    private static AnimationClip MainClip(PlayerAnimationController player) =>
        Get<AnimatorOverrideController>(player, "emoteOverride")[PlayerAnimationController.MainSlotName];

    private static PlayerAnimationController SpawnEmotePlayer(GameObject prefab, UnityEngine.SceneManagement.Scene scene, List<PlayerAnimationController> players)
    {
        var player = UnityEngine.Object.Instantiate(prefab).GetComponent<PlayerAnimationController>();
        players.Add(player);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(player.gameObject, scene);
        Call(player, "InitializeEmote");
        var animator = Get<Animator>(player, "animator");
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.Update(0f);
        return player;
    }

    // Returns the visited states. Looping emotes are cancelled after Main has repeated.
    private static string PlayEmote(PlayerAnimationController player, EmoteSO emote)
    {
        const float step = 1f / 30f;
        var animator = Get<Animator>(player, "animator");
        if (!player.TryPlayEmote(emote.EmoteId)) return "rejected";

        var visited = new List<string>();
        float limit = 10f + emote.Main.length * 2f + (emote.Intro != null ? emote.Intro.length : 0f) + (emote.Outro != null ? emote.Outro.length : 0f);
        for (float time = 0f; time < limit; time += step)
        {
            animator.Update(step);
            Call(player, "OnAnimatorMove");
            Call(player, "LateUpdate");
            var state = animator.GetCurrentAnimatorStateInfo(0);
            foreach (string name in new[] { "Disarm", "Intro", "Main", "Outro", "Equip", "Idle" })
            {
                if (!state.IsName(name == "Idle" ? "Base Layer.Idle" : "Base Layer.Emote." + name)) continue;
                if (visited.Count == 0 ? name != "Idle" : visited[^1] != name) visited.Add(name);
            }
            if (visited.Count > 0 && visited[^1] == "Idle" && !animator.IsInTransition(0)) break;
        }

        var axe = Get<Transform>(player, "axeTransform");
        bool stowed = axe.parent == Get<Transform>(player, "axeStowParent");
        if (stowed != emote.Loop) visited.Add(stowed ? "axe left on back" : "axe not stowed");
        if (emote.Loop)
        {
            player.CancelEmote();
            animator.Update(step);
            Call(player, "OnAnimatorMove");
            if (!animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Idle") || axe.parent != Get<Transform>(player, "axeGripParent"))
                visited.Add("cancel failed");
        }
        return string.Join(">", visited);
    }
}
#endif
