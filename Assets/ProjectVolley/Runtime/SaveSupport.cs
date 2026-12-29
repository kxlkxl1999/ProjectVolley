using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // A low save starts from the actual stride. These are court-space
        // measurements taken once on the command, never per camera update.
        private readonly Support saveBase = new Support();
        private struct PushLeg
        {
            internal Vector3 kneeBend, origin, mark, velocity;
            internal Quaternion orientation, planted;
            internal float height, down, leave, unload;
        }
        private readonly PushLeg[] saveFeet = new PushLeg[2];
        private readonly Vector3[] lastChase = new Vector3[2], chaseSpeed = new Vector3[2];
        private Vector3 saveCentre, lastChaseCentre, chaseVelocity;
        private int lastChaseStep = int.MinValue;
        private float pushDuration, meetTime, departSpeed;
        private readonly Vector3[] floorPalm = new Vector3[3];
        private int posted;
        private bool rollInProgress;

        private sealed partial class HandRig
        {
            // A thumb still opposed as it was on the platform would take
            // the whole load. Spread its base into the plane of the palm
            // as the hypothenar edge rolls down onto the heel of the hand.
            internal void BraceThumb(float weight)
            {
                var thumb=bones[1];
                thumb.localRotation=Quaternion.Slerp(thumb.localRotation,
                    Quaternion.Euler(-1,-side*42,side*23),weight);
            }
        }

        internal void TrackChase(int step)
        {
            if (step==lastChaseStep) return;
            bool fresh=step!=lastChaseStep+1 || step==0;
            var centre=root.TransformPoint(BodyCentre());
            chaseVelocity=fresh ? Vector3.zero : (centre-lastChaseCentre)/TrainingTrial.Dt;
            lastChaseCentre=centre;
            for (int i=0;i<2;i++)
            {
                var point=limbs[i].shoe.position;
                chaseSpeed[i]=fresh ? Vector3.zero : (point-lastChase[i])/TrainingTrial.Dt;
                lastChase[i]=point;
            }
            lastChaseStep=step;
        }

        internal void PlantSave(Vector3 dir, Vector3 entry, Vector3 exit,
            float duration, float meet, bool roll, int hand)
        {
            saveBase.Read(this);
            posted=0;
            rollInProgress=roll;
            saveCentre=saveBase.centre;
            chaseVelocity-=entry;
            pushDuration=duration;
            meetTime=meet;
            departSpeed=Mathf.Clamp(loadVelocity,-1.8f,.3f);
            // Continue the swing foot, not a fixed right-footed animation.
            // Leave the other shoe on its existing footprint until then.
            float Gap(int i) => saveBase.links[i].foot.y-SoleHeight(i,saveBase.links[i].sole);
            float free=Gap(1)-Gap(0);
            int lead = Mathf.Abs(free)>.008f ? (free>0?1:0) : roll ? (hand>0?1:0) :
                Vector3.Dot(dir,limbs[1].shoe.position-limbs[0].shoe.position)>0 ? 1:0;
            float travel = .5f*duration*Vector3.Dot(entry+exit,dir);
            float stepTime = Mathf.Min(.141f,duration*.495f);
            for (int i=0;i<2;i++)
            {
                var l=limbs[i];
                var shoe=l.shoe;
                int side=2*i-1;
                Vector3 bend=l.calf.position-.5f*(l.thigh.position+shoe.TransformPoint(Vector3.up*.097f));
                var location=shoe.position;
                float gap=Mathf.Max(0,Gap(i));
                Vector3 speed=Vector3.ProjectOnPlane(chaseSpeed[i],Vector3.up);
                var facing=shoe.rotation;
                var mark=location;
                float down=0;
                float leave=duration;
                bool close=meet<.335f && !roll && entry.magnitude>1.4f;
                if (i==lead && !close)
                {
                    var line=roll ? dir : root.forward;
                    // Put the swing shoe under the moving body. The trailing
                    // leg can then extend without being dragged across court.
                    float step=roll ? .42f : .086f;
                    float forecast=Vector3.Dot(location-root.position,line)+Vector3.Dot(speed,line)*.041f;
                    float reach=Mathf.Max(step,Mathf.Max(forecast,travel-.415f));
                    if (!roll) reach=Mathf.Min(reach,Mathf.Max(step,
                        Mathf.Max(Vector3.Dot(location-root.position,line)+.103f,travel-.512f)));
                    var markGoal=root.position+line*Mathf.Min(reach,travel+.14f)+
                        (roll ? root.forward*.094f : root.right*(side*.184f));
                    // A lateral chase can start a roll with the far shoe
                    // in swing. Brake that foot alongside the loaded leg.
                    // Stepping across the planted ankle would thread one
                    // shin through the other while the pelvis drops.
                    if (roll && side!=hand)
                    {
                        var support=limbs[1-i].shoe.position;
                        var outward=side*root.right;
                        float spacing=Vector3.Dot(markGoal-support,outward);
                        if (spacing<.204f)
                            markGoal=support+.204f*outward;
                    }
                    float amount = gap>.004f ? 1 : Ramp(duration,.12f,.30f);
                    mark=Vector3.Lerp(location,markGoal,amount);
                    down=Mathf.Clamp(stepTime-.017f*Ramp(gap,.023f,.067f),.051f,.157f);
                    facing=root.rotation*Quaternion.Euler(0,side*(roll?31:10),0);
                }
                else if (close)
                {
                    // The running player is already on a planted leg.
                    // Let the swing leg fold behind without striking a
                    // second footprint in front of a lowering pelvis.
                    if (i==lead)
                    {
                        leave=.012f;
                        down=.049f;
                        mark+=speed*.021f;
                    }
                }
                else
                {
                    leave=Mathf.Min(duration*.70f,stepTime+.058f);
                    if (gap>.004f) down=.055f;
                }
                saveFeet[i]=new PushLeg {
                    kneeBend=bend.normalized, origin=location, orientation=shoe.rotation, height=gap,
                    down=down, leave=leave, planted=facing, mark=mark, velocity=Vector3.ClampMagnitude(speed,7),
                    unload=Mathf.Clamp(meet-leave+.021f,.124f,roll ? .16f : .237f)
                };
            }
        }

        private float PushShoe(int i,float time,bool roll,ref Vector3 foot,ref Quaternion shoe)
        {
            float age=time+meetTime;
            var s=saveFeet[i];
            float u=s.down>.001f ? Mathf.Clamp01(age/s.down) : 1;
            float step=u*u*(3-2*u);
            float free=Ramp(age,s.leave,s.leave+s.unload);
            if (free>=1) return 0;
            var planted=Quaternion.Slerp(s.orientation,s.planted,step);
            float pivot=Ramp(age,Mathf.Max(s.down,s.leave-.122f),Mathf.Max(s.down+.079f,s.leave+.058f));
            var rotation=planted*Quaternion.Euler((roll?22:56)*pivot,0,roll?(2*i-1)*20*pivot:0);
            var pos=Vector3.Lerp(s.origin,s.mark,step)+s.velocity*(u*(1-u)*(1-u)*s.down);
            var toe=new Vector3(0,.015f,.181f);
            pos+=planted*toe-rotation*toe;
            rotation=Quaternion.Inverse(root.rotation)*rotation;
            pos=root.InverseTransformPoint(pos);
            float clearance=s.height*(1-step)+.035f*Mathf.Sin(step*Mathf.PI);
            pos.y=SoleHeight(i,rotation)+clearance;
            shoe=Quaternion.Slerp(rotation,shoe,free);
            foot=Vector3.Lerp(pos,foot,free);
            // Unload before the heel is allowed to travel. There is no
            // second push when the free leg sweeps past its old support.
            foot.y=Mathf.Max(foot.y,SoleHeight(i,shoe)+clearance*(1-free)+.049f*Mathf.Sin(free*Mathf.PI));
            return 1-free;
        }
        // A trailing shin travels back while the hip is still high.
        // Waiting until the pelvis is down forces both knees sideways
        // under the fixed thigh/shin lengths. Keep a little flexion as
        // the leg opens so the knee doesn't lock and reverse in a tick.
        private void GuideShin(int i,Vector3 hip,float time,Quaternion heading,ref Vector3 ankle)
        {
            float age=meetTime+time;
            var leg=saveFeet[i];
            var back=heading*Vector3.back;
            bool rear=leg.leave<pushDuration*.9f;
            float advance=Ramp(age,leg.leave,leg.leave+(rear ? .142f : .105f));
            float weight=Ramp(time,.018f,-.115f);
            float drive=Vector3.Dot(ankle-hip,back);
            float trail=rear ? .773f*advance : Mathf.Lerp(drive,.765f,advance);
            float guide=Ramp(age,leg.leave,leg.leave+(rear ? .070f : .023f));
            float margin=trail-drive;
            ankle+=back*(.5f*(margin+Mathf.Sqrt(margin*margin+.0009f))*weight*guide);
            var delta=ankle-hip;
            float length=delta.magnitude;
            const float start=.792f;
            if (length>start)
            {
                float d=length-start;
                float eased=start+.044f*(1-Mathf.Exp(-d/.044f));
                ankle=Vector3.Lerp(ankle,hip+delta*(eased/length),weight);
            }
        }

        // Capture each palm on first loading, not every render frame.
        // The pelvis can roll past it while the elbow folds. The same
        // hand can support again after the forearm clears the knee.
        private Vector3 PostPalm(float time,bool reaching,Vector3 wrist,Quaternion facing)
        {
            int place=reaching ? 1 : time<.79f ? 0 : 2;
            float start=place==0 ? .342f : place==1 ? .515f : .862f;
            float end=place==0 ? .559f : (reaching ? .929f : 1.014f);
            if (time<start || time>=end+.119f) return wrist;
            var heel=facing*new Vector3(0,0,.028f);
            int bit=1<<place;
            if ((posted&bit)==0)
            {
                floorPalm[place]=root.TransformPoint(wrist+heel);
                posted|=bit;
            }
            var held=root.InverseTransformPoint(floorPalm[place])-heel;
            held.y=wrist.y;
            return Vector3.Lerp(held,wrist,Ramp(time,end,end+.119f));
        }

        // As the chest passes over the posted palm, the forearm turns
        // towards the exit. Allow the fingers to swing with it. Near a
        // vertical forearm, the anatomical wrist limit tips them down.
        // Lift the heel of the hand as needed, flexing the elbow so that
        // the distal pads stay above the floor at the same bone lengths.
        private void RollHandSupport(float time,int hand)
        {
            float load=Ramp(time,.459f,.552f)*Ramp(time,.992f,.887f);
            if (load<=0) return;
            var limb=limbs[hand>0 ? 1 : 0];
            var wrist=limb.hand.localPosition;
            var rotation=limb.hand.localRotation;
            var shoulder=limb.upper.localPosition;
            var elbow=limb.fore.localPosition;
            var forward=Vector3.ProjectOnPlane(wrist-elbow,Vector3.up);
            float align=Ramp(forward.magnitude,.016f,.067f);
            if (align>0)
            {
                var open=Quaternion.LookRotation(forward,Vector3.up)*Quaternion.Euler(1,0,0);
                rotation=Quaternion.Slerp(rotation,open,.67f*align*load);
                limb.hand.localRotation=rotation;
            }
            var pole=elbow-.5f*(shoulder+wrist);
            for (int k=0;k<2;k++)
            {
                var final=WristEnvelope((wrist-elbow).normalized,rotation);
                float gap=.019f-wrist.y-.183f*(final*Vector3.forward).y;
                if (gap<=0) break;
                wrist.y+=load*gap;
                elbow=SaveJoint(shoulder,wrist,pole,.314f,.061f);
                PlaceArm(limb,shoulder,elbow,wrist);
                limb.hand.localPosition=wrist;
            }
        }

        // Two finite forces: first let the centre descend over the
        // planted leg, then extend the knee. Meet the free trajectory
        // with its actual velocity. Neither camera nor ball can slow it.
        private float SaveLoad(float age, float duration, float height, float speed)
        {
            float t=Mathf.Min(age,duration);
            float start=saveCentre.y;
            float load=duration*.61f;
            float rise=duration-load;
            float first=(2*(height-start-departSpeed*duration)-(speed-departSpeed)*rise)/(duration*load);
            float second=(speed-departSpeed-first*load)/rise;
            float late=Mathf.Max(0,t-load);
            return start+departSpeed*t+.5f*first*t*t+.5f*(second-first)*late*late;
        }

        // Height of the mass centre as support moves across the outside
        // hip, shoulder, hand and knee. The high part is a shallow arc:
        // allowing the feet to tuck must not pull the body down faster
        // than gravity. Heights and slopes match on every boundary.
        private static float RollMass(float t)
        {
            float Arc(float s) => .334f-4.28f*(s-.477f)*(s-.477f);
            float Join(float a,float b,float start,float finish,float va,float vb)
            {
                float u=Mathf.Clamp01((t-a)/(b-a));
                return Mathf.Lerp(start,finish,u*u*(3-2*u))+
                    u*(1-u)*(b-a)*((1-u)*va-u*vb);
            }
            if (t<.254f) return Join(.131f,.254f,.2783f,.284f,.045f,.09f);
            if (t<.333f) return Join(.254f,.333f,.284f,.290f,.09f,.105f);
            if (t<.409f) return Join(.333f,.409f,.290f,Arc(.409f),.105f,.58208f);
            if (t<.554f) return Arc(t);
            if (t<.599f) return Join(.554f,.599f,Arc(.554f),.292f,-.65912f,0);
            if (t<.664f) return Join(.599f,.664f,.292f,.327f,0,.816f);
            if (t<.743f) return Join(.664f,.743f,.327f,.369f,.816f,.146f);
            return Join(.743f,.868f,.369f,.389f,.146f,.26f);
        }

        // A change in tuck is cheapest while both legs are unloaded.
        // Rotate the intact leg around its hip, keeping the shoulder on
        // the court and sharing the remaining correction with the trunk.
        private void TuckAroundShoulder(float time,float goal)
        {
            float w=Ramp(time,.171f,.26f)*Ramp(time,.579f,.507f);
            if (w<=0) return;
            for (int step=0;step<2;step++)
            {
                var error=goal-BodyCentre().y;
                if (Mathf.Abs(error)<.0005f) break;
                for (int i=0;i<2;i++)
                {
                    var l=limbs[i];
                    var hip=l.thigh.localPosition;
                    var knee=l.calf.localPosition;
                    var foot=l.shoe.localPosition;
                    var lever=Vector3.ProjectOnPlane(.0725f*(knee-hip)+.0375f*(foot-hip),Vector3.up);
                    float load=Mathf.Clamp01((knee.y-.106f)/.13f)*w;
                    float swing=Mathf.Clamp(.36f*error/Mathf.Max(.013f,lever.magnitude),-.128f,.128f);
                    var rotation=Quaternion.AngleAxis(load*swing*Mathf.Rad2Deg,Vector3.Cross(lever,Vector3.up));
                    var ankle=foot+l.shoe.localRotation*Vector3.up*.097f;
                    knee=hip+rotation*(knee-hip);
                    ankle=hip+rotation*(ankle-hip);
                    foot=hip+rotation*(foot-hip);
                    Segment(l.thigh,hip,knee);
                    Segment(l.calf,knee,ankle);
                    l.shoe.SetLocalPositionAndRotation(foot,rotation*l.shoe.localRotation);
                }
            }
        }

        // In a shoulder roll the knees pass beside the ribs. The lead
        // hip used to fold straight through the jersey when both heels
        // rose above the pelvis. Move the whole free leg about the hip,
        // preserving knee bend and the ankle socket.
        private void OpenRollingHip(float time)
        {
            float free=Ramp(time,.143f,.235f)*Ramp(time,.482f,.308f);
            if(free<=0)return;
            var frame=trunk.localRotation;
            for(int i=0;i<2;i++)
            {
                var leg=limbs[i];
                var hip=leg.thigh.localPosition;
                var line=leg.calf.localPosition-hip;
                var local=Quaternion.Inverse(frame)*line;
                float close=Ramp(local.y,.112f,.355f)*free;
                if(close<=0)continue;
                float side=2*i-1;
                float margin=(.134f-side*local.x);
                local.x+=side*close*.5f*(margin+Mathf.Sqrt(margin*margin+.011f*.011f));
                float excess=local.y-.189f;
                local.y-=close*.5f*(excess+Mathf.Sqrt(excess*excess+.028f*.028f));
                local.z=Mathf.Sqrt(Mathf.Max(.001f,line.sqrMagnitude-local.x*local.x-local.y*local.y));
                var rotation=Quaternion.FromToRotation(line,frame*local);
                var knee=hip+rotation*line;
                var shoe=leg.shoe;
                var foot=hip+rotation*(shoe.localPosition-hip);
                var pose=rotation*shoe.localRotation;
                var ankle=foot+pose*Vector3.up*.097f;
                Segment(leg.thigh,hip,knee);
                Segment(leg.calf,knee,ankle);
                shoe.SetLocalPositionAndRotation(foot,pose);
            }
        }

        private void ShoulderCarry(float time,int hand)
        {
            float weight=1-Ramp(time,.699f,.85f);
            if (weight<=0) return;
            float y=RollMass(time);
            TuckAroundShoulder(time,y);
            OpenRollingHip(time);
            var target=new Vector3(
                hand*.125f*(1-Ramp(time,.212f,.824f)),y,
                .068f+.106f*Ramp(time,.08f,.644f));
            target=Vector3.Lerp(BodyCentre(),target,weight);
            for (int k=0;k<3;k++)
            {
                var delta=target-BodyCentre();
                if (delta.sqrMagnitude<1e-10f) break;
                MoveSaveMass(time,delta);
            }
        }

        private float ShortDrop(float age)
        {
            // A runner who arrives very late can get the arms out before
            // the chest comes down. Dropping into the complete low pose
            // in a handful of frames would require pulling on the floor.
            const float slide=.187f, brace=.324f, descent=9.45f;
            float start=saveCentre.y, speed=departSpeed;
            float into=Mathf.Sqrt(speed*speed+2*descent*Mathf.Max(0,start-brace));
            float at=Mathf.Max(0,(speed+into)/descent);
            if (age<at) return start+speed*age-.5f*descent*age*age;
            float stop=Mathf.Max(.045f,2*(brace-slide)/Mathf.Max(.1f,into));
            float u=1-Mathf.Clamp01((age-at)/stop);
            return slide+(brace-slide)*u*u;
        }

        private void SaveBalance(SaveMotion action,float time,Quaternion heading,int hand)
        {
            bool low=action==SaveMotion.FlatHand, side=action==SaveMotion.Roll;
            bool near=action==SaveMotion.Lunge;
            if (side && time>=.131f)
            {
                ShoulderCarry(time,hand);
                RollHandSupport(time,hand);
                return;
            }
            float late=Ramp(meetTime,.26f,.418f);
            float end=near ? Mathf.Lerp(.268f,.013f,late) : low ? .02f : .219f;
            if (time>end) return;
            float age=meetTime+time;
            // For a sprawl, the first support is a knee; for a long
            // dive it is the hands. A side dig transfers into the hip.
            float hit=near ? -.149f : low ? -.121f : side ? .08f : .032f;
            float floor=near ? .438f : low ? .257f : side ? .318f : .24354f;
            float impact=near ? 1.48f : low ? 1.88f : side ? 1.605f : 2.234f;
            float absorb=near ? .082f : low ? .084f : side ? .051f : .047f;
            float finish=near ? -.86f : low ? -.13f : side ? .045f : -.009f;
            float free=Mathf.Max(0f,meetTime+hit-pushDuration);
            float launch=floor+impact*free-4.905f*free*free;
            float speed=-impact+9.81f*free;
            float support=Mathf.Max(.055f,Mathf.Min(pushDuration,meetTime+hit));
            float height;
            if (age<support) height=SaveLoad(age,support,launch,speed);
            else if (time<hit)
            {
                float air=time-hit;
                height=floor-impact*air-4.905f*air*air;
            }
            else
            {
                float sink=Mathf.Min(time-hit,absorb);
                height=floor-impact*sink+.5f*(impact+finish)*sink*sink/absorb
                    +finish*Mathf.Max(0,time-hit-absorb);
            }
            float exit=low||near ? hit+absorb*.42f : .147f;
            if (near) exit=Mathf.Lerp(.12f,exit,late);
            float fade=side ? 1 : 1-Ramp(time,exit,end);
            // For a late reach preserve the existing velocity and a
            // gradual load, rather than forcing an instant deep squat.
            height=Mathf.Lerp(near ? ShortDrop(age) : BodyCentre().y,height,late);
            var goal=side ? new Vector3(.125f*hand,0,.068f) :
                heading*new Vector3(low ? -.012f*hand:0,0,low?.121f:near?.136f:.143f);
            float dt=Mathf.Min(age,pushDuration);
            var planar=Vector3.Lerp(root.InverseTransformDirection(saveCentre),goal,Ramp(dt,0,pushDuration));
            float coast=dt*(1-Ramp(dt,0,pushDuration))*(1-Ramp(dt,0,.15f));
            planar+=root.InverseTransformDirection(chaseVelocity)*coast;
            planar.y=height;
            // Keep hand contact and shoe plants independent. Only free
            // limbs may follow a correction of the airborne mass.
            var target=Vector3.Lerp(BodyCentre(),planar,fade);
            for (int j=0;j<3;j++)
            {
                var delta=Vector3.ClampMagnitude(target-BodyCentre(),.170f);
                if (delta.sqrMagnitude<1e-10f) break;
                MoveSaveMass(time,delta);
            }
        }

        private void MoveSaveMass(float time,Vector3 delta)
        {
            float age=meetTime+time;
            float keep=Ramp(time,-.193f,-.064f);
            TranslatePose(delta,false);
            for (int i=0;i<2;i++)
            {
                var leg=limbs[i];
                if (keep>0)
                {
                    var arm=leg.upper.localPosition;
                    var pole=leg.fore.localPosition-.5f*(arm+leg.hand.localPosition);
                    var wrist=leg.hand.localPosition-keep*delta;
                    wrist=arm+Vector3.ClampMagnitude(wrist-arm,.646f);
                    var elbow=SaveJoint(arm,wrist,pole,.314f,.061f);
                    // A late dig can leave one elbow at full extension.
                    // Carry the same hinge through the first centimetres
                    // of flexion while the hand is still above the floor.
                    if (!rollInProgress && time>.007f && time<.10f && wrist.y>.10f)
                    {
                        float easing=Ramp(time,.007f,.020f)*Ramp(time,.10f,.058f)*
                            Ramp((wrist-arm).magnitude,.580f,.604f)*Ramp(wrist.y,.10f,.15f);
                        if (easing>0)
                            elbow=Vector3.Lerp(elbow,BendArm(arm,wrist,elbow,pole,1),easing);
                    }
                    PlaceArm(leg,arm,elbow,wrist);
                    leg.hand.localPosition=wrist;
                }
                var shoe=leg.shoe;
                var ankle=shoe.localPosition+shoe.localRotation*Vector3.up*.097f;
                float fix=1-Ramp(age,saveFeet[i].leave,saveFeet[i].leave+saveFeet[i].unload);
                float minimum=SoleHeight(i,shoe.localRotation);
                if (rollInProgress && time<.05f)
                    minimum+=.047f*Ramp(age,saveFeet[i].leave,saveFeet[i].leave+.058f)*Ramp(time,.05f,-.103f);
                if (fix<=0 && shoe.localPosition.y>=minimum && leg.calf.localPosition.y>=.092f) continue;
                var hip=leg.thigh.localPosition;
                var bend=leg.calf.localPosition-.5f*(hip+ankle);
                var foot=ankle-delta*fix;
                foot.y=Mathf.Max(foot.y,minimum+(shoe.localRotation*Vector3.up).y*.097f);
                foot=hip+Vector3.ClampMagnitude(foot-hip,.853f);
                var knee=SaveJoint(hip,foot,bend,.427f,.092f,.036f);
                shoe.localPosition+=foot-ankle;
                Segment(leg.thigh,hip,knee);
                Segment(leg.calf,knee,foot);
            }
        }

    }
}
