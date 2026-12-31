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
        private int nearBall,nearNet,releasedHit=-1,impactNetHits,clearedReception=-1;
        private readonly System.Collections.Generic.List<ContactEvent> brushes=new System.Collections.Generic.List<ContactEvent>(3);
        internal ContactEvent[] Brushes => brushes.Count>0 && brushes[0].tick==Tick ? brushes.ToArray() : null;

        private void RememberLimbs(bool tail=false)
        {
            nearBall=nearNet=0;brushes.Clear();
            if(Rigs==null || !tail && !Rules.Live && !(Serving && Tossed && serveClick))return;
            for(int i=0;i<4;i++)
            {
                // Allow for a horizontal dive, plus one physics step of flight.
                var p=Players[i];
                var d=Ball.Position-p.feet;
                if(!tail && Rules.Live && Mathf.Abs(p.feet.z)<1.55f && Mathf.Abs(p.feet.x)<5.38f &&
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

        // Only the isolated rules fixture scores body contact with the
        // mesh. Antenna contact still matters in every match.
        internal bool StrictNetTest;
        private NetEntry pendingNet;
        private void FindPlayingContact()
        {
            pendingNet=null;
            if(nearNet==0 || !Rules.Live)return;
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
                        // Ignore the mesh before comparing times so a sleeve
                        // cannot suppress a later ball or antenna contact.
                        if(!rod && !StrictNetTest)continue;
                        if(pendingNet!=null && pendingNet.fraction<=t)continue;
                        pendingNet=new NetEntry {tick=Tick,player=id,hand=hand,probe=j,radius=r[j],
                            fraction=t,from=a[j],to=b[j],antenna=rod};
                    }
                }
            }
        }

        // A hand on the ball and a sleeve in the tape can be less than
        // one tick apart. Resolve earlier legal play (or an earlier fault)
        // first. A new deflection replaces the remaining flight interval.
        private bool BeforeNet(float t) => pendingNet==null || t<pendingNet.fraction;

        private bool CallNetFault()
        {
            if(pendingNet==null || !Rules.Live)return false;
            var hit=pendingNet;
            float start=brushes.Count!=0 ? brushes[brushes.Count-1].fraction :
                Impact?.tick==Tick ? Impact.fraction : 0;
            float local=Mathf.InverseLerp(start,1,hit.fraction);
            pendingNet=null;
            if(Ball.FloorBefore(local) ||
                (Ball.HitPost || Ball.HitRod) && Ball.SplitFlight && Ball.SplitTime<=local)return false;
            NetTouch=hit;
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

        // A deflection can cross a hand-width gap between different parts
        // of a player while they are still falling or presenting a platform.
        // Once the ball has left that envelope there is no re-arming the
        // first-touch exemption on a new flight, even in the same pose.
        private float ContactSpan(Vector3 from)
        {
            const float close=.060f;
            // While the ball is still nestled between the torso and
            // arms, a late rebound must remain physical even on the
            // second or third touch. It does not inherit a first-touch
            // exemption. Releasing the skin ends this extended sweep.
            if(Impact==null)return close;
            if(!FirstPlatform())
                return Impact.hand<0 && !Impact.controlled && releasedHit!=Hits ? .14f : close;
            if(clearedReception==Hits)return close;
            int id=Impact.player;
            var p=Players[id];
            bool dive=p.action==BeachAction.Dive;
            if(p.turn==Hits || !dive && p.action!=BeachAction.Pass ||
                (nearBall&(1<<id))==0) {clearedReception=Hits;return close;}
            float until=p.meet+(dive ? .145f : .385f);
            float span=Mathf.Clamp(until-hitAt,close,.29f);
            if(Clock-Dt-hitAt>=span)return close;
            bool Near(Vector3[] skin,float[] radii)
            {
                for(int i=0;i<skin.Length;i++)
                {
                    float reach=VolleyBall.Radius+radii[i]+.146f;
                    if((skin[i]-from).sqrMagnitude<=reach*reach)return true;
                }
                return false;
            }
            var before=previousSkin[id];
            if(Near(before.body.position,BodySurface.Radii) ||
                Near(before.left.centres,HandSurface.radii) ||
                Near(before.right.centres,HandSurface.radii))return span;
            clearedReception=Hits;
            return close;
        }

        private bool TryLimbBounce(Vector3 from,int previousNetHits,bool beforeObstacle=false)
        {
            // A changing net constraint is not a straight flight segment.
            bool serving=Serving && Tossed && serveClick;
            if(!Rules.Live && !serving || Rigs==null)return false;
            bool afterObstacle=!beforeObstacle && Ball.SplitFlight;
            float start=afterObstacle ? Ball.SplitTime : 0;
            float stop=beforeObstacle ? Ball.SplitTime : 1;
            if(stop<=start)return false;
            if(afterObstacle)
            {
                previousNetHits=Ball.NetHits;
                from=Ball.ExitPoint;
            }
            // A first forearm reception can deflect onto the player's
            // head or chest during that same action. Unlike a new attempt,
            // this response changes trajectory but not the touch count.
            // Exiting a probe is not the same as starting a new action.
            // A forearm-to-head deflection can cross a short air gap.
            // A tipped ball can briefly clear both hands on its way to
            // the blocker's head. Only extend the short glance window
            // during that very jump, before a new play or a net bounce.
            bool sameJump=false;
            if(Rules.LastBlock && Impact!=null && Impact.player==Rules.LastPlayer)
            {
                var blocker=Players[Rules.LastPlayer];
                sameJump=blocker.Air && blocker.action==BeachAction.Block &&
                    Mathf.Abs(blocker.feet.z)<1.18f && blocker.turn!=Hits;
            }
            bool ongoing=Rules.LastBlock ? releasedHit!=Hits || sameJump : Impact!=null &&
                (FirstPlatform() || Impact.hand<0 && !Impact.controlled ||
                 (SoftHand() || PassiveDiveArm()) && releasedHit!=Hits) &&
                Players[Rules.LastPlayer].turn!=Hits;
            float span=!Ball.SplitFlight && !serving && ongoing && Clock-Dt-hitAt<.29f ? ContactSpan(from) : 0;
            if(span>0 && Clock-Dt-hitAt<span &&
                previousNetHits==impactNetHits && (nearBall&(1<<Rules.LastPlayer))!=0 &&
                ResolveGlance(Rules.LastPlayer,from,0,previousNetHits,Rules.LastBlock,span))
            {
                FinishBounce(Rules.LastPlayer,Rules.LastBlock,from,previousNetHits);
                return true;
            }
            Vector3 end=beforeObstacle ? Ball.IncomingEnd : Ball.SweepEnd;
            Vector3 travel=end-from;
            var first=new Brush{time=float.PositiveInfinity,id=-1};

            for(int i=0;i<4;i++)
            {
                if((nearBall&(1<<i))==0)
                {
                    if(!beforeObstacle && i==Rules.LastPlayer)releasedHit=Hits;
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
                // The striking hand has already unloaded against the ball.
                // Let a real gap re-arm the ordinary (scored) sweep promptly.
                bool strike=returning && strikeContact!=null && Impact==strikeContact;
                float clearance=strike ? .001f : .018f;
                bool latched=returning && releasedHit!=Hits;
                if(latched && strike && ClearStrike(before,from,clearance))
                {
                    releasedHit=Hits;
                    latched=false;
                }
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
                if(!beforeObstacle && latched && clear)releasedHit=Hits;

                void Scan(Vector3[] a,Vector3[] b,float[] radii,int hand)
                {
                    bool arm=hand>=0;
                    for(int j=0;j<a.Length;j++)
                    {
                        float radius=radii[j]+VolleyBall.Radius;
                        if(latched)
                        {
                            if((end-b[j]).sqrMagnitude<(radius+clearance)*(radius+clearance))clear=false;
                            continue;
                        }
                        if(i/2!=sideOfBall || !retrieval && end.z*forward>0)continue;
                        var step=b[j]-a[j];
                        var delta=travel-(1-start)*step;
                        var gap=from-(a[j]+start*step);
                        // Clip to the legal side even if the ball crossed the
                        // net plane and reached the hand within a single tick.
                        if(!SkinTime(gap+entry*delta,(1-entry)*delta,radius,out float u))continue;
                        float local=Mathf.Lerp(entry,1,u);
                        float at=Mathf.Lerp(start,1,local);
                        if(at>=first.time || beforeObstacle && at>=stop)continue;
                        bool raised=arm && atNet && (AboveTape(before.left,currentSkin.left,at) ||
                            AboveTape(before.right,currentSkin.right,at));
                        if(raised && sameBlock)continue;
                        bool block=raised && Rules.LastTeam!=i/2;
                        var normal=(gap+local*delta).normalized;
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
            if(first.id<0 || !BeforeNet(first.time) || !Ball.BeforeFloor(first.time))return false;
            if(beforeObstacle)Ball.InterceptBeforeObstacle();
            var point=from+travel*((first.time-start)/(1-start));
            var contact=new ContactEvent{
                tick=Tick,player=first.id,hand=first.hand,probe=first.probe,
                startFraction=start,fraction=first.time,radius=first.radius,point=point,from=from,to=end,
                surfaceFrom=first.start,surfaceTo=first.end,normal=first.normal,
                surfaceVelocity=first.speed,incoming=Ball.IncomingAt(first.time),spinIn=Ball.SpinAt(first.time),
                controlled=first.directed,block=first.block};
            impactNetHits=previousNetHits;
            contact.easyReceive=first.id==0 && !serving && !first.block && EasyReception &&
                !High(Players[0].action) && Players[0].action!=BeachAction.Block && OutsideLane==0;
            contact.easySet=Easy && !Auto && !serving && first.id==0 && first.hand>=0 && !first.block &&
                Rules.LastTeam==0 && Rules.LastPlayer==1 && Rules.Touches==1 && OutsideLane==0 &&
                Players[0].turn==Hits && Players[0].action==BeachAction.Set && Mathf.Abs(Clock-Players[0].meet)<=.18f;
            if(first.directed || contact.easyReceive || contact.easySet)
            {
                Send(Players[first.id],contact);
                return true;
            }
            if(!Rules.Touch(first.id,first.block))
            {
                FaultRebound(contact);
                return true;
            }
            DeflectLimb(contact,previousNetHits);
            return true;
        }

        // A dead ball wedged between a diving chest and the sand
        // takes weight. Feed the constraint into both sides of the
        // collision before sweeping the last bounce. The feet and
        // hips continue their slide, only the chest pivots.
        private void SupportDiver()
        {
            var ball=Ball.Position;
            for(int i=0;i<4;i++)
            {
                var p=Players[i];
                bool close=p.action==BeachAction.Dive && ball.y<VolleyBall.Radius+.056f &&
                    (nearBall&(1<<i))!=0 && !Ball.InSea;
                if(!close && p.chestTilt<=0)continue;
                var body=Rigs[i].Body;
                float need=0;
                if(close)
                {
                    body.ContactBody(currentSkin.body);
                    need=body.ChestClearance(currentSkin.body,ball);
                }
                if(need>p.chestTilt)
                {
                    p.chestTilt=Mathf.Min(need,p.chestTilt+3.7f);
                    p.chestDrop=0;
                }
                else
                {
                    p.chestDrop=Mathf.Min(p.chestDrop+Dt*1250f,220f);
                    p.chestTilt=Mathf.Max(need,p.chestTilt-Mathf.Min(
                        Dt*p.chestDrop,.025f+p.chestTilt*.18f));
                }
                if(p.chestTilt>0)body.BraceChest(p.chestTilt);
            }
        }

        // The whistle freezes the verdict, not the ball. Sweep the last free
        // segment after the bounce, including teammates and the other side.
        // No player can start a directed action here. Store the impulse for
        // replay, never send it to the scorer or ask the AI for a new plan.
        private void LooseContact()
        {
            int visited=0;
            for(int n=0;n<3 && Ball.LooseArc(out var from,out float start);n++)
            {
                var end=Ball.Position;
                var first=new Brush{id=-1,time=2};
                for(int id=0;id<4;id++)
                {
                    if(((nearBall & ~visited)&(1<<id))==0)continue;
                    var prev=previousSkin[id];
                    currentSkin.Read(Rigs[id].Body);
                    Scan(prev.body.position,currentSkin.body.position,BodySurface.Radii,-1);
                    Scan(prev.left.centres,currentSkin.left.centres,HandSurface.radii,0);
                    Scan(prev.right.centres,currentSkin.right.centres,HandSurface.radii,1);
                    void Scan(Vector3[] a,Vector3[] b,float[] r,int hand)
                    {
                        for(int i=0;i<r.Length;i++)
                        {
                            var step=b[i]-a[i];
                            var gap=from-(a[i]+step*start);
                            var delta=end-from-step*(1-start);
                            if(!SkinTime(gap,delta,r[i]+VolleyBall.Radius,out float u) || u>=first.time)continue;
                            var normal=(gap+delta*u).normalized;
                            var velocity=Vector3.ClampMagnitude(step/Dt,hand<0 ? 8 : 12);
                            if(Vector3.Dot(Ball.IncomingAt(u)-velocity,normal)>-.08f)continue;
                            first=new Brush{id=id,time=u,normal=normal,speed=velocity,hand=hand,
                                probe=i,start=a[i],end=b[i],radius=r[i]};
                        }
                    }
                }
                if(first.id<0)return;
                float t=Mathf.Lerp(start,1,first.time);
                var c=new ContactEvent{tick=Tick,player=first.id,hand=first.hand,probe=first.probe,
                    post=true,startFraction=start,fraction=t,radius=first.radius,from=from,to=end,
                    point=Vector3.Lerp(from,end,first.time),surfaceFrom=first.start,surfaceTo=first.end,
                    normal=first.normal,surfaceVelocity=first.speed,
                    incoming=Ball.IncomingAt(first.time),spinIn=Ball.SpinAt(first.time)};
                var spin=c.spinIn;
                var v=VolleyBall.Rebound(c.incoming,c.surfaceVelocity,c.normal,.40f,.27f,ref spin);
                // A diving chest can pin the ball against the sand. The
                // ground supports it instead of rebounding it repeatedly
                // between sand and torso within the same 8 ms interval.
                if(c.point.y<VolleyBall.Radius+.016f && c.normal.y<-.08f && v.y<0)
                {
                    v.y=Mathf.Max(v.y,-(c.point.y-VolleyBall.Radius)/Dt);
                    var flat=Flat(c.normal);
                    float depth=VolleyBall.Radius+c.radius-Vector3.Distance(c.point,
                        Vector3.Lerp(c.surfaceFrom,c.surfaceTo,c.fraction));
                    float compression=Mathf.Clamp(depth/.035f,0,.65f);
                    // The supporting sand blocks the downward component.
                    // A nearly vertical squeeze mostly indents the soft
                    // surfaces. Keep the tangential impulse bounded as the
                    // load rolls from chest to sleeve, even at zero slope.
                    float closing=Vector3.Dot(c.surfaceVelocity-v,c.normal);
                    var push=flat*(Mathf.Max(0,closing+compression)/(flat.sqrMagnitude+.26f));
                    v+=Vector3.ClampMagnitude(push,1.24f);
                }
                visited|=1<<c.player;
                Release(c,v,spin,true);
                if(t>=.99999f)return;
            }
        }

        // A whistle does not cancel the collision. Keep its sub-step
        // for the replay without recording a legal stroke or a new mark.
        private void FaultRebound(ContactEvent c)
        {
            c.fault=true;
            c.controlled=false;
            var spin=c.spinIn;
            var v=VolleyBall.Rebound(c.incoming,c.surfaceVelocity,c.normal,
                c.block ? .58f : .43f,.29f,ref spin);
            Release(c,v,spin,true);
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
            if(c.block || FirstPlatform() || c.hand<0 || SoftHand() || PassiveDiveArm())
                ResolveGlance(c.player,c.point,c.fraction,previousNetHits,c.block);
            Announce(Players[c.player],c.block ? "拦网" : "身体触球",c.block ? 1.3f : .32f);
            FinishBounce(c.player,c.block,c.point,previousNetHits);
        }

        private void FinishBounce(int player,bool block,Vector3 point,int previousNetHits)
        {
            if(Rules.RallyOver || CallNetFault())return;
            if(Ball.HitRod)Rules.Fault(Rules.LastPlayer,"触标志杆");
            else if(Ball.HitPost)Rules.Fault(Rules.LastPlayer,"触网柱");
            else if(Ball.Landed)FloorDecision();
            else
            {
                int team=player/2;
                bool over=block && Ball.Velocity.z*Forward(team)>0;
                Plan(over ? 1-team : team);
                if(!CheckCourt(point,Ball.Position,previousNetHits!=Ball.NetHits))return;
                if(previousNetHits!=Ball.NetHits)ReadNet();
            }
        }

        private bool SoftHand()
        {
            if(Rules.LastServe || Impact==null || Impact.hand<0 || Impact.probe>=HandSurface.Wrist)return false;
            var action=Players[Impact.player].action;
            return action==BeachAction.Dive || action==BeachAction.Pass ||
                action==BeachAction.Set && !Impact.controlled;
        }

        // A dive after a block is already the team's second hit. Keep the
        // opposite arm in the sweep without granting a first-pass exemption.
        private bool PassiveDiveArm() => Rules.Touches>1 && Impact!=null && !Impact.controlled &&
            Impact.hand>=0 && Impact.probe>=HandSurface.Wrist && Players[Impact.player].action==BeachAction.Dive;

        private const float SupportDepth=.018f;
        private static bool SharedDivePlatform(ContactEvent first,ContactEvent other)
        {
            if(other.hand<0 || other.hand==first.hand || other.probe<HandSurface.Wrist)return false;
            float elapsed=(other.tick-first.tick+other.fraction-first.fraction)*Dt;
            if(elapsed>.004f || (other.surfaceVelocity-first.surfaceVelocity).sqrMagnitude>1f)return false;
            // Both arms must already support the incoming path. A rebound
            // redirected onto a separate arm is still a distinct contact.
            var centre=Vector3.Lerp(other.surfaceFrom,other.surfaceTo,other.fraction);
            var offset=first.point-(centre-other.surfaceVelocity*elapsed);
            float reach=VolleyBall.Radius+other.radius;
            return offset.sqrMagnitude<=(reach+SupportDepth)*(reach+SupportDepth) &&
                SkinTime(offset,(first.incoming-other.surfaceVelocity)*elapsed,reach,out _);
        }

        private static bool SameBodyPatch(int a,int b,bool firstReception)
        {
            // Keep adjacent pads of a shoe latched together. During a first
            // reception the ball can leave the toes and hit the same shin
            // before the receiving action ends. Sweep that surface separately.
            int Group(int i)
            {
                if(i<BodySurface.SideStart(0)) return i<3 || i==12 ? 0 : 1;
                int side=i<BodySurface.SideStart(1) ? 0 : 1;
                int local=i-BodySurface.SideStart(side);
                return 2+side*3+(local<5 ? 0 : firstReception && local>=19 ? 2 : 1);
            }
            return Group(a)==Group(b);
        }

        private bool FirstPlatform()
        {
            if(Rules.LastServe || Rules.LastBlock || Rules.Touches!=1 || Impact==null ||
                Rules.LastPlayer!=Impact.player) return false;
            if(Impact.hand<0)return Impact.easyReceive || !Impact.controlled;
            var p=Players[Impact.player];
            // Never extend this exception to an overhead finger pass.
            return Impact.probe>=HandSurface.Wrist ||
                (p.action==BeachAction.Pass || p.action==BeachAction.Dive) && Impact.point.y-p.feet.y<1.32f;
        }

        // A block can deflect onto the other hand. A first low
        // reception may glance into the head or trunk. Advance each
        // residual arc only once and keep its impulse for replay.
        private bool ResolveGlance(int id,Vector3 from,float start,int nets,bool block,float span=.06f)
        {
            if(Ball.NetHits!=nets || start>=.99999f)return false;
            bool diveArm=PassiveDiveArm();
            bool firstReception=FirstPlatform();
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
                        if(hand<0 && Impact.hand<0 && SameBodyPatch(i,Impact.probe,firstReception))continue;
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
                        if(Impact.tick!=Tick && at-hitAt>span)continue;
                        var normal=(gap+t*step).normalized;
                        var speed=Vector3.ClampMagnitude(delta/Dt,block ? 6 : 11);
                        if(Vector3.Dot(Ball.IncomingAt(t)-speed,normal)>=-.06f)continue;
                        hit=new Brush{id=id,time=t,normal=normal,speed=speed,hand=hand,probe=i,
                            start=a,end=b,radius=radius};
                    }
                }
                if(block)
                {
                    // Count the whole block once, but resolve and record
                    // wrist-to-head and arm deflections as separate impulses.
                    Check(before.body.position,currentSkin.body.position,BodySurface.Radii,-1,BodySurface.Radii.Length);
                    Check(before.left.centres,currentSkin.left.centres,HandSurface.radii,0,HandSurface.radii.Length);
                    Check(before.right.centres,currentSkin.right.centres,HandSurface.radii,1,HandSurface.radii.Length);
                }
                else
                {
                    if(!diveArm)Check(before.body.position,currentSkin.body.position,BodySurface.Radii,-1,BodySurface.Radii.Length);
                    if(Impact.hand<0 || SoftHand())
                    {
                        Check(before.left.centres,currentSkin.left.centres,HandSurface.radii,0,HandSurface.radii.Length);
                        Check(before.right.centres,currentSkin.right.centres,HandSurface.radii,1,HandSurface.radii.Length);
                    }
                    else if(diveArm || !Impact.controlled && firstReception && Impact.probe>=HandSurface.Wrist)
                    {
                        // A shank off one forearm can enter the opposite hand
                        // before both arms are clear. Keep the original arm
                        // latched and resolve only the new passive contact.
                        if(Impact.hand==1)
                            Check(before.left.centres,currentSkin.left.centres,HandSurface.radii,0,HandSurface.radii.Length);
                        else
                            Check(before.right.centres,currentSkin.right.centres,HandSurface.radii,1,HandSurface.radii.Length);
                    }
                }
                if(hit.id<0 || !BeforeNet(Mathf.Lerp(start,1,hit.time)) || !Ball.BeforeFloor(hit.time))break;
                var c=new ContactEvent{tick=Tick,player=id,hand=hit.hand,probe=hit.probe,block=block,
                    startFraction=start,fraction=Mathf.Lerp(start,1,hit.time),from=from,to=from+travel,
                    point=from+hit.time*travel,surfaceFrom=hit.start,surfaceTo=hit.end,radius=hit.radius,
                    normal=hit.normal,surfaceVelocity=hit.speed,incoming=Ball.IncomingAt(hit.time),spinIn=Ball.SpinAt(hit.time)};
                var spin=c.spinIn;
                var speed=VolleyBall.Rebound(c.incoming,c.surfaceVelocity,c.normal,.45f,.29f,ref spin);
                Release(c,speed,spin,true);
                // A second and distinct contact still rebounds for the
                // post-whistle tail. Counting and collision are independent.
                if(!block && (Rules.Touches>1 || !firstReception))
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
                    bool shared=diveArm && gap<=SupportDepth && SharedDivePlatform(Impact,c);
                    if(!adjacent && !shared && gap>.005f)
                    {
                        c.fault=true;
                        // Use the same fourth-hit / consecutive-hit
                        // precedence as any other separated touch.
                        Rules.Touch(id);
                        break;
                    }
                }
                start=c.fraction;from=c.point;
            }
            return brushes.Count>0;
        }

        // Technical strokes, including Pro, need an actual arm contact in
        // the active phase. An Easy receive can additionally lift a real
        // first body contact with the same click in TryLimbBounce.
        private bool CanDirect(Runner p,int hand,int sample,float when,bool serving)
        {
            float age=when-p.meet;
            bool palm=sample<=HandSurface.Wrist+1;
            if(serving)return p.action==BeachAction.Serve && hand==1 && palm && age>=-.036f && age<=.082f;
            if(p.turn!=Hits || when-hitAt<.035f)return false;
            // This is reached only after a closing sweep against actual
            // skin. Allow a small timing error on the selected player's
            // stroke, never on a collision with the torso or a free arm.
            bool local=!Bot(p.id) && Receiver==p.id && GoalTeam==0 &&
                (Need==p.action || High(Need) && High(p.action) || HandsHigh && p.action==BeachAction.HighPass);
            float extra=local ? (Easy ? (High(p.action) ? .092f : .033f) : .024f) : 0;
            switch(p.action)
            {
                case BeachAction.Spike:
                case BeachAction.Tip:return hand==1 && palm && age>=-.032f-extra && age<=.052f+extra;
                case BeachAction.HighPass:
                case BeachAction.Set:return palm && age>=-.043f-extra && age<=.068f+extra;
                case BeachAction.Pass:return age>=-.057f-extra && age<=.08f+extra;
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
            public bool controlled,block,fault,post;
            public bool easyReceive,easySet,assisted;
            public float startFraction,fraction,radius;
            public float Time => (tick-1+fraction)*Dt;
            public Vector3 from,to,point,surfaceFrom,surfaceTo,normal,surfaceVelocity;
            // surfaceVelocity is the incoming sweep. A finite-mass arm
            // changes velocity at impact, just as the ball does.
            public Vector3 releaseSurfaceVelocity;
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
                    if(offset.sqrMagnitude>(r+SupportDepth)*(r+SupportDepth) ||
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

        // A player driving into a slightly offset ball can still turn the
        // wrists into the line of the pass. Restrict that allowance to a
        // loaded surface near the intended platform or setting window.
        private bool SupportedReach(ContactEvent c,BeachAction action)
        {
            if(Auto || Bot(c.player) && action!=BeachAction.Set || Receiver!=c.player || GoalTeam!=c.player/2 || Need!=action ||
                action!=BeachAction.Set && action!=BeachAction.Pass || c.hand<0)return false;
            var p=Players[c.player];
            var offset=Quaternion.Euler(0,-p.yaw,0)*(c.point-p.feet)-Offset(action);
            float reach=action==BeachAction.Set ? .44f : .53f;
            var speed=c.surfaceVelocity-c.incoming;
            return p.turn==Hits && Mathf.Abs(offset.y)<.26f && Flat(offset).sqrMagnitude<reach*reach &&
                Vector3.Dot(speed,c.normal)>.38f*speed.magnitude;
        }

        // At the edge of a platform or on an emergency body save the
        // normal technical stroke can be unavailable. Keep the original
        // swept contact, its time, region and momentum. A short upward
        // push is less precise than a two-arm platform. Separate from
        // the struck surface instead of directing the ball through it.
        private static Vector3 EasyLift(ContactEvent c,Vector3 target)
        {
            var n=c.normal;
            var drift=Flat(c.incoming)*.09f+Flat(c.surfaceVelocity)*.12f;
            var v=Flat(target)*(c.hand<0 ? .71f : .90f)+Vector3.ClampMagnitude(drift,1.05f);
            v.y=Mathf.Clamp(target.y,6.8f,9.4f);
            float separation=Vector3.Dot(c.surfaceVelocity-v,n)+.32f;
            if(separation>0)
            {
                var outwards=n.y<0 ? Flat(n) : n;
                v+=Vector3.ClampMagnitude(outwards*(separation/Mathf.Max(.05f,outwards.sqrMagnitude)),4.2f);
            }
            return v;
        }

        private bool SupportShot(ContactEvent c,BeachAction action,ref Vector3 v)
        {
            bool set=action==BeachAction.Set;
            if(set && !SetInPlane(c,ref v))return false;
            var impulse=v-c.incoming;
            var support=ContactSupport(c,impulse.normalized,out bool platform);
            float alignment=Vector3.Dot(support,impulse.normalized);
            bool highPass=action==BeachAction.HighPass;
            bool bodyPass=c.player==0 && frontRead==Hits && action==BeachAction.Pass && platform;
            bool loaded=SupportedReach(c,action) || highPass && alignment>.56f || bodyPass;
            // A grazing fingertip cannot deliver the same high, precise
            // pass as two planted forearms. Permit a smaller deflection,
            // with the actual patch steering the ball on a wide contact.
            if(set)return ReleaseSet(c,support,loaded,ref v);
            if(alignment<(loaded ? .585f : .64f))return false;
            bool finger=!platform && c.probe>=HandSurface.PadCount && c.probe<HandSurface.Wrist;
            float grip=highPass || bodyPass ? .85f : loaded ? (finger ? .40f : .56f) : finger ? .255f : .341f;
            var aim=Vector3.RotateTowards(support,impulse.normalized,grip,0);
            var approach=c.surfaceVelocity-c.incoming;
            float reach=action==BeachAction.Dive ? 1.84f : finger && !highPass ? 1.62f : 1.95f;
            float max=reach*Mathf.Max(0,Vector3.Dot(approach,aim));
            v=c.incoming+aim*Mathf.Min(impulse.magnitude,max);
            // Close to the net, cushion a controlled first platform pass back
            // toward the setter. Re-angle before separation, never in flight.
            if(!Auto && Bot(c.player) && action==BeachAction.Pass && platform && Rules.Touches==1 &&
                OutsideLane==0 && c.controlled && c.point.y<2.43f)
            {
                float line=Forward(c.player/2);
                if(c.point.z*line<0 && v.z*line>0 && (c.point.z+v.z*Mathf.Clamp(v.y*.175f,.6f,1.8f))*line>-.46f)
                {
                    var toSetter=Vector3.RotateTowards(aim,impulse.normalized,.128f,0);
                    var soft=c.incoming+toSetter*Mathf.Min((v-c.incoming).magnitude,
                        reach*Mathf.Max(0,Vector3.Dot(approach,toSetter)));
                    if(soft.z*line<v.z*line && Vector3.Dot(soft-c.surfaceVelocity,c.normal)>=.12f*Vector3.Dot(approach,c.normal))
                        v=soft;
                }
            }
            return Vector3.Dot(v-c.surfaceVelocity,c.normal)>=.12f*Vector3.Dot(approach,c.normal);
        }

        private static bool ReleaseSet(ContactEvent c,Vector3 support,bool loaded,ref Vector3 v)
        {
            float alignment=Vector3.Dot(support,(v-c.incoming).normalized);
            if(alignment>=.925f)return true;
            if(!loaded || alignment<.78f)return false;
            // A one-sided set loses range as the load moves off the pads.
            // Keep it in the setter's delivery plane and recheck the work
            // and separation bounds after trading distance for control.
            float loss=Mathf.InverseLerp(.925f,.78f,alignment);
            v-=Flat(v)*(.32f*loss)+Vector3.up*(v.y*.12f*loss);
            return SetInPlane(c,ref v) && Vector3.Dot(support,(v-c.incoming).normalized)>=.78f;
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
        private readonly Vector3[] loads=new Vector3[HandSurface.radii.Length];

        // A knuckle poke has a small pressure surface. Solve the requested
        // change in velocity and spin together, distributing force only
        // among pads on the striking hand that are actually closing.
        // J is impulse per unit mass, T its moment divided by ball radius.
        private void KnuckleStroke(ContactEvent c,Vector3[] a,Vector3[] b,ref Vector3 velocity,ref Vector3 spin)
        {
            const float r=VolleyBall.Radius;
            const float mu=.37f;
            const float weight=.73f;
            patch[0]=c.normal;
            loads[0]=Vector3.zero;
            int count=1;
            for(int i=0;i<HandSurface.Wrist;i++)
            {
                if(i==c.probe)continue;
                var d=c.point-Vector3.Lerp(a[i],b[i],c.fraction);
                float reach=r+HandSurface.radii[i]+.014f;
                if(d.sqrMagnitude>reach*reach || Vector3.Dot(d,b[i]-a[i]-Dt*c.incoming)<=0)continue;
                loads[count]=Vector3.zero;
                patch[count++]=d.normalized;
            }
            var goal=velocity-c.incoming;
            var roll=(spin-c.spinIn)*(r/1.5f);
            var impulse=Vector3.zero;
            var moment=Vector3.zero;
            for(int pass=0;pass<10;pass++)
            {
                for(int j=0;j<count;j++)
                {
                    int i=(pass&1)==0 ? j : count-1-j;
                    var n=patch[i];
                    var previous=loads[i];
                    // Rotation couples to shear, never to a radial force.
                    var lack=goal-impulse;
                    float radial=Vector3.Dot(lack,n);
                    var tangent=lack-radial*n+weight*Vector3.Cross(n,roll-moment);
                    var trial=previous+n*radial+tangent/(1+weight);
                    float pressure=Mathf.Max(0,Vector3.Dot(trial,n));
                    var shear=Vector3.ProjectOnPlane(trial,n);
                    var next=pressure*n+Vector3.ClampMagnitude(shear,mu*pressure);
                    var delta=next-previous;
                    loads[i]=next;
                    impulse+=delta;
                    moment-=Vector3.Cross(n,delta);
                }
            }
            // Preserve separation from the first pad throughout unloading.
            var approach=c.surfaceVelocity-c.incoming;
            float closing=Mathf.Max(0,Vector3.Dot(approach,c.normal));
            float normal=Vector3.Dot(impulse,c.normal);
            float min=closing*1.08f;
            if(normal<min)impulse+=(min-normal)*c.normal;
            velocity=c.incoming+impulse;
            spin=c.spinIn+moment*(1.5f/r);
        }

        private void FinishStrike(ContactEvent c,bool soft,ref Vector3 velocity,ref Vector3 spin)
        {
            if(c.hand<0 || c.probe>=HandSurface.Wrist || !soft && c.probe<HandSurface.PadCount)return;
            var prev=previousSkin[c.player];
            var a=(c.hand==0 ? prev.left : prev.right).centres;
            var b=(c.hand==0 ? currentSkin.left : currentSkin.right).centres;
            if(soft || EdgeStroke(c,a,b,ref velocity,ref spin))
                KnuckleStroke(c,a,b,ref velocity,ref spin);
        }

        private static bool EdgeStroke(ContactEvent c,Vector3[] a,Vector3[] b,
            ref Vector3 velocity,ref Vector3 spin)
        {
            const float r=VolleyBall.Radius;
            float gap=1;
            for(int j=0;j<HandSurface.PadCount;j++)
                gap=Mathf.Min(gap,(c.point-Vector3.Lerp(a[j],b[j],c.fraction)).magnitude-r-HandSurface.radii[j]);
            float edge=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.010f,.039f,gap));
            if(edge<=0)return false;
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
            return true;
        }

        internal static Vector3 PatchSpin(BeachAction action,Vector3 initial,Vector3 relative,
            Vector3 normal,Vector3 wrist,Vector3 impulse,bool forearm)
        {
            bool overhead=action==BeachAction.Set || action==BeachAction.HighPass;
            bool strike=action==BeachAction.Spike;
            bool serve=action==BeachAction.Serve;
            // A broad platform spreads the incoming shear. A pair of
            // cupped hands can also damp twist around the delivery axis.
            float shear=overhead ? .22f : forearm ? .28f :
                action==BeachAction.Dive ? .60f : serve ? .24f : .44f;
            float roll=forearm ? 0 : strike ? .94f : serve ? .71f : overhead ? .25f : .44f;
            return VolleyBall.PatchTurn(initial,relative,normal,wrist,impulse,overhead,forearm,shear,roll);
        }

        private ContactEvent strikeContact;
        private Vector3 strikeTurn,strikeBall;

        private static bool ClearStrike(LimbFrame skin,Vector3 ball,float margin)
        {
            bool Clear(Vector3[] centres,float[] radii)
            {
                for(int j=0;j<centres.Length;j++)
                {
                    float r=VolleyBall.Radius+radii[j]+margin;
                    if((centres[j]-ball).sqrMagnitude<r*r)return false;
                }
                return true;
            }
            return Clear(skin.right.centres,HandSurface.radii) && Clear(skin.left.centres,HandSurface.radii)
                && Clear(skin.body.position,BodySurface.Radii);
        }

        // Find the plane tangent to the expanded pad that best separates
        // the whole relative sweep. The plane must contain the start on its
        // outside, too. Testing just the end misses a finger crossing the
        // ball and leaving on its far side within one step.
        private static Vector3 SweepPlane(Vector3 start,Vector3 end,float radius)
        {
            var axis=start.normalized;
            var normal=end.normalized;
            if(Vector3.Dot(normal,start)>=radius)return normal;
            float cosine=Mathf.Clamp01(radius/Mathf.Max(.00001f,start.magnitude));
            var tangent=Vector3.ProjectOnPlane(end,axis).normalized;
            if(tangent.sqrMagnitude<.5f)return axis;
            return axis*cosine+tangent*Mathf.Sqrt(Mathf.Max(0,1-cosine*cosine));
        }

        // A roll shot can release more slowly than the unloaded palm.
        // The normal impulse paid by the ball already includes the reduced
        // swing mass. Apply its reaction to the *arm*, including the part
        // of this tick after first contact. Solve all fingers as constraints
        // on that same rigid rotation, never as additional ball impulses.
        private static Vector3 FitStrike(Vector3[] before,Vector3[] after,Vector3 shoulder,
            Vector3 from,Vector3 to,Vector3 turn,ContactEvent first)
        {
            float start=first?.fraction ?? 0;
            float duration=(1-start)*Dt;
            if(duration<.000001f)return turn;
            float exit=0;
            if(first!=null)
            {
                var reaction=(first.outgoing-first.incoming)*(BeachPose.BallMass/BeachPose.SwingMass);
                exit=Mathf.Max(.12f,Vector3.Dot(first.outgoing-first.surfaceVelocity+reaction,first.normal));
            }
            for(int pass=0;pass<7;pass++)
            {
                var rotation=Quaternion.AngleAxis(turn.magnitude*Mathf.Rad2Deg,turn);
                Vector3 correction=Vector3.zero;
                float worst=.00001f;
                for(int j=0;j<=HandSurface.Wrist+1;j++)
                {
                    var initial=Vector3.Lerp(before[j],after[j],start);
                    var lever=rotation*(after[j]-shoulder);
                    var end=to-(shoulder+lever);
                    float r=VolleyBall.Radius+HandSurface.radii[j];
                    bool primary=first!=null && j==first.probe;
                    var n=primary ? first.normal : SweepPlane(from-initial,end,r);
                    float margin=primary ? exit*duration : .08f*duration;
                    float depth=r+margin-Vector3.Dot(end,n);
                    if(depth<=worst)continue;
                    var axis=Vector3.Cross(n,lever);
                    if(axis.sqrMagnitude<.0001f)continue;
                    correction=axis*(depth/axis.sqrMagnitude);
                    worst=depth;
                }
                if(worst<=.00001f)break;
                // Leave an exceptional jam to the ordinary contact sweep.
                // On a rolled spike the palm can outrun the ball for about
                // four steps. Leave enough shoulder rotation for the longest
                // finger before restoring the unloaded swing.
                turn=Vector3.ClampMagnitude(turn+correction,.36f);
            }
            return turn;
        }

        private void UnloadStrike(ContactEvent c)
        {
            var body=Rigs[c.player].Body;
            currentSkin.Read(body);
            var a=previousSkin[c.player].right.centres;
            var b=currentSkin.right.centres;
            strikeContact=c;
            strikeBall=Ball.SplitFlight ? Ball.IncomingEnd : Ball.SweepEnd;
            strikeTurn=FitStrike(a,b,body.StrikeShoulder,c.point,strikeBall,Vector3.zero,c);
            body.TurnStrikeArm(strikeTurn);
            float duration=(1-c.fraction)*Dt;
            if(duration>.000001f)
            {
                body.ContactSkin(currentSkin.left,currentSkin.right);
                var at=Vector3.Lerp(c.surfaceFrom,c.surfaceTo,c.fraction);
                c.releaseSurfaceVelocity=(b[c.probe]-at)/duration;
            }
            else c.releaseSurfaceVelocity-=(c.outgoing-c.incoming)*(BeachPose.BallMass/BeachPose.SwingMass);
        }

        // The pose clock already slows the remaining follow-through.
        // Carry the shoulder lag into that arc, easing it out after the
        // fingertips pass. Never track a rebound, block or subsequent hit.
        private void ContinueStrikeRecoil()
        {
            var c=strikeContact;
            if(c==null)return;
            float age=Clock-c.Time;
            if(Impact==null || age<=0 || age>=.128f || Rigs==null){strikeContact=null;return;}
            var body=Rigs[c.player].Body;
            // A wrist-first shot takes longer to clear the distal fingers
            // than a palm strike. Keep solving the outgoing sweep during
            // that follow-through. A net rebound still ends it immediately.
            float release=c.probe>=HandSurface.Wrist || c.outgoing.sqrMagnitude<9f*9f ? .078f :
                strikeTurn.sqrMagnitude>.105f*.105f ? .064f : .036f;
            if(c==Impact && age<release && (nearBall&(1<<c.player))!=0 && Rules.Live &&
                !Ball.SplitFlight && Ball.NetHits==impactNetHits && !Ball.Landed)
            {
                currentSkin.Read(body);
                strikeTurn=FitStrike(previousSkin[c.player].right.centres,currentSkin.right.centres,
                    body.StrikeShoulder,strikeBall,Ball.SweepEnd,strikeTurn,null);
                strikeBall=Ball.SweepEnd;
            }
            body.TurnStrikeArm(strikeTurn*Mathf.SmoothStep(1,0,Mathf.InverseLerp(release,.128f,age)));
        }

        private void Release(ContactEvent c,Vector3 velocity,Vector3 spin,bool extra=false)
        {
            c.outgoing=velocity;c.spinOut=spin;
            c.releaseSurfaceVelocity=c.surfaceVelocity;
            Rigs[c.player].Body.BeachRecoil((c.incoming-velocity)*(BeachPose.BallMass/77f),
                c.point,(1-c.fraction)*Dt);
            if(extra)brushes.Add(c);else Impact=c;
            Ball.Strike(c.point,velocity,spin);
            Ball.ContinueStrike((1-c.fraction)*Dt);
            if(!extra && c.controlled && c.hand==1 && Players[c.player].action==BeachAction.Spike)
                UnloadStrike(c);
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

        private static void VerifyStrikeRecoil()
        {
            // The ball departs below the unloaded wrist speed. The fingers
            // would catch up again on the next step without yielding.
            const int wrist=HandSurface.Wrist, finger=23;
            var before=new HandSurface().centres;
            var after=new HandSurface().centres;
            var at=Vector3.up*.60f;
            var c=new ContactEvent { fraction=.5f,probe=wrist,normal=Vector3.forward,
                point=at+Vector3.forward*(VolleyBall.Radius+HandSurface.radii[wrist]),
                incoming=Vector3.back*2,outgoing=Vector3.forward*9,surfaceVelocity=Vector3.forward*10 };
            before[wrist]=at-c.surfaceVelocity*(Dt*.5f);
            after[wrist]=at+c.surfaceVelocity*(Dt*.5f);
            before[finger]=new Vector3(0,.66f,-.04f);
            after[finger]=new Vector3(0,.66f,.08f);
            var end=c.point+c.outgoing*(Dt*.5f);
            var turn=FitStrike(before,after,Vector3.zero,c.point,end,Vector3.zero,c);
            var rotation=Quaternion.AngleAxis(turn.magnitude*Mathf.Rad2Deg,turn);
            var release=(rotation*after[wrist]-at)/(Dt*.5f);
            if(Vector3.Dot(c.outgoing-release,c.normal)<1.9f)
                throw new InvalidOperationException("Beach wrist recoil");
            before[finger]=rotation*after[finger];
            before[wrist]=rotation*after[wrist];
            after[finger]=new Vector3(0,.62f,.20f);
            float r=VolleyBall.Radius+HandSurface.radii[finger];
            var travel=Dt*c.outgoing;
            var gap=end-before[finger];
            if(!SkinTime(gap,travel+before[finger]-after[finger],r,out _))
                throw new InvalidOperationException("Beach follow-through fixture");
            turn=FitStrike(before,after,Vector3.zero,end,end+travel,turn,null);
            rotation=Quaternion.AngleAxis(turn.magnitude*Mathf.Rad2Deg,turn);
            if(SkinTime(gap,travel+before[finger]-rotation*after[finger],r,out _))
                throw new InvalidOperationException("Beach follow-through clearance");
        }

        internal static void VerifyLimbContact()
        {
            VerifyShotLimits();
            VerifyStrikeRecoil();
            // A rising ball crosses the shin after leaving the forefoot.
            // The two legs are mirrored and later team hits keep their latch.
            for(int side=0;side<2;side++)
            {
                int start=BodySurface.SideStart(side),toe=start+25,shin=start+13;
                if(SameBodyPatch(shin,toe,true) || !SameBodyPatch(toe+1,toe,true) ||
                    !SameBodyPatch(shin+1,shin,true) || !SameBodyPatch(shin,toe,false) ||
                    SameBodyPatch(BodySurface.SideStart(side^1)+25,toe,true) ||
                    !SkinTime(new Vector3(.005228f,-.138415f,.150885f),new Vector3(.009141f,.071776f,.008312f),
                        VolleyBall.Radius+BodySurface.Radii[shin],out float at) || Mathf.Abs(at-.86627f)>.0001f)
                    throw new InvalidOperationException("Beach foot to shin reception");
            }

            // Even across a tick boundary the incoming ball can load both
            // forearms. A later reach or a deflection-only hit must not merge.
            const int forearm=HandSurface.Wrist+3;
            var support=new ContactEvent{tick=2,fraction=.3f,hand=0,probe=forearm,radius=HandSurface.radii[forearm]};
            var dive=new ContactEvent{tick=1,fraction=.9f,hand=1,probe=forearm,incoming=Vector3.down*6,
                point=Vector3.up*(VolleyBall.Radius+support.radius+.012f)};
            if(!SharedDivePlatform(dive,support))throw new InvalidOperationException("Beach paired forearms");
            support.fraction=.5f;
            if(SharedDivePlatform(dive,support))throw new InvalidOperationException("Beach late forearm");
            support.fraction=.3f;
            dive.incoming=Vector3.left*6;
            if(SharedDivePlatform(dive,support))throw new InvalidOperationException("Beach redirected forearm");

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

    public sealed partial class AthleteView
    {
        internal Vector3 StrikeShoulder => limbs[1].upper.position;
        internal void TurnStrikeArm(Vector3 radians)
        {
            if(radians.sqrMagnitude<1e-12f)return;
            var arm=limbs[1];
            var pivot=arm.upper.position;
            var rotation=Quaternion.AngleAxis(radians.magnitude*Mathf.Rad2Deg,radians);
            // The three transforms are siblings. Rotate them together to
            // retain segment lengths, elbow flexion and the wrist pose.
            arm.upper.rotation=rotation*arm.upper.rotation;
            arm.fore.SetPositionAndRotation(pivot+rotation*(arm.fore.position-pivot),rotation*arm.fore.rotation);
            arm.hand.SetPositionAndRotation(pivot+rotation*(arm.hand.position-pivot),rotation*arm.hand.rotation);
            palmOffset[1]=rotation*palmOffset[1];
        }
    }
}
