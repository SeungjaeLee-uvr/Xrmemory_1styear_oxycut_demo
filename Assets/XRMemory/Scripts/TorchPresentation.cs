using UnityEngine;

namespace XRMemory
{
    // World-space flame volumes: no camera-facing flame sheets or visible oxygen clouds.
    public sealed class TorchPresentation : System.IDisposable
    {
        readonly Transform root, pilot, pilotCore, jet, pool;
        readonly Transform[] preheat = new Transform[6], cores = new Transform[6];
        readonly Transform[] cuttingFlare = new Transform[6];
        readonly System.Collections.Generic.List<Material> materials = new System.Collections.Generic.List<Material>();
        readonly Mesh flameMesh, glowMesh;
        readonly Light light;
        readonly Material jetMat, poolMat;
        float time;

        public TorchPresentation(Transform parent)
        {
            root = new GameObject("FX_TorchFlame").transform; root.SetParent(parent, false);
            flameMesh = BuildFlame();
            glowMesh = new Mesh { name = "Surface heat glow" };
            glowMesh.vertices = new[] { new Vector3(-0.5f,0,-0.5f), new Vector3(0.5f,0,-0.5f), new Vector3(-0.5f,0,0.5f), new Vector3(0.5f,0,0.5f) };
            glowMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            glowMesh.triangles = new[] { 0,2,1,1,2,3 }; glowMesh.RecalculateBounds();
            var volumeShader = Resources.Load<Shader>("TorchVolume");
            pilot = Make("Flame_Pilot_3D",flameMesh,volumeShader,new Color(1,0.20f,0.025f,0.8f));
            pilotCore = Make("Flame_PilotCore_3D",flameMesh,volumeShader,new Color(1,0.65f,0.17f,0.75f));
            // Ring of preheat ports around the central cutting-oxygen bore.
            for(int i=0;i<6;i++)
            {
                preheat[i]=Make("Preheat_Envelope_"+i,flameMesh,volumeShader,new Color(0.25f,0.45f,1,0.42f));
                cores[i]=Make("Preheat_Cone_"+i,flameMesh,volumeShader,new Color(0.48f,0.82f,1,0.85f));
                cuttingFlare[i]=Make("Cutting_OuterFlare_"+i,flameMesh,volumeShader,new Color(1f,0.19f,0.025f,0.48f));
            }
            jet=Make("Jet_CuttingO2",flameMesh,volumeShader,new Color(0.65f,0.8f,1,0.13f));
            jetMat=jet.GetComponent<Renderer>().sharedMaterial;
            pool=Make("Flame_SurfaceGlow",glowMesh,Resources.Load<Shader>("TorchRadiance"),new Color(1,0.17f,0.015f,0.55f));
            poolMat=pool.GetComponent<Renderer>().sharedMaterial; poolMat.SetFloat("_Round",1);
            var lamp=new GameObject("Torch_LocalLight"); lamp.transform.SetParent(root,false);
            light=lamp.AddComponent<Light>(); light.type=LightType.Point; light.range=0.32f; light.shadows=LightShadows.None;
        }

        static Mesh BuildFlame()
        {
            const int rings=16, sides=32;
            var vertices=new Vector3[(rings+1)*(sides+1)]; var uv=new Vector2[vertices.Length];
            var triangles=new int[rings*sides*6]; int t=0;
            for(int y=0;y<=rings;y++)
            {
                float h=y/(float)rings;
                float radius=(0.38f+0.22f*Mathf.Sin(h*Mathf.PI))*Mathf.Pow(1-h,0.72f);
                for(int s=0;s<=sides;s++)
                {
                    int k=y*(sides+1)+s; float a=s*2*Mathf.PI/sides;
                    vertices[k]=new Vector3(Mathf.Cos(a)*radius,-h,Mathf.Sin(a)*radius); uv[k]=new Vector2(s/(float)sides,h);
                    if(y==rings||s==sides) continue;
                    int b=k+sides+1;
                    triangles[t++]=k; triangles[t++]=k+1; triangles[t++]=b;
                    triangles[t++]=k+1; triangles[t++]=b+1; triangles[t++]=b;
                }
            }
            var mesh=new Mesh { name="Tapered 3D flame" }; mesh.vertices=vertices; mesh.uv=uv; mesh.triangles=triangles;
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }

