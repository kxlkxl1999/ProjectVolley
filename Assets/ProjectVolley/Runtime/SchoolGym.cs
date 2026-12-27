using UnityEngine;

namespace ProjectVolley
{
    public static partial class CourtView
    {
        // The fixed stay cables and post pads stop at the end knots of WovenNet.
        private static void Net(TransformBuilder court)
        {
            var blue=court.Paint("Stitched post covers",0x25528B);
            var edge=court.Paint("Post hem",0x142A55);
            var trim=court.Paint("Binding",0xFFF2DA);
            var stripe=court.Paint("Club stripe",0xFF5738);
            var stay=court.Paint("Tension cables",0x233850);
            for (int s=-1;s<=1;s+=2)
            {
                float x=s*5.2f;
                blue.Tube(x,0,2.09f,.143f,24);
                edge.Tube(x,0,.08f,.146f);
                edge.Tube(x,2.04f,2.1f,.146f);
                stripe.Tube(x,1.904f,1.987f,.146f);
                trim.Tube(x,1.86f,1.89f,.146f);
                stay.Tube(x,2.08f,2.56f,.045f);
                trim.Tube(x,2.4f,2.425f,.047f);
                stay.Box(s*5,2.416f,0,.4f,.012f,.012f);
                stay.Box(s*5,1.445f,0,.4f,.011f,.011f);
                for(int j=0;j<3;j++)
                {
                    float y=1.57f+j*.33f;
                    stay.Box(s*5,y,0,.4f,.009f,.009f);
                    trim.Box(s*4.833f,y,0,.07f,.015f,.013f);
                }
                for(int face=-1;face<=1;face+=2)
                    for(int j=0;j<3;j++)
                        trim.Beam(new Vector3(x-.071f,1.38f+j*.069f,face*.143f),
                            new Vector3(x+.068f-j*.013f,1.48f+j*.069f,face*.143f),.034f,.006f);
            }
        }

