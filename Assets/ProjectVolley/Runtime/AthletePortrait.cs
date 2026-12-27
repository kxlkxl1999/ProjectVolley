using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // A single articulated head. Author the face and haircut in millimetres,
        // then bake them into the existing Head mesh, including all the ink work.
        private const int PortraitInk = 0x3000000 | 0x211B30;
        private const int PortraitShade = 0x1000000 | 0xED9673;
        private const int PortraitHair = 0x18213F;
        private const int PortraitBlue = 0x293864;
        private const int PortraitTip = 0x3C5082;
        private const int PortraitGlint = 0x3000000 | 0x697DB4;
        private const int PortraitWhite = 0x3000000 | 0xFFFAED;

        private void BuildHead()
        {
            // y, half-width, depth, forward offset. Narrow chin, defined
            // jaw corners, a broad brow and a slightly flattened facial plane.
            var face = new[] {
                R(-125,1,1,79), R(-122,17,28,63), R(-117,28,44,51),
                R(-103,47,61,39), R(-84,67,78,28), R(-66,79,91,20),
                R(-48,88,97,16), R(-39,92,100,13), R(-34,94,101,12),
                R(-20,98,106,8), R(-9,99,107,5), R(10,101,109,4),
                R(29,104,112,3), R(56,104,113,0), R(90,100,107,-3),
                R(127,80,87,-6), R(153,44,48,-8), R(161,1,1,-9)
            };

            Vector3 Front(float x,float y,float lift=0)
            {
                Vector4 r = Section(face,y);
                float t = Mathf.Min(1,Mathf.Abs(x)/r.y);
                float z = r.w + r.z*Mathf.Sqrt(1-t*t)*(1+.20f*t*t);
                // Integrated nose ridge, without a separate sphere on the face.
                float peak = Mathf.Clamp01(Mathf.Min((y+48)/13,(13-y)/48));
                z += 15*peak*Mathf.Pow(Mathf.Clamp01(1-Mathf.Abs(x)/13),1.65f);
                return new Vector3(x,y,z+lift)*.001f;
            }
            Surface(Skin,96,face.Length-1,(u,v)=>{
                var r = face[Mathf.RoundToInt(v*(face.Length-1))];
                var p = Wrap(r,(u-.5f)*2*Mathf.PI);
                return p.z>r.w ? Front(p.x,r.x) : p*.001f;
            });

            // Two separate pieces of brushwork keep the mouth readable at
            // three-quarter angles. The lower lip catches a little reflected light.
            Surface(PortraitInk,18,2,(u,v)=>Front(-25+53*u,
                -64+4*u-5*Mathf.Sin(Mathf.PI*u)+v*(.4f+3.6f*Mathf.Sin(Mathf.PI*u)),1.5f));
            Surface(PortraitShade,8,1,(u,v)=>Front(-12+21*u,-74+2*v*Mathf.Sin(u*Mathf.PI),1.4f));
            Surface(0x3000000 | 0x9C4A44,8,1,(u,v)=>Front(-1+8*u,-43+4*u+v*(3-2*u),1.8f));
            Surface(0x3000000 | 0xFFF1C9,5,1,(u,v)=>Front(-3+3*u,-35+4*u+3*v,1.7f));

            for (int side=-1;side<=1;side+=2)
            {
                int s = side;
                // Ear helix, concha and tragus, tucked between temple and nape.
                Oval(Skin,s*.100f,-.024f,-.003f,.019f,.033f,.018f,-s*16);
                Oval(PortraitShade,s*.109f,-.022f,.004f,.012f,.022f,.013f,-s*18);
                Oval(Blush|0x1000000,s*.108f,-.024f,.008f,.011f,.014f,.01f,-s*12);
                Oval(Skin|0x1000000,s*.107f,-.028f,.013f,.007f,.011f,.008f,-s*16);

                // Draw both eyes on the facial surface with tapered lid contours.
                // The iris is trimmed at each lid so it never floats on the skin.
                float Top(float u) => -3 + 15*u + 5.5f*Mathf.Sin(Mathf.PI*u);
                float Bottom(float u) => -4 + 14*u - 21*Mathf.Sin(Mathf.PI*u);
                Vector3 Eye(float u,float y,float z) => Front(s*(14+59*u),y,z);
                void Band(int colour,float x0,float x1,System.Func<float,float> y,
                    System.Func<float,float> width,float depth)
                {
                    Surface(colour,20,2,(u,v)=> {
                        float x = Mathf.Lerp(x0,x1,u);
                        return Eye(x,y(x)+v*width(u),depth);
                    },s<0);
                }

                Band(PortraitShade,.02f,1.05f,u=>Top(u)+1,u=>10*Mathf.Sin(Mathf.PI*u),1.1f);
                Band(PortraitWhite,0,1,Bottom,u=>Top(u)-Bottom(u),1.65f);
                Band(0x3000000 | 0xD7C4BB,0,1,u=>Top(u)-4*Mathf.Sin(u*Mathf.PI),
                    u=>4*Mathf.Sin(u*Mathf.PI),2.1f);

                void Iris(int colour,float center,float h,float rx,float ry,float z)
                {
                    Surface(colour,26,3,(u,v)=>{
                        float a = (2*u-1)*.996f;
                        float b = (center+a*rx-14)/59;
                        float height = Mathf.Sqrt(1-a*a)*ry;
                        float y = Mathf.Lerp(Mathf.Max(Bottom(b),h-height),Mathf.Min(Top(b),h+height),v);
                        return Eye(b,y,z);
                    },s<0);
                }
                Iris(PortraitInk,40,-1,15.8f,17,2.65f);
                Iris(0x3000000 | 0x9E4023,40,-3,13.4f,13,3.1f);
                Iris(0x3000000 | 0xF18722,40,-8,11.5f,7.5f,3.6f);
                Iris(0x3000000 | 0xFFD65A,40,-11.6f,6.8f,2.8f,4.1f);
                Iris(PortraitInk,40,0,7.6f,10,4.6f);
                Iris(0x3000000 | 0xFFFFFF,40+7*s,3,3.9f,4.2f,5.2f);
                Iris(PortraitWhite,40-8*s,-6,1.65f,1.65f,5.2f);

                Band(PortraitInk,-.02f,1.12f,u=>Top(u)-1.9f,
                    u=>.7f+5.2f*Mathf.Sin(u*Mathf.PI*.9f),5.9f);
                Band(PortraitInk,.71f,1.05f,u=>Bottom(u)-1.1f,u=>.7f+3.2f*u,3.4f);
                Band(0x3000000 | 0x96473F,.18f,.68f,u=>Bottom(u)-1,u=>1.8f*Mathf.Sin(Mathf.PI*u),2.3f);
                Band(0x3000000 | 0xA85744,.18f,.77f,u=>Top(u)+8,u=>1.8f*Mathf.Sin(Mathf.PI*u),2.1f);
                Band(PortraitInk,-.065f,1.09f,u=>14+22*u+5*Mathf.Sin(Mathf.PI*u)-1.4f*s,
                    u=>1+8.5f*Mathf.Sin(Mathf.PI*Mathf.Pow(u,.66f)),2.3f);
                for(int k=0;k<3;k++)
                    Surface(Blush|0x1000000,3,1,(u,v)=>
                        Front(s*(53+6*k+4*u),-31+5*u+2*k+2*v,1.45f),s<0);
            }
            BuildHaircut();
        }

        private void BuildHaircut()
        {
            // Graduation around the ears. The exposed scalp follows the skull,
            // the longer locks below form the broken silhouette seen against the court.
            Surface(PortraitHair,60,16,(u,v)=>{
                float a = (u-.5f)*Mathf.PI*2;
                float edge = Mathf.Lerp(-1.13f,.12f,Mathf.SmoothStep(0,1,(Mathf.Cos(a)+.7f)/1.4f));
                float b = Mathf.Lerp(edge,1.57f,v);
                return new Vector3(.116f*Mathf.Sin(a)*Mathf.Cos(b),.047f+.135f*Mathf.Sin(b),
                    -.015f+.145f*Mathf.Cos(a)*Mathf.Cos(b));
            });
            Vector3 P(float x,float y,float z) => new Vector3(x,y,z);
            // Each blade has its own taper, ridge and selectively painted shine.
            // Its narrowest edge trails the direction of the player's movement.
            void Blade(int colour,Vector3 root,Vector3 bend,Vector3 tip,Vector3 outward,
                float width,float depth,float shine=0)
            {
                Vector3 Hair(float angle,float t,float lift)
                {
                    var a = Vector3.Lerp(root,bend,t);
                    var b = Vector3.Lerp(bend,tip,t);
                    var axis = (b-a).normalized;
                    var n = Vector3.ProjectOnPlane(outward,axis).normalized;
                    var w = Vector3.Cross(axis,n);
                    float r = .007f + (1-t)*(.64f+2.05f*t);
                    var section = n*((depth*r+lift)*Mathf.Cos(angle)) + w*(width*r*Mathf.Sin(angle));
                    return .001f*(Vector3.Lerp(a,b,t) + section);
                }
                Surface(colour,10,9,(u,v)=>Hair((u-.5f)*Mathf.PI*2,v,0));
                if (shine<=0) return;
                Surface(PortraitGlint,6,2,(u,v)=>{
                    float t = shine+.061f*u + (.086f-.038f*u)*v;
                    return Hair(-.85f+.97f*u,t,1.6f);
                });
                Surface(PortraitTip|0x1000000,3,5,(u,v)=>
                    Hair(.28f+.17f*(1-v)*u,shine+.32f*v,1.5f));
            }
            // Nape, temple layers, ear points, and loose ends.
            for(int s=-1;s<=1;s+=2)
            {
                Vector3 side = P(s,0,0);
                for (int i=0; i<4; ++i)
                {
                    float x = s*(18+24*i);
                    Blade(i==2 ? PortraitBlue : PortraitHair,P(x,112,-72),P(x*1.2f,24,-190+i*14),
                        P(x*1.2f,-92+12*i,-108+i*7),Vector3.back,32-i,19);
                }
                Blade(PortraitHair,P(79*s,100,-37),P(148*s,50,-90),P(121*s,-38,-86),side,39,22);
                Blade(PortraitBlue,P(71*s,123,-40),P(148*s,86,-80),P(164*s,49,-122),side,32,21);
                Blade(PortraitHair,P(89*s,98,-42),P(131*s,22,-22),P(148*s,10,-51),side,37,21);
                Blade(PortraitBlue,P(85*s,137,-5),P(119*s,49,49),P(97*s,-32,51),side,38,23,.31f);
                Blade(PortraitHair,P(83*s,145,37),P(121*s,74,74),P(125*s,17,10),side,25,23);
                Blade(PortraitBlue,P(83*s,111,52),P(136*s,39,70),P(112*s,-5,53),side,19,14);
            }
            var back = Vector3.back;
            Blade(PortraitBlue,P(-12,143,-54),P(20,72,-199),P(78,-10,-146),back,47,20,.44f);
            Blade(PortraitBlue,P(-14,152,-64),P(-93,84,-163),P(-97,16,-118),back,41,22,.51f);
            Blade(PortraitHair,P(27,130,-82),P(-4,69,-227),P(-37,-47,-138),back,42,19,.37f);
            Blade(PortraitBlue,P(11,152,-61),P(3,98,-199),P(38,16,-159),back,36,22,.34f);
            // Swept crown, staggered tips. Avoid repeating a single fan of spikes.
            var up = Vector3.up;
            Blade(PortraitHair,P(43,139,-10),P(25,192,-135),P(95,145,-163),up,51,31);
            Blade(PortraitBlue,P(-32,133,31),P(-57,179,-122),P(-82,112,-170),up,60,36);
            Blade(PortraitHair,P(56,146,38),P(131,163,-27),P(148,96,-76),up,46,35);
            Blade(PortraitBlue,P(-22,137,65),P(-106,177,11),P(-150,99,-38),up,43,28,.4f);
            Blade(PortraitBlue,P(5,134,62),P(64,206,22),P(146,152,-47),up,44,29,.46f);
            Blade(PortraitBlue,P(-7,149,67),P(33,223,-21),P(-4,195,-94),up,43,20);
            Blade(PortraitHair,P(-3,159,33),P(-18,222,18),P(-89,225,-33),up,23,18);
            Blade(PortraitBlue,P(-20,144,19),P(-24,202,41),P(-134,171,21),up,39,23);
            Blade(PortraitBlue,P(-21,147,52),P(45,234,23),P(85,205,14),up,33,21);
            // Asymmetrical forelock and split fringe keep the eyes visible.
            var front = Vector3.forward;
            Blade(PortraitHair,P(-46,135,25),P(-95,93,130),P(-84,5,87),front,39,24);
            Blade(PortraitBlue,P(-16,147,54),P(-27,93,151),P(-60,27,112),front,38,19,.44f);
            Blade(PortraitBlue,P(-19,164,37),P(-77,181,86),P(-124,65,79),front,33,25,.65f);
            Blade(PortraitBlue,P(-37,143,82),P(-115,111,124),P(-94,30,78),front,29,21,.39f);
            Blade(PortraitHair,P(38,139,32),P(82,117,119),P(93,7,68),front,38,19);
            Blade(PortraitBlue,P(17,132,82),P(87,96,128),P(78,28,102),front,40,22,.4f);
            Blade(PortraitBlue,P(1,156,48),P(102,166,123),P(132,67,49),front,42,26,.53f);
            Blade(PortraitHair,P(8,138,104),P(31,94,147),P(-8,22,128),front,29,23);
            Blade(PortraitBlue,P(-13,164,77),P(72,158,129),P(39,37,128),front,35,23,.54f);
            Blade(PortraitBlue,P(-37,167,66),P(6,133,153),P(-12,10,133),front,32,21,.47f);
            Blade(PortraitTip,P(-30,158,79),P(-73,138,127),P(-74,68,120),front,11,11);
            Blade(PortraitBlue,P(-8,166,83),P(32,119,165),P(16,60,142),front,14,12,.53f);
        }
    }
}
