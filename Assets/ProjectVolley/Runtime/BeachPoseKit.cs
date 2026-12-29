using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // Same skeleton, fingers and contact envelopes as the indoor athlete.
        // Build beach clothing directly on the rig so it needs no attachment
        // objects, and the ordinary replay can use the same transforms.
        internal AthleteView(Transform parent, Shader litShader, int beachId)
        {
            shader = Resources.Load<Shader>("Volley/Ink") ?? litShader;
            bool home = beachId<2;
            int number=1+(beachId&1);
            int vest=home ? 0x087CBE : 0xEE483B;
            int accent=home ? 0x29E3DF : 0xFFB442;
            int hem=home ? 0x102F57 : 0x721D49;
            root=new GameObject((home ? "Lagoon " : "Sunset ")+number).transform;
            root.SetParent(parent,false);
            hips=Part("Shorts");
            BuildShorts();
            trunk=Part("Beach jersey");
            BeachSinglet(number,vest,accent,hem);
            neckBone=Part("Neck");
            Form(Skin,R(-.27f,.077f,.077f),R(.12f,.072f,.072f),R(.54f,.059f,.059f),
                R(.87f,.059f,.059f),R(1.31f,.066f,.066f));
            head=Part("Head");
            BuildHead();
            for(int i=0;i<2;i++)
            {
                var limb=limbs[i];
                int side=i*2-1;
                limb.thigh=Part("Thigh");
                BeachShorts(side,vest,accent);
                limb.calf=Part("Calf");
                Form(Skin,R(-.14f,.038f,.053f),R(-.074f,.061f,.069f),
                    R(-.01f,.064f,.071f),R(.08f,.059f,.063f),R(.18f,.057f,.06f),
                    R(.31f,.063f,.066f,-.006f),R(.41f,.061f,.066f,-.009f),
                    R(.52f,.054f,.061f,-.008f),R(.69f,.04f,.046f,-.002f),
                    R(.86f,.031f,.035f),R(.955f,.034f,.035f),R(1.065f,.031f,.035f));
                limb.shoe=Part("Bare foot");
                BeachFoot(side);
                string name=side<0?"Left ":"Right ";
                limb.shoulder=Part(name+"shoulder");
                Oval(Skin,-side*.022f,-.001f,0,.098f,.077f,.079f,-side*9);
                limb.upper=Part(name+"upper arm");
                Form(Skin,R(-.164f,.041f,.045f),R(-.074f,.067f,.067f),
                    R(.03f,.075f,.071f),R(.14f,.073f,.07f),R(.24f,.068f,.066f),
                    R(.34f,.061f,.06f),R(.48f,.055f,.054f));
                Flush();
                limb.fore=new GameObject(name+"forearm").transform;
                limb.fore.SetParent(root,false);
                BuildArmSkin(limb,side);
                limb.grip=new HandRig(this,side);
                limb.hand=limb.grip.Palm;
            }
            Flush();
            headRenderer=head.GetComponent<SkinnedMeshRenderer>();
            neckRenderer=neckBone.GetComponent<MeshRenderer>();
            // Each athlete owns its material cache, including the face mesh.
            // Only tint the hair's independent shadow/highlight swatches.
            void Tint(int rgb,int replacement)
            {
                if (colours.TryGetValue(rgb,out var m))
                    m.SetColor("_BaseColor",new Color32((byte)(replacement>>16),
                        (byte)(replacement>>8),(byte)replacement,255));
            }
            if (beachId!=0)
            {
                Tint(PortraitHair,beachId==1 ? 0x633542 : beachId==2 ? 0x372442 : 0x935631);
                Tint(PortraitBlue,beachId==1 ? 0xA65247 : beachId==2 ? 0x553965 : 0xD18A48);
                Tint(Trim|PortraitTip,beachId==1 ? 0xDB895A : beachId==2 ? 0x95609D : 0xFFE595);
                Tint(PortraitGlint,beachId==1 ? 0xFFD38F : beachId==2 ? 0xEFA2DE : 0xFFF4BC);
            }
            Pose(Vector3.zero,0,Vector3.zero,true,0,0,0,false);
        }

        private void BeachSinglet(int number,int baseColor,int stripe,int border)
        {
            var vest=new[]{
                R(.041f,.151f,.118f),R(.061f,.175f,.134f),R(.088f,.18f,.136f),
                R(.115f,.174f,.132f),R(.18f,.169f,.124f),R(.214f,.168f,.122f),
                R(.3f,.181f,.128f),R(.36f,.19f,.137f,.005f),R(.42f,.205f,.141f,.005f),
                R(.48f,.209f,.133f),R(.516f,.196f,.115f),R(.541f,.151f,.092f),
                R(.553f,.103f,.084f),R(.564f,.064f,.065f)
            };
            Vector3 Cloth(float y,float angle,float lift=0)
            {
                float fold=(1-Mathf.SmoothStep(0,1,(y-.08f)/.154f))*
                    (.0038f*Mathf.Sin(9*angle+y*22)+.0022f*Mathf.Cos(4*angle-y*48));
                return Wrap(Section(vest,y),angle,lift+fold);
            }
            Vector3 Full(float u,float y,float lift=0) => Cloth(y,Mathf.PI*(2*u-1),lift);
            Surface(baseColor,64,42,(u,v)=>Full(u,.041f+.523f*v));
            Surface(Trim|border,64,2,(u,v)=>Full(u,.059f+.017f*v,.002f));
            Surface(Trim|stripe,64,2,(u,v)=>Full(u,.077f+.007f*v,.0025f));
            float CollarHeight(float u) => .531f-.059f*Mathf.Pow(Mathf.Max(0,Mathf.Cos((u-.5f)*Mathf.PI*2)),9);
            Surface(Trim|Arctic,72,7,(u,v)=>Full(u,Mathf.Lerp(CollarHeight(u)-.01f,.56f,v),.002f));
            Surface(Trim|border,72,7,(u,v)=>Full(u,Mathf.Lerp(CollarHeight(u)-.004f,.562f,v),.0035f));
            Surface(Trim|Skin,72,7,(u,v)=>Full(u,Mathf.Lerp(CollarHeight(u)+.009f,.564f,v),.005f));
            // The neck is shadow-only for the player's eye camera. Join
            // the trapezius across the open top of the singlet as well,
            // so a downward look cannot see the back of the jersey.
            Surface(Trim|Skin,72,9,(u,v)=>{
                var rim=Full(u,.564f,.005f);
                var top=Vector3.Lerp(rim,Vector3.up*.589f,v);
                top.y+=.008f*Mathf.Sin(Mathf.PI*v);
                return top;
            });
            for (int f=0;f<2;f++)
            {
                float centre=f*Mathf.PI;
                for (int side=-1;side<=1;side+=2)
                {
                    void Inset(int color,float offset,float width,float height,float low,float lift)
                    {
                        Surface(Trim|color,10,24,(u,v)=>{
                            float curve=v*v;
                            return Cloth(low+height*v,centre+side*(offset+curve*.4f+u*width*(1-.36f*v)),lift);
                        },side<0);
                    }
                    Inset(border,.62f,1.18f,.321f,.082f,.002f);
                    Inset(stripe,.57f,.233f,.285f,.082f,.004f);
                    Inset(Arctic,.839f,.047f,.25f,.082f,.005f);
                    Surface(Trim|stripe,10,10,(u,v)=>Cloth(.376f+.169f*v,
                        centre+side*(1.043f-.381f*v+.20f*u),.0036f),side<0);
                    Surface(Trim|Arctic,6,10,(u,v)=>Cloth(.379f+.164f*v,
                        centre+side*(1.014f-.381f*v+.044f*u),.005f),side<0);
                }
                float height=f==0?.179f:.219f;
                float bottom=f==0?.24f:.191f;
                void Print(int color,float dx,float dy,float lift)
                {
                    void Band(float x0,float x1,float y0,float y1,float slant=0)
                    {
                        Surface(Transfer|color,8,12,(u,v)=>{
                            float t=Mathf.Lerp(y0,y1,v);
                            float x=(Mathf.Lerp(x0,x1,u)+slant*v+.062f*(t-.5f))*height+dx;
                            float y=bottom+height*t+dy;
                            return Cloth(y,centre-Mathf.Asin(x/Section(vest,y).y),lift);
                        },true);
                    }
                    if (number==1)
                    {
                        Band(-.082f,.139f,0,1);
                        Band(-.264f,-.079f,.708f,.887f,.178f);
                        Band(-.235f,.271f,0,.161f);
                    }
                    else
                    {
                        Band(-.288f,.289f,.818f,1);
                        Band(.09f,.289f,.56f,.821f);
                        Band(-.29f,-.067f,.175f,.566f,.366f);
                        Band(-.29f,.296f,0,.178f);
                    }
                }
                Print(border,.007f,-.008f,.004f);
                Print(Arctic,0,0,.006f);
                // Three diagonal accents above the number.
                for (int j=0;j<3;j++)
                {
                    float off=f==0?.09f:0;
                    Surface(Transfer|(j==1 ? stripe : Arctic),5,2,(u,v)=>
                        Cloth(.442f+.015f*v+.012f*u,centre+(off+.018f*j+.014f*u)*5,.007f));
                }
            }
        }

        private void BeachShorts(int side,int baseColor,int accent)
        {
            Form(Skin,R(.30f,.088f,.099f),R(.46f,.091f,.096f),R(.56f,.086f,.094f),
                R(.68f,.079f,.088f),R(.8f,.066f,.074f),R(.9f,.064f,.069f),
                R(1.02f,.062f,.064f),R(1.1f,.037f,.044f));
            var shortLeg=new[]{R(-.10f,.084f,.105f),R(.018f,.103f,.118f),R(.17f,.111f,.123f),
                R(.28f,.105f,.119f),R(.36f,.101f,.112f),R(.44f,.105f,.114f),
                R(.516f,.106f,.117f),R(.527f,.1f,.103f)};
            Vector3 Leg(float a,float y,float lift) => Wrap(Section(shortLeg,y),a,lift);
            Form(Midnight,shortLeg);
            Surface(Trim|baseColor,40,3,(u,v)=>Leg(u*2*Mathf.PI,.434f+.084f*v,.002f));
            Surface(Trim|Arctic,40,2,(u,v)=>Leg(u*2*Mathf.PI,.5f+.012f*v,.004f));
            for(int s=-1;s<=1;s+=2)
            {
                Surface(Trim|accent,9,13,(u,v)=>Leg(s*1.57f+(u-.5f)*(.18f+.71f*v)+side*.09f,
                    .062f+.437f*v,.004f));
            }
        }

        private void BeachFoot(int side)
        {
            // Sand contact uses the existing ankle pivot, 97 mm off the sole.
            Form(Skin,R(.003f,.036f,.088f,.035f),R(.009f,.047f,.108f,.043f),
                R(.031f,.055f,.113f,.045f),R(.051f,.052f,.103f,.04f),
                R(.076f,.045f,.07f,.008f),R(.1f,.039f,.045f,-.002f),
                R(.129f,.034f,.036f));
            for (int j=0;j<5;j++)
            {
                float r=j==0?.0155f:.0124f-.001f*j;
                Oval(Skin,side*(-.037f+.021f*j),r+.003f,.161f-.002f*j*j,r,.98f*r,.034f-.003f*j);
            }
        }
    }
}
