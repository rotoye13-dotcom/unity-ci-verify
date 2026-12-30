// CI検証専用スタブ。本物のVRChat SDKではない。
// 型名・候補プロパティ名で検出する第115弾の
// 生成・登録・読み戻しロジックを、SDKなしで検証するために置く。
// 実SDKでのプロパティ名照合は別途必要。
using System.Collections.Generic;
using UnityEngine;

namespace VerifyStubs
{
    public class VRCPhysBone : MonoBehaviour
    {
        public Transform rootTransform;
        public float radius = 0.01f;
        public float pull = 0.2f;
        public float spring = 0.2f;
        public float stiffness = 0.2f;
        public float gravity = 0f;
        public float immobile = 0f;
        public float maxAngle = 0f;
        public List<Component> colliders = new List<Component>();
    }

    public class VRCPhysBoneCollider : MonoBehaviour
    {
        public enum ShapeType { Sphere = 0, Capsule = 1, Plane = 2 }
        public ShapeType shapeType = ShapeType.Sphere;
        public float radius = 0.05f;
        public float height = 0.1f;
        public Transform rootTransform;
        public bool insideBounds = false;
        public Vector3 position = Vector3.zero;
    }
}
