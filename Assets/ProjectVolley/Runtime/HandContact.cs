using UnityEngine;

namespace ProjectVolley
{
    // Double-buffered samples of the posed skin. The two sides never share a
    // contact surface across the gap between the hands. Positions are in metres.
    internal sealed class HandSurface
    {
        internal const int PadCount=12, DigitCount=20;
        internal const int Wrist=PadCount+DigitCount;
        internal readonly Vector3[] centres=new Vector3[Wrist+10];
        internal static readonly float[] radii = {
            .020f,.021f,.020f, .020f,.020f,.020f,
            .017f,.017f,.017f, .013f,.013f,.013f,
            .0138f,.0128f,.0112f,.0100f, .0112f,.0104f,.0091f,.0082f,
            .0116f,.0107f,.0094f,.0084f, .0109f,.0101f,.0089f,.0080f,
            .0095f,.0089f,.0077f,.0070f,
            .033f,.038f,.036f,.038f,.042f,.046f,.050f,.053f,.051f,.049f
        };
    }

    public sealed partial class AthleteView
    {
        private sealed partial class HandRig
        {
            private static readonly float[] tips = { .018f,.013f,.014f,.013f,.010f };
            internal void ContactSkin(Vector3 elbow,HandSurface dst)
            {
                var p = dst.centres;
                var origin = Palm.position;
                var f = Palm.forward;
                var x = Palm.right;
                var y = Palm.up;
                // The palm is wider at the knuckles. Sample the two fleshy
                // sides as well as the centre to retain glancing edge hits.
                for (int j=0;j<4;j++)
                {
                    Vector3 centre = origin+f*(.004f+.022f*j);
                    float half = .012f+.004f*j;
                    p[3*j]=centre-x*half-y*.002f;
                    p[3*j+1]=centre;
                    p[3*j+2]=centre+x*half-y*.002f;
                }
                for (int d=0;d<5;d++)
                {
                    int b=3*d+1, k=HandSurface.PadCount+4*d;
                    p[k]=bones[b].position;
                    p[k+1]=bones[b+1].position;
                    p[k+2]=bones[b+2].position;
                    p[k+3]=p[k+2]+bones[b+2].forward*tips[d];
                }
                // Sleeve, tape and taper follow BuildBareArm's skin rings.
                for (int i=0;i<10;i++)
                    p[HandSurface.Wrist+i]=Vector3.Lerp(origin,elbow,i/9f);
            }
        }

        internal void ContactSkin(HandSurface left,HandSurface right)
        {
            limbs[0].grip.ContactSkin(limbs[0].fore.position,left);
            limbs[1].grip.ContactSkin(limbs[1].fore.position,right);
        }
    }

    internal sealed partial class TrainingTrial
    {
        private readonly HandSurface[] skin = {
            new HandSurface(),new HandSurface(),new HandSurface(),new HandSurface()
        };

        // Bound a directed hit by the work a moving contact can do. The
        // hand may add energy in court coordinates. In the instantaneous
        // frame of the moving patch a single rebound cannot create it.
        // Treat the volleyball as a thin shell (I / m = 2 r² / 3).
        private static void LimitStroke(TrialReport r,ref Vector3 launch,ref Vector3 spin)
        {
            const float inertia=(2f/3)*VolleyBall.Radius*VolleyBall.Radius;
            r.requestedLaunch=launch;
            r.requestedSpin=spin;
            var relative=launch-r.surfaceVelocity;
            var before=r.incoming-r.surfaceVelocity;
            r.correctedClosingSpeed=Mathf.Max(0,-Vector3.Dot(relative,r.surfaceNormal));
            relative+=r.surfaceNormal*r.correctedClosingSpeed;
            float budget=before.sqrMagnitude+inertia*r.spinAtTouch.sqrMagnitude;
            float cost=relative.sqrMagnitude+inertia*spin.sqrMagnitude;
            r.relativeSpeedScale=cost>budget ? Mathf.Sqrt(budget/cost) : 1;
            if (r.correctedClosingSpeed>0 || r.relativeSpeedScale<1)
                launch=r.surfaceVelocity+relative*r.relativeSpeedScale;
            spin*=r.relativeSpeedScale;
            r.launchSpin=spin;
        }

        // A soft, off-centre contact also turns the ball. Find a
        // centre of pressure on adjacent, closing pads. Interpolate
        // only as far as needed to minimise the eccentricity about
        // the requested impulse, then apply the remaining moment.
        private Vector3 FingerRoll(ArmPose now,SkinHit hit,Vector3 centre,Vector3 launch)
        {
            var a=(hit.left ? last.left : last.right).centres;
            var b=(hit.left ? now.left : now.right).centres;
            var impulse=launch-Report.incoming;
            var best=Vector3.Cross(Report.surfaceNormal,impulse);
            const float r=VolleyBall.Radius;
            for(int pass=0;pass<3;pass++)
            {
                for(int j=0;j<HandSurface.Wrist;j++)
                {
                    var offset=centre-Vector3.Lerp(a[j],b[j],hit.at);
                    float width=r+HandSurface.radii[j]+.022f;
                    if(offset.sqrMagnitude>width*width ||
                        Vector3.Dot(offset,b[j]-a[j]-Dt*Report.incoming)<=0)continue;
                    var change=Vector3.Cross(offset.normalized,impulse)-best;
                    if(change.sqrMagnitude<.000001f)continue;
                    best+=Mathf.Clamp01(-Vector3.Dot(change,best)/change.sqrMagnitude)*change;
                }
            }
            return Report.spinAtTouch-1.5f/r*Vector3.ClampMagnitude(best,.196f*impulse.magnitude);
        }

