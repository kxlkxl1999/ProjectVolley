using System.Collections.Generic;
using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // All details are baked into the owning segment at construction time.
        // A chart on a profile lets the trim, print and eyes follow its curvature.
        private void Surface(int rgb, int cols, int rows, System.Func<float,float,Vector3> at,
            bool reverse = false)
        {
            if (!indices.TryGetValue(rgb,out var tris)) indices.Add(rgb,tris=new List<int>());
            int first = vertices.Count;
            for (int j=0;j<=rows;j++)
            for (int i=0;i<=cols;i++)
            {
                float u = i/(float)cols;
                vertices.Add(at(reverse ? 1-u : u,j/(float)rows));
                if (i==cols || j==rows) continue;
                int a=first+j*(cols+1)+i, b=a+cols+1;
                tris.Add(a); tris.Add(a+1); tris.Add(b);
                tris.Add(b); tris.Add(a+1); tris.Add(b+1);
            }
        }

        private static Vector4 Section(Vector4[] rings, float y)
        {
            for (int i=1;i<rings.Length;i++)
                if (rings[i].x>=y)
                    return Vector4.Lerp(rings[i-1],rings[i],Mathf.InverseLerp(rings[i-1].x,rings[i].x,y));
            return rings[rings.Length-1];
        }

        private static Vector3 Wrap(Vector4 r, float radians, float extra=0)
            => new Vector3((r.y+extra)*Mathf.Sin(radians),r.x,r.w+(r.z+extra)*Mathf.Cos(radians));

        private void Shell(int colour, Vector4[] rings)
        {
            Surface(colour,64,rings.Length-1,(u,v)=>
                Wrap(rings[Mathf.RoundToInt(v*(rings.Length-1))],(u-.5f)*2*Mathf.PI));
        }

        // The face of a printed or sewn panel, measured in the plane of the shirt.
        private static Vector3 Print(Vector4[] profile,int face,float x,float y,float depth)
        {
            var ring=Section(profile,y);
            float a=x/ring.y;
            return new Vector3(x,y,ring.w+face*(depth+ring.z*Mathf.Sqrt(Mathf.Max(0,1-a*a))));
        }

        private void BuildShorts()
        {
            Form(Navy,R(-.115f,.116f,.074f),R(-.067f,.165f,.115f,-.009f),
                R(.012f,.184f,.136f,-.008f),R(.061f,.173f,.126f),R(.126f,.152f,.11f));
            Form(Ink,R(.073f,.171f,.124f),R(.078f,.172f,.125f),
                R(.12f,.161f,.12f),R(.125f,.157f,.116f));
            Form(Coral,R(.08f,.173f,.126f),R(.087f,.172f,.125f));
        }

        private void BuildJersey()
        {
            var shirt = new[] {
                R(.052f,.142f,.096f), R(.085f,.165f,.121f), R(.099f,.17f,.127f),
                R(.114f,.167f,.121f), R(.133f,.178f,.131f), R(.154f,.175f,.128f),
                R(.17f,.166f,.12f), R(.205f,.162f,.117f), R(.264f,.167f,.119f),
                R(.35f,.186f,.137f,.005f), R(.398f,.202f,.141f,.005f),
                R(.447f,.211f,.137f,.004f), R(.487f,.209f,.126f),
                R(.517f,.185f,.113f), R(.548f,.119f,.094f),R(.564f,.078f,.079f),
                R(.565f,.012f,.012f)
            };
            Shell(Coral,shirt);
            Form(Gold,R(.094f,.172f,.129f),R(.104f,.172f,.129f));
            // V at the sternum, tapering into a close round collar at the back.
            float Opening(float angle)
            {
                float t=Mathf.Clamp01(1-Mathf.Abs(angle)/.59f);
                return .542f-.046f*t;
            }
            void Collar(int colour,float bottom,float top,float depth)
            {
                Surface(colour,64,5,(u,v)=>{
                    float a=(u-.5f)*Mathf.PI*2;
                    float h=Mathf.Lerp(Opening(a)+bottom,top,v);
                    return Wrap(Section(shirt,h),a,depth);
                });
            }
            Collar(Gold,-.006f,.553f,.003f);
            Collar(Ink,0,.56f,.005f);
            Form(Ink,R(.54f,.086f,.081f),R(.561f,.088f,.082f),R(.57f,.075f,.072f));

            for(int s=-1;s<=1;s+=2)
            {
                // A continuous side inset runs around both flanks towards the armpit.
                Surface(Navy,14,32,(u,v)=>{
                    float a=s*Mathf.PI*.5f + (u-.5f)*(.15f+.68f*v);
                    return Wrap(Section(shirt,.106f+.384f*v),a,.003f);
                });
                for(int f=-1;f<=1;f+=2)
                {
                    float center=f==1 ? 0 : Mathf.PI;
                    Surface(Gold,3,22,(u,v)=>{
                        float a=center+s*(1.44f-.33f*v+u*.052f);
                        return Wrap(Section(shirt,.131f+.325f*v),a,.004f);
                    },s<0);
                    // Curved raglan seam between the collar and each sleeve.
                    Surface(Navy,15,16,(u,v)=>{
                        float a=center+s*(1.07f-.5f*v+u*(.56f+.46f*v));
                        return Wrap(Section(shirt,.386f+.16f*v),a,.005f);
                    },s<0);
                    Surface(Gold,2,16,(u,v)=>{
                        float a=center+s*(1.08f-.5f*v+u*.04f);
                        return Wrap(Section(shirt,.386f+.16f*v),a,.006f);
                    },s<0);
                    // The two digits are read from outside the jersey on either side.
                    float scale=f==1 ? .85f : 1.08f;
                    float baseY=f==1 ? .27f : .229f;
                    Vector3 Digit(float x,float h) =>
                        Print(shirt,f,s*.034f*scale-f*(x+.008f*h)*scale,baseY+h*scale,.0025f);
                    Surface(White,4,14,(u,v)=>Digit(.031f*u-.0155f,.188f*v),true);
                    Surface(White,4,4,(u,v)=>Digit(-.039f+.025f*u,.141f+.019f*u+.026f*v),true);
                    Surface(White,6,2,(u,v)=>Digit(.05f*u-.025f,.016f*v),true);
                }
            }
            // Twin slashes on the upper chest.
            for(int i=0;i<2;i++)
                Surface(White,4,4,(u,v)=>Print(shirt,1,.068f+.018f*i+.013f*(u+v),.451f+.021f*v,.0025f));
        }

        // Tapered swept locks, piping and laces share a curved elliptical section.
        private void Sweep(int rgb,Vector3 from,Vector3 through,Vector3 to,Vector3 outside,
            float halfWidth,float thickness,bool tapered)
        {
            Surface(rgb,10,tapered ? 8 : 4,(u,v)=>{
                var a=Vector3.Lerp(from,through,v);
                var b=Vector3.Lerp(through,to,v);
                var axis=(b-a).normalized;
                var normal=Vector3.ProjectOnPlane(outside,axis).normalized;
                var across=Vector3.Cross(axis,normal);
                float t=(u-.5f)*2*Mathf.PI;
                float k=tapered ? .02f+(1-v)*(.78f+1.68f*v) : 1;
                return Vector3.Lerp(a,b,v)+k*(normal*(thickness*Mathf.Cos(t))+across*(halfWidth*Mathf.Sin(t)));
            });
        }
        private void BuildHead()
        {
            var face = new[] {
                R(-.124f,.002f,.004f,.077f),R(-.12f,.025f,.038f,.054f),
                R(-.11f,.046f,.059f,.039f),R(-.09f,.069f,.079f,.026f),
                R(-.055f,.087f,.095f,.018f),R(-.03f,.095f,.102f,.014f),
                R(-.012f,.099f,.107f,.01f),R(.009f,.102f,.108f,.007f),
                R(.035f,.104f,.115f,.003f),R(.064f,.105f,.116f),
                R(.11f,.094f,.1f),R(.153f,.046f,.053f),R(.16f,.001f,.001f)
            };
            Shell(Skin,face);
            // Bridge, tip and a small shadow under the nose.
            Form(Skin,R(-.046f,.006f,.006f,.111f),R(-.039f,.0125f,.013f,.116f),
                R(-.033f,.0105f,.015f,.117f),R(-.019f,.007f,.012f,.11f),R(.012f,.008f,.009f,.106f));
            Oval(Blush,0,-.042f,.122f,.004f,.002f,.003f);
            Surface(Lock,14,2,(u,v)=>{
                float x=(u-.5f)*.046f;
                float h=-.07f+x*x*4+.003f*Mathf.Sin(u*Mathf.PI)*v;
                return Print(face,1,x,h,.0016f);
            });
            Surface(Blush,10,2,(u,v)=>Print(face,1,.024f*(u-.5f),
                -.077f+.002f*Mathf.Sin(u*Mathf.PI)*v,.0012f));

            for(int s=-1;s<=1;s+=2)
            {
                Oval(Skin,s*.101f,-.026f,0,.021f,.032f,.019f,-s*11);
                Oval(Blush,s*.113f,-.025f,.008f,.008f,.019f,.01f,-s*11);
                Oval(Skin,s*.107f,-.032f,.015f,.009f,.012f,.006f);

                // Draw the lids first, then curve the iris and its highlights over the sclera.
                float Lid(float u) => -.003f+.009f*u+.008f*Mathf.Sin(Mathf.PI*u);
                Surface(White,20,6,(u,v)=>{
                    float h=Lid(u)-(.001f+.022f*Mathf.Sin(Mathf.PI*u))*(1-v);
                    return Print(face,1,s*(.016f+.051f*u),h,.0013f);
                },s<0);
                Surface(Hair,16,2,(u,v)=>{
                    float h=Lid(u)-.001f+(.0015f+.004f*Mathf.Sin(Mathf.PI*u))*v;
                    return Print(face,1,s*(.016f+.054f*u),h,.0046f);
                },s<0);
                Surface(Hair,12,2,(u,v)=>{
                    float h=.021f+.014f*u+.005f*Mathf.Sin(Mathf.PI*u);
                    h+=(.0005f+.008f*Mathf.Sqrt(1-u))*v;
                    return Print(face,1,s*(.014f+.055f*u),h,.002f);
                },s<0);
                void Iris(int rgb,float x,float h,float rx,float ry,float offset)
                {
                    Surface(rgb,20,3,(u,v)=>{
                        float a=Mathf.PI*2*u;
                        return Print(face,1,x+v*rx*Mathf.Cos(a),h+v*ry*Mathf.Sin(a),offset);
                    },true);
                }
                float irisX=s*.0405f;
                Iris(Hair,irisX,.0005f,.0111f,.012f,.0021f);
                Iris(0xA6552F,irisX,-.002f,.0089f,.0089f,.0027f);
                Iris(Hair,irisX,.001f,.0064f,.008f,.0033f);
                Iris(White,irisX-.004f,.0041f,.0032f,.0033f,.0041f);
                Iris(Gold,irisX+.004f,-.006f,.0017f,.0015f,.0041f);
            }

            // Close-cropped nape, lifted crown and an asymmetric, swept fringe.
            Oval(Hair,0,.038f,-.049f,.117f,.138f,.099f);
            Oval(Hair,0,.105f,-.005f,.123f,.092f,.134f);
            for(int s=-1;s<=1;s+=2)
            {
                var outwards=new Vector3(s,0,.18f);
                Sweep(Hair,new Vector3(s*.079f,.127f,.026f),new Vector3(s*.132f,.033f,.04f),
                    new Vector3(s*.093f,-.034f,.056f),outwards,.045f,.024f,true);
                Sweep(Lock,new Vector3(s*.088f,.107f,.033f),new Vector3(s*.128f,.066f,.061f),
                    new Vector3(s*.105f,-.005f,.068f),outwards,.024f,.018f,true);
                Sweep(Hair,new Vector3(s*.081f,.087f,-.016f),new Vector3(s*.13f,.055f,-.033f),
                    new Vector3(s*.139f,.016f,-.067f),outwards,.029f,.02f,true);
                for(int j=0;j<3;j++)
                {
                    float x=s*(.024f+j*.033f);
                    Sweep(j==1 ? Lock : Hair,new Vector3(x,.116f,-.065f),
                        new Vector3(x*1.27f,.025f,-.171f+j*.013f),
                        new Vector3(x*1.04f,-.079f+j*.013f,-.095f),Vector3.back,.03f,.024f,true);
                }
            }
            for (int i=-3;i<=3;i++)
            {
                float x=.031f*i;
                float fall=i*i*.0041f;
                Sweep(i==-2||i==1?Lock:Hair,new Vector3(x*.5f,.122f,.025f),
                    new Vector3(x+.023f,.21f-fall,.012f),
                    new Vector3(x-.043f,.214f-fall*1.55f,-.057f),Vector3.up,
                    .043f,.029f,true);
            }
            // Independent tips leave the brows and both eyes exposed.
            float[] tips={.041f,.059f,.04f,.019f,.054f,.039f,.031f};
            for (int i=0;i<tips.Length;i++)
            {
                float x=(i-3)*.031f, bend=x*x;
                float end=x-.007f;
                var from=new Vector3(x*.79f+.009f,.162f-bend*3,.044f-bend*3);
                var mid=new Vector3(x+.037f,.153f-bend*5,.185f-bend*8);
                var tip=new Vector3(end,tips[i],.133f-end*end*6.1f);
                Sweep(i==1||i==4 ? Lock:Hair,from,mid,tip,Vector3.forward,
                    .038f,.026f,true);
            }
        }

        // Leg segments are distance-scaled along local Y. The socks and pads
        // wrap all the way round, even when the bent leg twists during a roll.
        private void BuildThigh(int side)
        {
            Form(Skin,R(.35f,.094f,.103f),R(.61f,.084f,.087f),
                R(.76f,.073f,.078f),R(.95f,.063f,.067f));
            Form(Navy,R(-.1f,.09f,.105f),R(.02f,.101f,.117f),R(.27f,.104f,.113f),
                R(.37f,.101f,.106f),R(.49f,.103f,.106f),R(.58f,.101f,.106f),
                R(.606f,.097f,.102f));
            Form(Ink,R(.53f,.103f,.108f),R(.595f,.105f,.109f),
                R(.62f,.104f,.108f),R(.624f,.095f,.098f));
            Form(Coral,R(.534f,.104f,.109f),R(.568f,.106f,.111f));
            Form(Gold,R(.583f,.106f,.111f),R(.594f,.106f,.111f));
            // Compression cuff just above the patella.
            Form(Ink,R(.756f,.075f,.079f),R(.767f,.078f,.081f),
                R(.88f,.074f,.079f),R(1.055f,.078f,.08f));
            Form(Navy,R(.773f,.079f,.082f),R(.8f,.078f,.082f));
        }

        private void BuildCalf(int side)
        {
            Form(Skin,R(.093f,.062f,.064f),R(.24f,.062f,.065f),
                R(.324f,.066f,.069f),R(.45f,.064f,.066f),R(.6f,.056f,.06f),R(.8f,.041f,.044f));
            Form(Ink,R(-.105f,.074f,.077f),R(.152f,.075f,.076f),
                R(.216f,.071f,.072f),R(.225f,.068f,.07f));
            Form(Navy,R(.173f,.075f,.077f),R(.203f,.073f,.075f));
            // Padded upper and lower segments with a flex seam over the joint.
            Oval(Ink,0,0,0,.083f,.182f,.087f);
            Form(Navy,R(-.147f,.057f,.062f),R(-.094f,.078f,.082f),
                R(-.036f,.086f,.09f),R(-.012f,.084f,.088f));
            Form(Navy,R(.012f,.084f,.088f),R(.048f,.086f,.089f),
                R(.119f,.077f,.08f),R(.145f,.069f,.071f));
            Form(White,R(.593f,.056f,.061f),R(.603f,.06f,.064f),
                R(.706f,.054f,.057f),R(.816f,.043f,.049f),
                R(.94f,.043f,.047f),R(1.03f,.047f,.05f),R(1.1f,.045f,.048f));
            Form(Coral,R(.617f,.061f,.065f),R(.652f,.059f,.063f));
            Form(Ink,R(.667f,.058f,.062f),R(.691f,.057f,.06f));
            Form(White,R(.765f,.048f,.053f),R(.79f,.049f,.054f),R(.821f,.043f,.048f));
        }

        private void BuildShoe(int side)
        {
            // Longitudinal sections in metres: distance from ankle, half width,
            // footbed, upper edge. The toe curves inward and turns up at the tip.
            var shoe = new[] {
                R(-.088f,.007f,.014f,.09f),R(-.084f,.031f,.005f,.106f),
                R(-.064f,.054f,.001f,.123f),R(-.039f,.061f,0,.123f),
                R(.006f,.062f,0,.119f),R(.046f,.059f,.008f,.117f),
                R(.074f,.061f,.004f,.104f),R(.106f,.067f,0,.087f),
                R(.135f,.068f,0,.074f),R(.161f,.06f,.004f,.066f),
                R(.183f,.043f,.011f,.06f),R(.196f,.019f,.018f,.05f),
                R(.198f,.001f,.024f,.04f)
            };
            Vector3 Last(float z,float angle,float extra)
            {
                var p=Section(shoe,z);
                float height=(p.w-p.z)*.5f;
                float offset=-side*Mathf.Max(0,z-.098f)*.15f;
                float Rounded(float x) => Mathf.Sign(x)*Mathf.Pow(Mathf.Abs(x),.53f);
                return new Vector3(offset+Rounded(Mathf.Cos(angle))*(p.y+extra),
                    p.z+Mathf.Max(.007f,height+Rounded(Mathf.Sin(angle))*(height+extra)),z);
            }
            Surface(White,32,40,(u,v)=>Last(Mathf.Lerp(-.088f,.198f,v),u*2*Mathf.PI,0));
            // Flatten the outsole without sinking below the floor.
            Vector3 SolePoint(float u,float height,float width)
            {
                float a=Mathf.PI*2*u;
                float z=.055f+.144f*Mathf.Sin(a);
                var p=Section(shoe,z);
                float x=Mathf.Max(0,z-.098f)*(-.15f*side);
                float radius=Mathf.Min(p.y+.004f,.141f*Mathf.Abs(Mathf.Cos(a)));
                return new Vector3(x+Mathf.Sign(Mathf.Cos(a))*radius*width,p.z+height,z);
            }
            void Sole(int colour,float h0,float h1,float w0,float w1)
            {
                Surface(colour,64,2,(u,v)=>SolePoint(u,Mathf.Lerp(h0,h1,v),Mathf.Lerp(w0,w1,v)),true);
            }
            Sole(Ink,0,.011f,.915f,1);
            Sole(White,.011f,.029f,1,.99f);
            Sole(Navy,.029f,.034f,.99f,.974f);
            Surface(Navy,64,1,(u,v)=>SolePoint(u,.034f,.75f+v*.224f));
            Surface(Ink,32,2,(u,v)=>SolePoint(.5f*u-.25f,0,.915f*(2*v-1)),true);
            Form(Navy,R(.088f,.056f,.068f,-.006f),R(.12f,.058f,.069f,-.006f),
                R(.127f,.054f,.061f,-.004f),R(.128f,.046f,.054f,-.003f));
            Oval(Coral,0,.084f,-.069f,.043f,.026f,.023f);
            for (int s=-1;s<=1;s+=2)
            {
                // Curved quarter panels sit just outside the upper.
                void Accent(int colour,float start,float run,float width,float lift)
                {
                    Surface(colour,6,10,(u,v)=>{
                        float z=start+run*v+width*u;
                        float a=(s>0?0:Mathf.PI)+s*(v*.59f-.04f);
                        return Last(z,a,lift);
                    },s>0);
                }
                Accent(Coral,-.062f,.055f,.042f,.003f);
                Accent(Navy,.015f,.051f,.025f,.003f);
                Accent(Gold,.05f,.046f,.015f,.003f);
            }
            for(int i=0;i<4;i++)
            {
                float z=.058f+.018f*i;
                float h=Section(shoe,z).w;
                float slope=i%2==0 ? .006f : -.006f;
                Sweep(Navy,new Vector3(-.036f,h-.002f,z+slope),
                    new Vector3(0,h+.011f,z),
                    new Vector3(.036f,h-.002f,z-slope),Vector3.up,.004f,.003f,false);
            }
        }
    }
}
