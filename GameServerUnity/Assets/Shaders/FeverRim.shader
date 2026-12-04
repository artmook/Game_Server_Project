// 피버타임 때 플레이어 캐릭터 테두리에 덧그리는 초록 림라이트 (가산 혼합).
Shader "Game/FeverRim"
{
    Properties
    {
        _RimColor ("Rim Color", Color) = (0.25, 1, 0.35, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.2
        _RimIntensity ("Rim Intensity", Range(0, 4)) = 1.8
        _PulseSpeed ("Pulse Speed", Float) = 5
        _PulseAmount ("Pulse Amount", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend One One
        ZWrite Off
        ZTest LEqual
        Cull Back
        Offset -1, -1

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _RimColor;
            float _RimPower;
            float _RimIntensity;
            float _PulseSpeed;
            float _PulseAmount;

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

            fixed4 frag (v2f i) : SV_Target
            {
                float ndv = saturate(dot(normalize(i.n), normalize(i.v)));
                float rim = pow(1.0 - ndv, _RimPower);
                float pulse = 1.0 - _PulseAmount * (0.5 + 0.5 * sin(_Time.y * _PulseSpeed));
                return fixed4(_RimColor.rgb * rim * _RimIntensity * pulse, 1);
            }
            ENDCG
        }
    }
}
