using System;
using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // Bake the lids, cropped iris and brow positions once. The portrait is
        // still one Head, using the original head transform as its sole bone.
        // An instantiated replay shares the mesh but has its own shape weight.
        private void BakePortrait(Func<float,float,float,Vector3> front)
        {
            int start = vertices.Count;
            DrawEyes(front,0);
            var open = vertices.GetRange(start,vertices.Count-start);
            var delta = new Vector3[vertices.Count];
            var weights = new BoneWeight[vertices.Count];
            for (int i=0;i<weights.Length;i++) weights[i].weight0=1;
            var mesh = new Mesh { name = head.name };
            var renderer = head.gameObject.AddComponent<SkinnedMeshRenderer>();
            FillMesh(mesh,renderer);
            current = null; // The base head has already been consumed by FillMesh.

            // Separate in-betweens keep the iris circular as the upper lid
            // descends. Identical topology at all four stops permits scrubbing.
            for (int step=1;step<=4;step++)
            {
                DrawEyes(front,step*.25f);
                for (int i=0;i<open.Count;i++) delta[start+i] = vertices[i]-open[i];
                mesh.AddBlendShapeFrame("Blink",25f*step,delta,null,null);
                vertices.Clear();
                indices.Clear();
            }
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = weights;
            renderer.bones = new[] { head };
            renderer.rootBone = head;
            renderer.localBounds = mesh.bounds;
            renderer.quality = SkinQuality.Bone1;
            renderer.sharedMesh = mesh;
        }

        private void DrawEyes(Func<float,float,float,Vector3> Front,float closed)
        {
            for (int side=-1;side<=1;side+=2)
            {
                int s = side;
                // Draw both eyes on the facial surface with tapered lid contours.
                // The iris is trimmed at each lid so it never floats on the skin.
                float Seam(float u) => -5+11*u-10*Mathf.Sin(Mathf.PI*u);
                // Start both lerps at the seam so full closure is bit-identical.
                float Top(float u) => Mathf.Lerp(Seam(u),-3+15*u+5.5f*Mathf.Sin(Mathf.PI*u),1-closed);
                float Bottom(float u) => Mathf.Lerp(Seam(u),-4+14*u-21*Mathf.Sin(Mathf.PI*u),1-closed);
                Vector3 Eye(float u,float y,float z) => Front(s*(14+59*u),y,z);
                void Band(int colour,float x0,float x1,System.Func<float,float> y,
                    System.Func<float,float> width,float depth)
                {
                    Surface(colour,20,2,(u,v)=> {
                        float x = Mathf.Lerp(x0,x1,u);
                        return Eye(x,y(x)+v*width(u),depth);
                    },s<0);
                }

                Band(PortraitShade,.02f,1.05f,u=>Top(u)+1,u=>(10-4*closed)*Mathf.Sin(Mathf.PI*u),1.1f);
                Band(PortraitWhite,0,1,Bottom,u=>Top(u)-Bottom(u),1.65f);
                Band(0x3000000 | 0xD7C4BB,0,1,u=>Top(u)-4*(1-closed)*Mathf.Sin(u*Mathf.PI),
                    u=>4*(1-closed)*Mathf.Sin(u*Mathf.PI),2.1f);

                void Iris(int colour,float center,float h,float rx,float ry,float z)
                {
                    Surface(colour,26,3,(u,v)=>{
                        float a = (2*u-1)*.996f;
                        float b = (center+a*rx-14)/59;
                        float height = Mathf.Sqrt(1-a*a)*ry;
                        float low = Mathf.Clamp(h-height,Bottom(b),Top(b));
                        float high = Mathf.Clamp(h+height,Bottom(b),Top(b));
                        float y = Mathf.Lerp(low,high,v);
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

                Band(PortraitInk,-.02f,1.12f,u=>Top(u)-1.9f-.6f*closed,
                    u=>.7f+(5.2f+1.4f*closed)*Mathf.Sin(u*Mathf.PI*.9f),5.9f);
                Band(PortraitInk,.71f,1.05f,u=>Bottom(u)-1.1f,u=>.7f+3.2f*u,3.4f);
                Band(0x3000000 | 0x96473F,.18f,.68f,u=>Bottom(u)-1-3*closed,u=>1.8f*Mathf.Sin(Mathf.PI*u),2.3f);
                Band(0x3000000 | 0xA85744,.18f,.77f,u=>Top(u)+8,u=>1.8f*Mathf.Sin(Mathf.PI*u),2.1f);
                Band(PortraitInk,-.065f,1.09f,u=>14+22*u+5*Mathf.Sin(Mathf.PI*u)-1.4f*s-closed*(8-5*u),
                    u=>1+8.5f*Mathf.Sin(Mathf.PI*Mathf.Pow(u,.66f)),2.3f);
            }
        }

        internal float EyeClosure { get; private set; }

        internal static void SetBlink(SkinnedMeshRenderer renderer,float amount)
        {
            renderer.SetBlendShapeWeight(0,100*Mathf.Clamp01(amount));
        }

        internal void SetBlink(float amount)
        {
            amount = Mathf.Clamp01(amount);
            if (EyeClosure==amount) return;
            EyeClosure=amount;
            SetBlink(headRenderer,amount);
        }

        // Reserved for the character viewer. Never use wall time in a trial.
        internal void IdleBlink(float seconds)
        {
            float t = Mathf.Repeat(seconds+1.62f,4.27f);
            SetBlink(Mathf.SmoothStep(0,1,t/.065f)*Mathf.SmoothStep(1,0,(t-.09f)/.11f));
        }

        internal void FaceReaction(TrialReport report,Vector3 ball,Vector3 velocity,float clock)
        {
            // A real head contact holds both lids shut through the initial recoil.
            if (report.contacted && !report.passed && report.bodyPart=="头部")
            {
                float age=clock-report.contactTime+report.contactTailSeconds;
                SetBlink(Mathf.SmoothStep(1,0,(age-.076f)/.151f));
                return;
            }
            float close=0;
            if (clock>=0 && !report.contacted && !report.landed && report.drill=="COL-003")
            {
                // Estimate entry into the head-sized envelope, not the preset
                // contact time. A step clear of the shot leaves the eyes open.
                var relative=ball-head.TransformPoint(0,.018f,.015f);
                float speed2=velocity.sqrMagnitude;
                float approach=-Vector3.Dot(relative,velocity);
                if (speed2>.25f && approach>0 && relative.sqrMagnitude<4)
                {
                    float t=approach/speed2;
                    float miss=(relative+velocity*t).magnitude;
                    float radius=VolleyBall.Radius+.112f;
                    float eta=t-Mathf.Sqrt(Mathf.Max(0,radius*radius-miss*miss)/speed2);
                    close=Mathf.SmoothStep(1,0,(eta-.012f)/.074f)
                        *Mathf.SmoothStep(1,0,(miss-radius)/.045f);
                }
            }
            // A last-moment arm interception releases the squint smoothly.
            SetBlink(Mathf.Max(close,EyeClosure-TrainingTrial.Dt/.11f));
        }
    }
}
