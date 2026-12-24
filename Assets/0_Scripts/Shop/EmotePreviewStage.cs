using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;

// 로비에서 멀리 떨어진 곳에 캐릭터를 세우고 이모트를 재생해 RenderTexture로 촬영한다.
// 인게임 Animator(무기, 네트워크 상태)와 무관하게 이모트 클립만 직접 재생한다.
public class EmotePreviewStage : MonoBehaviour
{
    private const int FramingSamples = 12;
    private const float FramingPadding = 0.22f;

    [SerializeField] private CharacterSkinCatalogSO characterCatalog;
    [SerializeField] private Camera previewCamera;
    [SerializeField] private Transform characterRoot;
    [Tooltip("카메라와 같은 방향을 바라보는 조명 묶음")]
    [SerializeField] private Transform lightRig;
    [SerializeField] private Vector2Int textureSize = new(512, 576);

    [Header("Playback")]
    [SerializeField] private float blendTime = 0.25f;
    [Tooltip("반복하지 않는 이모트가 끝난 뒤 다시 시작하기까지의 시간")]
    [SerializeField] private float restartDelay = 0.6f;

    private readonly Dictionary<EmoteSO, Bounds> framings = new();
    private readonly List<AnimationClip> sequence = new(3);
    private readonly List<Transform> bones = new();
    private RenderTexture texture;
    private GameObject characterPrefab;
    private GameObject character;

    private PlayableGraph graph;
    private AnimationMixerPlayable mixer;
    private int activeInput;
    private int step;
    private float stepTime;
    private EmoteSO current;

    // 장착 중인 캐릭터. 장착 정보가 없거나 전시 프리팹이 없으면 기본 캐릭터를 쓴다.
    private GameObject PreviewPrefab =>
        characterCatalog.TryGetSkin(PlayerProfile.EquippedCharacterSkinId, out var skin) && skin.LobbyPrefab != null
            ? skin.LobbyPrefab : characterCatalog.DefaultSkin.LobbyPrefab;

    private void Awake() => Stop();

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
        if (texture != null)
        {
            texture.Release();
            Destroy(texture);
        }
    }

    public Texture Play(EmoteSO emote)
    {
        if (texture == null)
        {
            texture = new RenderTexture(textureSize.x, textureSize.y, 24) { antiAliasing = 4, name = "EmotePreview" };
            previewCamera.targetTexture = texture;
        }

        characterRoot.gameObject.SetActive(true);
        PrepareCharacter(PreviewPrefab);

        current = emote;
        sequence.Clear();
        if (emote.Intro != null) sequence.Add(emote.Intro);
        sequence.Add(emote.Main);
        if (emote.Outro != null && !emote.Loop) sequence.Add(emote.Outro);

        Frame(emote);
        StartStep(0, false);
        graph.Evaluate(0f);

        lightRig.gameObject.SetActive(true);
        previewCamera.enabled = true;
        return texture;
    }

    public void Stop()
    {
        current = null;
        previewCamera.enabled = false;
        lightRig.gameObject.SetActive(false);
        characterRoot.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (current == null) return;

        float delta = Time.unscaledDeltaTime;
        stepTime += delta;

        bool isLast = step == sequence.Count - 1;
        if (!(isLast && current.Loop) && stepTime >= sequence[step].length + (isLast ? restartDelay : 0f))
            StartStep(isLast ? 0 : step + 1, true);

        float weight = blendTime > 0f ? Mathf.Clamp01(stepTime / blendTime) : 1f;
        if (!mixer.GetInput(1 - activeInput).IsValid()) weight = 1f;
        mixer.SetInputWeight(activeInput, weight);
        mixer.SetInputWeight(1 - activeInput, 1f - weight);
        graph.Evaluate(delta);
    }

    private void PrepareCharacter(GameObject prefab)
    {
        if (character != null && characterPrefab == prefab) return;

        if (graph.IsValid()) graph.Destroy();
        if (character != null) Destroy(character);
        framings.Clear();
        bones.Clear();

        characterPrefab = prefab;
        character = Instantiate(prefab, characterRoot, false);
        foreach (SkinnedMeshRenderer skin in character.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            skin.updateWhenOffscreen = true;
            skin.shadowCastingMode = ShadowCastingMode.Off;
        }

        var animator = character.GetComponentInChildren<Animator>();
        animator.runtimeAnimatorController = null;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
        {
            Transform t = animator.GetBoneTransform(bone);
            if (t != null) bones.Add(t);
        }

        graph = PlayableGraph.Create("EmotePreview");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        mixer = AnimationMixerPlayable.Create(graph, 2);
        AnimationPlayableOutput.Create(graph, "Pose", animator).SetSourcePlayable(mixer);
        graph.Play();
    }

    private void StartStep(int index, bool blend)
    {
        step = index;
        stepTime = 0f;
        if (!blend) ClearInput(activeInput);
        activeInput = 1 - activeInput;
        ClearInput(activeInput);
        mixer.ConnectInput(activeInput, AnimationClipPlayable.Create(graph, sequence[index]), 0, blend ? 0f : 1f);
    }

    private void ClearInput(int input)
    {
        Playable playable = mixer.GetInput(input);
        if (!playable.IsValid()) return;
        mixer.DisconnectInput(input);
        playable.Destroy();
    }

    // 동작 전체가 들어오도록 클립을 훑어 화면 범위를 정한다. 재생 중 카메라는 움직이지 않는다.
    private void Frame(EmoteSO emote)
    {
        Quaternion rotation = characterRoot.rotation * Quaternion.Euler(emote.PreviewAngle.x, 180f + emote.PreviewAngle.y, 0f);
        if (!framings.TryGetValue(emote, out Bounds view))
        {
            view = Measure(Quaternion.Inverse(rotation));
            framings.Add(emote, view);
        }

        float aspect = (float)textureSize.x / textureSize.y;
        previewCamera.orthographic = true;
        previewCamera.aspect = aspect;
        previewCamera.orthographicSize = Mathf.Max(view.extents.y, view.extents.x / aspect);
        previewCamera.nearClipPlane = 0.01f;
        previewCamera.farClipPlane = view.size.z + 4f;
        previewCamera.transform.SetPositionAndRotation(
            characterRoot.position + rotation * new Vector3(view.center.x, view.center.y, view.min.z - 2f), rotation);
        lightRig.SetPositionAndRotation(characterRoot.position + rotation * view.center, rotation);
    }

    private Bounds Measure(Quaternion toView)
    {
        Bounds view = default;
        bool hasPoint = false;
        for (int i = 0; i < sequence.Count; i++)
        {
            StartStep(i, false);
            Playable clip = mixer.GetInput(activeInput);
            for (int sample = 0; sample <= FramingSamples; sample++)
            {
                // 반복 클립은 끝 시각이 처음으로 돌아가므로 살짝 앞을 본다.
                clip.SetTime(sequence[i].length * 0.999f * sample / FramingSamples);
                graph.Evaluate(0f);
                foreach (Transform bone in bones)
                {
                    Vector3 point = toView * (bone.position - characterRoot.position);
                    if (hasPoint) view.Encapsulate(point);
                    else view = new Bounds(point, Vector3.zero);
                    hasPoint = true;
                }
            }
        }

        // 뼈는 몸의 중심선이므로 투구와 갑옷 두께만큼 넓힌다.
        view.Expand(FramingPadding * 2f);
        return view;
    }
}
