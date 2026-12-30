// パリピ砲 v8 表示範囲・立体包囲レイアウト定義（Unity非依存・純粋ロジック）
// v7評価「壁に映されてるのを見てるだけ」を受け、正面平面の壁投影構成を廃止。
// 全要素をアバター中心（ルート原点から高さ CenterY）の周囲360°・上下に
// ワールド空間へ立体配置する（カメラ追従の画面効果ではない）。
//  - 背景は内向き球、都市は円筒状に全周パネル、地面グリッドは足元全周
//  - タイポ/ハザード/フラッシュ/グリッチバーは4方向（前/右/後/左）に複製し、
//    半径5m以内の付近の人がどの方向から見ても同じ立体演出が成立する
//  - リングは前/後/左右/頭上から中心へ迫って通過、ビームは全方向から交差
//  - モロ視界ジャック: タイポ/リングは視界より大きく拡大して通過し、
//    フラッシュは全画面を覆う大きさ。半径5m球の内側を最大限に使う
// 到達半径は中心から最も遠い角までの距離で評価し、半径 R 変更時は全体が
// 中心基準で R/DefaultRadius 倍に拡縮する（スタブテストで検証）。
using System;
using System.Collections.Generic;

namespace ParipiCannon
{
    public struct ElementSpec
    {
        public string Name;      // オブジェクト名
        public string Texture;   // テクスチャファイル名
        public float X, Y, Z;    // ルートローカル位置（R=DefaultRadius 時、通過の終点側）
        public float BaseScale;  // 基準スケール = スプライト幅[m]（PPU=テクスチャ幅で正規化）
        public float PeakFactor; // アニメーション中の最大倍率（BaseScale比）
        public float AspectH;    // テクスチャ高さ/幅
        public float SlideX;     // スライド振幅（Hazard用、他は0）
        public float RotX, RotY, RotZ; // 初期回転（度）。正面(+Z)から読める向きが RotY=180
        public float DirX, DirY, DirZ; // 突進方向（単位ベクトル）。開始位置 = 終点 - Dir*Travel
        public float Travel;     // 突進距離[m]（0=その場で拡大）
        public ElementSpec(string n, string tex, float x, float y, float z,
                           float baseScale, float peak, float aspectH, float slideX = 0f,
                           float rotX = 0f, float rotY = 180f, float rotZ = 0f,
                           float dirX = 0f, float dirY = 0f, float dirZ = 1f, float travel = 0f)
        {
            Name = n; Texture = tex; X = x; Y = y; Z = z;
            BaseScale = baseScale; PeakFactor = peak; AspectH = aspectH; SlideX = slideX;
            RotX = rotX; RotY = rotY; RotZ = rotZ;
            DirX = dirX; DirY = dirY; DirZ = dirZ; Travel = travel;
        }
        // 中心から見た方位角[度]（0=正面+Z、90=右+X、180=後-Z、270=左-X）
        public float AzimuthDeg
        {
            get {
                double a = Math.Atan2(X, Z) * 180.0 / Math.PI;
                return (float)(a < 0 ? a + 360.0 : a);
            }
        }
        public float PeakWidth => BaseScale * PeakFactor;
    }

    public struct ParticleSpec
    {
        public string Name; public string Texture;
        public float X, Y, Z;          // エミッタ位置（R=DefaultRadius 時）
        public int MaxParticles; public float Rate;
        public float Speed; public float Size; public float Lifetime;
        public float GravityModifier;  // 移動距離見積りに含める
        public bool Rain;              // true=Box形状で降らせる / false=Sphere形状バースト
        public float ShapeRadius;      // Sphere/Circle形状の半径（Rain時は未使用）
        public float BoxX, BoxY, BoxZ; // Box形状のサイズ（Rain時）
        public float RotX, RotY;       // エミッタ回転（Circle形状の向き等）
        public ParticleSpec(string n, string tex, float x, float y, float z,
                            int max, float rate, float speed, float size, float lifetime,
                            float gravity, bool rain, float shapeRadius,
                            float boxX = 0f, float boxY = 0f, float boxZ = 0f,
                            float rotX = 0f, float rotY = 0f)
        {
            Name = n; Texture = tex; X = x; Y = y; Z = z;
            MaxParticles = max; Rate = rate; Speed = speed; Size = size;
            Lifetime = lifetime; GravityModifier = gravity; Rain = rain;
            ShapeRadius = shapeRadius; BoxX = boxX; BoxY = boxY; BoxZ = boxZ;
            RotX = rotX; RotY = rotY;
        }
    }

