using System.Collections.Generic;
using Option;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

public partial class PlayerController
{
    private enum LocalEmoteState { None, Selecting, Requested, Viewing }

    private LocalEmoteState emoteState;
    private EmoteWheelCanvasController emoteWheel;
    private readonly Dictionary<Renderer, ShadowCastingMode> emoteBodyRenderers = new();
    private Room emoteRoom;
    private int emoteTurnIndex;
    private int emoteTurnActor;
    private int emoteRequestFrame;
    private int emoteFinishFrame = -1;
    private CursorLockMode previousEmoteCursorLock;
    private bool previousEmoteCursorVisible;

    public bool TryStartEmote(string emoteId)
    {
        return emoteState == LocalEmoteState.None && QueueEmote(emoteId);
    }

    private bool CanUseEmote()
    {
        var cameraManager = CameraSwitchManager.Instance;
        return photonView.IsMine && isGrounded && moveInput.sqrMagnitude <= 0.01f && currentSpeed <= 0.05f
            && !EmoteIsBlocked() && IsEmotePhaseAllowed()
            && cameraManager != null && cameraManager.IsPlayerCameraActive(cam)
            && KeyInteractManager.Instance != null && animationController != null;
    }

    private bool QueueEmote(string emoteId)
    {
        if (!CanUseEmote() || !animationController.TryPlayEmote(emoteId)) return false;

        CloseEmoteWheel();
        emoteState = LocalEmoteState.Requested;
        emoteRequestFrame = Time.frameCount;
        CaptureEmoteInput();
        return true;
    }

    //이모트 휠 활성화 함수
    private bool TryOpenEmoteWheel()
    {
        var wheel = EmoteWheelCanvasController.instance;
        //이모트 사용 가능한지 판단하고, 이모트 휠 열기 시도
        if (wheel == null || !CanUseEmote() || KeyInteractManager.Instance.AreEmoteInputsCaptured
            || animationController.IsEmotePlaying || animationController.HasPendingEmote
            || !wheel.TryOpen()) return false;

        //이모트 상태를 Selecting 으로 변경
        emoteWheel = wheel;
        emoteState = LocalEmoteState.Selecting;
        CaptureEmoteInput();
        return true;
    }

