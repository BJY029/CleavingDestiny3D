using UnityEngine;
using Photon.Pun;
using PrimeTween;
using Cysharp.Threading.Tasks;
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

    [Header("AI Sound Settings")]
    [SerializeField] private float aiHitSoundDelay = 0.4f; // AI 타격음 지연 시간 (초)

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

    public void UpdateCamera(Vector2 lookDelta)
    {
        // Sway 제거: 필요 시 시점 회전이나 추가 연출 확장용 빈 메서드 유지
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

    [Header("Hit Timing Settings")]
    [SerializeField] private float playerHitSoundDelay = 0.35f; // 플레이어 타격음 및 임팩트 지연 시간 (초)

    [PunRPC]
    private void RPC_PlayHit(int turnIndex, int nonce)
    {
        if (animator == null) return;
        queuedTurnIndex = turnIndex;
        queuedNonce = nonce;
        strikeQueued = true;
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
        int turnIndex = queuedTurnIndex;
        int nonce = queuedNonce;

        if (isAI)
        {
            PlayAIImpactAsync(turnIndex, nonce).Forget();
        }
        else
        {
            // 플레이어: 3인칭 타격 애니메이션의 도끼 타격 타이밍에 맞춰 소리 및 타격 이펙트 재생
            PlayPlayerImpactAsync(turnIndex, nonce).Forget();
        }
    }

    private async UniTaskVoid PlayPlayerImpactAsync(int turnIndex, int nonce)
    {
        try
        {
            await UniTask.Delay(TimeSpan.FromSeconds(playerHitSoundDelay), cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException) { return; }

        if (!IsImpactCurrent(turnIndex, nonce)) return;
        FirstPersonAxeHit();
    }

    private async UniTaskVoid PlayAIImpactAsync(int turnIndex, int nonce)
    {
        try
        {
            // 지정된 시간만큼 대기 (애니메이션 휘두르는 시간에 맞춤)
            await UniTask.Delay(TimeSpan.FromSeconds(aiHitSoundDelay), cancellationToken: this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException) { return; }

        if (!IsImpactCurrent(turnIndex, nonce)) return;
        PlayLocalTreeHitEffect();
        PlayLocalHitSound();

        aiController?.RequestAttackAtImpact();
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

        Vector3 hitPos = axeTransform != null ? axeTransform.position :
            (TreeStatus.Instance != null ? TreeStatus.Instance.transform.position : transform.position + transform.forward);
        Quaternion hitRot = Quaternion.LookRotation(-transform.forward);

        // 타격 이펙트 및 대미지 요청 (로컬 플레이어)
        if (photonView.IsMine)
        {
            if (playerCamera != null && Physics.Raycast(
                playerCamera.transform.position,
                playerCamera.transform.forward,
                out RaycastHit treeHit,
                6f,
                LayerMask.GetMask("Tree")))
            {
                hitPos = treeHit.point + treeHit.normal * 0.1f;
                hitRot = Quaternion.LookRotation(treeHit.normal);
            }

            VFXManager.Instance.PlayPredefinedEffect(VFXManager.VFXIndex.Hit_Tree, hitPos, hitRot);

            DamageTextManager.instance?.CacheLocalHitPoint(hitPos);

            playerController?.RequestAttackAtImpact();
        }

        if (playerCamera != null)
        {
            Tween.ShakeLocalPosition(playerCamera.transform,
                strength: new Vector3(shakeStrength, shakeStrength, 0f),
                duration: shakeDuration,
                frequency: shakeFrequency);
        }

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
            AudioManager.Instance.PlaySfx3D("hit_wood", TreeStatus.Instance.transform.position);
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
