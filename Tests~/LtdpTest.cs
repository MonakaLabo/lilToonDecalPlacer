#if UNITY_EDITOR
using System;
using System.IO;
using MonakaLabo.DecalPlacer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity.exe -batchmode -quit -projectPath <lTEM> -executeMethod LtdpTest.Run -ltdpOut <dir> -logFile <log>
public static class LtdpTest
{
    const string OutAssets = "Assets/lTDPTest/Out";

    public static void Run()
    {
        int code = 0;
        try { RunInternal(GetArg("-ltdpOut") ?? Path.GetFullPath("Temp/ltdp")); }
        catch(Exception e) { Debug.LogException(e); code = 1; }
        if(Application.isBatchMode) EditorApplication.Exit(code);
    }

    static void RunInternal(string outDir)
    {
        Directory.CreateDirectory(outDir);
        ShaderUtil.allowAsyncCompilation = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        Directory.CreateDirectory(OutAssets);
        foreach(var g in AssetDatabase.FindAssets("", new[] { "Packages/com.monakalabo.liltoon-exmain/Shaders" })) { var ap = AssetDatabase.GUIDToAssetPath(g); if(ap.EndsWith(".lilcontainer")) AssetDatabase.ImportAsset(ap, ImportAssetOptions.ForceUpdate); }

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.position = new Vector3(0, -1.1f, -9f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.15f, 0.15f, 0.2f);
        cam.fieldOfView = 40;
        var light = new GameObject("Sun").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(20, -10, 0);

        var checker = SaveTex(MakeChecker(), "checker");
        var decal = SaveTex(MakeDecal(), "decal_src");

        // A: distorted UV plane, lilToon Main 2nd
        var a = MakeObject("A_lilToon2nd", DistortedPlane(), "lilToon", checker, new Vector3(-2.3f, 0, 0));
        // B: same plane, lilToonExMain Main 4th (if installed)
        var exShader = Shader.Find("lilToonExMain/lilToon");
        var b = MakeObject("B_lTEM4th", DistortedPlane(), exShader != null ? "lilToonExMain/lilToon" : "lilToon", checker, new Vector3(0, 0, 0));
        // C: sphere (UVs stretch towards the poles), decal near the upper front
        var sphereMesh = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
        var c = MakeObject("C_sphere", sphereMesh, "lilToon", checker, new Vector3(2.3f, 0, 0));
        c.transform.localScale = Vector3.one * 2f;
        // D: SkinnedMeshRenderer with a scaled + rotated transform
        var d = new GameObject("D_skinned");
        d.transform.position = new Vector3(0, -2.5f, 0);
        d.transform.rotation = Quaternion.Euler(0, 30, 0);
        d.transform.localScale = Vector3.one * 0.7f;
        var smr = d.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = DistortedPlane();
        var dmat = new Material(Shader.Find("lilToon")); dmat.SetTexture("_MainTex", checker); dmat.SetFloat("_Cull", 0);
        AssetDatabase.CreateAsset(dmat, OutAssets + "/D_skinned.mat");
        smr.sharedMaterial = dmat;
        smr.updateWhenOffscreen = true;

        var log = new System.Text.StringBuilder();
        Place(a, cam, decal, "2nd", new Vector2(0.9f, 0.9f), 0f, 0.3f, log);
        Place(b, cam, decal, exShader != null ? "4th" : "3rd", new Vector2(0.6f, 1.0f), 30f, 0.3f, log);
        Place(c, cam, decal, "2nd", new Vector2(0.9f, 0.9f), 0f, 0.6f, log, new Vector2(0, 0.55f));

        Place(d, cam, decal, "3rd", new Vector2(0.6f, 0.6f), 0f, 0.3f, log);
        Render(cam, Path.Combine(outDir, "result.png"));

        // Preview path (MaterialPropertyBlock) on A: turn the material layer off and show the RT through the block instead
        var amat = a.GetComponent<Renderer>().sharedMaterial;
        amat.SetFloat("_UseMain2ndTex", 0);
        var t = DecalTarget.Create(a.GetComponent<Renderer>(), 0);
        var p = AssetDatabase.LoadAssetAtPath<DecalPlacement>(OutAssets + "/A_lilToon2nd.asset");
        DecalBaker.TryGetFrame(t, p, out var f);
        DecalBaker.ComputeUVRect(t, f, 0, out var rect);
        DecalBaker.Layout(rect, 1024, out var padded, out int w, out int h);
        var rt = DecalBaker.CreateTarget(w, h);
        DecalBaker.Render(t, f, p.source, 0, padded, rt);
        var mpb = new MaterialPropertyBlock();
        DecalSlot.Get(amat, "2nd").ApplyPreview(mpb, rt, DecalBaker.RectToST(padded), Color.white, 0);
        a.GetComponent<Renderer>().SetPropertyBlock(mpb, 0);
        Render(cam, Path.Combine(outDir, "preview_mpb.png"));

        foreach(var n in new[] { "A_lilToon2nd", "B_lTEM4th", "C_sphere" })
        {
            string src = Path.GetFullPath(OutAssets + "/" + n + ".png");
            if(File.Exists(src)) File.Copy(src, Path.Combine(outDir, "baked_" + n + ".png"), true);
        }
        File.WriteAllText(Path.Combine(outDir, "log.txt"), log.ToString());
        Debug.Log("[LTDP] done\n" + log);
    }