    private void CaptureEmoteInput()
    {
        emoteRoom = PhotonNetwork.CurrentRoom;
        if (emoteRoom != null)
        {
            emoteTurnIndex = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);
            emoteTurnActor = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurnActor);
        }
        KeyInteractManager.Instance.BeginEmoteInputCapture(this);
        ResetInputState();
        ResetMotionState();
    }

    private bool UpdateEmote()
    {
        Keyboard keyboard = Keyboard.current;
        InputAction emoteAction = KeyInteractManager.Instance?.EmoteAction;
        //현재 이모트 상태가 아니고
        if (emoteState == LocalEmoteState.None)
        {
            //이모트 키(기본 B, 옵션에서 변경 가능)가 이번 프레임에 눌린 경우, 이모트 휠 활성화를 시도한다.
            if (emoteAction?.WasPressedThisFrame() == true) return TryOpenEmoteWheel();
            if (keyboard == null) return false;
            //f8키가 눌린 경우 경례 이모트 시작(임시)
            return keyboard.f8Key.wasPressedThisFrame && TryStartEmote("emote_salute");
        }

        var cameraManager = CameraSwitchManager.Instance;
        bool sameRoom = emoteRoom == PhotonNetwork.CurrentRoom;
        bool phaseAllowsPlayerCamera = sameRoom && IsEmotePhaseAllowed();
        bool turnChanged = sameRoom && emoteRoom != null
            && (emoteTurnIndex != PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex)
                || emoteTurnActor != PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurnActor));
        bool cameraTaken = cameraManager == null || (emoteState == LocalEmoteState.Viewing
            ? !cameraManager.IsEmoteCameraActive
            : !cameraManager.IsPlayerCameraActive(cam));
        if (EmoteIsBlocked() || !phaseAllowsPlayerCamera || turnChanged || cameraTaken)
        {
            FinishEmote(cancelAnimation: true, restorePlayerCamera: phaseAllowsPlayerCamera && !cameraTaken);
            return true;
        }

        //현재 이모트 휠에서 선택 중이면
        if (emoteState == LocalEmoteState.Selecting)
        {
            //이모트 휠의 가상 포인터 계산
            UpdateEmoteWheel(keyboard, emoteAction);
            return true;
        }

        if (EmoteCancelPressed(keyboard))
        {
            FinishEmote(cancelAnimation: true, restorePlayerCamera: true);
            return true;
        }

        //이모트 요청이 발생했을 때
        if (emoteState == LocalEmoteState.Requested)
        {
            //이모트 재생이 시작되었다면
            if (animationController.IsEmotePlaying)
            {
                //3인칭 카메라 키고
                if (cameraManager.TryBeginEmoteCamera(cam, transform))
                {
                    //이모트 상태를 viewing으로 변경
                    emoteState = LocalEmoteState.Viewing;
                    //커서 활성화
                    previousEmoteCursorLock = Cursor.lockState;
                    previousEmoteCursorVisible = Cursor.visible;
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                    //몸 보이게 처리 
                    SetEmoteBodyVisible(true);
                }
                //3인칭 카메라 켜기 실패한 경우 이모트 종료
                else
                {
                    FinishEmote(cancelAnimation: true, restorePlayerCamera: false);
                }
            }
            else if (!animationController.HasPendingEmote || Time.frameCount - emoteRequestFrame > 1)
            {
                FinishEmote(cancelAnimation: true, restorePlayerCamera: false);
            }
        }
        else if (!animationController.IsEmotePlaying)
        {
            FinishEmote(cancelAnimation: false, restorePlayerCamera: true);
        }

        return true;
    }

    private void UpdateEmoteWheel(Keyboard keyboard, InputAction emoteAction)
    {
        if (emoteWheel == null || !emoteWheel.IsOpen || keyboard == null || emoteAction == null || keyboard.escapeKey.wasPressedThisFrame)
        {
            ResolveEmoteWheel(confirm: false);
            return;
        }

        //마우스의 현재 이동량을 전송
        emoteWheel.MoveSelection(Mouse.current?.delta.ReadValue() ?? Vector2.zero);
        if (!emoteAction.IsPressed()) //이모트 키가 현재 프레임에 떼진 경우에만 선택을 확정
            ResolveEmoteWheel(confirm: emoteAction.WasReleasedThisFrame());
    }

    private void ResolveEmoteWheel(bool confirm)
    {
        //떼진 시점에서 이모트 휠 가상 마우스 포인터가 가리키고 있는 이모트에 대해서 재생 시도
        if (confirm && emoteWheel.SelectedEmoteId != null && QueueEmote(emoteWheel.SelectedEmoteId)) return;
        FinishEmote(cancelAnimation: false, restorePlayerCamera: false);
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus && emoteState == LocalEmoteState.Selecting)
            ResolveEmoteWheel(confirm: false);
    }

    private void CloseEmoteWheel()
    {
        if (emoteWheel != null) emoteWheel.Close();
        emoteWheel = null;
    }

    //(임시)f8를 제외한 키가 새로 눌리면 이모트를 취소한다.
    private bool EmoteCancelPressed(Keyboard keyboard)
    {
        if (keyboard == null || Time.frameCount == emoteRequestFrame) return false;
        foreach (var key in keyboard.allKeys)
        {
            if (key.keyCode != Key.F8 && key.wasPressedThisFrame) return true;
        }
        return false;
    }

    private bool UpdateEmoteCamera()
    {
        //이모트가 끝난 시점에 CameraRotation()을 한번 씹어서 다음 프레임부터 마우스로 회전을 통제할 수 있도록 하기
        if (emoteState == LocalEmoteState.None) return emoteFinishFrame == Time.frameCount;

        if (emoteState == LocalEmoteState.Viewing && CameraSwitchManager.Instance != null)
        {
            Vector2 look = Mouse.current?.delta.ReadValue() ?? Vector2.zero;
            var settings = OptionManager.Instance?.settingData;
            look *= mouseSensitivity * (settings?.mouseSensitivity ?? 1f);
            if (settings?.invertY != true) look.y = -look.y;
            CameraSwitchManager.Instance.UpdateEmoteCamera(look);
        }
        return true;
    }

    //이모트 이벤트 마무리 처리
    private void FinishEmote(bool cancelAnimation, bool restorePlayerCamera)
    {
        if (emoteState == LocalEmoteState.None) return;

        //이모트 선텍이 마무리 된 경우, 이모트 휠 UI를 닫는다.
        if (emoteState == LocalEmoteState.Selecting) CloseEmoteWheel();
        else if (cancelAnimation) animationController?.CancelEmote();
        if (emoteState == LocalEmoteState.Viewing)
        {
            CameraSwitchManager.Instance?.EndEmoteCamera(restorePlayerCamera);
            SetEmoteBodyVisible(false);
            if (Cursor.lockState == CursorLockMode.Locked && !Cursor.visible)
            {
                Cursor.lockState = previousEmoteCursorLock;
                Cursor.visible = previousEmoteCursorVisible;
            }
        }

        KeyInteractManager.Instance?.EndEmoteInputCapture(this);
        emoteState = LocalEmoteState.None;
        emoteRoom = null;
        emoteFinishFrame = Time.frameCount;
        ResetInputState();
    }

    private void RegisterEmoteBodyRenderer(Renderer renderer)
    {
        if (!emoteBodyRenderers.ContainsKey(renderer))
            emoteBodyRenderers.Add(renderer, renderer.shadowCastingMode);
        renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
    }

    //이모트 실행 시 몸 보이게 하기
    private void SetEmoteBodyVisible(bool visible)
    {
        foreach (var entry in emoteBodyRenderers)
        {
            if (entry.Key != null)
                entry.Key.shadowCastingMode = visible ? entry.Value : ShadowCastingMode.ShadowsOnly;
        }
    }

    private bool IsEmotePhaseAllowed() =>
        TurnManager.Instance?.isUpgradePhase != true
        && (!PhotonNetwork.InRoom || PhotonPropertyHelper.GetRoomProp<GamePhaseValue>(RoomPropKeys.GamePhase) == GamePhaseValue.DAY);

    //이모트가 플레이 되면 안되는 상황들 정의
    private bool EmoteIsBlocked() =>
        inputLocked || WhileAnimation || isPreparingTreeCut || attackCommitPending || treeStrikeActive
        || TimeManager.instance?.ForceToHit == true || IsBlockingMenuOpen()
        || LockpickController.instance?.IsGameActive() == true || WoodChopController.instance?.isPlaying == true;

    //관련 UI가 켜져있으면 이모트 플레이하지 않음
    private static bool IsBlockingMenuOpen() =>
        ItemOfferCanvasController.instance?.isOfferPanelOpened == true
        || ItemSelectionController.instance?.IsItemSelectionActivated == true
        || SettingCanvasController.instance?.IsSettingPanelOpened == true
        || BettingSystemController.instance?.BettingSystemActivated == true
        || GuideBookUIController.Instance?.IsOpen == true
        || TutorialGuideController.Instance?.IsModalOpen == true;
}
