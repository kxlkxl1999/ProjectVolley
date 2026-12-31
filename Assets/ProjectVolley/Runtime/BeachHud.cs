using UnityEngine;
namespace ProjectVolley
{
    internal sealed partial class BeachCourt
    {
        private static readonly Rect GuideButton=new Rect(84,398,408,36);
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
            if(Scale<=0)return;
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
                    var stripe=new Rect(LeftEdge,TopEdge+110,420,40);
                    Box(stripe,Night);
                    Center(stripe,(score.Winner==0?"我方":"对方")+"得分   ·   "+Verdict,16,score.Winner==0?Aqua:Coral);
                    var keys=new Rect(RightEdge-292,BottomEdge-38,292,38);
                    Box(keys,Night);
                    Center(keys,score.MatchOver?"B 反馈    V 回放    Enter 返回赛前":"B 反馈    V 回放    Enter 继续",15,Paper);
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
            if(easy) Button(GuideButton,lab.Guide.Enabled?"Y    球路辅助已开":"Y    球路辅助已关",lab.Guide.Enabled);
            Text(new Rect(84,443,408,32),easy ?
                (lab.Guide.Enabled?"白线提示走位，绿线表示可微调到位。":"球路辅助已关闭，按 Y 可开启。") :
                "触球前用鼠标微调方向，接球时前推加力、后拉卸力。",16,Paper);
            if(start) Text(new Rect(84,481,408,30),"L    查看沙排反馈记录",16,Gold);
            Button(Begin,start?"开始比赛      Enter":"继续比赛      Enter",true,true);
            Button(Home,start?"模式选择      Esc":"退出本场并返回模式选择      M");
            Controls(true);
        }
        // Live corner panels follow the edges even on ultrawide and 4:3 screens.
        // Clickable menus stay in the same reference space as the pointer.
        private static float LeftEdge=>24-Origin.x/Scale;
        private static float RightEdge=>1280-LeftEdge;
        private static float TopEdge=>20-Origin.y/Scale;
        private static float BottomEdge=>720-TopEdge;
        private void KeyRow(float x,float y,string key,string action)
        {
            var cap=new Rect(x+10,y,72,23);
            Box(cap,Tile);
            Center(cap,key,14,Aqua,true);
            Text(new Rect(x+94,y,176,23),action,15,Paper);
        }
        private void Controls(bool menu)
        {
            float x=menu ? 944 : RightEdge-278;
            float y=menu ? 237 : BottomEdge-159;
            Box(new Rect(x,y,278,menu?433:159),Night);
            Text(new Rect(x+12,y+3,90,25),"沙排操作",15,Gold,TextAnchor.MiddleLeft,true);
            if(!menu)Text(new Rect(x+100,y+3,166,25),"U 隐藏    Esc 暂停",14,Quiet,TextAnchor.MiddleRight);
            KeyRow(x,y+32,"WASD","移动    Shift 加速");
            bool serve=!menu && game.Serving && score.Server==0;
            bool defend=!menu && !serve && (!score.Live || score.LastTeam!=0 || game.HomeRescue || game.Need==BeachAction.Dive);
            bool second=!menu && !defend && score.Touches==1 && game.Receiver==0 && game.GoalTeam==0;
            bool bump=second && game.Need==BeachAction.Pass;
            KeyRow(x,y+62,"左键",serve?"抛球，再点一次发球":second ? bump?"垫高球":"二传高球":"接球、二传、扣球");
            KeyRow(x,y+92,"空格","点按起跳");
            if(defend && NearBlock)KeyRow(x,y+122,"按住左键","拦网，松开收手");
            else if(defend)KeyRow(x,y+122,"扑救","Shift + 移动 + 左键");
            else KeyRow(x,y+122,"右键",second ? bump?"垫高球":"二传快球":"进攻时空中轻拍");
            if(!menu)return;
            KeyRow(x,y+152,"发球","左键抛球，再点一次发球");
            KeyRow(x,y+182,"扑救","Shift + 移动 + 左键");
            KeyRow(x,y+212,"按住左键","拦网，松开收手");
            Box(new Rect(x+12,y+251,254,1),Tile);
            KeyRow(x,y+264,"Tab","切换比赛视角");
            KeyRow(x,y+294,"T","第一人称跟随 / 自由");
            KeyRow(x,y+324,"F","慢速 / 常速");
            KeyRow(x,y+354,"U","隐藏 / 显示界面");
            Center(new Rect(x,y+389,278,35),"二传和跳传  ·  左键高球  /  右键快球",15,Gold);
        }
        private bool NearBlock=>score.Live && !game.Crossed && score.LastTeam==1 && !score.LastServe && !score.LastBlock &&
            (game.Blocker==0 || Mathf.Abs(game.Players[0].feet.z)<2.2f);
        private void Scoreboard()
        {
            float x=LeftEdge, y=TopEdge;
            Box(new Rect(x,y,282,76),Night);
            for(int i=0;i<2;i++)
            {
                float row=y+38*i;
                var c=i==0?Aqua:Coral;
                Box(new Rect(x,row,4,38),c);
                Text(new Rect(x+15,row,91,38),i==0?"蓝队  我方":"橙队  对方",16,c,TextAnchor.MiddleLeft,true);
                if(i==score.ServingTeam) Center(new Rect(x+106,row,62,38),$"{score.Server%2+1} 号发",14,Gold);
                if(!quick)Center(new Rect(x+169,row,45,38),score.Sets(i)+" 局",14,Quiet);
                Center(new Rect(x+215,row,60,38),score.Points(i).ToString("00"),26,Paper,true);
            }
            var info=new Rect(x,y+76,282,28);
            Box(info,Tile);
            Center(info,$"第 {score.SetNumber} 局   /   {score.Target} 分制    ·    第 {game.PointNumber} 球    ·    {(easy?"Easy":"Pro")}",14,Paper);
            if(!Playing)return;
            if(score.Live && score.LastPlayer>=0)
            {
                var last=new Rect(x,y+106,282,30);
                Box(last,Night);
                Center(last,LastPlay+(score.LastServe?"":$"   /   第 {score.Touches} 触"),15,Paper);
            }
            if(game.Auto)return;
            float right=RightEdge-248;
            var viewInfo=new Rect(right,y,248,31);
            Box(viewInfo,Night);
            Center(viewInfo,$"Tab   {Cams[cam]}        F   {(slow<1?"慢速":"常速")}",15,Paper);
            if(cam==0)
            {
                y+=31;
                var follow=new Rect(right,y,248,29);
                Box(follow,Night);
                Center(follow,game.ManualView ? "T   全程自由视角" : "T   触球短跟随",15,Quiet);
            }
            if(easy)
            {
                var guide=new Rect(right,y+31,248,30);
                Box(guide,Tile);
                Center(guide,lab.Guide.Label,14,lab.Guide.Green ? Aqua : Paper);
            }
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
                // A rejected touch does not replace the last legal player.
                // Keep its identity after the trailing two seconds of play.
                if(reason=="四次击球" || reason=="连击")
                {
                    if(tape.history.Count>0)
                    {
                        var rally=tape.Current;
                        foreach(var hit in rally.secondary)
                            if(hit.fault && hit.tick==rally.decision)
                                return Names[hit.player]+"  "+TouchArea(hit)+"碰球  ·  "+reason;
                    }
                    return reason;
                }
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
                    a=!game.Tossed ? "我方发球" : game.Players[0].action==BeachAction.Serve ? "挥臂发球" : "已抛球";
                    b=game.Players[0].action==BeachAction.Serve ? "观察出球，准备进场" :
                        game.Tossed && game.UntilServe<-.09f ? "已错过发球点" :
                        game.Tossed && game.Ball.Velocity.y<=0 ? "看球下落，左键发球" :
                        cam==0 && game.Tossed && game.ManualView ? "抬头观察抛球" :
                        $"站在端线外    ·    剩余 {Mathf.Max(0,5-game.Clock):0.0} 秒";
                }
                else {a=Names[score.Server]+"准备发球";b=score.Server==1?"观察对方接发站位":"调整站位，准备接发";}
            }
            else if(game.Players[0].action==BeachAction.Dive && game.Clock-game.Players[0].meet<.45f)
            {
                a="扑救中";
                b="收住惯性，准备撑地起身";
            }
            else if(game.Players[0].action==BeachAction.Block && game.Players[0].landAt>game.Clock)
            {
                a="拦网中";
                b="注意手与球网的距离";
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
                b=game.Receiver==0 ? "绕到球后，从同侧杆外救回" : "退到同侧边线，准备第三触";
            }
            else if(game.AttackingOverpass)
            {
                a="探头球";
                b=game.Players[0].turn==game.Hits ? "挥臂进攻" : "左键扣球  /  右键轻拍";
            }
            else if(game.PartnerLeavesOut && game.Players[0].turn!=game.Hits)
            {
                a="预计出界";
                b="队友让球，留意边线";
            }
            else if(game.CuttingIn)
            {
                bool active=game.Players[0].turn==game.Hits;
                a=active ? "接应中" : "来球经过你身前";
                b=active ? "注意队友的位置" : "迎球，或让开给队友接";
            }
            else if(game.Receiver==0 && game.Need==BeachAction.Dive && game.Until>-.065f &&
                (game.DiveAir || game.DiveBehind || game.DiveTight))
            {
                a=game.DiveAir ? "落地后再扑救" : game.DiveTight ? "注意球网" : "预计接球点在身后";
                b=game.DiveAir ? "先稳住脚步" : game.DiveTight ? "离网太近，避免向前扑" : "先转身朝向来球";
            }
            else if(game.HomeRescue)
            {
                a=score.Touches==2 ? "我方还有一触" : "我方球还没落地";
                b="注意球的落点，准备补救";
            }
            else if(game.Receiver==0 && game.Until>-.1f && game.Blocker!=0)
            {
                var gap=game.GuidanceGap;
                var p=game.Players[0];
                bool attack=game.Need==BeachAction.Spike;
                bool set=game.Need==BeachAction.Set;
                bool dive=game.Need==BeachAction.Dive;
                bool bump=score.LastTeam==0 && score.Touches==1 && game.Need==BeachAction.Pass;
                float tolerance=set ? .19f : attack ? .30f : .27f;
                bool late=!p.Air && game.Until<=.14f && gap.sqrMagnitude>.87f*.87f &&
                    !(easy && game.StandardPosition);
                bool far=!p.Air && game.Until>.14f && gap.sqrMagnitude>tolerance*tolerance && !(easy && game.StandardPosition);
                float axis=Mathf.Max(.095f,.42f*Mathf.Max(Mathf.Abs(gap.x),Mathf.Abs(gap.z)));
                // A long run-up used to hide the final lateral step.
                // Keep it visible while the airborne line can still be set.
                if(attack && !p.Air)axis=Mathf.Min(axis,.298f);
                string move=(gap.x< -axis?"左":gap.x>axis?"右":"")+(gap.z>axis?"前":gap.z< -axis?"后":"");
                string action=attack ? "进攻" : set ? "二传" : dive ? "扑救" :
                    score.LastTeam!=0 ? "一传" : score.Touches==1 ? "垫传" : "处理球";
                string step="往"+move+"移动";
                if(p.turn==game.Hits)
                {
                    a=p.action==BeachAction.Tip ? "轻拍中" : p.action==BeachAction.Spike ? "扣球中" : action+"中";
                    b=far && !attack ? step : attack ? "落地后准备回位" :
                        set ? "盯住来球，在额前迎球" : bump ? "并拢前臂，垫高给队友" : "盯住来球，在身前迎球";
                }
                else if(late)
                {
                    a=action+"   ·   球偏远";
                    b=move.Length>0 ? "向"+move+"补救，留意队友" : "准备补救";
                }
                else if(attack && p.Air)
                {
                    a="空中进攻";
                    b=gap.sqrMagnitude>.61f*.61f ? "球偏远，落地后准备补救" :
                        Mathf.Abs(gap.x)>.335f ? (gap.x<0 ? "球偏左" : "球偏右") :
                        "观察拦网，选择扣球或轻拍";
                }
                else if(attack && (p.landAt>game.Clock || game.Gathering))
                {
                    a="起跳中";
                    b="观察对方拦网";
                }
                else
                {
                    a=far ? action+"   ·   "+step : "准备"+action;
                    b=attack ? game.Charging ? "起跳准备中" : "观察传球高度和对方拦网" :
                        set ? game.SetPressHint ?? "左键高球  /  右键快球，跳传同样操作" :
                        bump ? "球低或失位，左右键都可垫高球" :
                        dive ? "面向来球，留出扑救空间" :
                        !easy && score.LastTeam!=0 ? "鼠标前推送力，后拉卸力" :
                        "面向来球，在身前迎球";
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
                    bool front=NearBlock;
                    a=front ? "准备拦网" : "对方组织进攻";
                    b=front ? depth>=1.18f ? "再靠近球网" : "观察攻手的挥臂方向" : "观察球路，准备接球或拦网";
                }
            }
        }
        private void Guidance()
        {
            Prompt(out var a,out var b);
            float x=LeftEdge, y=BottomEdge-72;
            Box(new Rect(x,y,306,72),Night);
            Text(new Rect(x+14,y+4,284,34),a,19,Gold,TextAnchor.MiddleLeft,true);
            Text(new Rect(x+14,y+36,284,29),b,15,Paper);
            if(!game.Auto)Controls(false);
        }
        private void DrawReview()
        {
            Box(new Rect(22,18,1236,67),Night);
            if(!InArchive){Button(Prior,"[");Button(Later,"]");}
            Center(new Rect(101,29,202,45),InArchive ? $"反馈  ·  第 {point.number} 球" : $"第 {point.number} 球  /  {tape.history.Count}",19,Paper,true);
            Center(new Rect(377,29,460,45),$"第 {point.set} 局    {point.us} — {point.them}    ·    {point.reason}",18,point.winner==0?Aqua:Coral);
            Button(ToggleClip,clip?"H     看整球":"H     精彩片段");
            Button(Back,InArchive ? "V     返回反馈" : "V     返回判分",true);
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
            Center(new Rect(494,638,456,25),lens==1?"右键转向  ·  WASD 飞行  ·  Q / E 升降":
                lens==4?"球员视角    ·    G 自由飞行":"右键环绕  ·  滚轮缩放  ·  G 自由飞行",15,Paper);
            Center(new Rect(494,663,456,24),"1 – 4  选球员    ·    ← →  逐帧    ·    Shift + C  上次触球",14,Quiet);
            Button(SwitchLens,"Tab    "+ReviewCams[lens]+(lens==2||lens==4?"  /  "+Names[focus]:""));
            NoteHint(new Rect(813,498,445,37));
        }
    }
}
