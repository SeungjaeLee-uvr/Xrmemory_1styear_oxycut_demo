Shader "XRMemory/TorchVolume"
{
    Properties
    {
        _Color ("Flame color",Color)=(1,0.3,0.03,0.7)
        _Gain ("Intensity",Float)=1
        _Phase ("Phase",Float)=0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Back
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            float _Gain, _Phase;
            struct appdata { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
            struct v2f { float4 pos:SV_POSITION; float3 normal:TEXCOORD0; float3 world:TEXCOORD1; float2 uv:TEXCOORD2; };
            v2f vert(appdata v)
            {
                v2f o;
                float t=saturate(-v.vertex.y);
                // Bend only the tip. The nozzle end stays attached in world space.
                v.vertex.x+=sin(t*8-_Time.y*19+_Phase)*t*t*0.045;
                v.vertex.z+=cos(t*11-_Time.y*23+_Phase)*t*t*0.035;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal); o.uv=v.uv;
                return o;
            }
            float4 frag(v2f i):SV_Target
            {
                float facing=saturate(abs(dot(normalize(i.normal),normalize(_WorldSpaceCameraPos-i.world))));
                float y=saturate(i.uv.y);
                float fade=smoothstep(0,0.05,y)*(1-smoothstep(0.65,1,y));
                float pulse=0.85+0.15*sin(y*24-_Time.y*30+_Phase);
                float alpha=_Color.a*pow(facing,1.4)*fade*pulse;
                return float4(_Color.rgb*_Gain,alpha);
            }
            ENDCG
        }
    }
}
