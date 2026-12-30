// パリピ砲 タイムライン定義（Unity非依存・純粋ロジック）
// 曲: Distortion Human (3:16 / BPM200)。歌詞は含まない。
// セクション境界はロト所有音源の実測解析（小節ごとのRMS/低域比）に基づく。
// 音ハメ設計（BPM200グリッド厳守。ファイル時刻 = 0.09 + n*0.3秒）:
//  - 全キュー開始時刻は拍グリッド上（スタブテストで検証）
//  - キック相当=各拍頭: リング/グリッド/チャージ球のパルス、粒子バースト
//  - スネア相当=2拍目・4拍目: SnareGlitch（グリッチバー短閃）
//  - セクション頭（Drop1/Warning/Drop2等）: 衝撃波+フラッシュ+タイポで最大変化
//  - v6: タイポはボーカルフレーズ頭（音源解析で推定した18小節）のみ。通常拍は
//    リング/ビーム/衝撃波/グリッチ/都市/粒子で埋める（ロト指示「文字はそんなにいれなくてもいい」）
// 時刻は音楽グリッド上の秒。ファイル上の時刻 = 定数 + DefaultSyncOffset。
// v8: 立体包囲構成。タイポ/フラッシュ/ハザード/グリッチは4方向複製
// （無印/R/B/L）へ同時に出し、半径5m以内の付近の人がどの方向から見ても
// 同じ立体演出が見える。リングは前/後/左右/頭上から迫り、ビームは全方向交差。
using System;
using System.Collections.Generic;

namespace ParipiCannon
{
    public enum CueKind { TypoZoom, RingExpand, BeamSweep, Flash, ActiveWindow, BeatPulse, HazardSlide,
                          MeshSpin, Shockwave, GridPulse, CrystalFloat, HazardBlink, SnareGlitch }

    // セクション配色テーマ（RGB 0-1）。タイポ/リング/ビームの色カーブに使う。
    public struct ThemeColor
    {
        public float R, G, B;
        public ThemeColor(float r, float g, float b) { R=r; G=g; B=b; }
    }

    public struct Cue
    {
        public float Time; public float Duration; public string Target; public CueKind Kind;
        public Cue(float t, float d, string target, CueKind k) { Time=t; Duration=d; Target=target; Kind=k; }
    }

    public static class ParipiTimeline
    {
        public const float Bpm = 200f;
        public const float Beat = 60f / Bpm;        // 0.3s
        public const float Bar = Beat * 4f;         // 1.2s
        public const float SongLength = 196f;       // 3:16

        // 同期オフセット既定値: ファイル頭の無音＋スウェル小節。拍グリッドは 0.09 + n*0.3秒
        // （オンセット包絡の位相走査で実測。最初のフル小節はファイル時刻1.29秒）
        public const float DefaultSyncOffset = 0.09f;

        // セクション境界（音楽グリッド上の秒・調整可能。実測根拠はREADME参照）
        public const float IntroStart   = 0f;       // 0小節: スウェル→イントログルーヴ
        public const float BuildStart   = 14.4f;    // 12小節: 音色変化・ビルド
        public const float Drop1Start   = 20.4f;    // 17小節: RMS約+2.7dBのドロップ
        public const float BreakStart   = 68.4f;    // 57小節: 低域消失のブレイクダウン
        public const float WarningStart = 100.8f;   // 84小節: 煽り（93小節無音→94小節ライザー含む）
        public const float Drop2Start   = 114.0f;   // 95小節: 無音明け最大ドロップ
        public const float OutroStart   = 171.6f;   // 143小節: 低域比低下のアウトログルーヴ
        public const float SongEnd      = SongLength;

        public static readonly string[] Sections =
            { "Intro","Build","Drop1","Break","Warning","Drop2","Outro" };
        public static readonly float[] SectionStarts =
            { IntroStart, BuildStart, Drop1Start, BreakStart, WarningStart, Drop2Start, OutroStart };