        Transform Make(string name,Mesh mesh,Shader shader,Color color)
        {
            var go=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer)); go.transform.SetParent(root,false);
            go.GetComponent<MeshFilter>().sharedMesh=mesh;
            var mat=new Material(shader) { name=name+" (runtime)" }; mat.SetColor("_Color",color);
            if(mat.HasProperty("_Phase")) mat.SetFloat("_Phase",materials.Count*1.72f);
            materials.Add(mat);
            var renderer=go.GetComponent<MeshRenderer>(); renderer.sharedMaterial=mat;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows=false;
            go.SetActive(false); return go.transform;
        }

        void Volume(Transform part,Vector3 tip,float length,float diameter,bool on)
        {
            part.gameObject.SetActive(on);
            if(!on) return;
            part.position=tip; part.rotation=Quaternion.identity;
            part.localScale=new Vector3(diameter,length,diameter);
        }

        public void Tick(Vector3 tip,float plateTop,bool pilotOn,bool preheatOn,bool jetOn,bool jetThrough,float scale,float brightness,float oxygenVisibility)
        {
            time+=Time.deltaTime;
            // Scale increases a real radial volume, never a wide horizontal billboard.
            float size=1.45f*Mathf.Sqrt(Mathf.Clamp(scale,0.5f,4f));
            float gap=Mathf.Max(0.002f,tip.y-plateTop);
            float flicker=1+0.035f*Mathf.Sin(time*31)+0.025f*Mathf.Sin(time*57);
            // Cinematic envelope overlaps only the end of the nozzle, retaining plate contact.
            // This is a readability exaggeration, not a change to torch height or machine timing.
            float envelopeLift=(pilotOn ? 0.017f:0.008f)*size;
            float pilotLength=Mathf.Min(gap*0.96f,0.045f*size)*flicker+envelopeLift;
            float pilotWidth=Mathf.Min(0.035f*size,pilotLength*1.05f);
            Volume(pilot,tip+Vector3.up*envelopeLift,pilotLength,pilotWidth,pilotOn);
            Volume(pilotCore,tip,pilotLength*0.55f,pilotWidth*0.48f,pilotOn);
            float portRadius=0.0038f*size;
            for(int i=0;i<6;i++)
            {
                float a=i*Mathf.PI/3;
                var origin=tip+new Vector3(Mathf.Cos(a)*portRadius,0,Mathf.Sin(a)*portRadius);
                float length=Mathf.Min(gap*0.97f,0.028f*size);
                Volume(preheat[i],origin+Vector3.up*(envelopeLift*0.65f),length+envelopeLift*0.65f,0.009f*size,preheatOn);
                Volume(cores[i],origin,length*0.75f,0.004f*size,preheatOn);
                // Cinematic stage envelopes: ignition plume, preheat crown, persistent cutting flare.
                float flarePulse=1f+0.12f*Mathf.Sin(time*21f+i*1.7f);
                float radius=(pilotOn ? 0.006f:0.009f)*size;
                float height=(jetOn ? 0.027f:preheatOn ? 0.024f:0.022f)*size*flarePulse;
                float baseY=pilotOn ? tip.y-Mathf.Min(gap*0.85f,0.035f*size):plateTop;
                var flareTop=new Vector3(tip.x+Mathf.Cos(a)*radius,baseY+height,tip.z+Mathf.Sin(a)*radius);
                Volume(cuttingFlare[i],flareTop,height,(pilotOn ? 0.015f:0.023f)*size*flarePulse,pilotOn||preheatOn||jetOn);
                cuttingFlare[i].GetComponent<Renderer>().sharedMaterial.SetColor("_Color",
                    jetOn ? new Color(1f,0.19f,0.025f,0.48f) : preheatOn ? new Color(1f,0.28f,0.045f,0.38f) : new Color(1f,0.12f,0.015f,0.32f));
            }
            // The gas is transparent: only a narrow, faint axial highlight indicates the cutting jet.
            Volume(jet,tip,gap+(jetThrough ? 0.065f*size:0),0.0035f*size,jetOn && oxygenVisibility>0);
            jetMat.SetColor("_Color",new Color(0.65f,0.8f,1,0.13f*Mathf.Clamp(oxygenVisibility,0,2)));
            bool contact=(preheatOn||jetOn)&&gap<0.06f;
            pool.gameObject.SetActive(contact);
            if(contact)
            {
                float diameter=(jetOn ? 0.10f:0.085f)*size*flicker;
                pool.position=new Vector3(tip.x,plateTop+0.0015f,tip.z); pool.rotation=Quaternion.identity;
                pool.localScale=new Vector3(diameter,1,diameter);
            }
            foreach(var mat in materials) mat.SetFloat("_Gain",Mathf.Clamp(brightness,0.2f,4f));
            poolMat.SetFloat("_Gain",Mathf.Clamp(brightness,0.2f,4f)*(jetOn ? 1.15f:1f));
            light.transform.position=tip+Vector3.up*0.015f;
            light.color=pilotOn ? new Color(1,0.32f,0.055f):new Color(1,0.45f,0.15f);
            light.range=jetOn ? 0.48f:0.42f;
            light.intensity=(pilotOn||preheatOn||jetOn) ? (jetOn ? 1.7f:preheatOn ? 1.5f:1.3f)*brightness*flicker:0;
        }

        public void Dispose()
        {
            foreach(var mat in materials) if(mat) Object.Destroy(mat);
            if(flameMesh) Object.Destroy(flameMesh); if(glowMesh) Object.Destroy(glowMesh);
            if(root) Object.Destroy(root.gameObject);
        }
    }
    // Four seamless, deterministic synthesized layers; no audio-thread allocations or downloads.
    public sealed class TorchWorkAudio : System.IDisposable
    {
        readonly AudioSource[] sources = new AudioSource[4];
        readonly AudioClip[] clips = new AudioClip[4];
        public TorchWorkAudio(Transform parent)
        {
            string[] names = { "Pilot", "Preheat", "Oxygen", "CutCrackle" };
            for (int j=0;j<4;j++)
            {
                clips[j] = MakeLoop(names[j],j);
                var go = new GameObject("Audio_"+names[j]); go.transform.SetParent(parent,false);
                var src = go.AddComponent<AudioSource>(); sources[j] = src;
                src.playOnAwake=false; src.loop=true; src.spatialBlend=0; src.volume=0;
                src.clip=clips[j]; // 2D mix maintains consistent recording level across camera cuts.
            }
        }
        static AudioClip MakeLoop(string name, int kind)
        {
            const int sr=24000, n=sr*4, overlap=2400;
            var raw=new float[n+overlap]; var random=new System.Random(130+kind);
            float low=0, rumble=0;
            for(int i=0;i<raw.Length;i++)
            {
                float white=(float)random.NextDouble()*2-1;
                low+=(white-low)*(kind==0 ? 0.08f : 0.32f);
                rumble+=(white-rumble)*0.012f;
                float t=(float)i/sr;
                float envelope=0.8f+0.12f*Mathf.Sin(t*2*Mathf.PI*3)+0.08f*Mathf.Sin(t*2*Mathf.PI*11);
                float v=kind==0 ? low*0.9f : kind==1 ? low*0.9f+rumble*1.5f : kind==2 ? (white-low)*0.45f+low*0.45f : low*0.3f+(random.NextDouble()>0.997 ? white*1.5f : 0);
                raw[i]=Mathf.Clamp(v*envelope,-0.8f,0.8f);
            }
            var data=new float[n];
            for(int i=0;i<n;i++) data[i]=i<overlap ? Mathf.Lerp(raw[n+i],raw[i],(float)i/overlap) : raw[i];
            var clip=AudioClip.Create("Torch_"+name,n,1,sr,false); clip.SetData(data,0); return clip;
        }
        public void Tick(bool flame, bool preheat, bool oxygen, bool piercing, bool cutting, float volume)
        {
            for(int i=0;i<4;i++)
            {
                float target=i==0 ? (flame&&!preheat ? 0.26f:0) : i==1 ? (flame&&preheat ? 0.38f:0) : i==2 ? (oxygen ? 0.38f:0) : (oxygen&&(piercing||cutting) ? (piercing ? 0.30f:0.18f):0);
                var src=sources[i]; target*=Mathf.Clamp01(volume);
                src.volume=Mathf.MoveTowards(src.volume,target,Time.deltaTime*1.8f);
                if(src.volume>0.001f && !src.isPlaying) src.Play();
                else if(src.volume<=0.001f && src.isPlaying) src.Stop();
            }
        }
        public void Silence() { foreach(var src in sources) if(src) { src.Stop(); src.volume=0; } }
        public void Dispose()
        {
            Silence();
            foreach(var src in sources) if(src) Object.Destroy(src.gameObject);
            foreach(var clip in clips) if(clip) Object.Destroy(clip);
        }
    }
}
