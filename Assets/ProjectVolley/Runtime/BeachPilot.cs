using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ProjectVolley
{
    internal sealed partial class BeachCourt
    {
        private bool pilot;
        // Opt-in, local playtest. A turn is one or more (frames, keys, dx, dy,
        // buttons) packets. Only the actual player camera and visible prompts
        // go to the tester. Independent trace analysis happens after play.
        private IEnumerator Pilot(string folder,Action<string> capture)
        {
            if(!testing) yield break;
            pilot=true;
            auditDirectory=Path.Combine(folder,"audit");
            Directory.CreateDirectory(auditDirectory);
            var keyboard=InputSystem.AddDevice<Keyboard>();
            var mouse=InputSystem.AddDevice<Mouse>();
            var keys=new List<Key>();
            bool film=Array.IndexOf(Environment.GetCommandLineArgs(),"-pilotFilm")>=0;
            int render=0,previousTick=0;
            var mix=new System.Text.StringBuilder("sampleTick,point,tick,actor,cue,gain,pan,pitch\n");
            if(film)
            {
                sandSound.ExportSamples(Path.Combine(folder,"sounds"));
                sandSound.Log=(tick,actor,cue,gain,pan,pitch)=>
                {
                    int time=2*render+Mathf.Clamp(tick-previousTick-1,0,1);
                    mix.AppendLine(FormattableString.Invariant($"{time},{game.PointNumber},{tick},{actor},{cue},{gain:F5},{pan:F5},{pitch:F5}"));
                };
            }
            first=Array.IndexOf(Environment.GetCommandLineArgs(),"-pilotServe")>=0 ? 0 : 2;
            easy=Array.IndexOf(Environment.GetCommandLineArgs(),"-pilotPro")<0;
            Start(false,348);
            for(int serial=0; ; serial++)
            {
                yield return null;
                var z=serial.ToString("D4");
                capture("view"+z);
                string prompt;
                if(Playing)
                {
                    Prompt(out var a,out var b);
                    prompt=a+"   "+b+"   T "+(game.ManualView ? "全程自由视角" : "触球短跟随");
                    if(easy && lab.Guide.Visible)prompt+="   "+lab.Guide.Label;
                    if(score.Live && score.LastPlayer>=0)
                        prompt+="   "+LastPlay+(score.LastServe?"":$" 第 {score.Touches} 触");
                }
                else prompt=(score.Winner==0?"我方得分":"对方得分")+"   "+Verdict+"   "+(game.MissAdvice??"")+"   Enter 下一球";
                File.WriteAllText(Path.Combine(folder,"out"+z+".txt"),$"蓝队 我方 {score.Points(0)} — {score.Points(1)} 橙队 对方   {(easy?"Easy":"Pro")}   {prompt}");
                var file=Path.Combine(folder,"in"+(serial+1).ToString("D4")+".txt");
                var deadline=Time.realtimeSinceStartup+900;
                while(!File.Exists(file) && Time.realtimeSinceStartup<deadline)
                    yield return new WaitForSecondsRealtime(.07f);
                yield return null;
                string command=File.Exists(file)?File.ReadAllText(file).Trim():"quit";
                if(command=="quit")
                {
                    if(page==Page.Result)ExportPoint("pilot"+game.PointNumber);
                    break;
                }
                foreach(var step in command.Split(';'))
                {
                    var fields=step.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    if(fields.Length!=5 || !int.TryParse(fields[0],out int n) ||
                        !int.TryParse(fields[2],out int x) || !int.TryParse(fields[3],out int y))continue;
                    n=Mathf.Clamp(n,1,300);
                    keys.Clear();
                    var letters=fields[1];
                    if(letters.Contains("w"))keys.Add(Key.W);
                    if(letters.Contains("a"))keys.Add(Key.A);
                    if(letters.Contains("s"))keys.Add(Key.S);
                    if(letters.Contains("d"))keys.Add(Key.D);
                    if(letters.Contains("r"))keys.Add(Key.LeftShift);
                    if(letters.Contains("j"))keys.Add(Key.Space);
                    if(letters.Contains("t"))keys.Add(Key.T);
                    if(letters.Contains("y"))keys.Add(Key.Y);
                    if(letters.Contains("n"))
                    {
                        if(page==Page.Result)ExportPoint("pilot"+game.PointNumber);
                        keys.Add(Key.Enter);
                    }
                    var kb=new KeyboardState(keys.ToArray());
                    var ms=new MouseState {delta=new Vector2((float)x/n,(float)y/n)};
                    if(fields[4].Contains("l"))ms=ms.WithButton(MouseButton.Left);
                    if(fields[4].Contains("r"))ms=ms.WithButton(MouseButton.Right);
                    for(int i=0;i<n;i++)
                    {
                        InputSystem.QueueStateEvent(keyboard,kb);
                        InputSystem.QueueStateEvent(mouse,ms);
                        yield return null;
                        keyboard.MakeCurrent();mouse.MakeCurrent();
                        previousTick=game.Tick;
                        Update();
                        if(film && (render++ & 1)==0)capture("play"+(render/2).ToString("D4"));
                    }
                }
            }
            if(film)
            {
                sandSound.Log=null;
                File.WriteAllText(Path.Combine(folder,"timeline.csv"),mix.ToString());
            }
            InputSystem.RemoveDevice(mouse);
            InputSystem.RemoveDevice(keyboard);
        }
    }
}