    static void Place(GameObject go, Camera cam, Texture2D src, string slot, Vector2 size, float rot, float depth, System.Text.StringBuilder log, Vector2? screenOffset = null)
    {
        var r = go.GetComponent<Renderer>();
        var t = DecalTarget.Create(r, 0);
        Vector3 aim = go.transform.position + (Vector3)(screenOffset ?? Vector2.zero);
        var ray = new Ray(cam.transform.position, (aim - cam.transform.position).normalized);
        if(!t.Raycast(ray, out int tri, out var bary, out _)) { log.AppendLine(go.name + ": raycast miss"); return; }
        var p = ScriptableObject.CreateInstance<DecalPlacement>();
        p.source = src; p.slot = slot; p.triangle = tri; p.barycentric = bary;
        p.size = size; p.rotation = rot; p.depth = depth; p.resolution = 1024;
        var saved = DecalPlacerCore.Apply(t, p, OutAssets + "/" + go.name);
        var mat = r.sharedMaterial;
        var s = DecalSlot.Get(mat, slot);
        log.AppendLine($"{go.name}: shader={mat.shader.name} slot={slot} saved={(saved != null)} tex={(saved ? saved.output.width + "x" + saved.output.height : "-")} " +
                       $"ST={mat.GetTextureScale(s.Tex)}/{mat.GetTextureOffset(s.Tex)} use={mat.GetFloat(s.UseTex)} kw={s.GetKeyword(mat)}");
        t.Dispose();
    }

    static GameObject MakeObject(string name, Mesh mesh, string shader, Texture2D mainTex, Vector3 pos)
    {
        var go = new GameObject(name);
        go.transform.position = pos;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mat = new Material(Shader.Find(shader));
        mat.SetTexture("_MainTex", mainTex);
        if(mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0);
        AssetDatabase.CreateAsset(mat, OutAssets + "/" + name + ".mat");
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    // 2x2 plane facing -Z with strongly non-uniform, sheared UVs
    static Mesh DistortedPlane()
    {
        const int N = 32;
        var v = new Vector3[(N + 1) * (N + 1)]; var uv = new Vector2[v.Length]; var n = new Vector3[v.Length];
        for(int y = 0; y <= N; y++)
        for(int x = 0; x <= N; x++)
        {
            float fx = x / (float)N, fy = y / (float)N;
            int i = y * (N + 1) + x;
            v[i] = new Vector3(fx * 2 - 1, fy * 2 - 1, 0);
            n[i] = Vector3.back;
            float u = fx * fx;
            uv[i] = new Vector2(u, fy * 0.5f + 0.25f * u);
        }
        var tri = new int[N * N * 6]; int k = 0;
        for(int y = 0; y < N; y++)
        for(int x = 0; x < N; x++)
        {
            int i = y * (N + 1) + x;
            tri[k++] = i; tri[k++] = i + N + 1; tri[k++] = i + 1;
            tri[k++] = i + 1; tri[k++] = i + N + 1; tri[k++] = i + N + 2;
        }
        var m = new Mesh { name = "DistortedPlane", vertices = v, uv = uv, normals = n, triangles = tri };
        m.RecalculateBounds();
        AssetDatabase.CreateAsset(m, OutAssets + "/DistortedPlane_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".asset");
        return m;
    }

    static Texture2D MakeChecker()
    {
        var t = new Texture2D(256, 256);
        for(int y = 0; y < 256; y++) for(int x = 0; x < 256; x++)
            t.SetPixel(x, y, ((x / 32 + y / 32) & 1) == 0 ? new Color(0.85f, 0.85f, 0.85f) : new Color(0.55f, 0.6f, 0.65f));
        t.Apply(); return t;
    }

    // Red disc with a blue arrow pointing up and a green dot on the right (orientation check)
    static Texture2D MakeDecal()
    {
        const int S = 256;
        var t = new Texture2D(S, S, TextureFormat.RGBA32, false);
        for(int y = 0; y < S; y++) for(int x = 0; x < S; x++)
        {
            float u = (x + 0.5f) / S - 0.5f, v = (y + 0.5f) / S - 0.5f;
            float r = Mathf.Sqrt(u * u + v * v);
            Color c = new Color(0, 0, 0, 0);
            if(r < 0.47f) c = new Color(0.9f, 0.1f, 0.1f, 1);
            if(r < 0.47f && r > 0.43f) c = Color.white;
            if(v > 0.0f && v < 0.38f && Mathf.Abs(u) < (0.38f - v) * 0.5f) c = new Color(0.1f, 0.3f, 1f, 1);
            if((u - 0.28f) * (u - 0.28f) + v * v < 0.006f) c = new Color(0.1f, 0.9f, 0.2f, 1);
            t.SetPixel(x, y, c);
        }
        t.Apply(); return t;
    }

    static Texture2D SaveTex(Texture2D t, string name)
    {
        string p = OutAssets + "/" + name + ".png";
        File.WriteAllBytes(p, t.EncodeToPNG());
        AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
        var ti = (TextureImporter)AssetImporter.GetAtPath(p);
        ti.alphaIsTransparency = true; ti.wrapMode = TextureWrapMode.Clamp; ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
    }

    static void Render(Camera cam, string path)
    {
        var rt = new RenderTexture(1500, 1000, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null;
        cam.targetTexture = null;
        rt.Release();
    }

    static string GetArg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for(int i = 0; i < args.Length - 1; i++) if(args[i] == name) return args[i + 1];
        return null;
    }
}
#endif
