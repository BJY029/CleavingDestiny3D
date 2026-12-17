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
    private Vector3[] original;
    private Vector3[] points;
    private float[] depths;
    private float previousRatio = 1f;
    private readonly List<int> bark = new();
    private readonly List<int> band = new();
    private readonly List<int> wood = new();
    private readonly List<(int a, int b)> rim = new();
    private float center;
    private const float HalfHeight = 0.28f;
    private const float CutRadius = 0.61f;
    private const float MaxDepth = 0.66f;
    private const float MaxEdge = 0.07f;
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
        float[] planes = { center - HalfHeight, center - 0.13f, center, center + 0.13f, center + HalfHeight };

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
        var local = trunk.transform.InverseTransformPoint(contact);
        local.y = 0;
        local.Normalize();
        foreach (int i in cutVertices)
        {
            Vector3 radial = original[i];
            radial.y = 0;
            float distance = (radial - local * radial.magnitude).magnitude;
            float weight = Mathf.SmoothStep(1, 0, distance / CutRadius);
            depths[i] = Mathf.Min(MaxDepth, depths[i] + weight * 0.135f);
        }
        Refresh();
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
        }
        previousRatio = ratio;
        Refresh();
    }

    private void Refresh()
    {
        float damageScale = 1f + 0.6f * (1f - previousRatio);
        foreach (int i in cutVertices)
        {
            Vector3 radial = original[i];
            radial.y = 0;
            float depth = Mathf.Min(MaxDepth, depths[i] * damageScale);
            // Preserve a solid core and taper the entire cross-section to the bark.
            depth = Mathf.Min(depth, Mathf.Max(0, radial.magnitude - 0.68f));
            float height = Mathf.Abs(original[i].y - center);
            float halfOpening = Mathf.Lerp(0.115f, HalfHeight, depth / MaxDepth);
            float inset = depth * Mathf.Clamp01(1 - height / halfOpening);
            points[i] = original[i] - radial.normalized * inset;
        }
        wood.Clear();
        int start = bark.Count;
        for (int i = 0; i < band.Count; i += 3)
        {
            int a = band[i], b = band[i + 1], c = band[i + 2];
            var target = points[a] != original[a] || points[b] != original[b] || points[c] != original[c] ? wood : bark;
            target.Add(a);
            target.Add(b);
            target.Add(c);
        }
        mesh.vertices = points;
        mesh.SetTriangles(bark, 0);
        mesh.SetTriangles(wood, 1);
        bark.RemoveRange(start, bark.Count - start);
    }
}
