using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MonakaLabo.DecalPlacer
{
    /// <summary>Decal box on the surface, in world space.</summary>
    public struct DecalFrame
    {
        public Vector3 center, right, up, normal;
        public Vector2 size;
        public float depth;
        public float facingLimit; // cos of angle limit

        /// <summary>World position -> decal space (x, y in 0..1 inside the image, z in -1..1 inside the depth range).</summary>
        public Vector3 ToDecal(Vector3 p)
        {
            Vector3 d = p - center;
            return new Vector3(Vector3.Dot(d, right) / size.x + 0.5f, Vector3.Dot(d, up) / size.y + 0.5f, Vector3.Dot(d, normal) / depth);
        }

        public Vector3 Corner(float x, float y) { return center + right * ((x - 0.5f) * size.x) + up * ((y - 0.5f) * size.y); }
    }

    /// <summary>Surface length of one UV unit on one triangle covered by the decal.</summary>
    public struct DensitySample
    {
        public float metersPerU, metersPerV, weight;
    }

    /// <summary>
    /// STEP1 + STEP2: projects the decal onto the mesh and bakes it into UV space, cut to the UV bounding rect of the decal.
    /// STEP3 (material settings) is done by DecalSlot using the _ST from RectToST.
    /// </summary>
    public static class DecalBaker
    {
        public const int Padding = 4;
        public const int AutoMaxSize = 4096;
        private static Material bakeMaterial;

        private static Material BakeMaterial
        {
            get
            {
                if(bakeMaterial == null)
                {
                    var shader = Shader.Find("Hidden/lilToonDecalPlacer/Bake");
                    if(shader == null) throw new System.Exception("Hidden/lilToonDecalPlacer/Bake shader not found");
                    bakeMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                }
                return bakeMaterial;
            }
        }

        public static bool TryGetFrame(DecalTarget t, DecalPlacement p, out DecalFrame f)
        {
            f = default;
            if(t == null || p == null || !p.HasAnchor) return false;
            if(!t.Evaluate(p.triangle, p.barycentric, p.uvChannel, out var pos, out var n, out var uvUp)) return false;
            Vector3 up = Quaternion.AngleAxis(-p.rotation, n) * uvUp;
            f.center = pos;
            f.normal = n;
            f.up = up;
            f.right = Vector3.Cross(n, up).normalized;
            f.size = new Vector2(Mathf.Max(1e-5f, p.size.x), Mathf.Max(1e-5f, p.size.y));
            f.depth = Mathf.Max(1e-5f, p.depth);
            f.facingLimit = t.HasNormals ? Mathf.Cos(p.angleLimit * Mathf.Deg2Rad) : -2f;
            return true;
        }

        /// <summary>UV bounding rect of every part of the mesh that the decal box covers.</summary>
        public static bool ComputeUVRect(DecalTarget t, DecalFrame f, int uvChannel, out Rect rect, List<DensitySample> density = null)
        {
            density?.Clear();
            rect = default;
            var uv = t.GetUVs(uvChannel);
            if(uv == null) return false;
            var tris = t.Triangles; var wp = t.WorldVertices;
            float minU = float.MaxValue, minV = float.MaxValue, maxU = float.MinValue, maxV = float.MinValue;
            var poly = new List<(Vector3 d, Vector2 uv)>(9);
            var tmp = new List<(Vector3 d, Vector2 uv)>(9);
            for(int i = 0; i < tris.Length; i += 3)
            {
                int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                Vector3 d0 = f.ToDecal(wp[i0]), d1 = f.ToDecal(wp[i1]), d2 = f.ToDecal(wp[i2]);
                if(d0.x < 0 && d1.x < 0 && d2.x < 0 || d0.x > 1 && d1.x > 1 && d2.x > 1) continue;
                if(d0.y < 0 && d1.y < 0 && d2.y < 0 || d0.y > 1 && d1.y > 1 && d2.y > 1) continue;
                if(d0.z < -1 && d1.z < -1 && d2.z < -1 || d0.z > 1 && d1.z > 1 && d2.z > 1) continue;
                Vector3 face = Vector3.Cross(wp[i1] - wp[i0], wp[i2] - wp[i0]).normalized;
                if(f.facingLimit > -1.5f)
                {
                    float facing = t.HasNormals
                        ? Mathf.Max(Vector3.Dot(t.WorldNormals[i0], f.normal), Vector3.Dot(t.WorldNormals[i1], f.normal), Vector3.Dot(t.WorldNormals[i2], f.normal))
                        : Vector3.Dot(face, f.normal);
                    if(facing < f.facingLimit) continue;
                }

                poly.Clear();
                poly.Add((d0, uv[i0])); poly.Add((d1, uv[i1])); poly.Add((d2, uv[i2]));
                Clip(poly, tmp, 0, false, 0f); Clip(poly, tmp, 0, true, 1f);
                Clip(poly, tmp, 1, false, 0f); Clip(poly, tmp, 1, true, 1f);
                Clip(poly, tmp, 2, false, -1f); Clip(poly, tmp, 2, true, 1f);
                foreach(var v in poly)
                {
                    minU = Mathf.Min(minU, v.uv.x); maxU = Mathf.Max(maxU, v.uv.x);
                    minV = Mathf.Min(minV, v.uv.y); maxV = Mathf.Max(maxV, v.uv.y);
                }

                // How long one UV unit is on the surface along U and V (the UV "squash" of this triangle)
                if(density != null && poly.Count >= 3)
                {
                    Vector2 t0 = uv[i0], t1 = uv[i1], t2 = uv[i2];
                    Vector3 e1 = wp[i1] - wp[i0], e2 = wp[i2] - wp[i0];
                    float du1 = t1.x - t0.x, dv1 = t1.y - t0.y, du2 = t2.x - t0.x, dv2 = t2.y - t0.y;
                    float det = du1 * dv2 - du2 * dv1;
                    if(Mathf.Abs(det) > 1e-12f)
                    {
                        float area = 0f;
                        for(int k = 0; k < poly.Count; k++)
                        {
                            Vector3 a = poly[k].d, b = poly[(k + 1) % poly.Count].d;
                            area += a.x * b.y - b.x * a.y;
                        }
                        density.Add(new DensitySample
                        {
                            metersPerU = ((e1 * dv2 - e2 * dv1) / det).magnitude,
                            metersPerV = ((e2 * du1 - e1 * du2) / det).magnitude,
                            weight = Mathf.Abs(area) * 0.5f,
                        });
                    }
                }
            }
            if(minU > maxU || minV > maxV) return false;
            rect = Rect.MinMaxRect(minU, minV, maxU, maxV);
            return true;
        }

        // Sutherland-Hodgman against one axis plane in decal space, interpolating UV
        private static void Clip(List<(Vector3 d, Vector2 uv)> poly, List<(Vector3 d, Vector2 uv)> tmp, int axis, bool isMax, float limit)
        {
            if(poly.Count == 0) return;
            tmp.Clear();
            for(int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                float da = isMax ? limit - a.d[axis] : a.d[axis] - limit;
                float db = isMax ? limit - b.d[axis] : b.d[axis] - limit;
                if(da >= 0) tmp.Add(a);
                if(da >= 0 != db >= 0)
                {
                    float k = da / (da - db);
                    tmp.Add((Vector3.Lerp(a.d, b.d, k), Vector2.Lerp(a.uv, b.uv, k)));
                }
            }
            poly.Clear(); poly.AddRange(tmp);
        }

        /// <summary>Output size for a UV rect (long side = resolution), and the rect grown by a few texels of padding.</summary>
        public static void Layout(Rect uvRect, int resolution, out Rect padded, out int width, out int height)
        {
            float su = Mathf.Max(uvRect.width, 1e-5f), sv = Mathf.Max(uvRect.height, 1e-5f);
            float scale = resolution / Mathf.Max(su, sv);
            Layout(uvRect, Mathf.CeilToInt(su * scale), Mathf.CeilToInt(sv * scale), out padded, out width, out height);
        }

        /// <summary>Explicit output size; the rect is grown by a few texels of padding.</summary>
        public static void Layout(Rect uvRect, int w, int h, out Rect padded, out int width, out int height)
        {
            float su = Mathf.Max(uvRect.width, 1e-5f), sv = Mathf.Max(uvRect.height, 1e-5f);
            width = Mathf.Clamp(w, 8, 8192);
            height = Mathf.Clamp(h, 8, 8192);
            // Keep the content size and add padding texels around it
            float tu = su / Mathf.Max(1, width - Padding * 2), tv = sv / Mathf.Max(1, height - Padding * 2);
            padded = Rect.MinMaxRect(uvRect.xMin - tu * Padding, uvRect.yMin - tv * Padding, uvRect.xMax + tu * Padding, uvRect.yMax + tv * Padding);
        }

        /// <summary>
        /// "Auto" resolution: width and height are chosen separately so that, even where the UV is squashed the most,
        /// one texel on the surface is no larger than one pixel of the source image.
        /// (lilToon decals map UV to the image with one scale per axis, so per-axis is the finest control there is.)
        /// </summary>
        public static void EstimateSize(Rect uvRect, List<DensitySample> density, DecalFrame f, Texture source, int maxSize, out int width, out int height)
        {
            int sw = source != null ? source.width : 512, sh = source != null ? source.height : 512;
            float pixelMeters = Mathf.Min(f.size.x / sw, f.size.y / sh);
            float needU = Percentile(density, s => s.metersPerU, 0.95f) / pixelMeters; // texels per UV unit
            float needV = Percentile(density, s => s.metersPerV, 0.95f) / pixelMeters;
            width = Mathf.Clamp(Mathf.CeilToInt(needU * uvRect.width) + Padding * 2, 8, maxSize);
            height = Mathf.Clamp(Mathf.CeilToInt(needV * uvRect.height) + Padding * 2, 8, maxSize);
        }

        private static float Percentile(List<DensitySample> s, System.Func<DensitySample, float> value, float q)
        {
            if(s == null || s.Count == 0) return 0f;
            var sorted = new List<DensitySample>(s);
            sorted.Sort((a, b) => value(a).CompareTo(value(b)));
            float total = 0f; foreach(var x in sorted) total += x.weight;
            if(total <= 0f) return value(sorted[sorted.Count - 1]);
            float acc = 0f;
            foreach(var x in sorted) { acc += x.weight; if(acc >= total * q) return value(x); }
            return value(sorted[sorted.Count - 1]);
        }

        /// <summary>Everything needed to bake one decal: frame, padded UV rect and output size.</summary>
        public static bool Plan(DecalTarget t, DecalPlacement p, out DecalFrame frame, out Rect padded, out int width, out int height)
        {
            padded = default; width = height = 0;
            if(!TryGetFrame(t, p, out frame)) return false;
            var density = p.resolution <= 0 ? new List<DensitySample>() : null;
            if(!ComputeUVRect(t, frame, p.uvChannel, out var rect, density)) return false;
            if(p.resolution <= 0)
            {
                EstimateSize(rect, density, frame, p.source, AutoMaxSize, out int w, out int h);
                Layout(rect, w, h, out padded, out width, out height);
            }
            else Layout(rect, p.resolution, out padded, out width, out height);
            return true;
        }

        /// <summary>lilToon decal _ST that maps the UV rect onto 0..1 of the baked texture.</summary>
        public static Vector4 RectToST(Rect r)
        {
            return new Vector4(1f / r.width, 1f / r.height, -r.x / r.width, -r.y / r.height);
        }

        public static RenderTexture CreateTarget(int width, int height)
        {
            var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave,
                name = "lilToonDecalPlacer Preview"
            };
            rt.Create();
            return rt;
        }

        /// <summary>Bakes the decal into rt, where rt covers uvRect of the mesh UV.</summary>
        public static void Render(DecalTarget t, DecalFrame f, Texture source, int uvChannel, Rect uvRect, RenderTexture rt)
        {
            var m = BakeMaterial;
            m.SetTexture("_DecalTex", source);
            m.SetMatrix("_LdpLocalToWorld", t.LocalToWorld);
            m.SetMatrix("_LdpNormalToWorld", t.NormalToWorld);
            m.SetVector("_LdpUVRect", new Vector4(uvRect.x, uvRect.y, uvRect.width, uvRect.height));
            m.SetFloat("_LdpUVChannel", uvChannel);
            m.SetFloat("_LdpFlipY", SystemInfo.graphicsUVStartsAtTop ? 1f : 0f);
            m.SetVector("_LdpCenter", f.center);
            m.SetVector("_LdpRight", f.right);
            m.SetVector("_LdpUp", f.up);
            m.SetVector("_LdpNormal", f.normal);
            m.SetVector("_LdpSizeDepth", new Vector4(f.size.x, f.size.y, f.depth, f.facingLimit));

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, new Color(0, 0, 0, 0));
            if(m.SetPass(0)) Graphics.DrawMeshNow(t.Mesh, Matrix4x4.identity, t.SubMesh);
            RenderTexture.active = prev;
        }

        /// <summary>Reads the bake back and spreads edge colors into empty texels (keeps alpha 0) so mipmaps do not darken the edges.</summary>
        public static Texture2D ReadBack(RenderTexture rt, int dilate = 8)
        {
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, false);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = prev;

            var px = tex.GetPixels32();
            int w = rt.width, h = rt.height;
            var valid = new bool[px.Length];
            for(int i = 0; i < px.Length; i++) valid[i] = px[i].a > 0;
            var next = new bool[px.Length];
            for(int it = 0; it < dilate; it++)
            {
                bool changed = false;
                System.Array.Copy(valid, next, valid.Length);
                for(int y = 0; y < h; y++)
                for(int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if(valid[i]) continue;
                    int r = 0, g = 0, b = 0, c = 0;
                    for(int oy = -1; oy <= 1; oy++)
                    for(int ox = -1; ox <= 1; ox++)
                    {
                        int nx = x + ox, ny = y + oy;
                        if(nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int j = ny * w + nx;
                        if(!valid[j]) continue;
                        r += px[j].r; g += px[j].g; b += px[j].b; c++;
                    }
                    if(c == 0) continue;
                    px[i] = new Color32((byte)(r / c), (byte)(g / c), (byte)(b / c), 0);
                    next[i] = true; changed = true;
                }
                System.Array.Copy(next, valid, valid.Length);
                if(!changed) break;
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>Writes a PNG asset with decal-friendly import settings and returns the imported texture.</summary>
        public static Texture2D SavePng(Texture2D tex, string assetPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if(AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 8; // the baked image is pre-distorted, so its footprint on screen is anisotropic
                ti.streamingMipmaps = true;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.maxTextureSize = Mathf.Max(tex.width, tex.height) <= 2048 ? 2048 : 8192;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }
    }
}
