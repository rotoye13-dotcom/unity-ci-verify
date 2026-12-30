// パリピ砲「Distortion Human」v8 立体包囲版 生成ツール (Unity 2022.3 / SDK非依存)
// v8: 壁投影を廃止し全要素をアバター周囲360°・上下へ立体配置（背景球/都市円筒/
// 4方向複製タイポ等）。ワールド空間に実在し、半径5m以内の付近の人にも同じ立体
// 演出が見える（カメラ追従の画面効果ではない）。モロ視界ジャックで視界を埋める。
// 安全性: 生成前確認ダイアログ、クリップパス検証（Stage配下以外は生成中止）、
// プレビューはStage複製単体のみ再生しアバター階層に一切触らない。
// メニュー: Tools > パリピ砲 > 生成ウィンドウ
// 歌詞は同梱しない。音源はロト個人用に同梱（Audio/DistortionHuman.mp3）。配布・販売不可。
// 表示範囲: 全要素がアバター中心から半径 rangeRadius（既定5m）の球内に収まる配置
// （ParipiRange.cs で一元管理）。距離フェードON時は半径外の視点から透明になる。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace ParipiCannon
{
    public class ParipiCannonBuilder : EditorWindow
    {
        AudioClip songClip;
        float syncOffset = ParipiTimeline.DefaultSyncOffset;
        bool questMode = false;
        float rangeRadius = ParipiRange.DefaultRadius; // 表示半径[m]
        bool useRangeFade = true;                      // 距離フェードシェーダーを使う
        float fadeWidth = ParipiRange.DefaultFadeWidth;
        string pathPrefix = "ParipiCannon/Stage/";
        // プレビュー再生状態
        bool previewing; double previewStart; GameObject previewStage; AudioSource previewAudio;
        AnimationClip previewClip;
        const string GenDir = "Assets/ParipiCannon/Generated";
        const string TexDir = "Assets/ParipiCannon/Textures";
        const string DefaultAudioPath = "Assets/ParipiCannon/Audio/DistortionHuman.mp3";

        [MenuItem("Tools/パリピ砲/生成ウィンドウ")]
        static void Open() => GetWindow<ParipiCannonBuilder>("パリピ砲");

        void OnGUI()
        {
            EditorGUILayout.LabelField("パリピ砲 Distortion Human v8 立体包囲版 (3:16 / BPM200)", EditorStyles.boldLabel);
            if (songClip == null) songClip = AssetDatabase.LoadAssetAtPath<AudioClip>(DefaultAudioPath);
            songClip = (AudioClip)EditorGUILayout.ObjectField("音源 (既定: 同梱mp3)", songClip, typeof(AudioClip), false);
            syncOffset = EditorGUILayout.FloatField("同期オフセット秒 (+で演出遅延)", syncOffset);
            questMode = EditorGUILayout.Toggle("Quest向け粒子数", questMode);
            rangeRadius = Mathf.Max(0.5f, EditorGUILayout.FloatField("表示半径 m (中心から)", rangeRadius));
            useRangeFade = EditorGUILayout.Toggle("距離フェード (半径外から不可視)", useRangeFade);
            if (useRangeFade)
                fadeWidth = Mathf.Clamp(EditorGUILayout.FloatField("フェード幅 m", fadeWidth), 0.05f, rangeRadius);
            EditorGUILayout.HelpBox("全演出要素はアバター中心から半径" + rangeRadius.ToString("0.0") +
                "mの球内に収まります。距離フェードONで、半径より遠い視点からは透明になります" +
                "（シェーダー未対応環境ではOFFにしてください。その場合も球内配置は維持されます）。",
                MessageType.Info);
            pathPrefix = EditorGUILayout.TextField("アニメーションパス接頭辞", pathPrefix);
            EditorGUILayout.HelpBox("アバター配下を選択していれば接頭辞は自動計算されます（手動欄はアバター外の単体テスト用）。" +
                "Modular Avatarがあれば、生成ボタンだけでメニュー・トグル・FX統合まで自動設定します。", MessageType.Info);
            if (GUILayout.Button("生成する", GUILayout.Height(36))) Build();
            if (!previewing)
            {
                if (GUILayout.Button("プレビュー再生（メニュー不要・演出確認用）", GUILayout.Height(28)))
                    StartPreview();
            }
            else if (GUILayout.Button("プレビュー停止", GUILayout.Height(28))) StopPreview();
        }

        // ---------- 素材 ----------
        Sprite LoadSprite(string file)
        {
            string path = TexDir + "/" + file;
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) { Debug.LogError("テクスチャが見つかりません: " + path); return null; }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            // PPU=テクスチャ幅にして「スケール1 = 幅1m」に正規化（範囲計算の前提）
            float ppu = tex != null ? tex.width : 100f;
            if (imp.textureType != TextureImporterType.Sprite ||
                Mathf.Abs(imp.spritePixelsPerUnit - ppu) > 0.5f)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.alphaIsTransparency = true;
                imp.spritePixelsPerUnit = ppu;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        // 距離フェード用マテリアル（要素ごとに中心オフセットが違うため個別生成）
        // useRangeFade=OFF またはシェーダーが見つからない場合は null（既定マテリアル）
        // glow=true: 加算発光シェーダー（距離フェード内蔵）。false: 通常ブレンド距離フェード。
        // useRangeFade=OFF時はフェード半径を巨大にして実質無効化（発光は維持）。
        Material RangeMaterial(string matName, string texFile, Vector3 centerOffsetLocal,
                               bool glow = false, float intensity = 1.6f)
        {
            string shaderName = glow ? "ParipiCannon/Glow" : "ParipiCannon/RangeFade";
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[パリピ砲] " + shaderName + "シェーダーが見つかりません。" +
                    "Assets/ParipiCannon/Shaders/ を確認してね。既定マテリアルで生成します。");
                return null;
            }
            Directory.CreateDirectory(GenDir);
            string path = GenDir + "/Mat_" + matName + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
            else mat.shader = shader;
            if (texFile != null)
                mat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + texFile));
            mat.SetColor("_Color", Color.white); // 色は頂点カラー（SpriteRenderer/粒子色）で付ける
            if (glow)
            {
                mat.SetFloat("_Intensity", intensity);
                mat.SetFloat("_RimStrength", 0.9f);
                mat.SetFloat("_ScanlineStrength", 0.16f);
                mat.SetFloat("_GlitchStrength", 0.012f);
                mat.SetFloat("_Chroma", 0.004f);
                mat.SetFloat("_GrainStrength", 0.08f);
            }
            mat.SetFloat("_RangeRadius", useRangeFade ? rangeRadius : 9999f);
            mat.SetFloat("_FadeWidth", fadeWidth);
            mat.SetVector("_CenterOffsetLocal", centerOffsetLocal);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ルートローカル座標でのアバター中心（半径スケール適用済み）
        Vector3 CenterLocal() => new Vector3(0f, ParipiRange.CenterY, 0f) * ParipiRange.LayoutScale(rangeRadius);

        // 要素ローカル空間での「アバター中心へのオフセット」
        static Vector3 CenterOffset(Quaternion localRot, Vector3 localPos, Vector3 center)
            => Quaternion.Inverse(localRot) * (center - localPos);

        GameObject SpriteObj(Transform parent, ElementSpec spec, Color tint, float rotZ = 0f)
        {
            float f = ParipiRange.LayoutScale(rangeRadius);
            var go = new GameObject(spec.Name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(spec.X, spec.Y, spec.Z) * f;
            // v8: 配置定義の回転をそのまま使う（全周配置。各面は外側の視聴者へ向く）
            go.transform.localRotation = Quaternion.Euler(spec.RotX, spec.RotY, spec.RotZ + rotZ);
            go.transform.localScale = Vector3.one * spec.BaseScale * f;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = LoadSprite(spec.Texture);
            // 初期アルファ0（クリップ評価前のチラ見え防止。Hazardは常時表示系なので1）
            var c0 = tint; if (!spec.Name.StartsWith("Hazard")) c0.a = 0f;
            sr.color = c0;
            sr.sortingOrder = spec.Name.StartsWith("Grid") ? 4 :
                spec.Name.StartsWith("Flash") ? 30 :
                spec.Name.StartsWith("Hazard") ? 13 : spec.Name.StartsWith("GlitchBar") ? 16 :
                spec.Name.StartsWith("Beam") ? 12 : spec.Name.StartsWith("Ring") ? 11 :
                spec.Name.StartsWith("ShockRing") ? 15 : spec.Name == "ChargeOrb" ? 14 : 10;
            // 背景・都市・警告帯・フラッシュ・床は通常ブレンド、それ以外は加算発光
            bool glow = !(spec.Name.StartsWith("Hazard") || spec.Name.StartsWith("Flash") ||
                          spec.Name.StartsWith("Grid"));
            float intensity = spec.Name.StartsWith("Typo") ? 1.9f :
                              spec.Name.StartsWith("Ring") || spec.Name.StartsWith("ShockRing") ? 2.4f :
                              spec.Name.StartsWith("Beam") || spec.Name.StartsWith("GlitchBar") ? 2.8f : 2.0f;
            var mat = RangeMaterial(spec.Name, spec.Texture,
                CenterOffset(go.transform.localRotation, go.transform.localPosition, CenterLocal()),
                glow, intensity);
            if (mat != null) sr.sharedMaterial = mat;
            go.SetActive(false);
            return go;
        }

        // v8: 都市円筒（8枚パネルでアバター全周を取り囲む遠景）
        GameObject CityCylinderObj(Transform parent, ElementSpec spec)
        {
            float f = ParipiRange.LayoutScale(rangeRadius);
            var go = new GameObject(spec.Name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, spec.Y, 0f) * f;
            var sprite = LoadSprite(spec.Texture);
            for (int i = 0; i < 8; i++)
            {
                float az = i * 45f;
                float rad = az * Mathf.Deg2Rad;
                var panel = new GameObject(spec.Name + "Panel" + i);
                panel.transform.SetParent(go.transform, false);
                // spec.Z = 円筒半径、spec.BaseScale = パネル幅
                panel.transform.localPosition =
                    new Vector3(Mathf.Sin(rad) * spec.Z, 0f, Mathf.Cos(rad) * spec.Z) * f;
                panel.transform.localRotation = Quaternion.Euler(0f, 180f + az, 0f);
                panel.transform.localScale = Vector3.one * spec.BaseScale * f;
                var sr = panel.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.color = Color.white;
                sr.sortingOrder = spec.Name == "CityFar" ? 1 : spec.Name == "City" ? 2 : 3;
                var mat = RangeMaterial(spec.Name + "Panel" + i, spec.Texture,
                    CenterOffset(panel.transform.localRotation,
                        go.transform.localPosition + panel.transform.localPosition, CenterLocal()),
                    false, 1f);
                if (mat != null) sr.sharedMaterial = mat;
            }
            go.SetActive(false);
            return go;
        }

        GameObject ParticleObj(Transform parent, ParticleSpec spec, Color color)
        {
            float f = ParipiRange.LayoutScale(rangeRadius);
            var go = new GameObject(spec.Name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(spec.X, spec.Y, spec.Z) * f;
            go.transform.localRotation = Quaternion.Euler(spec.RotX, spec.RotY, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = spec.Lifetime;
            main.startSpeed = spec.Speed * f;   // 速度×寿命が半径内に収まるよう半径比例
            main.startSize = spec.Size * f;
            main.startColor = color;
            main.maxParticles = questMode ? Mathf.Min(spec.MaxParticles, 600) : spec.MaxParticles;
            // Local: アバター移動に追従し、粒子が半径球の外へ置き去りにならない
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.gravityModifier = spec.GravityModifier * f;
            var em = ps.emission; em.rateOverTime = questMode ? spec.Rate * 0.4f : spec.Rate;
            // 音ハメ: ループ長=1小節、拍頭ごとにバースト（キック相当）
            main.duration = ParipiTimeline.Bar;
            var shape = ps.shape;
            if (spec.Name.StartsWith("ParticlesRing"))
            {
                shape.shapeType = ParticleSystemShapeType.Circle;
                shape.radius = spec.ShapeRadius * f;
                shape.radiusThickness = 0.12f;
                shape.arc = 360f;
            }
            else if (spec.Rain)
            {
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(spec.BoxX, spec.BoxY, spec.BoxZ) * f;
            }
            else { shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = spec.ShapeRadius * f; }
            if (spec.Name == "ParticlesBurst" || spec.Name.StartsWith("ParticlesRing"))
            {
                var bursts = new ParticleSystem.Burst[4];
                for (int i = 0; i < 4; i++)
                    bursts[i] = new ParticleSystem.Burst(i * ParipiTimeline.Beat,
                        (short)(questMode ? 26 : 64), (short)(questMode ? 40 : 96), 1, 0.01f);
                em.SetBursts(bursts);
            }
            // トレイル（軌跡リボン）: Trail/Spark系
            if (spec.Name == "ParticlesTrail" || spec.Name == "ParticlesSpark")
            {
                var trails = ps.trails;
                trails.enabled = true;
                trails.mode = ParticleSystemTrailMode.PerParticle;
                trails.ratio = 0.85f;
                trails.lifetime = 0.32f;
                trails.minVertexDistance = 0.04f;
                trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f,
                    new AnimationCurve(new Keyframe(0, 1f), new Keyframe(1, 0f)));
                trails.colorOverLifetime = new Gradient();
            }
            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
            col.color = grad;
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (spec.Name == "ParticlesSpark")
            {
                rend.renderMode = ParticleSystemRenderMode.Stretch; // 火花の伸長
                rend.lengthScale = 3.2f; rend.velocityScale = 0.35f;
            }
            var mat = RangeMaterial(spec.Name, spec.Texture,
                CenterOffset(Quaternion.identity, go.transform.localPosition, CenterLocal()),
                true, 2.2f);
            if (mat != null) rend.trailMaterial = mat;
            if (mat != null) rend.material = mat;
            else
            {
                var shader = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
                var fallback = new Material(shader);
                fallback.SetTexture("_MainTex",
                    AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + spec.Texture));
                rend.material = fallback;
            }
            rend.sortingOrder = 20;
            go.SetActive(false);
            return go;
        }


        // ---------- 立体メッシュ（プロシージャル生成） ----------
        Mesh SaveMesh(string name, Mesh mesh)
        {
            Directory.CreateDirectory(GenDir);
            string path = GenDir + "/Mesh_" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) { EditorUtility.CopySerialized(mesh, existing); return existing; }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
        static Mesh MakeTorus(float radius, float tube, int segU = 48, int segV = 14)
        {
            var verts = new List<Vector3>(); var norms = new List<Vector3>();
            var uvs = new List<Vector2>(); var tris = new List<int>();
            for (int i = 0; i <= segU; i++)
            {
                float u = i / (float)segU * Mathf.PI * 2f;
                for (int j = 0; j <= segV; j++)
                {
                    float v = j / (float)segV * Mathf.PI * 2f;
                    var center = new Vector3(Mathf.Cos(u) * radius, Mathf.Sin(u) * radius, 0);
                    var n = new Vector3(Mathf.Cos(u) * Mathf.Cos(v),
                                        Mathf.Sin(u) * Mathf.Cos(v), Mathf.Sin(v));
                    verts.Add(center + n * tube); norms.Add(n);
                    uvs.Add(new Vector2(i / (float)segU * 8f, j / (float)segV));
                }
            }
            for (int i = 0; i < segU; i++) for (int j = 0; j < segV; j++)
            {
                int a = i * (segV + 1) + j, b = a + segV + 1;
                tris.AddRange(new[] { a, b, a + 1, b, b + 1, a + 1 });
            }
            var m = new Mesh { name = "Torus" };
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0); m.RecalculateBounds();
            return m;
        }
        static Mesh MakeCylinder(float length, float radius, int seg = 20)
        {
            var verts = new List<Vector3>(); var norms = new List<Vector3>();
            var uvs = new List<Vector2>(); var tris = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var n = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                verts.Add(new Vector3(n.x * radius, -length / 2f, n.z * radius));
                verts.Add(new Vector3(n.x * radius, length / 2f, n.z * radius));
                norms.Add(n); norms.Add(n);
                uvs.Add(new Vector2(i / (float)seg * 4f, 0));
                uvs.Add(new Vector2(i / (float)seg * 4f, 1));
            }
            for (int i = 0; i < seg; i++)
            {
                int a = i * 2;
                tris.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
            }
            var m = new Mesh { name = "BeamCylinder" };
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0); m.RecalculateBounds();
            return m;
        }
        // 結晶（細長い八面体）。面ごとに法線を分けてシャープな反射面にする
        static Mesh MakeCrystal(float height, float radius)
        {
            var top = new Vector3(0, height / 2f, 0);
            var bot = new Vector3(0, -height / 2f, 0);
            var ring = new Vector3[6];
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f;
                float rr = radius * (i % 2 == 0 ? 1f : 0.72f);
                ring[i] = new Vector3(Mathf.Cos(a) * rr, 0, Mathf.Sin(a) * rr);
            }
            var verts = new List<Vector3>(); var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % 6];
                AddFace(verts, uvs, tris, top, b, a);
                AddFace(verts, uvs, tris, bot, a, b);
            }
            var m = new Mesh { name = "Crystal" };
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
        static void AddFace(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
                            Vector3 a, Vector3 b, Vector3 c)
        {
            int baseIdx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(0.5f, 1));
            tris.AddRange(new[] { baseIdx, baseIdx + 1, baseIdx + 2 });
        }
        // 背景球（内向き法線・三角形反転で内側から見える）
        static Mesh MakeSphere(float radius, int segU = 36, int segV = 20)
        {
            var verts = new List<Vector3>(); var norms = new List<Vector3>();
            var uvs = new List<Vector2>(); var tris = new List<int>();
            for (int i = 0; i <= segV; i++)
            {
                float v = i / (float)segV;
                float phi = v * Mathf.PI;
                for (int j = 0; j <= segU; j++)
                {
                    float u = j / (float)segU;
                    float th = u * Mathf.PI * 2f;
                    var n = new Vector3(Mathf.Sin(phi) * Mathf.Sin(th),
                                        Mathf.Cos(phi),
                                        Mathf.Sin(phi) * Mathf.Cos(th));
                    verts.Add(n * radius); norms.Add(-n);
                    uvs.Add(new Vector2(u * 3f, 1f - v)); // 横3周繰り返しで全周都市感
                }
            }
            for (int i = 0; i < segV; i++) for (int j = 0; j < segU; j++)
            {
                int a = i * (segU + 1) + j, b = a + segU + 1;
                tris.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 }); // 内向き
            }
            var m = new Mesh { name = "BackdropSphere" };
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0); m.RecalculateBounds();
            return m;
        }
        GameObject MeshObj(Transform parent, ParipiRange.MeshSpec spec, Color tint)
        {
            float f = ParipiRange.LayoutScale(rangeRadius);
            var go = new GameObject(spec.Name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(spec.X, spec.Y, spec.Z) * f;
            go.transform.localRotation = Quaternion.Euler(spec.RotX, spec.RotY, spec.RotZ);
            go.transform.localScale = Vector3.one * spec.BaseScale * f;
            bool isSphere = spec.Kind == "Sphere";
            var mat = RangeMaterial(spec.Name, spec.Texture,
                CenterOffset(go.transform.localRotation, go.transform.localPosition, CenterLocal()),
                !isSphere, spec.Kind == "Cylinder" ? 3.0f : 2.3f);
            if (mat != null) mat.SetColor("_Color", tint);
            if (spec.Kind == "Crystal")
            {
                // 結晶群: 決定論的配置（再生成で同じ形）。個体は静的、群全体が回転・浮遊
                var crystalMesh = SaveMesh("Crystal", MakeCrystal(0.62f, 0.16f));
                // v8: 全周・上下に分布（近景としてカメラ横を流れる層）
                var offsets = new[]
                {
                    new Vector3(0f, 1.15f, 1.9f), new Vector3(1.9f, 0.45f, 1.1f),
                    new Vector3(-1.9f, 0.55f, 1.0f), new Vector3(2.3f, -0.55f, -0.6f),
                    new Vector3(-2.3f, -0.5f, -0.7f), new Vector3(1.2f, 0.9f, -2.0f),
                    new Vector3(-1.25f, 0.8f, -2.0f), new Vector3(0f, -1.05f, 2.2f),
                    new Vector3(0.6f, 1.75f, -0.9f), new Vector3(-0.65f, -1.15f, -1.6f),
                    new Vector3(2.55f, 1.05f, 0.25f), new Vector3(-2.55f, 1.0f, 0.2f),
                };
                for (int i = 0; i < offsets.Length; i++)
                {
                    var c = new GameObject("Crystal" + i);
                    c.transform.SetParent(go.transform, false);
                    c.transform.localPosition = offsets[i];
                    c.transform.localRotation = Quaternion.Euler(i * 37f, i * 53f, i * 21f);
                    float sc = 0.75f + (i % 4) * 0.28f;
                    c.transform.localScale = new Vector3(sc, sc * 1.5f, sc);
                    var mf = c.AddComponent<MeshFilter>(); mf.sharedMesh = crystalMesh;
                    var mr = c.AddComponent<MeshRenderer>();
                    if (mat != null) mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }
            else
            {
                var mesh = spec.Kind == "Torus"
                    ? SaveMesh(spec.Name, MakeTorus(spec.Size, spec.Tube))
                    : spec.Kind == "Sphere"
                    ? SaveMesh(spec.Name, MakeSphere(spec.Size))
                    : SaveMesh(spec.Name, MakeCylinder(spec.Size, spec.Tube));
                var mf = go.AddComponent<MeshFilter>(); mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                if (mat != null) mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            go.SetActive(false);
            return go;
        }

        // ---------- カーブ蓄積 ----------
        class CurveBag
        {
            public Dictionary<string, List<Keyframe>> Map = new Dictionary<string, List<Keyframe>>();
            public Dictionary<string, Type> Types = new Dictionary<string, Type>();
            public void Add(string path, Type type, string prop, float t, float v, bool stepped=false)
            {
                string key = path + "|" + prop;
                if (!Map.TryGetValue(key, out var list)) { list = new List<Keyframe>(); Map[key] = list; Types[key] = type; }
                var k = new Keyframe(Mathf.Max(0f, t), v);
                if (stepped) { k.inTangent = float.PositiveInfinity; k.outTangent = float.PositiveInfinity; }
                list.Add(k);
            }
            public void Active(string path, float t0, float t1)
            {
                Add(path, typeof(GameObject), "m_IsActive", t0, 1, true);
                Add(path, typeof(GameObject), "m_IsActive", t1, 0, true);
            }
            public void Scale(string path, float t, float v)
            {
                Add(path, typeof(Transform), "m_LocalScale.x", t, v);
                Add(path, typeof(Transform), "m_LocalScale.y", t, v);
                Add(path, typeof(Transform), "m_LocalScale.z", t, v);
            }
            public void Alpha(string path, float t, float v) =>
                Add(path, typeof(SpriteRenderer), "m_Color.a", t, v);
            public void PosX(string path, float t, float v) =>
                Add(path, typeof(Transform), "m_LocalPosition.x", t, v);
            public void PosY(string path, float t, float v) =>
                Add(path, typeof(Transform), "m_LocalPosition.y", t, v);
            public void PosZ(string path, float t, float v) =>
                Add(path, typeof(Transform), "m_LocalPosition.z", t, v);
            public void Rot(string path, string axis, float t, float v)
            {
                // 線形補間を保証するため接線は後段で一括設定（AddLinear参照）
                Add(path, typeof(Transform), "localEulerAnglesRaw." + axis, t, v);
            }
            public void ColorRGB(string path, float t, ThemeColor c, bool mesh = false)
            {
                var type = mesh ? typeof(MeshRenderer) : typeof(SpriteRenderer);
                string pre = mesh ? "material._Color." : "m_Color.";
                Add(path, type, pre + "r", t, c.R);
                Add(path, type, pre + "g", t, c.G);
                Add(path, type, pre + "b", t, c.B);
            }
        }

        // 基準スケール・最大倍率は ParipiRange のレイアウト定義から引く（半径比例）
        float Base(string name)
        {
            var spec = ParipiRange.Find(name);
            if (spec.HasValue) return spec.Value.BaseScale * ParipiRange.LayoutScale(rangeRadius);
            var mesh = ParipiRange.FindMesh(name);
            return (mesh.HasValue ? mesh.Value.BaseScale : 2.6f) * ParipiRange.LayoutScale(rangeRadius);
        }
        static float Peak(string name)
        {
            var spec = ParipiRange.Find(name);
            if (spec.HasValue) return spec.Value.PeakFactor;
            var mesh = ParipiRange.FindMesh(name);
            return mesh.HasValue ? mesh.Value.PeakFactor : 1.9f;
        }
        static bool IsMesh(string name) => ParipiRange.FindMesh(name).HasValue;

        void ApplyCue(CurveBag bag, Cue c)
        {
            string p = pathPrefix + c.Target;
            float t = c.Time, d = c.Duration, b = Base(c.Target);
            var theme = ParipiTimeline.ThemeAt(t - syncOffset);
            float f = ParipiRange.LayoutScale(rangeRadius);
            switch (c.Kind)
            {
                case CueKind.TypoZoom:
                {
                    // モロ視界ジャック: 反対側から中心を通過し、視界より大きく
                    // 拡大して視聴者側へ抜ける突進＋ねじれ（4方向同時）
                    bag.Active(p, t, t + d);
                    var spec = ParipiRange.Find(c.Target);
                    float ex = (spec.HasValue ? spec.Value.X : 0f) * f;
                    float ey = (spec.HasValue ? spec.Value.Y : 1.55f) * f;
                    float ez = (spec.HasValue ? spec.Value.Z : 1.1f) * f;
                    float dx = spec.HasValue ? spec.Value.DirX : 0f;
                    float dy = spec.HasValue ? spec.Value.DirY : 0f;
                    float dz = spec.HasValue ? spec.Value.DirZ : 1f;
                    float travel = (spec.HasValue ? spec.Value.Travel : 2.7f) * f;
                    float baseRotZ = spec.HasValue ? spec.Value.RotZ : 0f;
                    for (int i = 0; i <= 6; i++)
                    {
                        float x = i / 6f;
                        float e = ParipiTimeline.EaseRush(x);
                        float along = Mathf.Lerp(-travel, 0.55f * f, e);
                        bag.Scale(p, t + d * x, b * Mathf.Lerp(0.10f, Peak(c.Target), e));
                        bag.PosX(p, t + d * x, ex + dx * along);
                        bag.PosY(p, t + d * x, ey + dy * along);
                        bag.PosZ(p, t + d * x, ez + dz * along);
                        bag.Rot(p, "z", t + d * x, baseRotZ + Mathf.Lerp(-5f, 3.5f, e));
                    }
                    bag.Alpha(p, t, 0f); bag.Alpha(p, t + d * 0.12f, 1f);
                    bag.Alpha(p, t + d * 0.82f, 1f); bag.Alpha(p, t + d, 0f);
                    // セクション配色（Introは白、Warningは黄→赤へ煽る）
                    bag.ColorRGB(p, t, theme);
                    if (ParipiTimeline.SectionIndexAt(t - syncOffset) == 4)
                        bag.ColorRGB(p, t + d, new ThemeColor(1f, 0.22f, 0.12f));
                    else bag.ColorRGB(p, t + d, theme);
                    break;
                }
                case CueKind.RingExpand:
                {
                    // 同心円が反対側から中心を通過して迫る＋キック拍パルス
                    bag.Active(p, t, t + d);
                    var rspec = ParipiRange.Find(c.Target);
                    float rex = (rspec.HasValue ? rspec.Value.X : 0f) * f;
                    float rey = (rspec.HasValue ? rspec.Value.Y : 1.5f) * f;
                    float rez = (rspec.HasValue ? rspec.Value.Z : 0.9f) * f;
                    float rdx = rspec.HasValue ? rspec.Value.DirX : 0f;
                    float rdy = rspec.HasValue ? rspec.Value.DirY : 0f;
                    float rdz = rspec.HasValue ? rspec.Value.DirZ : 1f;
                    float rtravel = (rspec.HasValue ? rspec.Value.Travel : 3.4f) * f;
                    float rBaseRotZ = rspec.HasValue ? rspec.Value.RotZ : 0f;
                    for (int i = 0; i <= 6; i++)
                    {
                        float x = i / 6f;
                        float e = ParipiTimeline.EaseRush(x);
                        float along = Mathf.Lerp(-rtravel, 0.7f * f, e);
                        bag.Scale(p, t + d * x,
                            b * Mathf.Lerp(0.08f, Peak(c.Target), ParipiTimeline.EaseOutCubic(x)));
                        bag.PosX(p, t + d * x, rex + rdx * along);
                        bag.PosY(p, t + d * x, rey + rdy * along);
                        bag.PosZ(p, t + d * x, rez + rdz * along);
                    }
                    for (float tt = t; tt < t + d - 0.001f; tt += ParipiTimeline.Beat)
                        bag.Rot(p, "z", tt, rBaseRotZ + (tt - t) * 90f);
                    bag.Rot(p, "z", t + d, rBaseRotZ + d * 90f);
                    bag.Alpha(p, t, 1f); bag.Alpha(p, t + d * 0.65f, 0.9f); bag.Alpha(p, t + d, 0f);
                    bag.ColorRGB(p, t, theme); bag.ColorRGB(p, t + d, theme);
                    break;
                }
                case CueKind.BeamSweep:
                {
                    bag.Active(p, t, t + d);
                    bool mesh = IsMesh(c.Target);
                    for (int i = 0; i <= 4; i++)
                    {
                        float x = i / 4f;
                        bag.Scale(p, t + d * x,
                            b * Mathf.Lerp(0.25f, Peak(c.Target), ParipiTimeline.EaseOutCubic(x)));
                    }
                    // 初期回転に合わせた掃引（配置定義のRotZ基準）
                    var bspec = ParipiRange.Find(c.Target);
                    var bmesh = ParipiRange.FindMesh(c.Target);
                    float rot0 = (bspec.HasValue ? bspec.Value.RotZ :
                                  bmesh.HasValue ? bmesh.Value.RotZ : 0f) - 14f;
                    bag.Rot(p, "z", t, rot0);
                    bag.Rot(p, "z", t + d, rot0 + 28f);
                    if (!mesh)
                    {
                        bag.Alpha(p, t, 0f); bag.Alpha(p, t + d * 0.15f, 1f);
                        bag.Alpha(p, t + d * 0.8f, 1f); bag.Alpha(p, t + d, 0f);
                    }
                    bag.ColorRGB(p, t, theme, mesh); bag.ColorRGB(p, t + d, theme, mesh);
                    break;
                }
                case CueKind.Flash:
                    bag.Active(p, t, t + d);
                    bag.Alpha(p, t, 0f); bag.Alpha(p, t + d * 0.25f, 1f);
                    bag.Alpha(p, t + d * 0.55f, 0.85f); bag.Alpha(p, t + d, 0f);
                    bag.Scale(p, t, b * 0.92f); bag.Scale(p, t + d, b);
                    break;
                case CueKind.Shockwave:
                {
                    // ドロップ頭の衝撃波: 一気に広がって消える
                    bag.Active(p, t, t + d);
                    for (int i = 0; i <= 5; i++)
                    {
                        float x = i / 5f;
                        bag.Scale(p, t + d * x,
                            b * Mathf.Lerp(0.15f, Peak(c.Target), ParipiTimeline.EaseOutCubic(x)));
                        bag.Alpha(p, t + d * x, 1f - x * x);
                    }
                    bag.Rot(p, "z", t, 0f); bag.Rot(p, "z", t + d, 140f);
                    var sspec = ParipiRange.Find(c.Target);
                    if (sspec.HasValue)
                    {
                        float salong0 = -sspec.Value.Travel * f, salong1 = 0.8f * f;
                        bag.PosX(p, t, sspec.Value.X * f + sspec.Value.DirX * salong0);
                        bag.PosX(p, t + d, sspec.Value.X * f + sspec.Value.DirX * salong1);
                        bag.PosY(p, t, sspec.Value.Y * f + sspec.Value.DirY * salong0);
                        bag.PosY(p, t + d, sspec.Value.Y * f + sspec.Value.DirY * salong1);
                        bag.PosZ(p, t, sspec.Value.Z * f + sspec.Value.DirZ * salong0);
                        bag.PosZ(p, t + d, sspec.Value.Z * f + sspec.Value.DirZ * salong1);
                    }
                    bag.ColorRGB(p, t, new ThemeColor(1f, 1f, 1f));
                    bag.ColorRGB(p, t + d, theme);
                    break;
                }
                case CueKind.SnareGlitch:
                {
                    // スネア相当（2・4拍目）のグリッチ短閃
                    bag.Active(p, t, t + d);
                    bag.Alpha(p, t, 1f); bag.Alpha(p, t + d * 0.5f, 0.25f);
                    bag.Alpha(p, t + d, 0f);
                    float gy = (ParipiRange.Find(c.Target)?.Y ?? 1.5f) * f;
                    bag.PosY(p, t, gy);
                    bag.PosY(p, t + d * 0.5f, gy + ((int)(t / ParipiTimeline.Beat) % 2 == 0 ? 0.55f : -0.55f) * f);
                    bag.PosY(p, t + d, gy);
                    bag.Scale(p, t, b); bag.Scale(p, t + d, b * Peak(c.Target));
                    bag.ColorRGB(p, t, new ThemeColor(1f, 0.3f, 0.9f));
                    bag.ColorRGB(p, t + d, new ThemeColor(0.2f, 0.95f, 1f));
                    break;
                }
                case CueKind.ActiveWindow:
                    bag.Active(p, t, t + d);
                    if (c.Target.StartsWith("City"))
                    {
                        // 都市円筒がゆっくり回転（層ごとに速度・向きを変えて視差）
                        float speed = c.Target == "CityFar" ? 1.6f :
                                      c.Target == "CityNear" ? -3.2f : 2.2f;
                        bag.Rot(p, "y", t, t * speed);
                        bag.Rot(p, "y", t + d, (t + d) * speed);
                    }
                    else if (c.Target == "Backdrop")
                    {
                        // 背景球もゆっくり回転して全周の流れを作る
                        bag.Rot(p, "y", t, t * 1.1f);
                        bag.Rot(p, "y", t + d, (t + d) * 1.1f);
                    }
                    break;
                case CueKind.HazardSlide:
                {
                    bag.Active(p, t, t + d);
                    var hspec = ParipiRange.Find(c.Target);
                    float slide = (hspec?.SlideX ?? 0.6f) * f;
                    float hx = (hspec?.X ?? 0f) * f, hz = (hspec?.Z ?? 0f) * f;
                    // 接線方向（面に沿う横スライド）。4方向とも自分の面に沿って流れる
                    float tx = hspec?.DirZ ?? 1f, tz = -(hspec?.DirX ?? 0f);
                    for (float tt = t; tt < t + d; tt += ParipiTimeline.Bar)
                    {
                        float tEnd = Mathf.Min(tt + ParipiTimeline.Bar, t + d);
                        bag.PosX(p, tt, hx - tx * slide); bag.PosX(p, tEnd, hx + tx * slide);
                        bag.PosZ(p, tt, hz - tz * slide); bag.PosZ(p, tEnd, hz + tz * slide);
                    }
                    bag.Alpha(p, t, 1f); bag.Alpha(p, t + d, 1f);
                    break;
                }
                case CueKind.HazardBlink:
                {
                    // WARNING終盤: 拍ごとに点滅（ストロボ注意はREADME明記）
                    for (float tt = t; tt < t + d - 0.001f; tt += ParipiTimeline.Beat)
                    {
                        int beatIdx = (int)Math.Round((tt - t) / ParipiTimeline.Beat);
                        bag.Alpha(p, tt, beatIdx % 2 == 0 ? 1f : 0.3f);
                    }
                    bag.Alpha(p, t + d, 1f);
                    break;
                }
                case CueKind.BeatPulse:
                {
                    bag.Active(p, t, t + d);
                    for (float tt = t; tt < t + d; tt += ParipiTimeline.Beat)
                    {
                        float grow = 1f + (Peak(c.Target) - 1f) * (tt - t) / Mathf.Max(0.01f, d);
                        bag.Scale(p, tt, b * grow);
                        bag.Scale(p, tt + ParipiTimeline.Beat * 0.5f, b * grow * 0.68f);
                        bag.Rot(p, "z", tt, (tt - t) * 240f);
                    }
                    bag.Alpha(p, t, 0.95f); bag.Alpha(p, t + d, 0.95f);
                    bag.ColorRGB(p, t, theme); bag.ColorRGB(p, t + d, theme);
                    break;
                }
                case CueKind.MeshSpin:
                {
                    // 多重トーラスの回転（軸・速度を個体ごとに変える）＋拍パルス
                    bag.Active(p, t, t + d);
                    var ms = ParipiRange.FindMesh(c.Target);
                    float rx = ms.HasValue ? ms.Value.RotX : 0f;
                    float ry = ms.HasValue ? ms.Value.RotY : 0f;
                    float rz = ms.HasValue ? ms.Value.RotZ : 0f;
                    float speed = c.Target == "TorusA" ? 120f :
                                  c.Target == "TorusB" ? -190f :
                                  c.Target == "TorusTop" ? -150f : 270f;
                    for (float tt = t; tt <= t + d + 0.001f; tt += ParipiTimeline.Bar)
                    {
                        float e = Mathf.Min(tt, t + d) - t;
                        bag.Rot(p, "x", Mathf.Min(tt, t + d), rx + e * speed * 0.6f);
                        bag.Rot(p, "y", Mathf.Min(tt, t + d), ry + e * speed * 0.45f);
                        bag.Rot(p, "z", Mathf.Min(tt, t + d), rz + e * speed);
                    }
                    for (float tt = t; tt < t + d; tt += ParipiTimeline.Beat)
                    {
                        bag.Scale(p, tt, b * Peak(c.Target));            // キックで膨らむ
                        bag.Scale(p, tt + ParipiTimeline.Beat * 0.5f, b * 0.94f);
                    }
                    bag.ColorRGB(p, t, theme, true); bag.ColorRGB(p, t + d, theme, true);
                    break;
                }
                case CueKind.CrystalFloat:
                {
                    bag.Active(p, t, t + d);
                    float y0 = (ParipiRange.FindMesh(c.Target)?.Y ?? 1.5f) * f;
                    for (float tt = t; tt <= t + d + 0.001f; tt += ParipiTimeline.Beat)
                    {
                        float e = Mathf.Min(tt, t + d) - t;
                        bag.PosY(p, Mathf.Min(tt, t + d),
                            y0 + Mathf.Sin(e / ParipiTimeline.Bar * Mathf.PI) * 0.12f * f);
                        bag.Rot(p, "y", Mathf.Min(tt, t + d), e * 55f);
                        bag.Scale(p, Mathf.Min(tt, t + d),
                            b * (1f + 0.07f * Mathf.Sin(e / ParipiTimeline.Beat * Mathf.PI)));
                    }
                    for (int i = 0; i < 12; i++)
                    {
                        bag.ColorRGB(p + "/Crystal" + i, t, theme, true);
                        bag.ColorRGB(p + "/Crystal" + i, t + d, theme, true);
                    }
                    break;
                }
                case CueKind.GridPulse:
                {
                    bag.Active(p, t, t + d);
                    for (float tt = t; tt < t + d; tt += ParipiTimeline.Beat)
                    {
                        bag.Alpha(p, tt, 0.85f);                        // キックで明滅
                        bag.Alpha(p, tt + ParipiTimeline.Beat * 0.5f, 0.38f);
                    }
                    bag.Alpha(p, t + d, 0f);
                    bag.ColorRGB(p, t, theme); bag.ColorRGB(p, t + d, theme);
                    break;
                }
            }
        }

        // ---------- Modular Avatar 自動組み込み（型名検出＋リフレクション） ----------
        static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName);
                if (t != null) return t;
            }
            return null;
        }
        static Component GetOrAdd(GameObject go, Type type)
        {
            var c = go.GetComponent(type);
            if (c != null) { Undo.RecordObject(c, "パリピ砲MA自動設定"); return c; }
            return Undo.AddComponent(go, type); // Undo可能に（アバター既存部品は変更しない）
        }
        static bool SetField(object obj, string name, object value)
        {
            try {
                var f = obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (f != null) { f.SetValue(obj, value); return true; }
                var pr = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (pr != null && pr.CanWrite) { pr.SetValue(obj, value, null); return true; }
            } catch { }
            return false;
        }
        static object EnumByName(Type enumType, string name, int fallback)
        {
            try { return Enum.Parse(enumType, name); }
            catch { return Enum.ToObject(enumType, fallback); }
        }

        // Expression Menu資産を自動生成（VRC SDK型をリフレクションで操作。SDK非依存維持）
        // 成功時は資産オブジェクト、失敗時は null（理由は failures に記録）
        UnityEngine.Object CreateExpressionMenuAsset(List<string> failures)
        {
            var menuType = FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu");
            if (menuType == null) { failures.Add("VRCExpressionsMenu型が見つからない（VRC SDK未導入？）"); return null; }
            try {
                string path = GenDir + "/ParipiMenu.asset";
                var menu = AssetDatabase.LoadAssetAtPath(path, menuType) as ScriptableObject;
                if (menu == null)
                {
                    menu = ScriptableObject.CreateInstance(menuType);
                    AssetDatabase.CreateAsset(menu, path);
                }
                var controlsField = menuType.GetField("controls");
                var controlType = menuType.GetNestedType("Control");
                if (controlsField == null || controlType == null)
                { failures.Add("VRCExpressionsMenu.controls/Control が見つからない"); return null; }
                var list = (System.Collections.IList)Activator.CreateInstance(controlsField.FieldType);
                object control = Activator.CreateInstance(controlType);
                SetField(control, "name", "パリピ砲");
                var typeField = controlType.GetField("type");
                if (typeField != null)
                    typeField.SetValue(control, EnumByName(typeField.FieldType, "Toggle", 102));
                var paramField = controlType.GetField("parameter");
                if (paramField != null)
                {
                    object param = Activator.CreateInstance(paramField.FieldType);
                    SetField(param, "name", "ParipiPlay");
                    paramField.SetValue(control, param);
                }
                SetField(control, "value", 1f);
                list.Add(control);
                controlsField.SetValue(menu, list);
                EditorUtility.SetDirty(menu);
                // 読み戻し検証（無言失敗防止）
                var back = controlsField.GetValue(menu) as System.Collections.IList;
                if (back == null || back.Count != 1)
                { failures.Add("Expression Menu資産の読み戻し検証に失敗"); return null; }
                return menu;
            } catch (Exception e) {
                failures.Add("Expression Menu資産生成で例外: " + e.GetType().Name + " " + e.Message);
                return null;
            }
        }

        // MAがあれば Merge Animator / Menu Installer（Expression Menu資産方式）/ Parameters
        // まで自動設定する。StageのON/OFFはFXクリップ側（m_IsActive）で駆動するため
        // Object Toggle / Menu Item は使わない（二重・常時ON事故防止のため既存分は除去）。
        // 戻り値: 診断行リスト（MAなしは null）。失敗は failures に理由を残す。
        List<string> SetupModularAvatar(GameObject root, GameObject stage,
            RuntimeAnimatorController ctrl, List<string> failures)
        {
            var mergeType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMergeAnimator");
            if (mergeType == null) return null;
            var done = new List<string>();
            string at = "（場所: " + root.name + "）";

            var merge = GetOrAdd(root, mergeType);
            if (!SetField(merge, "animator", ctrl)) failures.Add("Merge Animator.animator を設定できない");
            var pathModeField = mergeType.GetField("pathMode");
            if (pathModeField != null)
                pathModeField.SetValue(merge, EnumByName(pathModeField.FieldType, "Absolute", 1));
            else failures.Add("Merge Animator.pathMode が見つからない");
            SetField(merge, "matchAvatarWriteDefaults", true);
            SetField(merge, "deleteAttachedAnimator", true);
            var layerField = mergeType.GetField("layerType");
            if (layerField != null)
                layerField.SetValue(merge, EnumByName(layerField.FieldType, "FX", 5));
            done.Add("MA Merge Animator（絶対パス・FX）" + at);

            var paramsType = FindType("nadena.dev.modular_avatar.core.ModularAvatarParameters");
            if (paramsType != null)
            {
                var pc = GetOrAdd(root, paramsType);
                var listField = paramsType.GetField("parameters");
                if (listField != null)
                {
                    var list = listField.GetValue(pc) as System.Collections.IList;
                    var configType = listField.FieldType.GetGenericArguments()[0];
                    if (list == null)
                    {
                        list = (System.Collections.IList)Activator.CreateInstance(listField.FieldType);
                        listField.SetValue(pc, list);
                    }
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        var nameF = configType.GetField("nameOrPrefix");
                        if (nameF != null && (string)nameF.GetValue(list[i]) == "ParipiPlay")
                            list.RemoveAt(i);
                    }
                    object cfg = Activator.CreateInstance(configType);
                    SetField(cfg, "nameOrPrefix", "ParipiPlay");
                    var syncF = configType.GetField("syncType");
                    if (syncF != null) syncF.SetValue(cfg, EnumByName(syncF.FieldType, "Bool", 3));
                    SetField(cfg, "saved", false);
                    SetField(cfg, "defaultValue", 0f);
                    SetField(cfg, "hasExplicitDefaultValue", true);
                    list.Add(cfg);
                    done.Add("MA Parameters（ParipiPlay 同期Bool）" + at);
                }
                else failures.Add("MA Parameters.parameters が見つからない");
            }
            else failures.Add("ModularAvatarParameters型が見つからない");

            // 旧方式（Menu Item / Object Toggle）の残骸を除去（二重表示・常時ON防止）
            foreach (string oldName in new[] {
                "nadena.dev.modular_avatar.core.ModularAvatarMenuItem",
                "nadena.dev.modular_avatar.core.ModularAvatarObjectToggle" })
            {
                var oldType = FindType(oldName);
                var old = oldType != null ? root.GetComponent(oldType) : null;
                if (old != null)
                {
                    Undo.DestroyObjectImmediate(old);
                    done.Add("旧 " + oldType.Name + " を除去（二重防止）");
                }
            }

            // メニュー登録: Expression Menu資産 + Menu Installer（公式推奨の資産方式）。
            // Menu Item方式は PortableControl の書き戻し漏れ等で無言で効かない事故があったため廃止。
            var installerType = FindType("nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller");
            var menuAsset = CreateExpressionMenuAsset(failures);
            if (installerType != null && menuAsset != null)
            {
                var installer = GetOrAdd(root, installerType);
                if (!SetField(installer, "menuToAppend", menuAsset))
                    failures.Add("Menu Installer.menuToAppend を設定できない");
                SetField(installer, "installTargetMenu", null); // null = ルートメニュー
                SetField(installer, "enabled", true);
                if (installer is Behaviour b) b.enabled = true;
                EditorUtility.SetDirty(installer);
                done.Add("MA Menu Installer + Expression Menu資産「パリピ砲」→ルートメニュー" + at);
            }
            else if (installerType == null)
                failures.Add("ModularAvatarMenuInstaller型が見つからない");
            // menuAsset==null の理由は CreateExpressionMenuAsset が failures に記録済み
            return done;
        }

        // ---------- プレビュー再生（安全性最優先） ----------
        // v3で服が体に追従しなくなった疑い（AnimationModeがアバター階層を
        // サンプリングしてTransformを書き換えた）を受け、v4では:
        //  - Stageだけをシーン直下へ複製（DontSave）し、その複製単体を再生
        //  - クリップのパスは RemapPreviewPath でStage配下のみへ付け替え
        //  - 元のStage・アバター階層には一切触らない（SetActiveもしない）
        //  - 終了時に複製を破棄
        void StartPreview()
        {
            var selected = Selection.activeTransform;
            var avatarRoot = selected != null ? FindAvatarRoot(selected) : null;
            Transform rootT = avatarRoot != null ? FindChildRecursive(avatarRoot, "ParipiCannon") : null;
            if (rootT == null && selected != null)
                rootT = selected.name == "ParipiCannon" ? selected
                      : FindChildRecursive(selected, "ParipiCannon");
            var stageT = rootT != null ? rootT.Find("Stage") : null;
            var fullClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(GenDir + "/ParipiCannon_Full.anim");
            if (stageT == null || fullClip == null)
            {
                EditorUtility.DisplayDialog("パリピ砲",
                    "ParipiCannon/Stage/生成済みクリップが見つかりません。先にアバターを選択して「生成する」を押してね。", "OK");
                return;
            }
            // パス付け替え済みプレビュー専用クリップを作る（Stage外パスは除外）
            previewClip = new AnimationClip { frameRate = 60f, name = "ParipiPreview" };
            int kept = 0, dropped = 0;
            foreach (var binding in AnimationUtility.GetCurveBindings(fullClip))
            {
                string remapped = ParipiPaths.RemapPreviewPath(binding.path);
                if (remapped == null) { dropped++; continue; }
                var curve = AnimationUtility.GetEditorCurve(fullClip, binding);
                var nb = EditorCurveBinding.FloatCurve(remapped, binding.type, binding.propertyName);
                AnimationUtility.SetEditorCurve(previewClip, nb, curve);
                kept++;
            }
            if (kept == 0)
            {
                EditorUtility.DisplayDialog("パリピ砲",
                    "プレビュー用カーブが作れませんでした（Stage配下のパスがありません）。再生成してね。", "OK");
                return;
            }
            if (dropped > 0)
                Debug.LogWarning("[パリピ砲] プレビュー: Stage外パス " + dropped +
                    " 本を除外しました（アバター保護のため）。");
            // Stage複製をシーン直下へ（元の位置・向きは複製側だけに写す）
            previewStage = Instantiate(stageT.gameObject);
            previewStage.name = "ParipiPreviewStage（自動削除）";
            previewStage.transform.SetParent(null, false);
            previewStage.transform.position = stageT.position;
            previewStage.transform.rotation = stageT.rotation;
            previewStage.transform.localScale = stageT.lossyScale;
            previewStage.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            previewStage.SetActive(true);
            previewAudio = previewStage.GetComponent<AudioSource>();
            AnimationMode.StartAnimationMode();
            if (previewAudio != null) { previewAudio.Stop(); previewAudio.Play(); }
            previewStart = EditorApplication.timeSinceStartup;
            previewing = true;
            EditorApplication.update += PreviewTick;
            SceneView.RepaintAll();
        }
        void PreviewTick()
        {
            if (!previewing || previewClip == null || previewStage == null) return;
            float t = (float)(EditorApplication.timeSinceStartup - previewStart);
            if (t >= previewClip.length) { StopPreview(); return; }
            // サンプリング対象は複製Stage単体のみ（アバター階層は対象外）
            AnimationMode.SampleAnimationClip(previewStage, previewClip, t);
            SceneView.RepaintAll();
        }
        void StopPreview()
        {
            if (!previewing) return;
            previewing = false;
            EditorApplication.update -= PreviewTick;
            if (previewAudio != null) previewAudio.Stop();
            if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            if (previewStage != null) DestroyImmediate(previewStage); // 複製を破棄
            previewStage = null; previewAudio = null; previewClip = null;
            SceneView.RepaintAll();
            Repaint();
        }
        void OnDisable() { if (previewing) StopPreview(); }

        // アバタールート（VRCAvatarDescriptorを持つ祖先）を型名で探す
        static Transform FindAvatarRoot(Transform t)
        {
            for (var cur = t; cur != null; cur = cur.parent)
                foreach (var c in cur.GetComponents<Component>())
                    if (c != null && c.GetType().Name == "VRCAvatarDescriptor") return cur;
            return null;
        }
        static string RelativePath(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (var cur = t; cur != null && cur != root; cur = cur.parent) parts.Add(cur.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
        static Transform FindChildRecursive(Transform t, string name)
        {
            if (t == null) return null;
            if (t.name == name) return t;
            foreach (Transform child in t)
            {
                var hit = FindChildRecursive(child, name);
                if (hit != null) return hit;
            }
            return null;
        }

        // ---------- 生成本体 ----------
        void Build()
        {
            var selected = Selection.activeTransform;
            var avatarRoot = selected != null ? FindAvatarRoot(selected) : null;

            // 生成前確認: 対象アバター名を表示（誤生成防止）
            string targetDesc = avatarRoot != null
                ? "アバター「" + avatarRoot.name + "」配下に ParipiCannon を追加します。"
                : "⚠ アバター配下が選択されていません（VRCAvatarDescriptorを持つ祖先なし）。" +
                  "単体テスト用に生成しますか？このままではメニューに出ません。";
            if (!EditorUtility.DisplayDialog("パリピ砲 v8 生成確認",
                    targetDesc + "\nアバター既存オブジェクトの位置・コンポーネントは変更しません" +
                    "（ParipiCannonの追加のみ・Undo可能）。", "生成する", "やめる"))
                return;

            // 事前パス検証: クリップが指す全パスがStage配下であることを
            // 何かを作る前に確認する。違反があれば生成中止（アバター保護）。
            {
                var existingPre = avatarRoot != null ? FindChildRecursive(avatarRoot, "ParipiCannon") : null;
                string relPre = avatarRoot != null
                    ? (existingPre != null ? RelativePath(avatarRoot, existingPre)
                       : (selected == avatarRoot ? "ParipiCannon"
                          : RelativePath(avatarRoot, selected) + "/ParipiCannon"))
                    : "ParipiCannon";
                string prefixPre = ParipiPaths.StagePrefix(relPre);
                var paths = new List<string> { ParipiPaths.StagePath(relPre) };
                foreach (var c in ParipiTimeline.Build(syncOffset))
                {
                    paths.Add(prefixPre + c.Target);
                    if (c.Target == "CrystalCluster")
                        for (int i = 0; i < 12; i++) paths.Add(prefixPre + c.Target + "/Crystal" + i);
                }
                var violations = ParipiPaths.ValidateClipPaths(paths, prefixPre);
                if (violations.Count > 0)
                {
                    EditorUtility.DisplayDialog("パリピ砲 v8 生成中止",
                        "安全検証でStage配下以外のパスを検出したため生成を中止しました:\n- " +
                        string.Join("\n- ", violations), "OK");
                    return;
                }
            }
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("パリピ砲v8生成");
            Directory.CreateDirectory(GenDir);

            // 既存 ParipiCannon があれば再利用（手動設定済みMAコンポーネントも再利用され二重にならない）
            GameObject root = null;
            var existing = avatarRoot != null ? FindChildRecursive(avatarRoot, "ParipiCannon")
                : (selected != null && selected.name == "ParipiCannon" ? selected : null);
            if (existing != null)
            {
                root = existing.gameObject;
                Undo.RegisterCompleteObjectUndo(root, "パリピ砲再生成");
                // 旧子オブジェクト（旧Stage/要素/音源）を全て作り直す
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                    Undo.DestroyObjectImmediate(root.transform.GetChild(i).gameObject);
                var oldAudio = root.GetComponent<AudioSource>();
                if (oldAudio != null) Undo.DestroyObjectImmediate(oldAudio);
            }
            else
            {
                root = new GameObject("ParipiCannon");
                Undo.RegisterCreatedObjectUndo(root, "パリピ砲生成");
                if (selected != null) root.transform.SetParent(selected, false);
            }
            root.SetActive(true); // ルートは常時アクティブ（MA反応条件）。演出本体は Stage 側でON/OFF
            // ローカルAnimatorは付けない: Idleステートが子要素の表示/アルファを
            // 上書きして「音だけ出て見えない」原因になるため。再生はFX統合側のみ。
            var strayAnimator = root.GetComponent<Animator>();
            if (strayAnimator != null) Undo.DestroyObjectImmediate(strayAnimator);

            var stage = new GameObject("Stage");
            Undo.RegisterCreatedObjectUndo(stage, "パリピ砲v8生成");
            stage.transform.SetParent(root.transform, false);

            // アニメーションパス接頭辞をアバタールートからの実パスで自動計算
            string prefix = pathPrefix;
            if (avatarRoot != null)
            {
                string rel = RelativePath(avatarRoot, root.transform);
                prefix = ParipiPaths.StagePrefix(rel);
            }
            string savedPrefix = pathPrefix; pathPrefix = prefix;

            var tints = new Dictionary<string, Color>
            {
                {"Backdrop", new Color(0.01f,0.01f,0.05f,1f)},
                {"BeamH", new Color(0.5f,0.9f,1f,1f)},
                {"BeamV", new Color(1f,0.4f,0.9f,1f)},
                {"ChargeOrb", new Color(0.4f,1f,0.9f,1f)},
            };
            foreach (var spec in ParipiRange.Elements)
            {
                if (spec.Name.StartsWith("City")) CityCylinderObj(stage.transform, spec);
                else SpriteObj(stage.transform, spec,
                          tints.TryGetValue(spec.Name, out var tint) ? tint : Color.white);
            }

            var meshTints = new Dictionary<string, Color>
            {
                {"TorusA", new Color(0.3f,0.95f,1f,1f)},
                {"TorusB", new Color(1f,0.4f,0.95f,1f)},
                {"TorusC", new Color(1f,0.85f,0.25f,1f)},
                {"BeamCylH", new Color(0.5f,0.95f,1f,1f)},
                {"BeamCylV", new Color(1f,0.45f,0.95f,1f)},
                {"CrystalCluster", new Color(0.65f,0.9f,1f,1f)},
                {"Backdrop", new Color(0.55f,0.6f,0.8f,1f)},
                {"TorusTop", new Color(0.45f,1f,0.75f,1f)},
                {"BeamCylDiag", new Color(1f,0.85f,0.3f,1f)},
                {"BeamCylDepth", new Color(0.6f,0.5f,1f,1f)},
            };
            foreach (var spec in ParipiRange.Meshes)
                MeshObj(stage.transform, spec, meshTints.TryGetValue(spec.Name, out var mt) ? mt : Color.white);

            var particleColors = new Dictionary<string, Color>
            {
                {"ParticlesBurst", new Color(0.4f,0.9f,1f,1f)},
                {"ParticlesRain",  new Color(1f,0.6f,0.95f,1f)},
                {"ParticlesSpark", new Color(1f,0.85f,0.3f,1f)},
                {"ParticlesTrail", new Color(0.45f,1f,0.9f,1f)},
                {"ParticlesRing",  new Color(1f,0.55f,0.95f,1f)},
                {"ParticlesRingSide", new Color(0.4f,0.95f,1f,1f)},
                {"ParticlesRingTop",  new Color(1f,0.85f,0.35f,1f)},
            };
            foreach (var spec in ParipiRange.Particles)
                ParticleObj(stage.transform, spec, particleColors.TryGetValue(spec.Name, out var pc2) ? pc2 : Color.white);

            var audio = stage.AddComponent<AudioSource>();
            audio.clip = songClip ?? AssetDatabase.LoadAssetAtPath<AudioClip>(DefaultAudioPath);
            audio.playOnAwake = true; audio.loop = false;
            audio.spatialBlend = 0.7f; audio.minDistance = 1f; audio.maxDistance = rangeRadius;
            stage.SetActive(false); // メニューON（Object Toggle）で有効化され音も鳴る

            // アニメーションクリップ生成
            var bag = new CurveBag();
            var cues = ParipiTimeline.Build(syncOffset);
            foreach (var c in cues) ApplyCue(bag, c);
            float end = ParipiTimeline.SongEnd + syncOffset;
            // Stage自体のON/OFFもFXで駆動（Object Toggle不要・メニュー資産方式と一貫）
            string stagePath = ParipiPaths.StagePath(prefix.Substring(0, Math.Max(0, prefix.Length - "Stage/".Length)).TrimEnd('/'));
            bag.Add(stagePath, typeof(GameObject), "m_IsActive", 0f, 1, true);
            bag.Add(stagePath, typeof(GameObject), "m_IsActive", end, 0, true);
            foreach (Transform child in stage.transform)
                bag.Add(pathPrefix + child.name, typeof(GameObject), "m_IsActive", end, 0, true);

            // 最終検証: 実際に生成された全カーブパスがStage配下か（違反時は中止）
            {
                var bagPaths = new List<string>();
                foreach (var key in bag.Map.Keys) bagPaths.Add(key.Split('|')[0]);
                var violations = ParipiPaths.ValidateClipPaths(bagPaths, pathPrefix);
                if (violations.Count > 0)
                {
                    EditorUtility.DisplayDialog("パリピ砲 v8 生成中止",
                        "安全検証でStage配下以外のカーブパスを検出したため、クリップ生成を中止しました:\n- " +
                        string.Join("\n- ", violations) +
                        "\n生成済みParipiCannonはUndo（Ctrl+Z）で戻せます。", "OK");
                    pathPrefix = savedPrefix;
                    return;
                }
            }
            var clip = new AnimationClip { frameRate = 60f, name = "ParipiCannon_Full" };
            foreach (var kv in bag.Map)
            {
                var parts = kv.Key.Split('|');
                // 同刻キーは後から追加された方を採用（セクション境界の競合対策）
                var dedup = new Dictionary<float, Keyframe>();
                foreach (var k in kv.Value) dedup[k.time] = k;
                var keys = new List<Keyframe>(dedup.Values);
                keys.Sort((a, b) => a.time.CompareTo(b.time));
                // 回転は線形補間（オート接線だと回転が暴れるため接線=傾きに固定）
                if (parts[1].StartsWith("localEulerAnglesRaw"))
                    for (int i = 0; i < keys.Count; i++)
                    {
                        var k = keys[i];
                        float slope = 0f;
                        if (i + 1 < keys.Count && keys[i + 1].time > k.time)
                            slope = (keys[i + 1].value - k.value) / (keys[i + 1].time - k.time);
                        else if (i > 0 && k.time > keys[i - 1].time)
                            slope = (k.value - keys[i - 1].value) / (k.time - keys[i - 1].time);
                        k.inTangent = slope; k.outTangent = slope;
                        keys[i] = k;
                    }
                var binding = EditorCurveBinding.FloatCurve(parts[0], bag.Types[kv.Key], parts[1]);
                AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys.ToArray()));
            }
            string clipPath = GenDir + "/ParipiCannon_Full.anim";
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) != null)
                AssetDatabase.DeleteAsset(clipPath);
            AssetDatabase.CreateAsset(clip, clipPath);

            // FX用コントローラー (Bool: ParipiPlay)
            string ctrlPath = GenDir + "/ParipiFX.controller";
            if (AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ctrlPath) != null)
                AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            ctrl.AddParameter("ParipiPlay", AnimatorControllerParameterType.Bool);
            // Idleクリップ: Stageを確実にOFFへ戻す
            var idleClip = new AnimationClip { frameRate = 60f, name = "ParipiIdle" };
            AnimationUtility.SetEditorCurve(idleClip,
                EditorCurveBinding.FloatCurve(stagePath, typeof(GameObject), "m_IsActive"),
                new AnimationCurve(new Keyframe(0f, 0f) { inTangent = float.PositiveInfinity,
                    outTangent = float.PositiveInfinity }));
            string idlePath = GenDir + "/ParipiIdle.anim";
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(idlePath) != null)
                AssetDatabase.DeleteAsset(idlePath);
            AssetDatabase.CreateAsset(idleClip, idlePath);

            var sm = ctrl.layers[0].stateMachine;
            var idle = sm.AddState("Idle"); idle.motion = idleClip; idle.writeDefaultValues = false;
            var play = sm.AddState("Play"); play.motion = clip; play.writeDefaultValues = false;
            var toPlay = idle.AddTransition(play);
            toPlay.AddCondition(AnimatorConditionMode.If, 0, "ParipiPlay");
            toPlay.hasExitTime = false; toPlay.duration = 0f;
            var toIdle = play.AddTransition(idle);
            toIdle.AddCondition(AnimatorConditionMode.IfNot, 0, "ParipiPlay");
            toIdle.hasExitTime = false; toIdle.duration = 0.1f;
            sm.defaultState = idle;

            var failures = new List<string>();
            var maDone = SetupModularAvatar(root, stage, ctrl, failures);
            pathPrefix = savedPrefix;
            if (avatarRoot == null)
                failures.Add("生成先がアバター配下ではありません（VRCAvatarDescriptorを持つ祖先なし）。" +
                    "このままではメニューに出ません。アバターのルートを選択して再生成してね");

            string prefabPath = GenDir + "/ParipiCannon.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath); // Connectしない（シーン側を変更しない）
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Selection.activeGameObject = root;

            string hierarchyPath = root.transform.parent == null ? root.name
                : RelativePath(root.transform.root, root.transform) + "（ルート: " +
                  root.transform.root.name + "）";
            string msg = "生成完了（v8 立体包囲版）\n" +
                "生成先: " + hierarchyPath + "\n" +
                "アバタールート: " + (avatarRoot != null ? avatarRoot.name : "⚠ 見つからない") + "\n" +
                "Prefab: " + prefabPath + "\n表示半径 " + rangeRadius.ToString("0.0") +
                "m / 距離フェード " + (useRangeFade ? "ON" : "OFF") + "\nキュ－数 " + cues.Count +
                " / カーブ " + bag.Map.Count + " 本 / パス接頭辞 " + prefix + "\n" +
                (audio.clip == null ? "⚠ 音源が見つかりません。" + DefaultAudioPath + " を確認してね。\n" : "") +
                (maDone != null
                    ? "Modular Avatar自動設定:\n- " + string.Join("\n- ", maDone) + "\n" +
                      "メニュー登録方式: Expression Menu資産 + Menu Installer（ルートメニュー）\n"
                    : "Modular Avatar未検出: READMEの手動手順でFXレイヤーに組み込んでね。\n") +
                (failures.Count > 0 ? "⚠ 問題:\n- " + string.Join("\n- ", failures) + "\n" : "") +
                "確認方法: 生成ウィンドウの「プレビュー再生」ですぐ見られます。" +
                "Gesture Managerでは円形メニューの「パリピ砲」をON。\n" +
                "⚠ 確認時はカメラをアバターから" + rangeRadius.ToString("0.0") +
                "m以内に近づけてね（距離フェードで半径外からは透明に見えます）。";
            Debug.Log("[パリピ砲] " + msg);
            EditorUtility.DisplayDialog("パリピ砲", msg, "OK");
        }
    }
}
