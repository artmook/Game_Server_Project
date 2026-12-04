// 술래 공격 휘두르기 궤적. SwingSlash.cs가 _Progress(0~1)를 넘긴다.
Shader "Game/SwingSlash"
{
    Properties
    {
        _Color ("Edge Color", Color) = (1, 0.86, 0.55, 1)
        _CoreColor ("Core Color", Color) = (1, 1, 1, 1)
        _Progress ("Progress", Range(0, 1)) = 0.5
        _Trail ("Trail Length", Range(0.1, 1.5)) = 0.85
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _CoreColor;
            float _Progress;
            float _Trail;

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float p = _Progress;
                float eased = 1.0 - (1.0 - p) * (1.0 - p);      // 빠르게 시작해 느려진다
                float head = eased * (1.0 + _Trail);
                float d = head - i.uv.x;                         // 앞머리 뒤로 얼마나 떨어졌나
                float trail = saturate(1.0 - d / _Trail) * smoothstep(0.0, 0.04, d);

                // 앞머리 쪽은 두껍고 꼬리로 갈수록 바깥 가장자리만 남는 초승달 모양
                float r = i.uv.y;
                float thick = lerp(0.4, 1.0, trail);
                float band = smoothstep(1.0 - thick, 1.0 - thick + 0.25, r) * (1.0 - smoothstep(0.93, 1.0, r));
                float core = smoothstep(0.72, 0.92, r) * trail;

                fixed3 col = lerp(_Color.rgb, _CoreColor.rgb, core);
                float a = band * trail * (1.0 - p * p * 0.6) * _Color.a;
                return fixed4(col, saturate(a * 1.8));
            }
            ENDCG
        }
    }
}
