using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 캐릭터 모델에서 팔 메시만 추출해 1인칭 팔을 만들고, 양손이 도끼 자루를 잡도록 IK로 푼다.
/// 캐릭터 FBX의 Read/Write가 켜져 있어야 한다.
/// </summary>
public class FirstPersonArms
{
    private class Arm
    {
        public Transform upper, lower, hand;
        public Quaternion upperFrame, lowerFrame, handFrame; // 본 로컬 기준 (길이 방향, 보조축) 프레임
        public Vector3 palm;                                 // 손 로컬 기준 자루 중심
        public Vector3 upperAxis;                            // 위팔 본 로컬 기준 길이 축
        public float upperLength, lowerLength;
    }

    private const float KnuckleReach = 0.82f;
    private const float PalmDepth = 0.047f;
    private const float MaxGripTilt = 24f;
    private const float MaxStretch = 2.2f;
    private static readonly float[] FingerCurl = { 62, 78, 52 };
    private static readonly float[] ThumbCurl = { 34, 22, 26 };

    private readonly GameObject root;
    private readonly Arm right, left;
    private readonly List<Mesh> meshes = new();

    public static FirstPersonArms Create(Animator animator, Transform parent, Transform exclude)
    {
        if (!animator || !animator.isHuman) return null;
        var sources = new List<SkinnedMeshRenderer>();
        foreach (var body in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!body.sharedMesh || body.transform.IsChildOf(parent)) continue;
            if (body.sharedMesh.isReadable) sources.Add(body);
            else Debug.LogWarning($"[FirstPersonArms] {body.sharedMesh.name}: Read/Write가 꺼져 있어 1인칭 팔을 만들 수 없습니다.", body);
        }
        if (sources.Count == 0) return null;
        var arms = new FirstPersonArms(animator, sources, parent, exclude);
        if (arms.meshes.Count > 0) return arms;
        arms.Destroy();
        return null;
    }

    private FirstPersonArms(Animator animator, List<SkinnedMeshRenderer> sources, Transform parent, Transform exclude)
    {
        root = new GameObject("FirstPersonArms") { layer = parent.gameObject.layer };
        root.transform.SetParent(parent, false);

        // 애니메이션 중인 자세와 무관하게 바인드 포즈(T포즈)를 기준으로 삼는다.
        var bind = new Dictionary<Transform, Matrix4x4>();
        foreach (var source in sources)
        {
            var poses = source.sharedMesh.bindposes;
            var bones = source.bones;
            for (int i = 0; i < poses.Length; i++)
                if (bones[i]) bind[bones[i]] = poses[i].inverse;
        }
        Vector3 Rest(HumanBodyBones id)
        {
            var bone = animator.GetBoneTransform(id);
            return bind.TryGetValue(bone, out var m) ? (Vector3)m.GetColumn(3) : animator.transform.InverseTransformPoint(bone.position);
        }
        Vector3 up = (Rest(HumanBodyBones.Head) - Rest(HumanBodyBones.Hips)).normalized;
        Vector3 across = Rest(HumanBodyBones.RightUpperArm) - Rest(HumanBodyBones.LeftUpperArm);
        Vector3 forward = Vector3.Cross(across, up).normalized;

        var map = new Dictionary<Transform, Transform>();
        right = BuildArm(animator, bind, map, exclude, up, forward, true);
        left = BuildArm(animator, bind, map, exclude, up, forward, false);
        foreach (var source in sources) BuildMesh(source, map);
    }

    private Arm BuildArm(Animator animator, Dictionary<Transform, Matrix4x4> bind, Dictionary<Transform, Transform> map,
        Transform exclude, Vector3 up, Vector3 forward, bool isRight)
    {
        Transform Bone(HumanBodyBones r, HumanBodyBones l) => animator.GetBoneTransform(isRight ? r : l);
        var sourceUpper = Bone(HumanBodyBones.RightUpperArm, HumanBodyBones.LeftUpperArm);

        void Clone(Transform source, Transform parent)
        {
            if (source == exclude) return;
            var copy = new GameObject(source.name).transform;
            copy.SetParent(parent, false);
            copy.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
            copy.localScale = source.localScale;
            if (source != sourceUpper && bind.TryGetValue(source, out var self) && bind.TryGetValue(source.parent, out var above))
                copy.localRotation = Quaternion.Inverse(above.rotation) * self.rotation;
            map[source] = copy;
            foreach (Transform child in source) Clone(child, copy);
        }
        Clone(sourceUpper, root.transform);

        var arm = new Arm
        {
            upper = map[sourceUpper],
            lower = map[Bone(HumanBodyBones.RightLowerArm, HumanBodyBones.LeftLowerArm)],
            hand = map[Bone(HumanBodyBones.RightHand, HumanBodyBones.LeftHand)]
        };

        // 바인드 공간의 축을 복제한 뼈대의 공간으로 옮긴다.
        Quaternion rest = bind.TryGetValue(sourceUpper, out var pose)
            ? pose.rotation : Quaternion.Inverse(animator.transform.rotation) * sourceUpper.rotation;
        Quaternion toClone = arm.upper.rotation * Quaternion.Inverse(rest);
        up = toClone * up;
        forward = toClone * forward;

        Vector3 upperDir = arm.lower.position - arm.upper.position;
        Vector3 lowerDir = arm.hand.position - arm.lower.position;
        arm.upperLength = upperDir.magnitude;
        arm.lowerLength = lowerDir.magnitude;
        // 위팔만 늘일 수 있도록 아래팔을 떼어 낸다.
        arm.lower.SetParent(root.transform, true);
        Vector3 axis = arm.upper.InverseTransformDirection(upperDir);
        int major = Mathf.Abs(axis.x) > Mathf.Abs(axis.y) ? 0 : 1;
        if (Mathf.Abs(axis.z) > Mathf.Abs(axis[major])) major = 2;
        arm.upperAxis[major] = 1;
        // T포즈에서 팔꿈치는 뒤를 향하고, 손바닥은 아래, 엄지는 앞을 향한다.
        arm.upperFrame = Quaternion.Inverse(arm.upper.rotation) * Quaternion.LookRotation(upperDir, -forward);
        arm.lowerFrame = Quaternion.Inverse(arm.lower.rotation) * Quaternion.LookRotation(lowerDir, -forward);

        var first = isRight ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal;
        Vector3 knuckles = Vector3.zero;
        int fingers = 0;
        for (int finger = 1; finger < 5; finger++)
        {
            var bone = animator.GetBoneTransform(first + finger * 3);
            if (!bone) continue;
            knuckles += map[bone].position;
            fingers++;
        }
        Vector3 reach = fingers > 0 ? knuckles / fingers - arm.hand.position : lowerDir.normalized * 0.09f;
        Vector3 thumb = Vector3.ProjectOnPlane(forward, reach).normalized;
        Vector3 palmNormal = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(-up, reach), thumb).normalized;
        Quaternion toHand = Quaternion.Inverse(arm.hand.rotation);
        arm.handFrame = toHand * Quaternion.LookRotation(reach, thumb);
        arm.palm = toHand * (reach.normalized * Mathf.Clamp(reach.magnitude * KnuckleReach, 0.06f, 0.085f) + palmNormal * PalmDepth);

        // 주먹을 쥔다. 손가락 본이 하나로 묶인 모델은 검지 본이 손가락 전체를 움직인다.
        for (int finger = 0; finger < 5; finger++)
        {
            Vector3 curlAxis = Vector3.Cross(finger == 0 ? thumb : reach.normalized, palmNormal);
            for (int joint = 0; joint < 3; joint++)
            {
                var bone = animator.GetBoneTransform(first + finger * 3 + joint);
                if (!bone) continue;
                map[bone].rotation = Quaternion.AngleAxis((finger == 0 ? ThumbCurl : FingerCurl)[joint], curlAxis) * map[bone].rotation;
            }
        }
        return arm;
    }

    // 팔에 속한 삼각형만 남긴다. 어깨·몸통 가중치는 위팔로 옮겨 절단면이 늘어나지 않게 한다.
    private void BuildMesh(SkinnedMeshRenderer source, Dictionary<Transform, Transform> map)
    {
        var mesh = source.sharedMesh;
        var sourceBones = source.bones;
        var weights = mesh.boneWeights;
        if (weights.Length == 0) return;

        var bones = new Transform[sourceBones.Length];
        var sides = new int[sourceBones.Length];
        int rightRoot = -1, leftRoot = -1;
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i] = root.transform;
            if (!sourceBones[i] || !map.TryGetValue(sourceBones[i], out var copy)) continue;
            bones[i] = copy;
            sides[i] = copy.IsChildOf(right.upper) || copy.IsChildOf(right.lower) ? 1 : -1;
            if (copy == right.upper) rightRoot = i;
            if (copy == left.upper) leftRoot = i;
        }
        if (rightRoot < 0 || leftRoot < 0) return;

        var remap = new Dictionary<int, int>();
        var kept = new List<int>();
        var submeshes = new List<int[]>();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            var triangles = new List<int>();
            var indices = mesh.GetTriangles(s);
            for (int i = 0; i < indices.Length; i += 3)
            {
                int side = sides[weights[indices[i]].boneIndex0];
                if (side == 0 || sides[weights[indices[i + 1]].boneIndex0] != side
                              || sides[weights[indices[i + 2]].boneIndex0] != side) continue;
                for (int k = 0; k < 3; k++)
                {
                    int index = indices[i + k];
                    if (!remap.TryGetValue(index, out int target))
                    {
                        remap[index] = target = kept.Count;
                        kept.Add(index);
                    }
                    triangles.Add(target);
                }
            }
            submeshes.Add(triangles.ToArray());
        }
        if (kept.Count == 0) return;

        T[] Pick<T>(T[] all)
        {
            if (all.Length == 0) return all;
            var picked = new T[kept.Count];
            for (int i = 0; i < picked.Length; i++) picked[i] = all[kept[i]];
            return picked;
        }

        var skin = Pick(weights);
        for (int i = 0; i < skin.Length; i++)
        {
            var w = skin[i];
            int side = sides[w.boneIndex0];
            int fallback = side > 0 ? rightRoot : leftRoot;
            if (sides[w.boneIndex1] != side) w.boneIndex1 = fallback;
            if (sides[w.boneIndex2] != side) w.boneIndex2 = fallback;
            if (sides[w.boneIndex3] != side) w.boneIndex3 = fallback;
            skin[i] = w;
        }

        var result = new Mesh { name = mesh.name + " (FP arms)", indexFormat = mesh.indexFormat };
        result.vertices = Pick(mesh.vertices);
        result.normals = Pick(mesh.normals);
        result.tangents = Pick(mesh.tangents);
        result.uv = Pick(mesh.uv);
        result.boneWeights = skin;
        result.bindposes = mesh.bindposes;
        result.subMeshCount = submeshes.Count;
        for (int s = 0; s < submeshes.Count; s++) result.SetTriangles(submeshes[s], s);
        result.RecalculateBounds();
        meshes.Add(result);

        var holder = new GameObject(source.name) { layer = root.layer };
        holder.transform.SetParent(root.transform, false);
        var renderer = holder.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = result;
        renderer.bones = bones;
        renderer.rootBone = right.upper;
        renderer.sharedMaterials = source.sharedMaterials;
        renderer.updateWhenOffscreen = true;
        // 그림자는 3인칭 몸체가 이미 드리운다.
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    public void SetVisible(bool visible)
    {
        if (root && root.activeSelf != visible) root.SetActive(visible);
    }

    public void Destroy()
    {
        foreach (var mesh in meshes) Object.Destroy(mesh);
        if (root) Object.Destroy(root);
    }

    /// <summary>모든 좌표는 부모(카메라 홀더) 로컬 기준. axis는 자루에서 도끼머리를 향하는 방향.</summary>
    public void Solve(bool rightSide, Vector3 grip, Vector3 axis, Vector3 shoulder, Vector3 elbowHint)
    {
        var arm = rightSide ? right : left;
        Vector3 reach = (grip - shoulder).normalized;
        Quaternion handRotation = Quaternion.identity;
        float upperLength = arm.upperLength;
        Vector3 elbow = shoulder, origin = shoulder, pole = elbowHint;
        // 손목 위치와 손 방향이 서로 의존하므로 몇 번 반복해 수렴시킨다.
        for (int i = 0; i < 4; i++)
        {
            Vector3 fingers = Vector3.ProjectOnPlane(reach, axis);
            if (fingers.sqrMagnitude < 1e-5f) fingers = Vector3.ProjectOnPlane(Vector3.down, axis);
            // 자루를 손바닥에 비스듬히 걸쳐 손목 꺾임을 줄인다.
            float tilt = Mathf.Min(Vector3.Angle(fingers, reach), MaxGripTilt);
            Quaternion slant = tilt > 0.01f ? Quaternion.AngleAxis(tilt, Vector3.Cross(fingers, reach)) : Quaternion.identity;
            handRotation = slant * Quaternion.LookRotation(fingers, axis) * Quaternion.Inverse(arm.handFrame);
            Vector3 wrist = grip - handRotation * arm.palm;

            // 팔이 닿지 않으면 화면 밖에 있는 위팔을 늘이고, 그래도 모자라면 어깨가 따라간다.
            Vector3 line = wrist - shoulder;
            upperLength = Mathf.Clamp(line.magnitude / 0.96f - arm.lowerLength, arm.upperLength, arm.upperLength * MaxStretch);
            float length = (upperLength + arm.lowerLength) * 0.96f;
            origin = line.magnitude > length ? wrist - line.normalized * length : shoulder;
            line = wrist - origin;
            float d = Mathf.Max(line.magnitude, Mathf.Abs(upperLength - arm.lowerLength) + 0.01f);
            float along = (upperLength * upperLength - arm.lowerLength * arm.lowerLength + d * d) / (2 * d);
            float bend = Mathf.Sqrt(Mathf.Max(0, upperLength * upperLength - along * along));
            pole = Vector3.ProjectOnPlane(elbowHint, line).normalized;
            elbow = origin + line.normalized * along + pole * bend;
            reach = (wrist - elbow).normalized;
        }

        Transform space = root.transform;
        arm.upper.position = space.TransformPoint(origin);
        arm.upper.rotation = space.rotation * Quaternion.LookRotation(elbow - origin, pole) * Quaternion.Inverse(arm.upperFrame);
        arm.upper.localScale = Vector3.one + arm.upperAxis * (upperLength / arm.upperLength - 1);
        arm.lower.position = space.TransformPoint(elbow);
        // 아래팔 보호대가 손목에서 꼬이지 않도록 손의 비틀림을 대부분 따라간다.
        Quaternion forearm = Quaternion.LookRotation(reach, pole);
        Vector3 back = Vector3.ProjectOnPlane(handRotation * arm.handFrame * Vector3.down, reach);
        if (back.sqrMagnitude > 1e-4f)
        {
            float twist = Vector3.SignedAngle(Vector3.ProjectOnPlane(pole, reach), back, reach);
            forearm = Quaternion.AngleAxis(twist * 0.8f, reach) * forearm;
        }
        arm.lower.rotation = space.rotation * forearm * Quaternion.Inverse(arm.lowerFrame);
        arm.hand.rotation = space.rotation * handRotation;
    }
}
