using UnityEngine;
using Photon.Pun;
using System;
using Random = UnityEngine.Random;

public partial class PlayerAnimationController : MonoBehaviourPun, IAnimNotify
{
    [Header("Animation Settings")]
    [SerializeField] private Animator animator; // 플레이어 애니메이터
    [SerializeField] private FirstPersonTweenAnimator firstPersonTweenAnimator; // 1인칭 도끼/아이템 트윈 애니메이터

    [Header("Camera Shake Settings")]
    [SerializeField] Camera playerCamera; // 플레이어 카메라
    [SerializeField] private float shakeStrength = 0.5f;
    [SerializeField] private float shakeDuration = 0.4f;
    [SerializeField] private int shakeFrequency = 10;


    [Header("Tween Animation Parts")]
    [SerializeField] Transform axeTransform; // 도끼 트랜스폼
    [SerializeField] Transform itemTransform; // 아이템 트랜스폼
    [SerializeField] MeshRenderer itemMeshRenderer; // 아이템 메시 렌더러
    int axeOriginalLayer;

    [Header("Item Use Animation Settings")]
    [SerializeField] Pose itemUsePoint; // 아이템이 이동할 위치

    [Header("IK Settings")]
    [SerializeField] private Transform leftHandTarget; // 도끼 자루의 왼손 타겟 위치
    [SerializeField] private Vector3 leftHandRotOffset = new Vector3(0f, 180f, 0f); // 손바닥/손등 뒤집힘 보정 회전 오프셋 (기본 180도)
    [SerializeField] private float leftHandWeight = 1.0f; // IK 적용 무게 (0~1)
    [SerializeField] private bool enableIK = true; // IK 사용 여부

    // 파라미터 해시화
    public static readonly int HashSpeedX = Animator.StringToHash("Speed_X");
    public static readonly int HashSpeedZ = Animator.StringToHash("Speed_Z");
    public static readonly int HashHitReady = Animator.StringToHash("HitReady");
    public static readonly int HashHit = Animator.StringToHash("Hit");

    int firstPersonLayer;

    private PlayerController playerController;
    private AIController aiController;

    private IAnimNotify animNotify;
    [SerializeField] bool isAI = false;
    private bool strikeQueued;
    private int queuedTurnIndex;
    private int queuedNonce;

    MaterialPropertyBlock itemMpb;

    private void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();

        if (TryGetComponent(out playerController))
        {
            // CharacterController and network transforms own the root, including during strikes.
            if (animator) animator.applyRootMotion = false;
            animNotify = playerController;
        }
        else if (TryGetComponent(out aiController))
        {
            animNotify = aiController;
            isAI = true;
        }

        if (itemTransform != null)
        {
            itemMpb = new MaterialPropertyBlock();
            itemTransform.gameObject.SetActive(false); // 아이템 트랜스폼 초기 비활성화
        }

        if (axeTransform != null)
        {
            firstPersonLayer = LayerMask.NameToLayer("FirstPersonItem"); // "FirstPerson" 레이어 인덱스 저장
            axeOriginalLayer = axeTransform.gameObject.layer; // 도끼의 원래 레이어 저장
        }

        InitializeEmote();

        Transform cameraAnimationPivot = null;
        if (playerCamera != null)
        {
            cameraAnimationPivot = playerCamera.transform.parent;
            if (cameraAnimationPivot != null && !cameraAnimationPivot.name.Contains("Pivot"))
            {
                cameraAnimationPivot = transform.Find("CameraHolder/CameraAnimationPivot");
            }
        }

