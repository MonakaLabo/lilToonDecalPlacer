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

    /// <summary>The part of the mesh the decal lands on: only the surface connected to the decal center.</summary>
    public sealed class DecalCoverage
    {
        public struct Sample
        {
            public Vector3 dPdu, dPdv; // surface vector of one UV unit along U / V on this triangle
            public float weight;       // covered area in decal space
        }

        public readonly List<int> triangles = new List<int>();
        public readonly List<Vector2> points = new List<Vector2>(); // UVs of the covered (clipped) polygons
        public readonly List<int> polygonSizes = new List<int>();   // number of points of each triangle's polygon, in order
        public readonly List<Sample> samples = new List<Sample>();
        public bool IsEmpty => triangles.Count == 0;
    }

    /// <summary>How to bake one decal: where it sits in UV, at which lilToon decal angle, and at what size.</summary>
    public struct BakePlan
    {
        public DecalFrame frame;
        public DecalCoverage coverage;
        public float angle;   // lilToon _MainNthTexAngle (radians)
        public Rect rect;     // padded, in rotated UV space: q = R(angle) (uv - 0.5) + 0.5
        public int width, height;
        public float detail;  // 1 = every part keeps the source pixel size; < 1 = shrunk to fit the source resolution
        public Vector2 stretchSize; // "stretch only" size before fitting (texels)
        public float[] costs;       // stretch-only area for each angle 0..89 deg (for diagrams / debugging)
        public Vector4 ST => DecalBaker.RectToST(rect);
    }

    /// <summary>
    /// STEP1 + STEP2: projects the decal onto the mesh and bakes it into UV space, cut to the (rotated) UV rect of the decal.
    /// STEP3 (material settings) is done by DecalSlot using BakePlan.ST and BakePlan.angle.
    /// </summary>
    public static class DecalBaker
    {
        public const int Padding = 4;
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

        //--------------------------------------------------------------------------------------------------------------
        // STEP1: which part of the mesh the decal covers

        /// <summary>
        /// Triangles inside the decal box that face the decal, limited to the surface connected (in 3D, across UV seams)
        /// to the triangle under the decal center. Other parts that happen to be inside the box (the far side, eyelashes,
        /// the inside of the mouth ...) are left out.
        /// </summary>
        public static DecalCoverage Analyze(DecalTarget t, DecalFrame f, int uvChannel, int anchorTriangle)
        {
            var cov = new DecalCoverage();
            var uv = t.GetUVs(uvChannel);
            if(uv == null) return cov;
            var tris = t.Triangles; var wp = t.WorldVertices;
            int triCount = tris.Length / 3;

            // Candidates: triangles that touch the box and face the decal
            var polyStart = new int[triCount];
            var polyCount = new int[triCount];
            var polyArea = new float[triCount];
            var allPoints = new List<Vector2>();
            var poly = new List<(Vector3 d, Vector2 uv)>(9);
            var tmp = new List<(Vector3 d, Vector2 uv)>(9);
            for(int tri = 0; tri < triCount; tri++)
            {
                int i0 = tris[tri * 3], i1 = tris[tri * 3 + 1], i2 = tris[tri * 3 + 2];
                Vector3 d0 = f.ToDecal(wp[i0]), d1 = f.ToDecal(wp[i1]), d2 = f.ToDecal(wp[i2]);
                if(d0.x < 0 && d1.x < 0 && d2.x < 0 || d0.x > 1 && d1.x > 1 && d2.x > 1) continue;
                if(d0.y < 0 && d1.y < 0 && d2.y < 0 || d0.y > 1 && d1.y > 1 && d2.y > 1) continue;
                if(d0.z < -1 && d1.z < -1 && d2.z < -1 || d0.z > 1 && d1.z > 1 && d2.z > 1) continue;
                if(f.facingLimit > -1.5f)
                {
                    float facing = t.HasNormals
                        ? Mathf.Max(Vector3.Dot(t.WorldNormals[i0], f.normal), Vector3.Dot(t.WorldNormals[i1], f.normal), Vector3.Dot(t.WorldNormals[i2], f.normal))
                        : Vector3.Dot(Vector3.Cross(wp[i1] - wp[i0], wp[i2] - wp[i0]).normalized, f.normal);
                    if(facing < f.facingLimit) continue;
                }

                poly.Clear();
                poly.Add((d0, uv[i0])); poly.Add((d1, uv[i1])); poly.Add((d2, uv[i2]));
                Clip(poly, tmp, 0, false, 0f); Clip(poly, tmp, 0, true, 1f);
                Clip(poly, tmp, 1, false, 0f); Clip(poly, tmp, 1, true, 1f);
                Clip(poly, tmp, 2, false, -1f); Clip(poly, tmp, 2, true, 1f);
                if(poly.Count < 3) continue;

                polyStart[tri] = allPoints.Count;
                polyCount[tri] = poly.Count;
                float area = 0f;
                for(int k = 0; k < poly.Count; k++)
                {
                    allPoints.Add(poly[k].uv);
                    Vector3 a = poly[k].d, b = poly[(k + 1) % poly.Count].d;
                    area += a.x * b.y - b.x * a.y;
                }
                area = Mathf.Abs(area) * 0.5f;
                if(area <= 0f) area = 1e-9f;
                polyArea[tri] = area;
            }

            // Keep only the surface connected to the decal center
            var selected = new bool[triCount];
            var queue = new Queue<int>();
            if(t.IsValidTriangle(anchorTriangle) && polyCount[anchorTriangle] > 0)
            {
                selected[anchorTriangle] = true;
                queue.Enqueue(anchorTriangle);
                while(queue.Count > 0)
                {
                    int tri = queue.Dequeue();
                    foreach(int nb in t.Neighbors(tri))
                    {
                        if(selected[nb] || polyCount[nb] == 0) continue;
                        selected[nb] = true;
                        queue.Enqueue(nb);
                    }
                }
            }
            else
            {
                for(int tri = 0; tri < triCount; tri++) selected[tri] = polyCount[tri] > 0;
            }

            for(int tri = 0; tri < triCount; tri++)
            {
                if(!selected[tri]) continue;
                cov.triangles.Add(tri);
                for(int k = 0; k < polyCount[tri]; k++) cov.points.Add(allPoints[polyStart[tri] + k]);
                cov.polygonSizes.Add(polyCount[tri]);

                int i0 = tris[tri * 3], i1 = tris[tri * 3 + 1], i2 = tris[tri * 3 + 2];
                Vector2 t0 = uv[i0], t1 = uv[i1], t2 = uv[i2];
                Vector3 e1 = wp[i1] - wp[i0], e2 = wp[i2] - wp[i0];
                float du1 = t1.x - t0.x, dv1 = t1.y - t0.y, du2 = t2.x - t0.x, dv2 = t2.y - t0.y;
                float det = du1 * dv2 - du2 * dv1;
                if(Mathf.Abs(det) < 1e-12f) continue; // no UV area: nothing to measure
                cov.samples.Add(new DecalCoverage.Sample
                {
                    dPdu = (e1 * dv2 - e2 * dv1) / det,
                    dPdv = (e2 * du1 - e1 * du2) / det,
                    weight = polyArea[tri],
                });
            }
            return cov;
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

        //--------------------------------------------------------------------------------------------------------------
        // STEP2: angle and size of the baked image

        /// <summary>
        /// Picks the lilToon decal angle and the output size.
        /// 1. "Stretch only": the size at which even the most squashed part of the UV keeps one source pixel per texel.
        /// 2. The angle (0..90 deg) that makes that size the smallest.
        /// 3. Auto resolution: if larger than the source image's square, shrink both axes by the same factor to fit it.
        ///    Fixed resolution: scale to the given long side.
        /// </summary>
        public static bool Plan(DecalTarget t, DecalPlacement p, out BakePlan plan)
        {
            plan = default;
            if(!TryGetFrame(t, p, out var frame)) return false;
            var cov = Analyze(t, frame, p.uvChannel, p.triangle);
            if(cov.IsEmpty || cov.points.Count == 0) return false;

            int sw = p.source != null ? p.source.width : 512, sh = p.source != null ? p.source.height : 512;
            float pixelMeters = Mathf.Min(frame.size.x / sw, frame.size.y / sh);

            float bestCost = float.MaxValue, bestAngle = 0f;
            float bestW = 0, bestH = 0;
            Rect bestRect = default;
            var costs = new float[90];
            var mx = new float[cov.samples.Count]; var my = new float[cov.samples.Count]; var wt = new float[cov.samples.Count];
            for(int deg = 0; deg < 90; deg++)
            {
                float ang = deg * Mathf.Deg2Rad, c = Mathf.Cos(ang), s = Mathf.Sin(ang);
                Rect r = RotatedBounds(cov.points, c, s);
                float w, h;
                if(cov.samples.Count > 0)
                {
                    for(int i = 0; i < cov.samples.Count; i++)
                    {
                        var smp = cov.samples[i];
                        mx[i] = (smp.dPdu * c - smp.dPdv * s).magnitude; // surface length of one unit along the image X
                        my[i] = (smp.dPdu * s + smp.dPdv * c).magnitude;
                        wt[i] = smp.weight;
                    }
                    w = Percentile(mx, wt, 0.95f) / pixelMeters * r.width;
                    h = Percentile(my, wt, 0.95f) / pixelMeters * r.height;
                }
                else { w = r.width; h = r.height; }
                float cost = Mathf.Max(w, 1e-6f) * Mathf.Max(h, 1e-6f);
                costs[deg] = cost;
                if(cost < bestCost - 1e-9f) { bestCost = cost; bestAngle = ang; bestRect = r; bestW = w; bestH = h; }
            }

            float scale, detail = 1f;
            if(p.resolution <= 0)
            {
                int limit = Mathf.Max(sw, sh) - Padding * 2;
                scale = Mathf.Min(1f, limit / Mathf.Max(bestW, bestH, 1e-6f));
                detail = scale;
            }
            else scale = (p.resolution - Padding * 2) / Mathf.Max(bestW, bestH, 1e-6f);
            int cw = Mathf.Max(4, Mathf.CeilToInt(bestW * scale)), ch = Mathf.Max(4, Mathf.CeilToInt(bestH * scale));

            plan.frame = frame;
            plan.coverage = cov;
            plan.angle = bestAngle;
            plan.stretchSize = new Vector2(bestW, bestH);
            plan.costs = costs;
            plan.width = Mathf.Min(cw + Padding * 2, 8192);
            plan.height = Mathf.Min(ch + Padding * 2, 8192);
            plan.detail = p.resolution <= 0 ? detail : Mathf.Min(1f, scale);
            float tu = Mathf.Max(bestRect.width, 1e-6f) / cw, tv = Mathf.Max(bestRect.height, 1e-6f) / ch;
            plan.rect = Rect.MinMaxRect(bestRect.xMin - tu * Padding, bestRect.yMin - tv * Padding, bestRect.xMax + tu * Padding, bestRect.yMax + tv * Padding);
            return true;
        }

        /// <summary>Bounds of q = R(angle) (uv - 0.5) + 0.5, the space lilToon's decal angle rotates into.</summary>
        private static Rect RotatedBounds(List<Vector2> pts, float c, float s)
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach(var uv in pts)
            {
                float x = uv.x - 0.5f, y = uv.y - 0.5f;
                float qx = x * c - y * s + 0.5f, qy = x * s + y * c + 0.5f;
                if(qx < minX) minX = qx; if(qx > maxX) maxX = qx;
                if(qy < minY) minY = qy; if(qy > maxY) maxY = qy;
            }
            return Rect.MinMaxRect(minX, minY, maxX, maxY);
        }

        private static float Percentile(float[] v, float[] w, float q)
        {
            int n = v.Length;
            if(n == 0) return 0f;
            var idx = new int[n];
            for(int i = 0; i < n; i++) idx[i] = i;
            System.Array.Sort(idx, (a, b) => v[a].CompareTo(v[b]));
            float total = 0f; for(int i = 0; i < n; i++) total += w[i];
            if(total <= 0f) return v[idx[n - 1]];
            float acc = 0f;
            for(int i = 0; i < n; i++) { acc += w[idx[i]]; if(acc >= total * q) return v[idx[i]]; }
            return v[idx[n - 1]];
        }

        /// <summary>lilToon decal _ST that maps the rect onto 0..1 of the baked texture.</summary>
        public static Vector4 RectToST(Rect r)
        {
            return new Vector4(1f / r.width, 1f / r.height, -r.x / r.width, -r.y / r.height);
        }

        //--------------------------------------------------------------------------------------------------------------
        // Rendering

        public static RenderTexture CreateTarget(int width, int height)
        {
            var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = HideFlags.HideAndDontSave,
                name = "lilToonDecalPlacer Preview"
            };
            rt.Create();
            return rt;
        }

        /// <summary>Bakes the decal into rt. Only the covered triangles are drawn.</summary>
        public static void Render(DecalTarget t, BakePlan plan, Texture source, int uvChannel, RenderTexture rt)
        {
            var f = plan.frame;
            var m = BakeMaterial;
            m.SetTexture("_DecalTex", source);
            m.SetMatrix("_LdpLocalToWorld", t.LocalToWorld);
            m.SetMatrix("_LdpNormalToWorld", t.NormalToWorld);
            m.SetVector("_LdpUVRect", new Vector4(plan.rect.x, plan.rect.y, plan.rect.width, plan.rect.height));
            m.SetFloat("_LdpAngle", plan.angle);
            m.SetFloat("_LdpUVChannel", uvChannel);
            m.SetFloat("_LdpFlipY", SystemInfo.graphicsUVStartsAtTop ? 1f : 0f);
            m.SetVector("_LdpCenter", f.center);
            m.SetVector("_LdpRight", f.right);
            m.SetVector("_LdpUp", f.up);
            m.SetVector("_LdpNormal", f.normal);
            m.SetVector("_LdpSizeDepth", new Vector4(f.size.x, f.size.y, f.depth, f.facingLimit));

            var mesh = t.GetDrawMesh(plan.coverage.triangles);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, new Color(0, 0, 0, 0));
            if(m.SetPass(0)) Graphics.DrawMeshNow(mesh, Matrix4x4.identity, 0);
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
                int longSide = Mathf.Max(tex.width, tex.height);
                ti.maxTextureSize = longSide <= 1024 ? 1024 : longSide <= 2048 ? 2048 : longSide <= 4096 ? 4096 : 8192;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }
    }
}
