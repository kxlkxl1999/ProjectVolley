using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        internal float AttackSide => IsAttack && strikingLeft ? -1 : 1;
        internal bool SingleReach => IsSet && settingForm==SettingForm.Single;
        internal bool PowerReach => powerStroke.Active;
        // Once a distant rescue trails the set by more than 60 ms,
        // the falling ball has left the calibrated full-reach pose.
        internal bool LateReach => IsAttack && stretch && swingStart>=0 &&
            Report.clickTime>=Report.jumpTime && swingStart+AttackLead+Dt-Report.predictedTime>.060f;

        // A late swing can pass through its full reach after the feed has
        // already gone by. Ease into the actual command's clock on input.
        internal float AirSwing => IsAttack && swingStart>=0 ?
            Mathf.Lerp(-Remaining,Clock-swingStart-AttackLead-Dt,Ease(Clock-Report.clickTime,0,.066f)) :
            -Remaining;
    }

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
            internal Vector3 accumulated, externalMoment;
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

            // Integrated r x v about the moving COM in the launch frame.
            // On both courts use the full tensor. A reach to one side
            // couples the pitch, roll and yaw of the airborne body.
            internal Vector3 Difference(FlightFrame previous,Vector3 desired,bool sand=false)
            {
                var swept=Vector3.zero;
                var inertia=Vector3.zero;
                var products=Vector3.zero;
                for (int j=0;j<radius.Length;j++)
                {
                    Vector3 r=radius[j],p=previous.radius[j],m=.5f*(p+r);
                    swept+=Mass[j]*Vector3.Cross(p,r);
                    inertia+=Mass[j]*(m.sqrMagnitude*Vector3.one-Vector3.Scale(m,m));
                    products-=Mass[j]*new Vector3(m.y*m.z,m.z*m.x,m.x*m.y);
                }
                var delta=TrainingTrial.Dt*desired-swept;
                var x=new Vector3(inertia.x,products.z,products.y);
                var y=new Vector3(products.z,inertia.y,products.x);
                var z=new Vector3(products.y,products.x,inertia.z);
                var yz=Vector3.Cross(y,z);
                var offset=(delta.x*yz+delta.y*Vector3.Cross(z,x)+delta.z*Vector3.Cross(x,y))/
                    Mathf.Max(1e-8f,Vector3.Dot(x,yz));
                var degrees=offset*Mathf.Rad2Deg;
                if(sand)
                {
                    // Yaw has much less inertia than pitch and roll.
                    // A quick arm change should not use up the entire
                    // correction budget and unbalance the other axes.
                    var change=Vector3.ClampMagnitude(new Vector3(degrees.x,0,degrees.z),TrainingTrial.Dt*255);
                    change.y=Mathf.Clamp(degrees.y,-TrainingTrial.Dt*320,TrainingTrial.Dt*320);
                    return change;
                }
                return Vector3.ClampMagnitude(degrees,TrainingTrial.Dt*270);
            }
        }

        private FlightFrame priorFlight=new FlightFrame(),currentFlight=new FlightFrame();
        private int flightStamp=-1;
        private Vector3 jumpCentre,jumpOffset,jumpRecoil,jumpMoment;

        internal void FlightRecoil(Vector3 change,Vector3 point,float tail)
        {
            // Same nominal 77 kg player as the beach rig. Change is the
            // ball's incoming minus outgoing velocity at this contact.
            const float ballToBody=.27f/77f;
            var kick=change*ballToBody;
            jumpRecoil+=kick;
            jumpOffset+=kick*tail;
            jumpMoment+=Quaternion.Inverse(launchPose.facing)*Vector3.Cross(point-root.TransformPoint(BodyCentre()),kick);
        }

        private void SettleFlightCentre()
        {
            var residual=jumpCentre-BodyCentre();
            if (residual.sqrMagnitude<1e-12f) return;
            // The arms and their sockets keep the calibrated swept path.
            // Translate the other 65% of the body mass as one assembly.
            const float movingMass=.25f+.08f+2*(.05f+.0725f+.03f+.0075f);
            var shift=Vector3.ClampMagnitude(residual/movingMass,.004f);
            var remainder=residual-movingMass*shift;
            if (remainder.sqrMagnitude>1e-12f) TranslatePose(remainder,false);
            hips.localPosition+=shift;
            trunk.localPosition+=shift;
            head.localPosition+=shift;
            neckBone.localPosition+=shift;
            var chest=Quaternion.Inverse(trunk.localRotation)*shift;
            for (int i=0;i<2;i++)
            {
                var leg=limbs[i];
                leg.thigh.localPosition+=shift;
                leg.calf.localPosition+=shift;
                leg.shoe.localPosition+=shift;
                nextFrame.shoulders[i]-=chest;
            }
        }

        private static void SpinLink(Transform node,Vector3 centre,Quaternion turn)
        {
            node.SetLocalPositionAndRotation(centre+turn*(node.localPosition-centre),turn*node.localRotation);
        }

        private void BalanceInAir(TrainingTrial t,Vector3 centre,float elapsed,float duration,
            bool loose,bool block)
        {
            if (flightStamp!=t.PoseStep)
            {
                var swap=priorFlight;
                priorFlight=currentFlight;
                currentFlight=swap;
                flightStamp=t.PoseStep;
                currentFlight.externalMoment=jumpMoment;
            }
            var axes=Quaternion.Inverse(launchPose.facing)*root.rotation;
            currentFlight.Read(this,centre,axes);
            // Reference angular momentum per unit mass (m²/s). A trailing
            // plant loads the hips differently from a stationary extension.
            // Use the actual lateral plant to counterbalance moving blocks.
            var plant=.5f*(launchPose.links[0].foot+launchPose.links[1].foot)-launchPose.pelvis;
            float through=t.AirSwing;
            var drive=Vector3.right*Mathf.Clamp(.035f+.21f*plant.z,-.1f,.065f);
            var finish=drive;
            if (block || t.IsSet)
            {
                // Spread the overhead extension over the time available
                // between takeoff, the reach window and the landing.
                float rise=Mathf.Clamp(elapsed-through,.19f,.55f);
                float fall=Mathf.Clamp(duration-rise,.18f,.6f);
                float travel=block ? Mathf.Clamp(.024f+.23f*plant.z,.028f,.045f) : t.SingleReach ? .048f : .041f;
                drive=Vector3.right*(travel/rise);
                drive.z=-.44f*plant.x;
                drive.y=-.12f*drive.z;
                finish=Vector3.right*((block ? -.029f : -.022f)/fall);
            }
            else if (!loose)
            {
                // The off arm and the windup change sides together. Only
                // a committed power stroke continues into the full sweep.
                float entry=Mathf.Clamp(.33f*plant.z,-.125f,.08f);
                float side=t.AttackSide;
                drive=t.ServeJump ? new Vector3(.05f+entry,.022f,.026f) :
                    new Vector3(.057f+entry,.017f*side,.066f*side);
                finish=t.PowerReach ? new Vector3(.066f,-.009f*side,-.045f*side) :
                    new Vector3(0,0,-.030f*side);
            }
            // Keep the launch momentum through a late reaching attempt.
            // The ball may already be below the hand. Only a collision
            // supplies an impulse. Resume from the actual previous tilt,
            // including any unwinding towards the original strike time.
            bool late=t.LateReach;
            // A late toss can still be clear of both hands at the planned
            // hit time. Carry launch momentum until a real impulse arrives.
            var target=late || t.ServeJump ? drive : Vector3.Lerp(drive,finish,Ramp(through,-.008f,.016f));
            var increment=currentFlight.Difference(priorFlight,target+currentFlight.externalMoment);
            var before=priorFlight.accumulated;
            var gain=new Vector3(.94f,.86f,.92f);
            if (late && t.Clock==t.Report.clickTime)
                before=Vector3.Scale(before,gain)*Ramp(Mathf.Abs(t.Remaining+TrainingTrial.Dt),.023f,.096f);
            var turn=before+increment*Ramp(elapsed,0,.021f);
            // The pose is calibrated at full reach. Reset the reference
            // only inside the zero-weight part of that window.
            if (!loose && !late && !t.ServeJump && Mathf.Abs(through)<TrainingTrial.Dt*.75f) turn=Vector3.zero;
            turn.x=Mathf.Clamp(turn.x,-15,15);
            turn.y=Mathf.Clamp(turn.y,-17,17);
            turn.z=Mathf.Clamp(turn.z,-8,8);
            currentFlight.accumulated=turn;
            // Jump serves carry the full windup past the toss. Start easing
            // the accumulated tilt earlier so the return doesn't whip the
            // hitting palm a second time just before landing.
            float freedom=Ramp(duration-elapsed,.016f,t.ServeJump ? .30f : loose ? .20f : .176f);
            if (!loose && !late && !t.ServeJump) freedom*=Ramp(Mathf.Abs(through),.023f,.096f);
            var angles=(late ? turn : Vector3.Scale(turn,gain))*freedom;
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
