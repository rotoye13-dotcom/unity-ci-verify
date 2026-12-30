// パリピ砲 距離フェードシェーダー（軽量Unlit・Quest想定）
// カメラ〜アバター中心の距離が _RangeRadius 以上で完全透明、
// _RangeRadius-_FadeWidth 以下で不透明になる（smoothstep）。
// アバター中心ワールド座標は、オブジェクト原点＋ローカルオフセット
// _CenterOffsetLocal（生成時に要素ごとに設定）を、オブジェクトの
// 回転（スケール正規化済み）で変換して求める。アニメーションの
// スケール変化には影響されない。アバター自体のスケールが1でない場合は
// オフセットに誤差が出る（README参照）。
Shader "ParipiCannon/RangeFade"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _RangeRadius ("Range Radius (m)", Float) = 5
        _FadeWidth ("Fade Width (m)", Float) = 0.8
        _CenterOffsetLocal ("Center Offset (local)", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Lighting Off
        Fog { Mode Off }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _RangeRadius;
            float _FadeWidth;
            float4 _CenterOffsetLocal;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                float fade : TEXCOORD1;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;

                // オブジェクト回転（列を正規化してスケールを除去）
                float3x3 rot = float3x3(
                    normalize(unity_ObjectToWorld._m00_m10_m20),
                    normalize(unity_ObjectToWorld._m01_m11_m21),
                    normalize(unity_ObjectToWorld._m02_m12_m22));
                // float3x3の行列コンストラクタは行優先のため転置して列=基底にする
                rot = transpose(rot);
                float3 centerWorld = unity_ObjectToWorld._m03_m13_m23
                    + mul(rot, _CenterOffsetLocal.xyz);
                float dist = distance(_WorldSpaceCameraPos, centerWorld);
                float t = saturate((_RangeRadius - dist) / max(_FadeWidth, 0.001));
                o.fade = t * t * (3.0 - 2.0 * t);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 col = tex2D(_MainTex, i.uv) * i.color;
                col.a *= i.fade;
                return col;
            }
            ENDCG
        }
    }
    FallBack "Sprites/Default"
}
