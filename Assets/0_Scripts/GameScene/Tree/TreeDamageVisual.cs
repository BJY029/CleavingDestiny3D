using System.Collections.Generic;
using UnityEngine;

public class TreeDamageVisual : MonoBehaviour
{
    [SerializeField] private GameObject[] stageModels;
    [SerializeField] private float cutHeight = 3.23f;

    private MeshFilter trunk;
    public Transform Trunk => trunk.transform;
    private Mesh mesh;
    private Material cutMaterial;
    private static readonly Color CutTint = new(0.6f, 0.56f, 0.5f);
    private Vector3[] original;
    private Vector3[] points;
    private float[] depths;
    private float previousRatio = 1f;
    private readonly List<int> bark = new();
    private readonly List<int> band = new();
    private readonly List<int> wood = new();
    private readonly List<(int a, int b)> rim = new();
    private float center;
    private const float HalfHeight = 0.12f;
    // 도끼날이 지나간 자리는 높이가 거의 없는 가로 칼자국으로 남는다. 이 값은 칼자국 높이의 절반이다.
    private const float SlitHalf = 0.016f;
    // 칼자국의 깊이와 길이는 그 타격이 깎은 체력 비율에 비례한다.
    // 날이 박힐 자리는 있어야 하므로, 데미지가 도착하기 전에도 Bite만큼은 먼저 베인다.
    private const float Bite = 0.02f;
    private const float DepthPerHealth = 2.2f;
    // 줄기가 굵으므로(반지름 약 1.3) 칼자국도 그에 맞게 길어야 한다.
    private const float MinReach = 0.5f;
    private const float MaxReach = 1.15f;
    // 타격 애니메이션과 체력 갱신은 따로 도착한다. 이 시간 안에 온 체력 감소는 방금 벤 자리에 더한다.
    private const float DamageWindow = 1.5f;
    private Vector3 lastCut;
    private float lastCutTime = float.NegativeInfinity;
    private float banked;
    /// <summary>칼자국 모양이 바뀔 때마다 증가한다. 박힌 도끼날이 깊어진 자리를 따라가는 데 쓴다.</summary>
    public int Revision { get; private set; }

    private const float MaxDepth = 0.66f;
    private const float MaxEdge = 0.05f;
    private Vector3[] baseNormals;
    private Vector3[] normals;
    private float[] insets;
    private int[] weld;
    private Vector3[] welded;
    private readonly List<int> cutVertices = new();

    private void Awake()
    {
        for (int i = 0; i < stageModels.Length; i++)
            stageModels[i].SetActive(i == 0);

        trunk = FindTrunk(stageModels[0]);
        var damaged = FindTrunk(stageModels[1]);
        if (!trunk || !damaged || !trunk.sharedMesh.isReadable) return;

        center = trunk.transform.InverseTransformPoint(transform.TransformPoint(Vector3.up * cutHeight)).y;
        mesh = new Mesh { name = "Choppable oak" };
        BuildBand(trunk.sharedMesh);
        trunk.sharedMesh = mesh;
        var materials = damaged.GetComponent<MeshRenderer>().sharedMaterials;
        cutMaterial = new Material(materials[1]);
        cutMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        // 밝은 속살은 껍질과 어울리지 않으므로, 빛이 들지 않는 틈처럼 어두운 나무색으로 칠한다.
        Color shade = cutMaterial.GetColor("_BaseColor");
        cutMaterial.SetColor("_BaseColor", new Color(shade.r * CutTint.r, shade.g * CutTint.g, shade.b * CutTint.b, shade.a));
        materials[1] = cutMaterial;
        trunk.GetComponent<MeshRenderer>().sharedMaterials = materials;
    }

    private static MeshFilter FindTrunk(GameObject stage)
    {
        foreach (var filter in stage.GetComponentsInChildren<MeshFilter>(true))
            if (filter.name.StartsWith("Tree_Trunk_")) return filter;
        return null;
    }

    private void OnDestroy()
    {
        if (mesh) Destroy(mesh);
        if (cutMaterial) Destroy(cutMaterial);
    }