    public static class ParipiRange
    {
        public const float DefaultRadius = 5f;   // 既定の表示半径[m]
        public const float CenterY = 1.4f;       // アバター中心の高さ（ルート原点=足元想定）
        public const float DefaultFadeWidth = 0.8f;
        const float Gravity = 9.81f;

        // 方位角[度]から水平方向の単位ベクトル（0=+Z正面、90=+X右）
        static void AzDir(float deg, out float x, out float z)
        {
            double r = deg * Math.PI / 180.0;
            x = (float)Math.Sin(r); z = (float)Math.Cos(r);
        }

        // タイポ: 中心から半径1.1mの位置を終点とし、反対側から中心を通過して
        // 視聴者側へ突進する。4方向複製（前/右/後/左）で全周から読める。
        // 主方位は言葉ごとに変え、正面だけに寄せない。
        static void AddTypo4(List<ElementSpec> list, string name, string tex, float mainAzimuth)
        {
            string[] suffix = { "", "R", "B", "L" };
            for (int i = 0; i < 4; i++)
            {
                float az = mainAzimuth + i * 90f;
                AzDir(az, out float dx, out float dz);
                list.Add(new ElementSpec(name + suffix[i], tex,
                    dx * 1.1f, 1.55f, dz * 1.1f, 2.7f, 1.95f, 0.25f, 0f,
                    0f, 180f + az, 0f, dx, 0f, dz, 2.7f));
            }
        }

