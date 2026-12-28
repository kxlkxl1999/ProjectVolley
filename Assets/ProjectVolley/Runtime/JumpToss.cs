using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        // Same linear air resistance as VolleyBall.Step. "50% higher" is
        // measured from release to the apex, independent of stature.
        private const float JumpTossGain = 1.5f;

        private static float TossHeight(float speed,float seconds)
        {
            VolleyBall.Weights(seconds,true,out float b,out float c);
            return b*speed-9.81f*c;
        }

        private static float ApexTime(float speed) =>
            (float)(Math.Log(1+speed*VolleyBall.Drag/9.81)/VolleyBall.Drag);

        private static float TossRise(float speed) => TossHeight(speed,ApexTime(speed));

        private static float DropTime(float speed,float height)
        {
            float low=ApexTime(speed),high=low+2f;
            for (int i=0;i<19;i++)
            {
                float t=(low+high)*.5f;
                if (TossHeight(speed,t)>height) low=t;
                else high=t;
            }
            return (low+high)*.5f;
        }

        private float LaunchSpeed(Vector3 origin,Vector3 reference)
        {
            float prior = VolleyBall.Aim(origin,reference,Report.predictedTime,true).y;
            float rise = JumpTossGain*TossRise(prior);
            float low = prior, high = prior*JumpTossGain;
            for (int i=0;i<18;i++)
            {
                float test = .5f*(low+high);
                if (TossRise(test)<rise) low=test;
                else high=test;
            }
            return (low+high)*.5f;
        }

        // Preview the same 21 motor steps the player takes with the ball in
        // hand. This only shapes the lift. Launch is still solved from the
        // actual plant, and remains ballistic after separation.
        private float PreviewLaunch()
        {
            if (!ServeJump)
                return VolleyBall.Aim(TossPoint(1),Vector3.up*(Underhand ? 1.02f : 2.10f),ServeDuration,true).y;
            var prototype = Player.PredictiveCopy();
            for (int i=0;i<21;i++)
            {
                var move = new MotionInput();
                float time = i*Dt-TossLift;
                HoldApproach(ref move,Report.predictedTime-time);
                PreparePlant(prototype,ref move);
                prototype.Tick(Dt,move,time,false,true,Vector3.zero,Report.predictedTime-time);
            }
            return LaunchSpeed(TossPoint(1),ProjectJumpStrike(prototype));
        }

        // Plan once, at release. The higher toss gives the player more time
        // to close. A short runway requires shorter final steps.
        private Vector3 PlanJumpToss()
        {
            var origin = Report.feedOrigin;
            var reference = ProjectJumpStrike();
            float speed=LaunchSpeed(origin,reference);
            standingArrival = DropTime(speed,2.10f-origin.y);
            jumpLead = .405f;
            var target=reference;
            var initial=approachAxis;
            float remaining=3.25f-Vector3.Dot(Player.Feet-serveStart,serveFacing);
            if (serveFacing.z>.01f) remaining=Mathf.Min(remaining,(-9.32f-Player.Feet.z)/serveFacing.z);
            float measured=Mathf.Max(0,Vector3.Dot(Player.Velocity,serveFacing));
            float limit = approachSprint ? profile.sprintSpeed : profile.forwardSpeed;
            for (int i=0;i<4;i++)
            {
                float eta=DropTime(speed,target.y-origin.y);
                Report.predictedTime=eta;
                if (initial.y>0)
                {
                    // Preserve a little space for takeoff and the last
                    // fraction of braking at the end line.
                    float desired=Mathf.Min(initial.y*limit,GatherPace);
                    // A gathering step before the faster closing step allows
                    // a long approach to convert speed into jump height.
                    float finish=Mathf.Min(initial.y*limit,3.62f);
                    for (int j=0;j<4;j++)
                    {
                        float excess=Mathf.Max(0,measured-desired);
                        float brake=excess*excess/(2*Mathf.Max(1,profile.braking));
                        float close=Mathf.Max(0,Mathf.Min(finish-desired,profile.acceleration*.225f))*.14f;
                        float travel=Mathf.Max(0,remaining-.10f-brake-close);
                        desired=Mathf.Min(Mathf.Min(initial.y*limit,GatherPace),travel/Mathf.Max(.2f,eta-jumpLead));
                    }
                    approachAxis.y=desired/limit;
                    closingPace=Mathf.Min(finish,desired+profile.acceleration*.225f)/limit;
                }
                target=ProjectJumpStrike();
            }
            Report.adjustmentStart=Report.predictedTime*(2f/3f);
            return target;
        }
    }

    public sealed partial class AthleteView
    {
        // Incoming velocities are measured on the last two grounded poses,
        // in court space. Advancing a camera cannot change this sample.
        private readonly Vector3[] serveStepSpeed = new Vector3[2];
        private readonly float[] serveGapSpeed = new float[2];
        private readonly float[] serveGap = new float[2];
        private Vector3 serveDrift;
        private float serveArrivalSpeed;
        internal Vector3 ServeCentre => preload.origin+preload.centre;
        internal Vector3 ServeVelocity { get; private set; }

        private void ReadServeStride()
        {
            const float dt=TrainingTrial.Dt;
            serveDrift=(root.TransformDirection(BodyCentre())-preload.centre)/dt;
            ServeVelocity=(root.position-preload.origin)/dt+serveDrift;
            if (serveSupport==0) serveArrivalSpeed=Mathf.Clamp(ServeVelocity.y-4.905f*dt,-1.5f,0);
            serveDrift.y=0;
            for (int i=0;i<2;i++)
            {
                var shoe=limbs[i].shoe;
                var before=preload.links[i];
                var last=preload.origin+preload.facing*before.foot;
                serveStepSpeed[i]=(shoe.position-last)/dt;
                float gap=shoe.localPosition.y-SoleHeight(i,shoe.localRotation);
                serveGapSpeed[i]=(gap-serveGap[i])/dt;
                serveGap[i]=Mathf.Max(0,gap);
            }
        }

        private static float ServeTouchdown(float gap) => Mathf.Min(.067f,.024f+.39f*gap);

        // A command may arrive halfway through an ordinary stride. A rear
        // foot on the way up drives through with the knee. An arriving foot
        // follows its current velocity into the plant, then rolls on its toe.
        private bool ServeStep(int i,float u,float duration,ref Vector3 foot,ref Quaternion turn,ref float push)
        {
            float gap=serveGap[i];
            if (gap<.003f) return false;
            var velocity=root.InverseTransformDirection(serveStepSpeed[i]);
            var mark=preload.links[i];
            var support=preload.links[1-i];
            var yaw=Quaternion.Euler(0,turn.eulerAngles.y,0);
            if (gap>.012f && serveGapSpeed[i]>-.5f && mark.foot.z<.04f &&
                support.foot.z>-.22f && serveGap[1-i]<.012f)
            {
                var reach=mark.foot-preload.pelvis;
                reach.y=Mathf.Clamp(reach.y,-.756f,-.695f);
                reach.z=Mathf.Clamp(reach.z+.13f,-.253f,-.062f);
                float drive=Ramp(u,0,1);
                var sweep=hips.localPosition+reach;
                foot=Vector3.Lerp(foot,sweep,drive)+velocity*(duration*u*(1-u)*(1-u));
                turn=Quaternion.Slerp(turn,yaw*Quaternion.Euler(36,0,0),drive);
                foot.y=Mathf.Max(foot.y,SoleHeight(i,turn)+gap*.58f);
                LandShoe(i,foot,turn);
                return true;
            }

            float span=ServeTouchdown(gap);
            float phase=Mathf.Clamp01(u*duration/span);
            float place=Ramp(phase,0,1);
            velocity.y=0;
            // Horizontal braking ends before the bottom edge bears weight.
            // When the toe is nearly down, only a few millimetres remain.
            float glide=Mathf.Lerp(.012f,span,Ramp(gap,.013f,.068f));
            glide*=1-.41f*Ramp(mark.foot.z,.12f,.205f);
            float slide=Mathf.Clamp01(u*duration/glide);
            var stride=Vector3.ClampMagnitude(velocity*glide,.58f);
            foot+=Vector3.ClampMagnitude(stride*.52f,.195f)*Ramp(slide,0,1)+stride*(slide*(1-slide)*(1-slide));
            float roll=16*Ramp(span,.031f,.067f);
            turn=Quaternion.Slerp(turn,yaw*Quaternion.Euler(roll,0,0),place);
            float vertical=Mathf.Clamp(serveGapSpeed[i]*span,-2.5f*gap,.65f*gap);
            foot.y=SoleHeight(i,turn)+gap*(1-place)+vertical*phase*(1-phase)*(1-phase);
            if (phase<1)
            {
                LandShoe(i,foot,turn);
                return true;
            }
            push=Mathf.Clamp01((u*duration-span)/(duration-span));
            return false;
        }
    }
}
