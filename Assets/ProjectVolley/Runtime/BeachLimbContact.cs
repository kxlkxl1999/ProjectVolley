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
        private int nearBall,nearNet,releasedHit=-1,impactNetHits;
        private readonly System.Collections.Generic.List<ContactEvent> brushes=new System.Collections.Generic.List<ContactEvent>(3);
        internal ContactEvent[] Brushes => brushes.Count>0 && brushes[0].tick==Tick ? brushes.ToArray() : null;

        private void RememberLimbs()
        {
            nearBall=nearNet=0;brushes.Clear();
            if(Tick==1)releasedHit=-1;
            if(Rigs==null || !Rules.Live && !(Serving && Tossed && serveClick))return;
            for(int i=0;i<4;i++)
            {
                // Allow for a horizontal dive, plus one physics step of flight.
                var p=Players[i];
                var d=Ball.Position-p.feet;
                if(Rules.Live && Mathf.Abs(p.feet.z)<1.55f && Mathf.Abs(p.feet.x)<5.38f &&
                    (p.action!=BeachAction.Ready && p.action!=BeachAction.Serve && p.action!=BeachAction.Hold ||
                     (p.Air || p.landAt>=Clock-.13f) && (p.id==Blocker || p.id==Receiver || Clock-p.meet<.62f)))
                    nearNet|=1<<i;
                if(d.y<=3.1f && d.x*d.x+d.z*d.z<=3*3)nearBall|=1<<i;
                else if((nearNet&(1<<i))==0)continue;
                (previousSkin[i]??=new LimbFrame()).Read(Rigs[i].Body);
            }
        }

        [Serializable] internal sealed class NetEntry
        {
            public int tick,player,hand,probe;
            public float fraction,radius;
            public Vector3 from,to;
            public bool antenna;
        }
        internal NetEntry NetTouch {get;private set;}

        // Rules 11.3 and 11.4. Check the attempted play through
        // landing. A ball driving the net into someone is exempt.
        private bool PlayingContact()
        {
            if(nearNet==0 || !Rules.Live)return false;
            int mask=nearNet;
            var net=Ball.Net;
            for(int id=0;id<4;id++)
            {
                if((mask&(1<<id))==0)continue;
                var prior=previousSkin[id];
                currentSkin.Read(Rigs[id].Body);
                Check(prior.left.centres,currentSkin.left.centres,HandSurface.radii,0);
                Check(prior.right.centres,currentSkin.right.centres,HandSurface.radii,1);
                Check(prior.body.position,currentSkin.body.position,BodySurface.Radii,-1);
                void Check(Vector3[] a,Vector3[] b,float[] r,int hand)
                {
                    for(int j=0;j<r.Length;j++)
                    {
                        if(!VolleyBall.NetEntry(a[j],b[j],r[j],out float t,out bool rod))continue;
                        if(net.Active)
                        {
                            // Require motion into the net by the player
                            // and actual contact with the moving surface.
                            var u=a[j]-net.Offset(a[j].x,a[j].y,net.time-Dt);
                            var v=b[j]-net.Offset(b[j].x,b[j].y);
                            if(!VolleyBall.NetEntry(u,v,r[j],out t,out rod))continue;
                        }
                        if(NetTouch!=null && NetTouch.fraction<=t || Ball.FloorBefore(t))continue;
                        NetTouch=new NetEntry {tick=Tick,player=id,hand=hand,probe=j,radius=r[j],
                            fraction=t,from=a[j],to=b[j],antenna=rod};
                    }
                }
            }
            if(NetTouch==null)return false;
            var hit=NetTouch;
            Rules.Fault(hit.player,hit.antenna ? "击球动作触标志杆" : "击球动作触网");
            if(!hit.antenna)Ball.BrushNet(Vector3.Lerp(hit.from,hit.to,hit.fraction),
                (hit.to-hit.from)/Dt,hit.fraction);
            return true;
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
            // Exiting a probe is not the same as starting a new action.
            // A forearm-to-head deflection can cross a short air gap.
            bool ongoing=Rules.LastBlock ? releasedHit!=Hits : Impact!=null &&
                (FirstPlatform() || Impact.hand<0 && !Impact.controlled ||
                 SoftHand() && releasedHit!=Hits) &&
                Players[Rules.LastPlayer].turn!=Hits;
            if(!serving && ongoing && Clock-Dt-hitAt<.06f &&
                previousNetHits==impactNetHits && (nearBall&(1<<Rules.LastPlayer))!=0 &&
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
                // The senders alone may chase a shank in the opposing
                // free zone. Keep the same swept body/hand contact test.
                bool retrieval=OutsideLane!=0 && Rules.LastTeam==i/2;
                float entry=!retrieval && from.z*forward>0 ? Mathf.InverseLerp(from.z,end.z,0) : 0;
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
                        if(i/2!=sideOfBall || !retrieval && end.z*forward>0)continue;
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
            DeflectLimb(contact,previousNetHits);
            return true;
        }

        // Also used when an intended stroke reaches only an unsupported
        // edge. The rules have already counted this physical contact.
        private void DeflectLimb(ContactEvent c,int previousNetHits)
        {
            c.controlled=false;
            var spin=c.spinIn;
            var outgoing=VolleyBall.Rebound(c.incoming,c.surfaceVelocity,c.normal,
                c.block ? .58f : .43f,.29f,ref spin);
            Release(c,outgoing,spin);
            if(c.block || FirstPlatform() || c.hand<0 || SoftHand())
                ResolveGlance(c.player,c.point,c.fraction,previousNetHits,c.block);
            Announce(Players[c.player],c.block ? "拦网" : "身体触球",c.block ? 1.3f : .32f);
            FinishBounce(c.player,c.block,c.point,previousNetHits);
        }

        private void FinishBounce(int player,bool block,Vector3 point,int previousNetHits)
        {
            if(Rules.RallyOver)return;
            if(Ball.HitRod)Rules.Fault(Rules.LastPlayer,"触标志杆");
            else if(Ball.HitPost)Rules.Fault(Rules.LastPlayer,"触网柱");
            else if(Ball.Landed)FloorDecision();
            else
            {
                int team=player/2;
                bool over=block && Ball.Velocity.z*Forward(team)>0;
                Plan(over ? 1-team : team);
                CheckCourt(point,Ball.Position,previousNetHits!=Ball.NetHits);
            }
        }

        private bool SoftHand()
        {
            if(Rules.LastServe || Impact==null || Impact.hand<0 || Impact.probe>=HandSurface.Wrist)return false;
            var action=Players[Impact.player].action;
            return action==BeachAction.Dive || action==BeachAction.Pass;
        }

        private static bool SameBodyPatch(int a,int b)
        {
            // Adjacent spheres describe one anatomical surface. A ball can
            // clear the nose yet remain close to the opposite upper arm.
            int Group(int i)
            {
                if(i<BodySurface.SideStart(0)) return i<3 || i==12 ? 0 : 1;
                int side=i<BodySurface.SideStart(1) ? 0 : 1;
                return 2+side*2+(i-BodySurface.SideStart(side)<5 ? 0 : 1);
            }
            return Group(a)==Group(b);
        }

        private bool FirstPlatform()
        {
            if(Rules.LastServe || Rules.LastBlock || Rules.Touches!=1 || Impact==null ||
                Rules.LastPlayer!=Impact.player) return false;
            if(Impact.hand<0)return !Impact.controlled;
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
                        // The original contact patch stays latched. Other
                        // body parts still have independent collision surfaces.
                        if(hand<0 && Impact.hand<0 && SameBodyPatch(i,Impact.probe))continue;
                        var a=prev[i];var b=now[i];
                        var delta=b-a;
                        var gap=from-Vector3.Lerp(a,b,start);
                        var step=travel-(1-start)*delta;
                        float radius=radii[i];
                        if(!SkinTime(gap,step,VolleyBall.Radius+radius,out float t) || t>=hit.time)continue;
                        // The time limit applies at the actual substep. Never
                        // exempt a second reach, a return off the tape, or a
                        // new attack just because that player's arm is close.
                        float at=Clock-(1-start)*(1-t)*Dt;
                        if(Impact.tick!=Tick && at-hitAt>.060f)continue;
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
                else
                {
                    Check(before.body.position,currentSkin.body.position,BodySurface.Radii,-1,BodySurface.Radii.Length);
                    if(Impact.hand<0 || SoftHand())
                    {
                        Check(before.left.centres,currentSkin.left.centres,HandSurface.radii,0,HandSurface.radii.Length);
                        Check(before.right.centres,currentSkin.right.centres,HandSurface.radii,1,HandSurface.radii.Length);
                    }
                }
                if(hit.id<0 || !Ball.BeforeFloor(hit.time))break;
                var c=new ContactEvent{tick=Tick,player=id,hand=hit.hand,probe=hit.probe,block=block,
                    startFraction=start,fraction=Mathf.Lerp(start,1,hit.time),from=from,to=from+travel,
                    point=from+hit.time*travel,surfaceFrom=hit.start,surfaceTo=hit.end,radius=hit.radius,
                    normal=hit.normal,surfaceVelocity=hit.speed,incoming=Ball.IncomingAt(hit.time),spinIn=Ball.SpinAt(hit.time)};
                var spin=c.spinIn;
                var speed=VolleyBall.Rebound(c.incoming,c.surfaceVelocity,c.normal,.45f,.29f,ref spin);
                Release(c,speed,spin,true);
                // A second and distinct contact still rebounds for the
                // post-whistle tail. Counting and collision are independent.
                if(!block && Rules.Touches>1)
                {
                    // A ball rolling between adjacent fingers on an
                    // unbroken hand contact is one physical patch. For
                    // other surfaces, test separation at this exact time.
                    bool adjacent=c.hand>=0 && c.hand==Impact.hand &&
                        c.probe<HandSurface.Wrist && Impact.probe<HandSurface.Wrist &&
                        releasedHit!=Hits;
                    int k=Impact.probe;
                    Vector3 Centre(LimbFrame frame) => Impact.hand<0 ? frame.body.position[k] :
                        (Impact.hand==0 ? frame.left : frame.right).centres[k];
                    float gap=Vector3.Distance(c.point,Vector3.Lerp(Centre(before),Centre(currentSkin),c.fraction))-
                        VolleyBall.Radius-Impact.radius;
                    if(!adjacent && gap>.005f)
                    {
                        Rules.Fault(id,"连击");
                        break;
                    }
                }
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
        // A follower can take pressure with the first fingertip as the
        // ball compresses. Only closing skin samples in this small band
        // count. Do not span the empty space between separated hands.
        private readonly Vector3[] patch=new Vector3[2*HandSurface.radii.Length];
        private Vector3 ContactSupport(ContactEvent c,Vector3 wanted,out bool platform)
        {
            var before=previousSkin[c.player];
            currentSkin.Read(Rigs[c.player].Body);
            int count=0;
            platform=false;
            for(int side=0;side<2;side++)
            {
                var a=(side==0 ? before.left : before.right).centres;
                var b=(side==0 ? currentSkin.left : currentSkin.right).centres;
                for(int i=0;i<a.Length;i++)
                {
                    var offset=c.point-Vector3.Lerp(a[i],b[i],c.fraction);
                    float r=VolleyBall.Radius+HandSurface.radii[i];
                    if(i>=HandSurface.Wrist && offset.sqrMagnitude<(r+.035f)*(r+.035f))platform=true;
                    if(offset.sqrMagnitude>(r+.018f)*(r+.018f) ||
                        Vector3.Dot(offset,b[i]-a[i]-Dt*c.incoming)<=0) continue;
                    patch[count++]=offset.normalized;
                }
            }
            // Project towards the closest positive combination of the
            // contact normals. Opposing fingertips can support an upward
            // impulse together even when neither points straight up.
            var best=c.normal;
            for(int pass=0;pass<4;pass++)
            {
                for(int i=0;i<count;i++)
                {
                    var n=patch[i];
                    if(Vector3.Dot(n,wanted)>Vector3.Dot(best,wanted))
                        (best,n)=(n,best);
                    float dot=Vector3.Dot(n,best);
                    if(dot>.99999f || dot<-.99999f)continue;
                    float a=Vector3.Dot(wanted,best),b=Vector3.Dot(wanted,n);
                    float x=a-dot*b,y=b-dot*a;
                    if(x>0 && y>0)best=(x*best+y*n).normalized;
                }
                if(Vector3.Dot(best,wanted)>.9999f)break;
            }
            return best;
        }

        // Solve in the intended vertical plane. The moving-surface energy
        // bound |dv|² <= 1.95 (arm - incoming) dot dv is a sphere in
        // velocity space. Its intersection with this plane is a disk.
        // The outgoing ball must also separate from the contacting pad.
        private static bool SetInPlane(ContactEvent c,ref Vector3 v)
        {
            var line=Flat(v);
            if(line.sqrMagnitude<.0001f)return false;
            var lateral=Vector3.Cross(Vector3.up,line.normalized);
            var speed=c.surfaceVelocity-c.incoming;
            var centre=c.incoming+.975f*speed;
            float offset=Vector3.Dot(centre,lateral);
            centre-=offset*lateral;
            float r2=.975f*.975f*speed.sqrMagnitude-offset*offset;
            if(r2<=0)return false;
            var goal=centre+Vector3.ClampMagnitude(v-centre,Mathf.Sqrt(r2));
            float bound=Vector3.Dot(c.surfaceVelocity+.12f*speed,c.normal);
            if(Vector3.Dot(goal,c.normal)<bound)
            {
                var normal=Vector3.ProjectOnPlane(c.normal,lateral);
                float scale=normal.magnitude;
                if(scale<.00001f)return false;
                normal/=scale;
                float d=(bound-Vector3.Dot(centre,c.normal))/scale;
                if(d*d>r2)return false;
                var rim=centre+d*normal;
                goal=rim+Vector3.ClampMagnitude(Vector3.ProjectOnPlane(v-rim,normal),Mathf.Sqrt(r2-d*d));
            }
            if(Vector3.Dot(line.normalized,goal)<.1f || goal.y<.4f)return false;
            v=goal;
            return true;
        }

        private bool SupportShot(ContactEvent c,BeachAction action,ref Vector3 v)
        {
            bool set=action==BeachAction.Set;
            if(set && !SetInPlane(c,ref v))return false;
            var impulse=v-c.incoming;
            var support=ContactSupport(c,impulse.normalized,out bool platform);
            float alignment=Vector3.Dot(support,impulse.normalized);
            // A grazing fingertip cannot deliver the same high, precise
            // pass as two planted forearms. Permit a smaller deflection,
            // with the actual patch steering the ball on a wide contact.
            if(alignment<(set ? .925f : .64f))return false;
            if(set)return true;
            bool finger=!platform && c.probe>=HandSurface.PadCount && c.probe<HandSurface.Wrist;
            float grip=finger ? .255f : .341f;
            var aim=Vector3.RotateTowards(support,impulse.normalized,grip,0);
            var approach=c.surfaceVelocity-c.incoming;
            float reach=action==BeachAction.Dive ? 1.84f : finger ? 1.62f : 1.95f;
            float max=reach*Mathf.Max(0,Vector3.Dot(approach,aim));
            v=c.incoming+aim*Mathf.Min(impulse.magnitude,max);
            return Vector3.Dot(v-c.surfaceVelocity,c.normal)>=.12f*Vector3.Dot(approach,c.normal);
        }

        // A controlled contact supplies a net launch impulse and a moment
        // about the centre of a thin shell. Infer the pressure shift inside
        // the patch from slip, the measured pad normal and wrist sweep.
        // The velocity budget already includes the total linear impulse.
        private Vector3 DirectedSpin(ContactEvent c,BeachAction action,Vector3 velocity)
        {
            var before=previousSkin[c.player];
            currentSkin.Read(Rigs[c.player].Body);
            var a=(c.hand==0 ? before.left : before.right).centres;
            var b=(c.hand==0 ? currentSkin.left : currentSkin.right).centres;
            // Centres 1 and 10 lie along the palm, even on a curled fist.
            var wrist=Vector3.Cross((a[10]-a[1]).normalized,(b[10]-b[1]).normalized)/Dt;
            return PatchSpin(action,c.spinIn,c.incoming-c.surfaceVelocity,c.normal,wrist,
                velocity-c.incoming,c.probe>=HandSurface.Wrist);
        }

        // If only the ends of the fingers reach the ball, the palm
        // cannot supply a large eccentric impulse. Resolve these shots
        // on the actual closing pads with less wrist leverage.
        private void FinishStrike(ContactEvent c,ref Vector3 velocity,ref Vector3 spin)
        {
            if(c.probe<HandSurface.PadCount || c.probe>=HandSurface.Wrist)return;
            var prev=previousSkin[c.player];
            var a=(c.hand==0 ? prev.left : prev.right).centres;
            var b=(c.hand==0 ? currentSkin.left : currentSkin.right).centres;
            EdgeStroke(c,a,b,ref velocity,ref spin);
        }

        private static void EdgeStroke(ContactEvent c,Vector3[] a,Vector3[] b,
            ref Vector3 velocity,ref Vector3 spin)
        {
            const float r=VolleyBall.Radius;
            float gap=1;
            for(int j=0;j<HandSurface.PadCount;j++)
                gap=Mathf.Min(gap,(c.point-Vector3.Lerp(a[j],b[j],c.fraction)).magnitude-r-HandSurface.radii[j]);
            float edge=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.023f,.052f,gap));
            if(edge<=0)return;
            var drive=c.surfaceVelocity-c.incoming;
            float close=Vector3.Dot(drive,c.normal);
            // Blend a directed tap with a rebound from the distal
            // joint. A near-edge strike can retain some steering, but
            // the ball must leave the moving finger on its outer side.
            var axis=velocity-c.incoming;
            float separation=Mathf.Max(0,1.04f*close);
            float desired=Mathf.Clamp(Vector3.Dot(axis,c.normal),separation,1.27f*close);
            var shear=Vector3.ProjectOnPlane(axis,c.normal);
            var slip=Vector3.ProjectOnPlane(drive,c.normal)+r*Vector3.Cross(c.spinIn,c.normal);
            var slide=Vector3.Lerp(shear,.4f*slip,.63f);
            float normal=Mathf.Lerp(desired,1.116f*close,.73f);
            slide=Vector3.ClampMagnitude(slide,.187f*normal);
            var impulse=normal*c.normal+slide;
            var turn=c.spinIn-1.5f/r*Vector3.Cross(c.normal,slide);
            velocity=Vector3.Lerp(velocity,c.incoming+impulse,edge);
            spin=Vector3.Lerp(spin,turn,edge);
        }

        internal static Vector3 PatchSpin(BeachAction action,Vector3 initial,Vector3 relative,
            Vector3 normal,Vector3 wrist,Vector3 impulse,bool forearm)
        {
            float drive=impulse.magnitude;
            if(drive<.0001f)return initial;
            var axis=impulse/drive;
            bool overhead=action==BeachAction.Set;
            bool strike=action==BeachAction.Spike;
            bool serve=action==BeachAction.Serve;
            // A broad platform spreads the incoming shear. A pair of
            // cupped hands can also damp twist around the delivery axis.
            float shear=overhead ? .22f : forearm ? .28f :
                action==BeachAction.Dive ? .60f : serve ? .24f : .44f;
            float roll=forearm ? 0 : strike ? .94f : serve ? .71f : overhead ? .25f : .44f;
            const float radius=VolleyBall.Radius;
            var rub=relative*shear-radius*Vector3.Cross(initial,axis);
            var torque=.4f*Vector3.Cross(axis,rub)+(.042f*drive)*Vector3.Cross(axis,normal);
            var change=torque*(1.5f/radius);
            var twist=Vector3.Project(initial,axis);
            if(overhead)change-=.25f*(initial-twist)+.78f*twist;
            else if(forearm)change-=.16f*twist;
            change+=roll*Vector3.ProjectOnPlane(wrist,axis);
            // Limit the instantaneous moment to an eccentricity within
            // the compressed contact patch. A graze cannot reverse all
            // the spin on a ball travelling at match speed.
            float maxArm=overhead ? .021f : .026f;
            return initial+Vector3.ClampMagnitude(change,1.5f*maxArm*drive/(radius*radius));
        }

        private void Release(ContactEvent c,Vector3 velocity,Vector3 spin,bool extra=false)
        {
            c.outgoing=velocity;c.spinOut=spin;
            Rigs[c.player].Body.BeachRecoil((c.incoming-velocity)*(BeachPose.BallMass/77f),
                c.point,(1-c.fraction)*Dt);
            if(extra)brushes.Add(c);else Impact=c;
            Ball.Strike(c.point,velocity,spin);
            Ball.ContinueStrike((1-c.fraction)*Dt);
        }

        private static void VerifyShotLimits()
        {
            // A single pad cannot produce a powerful spike from a
            // fingertip graze. The same stroke with the palm supporting
            // the ball should keep the requested line.
            var c=new ContactEvent { incoming=Vector3.back*3, surfaceVelocity=Vector3.forward*5,
                normal=Vector3.forward, point=Vector3.up*2.8f, fraction=.5f };
            var pads=new Vector3[HandSurface.PadCount];
            var target=Vector3.forward*17+Vector3.right*2;
            var v=target;
            var spin=Vector3.right*23;
            EdgeStroke(c,pads,pads,ref v,ref spin);
            if(v.z<5 || v.z>7.2f || spin.magnitude>=23)
                throw new InvalidOperationException("Beach unsupported tip");
            pads[0]=c.point-Vector3.forward*(VolleyBall.Radius+HandSurface.radii[0]);
            v=target;
            EdgeStroke(c,pads,pads,ref v,ref spin);
            if((v-target).sqrMagnitude>1e-8f)
                throw new InvalidOperationException("Beach palm leverage");

            c.incoming=new Vector3(2,-3,-1);
            c.surfaceVelocity=new Vector3(-.25f,3,.7f);
            c.normal=Vector3.up;
            v=new Vector3(0,13,4);
            if(!SetInPlane(c,ref v) || Mathf.Abs(v.x)>.0001f || v.z<=0 ||
                Vector3.Dot(v-c.surfaceVelocity,c.normal)<.7f)
                throw new InvalidOperationException("Beach overhead exit");
            var impulse=v-c.incoming;
            if(impulse.sqrMagnitude>1.95f*Vector3.Dot(c.surfaceVelocity-c.incoming,impulse)+.001f)
                throw new InvalidOperationException("Beach set work");
            var initial=new Vector3(4,5,2);
            spin=PatchSpin(BeachAction.Set,initial,c.incoming-c.surfaceVelocity,c.normal,
                Vector3.right*5,impulse,false);
            float moment=(spin-initial).magnitude*VolleyBall.Radius*VolleyBall.Radius/1.5f;
            if(spin.sqrMagnitude<.0001f || moment>.02101f*impulse.magnitude ||
                PatchSpin(BeachAction.Pass,initial,c.incoming,c.normal,Vector3.zero,Vector3.zero,true)!=initial)
                throw new InvalidOperationException("Beach contact moment");
        }

        internal static void VerifyLimbContact()
        {
            VerifyShotLimits();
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
