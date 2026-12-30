// 髪が服を貫通するのを防ぐ支援チェッカー - collector / apply.
// SDK非依存: Renderer.bounds、Animator.GetBoneTransform、
// 型名検出（PhysBone / PhysBoneCollider系）と
// SerializedObject候補プロパティ読みだけを使う。
// 解析（Scan）は読み取り専用。書き込み（ApplyColliders）は
// 明示呼び出し＋Undo対応で、コライダー用オブジェクトの
// 追加と、明示した場合のPhysBoneコライダー一覧への
// 追加登録のみ。既存設定は変更・削除しない。
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CloverTools.HairClothingPenetration
{
    public sealed class PenetrationSnapshot
    {
        public GameObject AvatarRoot;
        public PenetrationInput Input;
        public PenetrationResult Result;
    }

    public sealed class ApplyOutcome
    {
        public List<string> CreatedNames = new List<string>();
        public int RegisteredCount;
        public bool ColliderComponentFound;
        public string ManualSteps = "";
        // 生成後にPhysBoneのコライダー一覧を読み戻した検証
        public RegistrationVerification Verification;
        public string VerificationSummary = "";
        // 髪PhysBone全てへの登録状況
        public int HairPhysBoneCount;
        public int FullyRegisteredPhysBoneCount;
    }

    public sealed class PhysBoneTuningOutcome
    {
        public int ImmobileRaisedCount;
        public int MaxAngleCappedCount;
        public int AlreadyOkCount;
        public int UnknownCount;
        public string Summary = "";
    }

    public sealed class HairBoneAngleOutcome
    {
        public int AdjustedCount;
        public List<string> AdjustedNames = new List<string>();
        public double Degrees;
        public string Summary = "";
    }

    public sealed class RadiusRaiseOutcome
    {
        public int RaisedCount;
        public int AlreadyOkCount;
        public int UnknownCount;
        public string Summary = "";
    }

    public static class HairClothingPenetrationCollector
    {
        static Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);

        // 同居テスト・通常診断用: 解析のみで何も変更しない。
        public static PenetrationSnapshot Scan(GameObject avatarRoot)
            => Scan(avatarRoot, true);

        public static PenetrationSnapshot Scan(GameObject avatarRoot,
            bool includeInactive)
            => Scan(avatarRoot, includeInactive,
                StrengthPreset.Strong,
                ColliderPlacementMode.ClothingAndBody);

        public static PenetrationSnapshot Scan(GameObject avatarRoot,
            bool includeInactive, StrengthPreset strength,
            ColliderPlacementMode placementMode)
        {
            var snap = new PenetrationSnapshot
            { AvatarRoot = avatarRoot };
            var input = new PenetrationInput
            {
                AvatarName = avatarRoot != null ? avatarRoot.name : "",
                Strength = strength,
                PlacementMode = placementMode,
                UnityVersion = Application.unityVersion
            };
            snap.Input = input;
            if (avatarRoot == null)
            {
                snap.Result = HairClothingPenetrationCore
                    .Analyze(input);
                return snap;
            }
            Transform rootT = avatarRoot.transform;
            input.AvatarRootPos = V(rootT.position);
            input.Right = V(rootT.right);
            input.Up = V(rootT.up);
            input.Forward = V(rootT.forward);

            var animator = avatarRoot
                .GetComponentInChildren<Animator>(includeInactive);
            if (animator != null && animator.isHuman)
            {
                input.HasChestBone = TryBone(animator,
                    HumanBodyBones.Chest, out Vec3 chest);
                input.ChestPos = chest;
                input.HasHeadBone = TryBone(animator,
                    HumanBodyBones.Head, out Vec3 head);
                input.HeadPos = head;
                input.HasHipsBone = TryBone(animator,
                    HumanBodyBones.Hips, out Vec3 hips);
                input.HipsPos = hips;
            }

            foreach (var renderer in avatarRoot
                .GetComponentsInChildren<Renderer>(includeInactive))
            {
                string path = PathOf(renderer.gameObject, avatarRoot);
                var kind = HairClothingPenetrationCore.GuessKind(
                    renderer.name, path);
                var mesh = new MeshInfo
                {
                    Name = renderer.name, Path = path, Kind = kind,
                    KindGuessed = true,
                    IsSkinned = renderer is SkinnedMeshRenderer
                };
                Bounds b = renderer.bounds;
                // 極端なBoundsは不明扱い（誤警告なし）
                if (b.size.x > 0.001f && b.size.y > 0.001f &&
                    b.size.z > 0.001f && b.size.x < 3f &&
                    b.size.y < 3f && b.size.z < 3f)
                {
                    mesh.HasBounds = true;
                    mesh.BoundsMin = V(b.min);
                    mesh.BoundsMax = V(b.max);
                }
                input.Meshes.Add(mesh);
            }

            foreach (var t in avatarRoot
                .GetComponentsInChildren<Transform>(includeInactive))
            {
                if (t.gameObject == avatarRoot) continue;
                string path = PathOf(t.gameObject, avatarRoot);
                if (!HairClothingPenetrationCore.IsHairName(
                        t.name, path))
                    continue;
                // メッシュ自体はボーンとして数えない
                if (t.GetComponent<Renderer>() != null) continue;
                input.HairBones.Add(new HairBoneInfo
                {
                    Name = t.name, Path = path,
                    Position = V(t.position),
                    IsTip = t.childCount == 0
                });
                if (input.HairBones.Count >= 500) break;
            }

            foreach (var c in avatarRoot
                .GetComponentsInChildren<Component>(includeInactive))
            {
                if (c == null) continue;
                string full = c.GetType().FullName ?? "";
                if (full.StartsWith("CloverTools.")) continue;
                string typeName = c.GetType().Name;
                if (typeName.Contains("PhysBoneCollider"))
                    input.ExistingColliders.Add(ReadCollider(
                        c, avatarRoot));
                else if (typeName.Contains("PhysBone"))
                    input.PhysBones.Add(ReadPhysBone(c, avatarRoot));
            }

            snap.Result = HairClothingPenetrationCore.Analyze(input);
            snap.Result.UnityVersion = Application.unityVersion;
            return snap;
        }

        static bool TryBone(Animator animator, HumanBodyBones bone,
            out Vec3 pos)
        {
            pos = new Vec3(0, 0, 0);
            try
            {
                var t = animator.GetBoneTransform(bone);
                if (t == null) return false;
                pos = V(t.position);
                return true;
            }
            catch { return false; }
        }

        static SerializedProperty FindProp(SerializedObject so,
            params string[] names)
        {
            foreach (string name in names)
            {
                var p = so.FindProperty(name);
                if (p != null) return p;
            }
            return null;
        }

        static bool ReadFloat(SerializedObject so, out double value,
            params string[] names)
        {
            value = 0;
            var p = FindProp(so, names);
            if (p == null || p.propertyType !=
                    SerializedPropertyType.Float)
                return false;
            value = p.floatValue;
            return true;
        }

        static string ObjectPath(UnityEngine.Object obj,
            GameObject avatarRoot)
        {
            if (obj is Component comp)
                return PathOf(comp.gameObject, avatarRoot);
            if (obj is GameObject go)
                return PathOf(go, avatarRoot);
            return "";
        }

        static PhysBoneInfo ReadPhysBone(Component c,
            GameObject avatarRoot)
        {
            var info = new PhysBoneInfo
            {
                Name = c.gameObject.name,
                Path = PathOf(c.gameObject, avatarRoot),
                TypeName = c.GetType().Name
            };
            try
            {
                var so = new SerializedObject(c);
                var rootProp = FindProp(so, "rootTransform",
                    "m_RootTransform", "root");
                if (rootProp != null && rootProp.propertyType ==
                        SerializedPropertyType.ObjectReference &&
                    rootProp.objectReferenceValue != null)
                    info.RootPath = ObjectPath(
                        rootProp.objectReferenceValue, avatarRoot);
                info.HasRadius = ReadFloat(so, out double radius,
                    "radius", "m_Radius");
                info.RadiusM = radius;
                info.HasStiffness = ReadFloat(so,
                    out double stiffness, "stiffness",
                    "m_Stiffness");
                info.Stiffness = stiffness;
                info.HasPull = ReadFloat(so, out double pull,
                    "pull", "m_Pull");
                info.Pull = pull;
                info.HasSpring = ReadFloat(so, out double spring,
                    "spring", "m_Spring");
                info.Spring = spring;
                info.HasGravity = ReadFloat(so, out double gravity,
                    "gravity", "m_Gravity");
                info.Gravity = gravity;
                info.HasImmobile = ReadFloat(so, out double immobile,
                    "immobile", "m_Immobile");
                info.Immobile = immobile;
                info.HasMaxAngle = ReadFloat(so, out double maxAngle,
                    "maxAngle", "m_MaxAngle");
                info.MaxAngle = maxAngle;
                var colliders = FindProp(so, "colliders",
                    "m_Colliders", "colliderList");
                if (colliders != null && colliders.isArray)
                {
                    info.ColliderCountKnown = true;
                    info.ColliderCount = colliders.arraySize;
                    for (int i = 0; i < colliders.arraySize; i++)
                    {
                        var el = colliders.GetArrayElementAtIndex(i);
                        if (el.propertyType ==
                                SerializedPropertyType
                                    .ObjectReference &&
                            el.objectReferenceValue != null)
                            info.ColliderPaths.Add(ObjectPath(
                                el.objectReferenceValue, avatarRoot));
                    }
                }
            }
            catch { /* 読めない項目は不明扱い */ }
            info.IsHairRelated =
                HairClothingPenetrationCore.IsHairName(
                    info.Name, info.Path) ||
                HairClothingPenetrationCore.IsHairName(
                    "", info.Path) ||
                (info.RootPath.Length > 0 &&
                 HairClothingPenetrationCore.IsHairName(
                     "", info.RootPath));
            return info;
        }

        static ExistingColliderInfo ReadCollider(Component c,
            GameObject avatarRoot)
        {
            var info = new ExistingColliderInfo
            {
                Name = c.gameObject.name,
                Path = PathOf(c.gameObject, avatarRoot),
                TypeName = c.GetType().Name
            };
            try
            {
                var so = new SerializedObject(c);
                info.HasRadius = ReadFloat(so, out double radius,
                    "radius", "m_Radius");
                info.RadiusM = radius;
                var shape = FindProp(so, "shapeType", "m_ShapeType",
                    "shape");
                if (shape != null && shape.propertyType ==
                        SerializedPropertyType.Enum &&
                    shape.enumValueIndex >= 0 &&
                    shape.enumValueIndex < shape.enumNames.Length)
                    info.ShapeLabel =
                        shape.enumNames[shape.enumValueIndex];
            }
            catch { /* 読めない項目は不明扱い */ }
            return info;
        }

        static string PathOf(GameObject go, GameObject avatarRoot)
        {
            var parts = new List<string>();
            for (var t = go.transform; t != null; t = t.parent)
            {
                parts.Add(t.name);
                if (avatarRoot != null && t.gameObject == avatarRoot)
                    break;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        static GameObject FindByPath(GameObject avatarRoot,
            string path)
        {
            if (avatarRoot == null || string.IsNullOrEmpty(path))
                return null;
            string[] parts = path.Split('/');
            Transform cur = avatarRoot.transform;
            int start = parts.Length > 0 &&
                parts[0] == avatarRoot.name ? 1 : 0;
            for (int i = start; i < parts.Length; i++)
            {
                Transform next = null;
                foreach (Transform child in cur)
                    if (child.name == parts[i]) { next = child; break; }
                if (next == null) return null;
                cur = next;
            }
            return cur.gameObject;
        }

        static Type FindColliderComponentType()
        {
            foreach (var asm in AppDomain.CurrentDomain
                .GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch { continue; }
                foreach (var t in types)
                {
                    if (t.Name != "VRCPhysBoneCollider") continue;
                    if (t.IsAbstract) continue;
                    if (typeof(Component).IsAssignableFrom(t))
                        return t;
                }
            }
            return null;
        }

        static void ConfigureCollider(Component comp,
            Countermeasure cm, Transform self)
        {
            try
            {
                var so = new SerializedObject(comp);
                var shape = FindProp(so, "shapeType", "m_ShapeType",
                    "shape");
                if (shape != null && shape.propertyType ==
                        SerializedPropertyType.Enum)
                {
                    string want = cm.Shape ==
                        ColliderShape.Capsule ? "Capsule" : "Sphere";
                    for (int i = 0; i < shape.enumNames.Length; i++)
                        if (shape.enumNames[i] == want)
                            shape.enumValueIndex = i;
                }
                var radius = FindProp(so, "radius", "m_Radius");
                if (radius != null && radius.propertyType ==
                        SerializedPropertyType.Float)
                    radius.floatValue = (float)cm.RadiusM;
                var height = FindProp(so, "height", "m_Height");
                if (height != null && height.propertyType ==
                        SerializedPropertyType.Float &&
                    cm.Shape == ColliderShape.Capsule)
                    height.floatValue = (float)cm.HeightM;
                var rootProp = FindProp(so, "rootTransform",
                    "m_RootTransform", "root");
                if (rootProp != null && rootProp.propertyType ==
                        SerializedPropertyType.ObjectReference)
                    rootProp.objectReferenceValue = self;
                var inside = FindProp(so, "insideBounds",
                    "m_InsideBounds");
                if (inside != null && inside.propertyType ==
                        SerializedPropertyType.Boolean)
                    inside.boolValue = false;
                var posProp = FindProp(so, "position", "m_Position");
                if (posProp != null && posProp.propertyType ==
                        SerializedPropertyType.Vector3)
                    posProp.vector3Value = Vector3.zero;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            catch { /* 設定できない項目は手動手順で案内 */ }
        }

        // 明示適用（Undo対応）。追加のみ・既存変更なし。
        // register=true の場合のみ、髪PhysBoneのコライダー
        // 一覧へ新規分を追加登録する。
        public static bool ApplyColliders(
            PenetrationSnapshot snap,
            List<Countermeasure> selected, bool register,
            out ApplyOutcome outcome, out string error)
        {
            outcome = new ApplyOutcome();
            error = "";
            if (snap == null || snap.AvatarRoot == null)
            { error = "アバタールートがありません"; return false; }
            if (selected == null || selected.Count == 0)
            { error = "生成する候補が選択されていません"; return false; }
            foreach (var cm in selected)
                if (!cm.HasPlacement)
                {
                    error = "配置候補でない対策が含まれています: " +
                        cm.Title;
                    return false;
                }

            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(
                "髪・服貫通防止支援チェッカー コライダー生成");

            string containerName = "HairClothingPenetrationColliders";
            int suffix = 1;
            while (snap.AvatarRoot.transform
                       .Find(containerName) != null)
                containerName =
                    "HairClothingPenetrationColliders_" + (++suffix);
            var container = new GameObject(containerName);
            container.transform.SetParent(
                snap.AvatarRoot.transform, false);
            Undo.RegisterCreatedObjectUndo(container,
                "髪・服貫通防止支援チェッカー コライダー生成");

            Type colliderType = FindColliderComponentType();
            outcome.ColliderComponentFound = colliderType != null;
            var createdComponents = new List<Component>();
            int index = 1;
            foreach (var cm in selected)
            {
                string safeRegion = cm.RegionLabel
                    .Replace("/", "_").Replace("\\", "_");
                var go = new GameObject("HCP_Collider_" +
                    index.ToString("00") + "_" +
                    (cm.IsClothingSide ? "Cloth_" : "Body_") +
                    safeRegion);
                go.transform.SetParent(container.transform, false);
                go.transform.position = new Vector3(
                    (float)cm.Center.X, (float)cm.Center.Y,
                    (float)cm.Center.Z);
                Undo.RegisterCreatedObjectUndo(go,
                    "髪・服貫通防止支援チェッカー コライダー生成");
                outcome.CreatedNames.Add(go.name);
                if (colliderType != null)
                {
                    var comp = go.AddComponent(colliderType);
                    ConfigureCollider(comp, cm, go.transform);
                    createdComponents.Add(comp);
                }
                index++;
            }

            if (register && createdComponents.Count > 0 &&
                snap.Result != null)
            {
                foreach (var pb in snap.Result.PhysBones)
                {
                    if (!pb.IsHairRelated) continue;
                    var host = FindByPath(snap.AvatarRoot, pb.Path);
                    if (host == null) continue;
                    foreach (var comp in host
                        .GetComponents<Component>())
                    {
                        if (comp == null) continue;
                        string tn = comp.GetType().Name;
                        if (!tn.Contains("PhysBone") ||
                            tn.Contains("Collider"))
                            continue;
                        try
                        {
                            var so = new SerializedObject(comp);
                            var colliders = FindProp(so, "colliders",
                                "m_Colliders", "colliderList");
                            if (colliders == null ||
                                !colliders.isArray)
                                continue;
                            Undo.RecordObject(comp,
                                "髪・服貫通防止支援チェッカー " +
                                "コライダー追加登録");
                            foreach (var created in createdComponents)
                            {
                                bool exists = false;
                                for (int i = 0;
                                     i < colliders.arraySize; i++)
                                {
                                    var el = colliders
                                        .GetArrayElementAtIndex(i);
                                    if (el.propertyType ==
                                            SerializedPropertyType
                                                .ObjectReference &&
                                        el.objectReferenceValue ==
                                            created)
                                        exists = true;
                                }
                                if (exists) continue;
                                colliders.InsertArrayElementAtIndex(
                                    colliders.arraySize);
                                var added = colliders
                                    .GetArrayElementAtIndex(
                                        colliders.arraySize - 1);
                                added.objectReferenceValue = created;
                                outcome.RegisteredCount++;
                            }
                            so.ApplyModifiedProperties();
                        }
                        catch { /* 登録できない場合は手動手順へ */ }
                    }
                }
            }

            // 登録読み戻し検証: 髪PhysBoneのコライダー一覧を
            // 再度読み、生成物が実際に登録されているか確認する
            var registeredNames = new List<string>();
            if (snap.Result != null)
                foreach (var pb in snap.Result.PhysBones)
                {
                    if (!pb.IsHairRelated) continue;
                    outcome.HairPhysBoneCount++;
                    var perBoneRegistered = new HashSet<string>();
                    var host = FindByPath(snap.AvatarRoot, pb.Path);
                    if (host == null) continue;
                    foreach (var comp in host
                        .GetComponents<Component>())
                    {
                        if (comp == null) continue;
                        string tn = comp.GetType().Name;
                        if (!tn.Contains("PhysBone") ||
                            tn.Contains("Collider"))
                            continue;
                        try
                        {
                            var so = new SerializedObject(comp);
                            var colliders = FindProp(so, "colliders",
                                "m_Colliders", "colliderList");
                            if (colliders == null ||
                                !colliders.isArray)
                                continue;
                            for (int i = 0;
                                 i < colliders.arraySize; i++)
                            {
                                var el = colliders
                                    .GetArrayElementAtIndex(i);
                                if (el.propertyType !=
                                        SerializedPropertyType
                                            .ObjectReference ||
                                    el.objectReferenceValue == null)
                                    continue;
                                foreach (var created in
                                    createdComponents)
                                    if (el.objectReferenceValue ==
                                            created)
                                    {
                                        perBoneRegistered.Add(
                                            created.gameObject.name);
                                        if (!registeredNames.Contains(
                                                created.gameObject.name))
                                            registeredNames.Add(
                                                created.gameObject.name);
                                    }
                            }
                        }
                        catch { /* 読めない場合は未登録扱いで案内 */ }
                    }
                    if (outcome.CreatedNames.Count > 0 &&
                        perBoneRegistered.Count >=
                            outcome.CreatedNames.Count)
                        outcome.FullyRegisteredPhysBoneCount++;
                }
            outcome.Verification =
                HairClothingPenetrationCore.VerifyRegistration(
                    outcome.CreatedNames, registeredNames);
            outcome.VerificationSummary =
                outcome.Verification.Summary +
                "／髪PhysBone " + outcome.HairPhysBoneCount +
                " 件中 " + outcome.FullyRegisteredPhysBoneCount +
                " 件に全登録";

            Undo.CollapseUndoOperations(group);
            EditorUtility.SetDirty(snap.AvatarRoot);
            if (!outcome.ColliderComponentFound ||
                (register && (!outcome.Verification.AllRegistered ||
                    outcome.FullyRegisteredPhysBoneCount <
                        outcome.HairPhysBoneCount)))
                outcome.ManualSteps =
                    HairClothingPenetrationReport
                        .BuildManualRegistrationSteps(
                            snap.Result,
                            outcome.Verification
                                .UnregisteredNames.Count > 0
                                ? outcome.Verification
                                    .UnregisteredNames
                                : outcome.CreatedNames);
            return true;
        }
        // 髪PhysBoneの半径を引き上げる（明示適用・Undo対応）。
        // 既存値を下げることはしない。読めない項目は不明扱い。
        public static bool RaisePhysBoneRadius(
            PenetrationSnapshot snap, StrengthPreset strength,
            out RadiusRaiseOutcome outcome, out string error)
        {
            outcome = new RadiusRaiseOutcome();
            error = "";
            if (snap == null || snap.AvatarRoot == null ||
                snap.Result == null)
            { error = "アバタールートがありません"; return false; }
            double target = HairClothingPenetrationCore
                .ParamsFor(strength).PhysBoneRadiusTargetM;
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(
                "髪・服貫通防止支援チェッカー 半径引き上げ");
            foreach (var pb in snap.Result.PhysBones)
            {
                if (!pb.IsHairRelated) continue;
                var host = FindByPath(snap.AvatarRoot, pb.Path);
                if (host == null) { outcome.UnknownCount++; continue; }
                bool handled = false;
                foreach (var comp in host.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    string tn = comp.GetType().Name;
                    if (!tn.Contains("PhysBone") ||
                        tn.Contains("Collider"))
                        continue;
                    try
                    {
                        var so = new SerializedObject(comp);
                        var radius = FindProp(so, "radius",
                            "m_Radius");
                        if (radius == null || radius.propertyType !=
                                SerializedPropertyType.Float)
                            continue;
                        handled = true;
                        if (radius.floatValue >= (float)target)
                        { outcome.AlreadyOkCount++; continue; }
                        Undo.RecordObject(comp,
                            "髪・服貫通防止支援チェッカー " +
                            "半径引き上げ");
                        radius.floatValue = (float)target;
                        so.ApplyModifiedProperties();
                        outcome.RaisedCount++;
                    }
                    catch { /* 読めない場合は不明扱い */ }
                }
                if (!handled) outcome.UnknownCount++;
            }
            Undo.CollapseUndoOperations(group);
            EditorUtility.SetDirty(snap.AvatarRoot);
            outcome.Summary = "半径引き上げ: 適用 " +
                outcome.RaisedCount + " 件（推奨約" +
                HairClothingPenetrationCore.Fmt(
                    target * 1000, "mm") + "）／既に推奨以上 " +
                outcome.AlreadyOkCount + " 件／不明 " +
                outcome.UnknownCount + " 件";
            return true;
        }

        // 髪PhysBoneのimmobile引き上げ＋maxAngle上限設定
        // （明示適用・Undo対応）。immobileは下げることは
        // しない。maxAngleは無制限（0）または推奨より
        // 大きい場合だけ推奨上限へ絞る。読めない項目は不明。
        public static bool ApplyPhysBoneTuning(
            PenetrationSnapshot snap, StrengthPreset strength,
            out PhysBoneTuningOutcome outcome, out string error)
        {
            outcome = new PhysBoneTuningOutcome();
            error = "";
            if (snap == null || snap.AvatarRoot == null ||
                snap.Result == null)
            { error = "アバタールートがありません"; return false; }
            var prm = HairClothingPenetrationCore
                .ParamsFor(strength);
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(
                "髪・服貫通防止支援チェッカー PhysBone調整");
            foreach (var pb in snap.Result.PhysBones)
            {
                if (!pb.IsHairRelated) continue;
                var host = FindByPath(snap.AvatarRoot, pb.Path);
                if (host == null) { outcome.UnknownCount++; continue; }
                bool handled = false;
                foreach (var comp in host.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    string tn = comp.GetType().Name;
                    if (!tn.Contains("PhysBone") ||
                        tn.Contains("Collider"))
                        continue;
                    try
                    {
                        var so = new SerializedObject(comp);
                        var immobile = FindProp(so, "immobile",
                            "m_Immobile");
                        var maxAngle = FindProp(so, "maxAngle",
                            "m_MaxAngle");
                        bool hasImmobile = immobile != null &&
                            immobile.propertyType ==
                                SerializedPropertyType.Float;
                        bool hasMaxAngle = maxAngle != null &&
                            maxAngle.propertyType ==
                                SerializedPropertyType.Float;
                        if (!hasImmobile && !hasMaxAngle) continue;
                        handled = true;
                        bool changed = false;
                        if (hasImmobile)
                        {
                            if (immobile.floatValue <
                                    (float)prm.ImmobileTarget)
                            {
                                Undo.RecordObject(comp,
                                    "髪・服貫通防止支援チェッカー " +
                                    "immobile引き上げ");
                                immobile.floatValue =
                                    (float)prm.ImmobileTarget;
                                outcome.ImmobileRaisedCount++;
                                changed = true;
                            }
                            else outcome.AlreadyOkCount++;
                        }
                        if (hasMaxAngle)
                        {
                            if (maxAngle.floatValue <= 0f ||
                                maxAngle.floatValue >
                                    (float)prm.MaxAngleTargetDeg)
                            {
                                Undo.RecordObject(comp,
                                    "髪・服貫通防止支援チェッカー " +
                                    "maxAngle上限設定");
                                maxAngle.floatValue =
                                    (float)prm.MaxAngleTargetDeg;
                                outcome.MaxAngleCappedCount++;
                                changed = true;
                            }
                            else outcome.AlreadyOkCount++;
                        }
                        if (changed) so.ApplyModifiedProperties();
                    }
                    catch { /* 読めない場合は不明扱い */ }
                }
                if (!handled) outcome.UnknownCount++;
            }
            Undo.CollapseUndoOperations(group);
            EditorUtility.SetDirty(snap.AvatarRoot);
            outcome.Summary = "PhysBone調整: immobile引き上げ " +
                outcome.ImmobileRaisedCount + " 件（推奨" +
                HairClothingPenetrationCore.Fmt(
                    prm.ImmobileTarget) + "）／maxAngle上限設定 " +
                outcome.MaxAngleCappedCount + " 件（推奨上限" +
                HairClothingPenetrationCore.Fmt(
                    prm.MaxAngleTargetDeg, "度") +
                "）／既に推奨以内 " + outcome.AlreadyOkCount +
                " 件／不明 " + outcome.UnknownCount + " 件";
            return true;
        }

        // 髪ボーン初期角度を背中側へ逃がす（明示適用・
        // Undo対応・既存角度からの相対変更）。対象は
        // 髪ボーンのうち親が髪ボーンでない根元ボーン。
        // プレビュー用に対象名一覧を先に取得できる。
        public static List<string> HairBoneAngleTargets(
            PenetrationSnapshot snap)
        {
            var names = new List<string>();
            if (snap == null || snap.Input == null) return names;
            var paths = new HashSet<string>();
            foreach (var b in snap.Input.HairBones)
                paths.Add(b.Path);
            foreach (var b in snap.Input.HairBones)
            {
                int slash = b.Path.LastIndexOf('/');
                string parent = slash > 0
                    ? b.Path.Substring(0, slash) : "";
                if (paths.Contains(parent)) continue;
                if (b.IsTip) continue;
                names.Add(b.Name + "（" + b.Path + "）");
            }
            return names;
        }

        public static bool ApplyHairBoneAngle(
            PenetrationSnapshot snap, double degrees,
            out HairBoneAngleOutcome outcome, out string error)
        {
            outcome = new HairBoneAngleOutcome
            { Degrees = degrees };
            error = "";
            if (snap == null || snap.AvatarRoot == null ||
                snap.Input == null)
            { error = "アバタールートがありません"; return false; }
            if (degrees <= 0 || degrees > 30)
            { error = "角度が範囲外です（1〜30度）"; return false; }
            var paths = new HashSet<string>();
            foreach (var b in snap.Input.HairBones)
                paths.Add(b.Path);
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(
                "髪・服貫通防止支援チェッカー 髪ボーン角度調整");
            // アバター右軸まわりに回すと髪は背中側へ逃げる
            // （正面+Z・上+Yの場合）。ワールド回転を前から
            // 掛けるため、ボーンのローカル軸に依存しない。
            Quaternion delta = Quaternion.AngleAxis(
                (float)degrees, snap.AvatarRoot.transform.right);
            foreach (var b in snap.Input.HairBones)
            {
                int slash = b.Path.LastIndexOf('/');
                string parent = slash > 0
                    ? b.Path.Substring(0, slash) : "";
                if (paths.Contains(parent)) continue;
                if (b.IsTip) continue;
                var go = FindByPath(snap.AvatarRoot, b.Path);
                if (go == null) continue;
                Undo.RecordObject(go.transform,
                    "髪・服貫通防止支援チェッカー 髪ボーン角度調整");
                go.transform.rotation =
                    delta * go.transform.rotation;
                outcome.AdjustedCount++;
                outcome.AdjustedNames.Add(b.Name);
            }
            Undo.CollapseUndoOperations(group);
            EditorUtility.SetDirty(snap.AvatarRoot);
            outcome.Summary = "髪ボーン角度調整: 根元ボーン " +
                outcome.AdjustedCount + " 件を背中側へ約" +
                HairClothingPenetrationCore.Fmt(degrees, "度") +
                "逃がしました（Undoで戻せます）";
            if (outcome.AdjustedCount == 0)
            {
                error = "対象の髪ボーン根元が見つかりませんでした";
                return false;
            }
            return true;
        }


    }
}