        if (firstPersonTweenAnimator != null)
        {
            firstPersonTweenAnimator.Initialize(axeTransform, itemTransform, itemMeshRenderer, itemUsePoint, itemMpb, cameraAnimationPivot);
        }
    }

    // 이동 상태 업데이트 (컨트롤러에서 매 프레임 호출)
    public void UpdateMoveVisuals(float moveX, float moveZ, float deltaTime)
    {
        animator.SetFloat(HashSpeedX, moveX, 0.1f, deltaTime);
        animator.SetFloat(HashSpeedZ, moveZ, 0.1f, deltaTime);
    }

    // 입력 잠금 시 감쇠 없이 이동 애니메이션을 즉시 정지
    public void ResetMoveVisuals()
    {
        if (animator == null) return;

        animator.SetFloat(HashSpeedX, 0f);
        animator.SetFloat(HashSpeedZ, 0f);
    }

    // Hit 애니메이션 실행
    public void PlayHitAnimation()
    {
        // 전체(타인 화면 포함 및 로컬): 애니메이션 트리거
        BroadcastCommittedHit();
    }

    // 준비 자세 애니메이션 실행 (F Key Down 시점에 호출)
    public void PlayReadyAnimation()
    {
        // 전체(타인 화면 포함): HitReady = true
        photonView.RPC(nameof(RPC_SetHitReady), RpcTarget.All, true);
    }

    // 준비 자세 애니메이션 취소 (취소 키 입력 시 호출)
    public void CancelReadyAnimation()
    {
        // 전체(타인 화면 포함): HitReady = false
        photonView.RPC(nameof(RPC_SetHitReady), RpcTarget.All, false);
    }

    // 타격 애니메이션 (F Key Up 또는 2번째 F Key Down 시점에 호출)
    public void PlayStrikeAnimation()
    {
        // 전체(타인 화면 포함): 애니메이션 트리거
        BroadcastCommittedHit();
    }

    private void BroadcastCommittedHit()
    {
        var attack = isAI ? aiController.PendingAttack : playerController.PendingAttack;
        photonView.RPC(nameof(RPC_PlayHit), RpcTarget.All, attack.turnIndex, attack.clientNonce);
    }

    [PunRPC]
    private void RPC_SetHitReady(bool isReady)
    {
        if (animator == null) return;
        if (!isReady)
        {
            strikeQueued = false;
            animator.ResetTrigger(HashHit);
        }
        animator.SetBool(HashHitReady, isReady);
    }


    [PunRPC]
    private void RPC_PlayHit(int turnIndex, int nonce)
    {
        if (animator == null) return;
        queuedTurnIndex = turnIndex;
        queuedNonce = nonce;
        strikeQueued = true;
        animator.SetFloat(StrikeSpeed, WindupSpeed);
        // A fast second F can arrive before Idle has entered HitReady_Start.
        // Keep the path to that state open until the strike state consumes Hit.
        animator.SetBool(HashHitReady, true);
        animator.ResetTrigger(HashHit);
        animator.SetTrigger(HashHit);
    }

    public void OnStrikeAnimationEntered(int stateKey)
    {
        if (stateKey != 1 || !strikeQueued) return;
        strikeQueued = false;
        animator.SetBool(HashHitReady, false);
        swinging = true;
        strikeProgress = 0;
        impacted = false;
        embedded = false;
        loadTime = 0;
        impactHold = 0;
        swingSoundPlayed = false;
        tree = TreeStatus.Instance ? TreeStatus.Instance.DamageVisual : null;
    }

    private int embeddedRevision;

    // Anchor behind the cut face, in the moving trunk's coordinate system.
    private void EmbedBlade()
    {
        embeddedRevision = tree.Revision;
        if (!tree.TryContact(transform.position, out Vector3 notch)) return;
        Vector3 inward = Vector3.ProjectOnPlane(tree.Trunk.position - notch, Vector3.up).normalized;
        embeddedLocal = tree.Trunk.InverseTransformPoint(notch + inward * 0.045f);
        embedded = true;
    }

    private bool swinging;
    private bool impacted;
    private bool embedded;
    private Vector3 embeddedLocal;
    private TreeDamageVisual tree;
    private Vector3 contact;
    private bool hasContact;
    private static readonly int StrikeState = Animator.StringToHash("Hit_3H");
    private static readonly int StrikeSpeed = Animator.StringToHash("StrikeSpeed");
    private const float WindupSpeed = 0.85f;
    private const float LoadHold = 0.3f;
    // 내려치는 구간이 약 0.13초가 되어 궤적이 눈에 읽히는 속도
    private const float SwingSpeed = 1.9f;
    private float loadTime;
    private float impactHold;
    private bool swingSoundPlayed;
    // AS_ToolAxeVStree_Left_3H reaches the trunk at frame 39 of 147.
    private const float ImpactTime = 39f / 147f;
    private static readonly Vector3 BladeInPivot = new(-0.75f, 0.73f, -0.05f);

    private float strikeProgress;
    private float gazeWeight;
    private Vector3 gazePoint;

    private float GetStrikeSpeed(float progress)
    {
        // Slow almost to rest at the end of the windup. Time the hold independently
        // of the frame that first crosses the threshold, including at low frame rates.
        if (progress < 0.59f) return WindupSpeed;
        if (progress < 1f && loadTime < LoadHold)
        {
            loadTime += Time.deltaTime;
            return 0.075f;
        }
        if (progress < 1f) return SwingSpeed;
        // Pause only this animation state. The tree, particles and camera keep moving.
        if (impactHold < 0.06f)
        {
            impactHold += Time.deltaTime;
            return 0;
        }
        if (progress < 1.42f) return 0.9f;
        return 1.3f;
    }

    private void LateUpdate()
    {
        // 상대와 AI의 이모트에도 적용되도록 아래 return보다 먼저 호출한다.
        UpdateEmoteAxe();
        UpdateStrike();
        if (isAI || !firstPersonTweenAnimator || !playerCamera || !photonView.IsMine) return;
        bool preparing = strikeQueued || animator.GetBool(HashHitReady);
        if (preparing && !swinging)
        {
            tree = TreeStatus.Instance ? TreeStatus.Instance.DamageVisual : null;
            hasContact = tree && tree.TryContact(transform.position, out contact);
        }
        Vector3 bladeTarget = embedded && swinging && tree ? tree.Trunk.TransformPoint(embeddedLocal) : contact;
        firstPersonTweenAnimator.UpdateAxe(playerCamera, preparing,
            swinging ? strikeProgress : -1f, hasContact ? bladeTarget : (Vector3?)null);
    }

    private void UpdateStrike()
    {
        if (!swinging || !animator) return;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        if (state.shortNameHash != StrikeState && animator.IsInTransition(0))
            state = animator.GetNextAnimatorStateInfo(0);
        if (state.shortNameHash != StrikeState || strikeQueued)
        {
            swinging = false;
            return;
        }

        float time = state.normalizedTime;
        strikeProgress = time / ImpactTime;
        float playback = GetStrikeSpeed(strikeProgress);
        animator.SetFloat(StrikeSpeed, playback);
        if (playback == 0) strikeProgress = 1;
        if (!swingSoundPlayed && strikeProgress < 1 && loadTime >= LoadHold)
        {
            swingSoundPlayed = true;
            // The whoosh peaks 153 ms into the clip. Let it crest just before impact.
            if (!isAI && photonView.IsMine && AudioManager.Instance)
                AudioManager.Instance.PlaySfx3D("Whoosh", transform.position + Vector3.up * 1.4f,
                    startSeconds: 0f, volumeScale: 0.38f);
        }
        if (!impacted)
            hasContact = tree && tree.TryContact(transform.position, out contact);

        bool struck = !impacted && time >= ImpactTime;
        if (struck)
        {
            impacted = true;
            if (!IsImpactCurrent(queuedTurnIndex, queuedNonce)) return;
            if (hasContact && tree)
            {
                tree.Cut(contact);
                EmbedBlade();
            }
        }
        // 데미지가 도착해 칼자국이 깊어지면, 박힌 날도 그 깊이까지 따라 들어간다.
        else if (embedded && tree && tree.Revision != embeddedRevision && strikeProgress <= 1) EmbedBlade();

        if (hasContact && axeTransform && animator.isHuman)
        {
            Vector3 target = embedded && tree ? tree.Trunk.TransformPoint(embeddedLocal) : contact;
            float weight = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.12f, ImpactTime, time))
                         * Mathf.SmoothStep(1, 0, Mathf.InverseLerp(0.33f, 0.43f, time));
            var spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            if (spine && weight > 0)
            {
                Vector3 blade = axeTransform.TransformPoint(BladeInPivot);
                float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(blade - spine.position, Vector3.up),
                    Vector3.ProjectOnPlane(target - spine.position, Vector3.up), Vector3.up);
                spine.rotation = Quaternion.AngleAxis(Mathf.Clamp(yaw, -55, 55) * weight, Vector3.up) * spine.rotation;
                Vector3 offset = target - axeTransform.TransformPoint(BladeInPivot);
                var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                hips.position += Vector3.ClampMagnitude(offset, 0.45f) * weight;
            }
        }

        if (!struck) return;
        if (isAI)
        {
            PlayLocalTreeHitEffect();
            PlayLocalHitSound();
            aiController?.RequestAttackAtImpact();
        }
        else FirstPersonAxeHit();
    }
    private bool IsImpactCurrent(int turnIndex, int nonce)
    {
        if (!isActiveAndEnabled || !PhotonNetwork.InRoom ||
            PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex) != turnIndex ||
            PhotonPropertyHelper.GetRoomProp<GamePhaseValue>(RoomPropKeys.GamePhase) == GamePhaseValue.END) return false;
        // Remote characters only play presentation; the owning controller sends damage.
        if (!isAI && !photonView.IsMine) return true;
        var attack = isAI ? aiController.PendingAttack : playerController.PendingAttack;
        return attack.turnIndex == turnIndex && attack.clientNonce == nonce;
    }

    // 애니메이션 이벤트로부터 호출되는 함수
    public void OnAnimStateExit(int stateKey)
    {
        // IAnimNotify에 종료 사실을 알림
        animNotify?.OnAnimStateExit(stateKey);
    }

    public void FirstPersonAxeHit()
    {
        PlayLocalTreeHitEffect();

        Vector3 hitPos = hasContact ? contact : axeTransform ? axeTransform.TransformPoint(BladeInPivot) : transform.position;
        Quaternion hitRot = Quaternion.LookRotation(-transform.forward);
        if (photonView.IsMine)
        {
            VFXManager.Instance.PlayPredefinedEffect(VFXManager.VFXIndex.Hit_Tree, hitPos, hitRot);

            DamageTextManager.instance?.CacheLocalHitPoint(hitPos);

            playerController?.RequestAttackAtImpact();
        }

        if (photonView.IsMine && firstPersonTweenAnimator)
            firstPersonTweenAnimator.PlayImpact(shakeStrength, shakeDuration, shakeFrequency);

        // 플레이어인 경우에만 타격 소리 트리거
        if (!isAI && photonView.IsMine)
        {
            photonView.RPC(nameof(RPC_PlayHitSound), RpcTarget.All);
        }
    }

    private void PlayLocalTreeHitEffect()
    {
        if (TreeStatus.Instance == null) return;

        TreeHitEffect treeHitEffect = TreeHitEffect.instance;
        if (treeHitEffect == null) return;

        Vector3 hitDirection = treeHitEffect.transform.position - transform.position;
        treeHitEffect.PlayHit(hitDirection);
    }

    [PunRPC]
    public void RPC_PlayHitSound()
    {
        PlayLocalHitSound();
    }

    private void PlayLocalHitSound()
    {
        if (TreeStatus.Instance != null && AudioManager.Instance != null)
        {
            // chopping_wood.ogg has 191 ms of lead-in before its first transient.
            AudioManager.Instance.PlaySfx3D("hit_wood", hasContact ? contact : TreeStatus.Instance.transform.position,
                minDistance: 1.5f, startSeconds: 0.185f);
        }
    }

    public void UseItemAnimation(Transform itemSlotTransform, ItemClass currentItemClass, Texture itemTexture, Action onComplete)
    {
        if (!isAI && photonView.IsMine && firstPersonTweenAnimator != null)
        {
            firstPersonTweenAnimator.PlayUseItemAnimation(itemSlotTransform, currentItemClass, itemTexture, onComplete);
        }
        else
        {
            // AI이거나 타인의 화면이면 즉시 콜백을 처리하여 동기화
            onComplete?.Invoke();
        }
    }

    private void OnAnimatorIK(int layerIndex)
    {
        if (animator == null) return;

        if (layerIndex == 0 && animator.isHuman)
        {
            bool aiming = strikeQueued || animator.GetBool(HashHitReady) || (swinging && strikeProgress < 2.15f);
            if (aiming && swinging && hasContact)
                gazePoint = contact;
            else if (aiming)
                aiming = TreeStatus.Instance && TreeStatus.Instance.DamageVisual &&
                         TreeStatus.Instance.DamageVisual.TryContact(transform.position, out gazePoint);

            // Settle the chest and head on the cut, then keep watching as the blade comes free.
            gazeWeight = Mathf.MoveTowards(gazeWeight, aiming ? 1f : 0f, Time.deltaTime * 2.5f);
            float chest = swinging ? 0.16f * Mathf.Clamp01(1 - strikeProgress * 2) : 0.16f;
            animator.SetLookAtWeight(Mathf.SmoothStep(0, 1, gazeWeight), chest, 0.8f, 1f, 0.55f);
            animator.SetLookAtPosition(gazePoint);
        }

        ApplyAxeHandoffHandOffset();

        float handBlend = UpdateEmoteHandIKBlend();
        float handWeight = enableIK ? leftHandWeight * handBlend : 0f;
        if (leftHandTarget != null && handWeight > 0f)
        {
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, handWeight);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, handWeight);
            animator.SetIKPosition(AvatarIKGoal.LeftHand, leftHandTarget.position);

            Quaternion targetRotation = leftHandTarget.rotation * Quaternion.Euler(leftHandRotOffset);
            animator.SetIKRotation(AvatarIKGoal.LeftHand, targetRotation);
        }
        else
        {
            animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftHand, 0f);
        }
    }
}