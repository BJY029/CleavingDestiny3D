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
    private Pose handPose;

    // 이동 흔들림
    private Vector3 previousPosition;
    private Quaternion previousRotation;
    private Vector2 sway;
    private float speed;
    private float stride;

    // 도끼와 팔
    private bool inFirstPerson;
    private float ready;
    private float lower;
    private Transform skin;
    private Vector3 knobLocal;   // 자루 끝 (visual 로컬)
    private Quaternion axeFrame; // 날 방향이 forward, 자루 방향이 up인 프레임 (visual 로컬)
    private Vector3 edgeOffset;  // 자루 끝에서 날 중앙까지 (도끼 프레임)
    private Vector3 contactLocal = new(0.41f, -0.32f, 1.14f);
    private FirstPersonArms arms;
    private bool armsBuilt;

    // 휘두르는 궤적에 남는 잔상
    private const int TrailSteps = 32;
    private const float TrailLength = 0.3f; // 진행도 기준 길이
    private GameObject trail;
    private Mesh trailMesh;
    private Material trailMaterial;
    private readonly Vector3[] trailVertices = new Vector3[(TrailSteps + 1) * 2];
    private readonly Color[] trailColors = new Color[(TrailSteps + 1) * 2];

    // 타격 반동
    private float impactAge;
    private float impactDuration;
    private float impactStrength;
    private float impactFrequency;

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

    // 기본 도끼는 Y가 자루/Z가 날, 나머지 스킨은 Z가 자루/X가 날이다.
    private void BindSkin(Transform current)
    {
        skin = current;
        var filter = skin.GetComponentInChildren<MeshFilter>();
        if (!filter || !filter.sharedMesh) return;
        var bounds = filter.sharedMesh.bounds;
        bool basic = bounds.size.y > bounds.size.z;
        Vector3 edge = basic ? Vector3.forward : Vector3.right;
        Vector3 handle = basic ? Vector3.up : Vector3.forward;
        // 자루 중심선은 메시 중심에서 날 반대쪽으로 약 8.7cm 떨어져 있다.
        Vector3 knob = bounds.center - Vector3.Scale(handle, bounds.extents) - edge * HandleInset;
        knobLocal = visual.InverseTransformPoint(filter.transform.TransformPoint(knob));
        axeFrame = Quaternion.Inverse(visual.rotation) * filter.transform.rotation * Quaternion.LookRotation(edge, handle);
        edgeOffset = new Vector3(0, 1.115f, HandleInset + Vector3.Dot(edge, bounds.extents));
    }

    private const float HandleInset = 0.087f;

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
        arms?.SetVisible(false);
        if (trail) trail.SetActive(false);
        speed = ready = lower = 0;
        sway = Vector2.zero;
        inFirstPerson = false;
        impactDuration = 0;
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
        // 타격 위치로 순간이동하는 프레임은 무시한다.
        float measured = dt > 0 && travel <= dt * 8f ? travel / dt : 0;
        speed = Mathf.Lerp(speed, measured, 1 - Mathf.Exp(-10 * dt));
        // 한 주기는 두 걸음이다.
        float cadence = Mathf.Lerp(0.58f, 0.82f, Mathf.InverseLerp(2.5f, 6f, speed));
        stride = Mathf.Repeat(stride + dt * cadence * Mathf.PI * 2, Mathf.PI * 2);
        Quaternion rotation = viewPivot.parent.rotation;
        Vector3 turn = (Quaternion.Inverse(previousRotation) * rotation) * Vector3.forward;
        previousRotation = rotation;
        Vector2 lag = Vector2.ClampMagnitude(new Vector2(-turn.x, -turn.y) / Mathf.Max(dt, 0.001f), 4);
        sway = Vector2.Lerp(sway, lag * 0.019f, 1 - Mathf.Exp(-9 * dt));
    }

    /// <summary>
    /// 카메라 홀더 기준 도끼 자세. knob은 자루 끝, azimuth는 정면에서 오른쪽으로, elevation은 위로 잰 자루 각도.
    /// roll은 날의 방향으로 0이면 왼쪽, 90이면 아래를 향한다. slide는 자루 끝에서 오른손까지의 거리.
    /// </summary>
    private struct AxePose
    {
        public Vector3 knob;
        public float azimuth, elevation, roll, slide;

        public AxePose(float x, float y, float z, float azimuth, float elevation, float roll, float slide)
        {
            knob = new Vector3(x, y, z);
            this.azimuth = azimuth;
            this.elevation = elevation;
            this.roll = roll;
            this.slide = slide;
        }

        private readonly Quaternion Aim => Quaternion.Euler(-elevation, azimuth, 0);
        public readonly Vector3 Handle => Aim * Vector3.forward;

        // 날 방향이 forward, 자루 방향이 up인 회전
        public readonly Quaternion Rotation
        {
            get
            {
                float angle = roll * Mathf.Deg2Rad;
                return Quaternion.LookRotation(Aim * new Vector3(-Mathf.Cos(angle), -Mathf.Sin(angle), 0), Handle);
            }
        }

        public static AxePose Lerp(AxePose a, AxePose b, float t) => new()
        {
            knob = Vector3.Lerp(a.knob, b.knob, t),
            azimuth = Mathf.Lerp(a.azimuth, b.azimuth, t),
            elevation = Mathf.Lerp(a.elevation, b.elevation, t),
            roll = Mathf.Lerp(a.roll, b.roll, t),
            slide = Mathf.Lerp(a.slide, b.slide, t)
        };
    }

    // 오른손 한 손으로 도끼를 세워 드는 자세. 도끼머리는 화면 오른쪽 가운데에 오고 날은 앞을 향한다.
    private static readonly AxePose Carry = new(0.30f, -0.68f, 0.22f, 20, 60, 50, 0.42f);

    // 시간축은 타격 시점을 1로 하는 진행도. 여기까지가 당기는 동작이고, SwingStart부터는 Swing이 맡는다.
    // 벨 곳 앞에서 겨눈 도끼를 화면 밖 오른쪽 어깨 뒤까지 뺀다.
    private static readonly (float time, AxePose pose)[] Strike =
    {
        (0.00f, new( 0.16f, -0.38f, -0.16f,  22,  1,  6, 0.54f)), // 벨 곳 바로 앞에 날을 겨눈다
        (0.10f, new( 0.15f, -0.40f, -0.18f,  18, -1,  6, 0.55f)), // 반대쪽으로 살짝 눌러 탄력을 얻는다
        (0.34f, new( 0.21f, -0.35f,  0.16f,  92,  6,  8, 0.52f)),
        (0.59f, new( 0.25f, -0.25f,  0.44f, 166,  8, 10, 0.54f)), // 어깨 뒤로 완전히 당긴다
        (1.00f, new( 0.25f, -0.25f,  0.43f, 176,  9, 10, 0.54f)), // 버티는 동안에도 조금씩 더 감긴다
    };
    private const float SwingStart = 0.6f;
    private static readonly AxePose Impact = new(0.24f, -0.34f, 0.07f, 20, 1, 0, 0.42f);
    private static readonly AnimationCurve[] StrikeCurves = BuildStrikeCurves();

    private static AnimationCurve[] BuildStrikeCurves()
    {
        Func<AxePose, float>[] channels =
        {
            p => p.knob.x, p => p.knob.y, p => p.knob.z, p => p.azimuth, p => p.elevation, p => p.roll, p => p.slide
        };
        var curves = new AnimationCurve[channels.Length];
        for (int c = 0; c < channels.Length; c++)
        {
            var channel = channels[c];
            float Slope(int i) => (channel(Strike[i + 1].pose) - channel(Strike[i].pose)) / (Strike[i + 1].time - Strike[i].time);
            var keys = new Keyframe[Strike.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                float tangent = 0;
                // 조화 평균 접선은 키 사이에서 값이 넘치지 않는다.
                if (i > 0 && i < keys.Length - 1 && Slope(i - 1) * Slope(i) > 0) tangent = 2 / (1 / Slope(i - 1) + 1 / Slope(i));
                keys[i] = new Keyframe(Strike[i].time, channel(Strike[i].pose), tangent, tangent);
            }
            curves[c] = new AnimationCurve(keys);
        }
        return curves;
    }

    private static AxePose SampleStrike(float t) => new(
        StrikeCurves[0].Evaluate(t), StrikeCurves[1].Evaluate(t), StrikeCurves[2].Evaluate(t),
        StrikeCurves[3].Evaluate(t), StrikeCurves[4].Evaluate(t), StrikeCurves[5].Evaluate(t), StrikeCurves[6].Evaluate(t));

    // 휘두르기는 가속형이다. 거의 멈춘 상태에서 출발해 나무에 닿는 순간 가장 빠르다.
    // 손이 먼저 나가고(낮은 지수) 도끼머리는 늦게 따라오다 끝에서 채찍처럼 돌아 나온다(높은 지수).
    private static AxePose Swing(float progress)
    {
        float u = Mathf.InverseLerp(SwingStart, 1, progress);
        AxePose from = SampleStrike(SwingStart);
        float hands = Mathf.Pow(u, 1.5f);
        float head = Mathf.Pow(u, 2.6f);
        AxePose pose = from;
        pose.knob = Vector3.Lerp(from.knob, Impact.knob, hands);
        // 손은 앞으로 뻗었다가 몸쪽으로 당기며 벤다.
        pose.knob += new Vector3(-0.05f, 0, 0.10f) * Mathf.Sin(Mathf.PI * Mathf.Pow(u, 1.2f));
        pose.azimuth = Mathf.Lerp(from.azimuth, Impact.azimuth, head);
        pose.elevation = Mathf.Lerp(from.elevation, Impact.elevation, Mathf.Pow(u, 2f));
        pose.roll = Mathf.Lerp(from.roll, Impact.roll, head);
        pose.slide = Mathf.Lerp(from.slide, Impact.slide, hands);
        return pose;
    }

    // 타격에 가까울수록 실제 벨 지점에 맞춰 보정한 자세
    private static AxePose AimedStrike(float progress, float slope, Vector3 correction)
    {
        AxePose pose = progress > SwingStart ? Swing(progress) : SampleStrike(progress);
        float aim = 1 - 0.75f * Ramp(0.1f, 0.5f, progress) + 0.75f * Ramp(0.62f, 1f, progress);
        pose.elevation += slope * aim;
        pose.knob += correction * aim;
        return pose;
    }

    private static float Ramp(float from, float to, float value) =>
        Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, value));

    // 상체를 오른쪽으로 비튼 정도. 시선과 어깨가 함께 돌았다가 도끼보다 먼저 풀린다.
    private static float Coil(float progress) => Ramp(0.1f, 0.58f, progress) * (1 - Mathf.Pow(Mathf.InverseLerp(0.62f, 1f, progress), 2));

    // progress는 타격까지 걸리는 시간을 1로 잰 값이며 3인칭 클립과 공유한다.
    public void UpdateAxe(Camera view, bool preparing, float progress, Vector3? contact)
    {
        if (!visual || !viewPivot || !view.isActiveAndEnabled || !isActiveAndEnabled || visual.childCount == 0)
        {
            RestoreAxe();
            return;
        }

        Transform holder = viewPivot.parent;
        var current = visual.GetChild(visual.childCount - 1);
        if (skin != current) BindSkin(current);
        if (!inFirstPerson)
        {
            previousPosition = transform.position;
            previousRotation = holder.rotation;
            // 카메라가 아니라 홀더에 붙여, 시선이 돌아가도 도끼와 팔은 몸에 남게 한다.
            visual.SetParent(holder, false);
            if (!armsBuilt)
            {
                armsBuilt = true;
                arms = FirstPersonArms.Create(GetComponentInParent<Animator>(), holder, hand);
            }
            arms?.SetVisible(true);
            inFirstPerson = true;
        }

        float dt = Time.deltaTime;
        bool striking = progress >= 0;
        bool raising = preparing || striking && progress < 1;
        ready = Mathf.MoveTowards(ready, raising ? 1 : 0, dt * (raising ? 1.5f : 2.2f));
        // 연속 입력이면 당기는 동작의 앞부분에서 들어 올리기를 마친다.
        if (striking && progress < 1) ready = Mathf.Max(ready, Mathf.InverseLerp(0, 0.4f, progress));
        lower = Mathf.MoveTowards(lower, isPerformingAction ? 1 : 0, dt * 6f);
        UpdateMotion(dt);

        // 타격 전에는 벨 지점, 타격 후에는 날이 박힌 지점이 넘어온다.
        if (contact.HasValue && (raising || striking)) contactLocal = holder.InverseTransformPoint(contact.Value);

        float lift = striking && progress >= 1 ? 1 - Ramp(2.0f, 3.3f, progress) : Mathf.SmoothStep(0, 1, ready);
        float scale = visual.localScale.x;

        // 타격 자세를 접촉점에서 역산한다. 높이 차이의 절반은 자루 기울기로, 나머지는 손 위치로 맞춘다.
        float slope = Mathf.Clamp((contactLocal.y + 0.32f) * 30f, -14f, 14f);
        AxePose hit = Impact;
        hit.elevation += slope;
        Vector3 correction = contactLocal - hit.Rotation * (edgeOffset * scale) - hit.knob;
        AxePose pose = AimedStrike(Mathf.Clamp01(progress), slope, correction);
        UpdateTrail(holder, striking ? progress : -1, slope, correction, scale);

        float breath = Mathf.Sin(Time.time * 1.9f);
        float drift = Mathf.Sin(Time.time * 0.95f + 0.6f);
        if (striking && progress >= 1)
        {
            // 날은 홈에 박혀 있고 손만 관성으로 밀렸다가 되튄다.
            float seconds = (progress - 1) * 0.62f;
            float ring = Mathf.Exp(-13f * seconds) * Mathf.Sin(seconds * 46f);
            // 자루를 위아래로 비틀어 날을 뽑아낸다.
            float pry = Ramp(1.3f, 1.5f, progress) - 1.7f * Ramp(1.5f, 1.74f, progress) + 0.7f * Ramp(1.78f, 2.1f, progress);
            float free = Ramp(1.66f, 2.02f, progress);
            pose = hit;
            pose.azimuth += 4.5f * ring + 12f * free;
            pose.elevation += -3.5f * ring + 6f * pry + 8f * free;
            pose.slide += 0.11f * free;
            Quaternion stuck = pose.Rotation;
            Vector3 tip = contactLocal + (new Vector3(0, 0.03f, -0.05f) - stuck * Vector3.forward * 0.24f) * free;
            pose.knob = tip - stuck * (edgeOffset * scale);
        }
        else
        {
            // 조준과 정점에서 완전히 굳지 않도록 호흡을 남기고, 내려칠 때는 없앤다.
            float alive = 1 - Ramp(0.6f, 0.7f, progress);
            pose.knob += new Vector3(0.003f * drift, 0.006f * breath, 0) * alive;
            pose.elevation += 0.8f * breath * alive;
            pose.azimuth += 0.6f * drift * alive;
        }

        // 들고 다니는 자세: 발걸음보다 살짝 늦게 도끼 무게가 따라온다.
        float walk = Mathf.Clamp01(speed / 2.5f);
        float run = Mathf.InverseLerp(3.8f, 6f, speed);
        float side = Mathf.Sin(stride - 0.5f) * walk;
        float step = Mathf.Sin(2 * stride - 0.8f) * walk;
        float bounce = 1 + 0.9f * run;
        AxePose carry = Carry;
        // 달릴 때는 도끼를 몸 앞으로 당겨 비스듬히 기울이고 더 크게 흔든다.
        carry.knob += new Vector3(0.016f * side * bounce + sway.x - 0.02f * run,
            0.005f * breath + 0.014f * step * bounce - 0.03f * run + sway.y, 0.012f * side - 0.03f * run);
        // 세운 자루는 방위각이 바뀌어도 조금만 기울므로 크게 준다.
        carry.azimuth += 2f * drift + 7f * side * bounce - 8f * run + 110f * sway.x;
        carry.elevation += 0.8f * breath + 1.8f * step * bounce - 10f * run + 40f * sway.y;
        carry.roll += 3f * side * bounce;
        if (lift < 1) pose = AxePose.Lerp(carry, pose, lift);
        // 양손으로 옮겨 쥐는 동안 도끼머리가 무게 때문에 잠깐 처진다.
        if (!striking) pose.elevation -= 7f * Mathf.Sin(lift * Mathf.PI);
        pose.knob.y -= lower * 0.9f;

        UpdateView(dt, striking, progress);

        visual.localRotation = pose.Rotation * Quaternion.Inverse(axeFrame);
        visual.localPosition = pose.knob - visual.localRotation * Vector3.Scale(visual.localScale, knobLocal);
        UpdateArms(pose, lift, 35f * Coil(progress));
    }

    // 프레임 사이를 궤적 곡선에서 직접 채우므로 프레임률이 낮아도 호가 각지지 않는다.
    private void UpdateTrail(Transform holder, float progress, float slope, Vector3 correction, float scale)
    {
        float head = Mathf.Min(progress, 1);
        // 꼬리는 타격 후에도 계속 따라와 홈으로 빨려 들어가며 사라진다.
        float tail = Mathf.Max(0.7f, progress - TrailLength);
        if (progress >= 1) tail = Mathf.Max(tail, 1 - TrailLength + impactAge * 5f);
        bool visible = progress > 0.7f && tail < 1 && (progress < 1 || impactAge < 0.06f);
        if (!visible)
        {
            if (trail) trail.SetActive(false);
            return;
        }
        if (!trail) BuildTrail(holder);
        trail.SetActive(true);

        for (int i = 0; i <= TrailSteps; i++)
        {
            float t = (float)i / TrailSteps;
            AxePose pose = AimedStrike(Mathf.Lerp(tail, head, t), slope, correction);
            Vector3 edge = pose.Rotation * (edgeOffset * scale);
            trailVertices[i * 2] = pose.knob + edge;
            trailVertices[i * 2 + 1] = pose.knob + pose.Handle * (edgeOffset.y * scale * 0.72f);
            trailColors[i * 2] = new Color(0.93f, 0.95f, 1f, TrailAlpha * t * t);
            trailColors[i * 2 + 1] = new Color(0.93f, 0.95f, 1f, 0);
        }
        trailMesh.vertices = trailVertices;
        trailMesh.colors = trailColors;
        trailMesh.RecalculateBounds();
    }

    private const float TrailAlpha = 0.5f;

    private void BuildTrail(Transform holder)
    {
        trail = new GameObject("AxeTrail") { layer = holder.gameObject.layer };
        trail.transform.SetParent(holder, false);
        trailMesh = new Mesh { name = "AxeTrail" };
        trailMesh.MarkDynamic();
        var triangles = new int[TrailSteps * 6];
        for (int i = 0; i < TrailSteps; i++)
        {
            int v = i * 2, t = i * 6;
            (triangles[t], triangles[t + 1], triangles[t + 2]) = (v, v + 1, v + 2);
            (triangles[t + 3], triangles[t + 4], triangles[t + 5]) = (v + 2, v + 1, v + 3);
        }
        trailMesh.vertices = trailVertices;
        trailMesh.triangles = triangles;
        trail.AddComponent<MeshFilter>().sharedMesh = trailMesh;
        var surface = trail.AddComponent<MeshRenderer>();
        trailMaterial = new Material(Shader.Find("Sprites/Default"));
        surface.sharedMaterial = trailMaterial;
        surface.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        surface.receiveShadows = false;
    }

    private void UpdateArms(AxePose pose, float lift, float twist)
    {
        if (arms == null) return;
        Vector3 handle = pose.Handle;
        Vector3 drop = Vector3.down * (lower * 0.5f);
        Quaternion torso = Quaternion.Euler(0, twist, 0);
        arms.Solve(true, pose.knob + handle * pose.slide, handle,
            torso * new Vector3(0.21f, -0.27f, -0.06f) + drop, new Vector3(1f, -0.55f, -0.1f));

        // 왼손은 도끼를 겨눌 때만 화면 아래에서 올라와 자루 끝을 잡는다.
        float hold = Ramp(0.3f, 0.85f, lift);
        Vector3 relaxed = new(-0.24f, -0.62f, 0.22f);
        Vector3 axis = Vector3.Slerp(new Vector3(0.5f, 0.5f, 0.7f).normalized, handle, hold);
        arms.Solve(false, Vector3.Lerp(relaxed, pose.knob + handle * 0.09f, hold), axis,
            torso * new Vector3(-0.21f, -0.27f, -0.06f) + drop, new Vector3(-0.7f, -1f, -0.1f));
    }

    private void UpdateView(float dt, bool striking, float progress)
    {
        float walk = Mathf.Clamp01(speed / 2.5f) * (1 - ready);
        float side = Mathf.Sin(stride);
        Vector3 position = new Vector3(side * 0.007f, -Mathf.Cos(stride * 2) * 0.008f, 0) * walk;
        Vector3 angles = new(0, 0, -0.22f * side * walk);

        // 벨 곳을 바라보고, 당길 때 어깨를 따라 돌았다가, 내려치며 체중을 싣는다.
        float focus = striking && progress >= 1 ? 1 - Ramp(1.9f, 3.1f, progress) : Mathf.SmoothStep(0, 1, ready);
        Vector3 sight = Quaternion.LookRotation(contactLocal).eulerAngles;
        // 벨 곳을 화면 하단에 두기 위해 시선은 조금만 숙인다.
        angles.x += Mathf.Clamp(Mathf.DeltaAngle(0, sight.x), -10, 20) * 0.15f * focus;
        angles.y += Mathf.Clamp(Mathf.DeltaAngle(0, sight.y), -20, 20) * 0.3f * focus;
        if (striking)
        {
            float coil = Coil(progress);
            float drive = Mathf.Pow(Mathf.InverseLerp(0.7f, 1f, progress), 2) * (1 - Ramp(1.35f, 2.3f, progress));
            angles += new Vector3(-1.5f, 16f, -3.5f) * coil + new Vector3(1.4f, -5f, 2.5f) * drive;
            position += new Vector3(0.05f, 0.01f, -0.05f) * coil + new Vector3(-0.04f, -0.025f, 0.05f) * drive;
        }
        if (impactAge < impactDuration)
        {
            // 무작위 흔들림 대신 타격 방향으로 한 번 크게 튀고 잦아든다.
            float phase = impactAge * impactFrequency * Mathf.PI * 2;
            float decay = Mathf.Exp(-4.5f * impactAge / impactDuration) * (1 - impactAge / impactDuration) * impactStrength;
            float kick = Mathf.Sin(phase) * decay;
            angles += new Vector3(2.6f * kick, -2.2f * kick, 3f * Mathf.Sin(phase * 0.8f) * decay);
            position += new Vector3(-0.012f, -0.016f, 0.02f) * kick;
            impactAge += dt;
        }
        viewPivot.SetLocalPositionAndRotation(pivotRest.position + position, pivotRest.rotation * Quaternion.Euler(angles));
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
        arms?.Destroy();
        if (trail) Destroy(trail);
        if (trailMesh) Destroy(trailMesh);
        if (trailMaterial) Destroy(trailMaterial);
    }
}