        private static void Hall(TransformBuilder c)
        {
            var beam=c.Paint("Indigo trusses",0x354665);
            var steel=c.Paint("Steel highlight",0x647C95);
            var sky=c.Paint("Clouds",0xCEECFF,2);
            var wall=c.Paint("Warm plaster",0xF4E1C2);
            var cedar=c.Paint("Cedar slats",0xD78B58,4);
            var oak=c.Paint("Oak",0xAF603C);
            var rail=c.Paint("Enamel rail",0xC7D4DD);
            var teal=c.Paint("Folded safety pads",0x216476);
            var shade=c.Paint("Cove shade",0x183855);
            var linen=c.Paint("Canvas",0xFBEED1);
            var red=c.Paint("Club vermilion",0xE65539);
            var lamp=c.Paint("Gym lights",0xFFFADE,6,1.18f);
            var curtain=c.Paint("Teal drapes",0x237588);
            var glow=c.Paint("Transom",0x83C7DC,6);
            var gold=c.Paint("Gold",0xFFB33A,6);
            var black=c.Paint("Scoreboard",0x11253A);

            // Deep roof beams, triangulated braces, cable-hung light boxes.
            beam.Box(0,10.10f,0,23.45f,.2f,32.4f);
            for(int i=-7;i<=7;i++) steel.Box(i*1.49f,9.945f,0,.09f,.11f,32);
            for(int i=-4;i<=4;i++)
            {
                float z=i*4;
                steel.Box(0,9.84f,z,23,.20f,.18f);
                beam.Box(0,9.02f,z,23,.11f,.18f);
                steel.Box(0,8.94f,z,23,.05f,.24f);
                for(int k=-10;k<10;k++)
                    beam.Beam(new Vector3(k*1.14f,k%2==0?9:9.8f,z),
                        new Vector3((k+1)*1.14f,k%2==0?9.8f:9,z),.069f,.13f);
                if (Mathf.Abs(i)==4) continue;
                for(int b=-2;b<=2;b++)
                {
                    float x=4.15f*b;
                    for(int f=-1;f<=1;f+=2)
                        steel.Box(x+f*.61f,8.82f,z,.019f,.32f,.018f);
                    beam.Box(x,8.63f,z,1.91f,.125f,.50f);
                    lamp.Box(x,8.557f,z,1.8f,.052f,.433f);
                }
            }
            for(int s=-1;s<=1;s+=2)
            {
                float end=s*16;
                wall.Box(0,5,end+s*.10f,23.4f,10,.2f);
                cedar.Box(0,3.41f,end-s*.026f,23,2.77f,.089f);
                shade.Box(0,1.05f,end-s*.108f,23,2.14f,.185f);
                for(int j=0;j<22;j++)
                    teal.Box((j-10.5f)*1.043f,1.04f,end-s*.16f,1.028f,2.07f,.162f);
                oak.Box(0,2.14f,end-s*.20f,23,.098f,.131f);
                for(int j=0;j<=8;j++)
                {
                    float x=(j-4)*2.83f;
                    steel.Box(x,6.70f,end-s*.08f,.15f,5.97f,.16f);
                    if (j==8) continue;
                    for(int k=0;k<3;k++)
                    {
                        float w=x+1.415f+.91f*(k-1);
                        glow.Box(w,8.13f,end-s*.03f,.838f,1.24f,.082f);
                        steel.Box(w,8.42f,end-s*.089f,.855f,.049f,.03f);
                    }
                }
                // Viewing deck on each end wall. The middle stays low contrast
                // behind the ball. Team pennants hang clear of the net line.
                shade.Box(0,4.22f,end-s*.52f,23,.45f,1.03f);
                cedar.Box(0,4.25f,end-s*1.04f,23,.35f,.08f);
                linen.Box(0,4.48f,end-s*1.04f,23,.062f,.14f);
                for(int j=-23;j<=23;j++)
                    beam.Box(j*.487f,4.94f,end-s*1.025f,.039f,1,.046f);
                for(int j=0;j<3;j++)
                    beam.Box(0,4.58f+j*.426f,end-s*1.025f,23,.049f,.062f);
                for(int f=-1;f<=1;f+=2)
                {
                    // Double doors with transoms, plates and vivid exit lights.
                    float x=7.72f*f;
                    shade.Box(x,1.59f,end-s*.262f,2.90f,3.17f,.157f);
                    for(int leaf=-1;leaf<=1;leaf+=2)
                    {
                        float a=x+leaf*.673f;
                        cedar.Box(a,1.46f,end-s*.36f,1.312f,2.92f,.072f);
                        beam.Box(a,2.12f,end-s*.413f,.875f,.85f,.048f);
                        glow.Box(a,2.12f,end-s*.453f,.776f,.758f,.026f);
                        rail.Box(a-leaf*.439f,1.15f,end-s*.45f,.056f,.38f,.07f);
                        steel.Box(a,.14f,end-s*.428f,1.31f,.25f,.024f);
                    }
                    glow.Box(x,3.43f,end-s*.14f,.76f,.266f,.18f);
                    lamp.Box(x,3.43f,end-s*.242f,.40f,.066f,.036f);
                    for(int j=0;j<3;j++)
                    {
                        float ax=f*(3.94f+j*1.71f);
                        float az=end-s*1.13f;
                        var field=j==1?red:shade;
                        field.Box(ax,4.36f,az,1.35f,2.15f,.032f);
                        linen.Box(ax,3.45f,az-s*.023f,1.35f,.046f,.019f);
                        gold.Box(ax,3.57f,az-s*.023f,1.35f,.038f,.019f);
                        // A three-stroke wing, repeated on the pole pads.
                        for(int k=0;k<3;k++)
                            linen.Beam(new Vector3(ax-.40f*f,4.01f+.16f*k,az-s*.031f),
                                new Vector3(ax+(.22f+.11f*k)*f,4.28f+.22f*k,az-s*.031f),.101f,.014f);
                    }
                }
                // Wall score panel at the centre of the gallery.
                float face=end-s*1.23f;
                beam.Box(0,5.18f,face,5.18f,1.91f,.14f);
                black.Box(0,5.18f,face-s*.097f,5.03f,1.78f,.066f);
                for(int f=-1;f<=1;f+=2)
                {
                    (f==s?red:curtain).Box(f*1.3f,5.83f,face-s*.142f,1.89f,.087f,.04f);
                    for(int j=0;j<2;j++)
                    {
                        float x=f*(.87f+.795f*j);
                        for(int k=-1;k<=1;k+=2)
                        {
                            gold.Box(x+k*.221f,5.07f,face-s*.147f,.071f,.91f,.022f);
                            gold.Box(x,5.07f+.472f*k,face-s*.147f,.458f,.066f,.022f);
                        }
                    }
                    linen.Box(0,5.07f+f*.185f,face-s*.14f,.09f,.09f,.03f);
                }

                float side=s*11.5f;
                wall.Box(side+s*.10f,5,0,.20f,10,32.25f);
                cedar.Box(side-s*.037f,3.25f,0,.10f,2.55f,32);
                shade.Box(side-s*.10f,1.04f,0,.17f,2.13f,32);
                for(int j=-16;j<16;j++) teal.Box(side-s*.18f,1.03f,j+.5f,.12f,2.04f,.98f);
                oak.Box(side-s*.17f,2.13f,0,.21f,.105f,32);
                for(int bay=-4;bay<4;bay++)
                {
                    float z=bay*4+2;
                    beam.Box(side-s*.16f,5.65f,z-2,.32f,7.2f,.23f);
                    steel.Box(side-s*.324f,5.65f,z-2,.046f,7.2f,.267f);
                    beam.Beam(new Vector3(side-s*.32f,7.56f,z-2),new Vector3(side-s*1.83f,9,z-2),.18f,.16f);
                    shade.Box(side-s*.119f,6.42f,z,.22f,3.99f,3.85f);
                    for(int pane=-1;pane<=1;pane++)
                    {
                        float p=z+pane*1.174f;
                        sky.Box(side-s*.252f,6.39f,p,.076f,3.68f,1.12f);
                        rail.Box(side-s*.305f,7.28f,p,.038f,.064f,1.13f);
                    }
                    for(int j=0;j<5;j++)
                    {
                        float depth=.4f+.054f*Mathf.Cos(j*2.7f);
                        (j%2==0?curtain:teal).Box(side-s*depth,6.43f,z-1.767f+j*.083f,.11f,4.22f,.100f);
                    }
                    oak.Box(side-s*.255f,4.41f,z,.57f,.135f,3.81f);
                    linen.Box(side-s*.532f,4.478f,z,.067f,.056f,3.81f);
                    for (int k=0;k<3;k++) beam.Box(side-s*.113f,3.4f+k*.096f,z,.066f,.039f,1.74f);
                }
            }
        }
    }
}