        // Intro白黒 → Build青紫 → Drop1虹(シアン寄り) → Break深青 →
        // Warning赤黄 → Drop2最大(マゼンタ寄り) → Outro収束(淡い青白)
        public static readonly ThemeColor[] SectionThemes =
        {
            new ThemeColor(1.00f,1.00f,1.00f), new ThemeColor(0.45f,0.55f,1.00f),
            new ThemeColor(0.25f,0.95f,1.00f), new ThemeColor(0.20f,0.35f,0.95f),
            new ThemeColor(1.00f,0.75f,0.10f), new ThemeColor(1.00f,0.35f,0.95f),
            new ThemeColor(0.75f,0.85f,1.00f),
        };
        public static int SectionIndexAt(float t)
        {
            int idx = 0;
            for (int i=0;i<SectionStarts.Length;i++) if (t >= SectionStarts[i]-0.001f) idx = i;
            return idx;
        }
        public static ThemeColor ThemeAt(float t) => SectionThemes[SectionIndexAt(t)];

        // イージング（0..1→0..1、単調・端点固定。スタブテスト対象）
        public static float EaseOutCubic(float x) { x=Clamp01(x); float u=1f-x; return 1f-u*u*u; }
        public static float EaseInCubic(float x) { x=Clamp01(x); return x*x*x; }
        // 加速して通過する突進カーブ: 前半ゆっくり寄せ、後半一気に抜ける
        public static float EaseRush(float x)
        {
            x=Clamp01(x);
            return x < 0.55f ? 0.35f*EaseOutCubic(x/0.55f)
                             : 0.35f + 0.65f*EaseInCubic((x-0.55f)/0.45f);
        }
        static float Clamp01(float x) => x<0f?0f:(x>1f?1f:x);

        // v7: ロト指示「ディストーションと、人間は追加していい。ただ、曲中の歌詞に合わせてね」。
        // 音源解析（小節ごとのボーカル帯域エネルギー＋スペクトル変化量＋小節間自己類似度による
        // 反復パターン検出）で、タイトルコール/チャントらしい反復フレーズの頭と推定した小節に
        // DISTORTION→翌小節ニンゲン（人間）の対で配置。一般語タイポは要所（DROP/WARNING/HUMAN）のみに
        // 絞り総数20件。推定であり聴感とずれる可能性がある（READMEに時刻一覧と根拠を記録）。
        public static readonly int[] PhraseHeadBars =
            { 1, 2, 17, 32, 33, 41, 42, 61, 73, 74, 84, 95, 102, 103, 110, 111, 127, 143, 144, 158 };
        static readonly string[] PhraseTypos =
            { "TypoDistortion","TypoNingen","TypoDrop","TypoDistortion","TypoNingen",
              "TypoDistortion","TypoNingen","TypoNingen","TypoDistortion","TypoNingen",
              "TypoWarning","TypoDrop","TypoDistortionGlitch","TypoNingen","TypoDistortion",
              "TypoNingen","TypoHuman","TypoDistortion","TypoNingen","TypoNingen" };

