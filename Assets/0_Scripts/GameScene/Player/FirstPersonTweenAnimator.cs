using UnityEngine;
using PrimeTween;
using System;

public class FirstPersonTweenAnimator : MonoBehaviour
{
    // PlayerAnimationController로부터 전달받을 참조 변수들
    private Transform itemTransform;
    private MeshRenderer itemMeshRenderer;
    private Pose itemUsePoint;
    private MaterialPropertyBlock itemMpb;
    private Transform visual;
    private Transform hand;
    private Transform viewPivot;
    private Pose pivotRest;
    private Vector3 previousPosition;
    private Quaternion previousRotation;
    private Vector2 sway;
    private float speed;
    private float stride;
    private Pose handPose;
    private bool inFirstPerson;
    private float ready;
    private float lower;
    private float lastProgress = -1f;
    private float impactAge;
    private float impactDuration;
    private float impactStrength;
    private float impactFrequency;
    private bool aligned;
    private Vector3 impactLocal;
    private Vector3 bladeOffset;
    private Quaternion modelRotation;
    private Transform skin;

    // Tween 제어용 시퀀스
    private Sequence actionSequence;

    private bool isPerformingAction = false;
    private bool isInitialized = false;

    public void Initialize(Transform axe, Transform item, MeshRenderer itemMesh, Pose usePoint, MaterialPropertyBlock mpb, Transform cameraPivot)
    {
        itemTransform = item;
        itemMeshRenderer = itemMesh;
        itemUsePoint = usePoint;
        itemMpb = mpb;
        viewPivot = cameraPivot;
        if (viewPivot) pivotRest = new Pose(viewPivot.localPosition, viewPivot.localRotation);
        if (axe && axe.GetComponentInParent<PlayerAxeSkinController>(true) is { } skins)
        {
            visual = skins.VisualRoot;
            if (visual)
            {
                hand = visual.parent;
                handPose = new Pose(visual.localPosition, visual.localRotation);
            }
        }

        isInitialized = true;
    }

    // The basic axe has a Y handle and a Z cutting edge. The other skins use Z and X.
    private void BindSkin(Transform current)
    {
        skin = current;
        var filter = skin.GetComponentInChildren<MeshFilter>();
        if (!filter || !filter.sharedMesh) return;
        var bounds = filter.sharedMesh.bounds;
        bool basic = bounds.size.y > bounds.size.z;
        Vector3 edge = basic ? Vector3.forward : Vector3.right;
        Vector3 handle = basic ? Vector3.up : Vector3.forward;
        Vector3 tip = bounds.center + handle * (basic ? 0.5f : 0.52f)
                    + Vector3.Scale(edge, bounds.extents);
        bladeOffset = visual.InverseTransformPoint(filter.transform.TransformPoint(tip));
        Quaternion axes = Quaternion.LookRotation(edge, handle);
        modelRotation = Quaternion.Inverse(Quaternion.Inverse(visual.rotation) * filter.transform.rotation * axes);
    }

    private void OnDisable() => RestoreAxe();

    private void RestoreAxe()
    {
        if (!inFirstPerson) return;
        if (visual && hand)
        {
            visual.SetParent(hand, false);
            visual.SetLocalPositionAndRotation(handPose.position, handPose.rotation);
        }
        if (viewPivot) viewPivot.SetLocalPositionAndRotation(pivotRest.position, pivotRest.rotation);
        speed = ready = lower = 0;
        sway = Vector2.zero;
        inFirstPerson = false;
        lastProgress = -1f;
        impactDuration = 0;
        aligned = false;
    }

    public void PlayImpact(float strength, float duration, float frequency)
    {
        impactAge = 0;
        impactDuration = duration;
        impactStrength = strength;
        impactFrequency = frequency;
    }