        static ElementSpec[] BuildElements()
        {
            var list = new List<ElementSpec>();
            // --- 遠景: 都市円筒（Builderが8枚パネルで全周化。Z=円筒半径、BaseScale=パネル幅） ---
            list.Add(new ElementSpec("CityFar",  "city_far.png",       0f, 1.05f, 4.05f, 3.25f, 1f, 0.5f));
            list.Add(new ElementSpec("City",     "city_silhouette.png",0f, 0.95f, 3.45f, 2.75f, 1f, 0.5f));
            list.Add(new ElementSpec("CityNear", "city_near.png",      0f, 0.80f, 2.85f, 2.30f, 1f, 0.5f));
            // --- タイポ10種×4方向（主方位を分散） ---
            AddTypo4(list, "TypoDistortion",       "typo_distortion.png",        0f);
            AddTypo4(list, "TypoNingen",           "typo_ningen.png",           40f);
            AddTypo4(list, "TypoHuman",            "typo_human.png",           -40f);
            AddTypo4(list, "TypoDrop",             "typo_drop.png",              0f);
            AddTypo4(list, "TypoWarning",          "typo_warning.png",           0f);
            AddTypo4(list, "TypoDistortionGlitch", "typo_distortion_glitch.png",-65f);
            AddTypo4(list, "Typo200Bpm",           "typo_200bpm.png",           65f);
            AddTypo4(list, "TypoVoiceOnly",        "typo_voice_only.png",      -25f);
            AddTypo4(list, "TypoParty",            "typo_party.png",            25f);
            AddTypo4(list, "TypoAreYouReady",      "typo_are_you_ready.png",     0f);
            // --- リング: 前/後/左/右/頭上から中心へ迫って通過（視界より大きく拡大） ---
            // 終点は中心付近、開始は反対側。Dir=進行方向。
            list.Add(new ElementSpec("RingRainbow", "ring_rainbow.png", 0f, 1.5f, 0.9f,
                1.9f, 2.3f, 1f, 0f, 0f, 180f, 0f, 0f, 0f, 1f, 3.4f));
            list.Add(new ElementSpec("RingGlow", "ring_glow.png", 0f, 1.5f, -0.9f,
                1.9f, 2.3f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, -1f, 3.4f));
            list.Add(new ElementSpec("RingSideR", "ring_rainbow.png", 0.9f, 1.5f, 0f,
                1.9f, 2.3f, 1f, 0f, 0f, 270f, 0f, 1f, 0f, 0f, 3.4f));
            list.Add(new ElementSpec("RingSideL", "ring_glow.png", -0.9f, 1.5f, 0f,
                1.9f, 2.3f, 1f, 0f, 0f, 90f, 0f, -1f, 0f, 0f, 3.4f));
            list.Add(new ElementSpec("RingTop", "ring_rainbow.png", 0f, 2.3f, 0f,
                1.9f, 2.3f, 1f, 0f, 90f, 0f, 0f, 0f, 1f, 0f, 3.2f));
            list.Add(new ElementSpec("ShockRing", "ring_glow.png", 0f, 1.5f, 0.7f,
                1.8f, 2.6f, 1f, 0f, 0f, 180f, 0f, 0f, 0f, 1f, 3.2f));
            list.Add(new ElementSpec("ShockRingSide", "ring_rainbow.png", 0.7f, 1.5f, 0f,
                1.8f, 2.6f, 1f, 0f, 0f, 270f, 0f, 1f, 0f, 0f, 3.2f));
            // --- ビーム: 上下左右斜め・前後から交差（長さ約5.8m級） ---
            list.Add(new ElementSpec("BeamH", "beam_gradient.png", 0f, 1.5f, 0.4f,
                4.6f, 1.25f, 0.125f, 0f, 0f, 180f, 0f));
            list.Add(new ElementSpec("BeamV", "beam_gradient.png", 0f, 1.5f, 0.4f,
                4.6f, 1.25f, 0.125f, 0f, 0f, 180f, 90f));
            list.Add(new ElementSpec("BeamDiagA", "beam_gradient.png", 0f, 1.5f, -0.4f,
                4.6f, 1.25f, 0.125f, 0f, 0f, 0f, 45f));
            list.Add(new ElementSpec("BeamDiagB", "beam_gradient.png", 0.4f, 1.5f, 0f,
                4.6f, 1.25f, 0.125f, 0f, 0f, 270f, -45f));
            list.Add(new ElementSpec("BeamTop", "beam_gradient.png", 0f, 3.1f, 0f,
                4.6f, 1.25f, 0.125f, 0f, 90f, 0f, 0f));
            // --- ハザード帯: 上下×4方向（WARNINGで全周を囲む） ---
            string[] sfx = { "", "R", "B", "L" };
            for (int i = 0; i < 4; i++)
            {
                float az = i * 90f; AzDir(az, out float dx, out float dz);
                list.Add(new ElementSpec("HazardTop" + sfx[i], "hazard_band.png",
                    dx * 2.1f, 3.05f, dz * 2.1f, 3.9f, 1f, 0.125f, 0.55f, 0f, 180f + az, 0f, dx, 0f, dz));
                list.Add(new ElementSpec("HazardBottom" + sfx[i], "hazard_band.png",
                    dx * 2.1f, 0.05f, dz * 2.1f, 3.9f, 1f, 0.125f, 0.55f, 0f, 180f + az, 0f, dx, 0f, dz));
            }
            // --- フラッシュ: 全画面を覆う巨大面×4方向＋頭上 ---
            for (int i = 0; i < 4; i++)
            {
                float az = i * 90f; AzDir(az, out float dx, out float dz);
                list.Add(new ElementSpec("Flash" + sfx[i], "particle_dot.png",
                    dx * 0.3f, 1.5f, dz * 0.3f, 6.6f, 1.05f, 1f, 0f, 0f, 180f + az, 0f, dx, 0f, dz));
            }
            list.Add(new ElementSpec("FlashTop", "particle_dot.png", 0f, 2.9f, 0f,
                6.0f, 1.0f, 1f, 0f, 90f, 0f, 0f, 0f, 1f, 0f));
            // --- チャージ球・グリッチバー（4方向）・地面グリッド（足元全周） ---
            list.Add(new ElementSpec("ChargeOrb", "particle_spark.png", 0f, 1.35f, 0.55f,
                0.7f, 3.0f, 1f));
            for (int i = 0; i < 4; i++)
            {
                float az = i * 90f; AzDir(az, out float dx, out float dz);
                list.Add(new ElementSpec("GlitchBar" + sfx[i], "beam_gradient.png",
                    dx * 1.5f, 1.5f, dz * 1.5f, 4.8f, 1.1f, 0.125f, 0f, 0f, 180f + az, 0f, dx, 0f, dz));
            }
            list.Add(new ElementSpec("GridFloor", "grid_floor.png", 0f, 0.02f, 0f,
                6.4f, 1.05f, 1f, 0f, -90f, 0f, 0f));
            list.Add(new ElementSpec("GridCeil", "grid_floor.png", 0f, 3.6f, 0f,
                5.6f, 1.05f, 1f, 0f, 90f, 0f, 0f));
            return list.ToArray();
        }
        public static readonly ElementSpec[] Elements = BuildElements();