    // Split only triangles crossing the strike band. Preserve the oak shader's vertex channels.
    private void BuildBand(Mesh source)
    {
        var vertices = new List<Vector3>(source.vertices);
        var normals = new List<Vector3>(source.normals);
        var tangents = new List<Vector4>(source.tangents);
        var colors = new List<Color32>(source.colors32);
        var uv = new List<Vector2>(source.uv);
        var uv2 = new List<Vector2>(source.uv2);
        float[] planes = { center - HalfHeight, center - SlitHalf, center, center + SlitHalf, center + HalfHeight };

        bool InsideBand(int index) => vertices[index].y > planes[0] && vertices[index].y < planes[^1];

        bool InBand(int index) => vertices[index].y >= planes[0] && vertices[index].y <= planes[^1];

        int Insert(int a, int b, float t, float height)
        {
            Vector3 point = Vector3.Lerp(vertices[a], vertices[b], t);
            point.y = height;
            vertices.Add(point);
            normals.Add(Vector3.Lerp(normals[a], normals[b], t).normalized);
            tangents.Add(Vector4.Lerp(tangents[a], tangents[b], t));
            colors.Add(Color32.Lerp(colors[a], colors[b], t));
            uv.Add(Vector2.Lerp(uv[a], uv[b], t));
            uv2.Add(Vector2.Lerp(uv2[a], uv2[b], t));
            return vertices.Count - 1;
        }

        void Split(int a, int b, int c)
        {
            foreach (float plane in planes)
            {
                for (int edge = 0; edge < 3; edge++)
                {
                    float y = vertices[a].y;
                    float other = vertices[b].y;
                    if ((y - plane) * (other - plane) >= 0f)
                    {
                        (a, b, c) = (b, c, a);
                        continue;
                    }
                    int mid = Insert(a, b, (plane - y) / (other - y), plane);
                    Split(a, mid, c);
                    Split(mid, b, c);
                    return;
                }
            }
            // Refine the band so the notch follows the blade instead of the coarse trunk triangles.
            // The rule depends on the edge alone, so neighbours split it identically and no cracks open.
            float longest = MaxEdge * MaxEdge;
            int split = -1;
            for (int edge = 0; edge < 3; edge++)
            {
                float length = InBand(a) && InBand(b) ? (vertices[a] - vertices[b]).sqrMagnitude : 0;
                if (length > longest) (longest, split) = (length, edge);
                (a, b, c) = (b, c, a);
            }
            if (split >= 0)
            {
                for (int i = 0; i < split; i++) (a, b, c) = (b, c, a);
                int mid = Insert(a, b, 0.5f, (vertices[a].y + vertices[b].y) * 0.5f);
                Split(a, mid, c);
                Split(mid, b, c);
                return;
            }
            for (int edge = 0; edge < 3; edge++)
            {
                if (vertices[a].y == center && vertices[b].y == center) rim.Add((a, b));
                (a, b, c) = (b, c, a);
            }
            var indices = InsideBand(a) || InsideBand(b) || InsideBand(c) ? band : bark;
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        var triangles = source.triangles;
        for (int i = 0; i < triangles.Length; i += 3)
            Split(triangles[i], triangles[i + 1], triangles[i + 2]);

        for (int i = 0; i < vertices.Count; i++)
        {
            if (InsideBand(i)) cutVertices.Add(i);
            // ALP bark uses red for wind displacement. WoodInside is static, so both
            // sides of every cut edge must be stationary, including UV seam copies.
            Color32 color = colors[i];
            float wind = Mathf.InverseLerp(center + HalfHeight, center + 1.5f, vertices[i].y);
            color.r = (byte)Mathf.RoundToInt(color.r * wind);
            colors[i] = color;
        }

        original = vertices.ToArray();
        points = vertices.ToArray();
        depths = new float[points.Length];
        insets = new float[points.Length];
        baseNormals = normals.ToArray();
        this.normals = normals.ToArray();
        // UV 이음매에서 갈라진 정점들이 같은 법선을 갖도록 위치로 묶는다.
        weld = new int[points.Length];
        var groups = new Dictionary<Vector3, int>();
        foreach (int i in cutVertices)
        {
            if (!groups.TryGetValue(original[i], out int group)) groups[original[i]] = group = groups.Count;
            weld[i] = group;
        }
        welded = new Vector3[groups.Count];
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTangents(tangents);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uv);
        mesh.SetUVs(1, uv2);
        mesh.subMeshCount = 2;
        Refresh();
    }

    public bool TryContact(Vector3 attacker, out Vector3 contact)
    {
        contact = default;
        if (!mesh) return false;
        Vector3 outward = trunk.transform.InverseTransformPoint(attacker);
        outward.y = 0;
        outward.Normalize();
        if (outward == Vector3.zero) return false;
        // Intersect the rim on the attacker's right, where the inward swing bites.
        Vector3 side = Vector3.Cross(outward, Vector3.up);
        float offset = 0.46f / trunk.transform.TransformVector(side).magnitude;
        float farthest = 0;
        foreach (var (a, b) in rim)
        {
            float left = Vector3.Dot(points[a], side) - offset;
            float right = Vector3.Dot(points[b], side) - offset;
            if (left * right > 0 || left == right) continue;
            Vector3 point = Vector3.Lerp(points[a], points[b], left / (left - right));
            float radius = Vector3.Dot(point, outward);
            if (radius <= farthest) continue;
            farthest = radius;
            contact = trunk.transform.TransformPoint(point);
        }
        return farthest > 0;
    }