    private void UpdateMotion(float dt)
    {
        Vector3 delta = transform.position - previousPosition;
        delta.y = 0;
        previousPosition = transform.position;
        float travel = delta.magnitude;
        // Ignore teleports into the interaction stance.
        float measured = dt > 0 && travel <= dt * 8f ? travel / dt : 0;
        speed = Mathf.Lerp(speed, measured, 1 - Mathf.Exp(-10 * dt));
        // One cycle spans two steps. Sprinting lengthens the stride more than it speeds it up.
        float cadence = Mathf.Lerp(0.58f, 0.82f, Mathf.InverseLerp(2.5f, 6f, speed));
        stride = Mathf.Repeat(stride + dt * cadence * Mathf.PI * 2, Mathf.PI * 2);
        float walk = Mathf.Clamp01(speed / 2.5f) * (1 - ready);
        float step = -Mathf.Cos(stride * 2);
        float side = Mathf.Sin(stride);
        Quaternion rotation = viewPivot.parent.rotation;
        Vector3 turn = (Quaternion.Inverse(previousRotation) * rotation) * Vector3.forward;
        previousRotation = rotation;
        Vector2 lag = Vector2.ClampMagnitude(new Vector2(-turn.x, -turn.y) / Mathf.Max(dt, 0.001f), 4);
        sway = Vector2.Lerp(sway, lag * 0.019f, 1 - Mathf.Exp(-9 * dt));

        Vector3 bob = new Vector3(side * 0.007f, step * 0.008f, 0) * walk;
        viewPivot.SetLocalPositionAndRotation(pivotRest.position + bob,
            pivotRest.rotation * Quaternion.Euler(0, 0, -0.22f * side * walk));
    }

    // Right-hand samples from AS_ToolAxeVStree_Right_3H at 60 Hz, relative to frame 36.
    // Use the clip's lateral and vertical timing, scaled into the first-person view.
    private static readonly AnimationCurve HandAcross = SampleCurve(
        (0, 0.27f), (9, 0.33f), (15, 0.38f), (21, 0.41f), (24, 0.33f),
        (27, 0.19f), (30, 0.09f), (33, 0.02f), (36, 0));
    private static readonly AnimationCurve HandHeight = SampleCurve(
        (0, 0.17f), (6, 0.26f), (12, 0.39f), (16, 0.42f), (21, 0.38f),
        (24, 0.24f), (27, 0.11f), (30, 0.05f), (33, 0), (36, 0));

    // The head travels outward after the hands start returning.
    private static readonly AnimationCurve SwingRoll = SampleCurve(
        (0, -16), (8, -20), (16, -39), (21, -57), (24, -65), (26, -68),
        (28, -66), (31, -50), (34, -23), (36, 0));

    // The head drops under its own weight before the hands raise it past the sight line.
    private static readonly AnimationCurve ReadyHeight = SampleCurve(
        (0, 0), (0.18f, -0.075f), (0.41f, -0.035f), (0.78f, 0.085f), (1, 0));
    private static readonly AnimationCurve ReadyRoll = SampleCurve(
        (0, 0), (0.26f, 11), (0.65f, -12), (0.86f, -4), (1, 0));

