// CI検証ランナー（Unity 2022.3.22f1 / EditMode）
// 1. 第115弾: ダミーアバター（ロングヘア＋パーカー想定の箱メッシュ＋
//    PhysBoneスタブ）でスキャン→コライダー生成・登録→読み戻し検証。
// 2. パリピ砲v8: ダミーアバター配下に生成し、Stage/要素数を確認。
//    音源は含めない（public repo安全）。生成のみ確認する。
// 結果は verify-results/result.json と screenshot.png に出す。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using CloverTools.HairClothingPenetration;
using VerifyStubs;

public static class VerifyRunner
{
    [Serializable]
    public class Result
    {
        public string unityVersion = "";
        public string timestampUtc = "";
        // 第115弾
        public bool hairScanOk;
        public int hairMeshCount, clothMeshCount, riskSpotCount;
        public int hairPhysBoneCount, backChainCount;
        public int countermeasureCount, placementCandidateCount;
        public bool applyOk;
        public string applyError = "";
        public int createdColliderCount, registeredCount;
        public bool colliderComponentFound;
        public string verificationSummary = "";
        public int fullyRegisteredPhysBoneCount;
        public string hairVerdict = "";
        // パリピ砲
        public bool paripiBuildInvoked;
        public bool paripiStageFound;
        public int paripiChildCount;
        public string paripiError = "";
        // スクリーンショット
        public bool screenshotOk;
        public string screenshotError = "";
        public List<string> notes = new List<string>();
    }