        // v8: 立体メッシュ要素（BoundRadius=中心からの最大半径）
        public struct MeshSpec
        {
            public string Name; public string Kind; // Torus / Cylinder / Crystal / Sphere
            public string Texture;
            public float X, Y, Z;
            public float Size;        // Torus:主半径 / Cylinder:長さ / Crystal:配置半径 / Sphere:半径
            public float Tube;        // Torus:管半径 / Cylinder:半径
            public float BaseScale; public float PeakFactor; public float BoundRadius;
            public float RotX, RotY, RotZ;
            public MeshSpec(string n, string kind, float x, float y, float z,
                            float size, float tube, float baseScale, float peak,
                            float bound, float rx, float ry, float rz, string texture = null)
            {
                Name=n; Kind=kind; X=x; Y=y; Z=z; Size=size; Tube=tube;
                BaseScale=baseScale; PeakFactor=peak; BoundRadius=bound;
                RotX=rx; RotY=ry; RotZ=rz; Texture=texture;
            }
        }
        public static readonly MeshSpec[] Meshes =
        {
            // 背景球（内向き・実写都市テクスチャ）: 視界全体を包む遠景
            new MeshSpec("Backdrop","Sphere", 0f,1.4f,0f, 4.55f,0f, 1f,1f, 4.55f, 0f,0f,0f, "backdrop.png"),
            // 多重トーラス: 中心を囲んで全方向に傾く（視界より大きい輪が通過感を出す）
            new MeshSpec("TorusA","Torus", 0f,1.5f,0.55f, 1.85f,0.20f, 1f,1.22f, 2.05f, 18f,0f,0f),
            new MeshSpec("TorusB","Torus", 0f,1.5f,-0.55f, 1.55f,0.16f, 1f,1.28f, 1.71f, 62f,24f,0f),
            new MeshSpec("TorusC","Torus", 0f,1.5f,0f, 1.15f,0.12f, 1f,1.35f, 1.27f, -38f,-30f,20f),
            new MeshSpec("TorusTop","Torus", 0f,2.9f,0f, 1.45f,0.14f, 1f,1.25f, 1.59f, 90f,0f,0f),
            // 円柱ビーム: 中心を貫いて上下左右斜めに交差（長さ7m級）
            new MeshSpec("BeamCylH","Cylinder", 0f,1.5f,0f, 7.0f,0.10f, 1f,1.15f, 3.51f, 0f,0f,90f),
            new MeshSpec("BeamCylV","Cylinder", 0f,1.5f,0f, 6.4f,0.10f, 1f,1.15f, 3.21f, 0f,0f,0f),
            new MeshSpec("BeamCylDiag","Cylinder", 0f,1.5f,0f, 7.0f,0.09f, 1f,1.15f, 3.51f, 45f,35f,45f),
            new MeshSpec("BeamCylDepth","Cylinder", 0f,1.5f,0f, 7.0f,0.09f, 1f,1.15f, 3.51f, 90f,0f,0f),
            // 結晶群: 全周・上下に分布（Builderで決定論配置、群全体が回転）
            new MeshSpec("CrystalCluster","Crystal", 0f,1.5f,0f, 2.6f,0f, 1f,1.12f, 3.15f, 0f,0f,0f),
        };
        public static float MeshReach(MeshSpec m, float radius)
        {
            float dist = DistFromCenter(m.X, m.Y, m.Z);
            return (dist + m.BoundRadius * m.PeakFactor) * LayoutScale(radius);
        }
        public static MeshSpec? FindMesh(string name)
        {
            foreach (var m in Meshes) if (m.Name == name) return m;
            return null;
        }

