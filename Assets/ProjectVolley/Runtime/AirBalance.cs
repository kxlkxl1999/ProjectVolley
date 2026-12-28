using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // The animation describes relative limb motion. During a jump it
        // cannot independently turn *every* segment in the same direction.
        // Use the same mass distribution as BodyCentre to estimate the
        // compensating rotation, once per simulation step. This is a soft
        // constraint: protect the strike frame and the landing footprint.
        private sealed class FlightFrame
        {
            internal readonly Vector3[] radius = new Vector3[16];
            internal Vector3 accumulated;
            internal void Read(AthleteView body,Vector3 centre,Quaternion axes)
            {
                radius[0]=axes*(body.hips.localPosition-centre);
                radius[1]=axes*(body.head.localPosition-centre);
                for (int i=0;i<2;i++)
                {
                    var limb=body.limbs[i];
                    var ankle=limb.calf.localPosition+limb.calf.localRotation*Vector3.up*limb.calf.localScale.y;
                    int j=2+7*i;
                    radius[j]=axes*(limb.upper.localPosition-centre);
                    radius[j+1]=axes*(limb.fore.localPosition-centre);
                    radius[j+2]=axes*(limb.hand.localPosition-centre);
                    radius[j+3]=axes*(limb.thigh.localPosition-centre);
                    radius[j+4]=axes*(limb.calf.localPosition-centre);
                    radius[j+5]=axes*(ankle-centre);
                    radius[j+6]=axes*(limb.shoe.localPosition-centre);
                }
            }

            private static readonly float[] Mass={.25f,.08f,
                .139f,.022f,.014f,.05f,.0725f,.03f,.0075f,
                .139f,.022f,.014f,.05f,.0725f,.03f,.0075f};

            // Integrated r x v and diagonal inertia about the moving COM
            // in the launch frame. The world-space root translation cancels.
            internal Vector3 Difference(FlightFrame previous,Vector3 desired)
            {
                var swept=Vector3.zero;
                var inertia=Vector3.zero;
                for (int j=0;j<radius.Length;j++)
                {
                    Vector3 r=radius[j],p=previous.radius[j],m=.5f*(p+r);
                    swept+=Mass[j]*Vector3.Cross(p,r);
                    inertia+=Mass[j]*(m.sqrMagnitude*Vector3.one-Vector3.Scale(m,m));
                }
                var delta=TrainingTrial.Dt*desired-swept;
                var offset=new Vector3(delta.x/inertia.x,delta.y/inertia.y,delta.z/inertia.z);
                return Vector3.ClampMagnitude(offset*Mathf.Rad2Deg,TrainingTrial.Dt*215);
            }
        }

        private FlightFrame priorFlight=new FlightFrame(),currentFlight=new FlightFrame();
        private int flightStamp=-1;

        private static void SpinLink(Transform node,Vector3 centre,Quaternion turn)
        {
            node.SetLocalPositionAndRotation(centre+turn*(node.localPosition-centre),turn*node.localRotation);
        }

        private void BalanceInAir(TrainingTrial t,Vector3 centre,float elapsed,float duration,float running,
            bool loose,bool block)
        {
            if (flightStamp!=t.PoseStep)
            {
                var swap=priorFlight;
                priorFlight=currentFlight;
                currentFlight=swap;
                flightStamp=t.PoseStep;
            }
            var axes=Quaternion.Inverse(launchPose.facing)*root.rotation;
            currentFlight.Read(this,centre,axes);
            // A loaded running approach turns the torso back as the knees
            // rise. A stationary extension starts with a little forward turn.
            // A foot set ahead of the pelvis gives a different takeoff
            // moment from a trailing one. Approximate the contribution of
            // the lower limbs while they fold back under the launch point.
            float sole=.5f*(launchPose.links[0].foot.z+launchPose.links[1].foot.z)-launchPose.pelvis.z;
            float entry=Mathf.Clamp(.014f+.33f*sole,-.105f,.128f);
            // The take-off impulse for the overhead reach includes the
            // forward rotation of both raised arms. Share it across the
            // flight instead of pitching the torso just before contact.
            float initial=loose ? Mathf.Lerp(.042f,-.04f,running) :
                block || t.IsSet ? .12f : t.ServeJump ? Mathf.Clamp(entry,-.042f,.012f) : entry;
            float through=-t.Remaining;
            float target=loose ? initial : Mathf.Lerp(initial,block || t.IsSet ? -.072f : -.012f,
                Ramp(through,-.008f,.016f));
            var increment=currentFlight.Difference(priorFlight,Vector3.right*target);
            var turn=priorFlight.accumulated+increment*Ramp(elapsed,0,.027f);
            // Accumulation is relative to an unturned pose at the instant
            // of the scheduled strike. Do not change the reach test or wait
            // for contact to finish a swing.
            if (!loose && Mathf.Abs(through)<TrainingTrial.Dt*.75f) turn=Vector3.zero;
            turn.x=Mathf.Clamp(turn.x,-15,15);
            turn.y=Mathf.Clamp(turn.y,-9,9);
            turn.z=Mathf.Clamp(turn.z,-8,8);
            currentFlight.accumulated=turn;
            float freedom=Ramp(duration-elapsed,.021f,.23f);
            if (!loose) freedom*=Ramp(Mathf.Abs(through),.035f,.151f);
            var angles=Vector3.Scale(turn,new Vector3(.83f,.54f,.65f))*freedom;
            var q=Quaternion.Inverse(axes)*Quaternion.Euler(angles)*axes;
            SpinLink(hips,centre,q);
            SpinLink(trunk,centre,q);
            SpinLink(head,centre,q);
            for (int i=0;i<2;i++)
            {
                var l=limbs[i];
                SpinLink(l.shoulder,centre,q);
                SpinLink(l.upper,centre,q);
                SpinLink(l.fore,centre,q);
                SpinLink(l.hand,centre,q);
                SpinLink(l.thigh,centre,q);
                SpinLink(l.calf,centre,q);
                SpinLink(l.shoe,centre,q);
                palmOffset[i]=root.TransformDirection(q*root.InverseTransformDirection(palmOffset[i]));
            }
        }
    }
}
