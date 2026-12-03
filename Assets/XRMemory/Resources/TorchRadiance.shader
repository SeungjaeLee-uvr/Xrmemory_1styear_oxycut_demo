Shader "XRMemory/TorchRadiance"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _Gain ("Radiance", Float) = 1
        _Round ("Radial glow", Float) = 0
        _SoftDepth ("Surface intersection fade", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Color;
            float _Gain, _Round, _SoftDepth;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
            struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float4 screen:TEXCOORD1; };
            v2f vert(appdata v) { v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.screen=ComputeScreenPos(o.pos); COMPUTE_EYEDEPTH(o.screen.z); return o; }
            float hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            float noise(float2 p)
            {
                float2 i=floor(p), f=frac(p); f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
            }
            float4 frag(v2f i):SV_Target
            {
                float2 uv=saturate(i.uv);
                float y=uv.y, x=uv.x*2-1;
                float n=noise(float2(x*5,y*9-_Time.y*7));
                float bend=sin(y*12-_Time.y*19)*0.10*y;
                float width=lerp(0.62,0.05,pow(y,0.75));
                // pow(negative, 2) is undefined on some GPU backends: it produced black seams.
                float distance=(x+bend)/(width+0.09*n);
                float body=exp(-distance*distance*2.6);
                float fade=smoothstep(0,0.06,y)*(1-smoothstep(0.65,1,y));
                float radial=exp(-dot(float2(x,(y-0.5)*2),float2(x,(y-0.5)*2))*5);
                radial*=1-smoothstep(0.7,1,length(float2(x,(y-0.5)*2)));
                float edge=smoothstep(0,0.12,uv.x)*(1-smoothstep(0.88,1,uv.x));
                edge*=smoothstep(0,0.04,y)*(1-smoothstep(0.94,1,y));
                float alpha=saturate(lerp(body*fade,radial,_Round)*(0.72+0.28*n)*_Color.a*edge);
                if(_SoftDepth>0)
                {
                    float surface=LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_PROJ(_CameraDepthTexture,UNITY_PROJ_COORD(i.screen)));
                    alpha*=saturate((surface-i.screen.z)/_SoftDepth);
                }
                clip(alpha-0.001);
                float3 col=_Color.rgb;
                return float4(col*_Gain,alpha);
            }
            ENDCG
        }
    }
}