        public static readonly ParticleSpec[] Particles =
        {
            // エミッタは中心付近に置き、全方向へ放出してカメラ横を流れる近景にする。
            // 速度×寿命＋重力落下が半径内に収まるよう抑制（Localシミュレーション前提）。
            new ParticleSpec("ParticlesBurst", "particle_dot.png",   0f, 1.4f, 0f,
                             3000, 520f, 2.3f, 0.10f, 1.5f, 0f, false, 0.45f),
            new ParticleSpec("ParticlesRain",  "particle_dot.png",   0f, 3.1f, 0f,
                             2400, 380f, 0.25f, 0.08f, 1.3f, 0.07f, true, 0f, 4.6f, 0.1f, 4.6f),
            new ParticleSpec("ParticlesSpark", "particle_spark.png", 0f, 1.4f, 0f,
                             1600, 280f, 3.0f, 0.18f, 0.95f, 0f, false, 0.45f),
            new ParticleSpec("ParticlesTrail", "particle_dot.png", 0f, 1.4f, 0f,
                             1100, 200f, 2.6f, 0.08f, 1.2f, 0f, false, 0.45f),
            // リング状放出: 前向き/横向き/水平の3面で全周へ
            new ParticleSpec("ParticlesRing", "particle_dot.png", 0f, 1.4f, 0f,
                             1200, 320f, 1.5f, 0.07f, 1.0f, 0f, false, 1.1f),
            new ParticleSpec("ParticlesRingSide", "particle_dot.png", 0f, 1.4f, 0f,
                             1200, 320f, 1.5f, 0.07f, 1.0f, 0f, false, 1.1f, 0f,0f,0f, 0f, 90f),
            new ParticleSpec("ParticlesRingTop", "particle_dot.png", 0f, 1.4f, 0f,
                             1200, 320f, 1.5f, 0.07f, 1.0f, 0f, false, 1.1f, 0f,0f,0f, 90f, 0f),
        };

        public static float LayoutScale(float radius) => radius / DefaultRadius;

        static float DistFromCenter(float x, float y, float z)
        {
            float dy = y - CenterY;
            return (float)Math.Sqrt(x * x + dy * dy + z * z);
        }

        // 要素の到達半径（中心から最も遠い角までの距離）の上限見積り。
        // 平面は接線方向に広がるため、角距離は sqrt(中心距離^2 + 半対角^2) が
        // 実態に近い上限。突進する要素は開始/終点の遠い方、スライドは振幅分を加える。
        // 都市円筒は Z=円筒半径、BaseScale=パネル幅として同じ式で評価できる。
        public static float ElementReach(ElementSpec e, float radius)
        {
            float f = LayoutScale(radius);
            float distEnd = DistFromCenter(Math.Abs(e.X) + e.SlideX, e.Y, e.Z);
            float sx = e.X - e.DirX * e.Travel, sy = e.Y - e.DirY * e.Travel,
                  sz = e.Z - e.DirZ * e.Travel;
            float distStart = DistFromCenter(sx, sy, sz);
            float dist = Math.Max(distEnd, distStart);
            float halfDiag = 0.5f * e.BaseScale * e.PeakFactor *
                             (float)Math.Sqrt(1f + e.AspectH * e.AspectH);
            return (float)Math.Sqrt(dist * dist + halfDiag * halfDiag) * f;
        }

