using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using DigitalRuby.WeatherMaker;

public class CameraSwitchManager : MonoBehaviour
{
    public static CameraSwitchManager Instance;
    private void Awake()
    {
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        SetOnly(mainCamera);
    }

    public Camera mainCamera;
    public Camera branchCamera;
    public Camera woodLogMinigameCamera;

    [Header("Runtime Assigned")]
    [SerializeField] private Camera playerCamera;
    private Camera emoteCamera;
    private WeatherMakerScript emoteWeatherMaker;
    private Transform emoteTarget;
    private float emoteYaw;
    private float emotePitch;
    private readonly RaycastHit[] emoteCameraHits = new RaycastHit[16];

    public bool IsEmoteCameraActive => emoteCamera != null && emoteCamera.isActiveAndEnabled;

    public bool IsPlayerCameraActive(Camera camera) =>
        camera != null && camera == playerCamera && camera.isActiveAndEnabled;

    // Player가 스폰된 뒤 자기 카메라를 등록하는 함수
    public void RegisterPlayerCamera(Camera cam)
    {
        playerCamera = cam;

        // 기본 상태는 플레이어 카메라 ON
        SetCameraState(playerCamera, false);
        SetCameraState(emoteCamera, false);
    }

    public void TurnOffAllCam()
    {
        SetCameraState(mainCamera, false);
        SetCameraState(branchCamera, false);
        SetCameraState(woodLogMinigameCamera, false);
        SetCameraState(playerCamera, false);
        SetCameraState(emoteCamera, false);
    }

    //메인 카메라를 켜고 끄는 함수
    public void GameCameraToggle(bool toggle)
    {
        if (toggle) SetCameraState(emoteCamera, false);
        SetCameraState(mainCamera, toggle);
    }

    public void BranchCameraOn()
    {
        SetOnly(branchCamera);
    }

    public void MainCameraOn()
    {
        SetOnly(mainCamera);
    }

    public void PlayerCameraOn()
    {
        if (playerCamera == null) return;
        SetOnly(playerCamera);
    }

    public void Off_ExceptPlayerCam()
    {
        SetOnly(playerCamera);
    }

    public void Player_to_LogMiniGame()
    {
        SetOnly(woodLogMinigameCamera);
    }

    public void LogMiniGame_to_Player()
    {
        SetOnly(playerCamera);
    }

    public bool TryBeginEmoteCamera(Camera source, Transform target)
    {
        //전환 가능한지 체크
        if (!IsPlayerCameraActive(source) || target == null) return false;

        //이모트 카메라가 없다면 생성
        if (emoteCamera == null)
        {
            var cameraObject = new GameObject("Emote Orbit Camera");
            cameraObject.transform.SetParent(transform, false);
            emoteCamera = cameraObject.AddComponent<Camera>();
            emoteCamera.enabled = false;
            cameraObject.AddComponent<AudioListener>().enabled = false;
        }

        //1인칭 카메라 설정 복사해서 적용
        emoteCamera.CopyFrom(source);
        SetCameraState(emoteCamera, false);
        emoteCamera.cullingMask &= ~LayerMask.GetMask("FirstPersonItem");
        var emoteData = emoteCamera.GetUniversalAdditionalCameraData();
        SetEmoteRenderer(emoteData);
        if (source.TryGetComponent(out UniversalAdditionalCameraData sourceData))
        {
            emoteData.renderPostProcessing = sourceData.renderPostProcessing;
            emoteData.volumeLayerMask = sourceData.volumeLayerMask;
        }

        //카메라 위치 잡고 화면 전환
        emoteTarget = target;
        emoteYaw = target.eulerAngles.y;
        emotePitch = 12f;
        UpdateEmoteCamera(Vector2.zero);
        SetOnly(emoteCamera);
        return true;
    }

    private void SetEmoteRenderer(UniversalAdditionalCameraData cameraData)
    {
        int rendererIndex = -1;
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
        {
            var renderers = pipeline.rendererDataList;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].name == "WeatherMakerURPForwardRenderer")
                {
                    rendererIndex = i;
                    break;
                }
            }
        }

        cameraData.SetRenderer(rendererIndex);
        if (rendererIndex < 0) return;

        if (emoteWeatherMaker == null) emoteWeatherMaker = FindFirstObjectByType<WeatherMakerScript>();
        if (emoteWeatherMaker != null && !emoteWeatherMaker.AllowCameras.Contains(emoteCamera))
            emoteWeatherMaker.AllowCameras.Add(emoteCamera);
    }

    private void OnDestroy()
    {
        if (emoteWeatherMaker != null) emoteWeatherMaker.AllowCameras.Remove(emoteCamera);
    }

    //이모트 회전에서 3인칭 카메라 회전 구현
    public void UpdateEmoteCamera(Vector2 lookDelta)
    {
        if (emoteCamera == null || emoteTarget == null) return;

        const float orbitDistance = 3f;
        const float collisionRadius = 0.2f;
        emoteYaw = Mathf.Repeat(emoteYaw + lookDelta.x, 360f);
        emotePitch = Mathf.Clamp(emotePitch + lookDelta.y, -20f, 65f);

        Vector3 pivot = emoteTarget.position + Vector3.up * 1.35f;
        Quaternion rotation = Quaternion.Euler(emotePitch, emoteYaw, 0f);
        Vector3 direction = rotation * Vector3.back;
        float distance = orbitDistance;
        PhysicsScene physicsScene = emoteTarget.gameObject.scene.GetPhysicsScene();

        //카메라가 회전 중에 벽이랑 부딪히면 카메라를 캐릭터 쪽으로 당기는 연산
        int hits = physicsScene.SphereCast(pivot, collisionRadius, direction, emoteCameraHits,
            orbitDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits; i++)
        {
            RaycastHit hit = emoteCameraHits[i];
            if (!hit.collider.transform.IsChildOf(emoteTarget))
                distance = Mathf.Min(distance, Mathf.Max(0.05f, hit.distance - 0.05f));
        }

        emoteCamera.transform.SetPositionAndRotation(pivot + direction * distance, rotation);
    }

    public void EndEmoteCamera(bool restorePlayerCamera)
    {
        emoteTarget = null;
        if (!IsEmoteCameraActive) return;
        if (restorePlayerCamera && playerCamera != null)
            SetOnly(playerCamera);
        else
            SetCameraState(emoteCamera, false);
    }

    private void SetOnly(Camera targetCamera)
    {
        SetCameraState(mainCamera, false);
        SetCameraState(branchCamera, false);
        SetCameraState(woodLogMinigameCamera, false);
        SetCameraState(playerCamera, false);
        SetCameraState(emoteCamera, false);

        if (targetCamera == null)
        {
            Debug.LogWarning(
                "[CameraSwitchManager] 전환할 카메라가 없습니다.");
            return;
        }

        SetCameraState(targetCamera, true);
    }

    private static void SetCameraState(
        Camera targetCamera,
        bool active)
    {
        if (targetCamera == null)
        {
            return;
        }

        targetCamera.enabled = active;

        AudioListener[] listeners =
            targetCamera.GetComponentsInChildren<AudioListener>(true);

        foreach (AudioListener listener in listeners)
        {
            listener.enabled = active;
        }
    }
}
