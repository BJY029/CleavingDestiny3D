using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

// 이모트 재생, 네트워크 동기화, 이모트 중 도끼/왼손 처리
public partial class PlayerAnimationController
{
    [Header("Emote Settings")]
    [SerializeField] private EmoteCatalogSO emoteCatalog;
    [Tooltip("켜면 이모트 중 도끼를 아래 위치로 옮긴다. 끄면 손을 놓은 순간의 위치에 고정한다.")]
    [SerializeField] private bool useAxeStowPose;
    [Tooltip("등에 멘 도끼(AxePivot)의 위치와 회전. 가슴뼈(UpperChest, 없으면 Chest) 기준. 손을 놓는 위치에서 멀면 도끼가 미끄러져 보인다.")]
    [SerializeField] private Vector3 axeStowPosition;
    [SerializeField] private Vector3 axeStowRotation;
    [Tooltip("도끼를 등 뒤로 넘기거나 꺼낼 때 오른손을 밀어내는 거리(m). 몸 기준 오른쪽/위/앞. 도끼가 머리를 뚫는 캐릭터에만 쓴다.")]
    [SerializeField] private Vector3 axeHandoffHandOffset;

    // Emote 서브 스테이트 머신에 들어 있는 교체용 클립 이름
    public const string IntroSlotName = "EmoteSlot_Intro";
    public const string MainSlotName = "EmoteSlot_Main";
    public const string OutroSlotName = "EmoteSlot_Outro";

    private static readonly int IdleState = Animator.StringToHash("Base Layer.Idle");
    private static readonly int DisarmEmoteState = Animator.StringToHash("Base Layer.Emote.Disarm");
    private static readonly int PlayEmoteTrigger = Animator.StringToHash("PlayEmote");
    private static readonly int EmoteHasIntroParameter = Animator.StringToHash("EmoteHasIntro");
    private static readonly int EmoteHasOutroParameter = Animator.StringToHash("EmoteHasOutro");
    private static readonly int EmoteLoopParameter = Animator.StringToHash("EmoteLoop");
    private static readonly int DisarmEmoteTag = Animator.StringToHash("EmoteDisarm");
    private static readonly int ActionEmoteTag = Animator.StringToHash("EmoteAction");
    private static readonly int EquipEmoteTag = Animator.StringToHash("EmoteEquip");
    // Both shoulder clips bring the right hand behind the shoulder around frame 25 of 50.
    private const float AxeHandoffTime = 0.5f;
    // 손에서 등 위치로(또는 반대로) 옮기는 시간(초)과, 다시 잡기 전에 손 위치로 되돌리기 시작하는 시점
    private const float AxeStowBlendDuration = 0.3f;
    private const float AxeStowReturnTime = 0.3f;

    private readonly List<KeyValuePair<AnimationClip, AnimationClip>> emoteClips = new(3);
    private AnimatorOverrideController emoteOverride;
    private AnimationClip introSlot;
    private AnimationClip mainSlot;
    private AnimationClip outroSlot;
    private EmoteSO appliedEmote;
    private EmoteSO pendingEmote;
    private int emoteSequence;
    private int activeEmoteSequence;
    private bool emoteInterrupted;
    private bool emoteRootWasActive;

    private Transform axeGripParent;
    private Transform axeStowParent;
    private Pose axeGripPose;
    private Vector3 axeGripScale;
    private Pose axeReleasePose;
    private float axeStowBlend;
    private bool axeStowed;
    private float emoteHandIKBlend = 1f;