        // 粒子1個の移動距離上限（初速×寿命＋重力変位）。半径変更時は速度・重力を
        // LayoutScale 倍する運用（Builder側）なので移動距離も比例する。
        public static float ParticleTravel(ParticleSpec p, float radius)
        {
            float travel = p.Speed * p.Lifetime
                + 0.5f * Gravity * Math.Abs(p.GravityModifier) * p.Lifetime * p.Lifetime;
            return travel * LayoutScale(radius);
        }

        // 粒子の到達半径上限（放出位置の中心距離＋移動距離＋粒子半径）
        public static float ParticleReach(ParticleSpec p, float radius)
        {
            float f = LayoutScale(radius);
            float spawnDist;
            if (p.Rain)
            {
                // Box四隅の中心距離（水平半対角と高さ差の合成）
                float hx = p.BoxX * 0.5f, hz = p.BoxZ * 0.5f, dy = p.Y - CenterY;
                spawnDist = (float)Math.Sqrt(hx * hx + hz * hz + dy * dy);
            }
            else spawnDist = DistFromCenter(p.X, p.Y, p.Z) + p.ShapeRadius;
            return (spawnDist + p.Size * 0.5f) * f + ParticleTravel(p, radius);
        }

        // 距離フェード（シェーダーと同式）: カメラ〜アバター中心距離が
        // radius-fadeWidth 以下で不透明、radius 以上で完全透明。
        // 付近（5m以内）の人には見え、遠くの人には見えない。
        public static float FadeAlpha(float cameraDistance, float radius, float fadeWidth)
        {
            if (fadeWidth <= 0f) return cameraDistance < radius ? 1f : 0f;
            float t = (radius - cameraDistance) / fadeWidth;
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t); // smoothstep
        }

        public static ElementSpec? Find(string name)
        {
            foreach (var e in Elements) if (e.Name == name) return e;
            return null;
        }
    }
}

namespace ParipiCannon
{
    // アニメーションパス接頭辞の計算（Unity非依存・テスト対象）
    // アバタールートから ParipiCannon までの相対パスに Stage/ を足す。
    public static class ParipiPaths
    {
        public static string StagePrefix(string relativePathToRoot)
        {
            if (string.IsNullOrEmpty(relativePathToRoot)) return "Stage/";
            return relativePathToRoot.Trim('/') + "/Stage/";
        }
        // Stage自体のパス（FXのm_IsActive駆動用）
        public static string StagePath(string avatarRelativeRoot)
            => StagePrefix(avatarRelativeRoot).TrimEnd('/');
        public static string ElementPath(string relativePathToRoot, string elementName)
            => StagePrefix(relativePathToRoot) + elementName;

        // 安全性: クリップの全パスが ParipiCannon/Stage 配下（またはStage自体）を
        // 指すことを検証する。違反パス一覧を返す（空=安全）。アバター既存
        // オブジェクト（服・ボーン等）を指すパスが1つでもあれば生成中止に使う。
        public static List<string> ValidateClipPaths(IEnumerable<string> paths, string stagePrefix)
        {
            var bad = new List<string>();
            string stage = stagePrefix.TrimEnd('/');
            foreach (var path in paths)
            {
                if (string.IsNullOrEmpty(path)) { bad.Add("(empty)"); continue; }
                if (path == stage) continue;
                if (path.StartsWith(stagePrefix) && path.Length > stagePrefix.Length
                    && !path.Contains("..")) continue;
                bad.Add(path);
            }
            return bad;
        }

        // 安全性: プレビュー用にクリップパスを「複製したStage単体」基準へ付け替える。
        // Stage配下でないパスは null（=付け替え不可・プレビューに含めない）。
        // これによりプレビューがアバター階層を一切サンプリングしないことを保証する。
        public static string RemapPreviewPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path == "Stage" || path.EndsWith("/Stage")) return "";
            int idx = path.IndexOf("/Stage/", StringComparison.Ordinal);
            if (idx >= 0) return path.Substring(idx + "/Stage/".Length);
            if (path.StartsWith("Stage/")) return path.Substring("Stage/".Length);
            return null;
        }
    }
}
