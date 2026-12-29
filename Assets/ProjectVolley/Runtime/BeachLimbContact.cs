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
        private int nearBall,releasedHit=-1,impactNetHits;
        private readonly System.Collections.Generic.List<ContactEvent> brushes=new System.Collections.Generic.List<ContactEvent>(3);
        internal ContactEvent[] Brushes => brushes.Count>0 && brushes[0].tick==Tick ? brushes.ToArray() : null;

        private void RememberLimbs()
        {
            nearBall=0;brushes.Clear();
            if(Tick==1)releasedHit=-1;
            if(Rigs==null || !Rules.Live && !(Serving && Tossed && serveClick))return;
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
            internal bool block,directed;
            internal int hand,probe;
            internal Vector3 start,end;
            internal float radius;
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
            bool serving=Serving && Tossed && serveClick;
            if(!Rules.Live && !serving || Rigs==null || previousNetHits!=Ball.NetHits)return false;
            // A first forearm reception can deflect onto the player's
            // head or chest during that same action. Unlike a new attempt,
            // this response changes trajectory but not the touch count.
            if(!serving && (Rules.LastBlock || FirstPlatform()) && releasedHit!=Hits &&
                Clock-hitAt<.06f && previousNetHits==impactNetHits && (nearBall&(1<<Rules.LastPlayer))!=0 &&
                ResolveGlance(Rules.LastPlayer,from,0,previousNetHits,Rules.LastBlock))
            {
                FinishBounce(Rules.LastPlayer,Rules.LastBlock,from,previousNetHits);
                return true;
            }
            Vector3 end=Ball.SweepEnd,travel=end-from;
            var first=new Brush{time=float.PositiveInfinity,id=-1};

            for(int i=0;i<4;i++)
            {
                if((nearBall&(1<<i))==0)
                {
                    if(i==Rules.LastPlayer)releasedHit=Hits;
                    continue;
                }
                if(serving && Rules.Server!=i)continue;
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
                    p.turn!=Hits && Clock-hitAt<.18f && Ball.NetHits==impactNetHits;
                float forward=Forward(i/2);
                float entry=from.z*forward>0 ? Mathf.InverseLerp(from.z,end.z,0) : 0;
                if(!serving)
                {
                    Scan(before.body.position,currentSkin.body.position,BodySurface.Radii,-1);
                    Scan(before.left.centres,currentSkin.left.centres,HandSurface.radii,0);
                }
                Scan(before.right.centres,currentSkin.right.centres,HandSurface.radii,1);
                if(latched && clear)releasedHit=Hits;

                void Scan(Vector3[] a,Vector3[] b,float[] radii,int hand)
                {
                    bool arm=hand>=0;
                    for(int j=0;j<a.Length;j++)
                    {
                        float radius=radii[j]+VolleyBall.Radius;
                        if(latched)
                        {
                            if((end-b[j]).sqrMagnitude<(radius+.018f)*(radius+.018f))clear=false;
                            continue;
                        }
                        if(i/2!=sideOfBall || end.z*forward>0)continue;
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
                        float when=Clock-(1-at)*Dt;
                        bool directed=arm && !block && CanDirect(p,hand,j,when,serving);
                        if(serving && !directed)continue;
                        first=new Brush{id=i,time=at,normal=normal,speed=speed,block=block,
                            hand=hand,probe=j,start=a[j],end=b[j],radius=radii[j],directed=directed};
                    }
                }
            }
            if(first.id<0 || !Ball.BeforeFloor(first.time))return false;
            var point=from+travel*first.time;
            var contact=new ContactEvent{
                tick=Tick,player=first.id,hand=first.hand,probe=first.probe,
                fraction=first.time,radius=first.radius,point=point,from=from,to=end,
                surfaceFrom=first.start,surfaceTo=first.end,normal=first.normal,
                surfaceVelocity=first.speed,incoming=Ball.IncomingAt(first.time),spinIn=Ball.SpinAt(first.time),
                controlled=first.directed,block=first.block};
            impactNetHits=previousNetHits;
            if(first.directed)
            {
                Send(Players[first.id],contact);
                return true;
            }
            if(!Rules.Touch(first.id,first.block))return true;
            var spin=contact.spinIn;
            var outgoing=VolleyBall.Rebound(contact.incoming,first.speed,first.normal,
                first.block ? .58f : .43f,.29f,ref spin);
            Release(contact,outgoing,spin);
            if(first.block || FirstPlatform())
                ResolveGlance(first.id,point,first.time,previousNetHits,first.block);
            Announce(Players[first.id],first.block ? "拦网" : "身体触球",first.block ? 1.3f : .32f);
            FinishBounce(first.id,first.block,point,previousNetHits);
            return true;
        }

        private void FinishBounce(int player,bool block,Vector3 point,int previousNetHits)
        {
            if(Ball.HitPost)Rules.Fault(Rules.LastPlayer,"触网柱");
            else if(Ball.Landed)Rules.Land(Ball.FirstLanding.x,Ball.FirstLanding.z);
            else
            {
                int team=player/2;
                bool over=block && Ball.Velocity.z*Forward(team)>0;
                Plan(over ? 1-team : team);
                CheckCourt(point,Ball.Position,previousNetHits!=Ball.NetHits);
            }
        }

        private bool FirstPlatform()
        {
            if(Rules.LastServe || Rules.LastBlock || Rules.Touches!=1 || Impact==null ||
                Impact.hand<0 || Rules.LastPlayer!=Impact.player) return false;
            var p=Players[Impact.player];
            // Never extend this exception to an overhead finger pass.
            return Impact.probe>=HandSurface.Wrist ||
                (p.action==BeachAction.Pass || p.action==BeachAction.Dive) && Impact.point.y-p.feet.y<1.32f;
        }

        // A block can deflect onto the other hand. A first low
        // reception may glance into the head or trunk. Advance each
        // residual arc only once and keep its impulse for replay.
        private bool ResolveGlance(int id,Vector3 from,float start,int nets,bool block)
        {
            if(Ball.NetHits!=nets || start>=.99999f)return false;
            var before=previousSkin[id];
            currentSkin.Read(Rigs[id].Body);
            for(int iteration=0;iteration<4 && start<.99999f && Ball.NetHits==nets;iteration++)
            {
                var travel=Ball.SweepEnd-from;
                var hit=new Brush{time=float.PositiveInfinity,id=-1};
                void Check(Vector3[] prev,Vector3[] now,float[] radii,int hand,int count)
                {
                    for(int i=0;i<count;i++)
                    {
                        var a=prev[i];var b=now[i];
                        var delta=b-a;
                        var gap=from-Vector3.Lerp(a,b,start);
                        var step=travel-(1-start)*delta;
                        float radius=radii[i];
                        if(!SkinTime(gap,step,VolleyBall.Radius+radius,out float t) || t>=hit.time)continue;
                        var normal=(gap+t*step).normalized;
                        var speed=Vector3.ClampMagnitude(delta/Dt,block ? 6 : 11);
                        if(Vector3.Dot(Ball.IncomingAt(t)-speed,normal)>=-.06f)continue;
                        hit=new Brush{id=id,time=t,normal=normal,speed=speed,hand=hand,probe=i,
                            start=a,end=b,radius=radius};
                    }
                }
                if(block)
                {
                    Check(before.left.centres,currentSkin.left.centres,HandSurface.radii,0,HandSurface.radii.Length);
                    Check(before.right.centres,currentSkin.right.centres,HandSurface.radii,1,HandSurface.radii.Length);
                }
                else Check(before.body.position,currentSkin.body.position,BodySurface.Radii,-1,BodySurface.SideStart(0));
                if(hit.id<0 || !Ball.BeforeFloor(hit.time))break;
                var c=new ContactEvent{tick=Tick,player=id,hand=hit.hand,probe=hit.probe,block=block,
                    startFraction=start,fraction=Mathf.Lerp(start,1,hit.time),from=from,to=from+travel,
                    point=from+hit.time*travel,surfaceFrom=hit.start,surfaceTo=hit.end,radius=hit.radius,
                    normal=hit.normal,surfaceVelocity=hit.speed,incoming=Ball.IncomingAt(hit.time),spinIn=Ball.SpinAt(hit.time)};
                var spin=c.spinIn;
                var speed=VolleyBall.Rebound(c.incoming,c.surfaceVelocity,c.normal,.45f,.29f,ref spin);
                Release(c,speed,spin,true);
                start=c.fraction;from=c.point;
            }
            return brushes.Count>0;
        }

        // Holding a pose is not enough. An intentional stroke needs an
        // actual arm contact inside the gesture's active phase. Shoulder,
        // head and other unplanned collisions retain their passive response.
        private bool CanDirect(Runner p,int hand,int sample,float when,bool serving)
        {
            float age=when-p.meet;
            bool palm=sample<=HandSurface.Wrist+1;
            if(serving)return p.action==BeachAction.Serve && hand==1 && palm && age>=-.036f && age<=.082f;
            if(p.turn!=Hits || when-hitAt<.035f)return false;
            switch(p.action)
            {
                case BeachAction.Spike:
                case BeachAction.Tip:return hand==1 && palm && age>=-.032f && age<=.052f;
                case BeachAction.Set:return palm && age>=-.043f && age<=.068f;
                case BeachAction.Pass:
                case BeachAction.Dive:return age>=-.057f && age<=.08f;
                default:return false;
            }
        }

        [Serializable] internal sealed class ContactEvent
        {
            // Hand is -1 for the body, 0/1 for the left/right arm. The time
            // in seconds is (tick - 1 + fraction) / 120. Store both sweep
            // segments so a replay can independently test the intersection.
            public int tick,player,hand,probe;
            public bool controlled,block;
            public float startFraction,fraction,radius;
            public Vector3 from,to,point,surfaceFrom,surfaceTo,normal,surfaceVelocity;
            public Vector3 incoming,spinIn,outgoing,spinOut;
        }
        internal ContactEvent Impact {get;private set;}
        private void Release(ContactEvent c,Vector3 velocity,Vector3 spin,bool extra=false)
        {
            c.outgoing=velocity;c.spinOut=spin;
            Rigs[c.player].Body.BeachRecoil((c.incoming-velocity)*(BeachPose.BallMass/77f),
                c.point,(1-c.fraction)*Dt);
            if(extra)brushes.Add(c);else Impact=c;
            Ball.Strike(c.point,velocity,spin);
            Ball.ContinueStrike((1-c.fraction)*Dt);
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
