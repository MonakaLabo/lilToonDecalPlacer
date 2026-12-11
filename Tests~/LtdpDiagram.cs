#if UNITY_EDITOR
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using MonakaLabo.DecalPlacer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Exports every stage of the bake (data + images) for docs/pipeline.html.
// Scene: a front plane with sheared / squashed UV, and a second plane 0.15 m behind it with its own UV island.
// The decal box is deep (0.5 m) so it also reaches the back plane, like the face case.
public static class LtdpDiagram
{
    const string Out = "Assets/lTDPTest/OutDiagram";
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;

    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        string outDir = args[System.Array.IndexOf(args, "-ltdpOut") + 1];
        Directory.CreateDirectory(outDir);
        ShaderUtil.allowAsyncCompilation = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        Directory.CreateDirectory(Out);

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.position = new Vector3(1.6f, 1.0f, -3.4f);
        cam.transform.LookAt(new Vector3(0, 0, 0.07f));
        cam.fieldOfView = 38; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.93f, 0.94f, 0.96f);
        var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(25, -15, 0);

        var checker = Save(MakeChecker(), "checker");
        var src = Save(MakeSource(), "source");
        var mesh = TwoLayers();
        var go = new GameObject("Target");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mat = new Material(Shader.Find("lilToon")); mat.SetTexture("_MainTex", checker); mat.SetFloat("_Cull", 0);
        AssetDatabase.CreateAsset(mat, Out + "/Target.mat");
        var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;

        var t = DecalTarget.Create(r, 0);
        var front = new Ray(new Vector3(0, 0, -3), Vector3.forward);
        t.Raycast(front, out int tri, out var bary, out _);
        var p = ScriptableObject.CreateInstance<DecalPlacement>();
        p.source = src; p.slot = "2nd"; p.triangle = tri; p.barycentric = bary;
        p.size = new Vector2(1.0f, 1.0f); p.rotation = 30f; p.depth = 0.5f; p.resolution = 0;

        // Stage data
        DecalBaker.TryGetFrame(t, p, out var frame);
        var all = DecalBaker.Analyze(t, frame, 0, -1);      // everything inside the box (old behaviour)
        DecalBaker.Plan(t, p, out var plan);                 // connected surface only (new)
        var selected = new System.Collections.Generic.HashSet<int>(plan.coverage.triangles);
        var candidates = new System.Collections.Generic.HashSet<int>(all.triangles);

        // Old: axis-aligned UV bounds of every candidate, long side 1024
        float minU = 9, minV = 9, maxU = -9, maxV = -9;
        foreach(var q in all.points) { minU = Mathf.Min(minU, q.x); maxU = Mathf.Max(maxU, q.x); minV = Mathf.Min(minV, q.y); maxV = Mathf.Max(maxV, q.y); }

        // Angle 0 for comparison (same "stretch only" sizing)
        var uv = t.GetUVs(0);
        var sb = new StringBuilder();
        sb.Append("{");
        sb.Append("\"src\":[" + src.width + "," + src.height + "],");
        sb.Append("\"tris\":[");
        for(int i = 0; i < t.TriangleCount; i++)
        {
            if(i > 0) sb.Append(",");
            int a = t.Triangles[i * 3], b = t.Triangles[i * 3 + 1], c = t.Triangles[i * 3 + 2];
            int flag = selected.Contains(i) ? 2 : candidates.Contains(i) ? 1 : 0;
            float heat = 0;
            if(flag > 0)
            {
                Vector3 e1 = t.WorldVertices[b] - t.WorldVertices[a], e2 = t.WorldVertices[c] - t.WorldVertices[a];
                Vector2 t0 = uv[a], t1 = uv[b], t2 = uv[c];
                float uvArea = Mathf.Abs((t1.x - t0.x) * (t2.y - t0.y) - (t2.x - t0.x) * (t1.y - t0.y));
                float area = Vector3.Cross(e1, e2).magnitude;
                heat = uvArea > 1e-12f ? Mathf.Sqrt(area / uvArea) : 0; // meters per UV unit (larger = more squashed)
            }
            sb.Append("[" + F(uv[a].x) + "," + F(uv[a].y) + "," + F(uv[b].x) + "," + F(uv[b].y) + "," + F(uv[c].x) + "," + F(uv[c].y) + "," + flag + "," + F(heat) + "]");
        }
        sb.Append("],");
        sb.Append("\"polys\":[");
        int pi = 0;
        for(int k = 0; k < plan.coverage.polygonSizes.Count; k++)
        {
            if(k > 0) sb.Append(",");
            int cnt = plan.coverage.polygonSizes[k];
            sb.Append("[" + string.Join(",", Enumerable.Range(pi, cnt).Select(j => F(plan.coverage.points[j].x) + "," + F(plan.coverage.points[j].y))) + "]");
            pi += cnt;
        }
        sb.Append("],");
        sb.Append("\"oldRect\":[" + F(minU) + "," + F(minV) + "," + F(maxU) + "," + F(maxV) + "],");
        sb.Append("\"angle\":" + F(plan.angle) + ",");
        sb.Append("\"rect\":[" + F(plan.rect.xMin) + "," + F(plan.rect.yMin) + "," + F(plan.rect.xMax) + "," + F(plan.rect.yMax) + "],");
        sb.Append("\"costs\":[" + string.Join(",", plan.costs.Select(F)) + "],");
        sb.Append("\"stretch\":[" + F(plan.stretchSize.x) + "," + F(plan.stretchSize.y) + "],");
        sb.Append("\"out\":[" + plan.width + "," + plan.height + "],");
        sb.Append("\"detail\":" + F(plan.detail) + ",");
        sb.Append("\"st\":[" + F(plan.ST.x) + "," + F(plan.ST.y) + "," + F(plan.ST.z) + "," + F(plan.ST.w) + "]");
        sb.Append("}");
        File.WriteAllText(Path.Combine(outDir, "data.json"), sb.ToString());

        // Render 1: mesh + decal box (before)
        var box = DrawBox(frame);
        Render(cam, Path.Combine(outDir, "stage1_scene.png"));
        Object.DestroyImmediate(box);

        // Apply and render the result
        var saved = DecalPlacerCore.Apply(t, p, Out + "/Target_decal");
        File.Copy(Path.GetFullPath(AssetDatabase.GetAssetPath(saved.output)), Path.Combine(outDir, "baked.png"), true);
        File.Copy(Path.GetFullPath(AssetDatabase.GetAssetPath(src)), Path.Combine(outDir, "source.png"), true);
        Render(cam, Path.Combine(outDir, "final_scene.png"));
        cam.transform.position = new Vector3(0, 0, -3.2f); cam.transform.rotation = Quaternion.identity;
        Render(cam, Path.Combine(outDir, "final_front.png"));
        Debug.Log("[LTDP] diagram: angle=" + plan.angle * Mathf.Rad2Deg + " out=" + plan.width + "x" + plan.height + " detail=" + plan.detail + " stretch=" + plan.stretchSize);
        EditorApplication.Exit(0);
    }

    static string F(float v) { return v.ToString("0.#####", IC); }

    static GameObject DrawBox(DecalFrame f)
    {
        var root = new GameObject("Box");
        var lineMat = new Material(Shader.Find("Sprites/Default"));
        void Line(params Vector3[] pts)
        {
            var g = new GameObject("L"); g.transform.SetParent(root.transform);
            var lr = g.AddComponent<LineRenderer>(); lr.sharedMaterial = lineMat; lr.widthMultiplier = 0.012f;
            lr.startColor = lr.endColor = new Color(1f, 0.45f, 0.05f); lr.positionCount = pts.Length; lr.SetPositions(pts); lr.useWorldSpace = true;
        }
        Vector3 C(float x, float y, float z) { return f.Corner(x, y) + f.normal * (z * f.depth); }
        foreach(float z in new[] { -1f, 0f, 1f }) Line(C(0, 0, z), C(1, 0, z), C(1, 1, z), C(0, 1, z), C(0, 0, z));
        foreach(var (x, y) in new[] { (0f, 0f), (1f, 0f), (1f, 1f), (0f, 1f) }) Line(C(x, y, -1), C(x, y, 1));
        return root;
    }

    // Front plane (z=0) with sheared + squashed UV in v 0..0.75, back plane (z=+0.15, 1.2 m) with its own island in v 0.8..1
    static Mesh TwoLayers()
    {
        var v = new System.Collections.Generic.List<Vector3>(); var uv = new System.Collections.Generic.List<Vector2>();
        var n = new System.Collections.Generic.List<Vector3>(); var tri = new System.Collections.Generic.List<int>();
        void Grid(int N, float size, float z, System.Func<float, float, Vector2> map)
        {
            int start = v.Count;
            for(int y = 0; y <= N; y++) for(int x = 0; x <= N; x++)
            {
                float fx = x / (float)N, fy = y / (float)N;
                v.Add(new Vector3((fx - 0.5f) * size, (fy - 0.5f) * size, z)); n.Add(Vector3.back); uv.Add(map(fx, fy));
            }
            for(int y = 0; y < N; y++) for(int x = 0; x < N; x++)
            {
                int i = start + y * (N + 1) + x;
                tri.AddRange(new[] { i, i + N + 1, i + 1, i + 1, i + N + 1, i + N + 2 });
            }
        }
        Grid(16, 2f, 0f, (x, y) => new Vector2(x * x * 0.95f + 0.02f, y * 0.5f + 0.22f * x * x + 0.02f));
        Grid(6, 1.2f, 0.15f, (x, y) => new Vector2(0.55f + x * 0.4f, 0.82f + y * 0.16f));
        var m = new Mesh { name = "TwoLayers" };
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, Out + "/TwoLayers.asset");
        return m;
    }

    static Texture2D MakeChecker()
    {
        var t = new Texture2D(256, 256);
        for(int y = 0; y < 256; y++) for(int x = 0; x < 256; x++)
            t.SetPixel(x, y, ((x / 16 + y / 16) & 1) == 0 ? new Color(0.9f, 0.9f, 0.9f) : new Color(0.62f, 0.66f, 0.72f));
        t.Apply(); return t;
    }

    // 512 px: ring, arrow up, dot right, fine grid (to see resolution)
    static Texture2D MakeSource()
    {
        const int S = 512; var t = new Texture2D(S, S, TextureFormat.RGBA32, false);
        for(int y = 0; y < S; y++) for(int x = 0; x < S; x++)
        {
            float u = (x + 0.5f) / S - 0.5f, w = (y + 0.5f) / S - 0.5f, r = Mathf.Sqrt(u * u + w * w);
            Color c = new Color(0, 0, 0, 0);
            if(r < 0.48f) c = new Color(0.95f, 0.95f, 1f, 1);
            if(r < 0.48f && (x % 32 < 2 || y % 32 < 2)) c = new Color(0.55f, 0.6f, 0.95f, 1);
            if(r < 0.48f && r > 0.44f) c = new Color(0.85f, 0.1f, 0.15f, 1);
            if(w > -0.05f && w < 0.36f && Mathf.Abs(u) < (0.36f - w) * 0.45f) c = new Color(0.1f, 0.3f, 1f, 1);
            if((u - 0.27f) * (u - 0.27f) + w * w < 0.005f) c = new Color(0.1f, 0.8f, 0.25f, 1);
            t.SetPixel(x, y, c);
        }
        t.Apply(); return t;
    }

    static Texture2D Save(Texture2D t, string name)
    {
        string p = Out + "/" + name + ".png"; File.WriteAllBytes(p, t.EncodeToPNG()); AssetDatabase.ImportAsset(p);
        var ti = (TextureImporter)AssetImporter.GetAtPath(p); ti.alphaIsTransparency = true; ti.wrapMode = TextureWrapMode.Clamp; ti.npotScale = TextureImporterNPOTScale.None; ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
    }

    static void Render(Camera cam, string path)
    {
        var rt = new RenderTexture(900, 700, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null; rt.Release();
    }
}
#endif