        private struct SkinHit
        {
            internal float at, radius;
            internal int probe;
            internal bool left, body;
            internal Vector3 centre, velocity;
            internal bool paired;
            internal Vector3 otherCentre,otherVelocity;
            internal int otherProbe;
            private static readonly string[] Fingers={"拇指","食指","中指","无名指","小指"};
            private static readonly string[] Links={"根部","中段","末节","指尖"};
            internal string Region()
            {
                if (body) return BodySurface.Region(probe);
                string side=left ? "左" : "右";
                if (probe<HandSurface.PadCount) return side+"手掌";
                if (probe>=HandSurface.Wrist) return side+(probe==HandSurface.Wrist ? "手腕" : "前臂");
                int i=probe-HandSurface.PadCount;
                return side+Fingers[i/4]+Links[i%4];
            }
        }

        // A block can still brush a second real fingertip later in this
        // tick or on the way out. Use only the unconsumed motion segment.
        private void ContinueBlock(Vector3 start,ArmPose now)
        {
            float progress=0;
            if (Report.contactTime==Clock)
            {
                start=Report.contactPoint;
                progress=1-Report.contactTailSeconds/Dt;
                if (progress>=.99999f) return;
            }
            if (FirstSurface(start,now,out var hit,out var point,progress:progress))
                Deflect(point,hit,now,progress);
        }

        // One fingertip starts the collision. The ball and fingers also
        // yield over a small patch during a block. Opposing edges of two
        // hands can support one ball; a lone fingertip still deflects it.
        private Vector3 BlockRebound(ArmPose now,SkinHit hit,Vector3 centre,ref Vector3 spin)
        {
            Vector3 force=Vector3.zero, surface=Vector3.zero;
            float total=0;
            var v=Report.incoming;
            float close=Mathf.Max(0,Vector3.Dot(hit.velocity-v,Report.surfaceNormal));
            float yieldDepth=Mathf.Clamp(.002f*close,.004f,.018f);
            for (int side=0;side<2;side++)
            {
                var a=(side==0 ? last.left : last.right).centres;
                var b=(side==0 ? now.left : now.right).centres;
                for (int i=0;i<HandSurface.Wrist;i++)
                {
                    var axis=centre-Vector3.Lerp(a[i],b[i],hit.at);
                    float gap=axis.magnitude-VolleyBall.Radius-HandSurface.radii[i];
                    if (gap>=yieldDepth) continue;
                    var moving=(b[i]-a[i])/Dt;
                    var n=axis.normalized;
                    float load=Mathf.Max(0,Vector3.Dot(moving-v,n))*Mathf.Clamp01(1-gap/yieldDepth);
                    if (load>0) Report.blockContacts++;
                    surface+=load*moving;
                    force+=load*n;
                    total+=load;
                }
            }
            var normal=total>1e-4f ? force.normalized : Report.surfaceNormal;
            var velocity=total>1e-4f ? surface/total : hit.velocity;
            var initialSpin=Ball.SpinAt(hit.at);
            spin=initialSpin;
            var outgoing=VolleyBall.Rebound(v,velocity,normal,.66f,.32f,ref spin);
            // Two closing hands can have an opening *average* velocity.
            // If the patch cannot release the first fingertip, resolve just
            // its real impact. Re-sweep later contacts in ContinueBlock.
            if (Report.blockContacts>1 && Vector3.Dot(outgoing-hit.velocity,Report.surfaceNormal)<0)
            {
                normal=Report.surfaceNormal;
                velocity=hit.velocity;
                spin=initialSpin;
                outgoing=VolleyBall.Rebound(v,velocity,normal,.66f,.32f,ref spin);
            }
            Report.blockNormal=normal;
            Report.blockVelocity=velocity;
            return outgoing;
        }

        private SkinHit SweepSkin(Vector3 start,bool left,ArmPose now,bool strikingPalm=false,float progress=0)
        {
            var previous = (left ? last.left : last.right).centres;
            var current = (left ? now.left : now.right).centres;
            var travel=Ball.SweepEnd-start;
            var hit = new SkinHit { at=float.PositiveInfinity,left=left };
            float palmAt=float.PositiveInfinity;
            // A yielding fingertip is still compressed for the next few
            // milliseconds. Keep the adjacent palm and forearm collidable.
            bool yielding=yieldingFingers && left==(saveHand<0) && Clock-Report.contactTime<.025f;
            for (int i=0; i<current.Length; i++)
            {
                if (yielding && i>=HandSurface.PadCount && i<HandSurface.Wrist) continue;
                // Palm probes are visited first. A loaded hand and the
                // adjacent wrist tape can compress against the same ball
                // together. Never favour a palm that didn't actually hit.
                if (i==HandSurface.Wrist && strikingPalm && hit.probe<HandSurface.PadCount)
                    palmAt=hit.at;
                float radius = HandSurface.radii[i];
                var from=Vector3.Lerp(previous[i],current[i],progress);
                if (Vector3.Dot(start-from,travel-(current[i]-from))>=0) continue;
                float t = PalmTime(start,from,current[i],radius);
                if (t>=hit.at) continue;
                if (i>=HandSurface.Wrist && i<=HandSurface.Wrist+1 && (palmAt-t)*Dt<=.001f)
                    continue;
                hit.at=t;
                hit.probe=i;
                hit.radius=radius;
                hit.centre=Vector3.Lerp(from,current[i],t);
                hit.velocity=(current[i]-previous[i])/Dt;
            }
            return hit;
        }

    }
}
