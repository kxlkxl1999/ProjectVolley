using UnityEngine;

namespace ProjectVolley
{
    public sealed partial class AthleteView
    {
        // A right-handed server starts with the left shoe ahead. The legs
        // carry the trunk, while the ball and hitting target remain in the
        // server's original frame. Re-evaluating a camera pose is harmless.
        private void StandingTransfer(float load,float swing,float follow,
            float planted,float weight,float toStrike)
        {
            float stance=Ramp(planted,0,1);
            if (stance<=0 || weight<=0) return;

            // Sink over the right foot as the toss rises. The hip starts to
            // open before the elbow leads. A missed toss can settle back
            // without the follow-through of a completed stroke.
            float wind=load*Ramp(toStrike,.88f,.30f);
            float anticipate=wind*Ramp(toStrike,.32f,.07f);
            float push=.34f*anticipate+.66f*swing;
            float behind=wind*(1-push);
            float ahead=push*(1-.16f*follow);
            float lift=push*(1-follow);
            var transfer=new Vector3(.049f*behind-.052f*ahead,
                -.053f*behind+.019f*lift-.020f*follow,
                -.066f*behind+.081f*ahead);
            hips.localPosition+=transfer*(stance*weight);
            trunk.localPosition=hips.localPosition;
            float yaw=7+8*behind-10*push-3*follow;
            hips.localRotation*=Quaternion.Euler(0,yaw*stance*weight,0);

            ServeFootprints(stance,weight,new Vector3(-.165f,0,.131f),new Vector3(.168f,0,-.151f),
                -4,20,21*push*(1-.32f*follow));
        }

        private void UnderhandStance(float planted,float weight,float toStrike,float age,float swing,float follow)
        {
            float support=planted*weight;
            if (support<=0) return;
            // Follow the toss down over the rear leg. The knees start
            // driving before the hitting hand and finish opening through
            // the bottom of its arc. A late click retains some flexion.
            float shift=Ramp(toStrike,.31f,.123f);
            float load=Ramp(toStrike,.65f,.275f)*(1-.42f*shift)*(1-Ramp(age,0,.106f));
            float through=Ramp(age,TrainingTrial.ServeLead,.289f);
            var transfer=new Vector3(.032f*load-.028f*through,
                -.064f*load+.018f*through,
                -.035f-.026f*load+.084f*swing+.03f*follow);
            hips.localRotation*=Quaternion.Euler(0,(52-21*swing-9*follow)*support,0);
            hips.localPosition+=transfer*support;
            trunk.localPosition=hips.localPosition;
            float heel=4*shift+11*swing+5*through;
            ServeFootprints(planted,weight,new Vector3(-.13f,0,.22f),new Vector3(.13f,0,-.22f),
                24,60,heel);
        }

        private void ServeFootprints(float stance,float weight,Vector3 front,Vector3 back,
            float frontYaw,float backYaw,float heel)
        {
            // Keep the front sole planted. Roll the rear heel about the
            // ball of the foot instead of rotating the shoe at its ankle.
            // Recover one shoe at a time, rear then front, before the pose
            // returns completely to the neutral receiving stance.
            // Invert the smooth recovery weight to give both steps the
            // same duration. Lift before translating, finish moving before
            // setting the foot down, and keep the other shoe in support.
            float recovery=.5f-Mathf.Sin(Mathf.Asin(Mathf.Clamp(2*weight-1,-1,1))/3);
            for (int i=0;i<2;i++)
            {
                bool rear=i==1;
                var baseShoe=limbs[i].shoe;
                float phase=rear ? Mathf.InverseLerp(0,.49f,recovery) : Mathf.InverseLerp(.51f,1,recovery);
                float step=Ramp(phase,.09f,.91f);
                var mark=rear ? back : front;
                var flat=Quaternion.Euler(0,rear ? backYaw : frontYaw,0);
                float rise=rear ? heel : 0;
                var roll=flat*Quaternion.Euler(rise,0,0);
                Vector3 toe=Vector3.forward*.157f;
                mark+=flat*toe-roll*toe;
                float support=stance*(1-step);
                var turn=Quaternion.Slerp(baseShoe.localRotation,roll,support);
                var foot=Vector3.Lerp(baseShoe.localPosition,mark,support);
                float arc=Mathf.Sin(phase*Mathf.PI);
                float gap=Mathf.Max(0,baseShoe.localPosition.y-SoleHeight(i,baseShoe.localRotation));
                foot.y=SoleHeight(i,turn)+(1-support)*gap+stance*.044f*arc*arc;
                LandShoe(i,foot,turn);
            }
        }
    }
}