    private static AnimationCurve SampleCurve(params (float frame, float value)[] samples)
    {
        var curve = new AnimationCurve();
        foreach (var sample in samples) curve.AddKey(new Keyframe(sample.frame, sample.value));
        for (int i = 1; i < curve.length - 1; i++) curve.SmoothTangents(i, 0);
        return curve;
    }
    // Progress is measured in units of time to contact, shared with the third-person clip.
    public void UpdateAxe(Camera view, bool preparing, float progress, Vector3? contact)
    {
        if (!visual || !viewPivot || !view.isActiveAndEnabled || !isActiveAndEnabled || visual.childCount == 0)
        {
            RestoreAxe();
            return;
        }

        var current = visual.GetChild(visual.childCount - 1);
        if (skin != current) BindSkin(current);
        var cameraTransform = view.transform;
        if (!inFirstPerson)
        {
            previousPosition = transform.position;
            previousRotation = viewPivot.parent.rotation;
            visual.SetParent(cameraTransform, false);
            inFirstPerson = true;
        }
        float dt = Time.deltaTime;
        bool raising = preparing || progress >= 0 && progress < 1;
        ready = Mathf.MoveTowards(ready, raising ? 1 : 0, dt * (raising ? 1.25f : 2.5f));
        lower = Mathf.MoveTowards(lower, isPerformingAction ? 1 : 0, dt * 6f);
        UpdateMotion(dt);
        float lift = Mathf.SmoothStep(0, 1, ready);
        float breath = Mathf.Sin(Time.time * 2.4f);
        float drift = Mathf.Sin(Time.time * 1.2f);
        float walk = Mathf.Clamp01(speed / 2.5f) * 0.58f;
        float side = Mathf.Sin(stride - 0.55f) * walk;
        float step = Mathf.Sin(2 * stride - 0.8f) * walk;
        Vector3 rest = new(0.36f + 0.024f * drift + 0.075f * side + sway.x,
            -0.09f + 0.031f * breath + 0.064f * step + sway.y, 0.66f + 0.045f * side);
        Quaternion restAngle = Quaternion.Euler(8 + 3 * breath + 6 * step, -42 + 9 * side, -14 + 4 * drift + 8 * side);

        // Capture the target in the neutral view, before the camera starts its turn.
        if (progress < 0 && !preparing) aligned = false;
        if (!aligned && (preparing || progress >= 0))
        {
            impactLocal = contact.HasValue ? cameraTransform.InverseTransformPoint(contact.Value)
                                           : new Vector3(0.41f, -0.28f, 1.13f);
            aligned = contact.HasValue || progress >= 0;
        }

        // On a quick second press, complete the raise during the first part of the turn.
        if (progress >= 0 && progress < 1)
        {
            ready = Mathf.Max(ready, Mathf.InverseLerp(0, 0.43f, progress));
            lift = Mathf.SmoothStep(0, 1, ready);
        }
        float frame = 36f * Mathf.Clamp01(progress);
        float relaxed = 1 - Mathf.SmoothStep(0, 1, frame / 14f);
        float wrist = 1.15f * Mathf.Sin(Time.time * 2.4f + 0.7f) + 0.38f * Mathf.Sin(Time.time * 5.3f);
        float roll = SwingRoll.Evaluate(frame) + wrist * relaxed;
        // Keep angular velocity through the last two frames. Contact supplies the stop.
        if (frame > 34) roll = -11.5f * (36 - frame);
        Vector3 handOffset = new(0.27f * HandAcross.Evaluate(frame) + 0.009f * drift * relaxed,
                                 0.74f * HandHeight.Evaluate(frame) + 0.014f * breath * relaxed, 0);
        float wristFlex = 0;
        float release = 0;
        // The arm draws from frame 5. Let the shoulders follow only in the second half.
        float shoulderTurn = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(13, 22, frame));
        float focus = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, 0.6f, ready)) * (1 - shoulderTurn);
        if (focus > 0)
        {
            // Look at the cut first. The shoulders settle lower, then drive the turn.
            Vector3 sight = Quaternion.LookRotation(impactLocal).eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0, sight.x), -4, 4);
            float yaw = Mathf.Clamp(Mathf.DeltaAngle(0, sight.y), -3, 3);
            viewPivot.localRotation *= Quaternion.Euler(pitch * focus, yaw * focus, 0);
            viewPivot.localPosition += Vector3.down * (0.025f * focus);
        }
        if (progress >= 0)
        {
            float snap = Mathf.InverseLerp(23, 36, frame);
            float twist = shoulderTurn * (1 - snap * snap * (2 - snap));
            float rise = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(12, 21, frame));
            float arc = rise * Mathf.SmoothStep(1, 0, Mathf.InverseLerp(23, 35, frame));
            handOffset.y += 0.09f * arc;
            viewPivot.localRotation *= Quaternion.Euler(-1.5f * twist - arc, 9f * twist, -1.5f * twist);

            if (progress >= 1)
            {
                // Absorb impact around the embedded blade, then free it before lowering.
                float settle = Mathf.InverseLerp(1, 1.31f, progress);
                if (lastProgress >= 1)
                    wristFlex = 7f * Mathf.Sin(settle * Mathf.PI) * (1 - settle);
                float tension = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1.25f, 1.63f, progress));
                release = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1.72f, 2.02f, progress));
                wristFlex -= 11f * tension * (1 - release);
                roll -= 37f * release;
                handOffset = new Vector3(0.06f, 0.11f, 0) * release;
                lift = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2.08f, 3.5f, progress));
            }
        }
        // Keep the grip and its small movements on a plane parallel to the screen.
        // A pure camera-Z rotation preserves depth for the blade and the handle alike.
        Quaternion hitAngle = Quaternion.LookRotation(new Vector3(-0.91f, -0.38f, 0.16f),
                                                      new Vector3(-0.15f, 0.65f, 0.74f));
        Quaternion rotation = Quaternion.AngleAxis(roll, Vector3.forward);
        Vector3 gripToEdge = hitAngle * new Vector3(0, 0.79f, 0.16f);
        Vector3 grip = impactLocal - gripToEdge + handOffset;
        Vector3 tip = Vector3.Lerp(rest, grip + rotation * gripToEdge, lift);
        // Let the head clear the right edge during the hold, then sweep through the frame.
        if (progress >= 0 && progress < 1)
        {
            float halfWidth = impactLocal.z * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * 0.5f) * view.aspect;
            float draw = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(5, 21, frame));
            float sweep = Mathf.InverseLerp(23, 36, frame);
            float outside = Mathf.Max(0, halfWidth * 1.16f - impactLocal.x - 0.46f);
            tip.x += outside * draw * (1 - sweep * sweep);
        }
        Quaternion flex = Quaternion.AngleAxis(wristFlex, Vector3.forward);
        Quaternion angle = Quaternion.Slerp(restAngle, flex * rotation * hitAngle, lift);
        if (progress < 1)
        {
            tip.y += ReadyHeight.Evaluate(ready);
            angle = Quaternion.AngleAxis(ReadyRoll.Evaluate(ready), Vector3.forward) * angle;
        }
        if (impactAge < impactDuration)
        {
            float phase = impactAge * Mathf.PI * impactFrequency * 2;
            float decay = Mathf.Exp(-4f * impactAge / impactDuration) * impactStrength;
            float pulse = Mathf.Sin(phase) * decay;
            viewPivot.localRotation *= Quaternion.Euler(5f * pulse, -3f * Mathf.Sin(phase * 1.4f) * decay, 6f * pulse);
            viewPivot.localPosition += new Vector3(0.022f * Mathf.Sin(phase * 1.6f), -0.035f * Mathf.Sin(phase), 0) * decay;
            angle = Quaternion.AngleAxis(-14f * pulse, Vector3.forward) * angle;
            impactAge += dt;
        }
        lastProgress = progress;
        tip.y -= lower * 0.95f;
        if (progress >= 1 && release < 1 && contact.HasValue)
            tip = Vector3.Lerp(cameraTransform.InverseTransformPoint(contact.Value), tip, release);
        visual.localRotation = angle * modelRotation;
        visual.localPosition = tip - visual.localRotation * Vector3.Scale(visual.localScale, bladeOffset);
    }

    /// <summary>
    /// [아이템 사용 애니메이션] 아이템을 가운데로 띄워 소모하는 연출
    /// </summary>
    public void PlayUseItemAnimation(Transform itemSlotTransform, ItemClass currentItemClass, Texture itemTexture, Action onCompleteCallback)
    {
        if (!isInitialized || isPerformingAction || itemTransform == null) return;
        isPerformingAction = true;

        if (actionSequence.isAlive) actionSequence.Stop();

        // 렌더러가 비활성화되어 있는 경우 다시 켬 (DisableFirstPersonRenderersOnly로 꺼진 상태 대비)
        if (itemMeshRenderer != null)
        {
            itemMeshRenderer.enabled = true;
        }

        // Material Property Block 셋업
        if (itemMeshRenderer != null && itemMpb != null)
        {
            itemMeshRenderer.GetPropertyBlock(itemMpb);
            if (itemTexture != null)
            {
                itemMpb.SetTexture("_BaseMap", itemTexture);
                itemMpb.SetColor("_BaseColor", Color.white);
            }
            itemMeshRenderer.SetPropertyBlock(itemMpb);
        }

        // 아이템 초기 위치 & 스케일 세팅
        itemTransform.localScale = Vector3.one;
        itemTransform.gameObject.SetActive(true);
        itemTransform.SetPositionAndRotation(itemSlotTransform.position, itemSlotTransform.rotation);

        Vector3 worldExplosionPosition = itemTransform.parent != null 
            ? itemTransform.parent.TransformPoint(itemUsePoint.position) 
            : itemTransform.position;
        Debug.Log($"[FirstPersonTweenAnimator] Explosion Position: {worldExplosionPosition}");

        actionSequence = Sequence.Create()
            .Group(Tween.LocalPosition(itemTransform, itemUsePoint.position, 0.5f, Ease.InOutQuad))
            .Group(Tween.LocalRotation(itemTransform, itemUsePoint.rotation, 0.5f, Ease.InOutQuad))
            .Group(Tween.Scale(itemTransform, Vector3.one * 0.5f, 0.5f, Ease.InOutQuad))

            .Chain(Tween.Scale(itemTransform, Vector3.one * 0.7f, 0.4f, Ease.OutBack))
            .Group(Tween.ShakeLocalRotation(itemTransform, new Vector3(0, 15f, 0), 0.4f))
            .Chain(Tween.Scale(itemTransform, Vector3.zero, 0.4f, Ease.InBack))
            .OnComplete(() =>
            {
                VFXManager.Instance.PlayItemExplosion(worldExplosionPosition, currentItemClass);
                itemTransform.gameObject.SetActive(false);

                if (itemMeshRenderer != null)
                {
                    itemMeshRenderer.enabled = false;
                }

                isPerformingAction = false;
                onCompleteCallback?.Invoke();
            });
    }

    private void OnDestroy()
    {
        if (actionSequence.isAlive) actionSequence.Stop();
    }
}
