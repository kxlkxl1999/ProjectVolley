using UnityEngine;
namespace ProjectVolley
{
    internal sealed partial class BeachCourt
    {
        private static readonly Rect GuideButton=new Rect(84,389,408,36);
        private static readonly Rect Quick=new Rect(84,253,198,78),Full=new Rect(294,253,198,78),
            Mode=new Rect(84,345,198,40),ServeSide=new Rect(294,345,198,40),
            Begin=new Rect(84,533,408,57),Home=new Rect(84,607,408,37),Setup=new Rect(84,487,408,36),
            Review=new Rect(325,602,190,52),Moment=new Rect(529,602,193,52),Continue=new Rect(736,602,224,52),
            Prior=new Rect(36,31,62,41),Later=new Rect(306,31,62,41),Back=new Rect(1059,31,186,41),
            ToggleClip=new Rect(849,31,193,41),SwitchLens=new Rect(959,641,276,42),Rate=new Rect(205,641,116,42),
            SeekBox=new Rect(47,589,1186,34),Play=new Rect(45,641,147,42),Mark=new Rect(334,641,158,42);
        private static readonly Color Night=new Color32(10,33,51,241),Tile=new Color32(27,61,76,248),
            Aqua=new Color32(126,241,215,255),Gold=new Color32(255,207,104,255),
            Coral=new Color32(255,147,106,255),Paper=Color.white,Quiet=new Color32(188,212,220,255);
        private static float Scale=>Mathf.Min(Screen.width/1280f,Screen.height/720f);
        private static Vector2 Origin=>new Vector2((Screen.width-1280*Scale)*.5f,(Screen.height-720*Scale)*.5f);
        private Vector2 pointer;
        private bool clicked;
        private GUIStyle type;
        private bool Hit(Rect rect)=>clicked && rect.Contains(pointer);
        private void Box(Rect rect,Color c)
        {
            GUI.color=c;
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
            GUI.color=Color.white;
        }
        private void Text(Rect r,string text,int size,Color ink,TextAnchor align=TextAnchor.MiddleLeft,bool bold=false)
        {
            type ??=new GUIStyle(GUI.skin.label){font=font,padding=new RectOffset(),wordWrap=false,clipping=TextClipping.Clip};
            type.fontSize=size;type.normal.textColor=ink;type.alignment=align;type.fontStyle=bold ? FontStyle.Bold:FontStyle.Normal;
            GUI.Label(r,text,type);
        }
        private void Center(Rect r,string t,int n,Color c,bool bold=false)=>Text(r,t,n,c,TextAnchor.MiddleCenter,bold);
        private void Button(Rect rect,string title,bool active=false,bool accent=false)
        {
            var fill=accent ? Gold : active ? Aqua : Tile;
            if(rect.Contains(pointer)) fill=Color.Lerp(fill,Color.white,.18f);
            Box(rect,fill);
            Center(rect,title,17,active||accent?Night:Paper,accent);
        }
        internal void Draw()
        {
            var prev=GUI.matrix; var color=GUI.color;
            GUI.matrix=Matrix4x4.TRS(Origin,Quaternion.identity,Vector3.one*Scale);
            GUI.color=Color.white;
            try
            {
                if(Watching){DrawReview();return;}
                if(page==Page.Lobby || page==Page.Paused){DrawLobby();return;}
                if(!hide || page==Page.Result)Scoreboard();
                if(Coasting)
                {
                    var stripe=new Rect(32,166,475,37);
                    Box(stripe,Night);
                    Center(stripe,(score.Winner==0?"我方":"对方")+"得分   ·   "+Verdict+"   ·   B  反馈   V  回放",16,score.Winner==0?Aqua:Coral);
                }
                else if(page==Page.Result) Result();
                else if(!hide) Guidance();
            }
            finally{GUI.matrix=prev;GUI.color=color;}
        }
        private void DrawLobby()
        {
            bool start=page==Page.Lobby;
            Box(new Rect(51,54,473,616),Night);
            Box(new Rect(51,54,8,616),Aqua);
            Text(new Rect(84,82,390,26),"PROJECT VOLLEY     /     BEACH DOUBLES",15,Aqua,TextAnchor.MiddleLeft,true);
            Text(new Rect(81,116,430,65),start?"沙滩排球   2 v 2":"比赛暂停",40,Paper,TextAnchor.MiddleLeft,true);
            Text(new Rect(84,187,415,36),start?"你和蓝队 2 号搭档，迎战两名橙队球员。":$"第 {score.SetNumber} 局     蓝队   {score.Points(0)}   —   {score.Points(1)}   橙队",18,Quiet);
            if(start)
            {
                Box(Quick,quick ? Aqua : Tile);Box(Full,quick ? Tile : Aqua);
                for(int i=0;i<2;i++)
                {
                    var row=i==0 ? Quick : Full;
                    var c=(i==0)==quick ? Night : Paper;
                    Center(new Rect(row.x,row.y+7,row.width,35),i==0?"1   快速一局":"2   三局两胜",19,c,true);
                    Center(new Rect(row.x,row.y+43,row.width,25),i==0?"7 分制 · 净胜 2 分":"21 / 21 / 15 分",14,c);
                }
                Button(Mode,easy?"Q   Easy 辅助":"Q   Pro 手动");
                Button(ServeSide,first==0?"R   我方先发":"R   对方先发");
            }
            else
            {
                Text(new Rect(84,249,410,40),"每球结束后可用 V 回放、H 看精彩片段。",17,Paper);
                Text(new Rect(84,294,410,40),"回放中按 [ 或 ] 复查本场其他已结束的球。",17,Paper);
                Text(new Rect(84,340,406,35),"退出比赛会清除本场临时回放。",16,Gold);
                Button(Setup,"R     结束本场，重新选赛制");
            }
            if(easy) Button(GuideButton,lab.Guide.Label,lab.Guide.Enabled);
            Text(new Rect(84,428,420,30),easy ? "WASD 移动  ·  Shift 加速  ·  进攻深绿按空格" : "WASD 移动  ·  Shift 加速  ·  空格松开起跳",17,Paper);
            Text(new Rect(84,457,420,30),"左键接、传、扣  ·  右键轻拍  ·  按住左键拦网",17,Paper);
            Text(new Rect(84,486,420,30),start?"左键抛球，再点左键挥臂    /    L  沙排反馈":"",16,Gold);
            Button(Begin,start?"开始比赛      Enter":"继续比赛      Enter",true,true);
            Button(Home,start?"模式选择      Esc":"退出本场并返回模式选择      M");
        }
        private void Scoreboard()
        {
            Box(new Rect(32,28,334,96),Night);
            Box(new Rect(32,28,5,48),Aqua);Box(new Rect(32,76,5,48),Coral);
            for(int i=0;i<2;i++)
            {
                float y=28+48*i;
                var c=i==0?Aqua:Coral;
                Text(new Rect(55,y,105,48),i==0?"蓝队   我方":"橙队   对方",17,c,TextAnchor.MiddleLeft,true);
                if(i==score.ServingTeam) Center(new Rect(150,y,72,48),$"{score.Server%2+1} 号发",15,Gold);
                if(!quick)Center(new Rect(224,y,49,48),score.Sets(i)+" 局",14,Quiet);
                Center(new Rect(283,y,70,48),score.Points(i).ToString("00"),30,Paper,true);
            }
            Box(new Rect(32,126,334,31),Tile);
            Center(new Rect(32,126,334,31),$"第 {score.SetNumber} 局    /    {score.Target} 分制     ·     第 {game.PointNumber} 球     ·     {(easy?"Easy":"Pro")}",15,Paper);
            if(Playing && cam==0)
            {
                var hint=new Rect(32,159,334,29);
                Box(hint,Tile);Center(hint,game.ManualView ? "T   全程自由视角" : "T   触球短跟随",15,Paper);
            }
            if(Playing && easy && !game.Auto)
            {
                var guide=new Rect(32,cam==0 ? 190 : 159,334,29);
                Box(guide,Tile);
                Center(guide,lab.Guide.Label,15,lab.Guide.Green ? Aqua : Paper);
            }
            Box(new Rect(960,28,286,40),Night);
            Center(new Rect(960,28,286,40),$"{Cams[cam]}   Tab    ·   {(slow<1?"慢速":"常速")} F   ·   Esc",15,Paper);
        }
        private void NoteHint(Rect rect)
        {
            Box(rect,Night);
            string notice=lab.Dialog.Notice;
            Center(rect,string.IsNullOrEmpty(notice) ? "B   语音 / 文字反馈      ·      L   沙排反馈记录" : notice,16,Aqua);
        }
        private static readonly string[] Digits={"拇指","食指","中指","无名指","小指"};
        private static string TouchArea(BeachMatch.ContactEvent hit)
        {
            if(hit==null || hit.radius<=0 || hit.probe<0)return "";
            if(hit.hand<0)return hit.probe<BodySurface.Radii.Length ? BodySurface.Region(hit.probe) : "";
            string side=hit.hand==0 ? "左" : "右";
            int i=hit.probe;
            if(i<HandSurface.PadCount)return side+"手掌";
            if(i<HandSurface.Wrist)return side+Digits[(i-HandSurface.PadCount)/4];
            return side+(i<HandSurface.Wrist+2 ? "手腕" : i<HandSurface.Wrist+9 ? "前臂" : "肘");
        }
        private string LastPlay
        {
            get
            {
                if(score.LastPlayer<0)return "";
                var hit=game.Impact;
                string action=game.LastAction;
                if(action=="身体触球" && hit!=null && hit.player==score.LastPlayer)
                {
                    string part=TouchArea(hit);
                    if(part.Length>0)action=part+"碰球";
                }
                return Names[score.LastPlayer]+"  "+action;
            }
        }
        private string Verdict
        {
            get
            {
                if(game.NetTouch!=null)return Names[game.NetTouch.player]+"  ·  "+score.Reason;
                if(score.LastPlayer<0)return score.Reason;
                string reason=score.Reason;
                if(reason=="界内落地")
                    reason=score.Winner==1 ? "落在我方场内" : "落在对方场内";
                else if(reason=="最后触球出界")reason="出界";
                return LastPlay+"  ·  "+reason;
            }
        }
        private void Result()
        {
            NoteHint(new Rect(298,425,689,40));
            Box(new Rect(298,470,689,206),Night);
            var c=score.Winner==0 ? Aqua : Coral;
            Box(new Rect(298,470,689,5),c);
            string title=score.MatchOver ? (score.MatchWinner==0 ? "比赛胜利" : "比赛失利") :
                (score.Winner==0 ? "我方" : "对方")+(score.SetOver?"赢下本局":"得分");
            Center(new Rect(320,487,642,56),title+"    ·    "+score.Points(0)+"  —  "+score.Points(1),31,c,true);
            string next=score.MatchOver ? "本场结束" : score.SetOver ? "下一局" : Names[score.NextServer(score.Winner)]+"发球";
            Center(new Rect(320,542,642,38),Verdict+"     /     "+game.Hits+" 次触球     /     "+(score.SideChanged?"换边  ·  ":"")+next,18,Paper);
            if(game.MissAdvice!=null)
                Center(new Rect(320,574,642,24),game.MissAdvice,15,Gold,true);
            Button(Review,"V     回放这一球");
            Button(Moment,"H     精彩时刻");
            Button(Continue,score.MatchOver?"返回赛前    Enter":score.SetOver?"下一局    Enter":"下一球    Enter",true,true);
        }
        private void Prompt(out string a,out string b)
        {
            if(game.Serving)
            {
                if(score.Server==0)
                {
                    a=!game.Tossed ? "左键抛球" : game.Players[0].action==BeachAction.Serve ? "挥臂发球" :
                        game.UntilServe>(easy ? .54f : .31f) ? "等球升起" : "现在点左键发球";
                    b=cam==0 && game.Tossed && game.ManualView && game.UntilServe>.12f ?
                        "自由视角    ·    鼠标上移看抛球" :
                        $"站在端线外    ·    剩余 {Mathf.Max(0,5-game.Clock):0.0} 秒";
                }
                else {a=Names[score.Server]+"准备发球";b="WASD 调整站位，来球时点左键接球";}
            }
            else if(game.Players[0].action==BeachAction.Dive && game.Clock-game.Players[0].meet<.45f)
            {
                a="扑救中";
                b="收住惯性，准备撑地起身";
            }
            else if(game.Players[0].action==BeachAction.Block && game.Players[0].landAt>game.Clock)
            {
                a="拦网中";
                b="按住左键伸手，松开收手";
            }
            else if(game.Receiver<0 && game.Need==BeachAction.Hold)
            {
                a=LastPlay+"   ·   球碰网";
                b="观察球是否过网";
            }
            else if(score.Touches==3 && score.LastTeam==0)
            {
                a=LastPlay+"   ·   已满三触";
                b="观察对方接球，准备防守";
            }
            else if(game.OutsideLane!=0 && score.LastTeam==0 && score.Touches==1)
            {
                string wing=game.OutsideLane*game.Forward(0)>0 ? "右" : "左";
                a=game.Receiver==0 ? "从"+wing+"侧绕杆救球" : "队友正在绕杆救球";
                b=game.Receiver==0 ? "绕到球后，左键从同侧杆外救回" : "退到同侧边线，准备第三触";
            }
            else if(game.CuttingIn)
            {
                bool active=game.Players[0].turn==game.Hits;
                a=active ? "接应中" : "来球经过你身前";
                b=active ? "注意队友的位置" : "左键迎球，或让开给队友接";
            }
            else if(game.Receiver==0 && game.Need==BeachAction.Dive && game.Until>-.065f &&
                (game.DiveAir || game.DiveBehind || game.DiveTight))
            {
                a=game.DiveAir ? "落地后再扑救" : game.DiveTight ? "注意球网" : "预计接球点在身后";
                b=game.DiveAir ? "先稳住脚步" : game.DiveTight ? "离网太近，避免向前扑" : "先转身朝向来球，再按左键";
            }
            else if(game.HomeRescue)
            {
                a=score.Touches==2 ? "我方还有一触" : "我方球还没落地";
                b=game.MissAdvice ?? (game.Players[0].turn==game.Hits ? "注意球的落点" : "左键救球    ·    Shift + 方向 + 左键扑救");
            }
            else if(game.Receiver==0 && game.Until>-.1f && game.Blocker!=0)
            {
                var gap=game.GuidanceGap;
                var p=game.Players[0];
                bool attack=game.Need==BeachAction.Spike;
                bool set=game.Need==BeachAction.Set;
                bool dive=game.Need==BeachAction.Dive;
                float tolerance=set ? .19f : attack ? .30f : .27f;
                bool far=!p.Air && gap.sqrMagnitude>tolerance*tolerance && !(easy && game.StandardPosition);
                float axis=Mathf.Max(.095f,.42f*Mathf.Max(Mathf.Abs(gap.x),Mathf.Abs(gap.z)));
                // A long run-up used to hide the final lateral step.
                // Keep it visible while the airborne line can still be set.
                if(attack && !p.Air)axis=Mathf.Min(axis,.298f);
                string move=(gap.x< -axis?"左":gap.x>axis?"右":"")+(gap.z>axis?"前":gap.z< -axis?"后":"");
                string action=attack ? "进攻" : set ? "二传" : dive ? "扑救" :
                    score.LastTeam!=0 ? "一传" : score.Touches==1 ? "垫传" : "处理球";
                bool close=game.Until<(easy ? .35f : attack ? .28f : .22f);
                string step="往"+move+"移动";
                if(p.turn==game.Hits)
                {
                    a=p.action==BeachAction.Tip ? "轻拍中" : p.action==BeachAction.Spike ? "扣球中" : action+"中";
                    b=far && !attack ? "还要"+step : attack ? "看对方防守，落地后准备回位" :
                        set || score.LastTeam==0 ? "传球后保护队友" : "接起后拉开准备进攻";
                }
                else if(attack && game.PressForAttack)
                {
                    a="现在按空格起跳";
                    b="点按即可，起跳后左键扣球、右键轻拍";
                }
                else if(attack && game.Gathering)
                {
                    a="正在起跳准备";
                    b="左键扣球、右键轻拍，无需再按空格";
                }
                else if(attack && easy && !game.Charging && game.Until>=.78f && !p.Air && game.PlayableNow)
                {
                    a="站位合适，准备进攻";
                    b="等待起跳提示，再按空格";
                }
                else if(attack && game.Until<.78f)
                {
                    if(p.Air)
                    {
                        a=close ? "左键扣球   ·   右键轻拍" : "准备挥臂";
                        b=gap.sqrMagnitude>.61f*.61f ? "球偏远，落地后准备补救" :
                            Mathf.Abs(gap.x)>.335f ? (gap.x<0 ? "球偏左，留意触球距离" : "球偏右，留意触球距离") :
                            close ? "看球出手" : "等球降到挥臂范围";
                    }
                    else if(p.landAt>game.Clock){a="起跳中"; b="空中左键扣球，右键轻拍";}
                    else if(game.Charging)
                    {
                        a=far && game.Until>.39f ? step+"   ·   保持蓄力" :
                            game.Until>.55f ? "保持蓄力" : "松开空格起跳";
                        b=far && game.Until>.39f ? "保持助跑，靠近球再起跳" :
                            far && Mathf.Abs(gap.x)>.30f ? (gap.x<0 ? "球偏左，起跳前向左调整" : "球偏右，起跳前向右调整") :
                            "空中左键扣球，右键轻拍";
                    }
                    else
                    {
                        a=far && game.Until>.29f ? step+"   ·   准备起跳" :
                            game.Until>.55f ? "按住空格蓄力" : game.Until>.29f ? "点按空格小跳" : "左键处理球";
                        b=game.Until<=.29f ? (far ? "还要"+step : "来不及起跳，先垫过网") :
                            far ? "边助跑边按空格，松开起跳" : "左键扣球，右键轻拍";
                    }
                }
                else
                {
                    a=far && !close ? step+"   ·   "+action : close ? "左键   "+action : "准备"+action;
                    b=far && close ? "还要"+step :
                        attack ? "边助跑边按空格，松开起跳" :
                        set ? "站到球下，点左键传给队友" :
                        easy && !dive && !far && cam==0 ? "左键迎球    ·    Easy 鼠标只转头，接球无需上划" :
                        !easy && score.LastTeam!=0 && !far ? "左键迎球    ·    前推送力，后拉卸力" :
                        "左键迎球    ·    Shift + 方向 + 左键扑救";
                }
            }
            else
            {
                if(game.GoalTeam==0 && game.Receiver==1)
                {
                    bool pass=score.LastTeam!=0;
                    bool scramble=!pass && (game.Need==BeachAction.Dive ||
                        game.Need==BeachAction.Pass && (score.Touches==2 || game.LastAction=="身体触球"));
                    if(scramble)
                    {
                        a=score.Touches==2 ? "队友救第三球" : "队友调整垫传";
                        b="让出救球路线，准备接应";
                        return;
                    }
                    a=pass ? (score.LastServe?"队友接发":"队友接球") : score.Touches==1?"队友二传":"队友进攻";
                    b=pass ? "往网前移动，准备二传" : score.Touches==1 ? "拉开准备助跑，等队友传球" : "靠近队友身后，保护拦回球";
                }
                else
                {
                    float depth=Mathf.Abs(game.Players[0].feet.z);
                    bool front=!game.Crossed && score.LastTeam==1 && !score.LastServe && !score.LastBlock &&
                        (game.Blocker==0 || depth<2.2f);
                    a=front ? depth>=1.18f ? "拦网需要再靠近球网" :
                        game.Players[0].landAt>game.Clock ? "按住左键拦网" :
                        game.Charging ? "松开空格起跳，按住左键拦网" : "点按空格起跳，按住左键拦网" : "对方组织进攻";
                    b=front ? "左键伸手，松开收手" : "观察球路，准备接球或拦网";
                }
            }
        }
        private void Guidance()
        {
            Prompt(out var a,out var b);
            Box(new Rect(401,602,478,84),Night);
            Center(new Rect(405,609,470,37),a,22,Gold,true);
            Center(new Rect(405,646,470,31),b,15,Paper);
            if(score.Live && score.LastPlayer>=0)
            {
                var r=new Rect(968,76,278,34);Box(r,Tile);
                Center(r,LastPlay+(score.LastServe?"":$"   /   第 {score.Touches} 触"),16,Paper);
            }
        }
        private void DrawReview()
        {
            Box(new Rect(22,18,1236,67),Night);
            if(!InArchive){Button(Prior,"[");Button(Later,"]");}
            Center(new Rect(101,29,202,45),InArchive ? $"反馈  ·  第 {point.number} 球" : $"第 {point.number} 球  /  {tape.history.Count}",19,Paper,true);
            Center(new Rect(377,29,460,45),$"第 {point.set} 局    {point.us} — {point.them}    ·    {point.reason}",18,point.winner==0?Aqua:Coral);
            Button(ToggleClip,clip?"H     看整球":"H     精彩片段");
            Button(Back,InArchive ? "V     返回反馈" : "V     返回判分",true);
            NoteHint(new Rect(800,100,445,37));
            Box(new Rect(22,537,1236,166),Night);
            var hit=sample.impact;
            bool extra=false;
            foreach(var b in point.secondary)
                if(cursor==b.Time){ hit=b;extra=true;break; }
            bool atTouch=hit!=null && hit.radius>0 && cursor==hit.Time;
            var label=extra ? hit.post ? "判分后碰球" : hit.fault ? "犯规触球" : "擦碰" : atTouch ? "触球" : "帧 "+sample.tick;
            if(atTouch)label+=point.ContactOrder(hit);
            Text(new Rect(47,544,420,35),$"{(clip?"精彩时刻":"整球回放")}     {cursor:0.000} / {point.End:0.00} s    ·   {label}",17,Gold);
            string who=sample.last<0?"准备":Names[sample.last]+"   第 "+sample.hits+" 次触球";
            string speed=atTouch ? $"{hit.incoming.magnitude*3.6f:0.0} → {hit.outgoing.magnitude*3.6f:0.0}" :
                $"{sample.velocity.magnitude*3.6f:0.0}";
            if(extra)who=Names[hit.player]+"   "+label;
            else if(atTouch && sample.action!="身体触球")who+="   "+sample.action;
            if(atTouch)who+="   "+TouchArea(hit);
            Text(new Rect(445,544,789,35),$"{who}    /    球高 {sample.ball.y:0.00} m    /    球速 {speed} km/h",17,Paper,TextAnchor.MiddleRight);
            Box(new Rect(47,603,1186,6),Tile);
            float x=1186*cursor/Mathf.Max(.001f,point.End);
            Box(new Rect(47,603,x,6),Aqua);
            float decided=1186*point.decision*BeachMatch.Dt/point.End;
            Box(new Rect(45+decided,591,4,30),Coral);
            foreach(var b in point.secondary)Box(new Rect(46+1186*b.Time/point.End,610,3,9),b.fault ? Coral : Aqua);
            foreach(int j in point.marks)Box(new Rect(45+1186*point.frames[j].MarkTime/point.End,595,4,22),Gold);
            Box(new Rect(43+x,593,8,25),Paper);
            Button(Play,paused?(cursor>=to?"空格   重播":"空格   播放"):"空格   暂停",true);
            Button(Rate,$"F   {rate:0.##}×");Button(Mark,"C   下次触球");
            Center(new Rect(494,636,456,54),lens==1?"右键转向  ·  WASD 飞行  ·  Q / E 升降":"右键环绕  ·  滚轮拉近  ·  ← → 逐帧  ·  G 自由",15,Quiet);
            Button(SwitchLens,"Tab    "+ReviewCams[lens]+(lens==2||lens==4?"  /  "+Names[focus]:""));
            var tip=new Rect(33,100,357,37);Box(tip,Night);Center(tip,"1 – 4  选球员    ·    Shift + C  上次触球",15,Paper);
        }
    }
}
