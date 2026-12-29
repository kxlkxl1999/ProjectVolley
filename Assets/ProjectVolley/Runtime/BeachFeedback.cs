using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class BeachCourt
    {
        private BeachTape.Point archived;
        private BeachView pinned,returnView;
        private Page returnPage;
        private bool fromTraining;
        internal bool InArchive => archived!=null;

        private BeachView Observation(BeachTape.Point p)
        {
            float t=Watching ? cursor : p.End;
            int i=p.At(t);
            var a=p.frames[i];
            var b=p.frames[Mathf.Min(i+1,p.frames.Count-1)];
            var tr=view.transform;
            // A frozen match camera becomes a free camera on resume, except
            // for first person which can follow the recorded eyes directly.
            return new BeachView{
                observedUtc=System.DateTime.UtcNow.ToString("O"),time=t,frameIndex=i,tick=a.tick,nextTick=b.tick,fraction=Mathf.InverseLerp(a.Time,b.Time,t),
                from=Watching ? from : 0,to=Watching ? to : p.End,rate=Watching ? rate : slow,
                paused=!Watching || paused,clip=Watching && clip,focus=Watching ? focus : 0,
                phase=Watching ? (clip ? "精彩时刻" : "整球回放") : "判分",
                camera=Watching ? ReviewCams[lens] : Cams[cam],lens=Watching ? lens : cam==0 ? 4 : 1,
                yaw=Watching ? freeYaw : tr.eulerAngles.y,
                pitch=Watching ? freePitch : Mathf.DeltaAngle(0,tr.eulerAngles.x),
                distance=Watching ? distance : 4,freePos=Watching ? freePos : tr.position,
                position=tr.position,rotation=tr.rotation,fov=view.fieldOfView,aspect=view.aspect,ball=ball.position};
        }
        private void Feedback()
        {
            sandSound.Reset();
            audio.Silence();
            var p=Watching ? point : tape.Current;
            var v=Observation(p);
            if(Coasting)
            {
                // B must refer to the frame the player saw, even when a
                // rebound hasn't finished. Save the tail and park on that frame.
                FinishTail();
                reviewIndex=tape.history.Count-1;
                v.to=p.End;
                v.nextTick=p.frames[v.frameIndex+1].tick;
                v.paused=false;
                v.rate=1;
                v.phase="判分后";
                Restore(v);
            }
            if(Watching) paused=true;
            Capture(false);
            var r=Describe(p,v);
            OpenDialog(p,v,r);
        }
        private BeachReport Describe(BeachTape.Point p,BeachView v)
        {
            var stamp=ReleaseInfo.Current;
            return new BeachReport{
                trialId=p.id,build=Application.version,buildId=stamp.buildId,modified=stamp.modified,
                sourceCommit=stamp.sourceCommit,codeSha256=stamp.codeSha256,physicsHz=120,
                randomSeed=p.seed,openingDraw=p.openingDraw,round=p.set,number=p.number,us=p.us,them=p.them,server=p.server,
                winner=p.winner,reason=p.reason,swapped=p.swapped,decisionTick=p.decision,highlight=p.highlight,quick=p.quick,
                auto=p.auto,mode=p.easy ? "Easy" : "Pro",feedbackPhase=v.phase,view=v.camera,beachView=v,
                title=$"沙排  {v.time:0.000} s  ·  {v.camera}",result=$"{p.us}–{p.them}  {p.reason}"};
        }
        private void OpenDialog(BeachTape.Point p,BeachView v,BeachReport r)
        {
            string who=v.lens==2 || v.lens==4 ? " · "+Names[v.focus] : "";
            string summary=$"第 {p.set} 局    {r.result}    /    {v.phase}   {v.time:0.000} s    /    {v.camera}{who}\n已定位这一刻。保存时会附上整球球路和四名球员的完整动作。";
            lab.Dialog.Open(new FeedbackDialog.Target(p.id,$"沙排第 {p.number} 球",summary,
                JsonUtility.ToJson(r),"描述球路、动作或视角问题",stream=>tape.Write(p,r,stream)));
        }

        private void SetCamera(BeachView v)
        {
            view.fieldOfView=v.fov;
            view.transform.SetPositionAndRotation(v.position,v.rotation);
        }
        private void Restore(BeachView v)
        {
            page=Page.Review;
            from=v.from;to=v.to;cursor=v.time;clip=v.clip;rate=v.rate;paused=true;
            lens=v.lens;focus=v.focus;distance=v.distance;
            freePos=v.freePos;freePitch=v.pitch;freeYaw=v.yaw;
            pinned=v;
            RenderReview();
        }

        internal void OpenSaved(ArchiveMenu.Note note)
        {
            // Validate before touching either the running game or its camera.
            var saved=tape.Load(note.path,note.trialId,out var bookmark);
            fromTraining=!Visible;
            if(fromTraining) Open();
            returnPage=page;
            returnView=Watching ? Observation(point) : page==Page.Result ? Observation(tape.Current) : null;
            archived=saved;
            Capture(false);
            Restore(bookmark);
        }

        private void ReturnToArchive()
        {
            archived=null;
            tape.Unload();
            pinned=null;
            page=returnPage;
            if(fromTraining)
            {
                Close();
                lab.RestoreIndoor();
            }
            else if(Watching) Restore(returnView);
            else if(page==Page.Result)
            {
                tape.Show(tape.Current,tape.Current.End);
                PresentLive();
                SetCamera(returnView);
            }
            else
            {
                ReadyRigs();
                PresentLive();
            }
            returnView=null;
            Capture(false);
            lab.Archive.Refresh(lab.Dialog.folder);
        }
    }
}