    private void InitializeEmote()
    {
        if (axeTransform != null)
        {
            axeGripParent = axeTransform.parent;
            axeGripPose = new Pose(axeTransform.localPosition, axeTransform.localRotation);
            axeGripScale = axeTransform.localScale;
            if (animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman)
            {
                axeStowParent = animator.GetBoneTransform(HumanBodyBones.UpperChest)
                    ?? animator.GetBoneTransform(HumanBodyBones.Chest)
                    ?? animator.GetBoneTransform(HumanBodyBones.Spine);
            }
        }

        if (isAI || animator == null || animator.runtimeAnimatorController == null) return;

        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip.name == IntroSlotName) introSlot = clip;
            else if (clip.name == MainSlotName) mainSlot = clip;
            else if (clip.name == OutroSlotName) outroSlot = clip;
        }

        if (introSlot == null || mainSlot == null || outroSlot == null)
        {
            Debug.LogError("[PlayerAnimationController] Animator에 이모트 슬롯 클립이 없습니다.", this);
            return;
        }

        // 캐릭터마다 따로 만들어야 다른 플레이어의 이모트 클립을 덮어쓰지 않는다.
        emoteOverride = new AnimatorOverrideController(animator.runtimeAnimatorController);
        animator.runtimeAnimatorController = emoteOverride;
    }

    private void OnDestroy()
    {
        if (emoteOverride != null) Destroy(emoteOverride);
    }

    public bool HasPendingEmote => pendingEmote != null;
    public bool IsEmotePlaying => !emoteInterrupted && animator != null && animator.isInitialized
        && IsEmoteTag(GetEmoteState().tagHash);

    public bool TryPlayEmote(string emoteId)
    {
        if (isAI || pendingEmote != null || emoteInterrupted
            || (PhotonNetwork.InRoom && (photonView == null || !photonView.AmOwner))
            || !CanAnimateEmote() || animator.IsInTransition(0)
            || animator.GetCurrentAnimatorStateInfo(0).fullPathHash != IdleState
            || !TryGetEmote(emoteId, out EmoteSO emote))
        {
            return false;
        }

        ApplyEmote(emote);
        animator.SetTrigger(PlayEmoteTrigger);
        pendingEmote = emote;
        return true;
    }

    private bool TryGetEmote(string emoteId, out EmoteSO emote)
    {
        emote = null;
        if (emoteCatalog != null && emoteCatalog.TryGetEmote(emoteId, out emote) && emote.Main != null) return true;
        Debug.LogWarning($"[PlayerAnimationController] 재생할 수 없는 이모트입니다: '{emoteId}'", this);
        return false;
    }

    // 공통 재생 틀(Intro/Main/Outro)에 이모트의 클립을 끼운다.
    private void ApplyEmote(EmoteSO emote)
    {
        animator.SetBool(EmoteHasIntroParameter, emote.Intro != null);
        animator.SetBool(EmoteHasOutroParameter, emote.Outro != null);
        animator.SetBool(EmoteLoopParameter, emote.Loop);
        if (appliedEmote == emote) return;

        appliedEmote = emote;
        emoteClips.Clear();
        emoteClips.Add(new(introSlot, emote.Intro));
        emoteClips.Add(new(mainSlot, emote.Main));
        emoteClips.Add(new(outroSlot, emote.Outro));
        emoteOverride.ApplyOverrides(emoteClips);
    }

    private bool CanAnimateEmote()
    {
        return emoteOverride != null && isActiveAndEnabled && animator != null && animator.isActiveAndEnabled
            && animator.isInitialized && animator.HasState(0, DisarmEmoteState);
    }

    [PunRPC]
    private void RPC_PlayEmote(string emoteId, int sequence, PhotonMessageInfo info)
    {
        if (sequence <= emoteSequence || !IsRemoteEmoteOwner(info) || !CanAnimateEmote()
            || !TryGetEmote(emoteId, out EmoteSO emote))
        {
            return;
        }

        // A remote Animator can still be blending out of locomotion when the owner enters the emote.
        emoteSequence = activeEmoteSequence = sequence;
        emoteInterrupted = false;
        ApplyEmote(emote);
        animator.CrossFadeInFixedTime(DisarmEmoteState, 0.18f, 0, 0f);
    }

    public void CancelEmote()
    {
        if (PhotonNetwork.InRoom && (photonView == null || !photonView.AmOwner)) return;

        ClearEmoteRequest();
        int sequence = activeEmoteSequence;
        if (sequence == 0 && !IsEmotePlaying) return;

        InterruptEmote();
        if (sequence != 0 && PhotonNetwork.InRoom)
            photonView.RPC(nameof(RPC_CancelEmote), RpcTarget.Others, sequence);
    }

    [PunRPC]
    private void RPC_CancelEmote(int sequence, PhotonMessageInfo info)
    {
        if (sequence <= 0 || sequence != activeEmoteSequence || !IsRemoteEmoteOwner(info)) return;
        InterruptEmote();
    }

    private bool IsRemoteEmoteOwner(PhotonMessageInfo info) =>
        !isAI && info.Sender != null && photonView != null
        && info.Sender.ActorNumber == photonView.OwnerActorNr && !photonView.AmOwner;

    private void InterruptEmote()
    {
        activeEmoteSequence = 0;
        emoteInterrupted = true;
        if (animator != null && animator.isInitialized)
            animator.Play(IdleState, 0, 0f);
        if (gameObject.activeInHierarchy) RestoreAxeGrip();
        emoteHandIKBlend = 1f;
    }

#if UNITY_EDITOR
    [ContextMenu("Test Emote on This Player")]
    private void TestEmoteOnThisPlayer()
    {
        if (!Application.isPlaying || animator == null || !animator.isInitialized) return;

        if (emoteCatalog == null || emoteCatalog.Emotes.Count == 0 || !TryPlayEmote(emoteCatalog.Emotes[0].EmoteId))
        {
            Debug.LogWarning("Select your local player while their Animator is idle to test the emote.", this);
        }
    }
