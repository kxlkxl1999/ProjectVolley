using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // The court kit is built in the original articulated frames. An applique
        // follows the folds of its garment and has no separate silhouette pass.
        private const int Midnight = 0x151F43, Indigo = 0x263B72, Ocean = 0x35559A,
            Ember = 0xFC553D, Flame = 0xFF8F39, Arctic = 0xF6FBFF, Tape = 0xC5D5E8,
            Trim = 0x1000000, Transfer = 0x3000000;

        private void BuildShorts()
        {
            Form(Midnight,R(-.111f,.118f,.081f),R(-.075f,.162f,.12f,-.01f),
                R(-.025f,.182f,.14f,-.01f),R(.014f,.181f,.146f,-.006f),
                R(.065f,.173f,.131f),R(.116f,.156f,.113f));
            Form(Indigo,R(.043f,.182f,.14f),R(.052f,.183f,.141f),R(.08f,.175f,.129f),
                R(.109f,.17f,.127f),R(.117f,.161f,.12f));
            Form(Trim|Midnight,R(.047f,.184f,.142f),R(.054f,.184f,.142f));
        }

        private void BuildJersey()
        {
            var shirt = new[] {
                R(.036f,.139f,.097f),R(.058f,.168f,.131f),R(.069f,.179f,.138f),
                R(.082f,.176f,.134f),R(.095f,.179f,.135f),R(.104f,.177f,.126f),
                R(.126f,.181f,.134f),R(.149f,.173f,.127f),R(.175f,.171f,.123f),
                R(.214f,.169f,.122f),R(.261f,.171f,.121f),R(.319f,.184f,.13f,.002f),
                R(.363f,.191f,.137f,.005f),R(.419f,.206f,.141f,.005f),
                R(.458f,.219f,.136f,.003f),R(.492f,.209f,.125f),R(.52f,.186f,.115f),
                R(.541f,.144f,.095f),R(.554f,.103f,.085f),R(.568f,.07f,.07f),
                R(.57f,.01f,.012f)
            };
            // The lower fabric blouses out of the waistband. Keep the upper
            // chest close to the pattern so that the number stays legible.
            Vector3 Cloth(float y,float a,float lift=0)
            {
                float k=1-Mathf.SmoothStep(0,1,(y-.12f)/.22f);
                float fold=.0042f*Mathf.Sin(a*9+y*18)+.003f*Mathf.Sin(a*13-y*9)
                    +.0026f*Mathf.Sin(a*4-y*77);
                var point=Wrap(Section(shirt,y),a,lift+fold*k);
                point.y+=k*(.008f*Mathf.Sin(3*a+y*8)-.008f*Mathf.Cos(a));
                return point;
            }
            Surface(Midnight,80,64,(u,v)=>Cloth(Mathf.Lerp(.036f,.57f,v),2*Mathf.PI*(u-.5f)));
            Surface(Trim|Indigo,80,3,(u,v)=>Cloth(.065f+.013f*v,2*Mathf.PI*(u-.5f),.002f));
            // Bound V-neck, visible clavicle, inner contrast tape.
            void Collar(int rgb,float low,float high,float lift)
            {
                Surface(Trim|rgb,80,9,(u,v)=>{
                    float a=(u-.5f)*Mathf.PI*2;
                    float drop=.065f*Mathf.Max(0,1-Mathf.Abs(a)/.58f);
                    float y=Mathf.Lerp(.541f-drop+low,high,v);
                    return Cloth(y,a,lift);
                });
            }
            Collar(Arctic,-.004f,.554f,.003f);
            Collar(Ember,.001f,.558f,.005f);
            Collar(Midnight,.013f,.56f,.007f);
            Collar(Skin,.021f,.57f,.009f);

            for (int f=-1;f<=1;f+=2)
            {
                float centre = f==1 ? 0 : Mathf.PI;
                for (int s=-1;s<=1;s+=2)
                {
                    // Both faces use the same continuous cut over each flank.
                    void Panel(int rgb,float low,float high,float lift,
                        System.Func<float,float> edge,System.Func<float,float> width)
                    {
                        Surface(Trim|rgb,8,28,(u,v)=>{
                            float a=centre+s*(edge(v)+u*width(v));
                            return Cloth(Mathf.Lerp(low,high,v),a,lift);
                        },s<0);
                    }
                    Panel(Indigo,.077f,.504f,.0028f,v=>1.34f-.64f*v,v=>.237f+.64f*v);
                    Panel(Ocean,.084f,.391f,.004f,v=>1.49f-.57f*v,v=>.08f*v);
                    Panel(Ember,.111f,.442f,.005f,v=>1.32f-.56f*v,v=>.011f+.23f*v);
                    Panel(Flame,.164f,.408f,.006f,v=>1.21f-.422f*v,v=>.058f*v);
                    Panel(Arctic,.21f,.433f,.007f,v=>1.10f-.34f*v,v=>.039f*v);
                    // Raglan shoulder and the diagonal white flash on its edge.
                    Panel(Indigo,.395f,.546f,.006f,v=>1.10f-.59f*v,v=>.475f+.59f*v);
                    Panel(Ember,.4f,.544f,.008f,v=>1.07f-.54f*v,v=>.51f+.54f*v);
                    Panel(Flame,.403f,.538f,.009f,v=>1.07f-.524f*v,v=>.07f*(1-v));
                    Panel(Arctic,.414f,.539f,.010f,v=>.999f-.49f*v,v=>.036f+.01f*v);

                    // Irregular tapered darts in the fabric, mostly at the waist.
                    for (int j=0;j<4;j++)
                    {
                        float h=.092f+j*.034f+.006f*s;
                        Surface(Trim|Indigo,12,2,(u,v)=>{
                            float a=.99f-u*(.62f-.041f*j+.12f*s*f);
                            float y=h+u*(.012f+j*.004f+.009f*s)-u*u*.011f+.009f*(1-u)*v;
                            return Cloth(y,centre+s*a,.0022f);
                        },s>0);
                    }
                }

                Vector3 Mark(float x,float y,float lift)
                {
                    float a=Mathf.Asin(Mathf.Clamp(x/Section(shirt,y).y,-1,1));
                    return Cloth(y,centre-a,lift);
                }
                // Condensed, forward-leaning athletic numerals. Use a separate
                // border and a warm offset underprint on the front and back.
                float scale=f==1 ? .91f : 1.18f;
                float baseY=f==1 ? .227f : .19f;
                for (int d=-1;d<=1;d+=2)
                {
                    void Number(int rgb,float border,float dx,float dy,float lift)
                    {
                        Vector3 P(float x,float y)=>Mark(scale*(.039f*d+x+.085f*y+dx),
                            baseY+(y+dy)*scale,lift);
                        Surface(Transfer|rgb,6,22,(u,v)=>P((u-.5f)*(.037f+2*border),
                            Mathf.Lerp(-border,.185f+border,v)),true);
                        Surface(Transfer|rgb,5,6,(u,v)=>P(Mathf.Lerp(-.041f-border,-.016f,u),
                            Mathf.Lerp(.134f-border,.167f+border,v)+.018f*u),true);
                    }
                    Number(Ember,.004f,.003f,-.004f,.0036f);
                    Number(Midnight,.003f,0,0,.005f);
                    Number(Arctic,0,0,0,.0062f);
                }

                // Original three-feather team crest over the heart, repeated as
                // a small mark between the shoulder blades.
                float x0=f>0 ? .088f : 0, y0=f>0 ? .443f : .469f;
                float size=f>0 ? 1 : 1.32f;
                for (int j=0;j<3;j++)
                {
                    float span=.054f-j*.012f, h=j*.011f;
                    Surface(Transfer|(j==0 ? Arctic : j==1 ? Flame : Ember),8,2,
                        (u,v)=>Mark(x0+size*(-.026f+span*u+.007f*v),
                            y0+size*(.015f-h+u*.011f+v*(.01f-.008f*u)),.008f),true);
                }
                if (f>0)
                {
                    // Captain's bar and a small two-colour woven shoulder patch.
                    Surface(Transfer|Arctic,10,2,(u,v)=>Mark((u-.5f)*.122f,.202f+.01f*v,.004f),true);
                    for (int j=0;j<2;j++)
                        Surface(Transfer|(j==0 ? Arctic : Ember),6,2,
                            (u,v)=>Mark(-.117f+.021f*j+.014f*u+.013f*v,.442f+.021f*v,.005f),true);
                }
            }
        }

        // Leg meshes run from hip to knee and from knee to ankle. Their
        // longitudinal coordinate is a fraction of the current segment length.
        private void BuildThigh(int side)
        {
            Form(Skin,R(.31f,.088f,.102f),R(.43f,.09f,.096f),R(.54f,.086f,.093f),
                R(.65f,.081f,.086f),R(.72f,.075f,.079f),R(.81f,.067f,.072f),
                R(.89f,.064f,.068f),R(1,.062f,.063f));
            var shorts = new[] {
                R(-.097f,.088f,.106f),R(.02f,.106f,.124f),R(.15f,.11f,.126f),
                R(.24f,.107f,.12f),R(.338f,.104f,.111f),R(.415f,.101f,.112f),
                R(.45f,.102f,.11f),R(.468f,.104f,.111f),R(.514f,.106f,.113f),
                R(.533f,.099f,.106f)
            };
            Vector3 Short(float y,float a,float lift)
            {
                float folds = Mathf.Sin(6*a+4*y)*.0021f+Mathf.Sin(11*a+6*y)*.0016f;
                return Wrap(Section(shorts,y),a,lift+folds);
            }
            Surface(Midnight,40,22,(u,v)=>Short(Mathf.Lerp(-.097f,.533f,v),u*2*Mathf.PI,0));
            Surface(Trim|Indigo,48,4,(u,v)=>Short(.443f+v*.077f,u*2*Mathf.PI,.002f));
            Surface(Trim|Arctic,48,2,(u,v)=>Short(.491f+v*.011f,u*2*Mathf.PI,.0037f));
            // Close the inside of the flared hem around the compression liner.
            Surface(Midnight,48,2,(u,v)=>Short(.533f,2*Mathf.PI*u,-v*.025f));
            for (int i=-1;i<=1;i+=2)
            {
                Surface(Trim|Indigo,8,18,(u,v)=>
                    Short(.076f+.415f*v,i*1.57f+(u-.5f)*(.22f+.81f*v),.004f));
                Surface(Trim|Ember,8,18,(u,v)=>
                    Short(.094f+.395f*v,i*1.57f+(u-.5f)*(.02f+.51f*v),.006f));
                Surface(Trim|Flame,3,14,(u,v)=>
                    Short(.218f+.268f*v,i*1.57f+(.06f+.072f*u)*side*i*v,.008f),side*i<0);
            }
            Form(Midnight,R(.402f,.088f,.096f),R(.542f,.09f,.096f),
                R(.57f,.087f,.091f),R(.586f,.086f,.09f));
            Form(Trim|Indigo,R(.561f,.09f,.095f),R(.571f,.089f,.094f));
            Form(Midnight,R(.798f,.072f,.078f),R(.811f,.074f,.079f),
                R(.853f,.073f,.077f),R(.926f,.068f,.074f),R(1.055f,.067f,.072f));
            Form(Trim|Indigo,R(.828f,.075f,.079f),R(.845f,.074f,.079f));
        }

        private void BuildCalf(int side)
        {
            Form(Skin,R(.082f,.056f,.061f),R(.205f,.058f,.061f),R(.26f,.059f,.065f),
                R(.335f,.063f,.067f),R(.418f,.061f,.067f),R(.5f,.056f,.062f),
                R(.62f,.048f,.052f),R(.725f,.042f,.044f),R(.827f,.039f,.041f));
            // A low-profile wrap with articulated foam coverage and a central
            // channel. The sleeve overlaps the upper cuff during deep flexion.
            Form(Midnight,R(-.164f,.045f,.055f),R(-.115f,.068f,.071f),
                R(-.058f,.074f,.079f),R(.01f,.076f,.082f),R(.098f,.071f,.076f),
                R(.173f,.068f,.072f),R(.211f,.064f,.067f),R(.217f,.06f,.065f));
            Form(Trim|Indigo,R(.163f,.069f,.073f),R(.177f,.069f,.073f));
            for (int j=-1;j<=1;j+=2)
            {
                float h0=j<0 ? -.115f : .011f;
                Surface(Trim|Indigo,44,8,(u,v)=>{
                    float a=u*2*Mathf.PI, t=j<0 ? v : 1-v;
                    float k=.065f+.012f*Mathf.Sin(t*2.23f);
                    return new Vector3(k*Mathf.Sin(a),h0+.106f*v+.013f*Mathf.Cos(2*a),
                        (k+.007f)*Mathf.Cos(a));
                });
                Surface(Trim|Arctic,7,2,(u,v)=>Wrap(R(.155f+v*.013f+.012f*u,.071f,.075f),
                    (u-.5f)*.62f+j*side*Mathf.PI*.5f));
            }
            Form(Arctic,R(.632f,.05f,.055f),R(.641f,.053f,.057f),R(.71f,.05f,.054f),
                R(.735f,.046f,.048f),R(.761f,.046f,.048f),R(.778f,.043f,.047f),
                R(.795f,.045f,.047f),R(.82f,.042f,.046f),R(.89f,.041f,.045f),
                R(.929f,.043f,.048f),R(1.1f,.041f,.041f));
            Form(Trim|Midnight,R(.66f,.054f,.058f),R(.689f,.053f,.057f));
            Form(Trim|Ember,R(.696f,.052f,.056f),R(.713f,.051f,.055f));
            Form(Trim|Tape,R(.77f,.045f,.048f),R(.778f,.044f,.048f));
        }

        // Longitudinal sections in metres: distance from ankle, half width,
        // footbed, upper edge. The toe curves inward and turns up at the tip.
        private static readonly Vector4[] ShoeSections = {
                R(-.088f,.007f,.014f,.09f),R(-.084f,.031f,.005f,.106f),
                R(-.064f,.054f,.001f,.123f),R(-.039f,.061f,0,.123f),
                R(.006f,.062f,0,.119f),R(.046f,.059f,.008f,.117f),
                R(.074f,.061f,.004f,.104f),R(.106f,.067f,0,.087f),
                R(.135f,.068f,0,.074f),R(.161f,.06f,.004f,.066f),
                R(.183f,.043f,.011f,.06f),R(.196f,.019f,.018f,.05f),
                R(.198f,.001f,.024f,.04f)
        };

        private static Vector3 SolePoint(int side,float u,float height,float width)
        {
            float a=Mathf.PI*2*u;
            float z=.055f+.144f*Mathf.Sin(a);
            var p=Section(ShoeSections,z);
            float x=Mathf.Max(0,z-.098f)*(-.15f*side);
            float radius=Mathf.Min(p.y+.004f,.141f*Mathf.Abs(Mathf.Cos(a)));
            return new Vector3(x+Mathf.Sign(Mathf.Cos(a))*radius*width,p.z+height,z);
        }

        // Cache both edges of the bevel. With lateral tilt the wider lip
        // can touch the court before the flat underside.
        private const int SoleSegments = 64;
        private static readonly Vector3[][] SoleEdges = { SoleEdge(-1), SoleEdge(1) };
        private static Vector3[] SoleEdge(int side)
        {
            var edge = new Vector3[SoleSegments*2];
            for (int j=0;j<SoleSegments;j++)
            {
                float u = j/(float)SoleSegments;
                edge[2*j] = SolePoint(side,u,0,.915f);
                edge[2*j+1] = SolePoint(side,u,.009f,1);
            }
            return edge;
        }

        private static float SoleHeight(int i, Quaternion rotation)
        {
            var down = Quaternion.Inverse(rotation)*Vector3.down;
            float height = float.NegativeInfinity;
            foreach (var point in SoleEdges[i])
                height = Mathf.Max(height,Vector3.Dot(down,point));
            return height;
        }

        private void BuildShoe(int side)
        {
            var shoe = ShoeSections;
            Vector3 Last(float z,float angle,float extra)
            {
                var p=Section(shoe,z);
                float height=(p.w-p.z)*.5f;
                float offset=-side*Mathf.Max(0,z-.098f)*.15f;
                float Rounded(float x) => Mathf.Sign(x)*Mathf.Pow(Mathf.Abs(x),.53f);
                return new Vector3(offset+Rounded(Mathf.Cos(angle))*(p.y+extra),
                    p.z+Mathf.Max(.007f,height+Rounded(Mathf.Sin(angle))*(height+extra)),z);
            }
            Surface(Arctic,32,40,(u,v)=>Last(Mathf.Lerp(-.088f,.198f,v),u*2*Mathf.PI,0));
            // Flatten the outsole without sinking below the floor.
            void Sole(int colour,float h0,float h1,float w0,float w1)
            {
                Surface(colour,SoleSegments,2,(u,v)=>SolePoint(side,u,Mathf.Lerp(h0,h1,v),Mathf.Lerp(w0,w1,v)),true);
            }
            Sole(Ember,0,.009f,.915f,1);
            Sole(Midnight,.009f,.011f,1,1);
            Sole(Arctic,.011f,.029f,1,.99f);
            Sole(Midnight,.029f,.034f,.99f,.974f);
            Surface(Midnight,SoleSegments,1,(u,v)=>SolePoint(side,u,.034f,.75f+v*.224f));
            Surface(Ember,SoleSegments/2,2,(u,v)=>SolePoint(side,.5f*u-.25f,0,.915f*(2*v-1)),true);
            Form(Midnight,R(.088f,.056f,.068f,-.006f),R(.12f,.058f,.069f,-.006f),
                R(.127f,.054f,.061f,-.004f),R(.128f,.046f,.054f,-.003f));
            Oval(Ember,0,.084f,-.069f,.043f,.026f,.023f);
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
                Accent(Trim|Midnight,-.071f,.027f,.06f,.002f);
                Accent(Trim|Ember,-.062f,.056f,.036f,.004f);
                Accent(Trim|Indigo,-.001f,.059f,.024f,.002f);
                Accent(Trim|Flame,.037f,.05f,.015f,.002f);
                // Split the toecap from the flexible vamp and finish the lateral seam.
                Accent(Trim|Tape,.103f,.026f,.018f,.002f);
                Accent(Trim|Midnight,.138f,.004f,.005f,.0025f);
                for (int i=0;i<4;i++)
                {
                    float z=.052f+i*.018f;
                    Oval(Indigo,s*.035f,Section(shoe,z).w-.002f,z,.006f,.004f,.006f);
                }
            }
            for(int i=0;i<4;i++)
            {
                float z=.058f+.018f*i;
                float h=Section(shoe,z).w;
                for (int j=-1;j<=1;j+=2)
                {
                    float slope=j*.008f;
                    Lace(Trim|Midnight,new Vector3(-.036f,h-.002f,z+slope),
                        new Vector3(0,h+.009f+.003f*j,z),
                        new Vector3(.036f,h-.002f,z-slope),Vector3.up,.003f,.0023f);
                }
            }
        }

        private void BuildCap(int side)
        {
            // Blend the yoke into the sleeve with a single sloped cloth panel.
            // Its inner portion is buried in the shirt to avoid a ball joint.
            var cap=new[] {
                R(-.075f,.044f,.044f),R(-.049f,.078f,.071f),R(.006f,.099f,.091f),
                R(.033f,.094f,.088f),R(.058f,.074f,.067f),R(.077f,.041f,.046f),
                R(.083f,.021f,.024f),R(.085f,.0001f,.0001f)
            };
            Surface(Ember,36,24,(u,v)=>{
                var p=Wrap(Section(cap,Mathf.Lerp(-.075f,.085f,v)),2*Mathf.PI*u);
                p.x-=side*(.026f+.026f*v);
                p.y-=.14f*side*p.x;
                return p;
            });
        }

        private void BuildSleeve()
        {
            // The sleeve sits on the upper-arm bone. Keep the stripes wrapped
            // all the way around so the pattern survives shoulder rotation.
            var sleeve=new[] {
                R(-.203f,.007f,.007f),R(-.154f,.05f,.05f),R(-.092f,.074f,.075f),
                R(.014f,.086f,.085f),R(.101f,.086f,.086f),R(.193f,.084f,.084f),
                R(.287f,.077f,.08f),R(.341f,.081f,.082f),R(.38f,.078f,.079f),
                R(.411f,.08f,.082f),R(.493f,.077f,.078f),R(.5f,.07f,.071f)
            };
            Form(Ember,sleeve);
            void Band(int colour,float start,float end,float h)
            {
                Surface(Trim|colour,36,8,(u,v)=>{
                    float a=u*2*Mathf.PI;
                    float shift=.013f*Mathf.Sin(3*a)+.007f*Mathf.Cos(5*a);
                    return Wrap(Section(sleeve,Mathf.Lerp(start,end,v)+shift),a,h);
                });
            }
            Band(Flame,.295f,.349f,.002f);
            Band(Arctic,.326f,.368f,.003f);
            Band(Midnight,.368f,.478f,.003f);
            Band(Indigo,.429f,.453f,.004f);
        }

        private void BuildBareArm(int side)
        {
            // Broader deltoid insert, triceps, elbow, then a tapered forearm
            // and a flat wrist. The tape is part of the same weighted skin.
            Form(Skin,R(-.244f,.052f,.055f),R(-.208f,.057f,.06f),
                R(-.165f,.059f,.062f,.002f),R(-.136f,.06f,.062f,.003f),
                R(-.109f,.058f,.059f,.003f),R(-.081f,.054f,.055f,.003f),
                R(-.061f,.05f,.051f,.002f),R(-.035f,.047f,.048f),
                R(-.014f,.046f,.049f),R(0,.047f,.05f),R(.011f,.047f,.05f),
                R(.038f,.049f,.052f),R(.069f,.052f,.053f),R(.093f,.051f,.052f),
                R(.118f,.048f,.049f),R(.161f,.043f,.044f),R(.209f,.037f,.039f),
                R(.252f,.031f,.035f),R(.283f,.028f,.033f),R(.309f,.026f,.031f),
                R(.323f,.025f,.026f),R(.338f,.016f,.018f),R(.341f,.001f,.001f));
            Form(Arctic,R(.255f,.034f,.038f),R(.261f,.035f,.039f),
                R(.283f,.034f,.038f),R(.303f,.032f,.036f),R(.316f,.031f,.035f));
            Form(Trim|Tape,R(.28f,.035f,.039f),R(.284f,.035f,.039f));
            Form(Trim|(side>0 ? Ember : Indigo),R(.262f,.036f,.04f),R(.27f,.035f,.04f));
            Form(Trim|Midnight,R(.306f,.033f,.037f),R(.311f,.032f,.037f));
        }
    }
}
