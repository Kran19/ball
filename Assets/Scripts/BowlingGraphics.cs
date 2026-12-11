using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlayzoBowling
{
    public static class BowlingGraphics
    {
        private static readonly Dictionary<string, Sprite> SpriteCache = new Dictionary<string, Sprite>();
        private static Font cachedFont;

        public static Color Hex(string hex, float alpha = 1f)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            c.a = alpha;
            return c;
        }

        public static Font GetUIFont()
        {
            if (cachedFont != null)
                return cachedFont;

            try
            {
                cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            catch
            {
                cachedFont = null;
            }

            if (cachedFont == null)
            {
                try
                {
                    cachedFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "Helvetica", "Roboto" }, 24);
                }
                catch
                {
                    cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                }
            }
            return cachedFont;
        }

        // ==================== 3D MATERIALS & TEXTURES ====================

        public static Material CreateStandardMaterial(Color color, float metallic = 0f, float smoothness = 0.5f, Texture mainTex = null, Color? emission = null, float emissionIntensity = 1f)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            var mat = new Material(shader);
            mat.color = color;
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mainTex != null) mat.mainTexture = mainTex;

            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value * emissionIntensity);
            }
            return mat;
        }

        public static Material CreateUnlitMaterial(Color color, bool transparent = false)
        {
            Shader shader = transparent ? Shader.Find("Sprites/Default") : Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var mat = new Material(shader);
            mat.color = color;
            return mat;
        }

        public static Texture2D CreateWoodTexture(float repeatY)
        {
            int w = 512;
            int h = 1024;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            Color[] pixels = new Color[w * h];
            Color[] tones =
            {
                Hex("#d9a566"),
                Hex("#e5ba80"),
                Hex("#cf9a5a"),
                Hex("#dfae72"),
                Hex("#d3a05f")
            };

            var rng = new System.Random(1337);
            int px = 0;
            while (px < w)
            {
                int bw = rng.Next(22, 45);
                int endX = Mathf.Min(w, px + bw);
                Color baseTone = tones[rng.Next(tones.Length)];

                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = px; x < endX; x++)
                        pixels[row + x] = baseTone;
                }

                // Subtle vertical wood grain streaks
                for (int k = 0; k < 28; k++)
                {
                    int gx = px + rng.Next(2, Mathf.Max(3, endX - px - 1));
                    int gy = rng.Next(0, h);
                    int gh = rng.Next(40, 300);
                    float alpha = 0.03f + (float)rng.NextDouble() * 0.06f;
                    Color grain = new Color(90f / 255f, 50f / 255f, 10f / 255f, 1f);
                    for (int dy = 0; dy < gh; dy++)
                    {
                        int yy = (gy + dy) % h;
                        int idx = yy * w + Mathf.Clamp(gx, 0, w - 1);
                        pixels[idx] = Color.Lerp(pixels[idx], grain, alpha);
                    }
                }

                // Plank cross joints
                for (int k = 0; k < 5; k++)
                {
                    int jy = rng.Next(0, h - 2);
                    Color joint = new Color(60f / 255f, 30f / 255f, 5f / 255f, 1f);
                    for (int dy = 0; dy < 2; dy++)
                    {
                        int row = (jy + dy) * w;
                        for (int x = px; x < endX; x++)
                            pixels[row + x] = Color.Lerp(pixels[row + x], joint, 0.18f);
                    }
                }

                // Vertical plank seam
                Color seam = new Color(70f / 255f, 35f / 255f, 5f / 255f, 1f);
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    pixels[row + px] = Color.Lerp(pixels[row + px], seam, 0.36f);
                    if (px + 1 < w)
                        pixels[row + px + 1] = Color.Lerp(pixels[row + px + 1], seam, 0.18f);
                }

                px = endX;
            }

            tex.SetPixels(pixels);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 8;
            tex.Apply(true);
            return tex;
        }

        public static Texture2D CreatePinTexture()
        {
            int w = 8;
            int h = 256;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            Color white = Hex("#f6f6fb");
            Color red = Hex("#d6202a");
            Color[] px = new Color[w * h];

            // Canvas Y=0 is top in HTML; Texture2D Y=0 is bottom in Unity.
            // HTML bands at canvas y=52..72 and y=92..112 -> Unity y = (256-72)..(256-52) and (256-112)..(256-92)
            for (int y = 0; y < h; y++)
            {
                int htmlY = h - 1 - y;
                bool isBand = (htmlY >= 52 && htmlY < 72) || (htmlY >= 92 && htmlY < 112);
                Color c = isBand ? red : white;
                for (int x = 0; x < w; x++)
                    px[y * w + x] = c;
            }

            tex.SetPixels(px);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.Apply(true);
            return tex;
        }

        public static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        // ==================== 3D PROCEDURAL MESHES ====================

        public static Mesh CreatePinMesh()
        {
            // USBC 2.0x proportional profile (with scale 0.28f: height 0.762m, belly radius 0.121m, flat base radius 0.064m)
            Vector2[] profile =
            {
                new Vector2(0.000f, 0.00f),
                new Vector2(0.228f, 0.00f),
                new Vector2(0.320f, 0.22f),
                new Vector2(0.405f, 0.56f),
                new Vector2(0.432f, 0.90f),
                new Vector2(0.382f, 1.30f),
                new Vector2(0.275f, 1.62f),
                new Vector2(0.185f, 1.90f),
                new Vector2(0.185f, 2.10f),
                new Vector2(0.245f, 2.30f),
                new Vector2(0.255f, 2.50f),
                new Vector2(0.165f, 2.66f),
                new Vector2(0.000f, 2.72f)
            };

            return BuildLatheMesh("BowlingPinMesh", profile, 28, 1f);
        }

        /// <summary>
        /// Builds a closed, flat-bottom convex lower-body collider mesh matching the visual pin's
        /// base and belly geometry (y = 0 .. 0.454m at scale 0.28f). Combined with the upper
        /// neck/head CapsuleCollider, this gives exact ball-to-belly contact and rock-solid flat base stability.
        /// </summary>
        public static Mesh CreatePinLowerColliderMesh(float scale)
        {
            Vector2[] lowerProfile =
            {
                new Vector2(0.000f, 0.00f),
                new Vector2(0.228f, 0.00f),
                new Vector2(0.320f, 0.22f),
                new Vector2(0.405f, 0.56f),
                new Vector2(0.432f, 0.90f),
                new Vector2(0.382f, 1.30f),
                new Vector2(0.275f, 1.62f),
                new Vector2(0.000f, 1.62f)
            };

            return BuildLatheMesh("BowlingPinLowerColliderMesh", lowerProfile, 16, scale);
        }

        private static Mesh BuildLatheMesh(string meshName, Vector2[] profile, int segs, float scale)
        {
            int rows = profile.Length;
            int cols = segs + 1;
            var verts = new Vector3[rows * cols];
            var uvs = new Vector2[rows * cols];
            var tris = new List<int>((rows - 1) * segs * 6);

            float maxY = Mathf.Max(0.001f, profile[rows - 1].y);
            for (int r = 0; r < rows; r++)
            {
                float radius = profile[r].x * scale;
                float y = profile[r].y * scale;
                float v = profile[r].y / maxY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / segs;
                    float ang = u * Mathf.PI * 2f;
                    int idx = r * cols + c;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * radius, y, Mathf.Sin(ang) * radius);
                    uvs[idx] = new Vector2(u, v);
                }
            }

            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < segs; c++)
                {
                    int p00 = r * cols + c;
                    int p01 = (r + 1) * cols + c;
                    int p10 = r * cols + (c + 1);
                    int p11 = (r + 1) * cols + (c + 1);

                    tris.Add(p00); tris.Add(p01); tris.Add(p10);
                    tris.Add(p01); tris.Add(p11); tris.Add(p10);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateArrowMesh()
        {
            var mesh = new Mesh { name = "LaneArrowMesh" };
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0.14f),
                new Vector3(0.07f, 0f, -0.05f),
                new Vector3(-0.07f, 0f, -0.05f)
            };
            mesh.uv = new[]
            {
                new Vector2(0.5f, 1f),
                new Vector2(1f, 0f),
                new Vector2(0f, 0f)
            };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.RecalculateNormals();
            return mesh;
        }

        public static Mesh CreateTorusMesh(float majorRadius, float minorRadius, int radialSegs, int tubularSegs)
        {
            int cols = tubularSegs + 1;
            int rows = radialSegs + 1;
            var verts = new Vector3[rows * cols];
            var uvs = new Vector2[rows * cols];
            var tris = new List<int>(radialSegs * tubularSegs * 6);

            for (int r = 0; r <= radialSegs; r++)
            {
                float v = (float)r / radialSegs;
                float phi = v * Mathf.PI * 2f;
                float cosPhi = Mathf.Cos(phi);
                float sinPhi = Mathf.Sin(phi);

                for (int t = 0; t <= tubularSegs; t++)
                {
                    float u = (float)t / tubularSegs;
                    float theta = u * Mathf.PI * 2f;
                    float cosT = Mathf.Cos(theta);
                    float sinT = Mathf.Sin(theta);

                    float rad = majorRadius + minorRadius * cosPhi;
                    int idx = r * cols + t;
                    verts[idx] = new Vector3(rad * cosT, minorRadius * sinPhi, rad * sinT);
                    uvs[idx] = new Vector2(u, v);
                }
            }

            for (int r = 0; r < radialSegs; r++)
            {
                for (int t = 0; t < tubularSegs; t++)
                {
                    int a = r * cols + t;
                    int b = (r + 1) * cols + t;
                    int c = r * cols + (t + 1);
                    int d = (r + 1) * cols + (t + 1);
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            var mesh = new Mesh { name = "PedestalRingMesh" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh CreateQuadXZ(float width, float length, float uvRepeatX = 1f, float uvRepeatY = 1f)
        {
            float hw = width * 0.5f;
            float hl = length * 0.5f;
            var mesh = new Mesh { name = "LaneQuadMesh" };
            mesh.vertices = new[]
            {
                new Vector3(-hw, 0f, -hl),
                new Vector3(-hw, 0f,  hl),
                new Vector3( hw, 0f,  hl),
                new Vector3( hw, 0f, -hl)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, uvRepeatY),
                new Vector2(uvRepeatX, uvRepeatY),
                new Vector2(uvRepeatX, 0f)
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            return mesh;
        }

        public static GameObject CreateBallWithHoles(string name, Transform parent, Material ballMat, bool castShadows)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "BallBody";
            sphere.transform.SetParent(root.transform, false);
            sphere.transform.localScale = Vector3.one * (BowlingPhysicsConfig.BallRadius * 2f);
            SafeDestroy(sphere.GetComponent<Collider>());
            var mr = sphere.GetComponent<MeshRenderer>();
            mr.sharedMaterial = ballMat;
            mr.shadowCastingMode = castShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;

            Material holeMat = CreateUnlitMaterial(Hex("#080204"));
            Vector3[] holeDirs =
            {
                new Vector3( 0.10f, 0.72f, -0.68f).normalized,
                new Vector3(-0.18f, 0.78f, -0.60f).normalized,
                new Vector3( 0.22f, 0.55f, -0.80f).normalized
            };

            foreach (Vector3 n in holeDirs)
            {
                var h = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                h.name = "FingerHole";
                h.transform.SetParent(root.transform, false);
                h.transform.localPosition = n * (BowlingPhysicsConfig.BallRadius - 0.003f);
                h.transform.localRotation = Quaternion.FromToRotation(Vector3.up, n);
                h.transform.localScale = new Vector3(0.068f, 0.01f, 0.068f);
                SafeDestroy(h.GetComponent<Collider>());
                var hmr = h.GetComponent<MeshRenderer>();
                hmr.sharedMaterial = holeMat;
                hmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return root;
        }

        // ==================== PROCEDURAL UI SPRITES ====================

        private static Sprite MakeSprite(Texture2D tex, Vector4 border = default)
        {
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }

        private static float RoundedRectSDF(float px, float py, float cx, float cy, float hx, float hy, float r)
        {
            float dx = Mathf.Abs(px - cx) - (hx - r);
            float dy = Mathf.Abs(py - cy) - (hy - r);
            float ox = Mathf.Max(dx, 0f);
            float oy = Mathf.Max(dy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;
        }

        public static Sprite GetRoundedRectSprite(int radius = 16, int size = 64)
        {
            string key = $"rrect_{size}_{radius}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float h = size * 0.5f - 0.5f;
            float r = Mathf.Min(radius, h);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = RoundedRectSDF(x, y, c, c, h, h, r);
                    float a = Mathf.Clamp01(0.5f - d);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            int b = Mathf.Clamp(radius + 2, 2, size / 2 - 2);
            s = MakeSprite(tex, new Vector4(b, b, b, b));
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetRoundedBorderSprite(int radius, int borderWidth, Color fill, Color borderColor, int size = 64)
        {
            string key = $"rb_{size}_{radius}_{borderWidth}_{ColorUtility.ToHtmlStringRGBA(fill)}_{ColorUtility.ToHtmlStringRGBA(borderColor)}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float h = size * 0.5f - 0.5f;
            float r = Mathf.Min(radius, h);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dOuter = RoundedRectSDF(x, y, c, c, h, h, r);
                    float aOuter = Mathf.Clamp01(0.5f - dOuter);
                    float dInner = dOuter + borderWidth;
                    float tFill = Mathf.Clamp01(0.5f - dInner);
                    Color col = Color.Lerp(borderColor, fill, tFill);
                    col.a *= aOuter;
                    tex.SetPixel(x, y, col);
                }
            }

            int b = Mathf.Clamp(radius + borderWidth + 2, 4, size / 2 - 2);
            s = MakeSprite(tex, new Vector4(b, b, b, b));
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetGradientButtonSprite(Color top, Color bottom, Color bottomLip, int radius = 16, int size = 96, int lipHeight = 6)
        {
            string key = $"gbtn_{ColorUtility.ToHtmlStringRGBA(top)}_{ColorUtility.ToHtmlStringRGBA(bottom)}_{ColorUtility.ToHtmlStringRGBA(bottomLip)}_{radius}_{lipHeight}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float h = size * 0.5f - 0.5f;
            float r = Mathf.Min(radius, h);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dFull = RoundedRectSDF(x, y, c, c, h, h, r);
                    float aFull = Mathf.Clamp01(0.5f - dFull);
                    if (aFull <= 0.001f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    // Upper face shifted up by lipHeight
                    float faceCenterY = c + lipHeight * 0.5f;
                    float faceHalfY = h - lipHeight * 0.5f;
                    float dFace = RoundedRectSDF(x, y, c, faceCenterY, h, faceHalfY, Mathf.Min(r, faceHalfY));
                    float tFace = Mathf.Clamp01(0.5f - dFace);

                    float gradT = Mathf.Clamp01((y - lipHeight) / Mathf.Max(1f, size - lipHeight - 1f));
                    Color faceCol = Color.Lerp(bottom, top, gradT);
                    Color col = Color.Lerp(bottomLip, faceCol, tFace);
                    col.a *= aFull;
                    tex.SetPixel(x, y, col);
                }
            }

            int b = Mathf.Clamp(radius + 2, 4, size / 2 - 4);
            int bBot = Mathf.Clamp(radius + lipHeight + 2, 4, size / 2 - 2);
            s = MakeSprite(tex, new Vector4(b, bBot, b, b));
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetVerticalGradientSprite(Color top, Color bottom, int radius = 0, int width = 32, int height = 128)
        {
            string key = $"vgrad_{ColorUtility.ToHtmlStringRGBA(top)}_{ColorUtility.ToHtmlStringRGBA(bottom)}_{radius}_{width}_{height}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            float cx = (width - 1) * 0.5f;
            float cy = (height - 1) * 0.5f;
            float hx = width * 0.5f - 0.5f;
            float hy = height * 0.5f - 0.5f;

            for (int y = 0; y < height; y++)
            {
                float t = (float)y / (height - 1);
                Color grad = Color.Lerp(bottom, top, t);
                for (int x = 0; x < width; x++)
                {
                    float a = radius > 0 ? Mathf.Clamp01(0.5f - RoundedRectSDF(x, y, cx, cy, hx, hy, radius)) : 1f;
                    Color c = grad;
                    c.a *= a;
                    tex.SetPixel(x, y, c);
                }
            }

            Vector4 border = radius > 0 ? new Vector4(radius + 1, radius + 1, radius + 1, radius + 1) : Vector4.zero;
            s = MakeSprite(tex, border);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetPowerBarGradientSprite()
        {
            string key = "power_grad";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int w = 16, h = 170;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color green = Hex("#3ec25a");
            Color yellow = Hex("#ffd23f");
            Color red = Hex("#ff3b3b");

            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);
                Color c = t < 0.5f ? Color.Lerp(green, yellow, t * 2f) : Color.Lerp(yellow, red, (t - 0.5f) * 2f);
                for (int x = 0; x < w; x++)
                    tex.SetPixel(x, y, c);
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetCircleSprite(Color fill, Color border, int borderPx = 0, int size = 96)
        {
            string key = $"circ_{size}_{borderPx}_{ColorUtility.ToHtmlStringRGBA(fill)}_{ColorUtility.ToHtmlStringRGBA(border)}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float rad = size * 0.5f - 1f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                    float aOuter = Mathf.Clamp01(rad - dist + 0.5f);
                    if (borderPx > 0)
                    {
                        float tInner = Mathf.Clamp01((rad - borderPx) - dist + 0.5f);
                        Color col = Color.Lerp(border, fill, tInner);
                        col.a *= aOuter;
                        tex.SetPixel(x, y, col);
                    }
                    else
                    {
                        Color col = fill;
                        col.a *= aOuter;
                        tex.SetPixel(x, y, col);
                    }
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetRadialOverlaySprite(Color centerCol, Color edgeCol, float centerYNorm = 0.54f, bool addStars = false)
        {
            string key = $"rad_{ColorUtility.ToHtmlStringRGBA(centerCol)}_{ColorUtility.ToHtmlStringRGBA(edgeCol)}_{centerYNorm}_{addStars}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int w = 256, h = 512;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            {
                float ny = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    float nx = (float)x / (w - 1);
                    float dx = (nx - 0.5f) * 1.1f;
                    float dy = (ny - centerYNorm) * 1.4f;
                    float d = Mathf.Clamp01((Mathf.Sqrt(dx * dx + dy * dy) - 0.18f) / 0.72f);
                    Color c = Color.Lerp(centerCol, edgeCol, d * d);

                    if (addStars && ny > 0.35f)
                    {
                        float gx = (x % 28) - 14f;
                        float gy = (y % 28) - 14f;
                        float sd = Mathf.Sqrt(gx * gx + gy * gy);
                        if (sd < 1.5f)
                        {
                            float fade = Mathf.Clamp01((ny - 0.35f) / 0.65f) * 0.22f * (1f - sd / 1.5f);
                            c = Color.Lerp(c, Color.white, fade);
                            c.a = Mathf.Max(c.a, fade);
                        }
                    }

                    tex.SetPixel(x, y, c);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetMachineHeaderSprite()
        {
            const string key = "machine_header";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int w = 430, h = 132;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color topBlue1 = Hex("#17236a");
            Color topBlue2 = Hex("#0a1040");
            Color woodTop = Hex("#3a2a1e");
            Color woodBot = Hex("#1a1008");
            Color bulb = Hex("#9fc4ff");

            for (int y = 0; y < h; y++)
            {
                int fromTop = h - 1 - y;
                for (int x = 0; x < w; x++)
                {
                    Color c;
                    if (fromTop < 14)
                    {
                        c = Color.Lerp(topBlue1, topBlue2, fromTop / 14f);
                        float bx = (x % 22) - 11f;
                        float by = fromTop - 7f;
                        float bd = Mathf.Sqrt(bx * bx + by * by);
                        if (bd < 3f)
                            c = Color.Lerp(c, bulb, Mathf.Clamp01(1f - bd / 3f));
                    }
                    else if (fromTop >= h - 3)
                    {
                        c = Color.black;
                    }
                    else
                    {
                        float t = (fromTop - 14f) / (h - 17f);
                        c = Color.Lerp(woodTop, woodBot, t);
                    }
                    tex.SetPixel(x, y, c);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetGoldBaySprite()
        {
            const string key = "gold_bay";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int w = 268, h = 84;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color gold1 = Hex("#d6ad45");
            Color gold2 = Hex("#b98a2c");
            Color frame = Hex("#8a8f9c");
            float cx = (w - 1) * 0.5f, cy = (h - 1) * 0.5f;
            float hx = w * 0.5f - 0.5f, hy = h * 0.5f - 0.5f;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float dOut = RoundedRectSDF(x, y, cx, cy, hx, hy, 8f);
                    float aOut = Mathf.Clamp01(0.5f - dOut);
                    if (aOut <= 0.001f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    float dIn = dOut + 4f;
                    float tIn = Mathf.Clamp01(0.5f - dIn);

                    int stripe = ((x + (h - y)) / 6) & 1;
                    Color gCol = stripe == 0 ? gold1 : gold2;

                    // Inset dark vignette shadow
                    float edgeDist = Mathf.Min(Mathf.Min(x - 4, w - 5 - x), Mathf.Min(y - 4, h - 5 - y));
                    float shadow = Mathf.Clamp01(1f - edgeDist / 12f) * 0.45f;
                    gCol = Color.Lerp(gCol, Color.black, shadow);

                    Color col = Color.Lerp(frame, gCol, tIn);
                    col.a *= aOut;
                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetCenterTriangleEmblemSprite()
        {
            const string key = "tri_emblem";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int w = 260, h = 132;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color[] px = new Color[w * h];

            Color blueTop = Hex("#6fb2ff");
            Color blueBot = Hex("#1a4fb8");
            Color stroke = Hex("#c9d6ee");
            Color pinWhite = Color.white;
            Color pinRed = Hex("#cc3333");
            Color ballRed = Hex("#d4172a");

            Vector2 a = new Vector2(6f, h - 6f);
            Vector2 b = new Vector2(w - 6f, h - 6f);
            Vector2 c = new Vector2(w * 0.5f, 6f);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float dTri = TriangleSDF(p, a, b, c);
                    Color col = Color.clear;

                    if (dTri <= 4f)
                    {
                        float aBorder = Mathf.Clamp01(4f - dTri);
                        float tFill = Mathf.Clamp01(-dTri - 1.5f);
                        float grad = Mathf.Clamp01((float)y / h);
                        Color fill = Color.Lerp(blueBot, blueTop, grad);
                        col = Color.Lerp(stroke, fill, tFill);
                        col.a = aBorder;
                    }

                    // 3 Mini Pins (scaled 2x from SVG viewBox 130x66)
                    float[][] miniPins =
                    {
                        new[] { 107f, h - 42f, 7f, 26f },
                        new[] { 131f, h - 40f, 7f, 28f },
                        new[] { 155f, h - 42f, 7f, 26f }
                    };
                    foreach (float[] mp in miniPins)
                    {
                        float dp = RoundedRectSDF(x, y, mp[0], mp[1], mp[2], mp[3], 6f);
                        if (dp <= 2.5f)
                        {
                            float ap = Mathf.Clamp01(2.5f - dp);
                            float pf = Mathf.Clamp01(-dp);
                            Color pc = Color.Lerp(pinRed, pinWhite, pf);
                            col = BlendOver(col, new Color(pc.r, pc.g, pc.b, ap));
                        }
                    }

                    // Glossy Red Ball (SVG cx=65, cy=42, r=14 -> 2x: 130, h-84, r=28)
                    Vector2 bc = new Vector2(130f, h - 84f);
                    float db = Vector2.Distance(p, bc) - 28f;
                    if (db <= 1f)
                    {
                        float ab = Mathf.Clamp01(1f - db);
                        Color bCol = ballRed;
                        float hl = Vector2.Distance(p, new Vector2(120f, h - 74f));
                        if (hl < 9f)
                            bCol = Color.Lerp(bCol, Color.white, (1f - hl / 9f) * 0.48f);
                        col = BlendOver(col, new Color(bCol.r, bCol.g, bCol.b, ab));
                    }

                    px[y * w + x] = col;
                }
            }

            tex.SetPixels(px);
            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetGlossyBallIconSprite(Color baseColor)
        {
            string key = $"ballicon_{ColorUtility.ToHtmlStringRGB(baseColor)}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int size = 96;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float c = (size - 1) * 0.5f;
            float r = size * 0.5f - 2f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / r;
                    float dy = (y - c) / r;
                    float d2 = dx * dx + dy * dy;
                    float dist = Mathf.Sqrt(d2);
                    float a = Mathf.Clamp01((1f - dist) * r + 0.5f);
                    if (a <= 0.001f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    float nz = Mathf.Sqrt(Mathf.Max(0f, 1f - d2));
                    Vector3 normal = new Vector3(dx, dy, nz).normalized;
                    Vector3 lightDir = new Vector3(-0.45f, 0.55f, 0.7f).normalized;
                    float diff = Mathf.Clamp01(Vector3.Dot(normal, lightDir));
                    float spec = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(normal, (lightDir + Vector3.forward).normalized)), 24f);

                    Color col = baseColor * (0.42f + 0.72f * diff);
                    col = Color.Lerp(col, Color.white, spec * 0.65f);

                    // Subtle finger holes on icon
                    float h1 = Vector2.Distance(new Vector2(dx, dy), new Vector2(0.08f, 0.25f));
                    float h2 = Vector2.Distance(new Vector2(dx, dy), new Vector2(-0.18f, 0.04f));
                    float h3 = Vector2.Distance(new Vector2(dx, dy), new Vector2(0.16f, -0.02f));
                    if (h1 < 0.11f || h2 < 0.11f || h3 < 0.11f)
                        col = Color.Lerp(col, new Color(0.04f, 0.02f, 0.04f, 1f), 0.85f);

                    col.a = a;
                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        // ==================== CRISP VECTOR-STYLE ICON SPRITES ====================

        public static Sprite GetCoinIcon()
        {
            const string key = "icon_coin";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;
            Color outer = Hex("#d99100");
            Color mid = Hex("#ffd84a");
            Color shine = Hex("#fff5b0");

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                    float a = Mathf.Clamp01(28f - d);
                    if (a <= 0.001f) { tex.SetPixel(x, y, Color.clear); continue; }
                    Color col = d > 22f ? outer : Color.Lerp(outer, mid, (y / (float)sz) * 0.65f + 0.35f);
                    if (Mathf.Abs(d - 18f) < 1.8f) col = Color.Lerp(col, outer, 0.55f);
                    // Vertical coin bar in center
                    if (Mathf.Abs(x - c) < 3.5f && Mathf.Abs(y - c) < 10f) col = shine;
                    float sp = Vector2.Distance(new Vector2(x, y), new Vector2(c - 8f, c + 9f));
                    if (sp < 8f) col = Color.Lerp(col, shine, (1f - sp / 8f) * 0.55f);
                    col.a = a;
                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetStarIcon(bool filled)
        {
            string key = filled ? "icon_star_on" : "icon_star_off";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;
            Color fillCol = filled ? Hex("#ffd23f") : new Color(1f, 1f, 1f, 0.25f);
            Color hiCol = Hex("#fff2a0");

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Star5SDF(new Vector2(x - c, y - c), 26f, 0.45f);
                    float a = Mathf.Clamp01(0.8f - d);
                    Color col = filled ? Color.Lerp(fillCol, hiCol, Mathf.Clamp01((y - 16f) / 36f) * 0.4f) : fillCol;
                    col.a *= a;
                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetLockIcon()
        {
            const string key = "icon_lock";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;
            Color body = Hex("#ffd23f");
            Color shackle = Hex("#d0d6e8");

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    Color col = Color.clear;
                    // Shackle arch
                    if (y >= 32)
                    {
                        float sd = Mathf.Abs(Vector2.Distance(new Vector2(x, y), new Vector2(c, 36f)) - 12f) - 3.5f;
                        if (sd < 1f) col = BlendOver(col, new Color(shackle.r, shackle.g, shackle.b, Mathf.Clamp01(1f - sd)));
                    }
                    // Lock body
                    float bd = RoundedRectSDF(x, y, c, 22f, 16f, 13f, 5f);
                    if (bd < 1f)
                    {
                        Color bc = body;
                        if (Vector2.Distance(new Vector2(x, y), new Vector2(c, 22f)) < 3.5f)
                            bc = Hex("#4a3300");
                        col = BlendOver(col, new Color(bc.r, bc.g, bc.b, Mathf.Clamp01(1f - bd)));
                    }
                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetBackArrowIcon()
        {
            const string key = "icon_back";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float d1 = SegmentSDF(p, new Vector2(14, 32), new Vector2(52, 32)) - 3.2f;
                    float d2 = SegmentSDF(p, new Vector2(14, 32), new Vector2(30, 48)) - 3.2f;
                    float d3 = SegmentSDF(p, new Vector2(14, 32), new Vector2(30, 16)) - 3.2f;
                    float d = Mathf.Min(d1, Mathf.Min(d2, d3));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(0.8f - d)));
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetDotsMenuIcon()
        {
            const string key = "icon_dots";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float[] ys = { 16f, 32f, 48f };
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = 999f;
                    foreach (float yy in ys)
                        d = Mathf.Min(d, Vector2.Distance(new Vector2(x, y), new Vector2(32f, yy)) - 4.8f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(0.8f - d)));
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetChatBubbleIcon()
        {
            const string key = "icon_chat";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            Color green = Hex("#3ec25a");
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dBox = RoundedRectSDF(x, y, 32f, 36f, 22f, 16f, 6f);
                    float dTail = TriangleSDF(new Vector2(x, y), new Vector2(18f, 22f), new Vector2(30f, 22f), new Vector2(18f, 10f));
                    float d = Mathf.Min(dBox, dTail);
                    float a = Mathf.Clamp01(0.8f - d);
                    tex.SetPixel(x, y, new Color(green.r, green.g, green.b, a));
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetNoteIcon()
        {
            const string key = "icon_note";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            Color grey = Hex("#9a9aa6");
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float dOut = RoundedRectSDF(x, y, 32f, 32f, 20f, 20f, 3f);
                    float dBorder = Mathf.Abs(dOut + 2f) - 2.2f;
                    // Folded corner bottom-right
                    if (x > 36 && y < 28 && (x - 36) + (28 - y) > 16)
                        dBorder = 99f;
                    float dFold1 = SegmentSDF(new Vector2(x, y), new Vector2(36, 12), new Vector2(36, 26)) - 2f;
                    float dFold2 = SegmentSDF(new Vector2(x, y), new Vector2(36, 26), new Vector2(52, 26)) - 2f;
                    float dFold3 = SegmentSDF(new Vector2(x, y), new Vector2(36, 12), new Vector2(52, 26)) - 2f;
                    float d = Mathf.Min(Mathf.Min(dBorder, dFold1), Mathf.Min(dFold2, dFold3));
                    tex.SetPixel(x, y, new Color(grey.r, grey.g, grey.b, Mathf.Clamp01(0.8f - d)));
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetSmileyIcon(int variant = 0)
        {
            // variant: 0=main smiley, 1=clap/star burst, 2=laugh, 3=wow, 4=fire
            string key = $"icon_emo_{variant}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 72;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;
            Color gold = Hex("#ffd23f");
            Color dark = Hex("#3a2600");
            Color cyan = Hex("#52c7ff");
            Color orange = Hex("#ff6a1a");

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    Color col = Color.clear;

                    if (variant == 4) // Fire
                    {
                        float dOuter = Vector2.Distance(new Vector2((x - c) * 1.25f, (y - 30f) * 0.9f), Vector2.zero) - 22f;
                        float tip = Mathf.Max(0f, (y - 34f) * 0.5f);
                        dOuter += tip * 0.35f;
                        if (dOuter < 1f)
                        {
                            float t = Mathf.Clamp01((y - 12f) / 48f);
                            Color fc = Color.Lerp(Hex("#ff2e1f"), Hex("#ffd23f"), t);
                            col = new Color(fc.r, fc.g, fc.b, Mathf.Clamp01(1f - dOuter));
                        }
                        float dIn = Vector2.Distance(new Vector2((x - c) * 1.3f, (y - 24f) * 1.0f), Vector2.zero) - 11f;
                        if (dIn < 1f)
                            col = BlendOver(col, new Color(1f, 0.96f, 0.65f, Mathf.Clamp01(1f - dIn)));
                    }
                    else if (variant == 1) // Clap / Gold Burst + Hands
                    {
                        float dFace = Vector2.Distance(p, new Vector2(c, c)) - 26f;
                        if (dFace < 1f) col = new Color(gold.r, gold.g, gold.b, Mathf.Clamp01(1f - dFace));
                        float dH1 = RoundedRectSDF(x, y, c - 6f, c - 2f, 9f, 13f, 5f);
                        float dH2 = RoundedRectSDF(x, y, c + 6f, c + 2f, 9f, 13f, 5f);
                        if (dH1 < 1f) col = BlendOver(col, new Color(orange.r, orange.g, orange.b, Mathf.Clamp01(1f - dH1)));
                        if (dH2 < 1f) col = BlendOver(col, new Color(1f, 0.85f, 0.35f, Mathf.Clamp01(1f - dH2)));
                        float dSp = Star5SDF(new Vector2(x - (c + 14f), y - (c + 16f)), 10f, 0.45f);
                        if (dSp < 1f) col = BlendOver(col, new Color(1f, 1f, 1f, Mathf.Clamp01(1f - dSp)));
                    }
                    else
                    {
                        float dFace = Vector2.Distance(p, new Vector2(c, c)) - 30f;
                        if (dFace < 1f) col = new Color(gold.r, gold.g, gold.b, Mathf.Clamp01(1f - dFace));

                        // Eyes
                        float eL = Vector2.Distance(p, new Vector2(c - 10f, c + 7f)) - 4.2f;
                        float eR = Vector2.Distance(p, new Vector2(c + 10f, c + 7f)) - 4.2f;
                        if (eL < 1f || eR < 1f)
                            col = BlendOver(col, new Color(dark.r, dark.g, dark.b, Mathf.Clamp01(1f - Mathf.Min(eL, eR))));

                        if (variant == 0) // Smile
                        {
                            float arc = Mathf.Abs(Vector2.Distance(p, new Vector2(c, c + 2f)) - 15f) - 2.6f;
                            if (y < c - 2f && x > c - 15f && x < c + 15f && arc < 1f)
                                col = BlendOver(col, new Color(dark.r, dark.g, dark.b, Mathf.Clamp01(1f - arc)));
                        }
                        else if (variant == 2) // Laugh + tears
                        {
                            float mouth = Vector2.Distance(new Vector2(x - c, (y - (c - 6f)) * 1.2f), Vector2.zero) - 13f;
                            if (y < c - 4f && mouth < 1f)
                                col = BlendOver(col, new Color(dark.r, dark.g, dark.b, Mathf.Clamp01(1f - mouth)));
                            float tL = Vector2.Distance(p, new Vector2(c - 18f, c + 2f)) - 4.5f;
                            float tR = Vector2.Distance(p, new Vector2(c + 18f, c + 2f)) - 4.5f;
                            if (tL < 1f || tR < 1f)
                                col = BlendOver(col, new Color(cyan.r, cyan.g, cyan.b, Mathf.Clamp01(1f - Mathf.Min(tL, tR))));
                        }
                        else if (variant == 3) // Surprised O-mouth
                        {
                            float om = Vector2.Distance(new Vector2((x - c) * 1.25f, y - (c - 11f)), Vector2.zero) - 8f;
                            if (om < 1f)
                                col = BlendOver(col, new Color(dark.r, dark.g, dark.b, Mathf.Clamp01(1f - om)));
                        }
                    }

                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetHomeTileIcon(int kind)
        {
            // 0 = Ball Shop, 1 = Settings Gear, 2 = Daily Gift Box
            string key = $"tile_icon_{kind}";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 72;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    Color col = Color.clear;

                    if (kind == 0) // Bowling Ball + Pin
                    {
                        float pin = RoundedRectSDF(x, y, c + 12f, c + 2f, 7f, 20f, 6f);
                        if (pin < 1f)
                        {
                            Color pc = (y > 44 && y < 50) ? Hex("#d6202a") : Color.white;
                            col = BlendOver(col, new Color(pc.r, pc.g, pc.b, Mathf.Clamp01(1f - pin)));
                        }
                        float ball = Vector2.Distance(p, new Vector2(c - 9f, c - 6f)) - 17f;
                        if (ball < 1f)
                        {
                            Color bc = Hex("#e0262f");
                            if (Vector2.Distance(p, new Vector2(c - 14f, c)) < 5f)
                                bc = Color.Lerp(bc, Color.white, 0.45f);
                            col = BlendOver(col, new Color(bc.r, bc.g, bc.b, Mathf.Clamp01(1f - ball)));
                        }
                    }
                    else if (kind == 1) // Settings Gear
                    {
                        Vector2 d = p - new Vector2(c, c);
                        float dist = d.magnitude;
                        float ang = Mathf.Atan2(d.y, d.x);
                        float teeth = Mathf.Sin(ang * 8f) * 3.5f;
                        float outer = dist - (20f + teeth);
                        float hole = 9f - dist;
                        float gear = Mathf.Max(outer, hole);
                        if (gear < 1f)
                        {
                            Color gc = Hex("#d0d9f0");
                            col = new Color(gc.r, gc.g, gc.b, Mathf.Clamp01(1f - gear));
                        }
                    }
                    else // Daily Gift Box
                    {
                        float box = RoundedRectSDF(x, y, c, c - 5f, 18f, 15f, 4f);
                        float lid = RoundedRectSDF(x, y, c, c + 12f, 21f, 5f, 3f);
                        float dBox = Mathf.Min(box, lid);
                        if (dBox < 1f)
                        {
                            bool ribbon = Mathf.Abs(x - c) < 4.5f || Mathf.Abs(y - (c - 5f)) < 4f;
                            Color gc = ribbon ? Hex("#ffe56e") : Hex("#ff4d6d");
                            col = BlendOver(col, new Color(gc.r, gc.g, gc.b, Mathf.Clamp01(1f - dBox)));
                        }
                        float bowL = Mathf.Abs(Vector2.Distance(p, new Vector2(c - 7f, c + 21f)) - 6f) - 2.2f;
                        float bowR = Mathf.Abs(Vector2.Distance(p, new Vector2(c + 7f, c + 21f)) - 6f) - 2.2f;
                        float bow = Mathf.Min(bowL, bowR);
                        if (bow < 1f)
                            col = BlendOver(col, new Color(1f, 0.9f, 0.43f, Mathf.Clamp01(1f - bow)));
                    }

                    tex.SetPixel(x, y, col);
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetPlayIcon()
        {
            const string key = "icon_play";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            Vector2 a = new Vector2(22f, 14f);
            Vector2 b = new Vector2(22f, 50f);
            Vector2 c = new Vector2(52f, 32f);
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = TriangleSDF(new Vector2(x, y), a, b, c) - 3.5f;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(0.8f - d)));
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        public static Sprite GetGlobeIcon()
        {
            const string key = "icon_globe";
            if (SpriteCache.TryGetValue(key, out Sprite s)) return s;

            int sz = 64;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            Vector2 center = new Vector2(32f, 32f);
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    Vector2 p = new Vector2(x, y);
                    float dist = Vector2.Distance(p, center);
                    float ring = Mathf.Abs(dist - 22f) - 2.0f;

                    float ex = (x - 32f) / 10f;
                    float ey = (y - 32f) / 22f;
                    float meridian = Mathf.Abs((Mathf.Sqrt(ex * ex + ey * ey) - 1f) * 10f) - 1.6f;
                    float equator = Mathf.Abs(y - 32f) - 1.6f;
                    float latN = Mathf.Abs(y - 44f) - 1.4f;
                    float latS = Mathf.Abs(y - 20f) - 1.4f;
                    float inner = Mathf.Min(Mathf.Min(meridian, equator), Mathf.Min(latN, latS));
                    if (dist > 21f) inner = 99f;

                    float d = Mathf.Min(ring, inner);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(0.8f - d)));
                }
            }

            s = MakeSprite(tex);
            SpriteCache[key] = s;
            return s;
        }

        // ==================== SDF MATH HELPERS ====================

        private static Color BlendOver(Color dst, Color src)
        {
            float outA = src.a + dst.a * (1f - src.a);
            if (outA < 0.0001f) return Color.clear;
            Color res = (src * src.a + dst * dst.a * (1f - src.a)) / outA;
            res.a = outA;
            return res;
        }

        private static float SegmentSDF(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(0.0001f, Vector2.Dot(ba, ba)));
            return (pa - ba * h).magnitude;
        }

        private static float TriangleSDF(Vector2 p, Vector2 p0, Vector2 p1, Vector2 p2)
        {
            Vector2 e0 = p1 - p0, e1 = p2 - p1, e2 = p0 - p2;
            Vector2 v0 = p - p0, v1 = p - p1, v2 = p - p2;
            Vector2 pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Vector2.Dot(e0, e0));
            Vector2 pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Vector2.Dot(e1, e1));
            Vector2 pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Vector2.Dot(e2, e2));
            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            Vector2 d = Vector2.Min(Vector2.Min(
                new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
                new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));
            return -Mathf.Sqrt(d.x) * Mathf.Sign(d.y);
        }

        private static float Star5SDF(Vector2 p, float r, float rf)
        {
            // Rotate so top point points straight up (+Y)
            Vector2 k1 = new Vector2(0.809016994375f, -0.587785252292f);
            Vector2 k2 = new Vector2(-k1.x, k1.y);
            p.x = Mathf.Abs(p.x);
            p -= 2f * Mathf.Max(Vector2.Dot(k1, p), 0f) * k1;
            p -= 2f * Mathf.Max(Vector2.Dot(k2, p), 0f) * k2;
            p.x = Mathf.Abs(p.x);
            p.y -= r;
            Vector2 ba = rf * new Vector2(-k1.y, k1.x) - new Vector2(0f, 1f);
            float h = Mathf.Clamp(Vector2.Dot(p, ba) / Vector2.Dot(ba, ba), 0f, r);
            return (p - ba * h).magnitude * Mathf.Sign(p.y * ba.x - p.x * ba.y);
        }
    }
}