    public static string OutputDir()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-verifyOutputPath")
                return Path.GetFullPath(args[i + 1]);
        return Path.GetFullPath("verify-results");
    }

    static GameObject Box(string name, Transform parent,
        Vector3 pos, Vector3 scale)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        var col = go.GetComponent<Collider>();
        if (col != null) UnityEngine.Object.DestroyImmediate(col);
        return go;
    }

    static GameObject BuildDummyAvatar()
    {
        var root = new GameObject("DummyAvatar");
        // 体・パーカー（服）: 背中側 -Z、フード膨らみ付き
        Box("Body", root.transform,
            new Vector3(0, 1.0f, 0), new Vector3(0.34f, 0.7f, 0.2f));
        Box("Hoodie_Parker", root.transform,
            new Vector3(0, 1.05f, -0.02f),
            new Vector3(0.42f, 0.75f, 0.3f));
        Box("Hoodie_Hood", root.transform,
            new Vector3(0, 1.42f, -0.14f),
            new Vector3(0.3f, 0.22f, 0.18f));
        Box("Skirt_Clothes", root.transform,
            new Vector3(0, 0.62f, 0), new Vector3(0.4f, 0.3f, 0.32f));
        // ロングヘア: 頭から背中へ垂れ、パーカーに食い込む配置
        var hairRoot = new GameObject("Hair_Root");
        hairRoot.transform.SetParent(root.transform, false);
        hairRoot.transform.localPosition = new Vector3(0, 1.55f, -0.05f);
        Box("Hair_LongBack", hairRoot.transform,
            new Vector3(0, -0.45f, -0.08f),
            new Vector3(0.3f, 0.95f, 0.12f));
        Box("Ponytail_Hair", hairRoot.transform,
            new Vector3(0.12f, -0.35f, -0.1f),
            new Vector3(0.12f, 0.7f, 0.1f));
        // 髪ボーン列＋PhysBoneスタブ
        Transform parent = hairRoot.transform;
        for (int i = 0; i < 5; i++)
        {
            var bone = new GameObject("HairBone_" + i);
            bone.transform.SetParent(parent, false);
            bone.transform.localPosition =
                new Vector3(0, i == 0 ? 0f : -0.16f, -0.02f);
            parent = bone.transform;
        }
        var pb = hairRoot.AddComponent<VRCPhysBone>();
        pb.rootTransform = hairRoot.transform;
        pb.radius = 0.01f;
        return root;
    }

    static bool TryScreenshot(GameObject target, string path,
        out string error)
    {
        error = "";
        try
        {
            var camGo = new GameObject("VerifyCamera");
            camGo.transform.position = new Vector3(1.6f, 1.3f, -2.2f);
            camGo.transform.LookAt(new Vector3(0, 1.0f, 0));
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.08f, 0.12f);
            var rt = new RenderTexture(960, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(960, 720, TextureFormat.RGB24,
                false);
            tex.ReadPixels(new Rect(0, 0, 960, 720), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(camGo);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(tex);
            return true;
        }
        catch (Exception e)
        {
            error = e.GetType().Name + ": " + e.Message;
            return false;
        }
    }

    public static Result RunAll()
    {
        var r = new Result
        {
            unityVersion = Application.unityVersion,
            timestampUtc = DateTime.UtcNow.ToString("o")
        };
        string outDir = OutputDir();
        Directory.CreateDirectory(outDir);
        Directory.CreateDirectory(Path.GetFullPath("verify-results"));

        // ---- 第115弾 ----
        GameObject avatar = BuildDummyAvatar();
        try
        {
            var snap = HairClothingPenetrationCollector.Scan(avatar);
            var res = snap.Result;
            r.hairScanOk = res != null;
            if (res != null)
            {
                r.hairMeshCount = res.HairMeshCount;
                r.clothMeshCount = res.ClothMeshCount;
                r.riskSpotCount = res.RiskSpots.Count;
                r.hairPhysBoneCount = res.HairPhysBoneCount;
                r.backChainCount = res.BackChainCount;
                r.countermeasureCount = res.Countermeasures.Count;
                r.hairVerdict = res.VerdictSummary;
                var selected = res.Countermeasures.FindAll(
                    c => c.HasPlacement);
                r.placementCandidateCount = selected.Count;
                if (selected.Count > 0)
                {
                    r.applyOk = HairClothingPenetrationCollector
                        .ApplyColliders(snap, selected, true,
                            out ApplyOutcome outcome,
                            out string error);
                    r.applyError = error ?? "";
                    if (outcome != null)
                    {
                        r.createdColliderCount =
                            outcome.CreatedNames.Count;
                        r.registeredCount = outcome.RegisteredCount;
                        r.colliderComponentFound =
                            outcome.ColliderComponentFound;
                        r.verificationSummary =
                            outcome.VerificationSummary ?? "";
                        r.fullyRegisteredPhysBoneCount =
                            outcome.FullyRegisteredPhysBoneCount;
                    }
                }
                else r.notes.Add("配置候補が0件でした");
            }
        }
        catch (Exception e)
        {
            r.applyError = e.GetType().Name + ": " + e.Message;
            Debug.LogException(e);
        }

        r.screenshotOk = TryScreenshot(avatar,
            Path.Combine(outDir, "screenshot.png"),
            out string shotError);
        r.screenshotError = shotError;
        if (!r.screenshotOk)
            r.notes.Add("スクリーンショット失敗（-nographics環境の可能性）: "
                + shotError);

        // ---- パリピ砲v8（音源なし・生成確認のみ） ----
        try
        {
            var builderType = Type.GetType(
                "ParipiCannon.ParipiCannonBuilder, Assembly-CSharp-Editor");
            if (builderType == null)
            {
                foreach (var asm in AppDomain.CurrentDomain
                    .GetAssemblies())
                {
                    builderType = asm.GetType(
                        "ParipiCannon.ParipiCannonBuilder");
                    if (builderType != null) break;
                }
            }
            if (builderType == null)
                r.paripiError = "ParipiCannonBuilder型が見つかりません";
            else
            {
                var window = ScriptableObject.CreateInstance(
                    builderType);
                Selection.activeGameObject = avatar;
                var build = builderType.GetMethod("Build",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (build == null)
                    r.paripiError = "Buildメソッドが見つかりません";
                else
                {
                    build.Invoke(window, null);
                    r.paripiBuildInvoked = true;
                    var stage = avatar.transform.Find(
                        "ParipiCannon/Stage");
                    r.paripiStageFound = stage != null;
                    if (stage != null)
                        r.paripiChildCount = stage.childCount;
                    else
                        r.notes.Add("Stage未生成。batchmodeで" +
                            "確認ダイアログが抑止された可能性あり");
                }
                UnityEngine.Object.DestroyImmediate(window);
            }
        }
        catch (Exception e)
        {
            var inner = e.InnerException ?? e;
            r.paripiError = inner.GetType().Name + ": " + inner.Message;
            Debug.LogException(inner);
        }

        string json = JsonUtility.ToJson(r, true);
        File.WriteAllText(Path.Combine(outDir, "result.json"), json);
        File.WriteAllText(
            Path.GetFullPath("verify-results/result.json"), json);
        Debug.Log("[VerifyRunner] " + json);
        return r;
    }

    // -executeMethod VerifyRunner.Run 用
    public static void Run()
    {
        var r = RunAll();
        bool ok = r.hairScanOk && r.applyOk;
        EditorApplication.Exit(ok ? 0 : 1);
    }
}