#endif

    private AnimatorStateInfo GetEmoteState()
    {
        if (animator.IsInTransition(0))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
            if (next.tagHash == DisarmEmoteTag) return next;
        }

        return animator.GetCurrentAnimatorStateInfo(0);
    }

    private static bool IsEmoteTag(int tag) =>
        tag == DisarmEmoteTag || tag == ActionEmoteTag || tag == EquipEmoteTag;

    private void OnAnimatorMove()
    {
        if (animator == null) return;

        int tag = GetEmoteState().tagHash;
        if (pendingEmote != null)
        {
            string emoteId = pendingEmote.EmoteId;
            // Send only once the owner has entered disarm. If another transition won, drop the request.
            ClearEmoteRequest();
            if (tag == DisarmEmoteTag)
            {
                activeEmoteSequence = ++emoteSequence;
                if (PhotonNetwork.InRoom && photonView != null && photonView.AmOwner)
                    photonView.RPC(nameof(RPC_PlayEmote), RpcTarget.Others, emoteId, activeEmoteSequence);
            }
        }

        bool emoteActive = IsEmoteTag(tag);
        if (!emoteActive)
        {
            if (!animator.IsInTransition(0)) activeEmoteSequence = 0;
            emoteInterrupted = false;
        }
        // The first Idle evaluation can still carry a root delta from the blend out.
        if (animator.applyRootMotion && !emoteActive && !emoteRootWasActive)
        {
            Transform root = animator.transform;
            root.SetPositionAndRotation(root.position + animator.deltaPosition, root.rotation * animator.deltaRotation);
        }

        emoteRootWasActive = emoteActive;
    }

    private void UpdateEmoteAxe()
    {
        if (animator == null || axeTransform == null || axeStowParent == null) return;

        AnimatorStateInfo state = GetEmoteState();
        int tag = state.tagHash;
        bool shouldStow = !emoteInterrupted && (tag == ActionEmoteTag
            || (tag == DisarmEmoteTag && state.normalizedTime >= AxeHandoffTime)
            || (tag == EquipEmoteTag && state.normalizedTime < AxeHandoffTime));

        if (shouldStow && !axeStowed)
        {
            // Preserve the axe pose on the frame the right hand lets go.
            axeTransform.SetParent(axeStowParent, true);
            axeReleasePose = new Pose(axeTransform.localPosition, axeTransform.localRotation);
            axeStowBlend = 0f;
            axeStowed = true;
        }
        else if (!shouldStow)
        {
            RestoreAxeGrip();
        }

        if (axeStowed && useAxeStowPose)
        {
            bool returning = tag == EquipEmoteTag && state.normalizedTime >= AxeStowReturnTime;
            axeStowBlend = Mathf.MoveTowards(axeStowBlend, returning ? 0f : 1f, Time.deltaTime / AxeStowBlendDuration);
            float blend = Mathf.SmoothStep(0f, 1f, axeStowBlend);
            axeTransform.SetLocalPositionAndRotation(
                Vector3.Lerp(axeReleasePose.position, axeStowPosition, blend),
                Quaternion.Slerp(axeReleasePose.rotation, Quaternion.Euler(axeStowRotation), blend));
        }
    }

    private void OnDisable()
    {
        CancelEmote();
        if (gameObject.activeInHierarchy) RestoreAxeGrip();
        ClearEmoteRequest();
        emoteHandIKBlend = 1f;
        emoteRootWasActive = false;
    }

    private void ClearEmoteRequest()
    {
        if (pendingEmote == null) return;
        if (animator != null && animator.isInitialized) animator.ResetTrigger(PlayEmoteTrigger);
        pendingEmote = null;
    }

    private void RestoreAxeGrip()
    {
        if (!axeStowed || axeTransform == null) return;

        axeTransform.SetParent(axeGripParent, false);
        axeTransform.SetLocalPositionAndRotation(axeGripPose.position, axeGripPose.rotation);
        axeTransform.localScale = axeGripScale;
        axeStowed = false;
    }

    // 손이 머리 옆을 지나는 동안에만 오른손을 도끼와 함께 바깥으로 옮긴다.
    private void ApplyAxeHandoffHandOffset()
    {
        float weight = 0f;
        if (axeHandoffHandOffset != Vector3.zero && !emoteInterrupted)
        {
            AnimatorStateInfo state = GetEmoteState();
            float time = state.normalizedTime;
            if (state.tagHash == DisarmEmoteTag)
                weight = Mathf.InverseLerp(0.1f, 0.25f, time) * Mathf.InverseLerp(0.75f, 0.58f, time);
            else if (state.tagHash == EquipEmoteTag)
                weight = Mathf.InverseLerp(0.25f, 0.38f, time) * Mathf.InverseLerp(0.9f, 0.76f, time);
            weight = Mathf.SmoothStep(0f, 1f, weight);
        }

        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
        animator.SetIKRotationWeight(AvatarIKGoal.RightHand, weight);
        if (weight <= 0f) return;

        animator.SetIKPosition(AvatarIKGoal.RightHand,
            animator.GetIKPosition(AvatarIKGoal.RightHand) + animator.bodyRotation * axeHandoffHandOffset);
        animator.SetIKRotation(AvatarIKGoal.RightHand, animator.GetIKRotation(AvatarIKGoal.RightHand));
    }

    private float UpdateEmoteHandIKBlend()
    {
        AnimatorStateInfo state = GetEmoteState();
        int tag = state.tagHash;
        bool releaseLeftHand = !emoteInterrupted && (tag == DisarmEmoteTag
            || tag == ActionEmoteTag
            || (tag == EquipEmoteTag && state.normalizedTime < 0.8f));
        emoteHandIKBlend = Mathf.MoveTowards(emoteHandIKBlend, releaseLeftHand ? 0f : 1f, Time.deltaTime * 10f);
        return emoteHandIKBlend;
    }
}
