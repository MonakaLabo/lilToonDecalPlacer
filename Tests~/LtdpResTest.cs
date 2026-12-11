#if UNITY_EDITOR
using System.IO;
using MonakaLabo.DecalPlacer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Fixed 512 vs Auto on a mesh whose UV is squashed hard on one side.
public static class LtdpResTest
{
    const string Out = "Assets/lTDPTest/OutRes";
    public static void Run()
    {
        string outDir = System.Environment.GetCommandLineArgs()[System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-ltdpOut") + 1];
        ShaderUtil.allowAsyncCompilation = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        Directory.CreateDirectory(Out);
        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.position = new Vector3(0, 0, -3.3f); cam.fieldOfView = 40;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.15f, 0.15f, 0.2f);
        new GameObject("Sun").AddComponent<Light>().type = LightType.Directional;

        var src = Save(MakeGrid(), "grid_src");
        var log = new System.Text.StringBuilder();
        foreach(var (name, x, res) in new[] { ("Fixed512", -1.05f, 512), ("Auto", 1.05f, 0) })
        {
            var go = new GameObject(name); go.transform.position = new Vector3(x, 0, 0);
            go.AddComponent<MeshFilter>().sharedMesh = Plane(name);
            var mat = new Material(Shader.Find("lilToon")); mat.SetFloat("_Cull", 0);
            AssetDatabase.CreateAsset(mat, Out + "/" + name + ".mat");
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            var t = DecalTarget.Create(r, 0);
            t.Raycast(new Ray(cam.transform.position, (go.transform.position - cam.transform.position).normalized), out int tri, out var bary, out _);
            var p = ScriptableObject.CreateInstance<DecalPlacement>();
            p.source = src; p.slot = "2nd"; p.triangle = tri; p.barycentric = bary; p.size = new Vector2(1.8f, 1.8f); p.depth = 0.3f; p.resolution = res;
            var saved = DecalPlacerCore.Apply(t, p, Out + "/" + name);
            log.AppendLine(name + ": " + saved.output.width + "x" + saved.output.height);
        }
        var rt = new RenderTexture(1400, 700, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
        File.WriteAllBytes(Path.Combine(outDir, "res_compare.png"), tex.EncodeToPNG());
        File.WriteAllText(Path.Combine(outDir, "res_log.txt"), log.ToString());
        EditorApplication.Exit(0);
    }

    // 2x2 plane; U is squashed hard on the left (u = x^3), V is uniform
    static Mesh Plane(string n)
    {
        const int N = 48;
        var v = new Vector3[(N + 1) * (N + 1)]; var uv = new Vector2[v.Length]; var nn = new Vector3[v.Length];
        for(int y = 0; y <= N; y++) for(int x = 0; x <= N; x++)
        {
            float fx = x / (float)N, fy = y / (float)N; int i = y * (N + 1) + x;
            v[i] = new Vector3(fx * 2 - 1, fy * 2 - 1, 0); nn[i] = Vector3.back; uv[i] = new Vector2(fx * fx * fx, fy);
        }
        var tri = new int[N * N * 6]; int k = 0;
        for(int y = 0; y < N; y++) for(int x = 0; x < N; x++)
        { int i = y * (N + 1) + x; tri[k++] = i; tri[k++] = i + N + 1; tri[k++] = i + 1; tri[k++] = i + 1; tri[k++] = i + N + 1; tri[k++] = i + N + 2; }
        var m = new Mesh { vertices = v, uv = uv, normals = nn, triangles = tri }; m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, Out + "/" + n + "_mesh.asset");
        return m;
    }

    // Fine grid: 1px-ish lines every 16px, plus text-like detail
    static Texture2D MakeGrid()
    {
        const int S = 512; var t = new Texture2D(S, S, TextureFormat.RGBA32, false);
        for(int y = 0; y < S; y++) for(int x = 0; x < S; x++)
        {
            bool line = x % 16 < 2 || y % 16 < 2;
            bool dot = ((x / 4 + y / 4) & 1) == 0 && x > 192 && x < 320 && y > 192 && y < 320;
            t.SetPixel(x, y, line ? new Color(0.1f, 0.2f, 0.9f, 1) : dot ? new Color(0.9f, 0.2f, 0.1f, 1) : new Color(1, 1, 1, 1));
        }
        t.Apply(); return t;
    }

    static Texture2D Save(Texture2D t, string n)
    {
        string p = Out + "/" + n + ".png"; File.WriteAllBytes(p, t.EncodeToPNG()); AssetDatabase.ImportAsset(p);
        var ti = (TextureImporter)AssetImporter.GetAtPath(p); ti.npotScale = TextureImporterNPOTScale.None; ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
    }
}
#endif
