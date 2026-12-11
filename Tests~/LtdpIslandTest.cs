#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using MonakaLabo.DecalPlacer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 1) Overlay: a second layer lies exactly on the plane with its own (squashed) UV island -> must be dropped.
// 2) Seam: the plane is split into two UV islands down the middle -> a decal across the seam keeps both.
public static class LtdpIslandTest
{
    const string Out = "Assets/lTDPTest/OutIsland";
    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        string outDir = args[System.Array.IndexOf(args, "-ltdpOut") + 1];
        ShaderUtil.allowAsyncCompilation = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        Directory.CreateDirectory(Out);
        var log = new System.Text.StringBuilder();
        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.position = new Vector3(0, 0, -5f); cam.fieldOfView = 40;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.15f, 0.15f, 0.2f);
        new GameObject("Sun").AddComponent<Light>().type = LightType.Directional;
        var src = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/lTDPTest/Out/decal_src.png");

        foreach(var (name, x, seam, skip) in new[] { ("Overlay", -1.1f, false, true), ("Seam", 1.1f, true, true), ("OverlayKeep", 0f, false, false) })
        {
            var go = new GameObject(name); go.transform.position = new Vector3(x, 0, 0);
            go.AddComponent<MeshFilter>().sharedMesh = Build(name, seam);
            if(!skip) go.transform.position = new Vector3(0, -5, 0);
            var mat = new Material(Shader.Find("lilToon")); mat.SetFloat("_Cull", 0);
            AssetDatabase.CreateAsset(mat, Out + "/" + name + ".mat");
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            var t = DecalTarget.Create(r, 0);
            t.Raycast(new Ray(cam.transform.position, (go.transform.position - cam.transform.position).normalized), out int tri, out var bary, out _);
            var p = ScriptableObject.CreateInstance<DecalPlacement>();
            p.source = src; p.slot = "2nd"; p.triangle = tri; p.barycentric = bary; p.size = new Vector2(1.2f, 1.2f); p.depth = 0.3f; p.skipStackedIslands = skip;
            DecalBaker.Plan(t, p, out var plan);
            float minU = 9, maxU = -9;
            foreach(int k in plan.coverage.triangles) for(int j = 0; j < 3; j++) { float u = t.GetUVs(0)[t.Triangles[k * 3 + j]].x; minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u); }
            log.AppendLine($"{name}: dropped={plan.coverage.droppedIslands} tris={plan.coverage.triangles.Count} uRange=[{minU:F2},{maxU:F2}] out={plan.width}x{plan.height}");
            DecalPlacerCore.Apply(t, p, Out + "/" + name);
        }
        var rt = new RenderTexture(1200, 600, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
        File.WriteAllBytes(Path.Combine(outDir, "island.png"), tex.EncodeToPNG());
        foreach(var n in new[] { "Overlay", "Seam", "OverlayKeep" }) File.Copy(Path.GetFullPath(Out + "/" + n + ".png"), Path.Combine(outDir, "island_baked_" + n + ".png"), true);
        File.WriteAllText(Path.Combine(outDir, "island_log.txt"), log.ToString());
        EditorApplication.Exit(0);
    }

    static Mesh Build(string name, bool seam)
    {
        var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var tri = new List<int>();
        const int N = 16;
        // grid over x in [x0,x1] (fractions of the 2 m plane), UV from map
        void Grid(int ix0, int ix1, float z, System.Func<float, float, Vector2> map)
        {
            int start = v.Count, w = ix1 - ix0;
            for(int y = 0; y <= N; y++) for(int x = ix0; x <= ix1; x++)
            {
                float fx = x / (float)N, fy = y / (float)N;
                v.Add(new Vector3(fx * 2 - 1, fy * 2 - 1, z)); n.Add(Vector3.back); uv.Add(map(fx, fy));
            }
            for(int y = 0; y < N; y++) for(int x = 0; x < w; x++)
            {
                int i = start + y * (w + 1) + x;
                tri.AddRange(new[] { i, i + w + 2, i + 1, i, i + w + 1, i + w + 2 });
            }
        }
        if(seam)
        {
            Grid(0, N / 2, 0, (fx, fy) => new Vector2(fx * 0.8f, fy * 0.45f));                 // left half -> bottom strip
            Grid(N / 2, N, 0, (fx, fy) => new Vector2((fx - 0.5f) * 0.8f + 0.1f, fy * 0.45f + 0.5f)); // right half -> top strip
        }
        else
        {
            Grid(0, N, 0, (fx, fy) => new Vector2(fx * 0.6f, fy * 0.6f));                          // the face
            Grid(N / 4, N * 3 / 4, 0, (fx, fy) => new Vector2(0.7f + (fx - 0.25f) * 0.5f, 0.7f + fy * 0.25f)); // blush layer on top, squashed UV
        }
        var m = new Mesh { name = name };
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, Out + "/" + name + "_mesh.asset");
        return m;
    }
}
#endif
