// パリピ砲 v4 発光シェーダー（加算合成・軽量Unlit・Quest想定）
// グロー増幅＋フレネル風リム＋走査線＋グリッチRGBずれ＋色収差＋微細グレイン。
// 距離フェード（半径5m）は RangeFade と同式で内蔵し両立させる。
// テクスチャ側にも粒状感・傷等の物理質感を焼き込む前提で、ここでは
// 均一なベタ発光にならないようノイズで発光ムラを付ける。
Shader "ParipiCannon/Glow"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Intensity ("Glow Intensity", Float) = 1.6
        _RimStrength ("Rim Strength", Float) = 0.8
        _ScanlineStrength ("Scanline Strength", Float) = 0.18
        _GlitchStrength ("Glitch Strength", Float) = 0.012
        _Chroma ("Chromatic Offset", Float) = 0.004
        _GrainStrength ("Grain Strength", Float) = 0.08
        _RangeRadius ("Range Radius (m)", Float) = 5
        _FadeWidth ("Fade Width (m)", Float) = 0.8
        _CenterOffsetLocal ("Center Offset (local)", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One One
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
            float _Intensity, _RimStrength, _ScanlineStrength;
            float _GlitchStrength, _Chroma, _GrainStrength;
            float _RangeRadius, _FadeWidth;
            float4 _CenterOffsetLocal;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                float fade : TEXCOORD1;
                float rim : TEXCOORD2;
                float3 worldPos : TEXCOORD3;
            };

            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * _Color;
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldPos = worldPos;
                // フレネル風リム（法線と視線の角度）。スプライトは法線が一様なため
                // ほぼ定数になるが、立体メッシュ（トーラス/結晶）で輪郭が光る。
                float3 n = UnityObjectToWorldNormal(v.normal);
                float3 viewDir = normalize(_WorldSpaceCameraPos - worldPos);
                o.rim = pow(1.0 - abs(dot(n, viewDir)), 3.0);
                // 距離フェード（RangeFadeと同式）
                float3x3 rot = float3x3(
                    normalize(unity_ObjectToWorld._m00_m10_m20),
                    normalize(unity_ObjectToWorld._m01_m11_m21),
                    normalize(unity_ObjectToWorld._m02_m12_m22));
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
                // グリッチ: 時間ステップで帯ごとに水平ずらし（間欠的）
                float band = floor(i.uv.y * 24.0);
                float g = hash(float2(band, floor(_Time.y * 14.0)));
                float shift = (g > 0.86) ? (g - 0.86) * _GlitchStrength * 8.0 : 0.0;
                float2 uv = i.uv + float2(shift, 0);
                // 色収差: RGBを水平にずらしてサンプル
                fixed4 cr = tex2D(_MainTex, uv + float2(_Chroma, 0));
                fixed4 cg = tex2D(_MainTex, uv);
                fixed4 cb = tex2D(_MainTex, uv - float2(_Chroma, 0));
                fixed3 tex = fixed3(cr.r, cg.g, cb.b);
                float alpha = cg.a;
                // 走査線（LED/CRT風）。UV基準なのでタイポ面で効く
                float scan = 1.0 - _ScanlineStrength *
                    (0.5 + 0.5 * sin(i.uv.y * 620.0));
                // 微細グレイン＋発光ムラ（均一発光の回避）
                float grain = 1.0 + _GrainStrength *
                    (hash(floor(i.worldPos.xy * 340.0) + floor(_Time.y * 24.0)) - 0.5) * 2.0;
                float mottle = 0.88 + 0.24 * hash(floor(i.uv * 90.0));
                fixed3 col = tex * i.color.rgb * _Intensity * scan * grain * mottle;
                col += i.color.rgb * i.rim * _RimStrength * alpha;
                // 加算合成: アルファで発光量を制御（距離フェード込み）
                col *= alpha * i.color.a * i.fade;
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    FallBack "Sprites/Default"
}
