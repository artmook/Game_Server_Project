// 피버타임 때 플레이어 캐릭터 테두리에 덧그리는 초록 림라이트 (가산 혼합).
// Pass 1: 보이는 부분에 테두리 빛.
// Pass 2: 벽·물체에 가려진 부분(ZTest Greater)에도 초록 실루엣을 그려 벽 너머로 보이게 한다(ESP).
Shader "Game/FeverRim"
{
    Properties
    {
        _RimColor ("Rim Color", Color) = (0.25, 1, 0.35, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.2
        _RimIntensity ("Rim Intensity", Range(0, 4)) = 1.8
        _PulseSpeed ("Pulse Speed", Float) = 5
        _PulseAmount ("Pulse Amount", Range(0, 1)) = 0.35
        _HiddenFill ("Hidden Fill (behind walls)", Range(0, 1)) = 0.35
        _HiddenRim ("Hidden Rim (behind walls)", Range(0, 4)) = 1.4
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        Cull Back

        CGINCLUDE
        #include "UnityCG.cginc"

        fixed4 _RimColor;
        float _RimPower;
        float _RimIntensity;
        float _PulseSpeed;
        float _PulseAmount;
        float _HiddenFill;
        float _HiddenRim;

        struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; };
        struct v2f { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 v : TEXCOORD1; };

        v2f vert (appdata i)
        {
            v2f o;
            o.pos = UnityObjectToClipPos(i.vertex);
            float3 wp = mul(unity_ObjectToWorld, i.vertex).xyz;
            o.n = UnityObjectToWorldNormal(i.normal);
            o.v = _WorldSpaceCameraPos - wp;
            return o;
        }

        float RimOf(v2f i)
        {
            float ndv = saturate(dot(normalize(i.n), normalize(i.v)));
            return pow(1.0 - ndv, _RimPower);
        }

        float Pulse()
        {
            return 1.0 - _PulseAmount * (0.5 + 0.5 * sin(_Time.y * _PulseSpeed));
        }
        ENDCG

        // 보이는 부분: 기존 림라이트
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZTest LEqual
            Offset -1, -1
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target
            {
                return fixed4(_RimColor.rgb * RimOf(i) * _RimIntensity * Pulse(), 1);
            }
            ENDCG
        }

        // 가려진 부분: 벽 너머로 보이는 초록 실루엣 (옅은 채움 + 테두리)
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }   // URP는 LightMode가 같은 패스를 하나만 그리므로 나눠 둔다
            ZTest Greater
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target
            {
                float glow = _HiddenFill + RimOf(i) * _HiddenRim;
                return fixed4(_RimColor.rgb * glow * Pulse(), 1);
            }
            ENDCG
        }
    }
}
