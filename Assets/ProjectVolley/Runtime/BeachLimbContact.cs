using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachMatch
    {
        // Use the same anatomical samples as the indoor court. In particular,
        // the forearm belongs to the animated elbow and wrist, not the root.
        private sealed class LimbFrame
        {
            internal readonly HandSurface left=new HandSurface(),right=new HandSurface();
            internal readonly BodySurface body=new BodySurface();
            internal void Read(AthleteView athlete)
            {
                athlete.ContactBody(body);
                athlete.ContactSkin(left,right);
            }
        }

        private readonly LimbFrame[] previousSkin=new LimbFrame[4];
        private readonly LimbFrame currentSkin=new LimbFrame();
        private int nearBall,releasedHit=-1,blockNetHits;

        private void RememberLimbs()
        {
            nearBall=0;
            if(Tick==1)releasedHit=-1;
            if(Rigs==null || !Rules.Live)return;
            for(int i=0;i<4;i++)
            {
                // Allow for a horizontal dive, plus one physics step of flight.
                var d=Ball.Position-Players[i].feet;
                if(d.y>3.1f || d.x*d.x+d.z*d.z>3*3)continue;
                nearBall|=1<<i;
                (previousSkin[i]??=new LimbFrame()).Read(Rigs[i].Body);
            }
        }

        private struct Brush
        {
            internal float time;
            internal int id;
            internal Vector3 normal,speed;
            internal bool block;
        }

        // First inward crossing of two moving spheres in a common time frame.
        // Testing just the end pose misses fast movements between samples.
        private static bool SkinTime(Vector3 separation,Vector3 relative,float reach,out float fraction)
        {
            fraction=0;
            float toward=-Vector3.Dot(separation,relative);
            if(toward<=0)return false;
            float gap=separation.sqrMagnitude-reach*reach;
            if(gap<=0)return true;
            float det=toward*toward-relative.sqrMagnitude*gap;
            if(det<=0)return false;
            fraction=gap/(toward+Mathf.Sqrt(det));
            return fraction<=1;
        }

        // A raised forearm can stop an attack below the tape while a
        // fingertip is still above it. A head or knee brush is a normal touch.
        private static bool AboveTape(HandSurface before,HandSurface after,float at)
        {
            for(int i=0;i<HandSurface.Wrist;i++)
            {
                float y=Mathf.Lerp(before.centres[i].y,after.centres[i].y,at);
                if(y+HandSurface.radii[i]>2.43f)return true;
            }
            return false;
        }

        private bool TryLimbBounce(Vector3 from,int previousNetHits)
        {
            // A changing net constraint is not a straight flight segment.
            if(!Rules.Live || Rigs==null || previousNetHits!=Ball.NetHits)return false;
            Vector3 end=Ball.SweepEnd,travel=end-from;
            var first=new Brush{time=float.PositiveInfinity,id=-1};

            for(int i=0;i<4;i++)
            {
                if((nearBall&(1<<i))==0)
                {
                    if(i==Rules.LastPlayer)releasedHit=Hits;
                    continue;
                }
                bool returning=Rules.LastPlayer==i;
                if(i/2!=sideOfBall && !returning)continue;
                var p=Players[i];
                var before=previousSkin[i];
                currentSkin.Read(Rigs[i].Body);
                // The hands and adjacent sleeves may still be on the ball
                // just after release. Require a physical gap before allowing
                // a distinct second touch from this player.
                bool latched=returning && releasedHit!=Hits;
                bool clear=true;
                bool atNet=p.action==BeachAction.Block && p.Air && Mathf.Abs(p.feet.z)<1.18f;
                bool sameBlock=returning && Rules.LastBlock && atNet &&
                    p.turn!=Hits && Clock-hitAt<.18f && Ball.NetHits==blockNetHits;
                float forward=Forward(i/2);
                float entry=from.z*forward>0 ? Mathf.InverseLerp(from.z,end.z,0) : 0;
                // Reserve the final approach for a scheduled hand contact.
                // A mistimed follow-through still has a collidable elbow.
                bool winding=p.turn==Hits && p.action!=BeachAction.Block && !Ball.Landed &&
                    p.meet>Clock && p.meet-Clock<=.048f;
                Scan(before.body.position,currentSkin.body.position,BodySurface.Radii,false);
                Scan(before.left.centres,currentSkin.left.centres,HandSurface.radii,true);
                Scan(before.right.centres,currentSkin.right.centres,HandSurface.radii,true);
                if(latched && clear)releasedHit=Hits;

                void Scan(Vector3[] a,Vector3[] b,float[] radii,bool arm)
                {
                    for(int j=0;j<a.Length;j++)
                    {
                        float radius=radii[j]+VolleyBall.Radius;
                        if(latched)
                        {
                            if((end-b[j]).sqrMagnitude<(radius+.018f)*(radius+.018f))clear=false;
                            continue;
                        }
                        if((arm && winding) || i/2!=sideOfBall || end.z*forward>0)continue;
                        var step=b[j]-a[j];
                        var delta=travel-step;
                        var gap=from-a[j];
                        // Clip to the legal side even if the ball crossed the
                        // net plane and reached the hand within a single tick.
                        if(!SkinTime(gap+entry*delta,(1-entry)*delta,radius,out float u))continue;
                        float at=Mathf.Lerp(entry,1,u);
                        if(at>=first.time)continue;
                        bool raised=arm && atNet && (AboveTape(before.left,currentSkin.left,at) ||
                            AboveTape(before.right,currentSkin.right,at));
                        if(raised && sameBlock)continue;
                        bool block=raised && Rules.LastTeam!=i/2;
                        var normal=(gap+at*delta).normalized;
                        // Ignore excess velocity from pose corrections, rather
                        // than injecting their full work into a glancing ball.
                        var speed=Vector3.ClampMagnitude(step/Dt,block ? 6 : arm ? 18 : 11);
                        if(Vector3.Dot(Ball.IncomingAt(at)-speed,normal)>=-.02f)continue;
                        first=new Brush{id=i,time=at,normal=normal,speed=speed,block=block};
                    }
                }
            }
            if(first.id<0 || !Ball.BeforeFloor(first.time))return false;
            if(!Rules.Touch(first.id,first.block))return true;

            var incoming=Ball.IncomingAt(first.time);
            var spin=Ball.SpinAt(first.time);
            var outgoing=VolleyBall.Rebound(incoming,first.speed,first.normal,
                first.block ? .58f : .43f,.29f,ref spin);
            var point=from+travel*first.time;
            Ball.Strike(point+.0001f*first.normal,outgoing,spin);
            if(first.block)blockNetHits=Ball.NetHits;
            Ball.ContinueStrike((1-first.time)*Dt);
            Announce(Players[first.id],first.block ? "拦网" : "身体触球",first.block ? 1.3f : .32f);
            if(Ball.Landed)Rules.Land(Ball.FirstLanding.x,Ball.FirstLanding.z);
            else
            {
                // The rebound can travel back over the net, glance out of
                // bounds, or drop straight back to the blocker's partner.
                int team=first.id/2;
                bool over=first.block && Ball.Velocity.z*Forward(team)>0;
                Plan(over ? 1-team : team);
                CheckCourt(point,Ball.Position,previousNetHits!=Ball.NetHits);
            }
            return true;
        }

        internal static void VerifyLimbContact()
        {
            // Both endpoints clear, yet the fingertip crosses mid-step.
            if(!SkinTime(new Vector3(.14f,0,0),new Vector3(-.28f,0,0),.114f,out var t) ||
                Mathf.Abs(t-.026f/.28f)>.0001f ||
                SkinTime(new Vector3(.10f,0,0),new Vector3(.08f,0,0),.114f,out _) ||
                SkinTime(new Vector3(.14f,.12f,0),new Vector3(-.28f,0,0),.114f,out _))
                throw new InvalidOperationException("Beach swept contact");
            // A low hand cannot acquire a block from a high elbow. The
            // test uses the finger position at collision time, not at tick end.
            var lo=new HandSurface();
            var hi=new HandSurface();
            hi.centres[HandSurface.Wrist+9]=Vector3.up*2.62f;
            hi.centres[15]=Vector3.up*2.53f;
            lo.centres[15]=Vector3.up*2.31f;
            if(AboveTape(lo,hi,.4f) || !AboveTape(lo,hi,.7f))
                throw new InvalidOperationException("Beach block hand height");
            // A descending ball meets the moving elbow during a missed swing.
            var a=new Vector3(-.39f,1.84f,-1.72f);
            var b=new Vector3(-.39f,1.70f,-1.72f);
            var e0=new Vector3(-.45f,1.68f,-1.55f);
            var e1=new Vector3(-.45f,1.64f,-1.61f);
            var delta=b-a-(e1-e0);
            if(!SkinTime(a-e0,delta,.154f,out t) || t<=0 || t>=1)
                throw new InvalidOperationException("Beach elbow contact");
            var normal=(a-e0+t*delta).normalized;
            var speed=(e1-e0)/(2*Dt);
            var spin=Vector3.zero;
            var rebound=VolleyBall.Rebound((b-a)/(2*Dt),speed,normal,.43f,.29f,ref spin);
            if(Vector3.Dot(rebound-speed,normal)<=0)
                throw new InvalidOperationException("Beach elbow separation");
        }
    }
}
