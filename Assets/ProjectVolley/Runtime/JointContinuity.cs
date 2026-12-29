using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // The root is a player frame, not a bone. All cached axes are in this
        // frame. Keep two samples so Refresh / camera changes never advance
        // a temporal constraint twice in the same physics tick.
        private sealed class JointFrame
        {
            internal readonly Vector3[] knees = new Vector3[2];
            internal readonly Vector3[] elbows = new Vector3[2];
            internal readonly Vector3[] bends = new Vector3[2];
            internal readonly Quaternion[] hands = new Quaternion[2];
            internal readonly Vector3[] forearms = new Vector3[2];
            internal readonly Vector3[] spans = new Vector3[2];
            internal readonly Vector3[] shoulders = new Vector3[2];
            internal Quaternion neck;
        }

        private JointFrame lastFrame = new JointFrame(), nextFrame = new JointFrame();
        private int frameStep;

        internal void ResetArticulation() => frameStep = -1;

        // Carry the common hinge through extension. The direction of a
        // segment alone cannot identify its roll, especially near -Y.
        private static Vector3 Hinge(Vector3 u, Vector3 v, Vector3 relaxed, Vector3 last,
            float turn, bool initial)
        {
            Vector3 axis = (u+v).normalized;
            if (axis.sqrMagnitude<.5f) axis = u;
            var projected = Vector3.ProjectOnPlane(initial ? relaxed : last,axis).normalized;
            if (projected.sqrMagnitude<.5f) projected = Vector3.ProjectOnPlane(relaxed,axis).normalized;
            if (projected.sqrMagnitude<.5f)
                projected = Vector3.Cross(axis,Mathf.Abs(axis.y)<.88f?Vector3.up:Vector3.right).normalized;
            var bend = Vector3.Cross(u,v);
            float certainty = Mathf.SmoothStep(0,1,(bend.magnitude-.04f)/.23f);
            if (certainty<=0) return projected;
            float angle = Vector3.SignedAngle(projected,bend,axis);
            float budget = initial ? 180 : turn*TrainingTrial.Dt;
            return Quaternion.AngleAxis(Mathf.Clamp(angle*certainty,-budget,budget),axis)*projected;
        }

        private static Quaternion LegFrame(Vector3 axis,Vector3 hinge)
        {
            var back = Vector3.Cross(hinge,axis);
            return Quaternion.LookRotation(back,axis);
        }

        private void FinishLeg(int index,bool first)
        {
            var leg = limbs[index];
            var u = leg.thigh.localRotation*Vector3.up;
            var v = leg.calf.localRotation*Vector3.up;
            Vector3 side = hips.localRotation*Vector3.right;
            var hinge = Hinge(u,v,side,lastFrame.knees[index],620,first);
            leg.thigh.localRotation = LegFrame(u,hinge);
            leg.calf.localRotation = LegFrame(v,hinge);
            nextFrame.knees[index] = hinge;
        }

        // Resolve flexion and side deviation separately. A single circular
        // cone permits the little finger to fold toward the outside of the
        // forearm as far as the palm can fold toward the inside.
        private static Quaternion WristEnvelope(Vector3 forearm,Quaternion rotation)
        {
            var relative = Quaternion.Inverse(rotation)*forearm;
            float flex = Mathf.Atan2(relative.y,relative.z);
            float side = Mathf.Asin(Mathf.Clamp(relative.x,-1,1));
            const float pitch = 69*Mathf.Deg2Rad, yaw = 27*Mathf.Deg2Rad;
            float budget = Mathf.Sqrt(flex*flex/(pitch*pitch)+side*side/(yaw*yaw));
            if (budget<=1) return rotation;
            flex /= budget;
            side /= budget;
            float k=Mathf.Cos(side);
            var desired = new Vector3(Mathf.Sin(side),k*Mathf.Sin(flex),k*Mathf.Cos(flex));
            return rotation*Quaternion.FromToRotation(desired,relative);
        }

        // A hand may pass through the line of a nearly extended elbow
        // as the arm unwinds. Transport the existing bend around the
        // shoulder-to-wrist axis. Renew the pole as the elbow flexes,
        // without mirroring the elbow across the whole reach in one tick.
        private void CarryBeachBend(int index,Vector3 shoulder,ref Vector3 elbow,ref Vector3 wrist)
        {
            var old=lastFrame.spans[index];
            var prior=lastFrame.bends[index];
            var reach=wrist-shoulder;
            if(old.sqrMagnitude<.005f || reach.sqrMagnitude<.005f)return;
            var axis=reach.normalized;
            var hinge=Vector3.ProjectOnPlane(elbow-shoulder,axis);
            var carried=Quaternion.FromToRotation(old,reach)*prior;
            var pole=hinge.normalized;
            if(carried.sqrMagnitude>.00004f)
            {
                float limit=Mathf.Lerp(24,10,Ramp(hinge.magnitude,.028f,.137f));
                float turn=Vector3.SignedAngle(carried,hinge,axis);
                if(Mathf.Abs(turn)>limit)
                    pole=Quaternion.AngleAxis(Mathf.Sign(turn)*limit,axis)*carried.normalized;
            }
            // Limit the rate of straightening in angle space. A linear
            // wrist blend can use up the final 35 degrees in one frame.
            float before=Mathf.Atan2(2*prior.magnitude,old.magnitude);
            float angle=Mathf.Atan2(2*hinge.magnitude,reach.magnitude);
            const float step=TrainingTrial.Dt*994*Mathf.Deg2Rad;
            if(Mathf.Abs(before-angle)>step)
            {
                float half=Mathf.MoveTowards(before,angle,step);
                wrist=shoulder+axis*(.63f*Mathf.Cos(half));
                elbow=Vector3.Lerp(shoulder,wrist,.51f)+pole*(.315f*Mathf.Sin(half));
            }
            else elbow+=pole*hinge.magnitude-hinge;
        }

        private readonly HandSurface sandHand=new HandSurface();

        // A splayed fingertip can reach the sand while the centre of
        // the wrist is still clear. Rotate the complete chain at the
        // shoulder to keep the palm bend and link lengths unchanged.
        private void BraceSandHand(int index,Vector3 shoulder,ref Vector3 elbow,ref Vector3 wrist,ref Quaternion direction)
        {
            if(root.position.y+wrist.y>.236f) return;
            var arm=limbs[index];
            arm.hand.SetLocalPositionAndRotation(wrist,direction);
            arm.grip.ContactSkin(root.TransformPoint(elbow),sandHand);
            int lowest=0;
            float distance=float.PositiveInfinity;
            for(int j=0;j<=HandSurface.Wrist;j++)
            {
                float gap=sandHand.centres[j].y-HandSurface.radii[j];
                if(gap<distance){distance=gap;lowest=j;}
            }
            float rise=GaitMotion.Margin(-.002f-distance,.009f);
            if(rise<=0)return;
            var reach=root.InverseTransformPoint(sandHand.centres[lowest])-shoulder;
            var axis=Vector3.Cross(reach,Vector3.up);
            var q=Quaternion.AngleAxis(Mathf.Min(9,rise*Mathf.Rad2Deg/Mathf.Max(.175f,axis.magnitude)),axis);
            elbow=shoulder+q*(elbow-shoulder);
            wrist=shoulder+q*(wrist-shoulder);
            direction=q*direction;
        }

        private void FinishArm(int index,bool first,bool beach=false)
        {
            var arm = limbs[index];
            var hand = arm.hand;
            var shoulder = arm.upper.localPosition;
            var elbow = arm.fore.localPosition;
            var wrist = hand.localPosition;
            var direction = hand.localRotation;
            float radius = palmOffset[index].magnitude;
            var palm = wrist + root.InverseTransformDirection(palmOffset[index]);

            // A hand target is a contact centre, not an independent wrist.
            // Rebuild the wrist behind it, using the same outgoing forearm
            // as the fingers. Any correction pivots around the real hit.
            for (int n=0;n<4;n++)
            {
                var forearm = (wrist-elbow).normalized;
                direction = WristEnvelope(forearm,hand.localRotation);
                if (!first)
                {
                    // Measure wrist speed in the forearm frame. An arm
                    // moving rapidly overhead must carry its hand with it.
                    var carried = Quaternion.FromToRotation(lastFrame.forearms[index],forearm)*lastFrame.hands[index];
                    direction = Quaternion.RotateTowards(carried,direction,1080*TrainingTrial.Dt);
                    direction = WristEnvelope(forearm,direction);
                    direction = Quaternion.RotateTowards(lastFrame.hands[index],direction,1430*TrainingTrial.Dt);
                }
                var corrected = palm-direction*Vector3.forward*radius;
                if ((corrected-wrist).sqrMagnitude<1e-10f) break;
                wrist = corrected;
                elbow = BendArm(shoulder,wrist,elbow,elbow-shoulder,1);
            }
            var span=wrist-shoulder;
            if (span.sqrMagnitude>.648f*.648f)
            {
                // Share the last centimetres with shoulder protraction.
                // When even that is insufficient, shorten the reach rather
                // than the distance from elbow to hand growing in flight.
                float excess=span.magnitude-.648f;
                float slide=Mathf.Min(.032f,excess*.78f);
                var along=span.normalized;
                arm.shoulder.localPosition=arm.upper.localPosition=shoulder+=slide*along;
                wrist-=(excess-slide)*along;
                palm-=(excess-slide)*along;
                elbow=BendArm(shoulder,wrist,elbow,elbow-shoulder,1);
            }
            if(beach)
            {
                // A zero pad correction can skip the length solve on an
                // overhead reach. Check the final links before posing skin.
                float fore=(wrist-elbow).magnitude;
                if(fore>.329f || fore<.297f)
                    elbow=BendArm(shoulder,wrist,elbow,elbow-shoulder,1);
                if(!first)CarryBeachBend(index,shoulder,ref elbow,ref wrist);
                direction=WristEnvelope((wrist-elbow).normalized,direction);
                BraceSandHand(index,shoulder,ref elbow,ref wrist,ref direction);
                palm=wrist+direction*Vector3.forward*radius;
                nextFrame.bends[index]=Vector3.ProjectOnPlane(elbow-shoulder,wrist-shoulder);
            }
            hand.SetLocalPositionAndRotation(wrist,direction);
            if (radius>0) palmOffset[index] = root.TransformDirection(palm-wrist);
            nextFrame.hands[index] = direction;
            var u = elbow-shoulder;
            var v = wrist-elbow;
            nextFrame.forearms[index] = v.normalized;
            nextFrame.spans[index] = wrist-shoulder;
            nextFrame.shoulders[index] = Quaternion.Inverse(trunk.localRotation)*(shoulder-trunk.localPosition);
            var hinge = Hinge(u.normalized,v.normalized,arm.fore.localRotation*Vector3.forward,
                lastFrame.elbows[index],1060,first);
            nextFrame.elbows[index] = hinge;
            // Both skin sections share the same pole. Moving a pole does
            // not move a hand or change a collision proxy.
            arm.fore.localPosition = elbow;
            arm.upper.localScale = new Vector3(1,u.magnitude,1);
            arm.fore.localScale = new Vector3(1,v.magnitude,1);
            arm.upper.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(hinge,u),u);
            arm.fore.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(hinge,v),v);
        }

        // At full extension the upper arms can brush the temple. Follow a
        // unilateral reach with a small lateral inclination at the neck;
        // the hands, their reach and their elbow planes are unaffected.
        internal void MakeRoomForArm(float away=0,bool setting=false)
        {
            float inclination=0;
            for (int i=0;i<2;i++)
            {
                var arm=limbs[i];
                Vector3 from=arm.upper.localPosition, axis=arm.fore.localPosition-from;
                float u=Mathf.Clamp01(Vector3.Dot(head.localPosition-from,axis)/Mathf.Max(.01f,axis.sqrMagnitude));
                // A set brings the raised shoulder past the jaw while the
                // head looks up. Start making space before the cuff passes it.
                float gap=Vector3.Distance(from+u*axis,head.localPosition)-(setting ? .204f : .183f);
                float relief=.5f*(Mathf.Sqrt(gap*gap+.008f*.008f)-gap);
                inclination+=(1-2*i)*Mathf.Min(relief,setting ? .047f : .027f);
            }
            Vector3 pivot=trunk.localPosition+trunk.localRotation*new Vector3(0,.533f,0);
            // Lean away from an approaching hitting shoulder before it
            // passes the ear. Do not yank the hand off its contact line.
            var turn=Quaternion.AngleAxis((away-inclination)*Mathf.Rad2Deg/.184f,trunk.localRotation*Vector3.forward);
            head.localPosition=pivot+turn*(head.localPosition-pivot);
        }

        // Let the inner fist finish coming back before the outer fingers
        // close over it. During a crossover the two wrists arrive at quite
        // different depths. A side-only close sweeps the two sets of
        // curled fingers straight through each other for a few frames.
        private bool JoinPlatform(bool settled=false)
        {
            var l=limbs[0];var r=limbs[1];
            float wrap=Mathf.Min(l.grip.Wrap,r.grip.Wrap);
            if(wrap<=.1f)return false;
            var delta=r.hand.localPosition-l.hand.localPosition;
            float gap=delta.magnitude;
            if(gap>=.35f)return false;
            var axis=(r.hand.localRotation*Vector3.forward+l.hand.localRotation*Vector3.forward)*.5f;
            var across=(r.hand.localRotation*Vector3.up-l.hand.localRotation*Vector3.up)*.5f;
            float blend=Ramp(wrap,.10f,.57f)*Ramp(gap,.35f,.143f)*
                Ramp(axis.sqrMagnitude,.61f,.87f)*Ramp(across.sqrMagnitude,.51f,.85f);
            if(blend<=0)return false;
            axis.Normalize();
            across=Vector3.ProjectOnPlane(across,axis).normalized;
            float width=Vector3.Dot(delta,across);
            float open=Ramp(width,.068f,.132f);
            // Keep the receiving plane centred on the selected ball line.
            float toeIn=(r.hand.localRotation*Vector3.forward-l.hand.localRotation*Vector3.forward).magnitude;
            float fan=.15f*Mathf.Max(0,toeIn-.059f);
            float allowance=Mathf.Max(fan,.076f*Ramp(wrap,1,.39f));
            float mismatch=Mathf.Abs(Vector3.Dot(delta,axis)-.017f);
            float clear=.0695f+Mathf.Min(.095f,allowance+.053f*Ramp(mismatch,.034f,.148f));
            // When a reaching elbow runs out of extension, the wrist
            // stops turning with the original platform. Check its final
            // fan once more, leaving space for the outside little finger.
            if(settled && (toeIn<=.074f || clear<=width || wrap<.4f))return false;
            var target=across*Mathf.Max(width,clear)+axis*Mathf.Lerp(.017f,.025f,open);
            var adjust=.5f*blend*(target-delta);
            for(int i=0;i<2;i++)
            {
                var arm=limbs[i];
                var s=arm.upper.localPosition;
                var wrist=arm.hand.localPosition+(2*i-1)*adjust;
                var e=arm.fore.localPosition;
                var elbow=BendArm(s,wrist,e,e-s,1);
                PlaceArm(arm,s,elbow,wrist);
                arm.hand.localPosition=wrist;
            }
            return true;
        }

        internal void SettleGrip()
        {
            HandRig.AlignThumbs(limbs[0].grip,limbs[1].grip);
            HandRig.CoverFist(limbs[0].grip,limbs[1].grip);
        }

        internal void FinishArticulation(int step,bool deferGrip=false,bool beach=false)
        {
            if (frameStep!=step)
            {
                var swap = lastFrame;
                lastFrame = nextFrame;
                nextFrame = swap;
                frameStep = step;
            }
            bool first = step==0;
            JoinPlatform();
            for (int i=0;i<2;i++)
            {
                FinishLeg(i,first);
                FinishArm(i,first,beach);
            }
            if(beach && JoinPlatform(true))
                for(int i=0;i<2;i++)FinishArm(i,first,true);
            if(!deferGrip)SettleGrip();
            var gaze = Quaternion.Inverse(trunk.localRotation)*head.localRotation;
            gaze = Quaternion.RotateTowards(Quaternion.identity,gaze,78);
            if (!first)
            {
                var start = lastFrame.neck;
                var pursuit = Quaternion.Slerp(start,gaze,1-Mathf.Exp(-32*TrainingTrial.Dt));
                gaze = Quaternion.RotateTowards(start,pursuit,385*TrainingTrial.Dt);
            }
            nextFrame.neck = gaze;
            head.localRotation = trunk.localRotation*gaze;
            PlaceNeck();
        }
    }
}