        public static List<Cue> Build(float syncOffset = 0f)
        {
            var cues = new List<Cue>();
            // v8: 4方向複製要素へ同時キュー（前/右/後/左）
            void Add4(float t, float d, string target, CueKind k)
            {
                foreach (string sfx in new[] { "", "R", "B", "L" })
                    cues.Add(new Cue(t, d, target + sfx, k));
            }
            void AddFlash(float t, float d)
            {
                Add4(t, d, "Flash", CueKind.Flash);
                cues.Add(new Cue(t, d, "FlashTop", CueKind.Flash));
            }
            string[] ringCycle = { "RingRainbow", "RingSideR", "RingGlow", "RingSideL", "RingTop" };
            string[] beamCycle = { "BeamH", "BeamDiagA", "BeamV", "BeamDiagB", "BeamTop" };
            // --- Intro: 静寂→タイポは冒頭と中盤の2回だけ、間はリングで静かに ---
            cues.Add(new Cue(IntroStart, SongEnd-IntroStart, "Backdrop", CueKind.ActiveWindow)); // 黒背景は全編
            for (int i=0;i<6;i++)
                cues.Add(new Cue(IntroStart + i*Bar*2, Bar*2, ringCycle[i%ringCycle.Length], CueKind.RingExpand));
            cues.Add(new Cue(IntroStart, BuildStart-IntroStart, "GridFloor", CueKind.GridPulse));
            // --- Build: リング＋チャージ脈動、タイポはDrop直前の煽り1回だけ ---
            for (int i=0; i<5; i++)
            {
                float t=BuildStart+i*Bar;
                cues.Add(new Cue(t, Bar, ringCycle[i%ringCycle.Length], CueKind.RingExpand));
                cues.Add(new Cue(t, Bar, beamCycle[i%beamCycle.Length], CueKind.BeamSweep));
            }
            cues.Add(new Cue(BuildStart, Drop1Start-BuildStart, "ChargeOrb", CueKind.BeatPulse));
            cues.Add(new Cue(BuildStart, Drop1Start-BuildStart, "TorusA", CueKind.MeshSpin));
            cues.Add(new Cue(BuildStart, Drop1Start-BuildStart, "CrystalCluster", CueKind.CrystalFloat));
            cues.Add(new Cue(BuildStart, Drop1Start-BuildStart, "GridFloor", CueKind.GridPulse));
            cues.Add(new Cue(BuildStart, Drop1Start-BuildStart, "GridCeil", CueKind.GridPulse));
            cues.Add(new Cue(BuildStart, Drop1Start-BuildStart, "TorusTop", CueKind.MeshSpin));
            AddFlash(Drop1Start-Beat, Beat);
            // --- Drop1: 都市＋虹リング＋ビーム＋粒子 ---
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "City", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesBurst", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesRain", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "CityFar", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "CityNear", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesTrail", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesRing", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesRingSide", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesRingTop", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "ParticlesSpark", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "TorusA", CueKind.MeshSpin));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "TorusB", CueKind.MeshSpin));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "TorusC", CueKind.MeshSpin));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "TorusTop", CueKind.MeshSpin));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "CrystalCluster", CueKind.CrystalFloat));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "GridFloor", CueKind.GridPulse));
            cues.Add(new Cue(Drop1Start, BreakStart-Drop1Start, "GridCeil", CueKind.GridPulse));
            cues.Add(new Cue(Drop1Start, Beat*2, "ShockRing", CueKind.Shockwave));
            cues.Add(new Cue(Drop1Start, Beat*2, "ShockRingSide", CueKind.Shockwave));
            // --- Drop1: 都市＋虹リング＋ビーム＋粒子。タイポは頭と8小節ごとの要所のみ ---
            for (int i=0; i<40; i++)
            {
                float t=Drop1Start+i*Bar;
                cues.Add(new Cue(t, Bar, ringCycle[i%ringCycle.Length], CueKind.RingExpand));
                cues.Add(new Cue(t+Beat*2, Bar, ringCycle[(i+2)%ringCycle.Length], CueKind.RingExpand)); // 半小節ずらし・別方向から
                cues.Add(new Cue(t, Bar, beamCycle[i%beamCycle.Length], CueKind.BeamSweep));
                if (i%8==7) AddFlash(t+Bar-Beat, Beat);
                if (i>0 && i%8==0) { cues.Add(new Cue(t, Beat*2, "ShockRing", CueKind.Shockwave));
                                     cues.Add(new Cue(t, Beat*2, "ShockRingSide", CueKind.Shockwave)); }
                if (i%4==2) cues.Add(new Cue(t, Bar, "BeamCylH", CueKind.BeamSweep));
                if (i%4==3) cues.Add(new Cue(t, Bar, "BeamCylDiag", CueKind.BeamSweep));
                Add4(t+Beat, Beat/2f, "GlitchBar", CueKind.SnareGlitch);
                Add4(t+Beat*3, Beat/2f, "GlitchBar", CueKind.SnareGlitch);
                if (i%4==0) cues.Add(new Cue(t, Bar, "BeamCylV", CueKind.BeamSweep));
                if (i%4==1) cues.Add(new Cue(t, Bar, "BeamCylDepth", CueKind.BeamSweep));
            }
            // --- Break: 密度を落とす ---
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "City", CueKind.ActiveWindow));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "ParticlesRain", CueKind.ActiveWindow));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "CityFar", CueKind.ActiveWindow));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "CrystalCluster", CueKind.CrystalFloat));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "TorusB", CueKind.MeshSpin));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "TorusTop", CueKind.MeshSpin));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "GridFloor", CueKind.GridPulse));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "GridCeil", CueKind.GridPulse));
            cues.Add(new Cue(BreakStart, WarningStart-BreakStart, "CityNear", CueKind.ActiveWindow));
            // --- Break: 密度を落とす。タイポは頭と後半の2回だけ、リングゆっくり ---
            for (int i=0; i<13; i++)
            {
                float t=BreakStart+i*Bar*2;
                cues.Add(new Cue(t, Bar*2, ringCycle[i%ringCycle.Length], CueKind.RingExpand));
                if (i%2==1) cues.Add(new Cue(t, Bar*2, beamCycle[i%beamCycle.Length], CueKind.BeamSweep));
            }
            // --- Warning: 警告帯スライド、加速感 ---
            Add4(WarningStart, Drop2Start-WarningStart, "HazardTop", CueKind.HazardSlide);
            Add4(WarningStart, Drop2Start-WarningStart, "HazardBottom", CueKind.HazardSlide);
            cues.Add(new Cue(WarningStart, Drop2Start-WarningStart, "ChargeOrb", CueKind.BeatPulse));
            cues.Add(new Cue(WarningStart, Drop2Start-WarningStart, "TorusC", CueKind.MeshSpin));
            Add4(WarningStart+Bar*7, Drop2Start-(WarningStart+Bar*7), "HazardTop", CueKind.HazardBlink);
            Add4(WarningStart+Bar*7, Drop2Start-(WarningStart+Bar*7), "HazardBottom", CueKind.HazardBlink);
            // --- Warning: 警告帯スライド＋点滅で煽る。タイポは頭・中盤・Drop直前の3回だけ ---
            for (int i=0; i<11; i++)
            {
                float t=WarningStart+i*Bar;
                cues.Add(new Cue(t, Bar, ringCycle[i%ringCycle.Length], CueKind.RingExpand));
                if (i>=7 && i%2==0) AddFlash(t, Beat); // 終盤ストロボ注意
                if (i>=4) Add4(t+Beat, Beat/2f, "GlitchBar", CueKind.SnareGlitch);
            }
            AddFlash(Drop2Start-Beat, Beat);
            // --- Drop2: 最大密度。タイポは頭と8小節ごとの要所のみ、リング・ビーム交互、粒子全部 ---
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "City", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesBurst", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesRain", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesSpark", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "CityFar", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "CityNear", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesTrail", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesRing", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesRingSide", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "ParticlesRingTop", CueKind.ActiveWindow));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "TorusA", CueKind.MeshSpin));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "TorusB", CueKind.MeshSpin));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "TorusC", CueKind.MeshSpin));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "TorusTop", CueKind.MeshSpin));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "CrystalCluster", CueKind.CrystalFloat));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "GridFloor", CueKind.GridPulse));
            cues.Add(new Cue(Drop2Start, OutroStart-Drop2Start, "GridCeil", CueKind.GridPulse));
            cues.Add(new Cue(Drop2Start, Beat*2, "ShockRing", CueKind.Shockwave));
            cues.Add(new Cue(Drop2Start, Beat*2, "ShockRingSide", CueKind.Shockwave));
            for (int i=0; i<96; i++)
            {
                float t=Drop2Start+i*(Bar/2f);
                cues.Add(new Cue(t, Bar, ringCycle[i%ringCycle.Length], CueKind.RingExpand));
                cues.Add(new Cue(t, Bar/2f, beamCycle[i%beamCycle.Length], CueKind.BeamSweep));
                if (i%4==2) cues.Add(new Cue(t, Bar/2f, "BeamCylH", CueKind.BeamSweep));
                if (i%4==3) cues.Add(new Cue(t, Bar/2f, "BeamCylDiag", CueKind.BeamSweep));
                if (i%16==15) AddFlash(t+Bar/2f-Beat, Beat);
                if (i>0 && i%16==0) { cues.Add(new Cue(t, Beat*2, "ShockRing", CueKind.Shockwave));
                                      cues.Add(new Cue(t, Beat*2, "ShockRingSide", CueKind.Shockwave)); }
                if (i%8==4) cues.Add(new Cue(t, Bar, "BeamCylDepth", CueKind.BeamSweep));
                if (i%2==0) Add4(t+Beat, Beat/2f, "GlitchBar", CueKind.SnareGlitch);
                if (i%2==0) Add4(t+Beat*3, Beat/2f, "GlitchBar", CueKind.SnareGlitch);
                if (i%8==0 && i>0) cues.Add(new Cue(t, Bar, "BeamCylV", CueKind.BeamSweep));
            }
            // --- Outro: 粒子雨だけ残して収束、最後にタイトル ---
            cues.Add(new Cue(OutroStart, SongEnd-OutroStart, "ParticlesRain", CueKind.ActiveWindow));
            cues.Add(new Cue(OutroStart, SongEnd-OutroStart, "CityFar", CueKind.ActiveWindow));
            cues.Add(new Cue(OutroStart, SongEnd-OutroStart, "GridFloor", CueKind.GridPulse));
            cues.Add(new Cue(OutroStart, SongEnd-OutroStart, "GridCeil", CueKind.GridPulse));
            cues.Add(new Cue(OutroStart, SongEnd-OutroStart, "TorusA", CueKind.MeshSpin));
            cues.Add(new Cue(OutroStart, SongEnd-OutroStart, "TorusTop", CueKind.MeshSpin));
            cues.Add(new Cue(193.5f, Bar*2, "RingGlow", CueKind.RingExpand)); // 拍645・終端195.9

            // --- タイポ: フレーズ頭（推定）のみに大きく出す。対の翌小節がある場合は1小節で切り替え ---
            for (int i=0;i<PhraseHeadBars.Length;i++)
            {
                float dur = (i+1<PhraseHeadBars.Length && PhraseHeadBars[i+1]==PhraseHeadBars[i]+1) ? Bar : Bar*2;
                Add4(PhraseHeadBars[i]*Bar, dur, PhraseTypos[i], CueKind.TypoZoom);
            }

            if (syncOffset != 0f)
                for (int i=0;i<cues.Count;i++){ var c=cues[i]; c.Time+=syncOffset; cues[i]=c; }
            cues.Sort((a,b)=>a.Time.CompareTo(b.Time));
            return cues;
        }

        // キーフレーム数の見積り（Builderと同じ換算）
        public static int EstimateKeyframes(List<Cue> cues)
        {
            int n=0;
            foreach (var c in cues)
            {
                switch(c.Kind){
                    case CueKind.TypoZoom: n+=14; break;     // active2+scale3*2+alpha4+pos2
                    case CueKind.RingExpand: n+=12; break;
                    case CueKind.BeamSweep: n+=10; break;
                    case CueKind.Flash: n+=6; break;
                    case CueKind.ActiveWindow: n+=2; break;
                    case CueKind.HazardSlide: n+=8; break;
                    case CueKind.BeatPulse:
                        n += (int)(c.Duration/Beat)*4 + 4; break;
                    case CueKind.MeshSpin:
                        n += (int)(c.Duration/Bar)*3 + 8; break;
                    case CueKind.Shockwave: n+=16; break;
                    case CueKind.GridPulse:
                        n += (int)(c.Duration/Beat)*2 + 6; break;
                    case CueKind.CrystalFloat:
                        n += (int)(c.Duration/Beat)*3 + 8; break;
                    case CueKind.SnareGlitch: n+=10; break;
                    case CueKind.HazardBlink:
                        n += (int)(c.Duration/Beat)*2 + 2; break;
                }
            }
            return n;
        }
    }
}