    public void Cut(Vector3 contact)
    {
        if (!mesh) return;
        lastCut = trunk.transform.InverseTransformPoint(contact);
        lastCut.y = 0;
        lastCut.Normalize();
        lastCutTime = Time.time;
        // 타격보다 먼저 도착한 체력 감소가 있으면 이 칼자국의 몫이다.
        Carve(Bite + DepthPerHealth * banked);
        banked = 0;
        Refresh();
    }

    private void Carve(float amount)
    {
        float reach = Mathf.Lerp(MinReach, MaxReach, amount / 0.25f);
        foreach (int i in cutVertices)
        {
            Vector3 radial = original[i];
            radial.y = 0;
            float distance = (radial - lastCut * radial.magnitude).magnitude;
            // 이미 베인 곳을 다시 치면 칼자국이 옆으로 길어진다.
            float weight = Mathf.SmoothStep(1, 0, distance / (reach + 0.35f * Mathf.Min(depths[i], MaxDepth)));
            depths[i] = Mathf.Min(MaxDepth, depths[i] + weight * amount);
        }
    }

    public void UpdateVisual(float currentHP, float maxHp)
    {
        if (!mesh || maxHp <= 0) return;
        float ratio = Mathf.Clamp01(currentHP / maxHp);
        if (Mathf.Approximately(ratio, previousRatio)) return;
        if (ratio > previousRatio)
        {
            float remaining = (1 - ratio) / (1 - previousRatio);
            foreach (int i in cutVertices) depths[i] *= remaining;
            banked *= remaining;
        }
        else
        {
            float lost = previousRatio - ratio;
            if (Time.time - lastCutTime < DamageWindow) Carve(DepthPerHealth * lost);
            // 아직 타격이 도착하지 않았다. 다음 칼자국에 얹는다.
            else banked = Mathf.Min(0.25f, banked + lost);
        }
        previousRatio = ratio;
        Refresh();
    }

    private void Refresh()
    {
        float damageScale = 1f + 0.6f * (1f - previousRatio);
        foreach (int i in cutVertices)
        {
            float inset = 0;
            float height = Mathf.Abs(original[i].y - center);
            // 중심선의 정점만 안으로 들어간다. 바로 위아래 줄은 제자리에 남아, 아무리 깊이 베여도 칼자국은 얇은 선으로 남는다.
            if (height < SlitHalf * 0.5f)
            {
                Vector3 radial = original[i];
                radial.y = 0;
                float depth = Mathf.Min(MaxDepth, depths[i] * damageScale);
                // Preserve a solid core.
                inset = Mathf.Min(depth, Mathf.Max(0, radial.magnitude - 0.68f));
                points[i] = original[i] - radial.normalized * inset;
            }
            insets[i] = inset;
        }

        wood.Clear();
        int start = bark.Count;
        System.Array.Clear(welded, 0, welded.Length);
        for (int i = 0; i < band.Count; i += 3)
        {
            int a = band[i], b = band[i + 1], c = band[i + 2];
            bool cut = insets[a] > 0.004f || insets[b] > 0.004f || insets[c] > 0.004f;
            var target = cut ? wood : bark;
            target.Add(a);
            target.Add(b);
            target.Add(c);
            if (!cut) continue;
            // 면적 가중 법선
            Vector3 face = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            welded[weld[a]] += face;
            welded[weld[b]] += face;
            welded[weld[c]] += face;
        }
        foreach (int i in cutVertices)
        {
            // 껍질과 맞닿은 입구는 원래 법선을 지켜 껍질 쪽 음영이 바뀌지 않게 한다.
            // 베인 삼각형에 속하지 않은 정점은 모인 법선이 없다. 0 법선은 조명 계산을 깨뜨리므로 원래 값을 쓴다.
            Vector3 carved = welded[weld[i]];
            normals[i] = insets[i] > 0 && carved.sqrMagnitude > 1e-12f ? carved.normalized : baseNormals[i];
        }
        Revision++;
        mesh.vertices = points;
        mesh.normals = normals;
        mesh.SetTriangles(bark, 0);
        mesh.SetTriangles(wood, 1);
        bark.RemoveRange(start, bark.Count - start);
    }
}
