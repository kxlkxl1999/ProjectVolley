using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    // One continuous painting, cropped around the centre of each court.
    // The two hit regions always agree with the visible divider.
    internal sealed class ModeSelect : IDisposable
    {
        internal enum Choice { None, Training, Beach, Quit }
        readonly Font font;
        readonly Texture2D painting,shade;
        GUIStyle style;
        int selected, pressed=-1;
        Vector2 pointer;
        float emphasis;

        internal ModeSelect(Font font)
        {
            this.font=font;
            painting=Resources.Load<Texture2D>("Volley/ModeSelect");
            shade=new Texture2D(1,128,TextureFormat.RGBA32,false);
            for(int i=0;i<128;i++)
            {
                float y=i/127f;
                float a=Mathf.SmoothStep(.93f,0,Mathf.InverseLerp(.035f,.43f,y))+
                    .43f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.84f,1,y));
                shade.SetPixel(0,i,new Color(.018f,.055f,.104f,a));
            }
            shade.wrapMode=TextureWrapMode.Clamp;
            shade.Apply(false,true);
        }

        internal void Open(bool beach)
        {
            pressed=-1;
            emphasis=selected=beach ? 1 : 0;
            pointer=Mouse.current?.position.ReadValue() ?? Vector2.zero;
        }

        internal void Cancel() => pressed=-1;

        internal Choice Tick()
        {
            var k=Keyboard.current;
            var m=Mouse.current;
            if(m!=null)
            {
                var at=m.position.ReadValue();
                bool inside=at.x>=0 && at.x<Screen.width && at.y>=0 && at.y<Screen.height;
                int side=at.x<Screen.width*.5f ? 0 : 1;
                if(inside && (pointer!=at || m.leftButton.wasPressedThisFrame))selected=side;
                pointer=at;
                if(m.leftButton.wasPressedThisFrame)pressed=inside ? side : -1;
                if(m.leftButton.wasReleasedThisFrame)
                {
                    bool pick=inside && pressed==side;
                    pressed=-1;
                    if(pick)return side==0 ? Choice.Training : Choice.Beach;
                }
            }
            if(k!=null)
            {
                if(k.f1Key.wasPressedThisFrame)return Choice.Training;
                if(k.f2Key.wasPressedThisFrame)return Choice.Beach;
                if(k.escapeKey.wasPressedThisFrame)return Choice.Quit;
                if(k.leftArrowKey.wasPressedThisFrame || k.aKey.wasPressedThisFrame)selected=0;
                if(k.rightArrowKey.wasPressedThisFrame || k.dKey.wasPressedThisFrame)selected=1;
                if(k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                    return selected==0 ? Choice.Training : Choice.Beach;
            }
            emphasis=Mathf.MoveTowards(emphasis,selected,Time.unscaledDeltaTime*6);
            return Choice.None;
        }

        void Text(Rect rect,string text,int size,Color tint,bool bold=false,TextAnchor align=TextAnchor.MiddleLeft)
        {
            style.fontSize=size;
            style.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
            style.alignment=align;
            style.normal.textColor=tint;
            GUI.color=Color.white;
            GUI.Label(rect,text,style);
        }

        static void Fill(Rect rect,Color tint)
        {
            GUI.color=tint;
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
        }

        internal void Draw()
        {
            if(Event.current.type!=EventType.Repaint || Screen.width<1 || Screen.height<1)return;
            style??=new GUIStyle {font=font,clipping=TextClipping.Clip};
            var tint=GUI.color;
            var matrix=GUI.matrix;
            float w=Screen.width,h=Screen.height;
            try
            {
                GUI.matrix=Matrix4x4.identity;
                float ratio=(w/h)*painting.height/painting.width;
                float half=w*.5f;
                for(int i=0;i<2;i++)
                {
                    float active=i==0 ? 1-emphasis : emphasis;
                    float zoom=.995f-.018f*active;
                    float rw=.5f*Mathf.Min(ratio,1)*zoom, rh=Mathf.Min(1/ratio,1)*zoom;
                    // Hold the top of the painting on wide displays so the
                    // ball remains visible above the hitter's fingertips.
                    var uv=new Rect(i*.5f+(.5f-rw)*.5f,(1-rh)*.93f,rw,rh);
                    var area=new Rect(i*half,0,half,h);
                    GUI.color=Color.white;
                    GUI.DrawTextureWithTexCoords(area,painting,uv,false);
                    Fill(area,new Color(.013f,.044f,.1f,.23f*(1-active)));
                }
                GUI.color=Color.white;
                GUI.DrawTexture(new Rect(0,0,w,h),shade,ScaleMode.StretchToFill);
                Fill(new Rect(half-1,0,2,h),new Color(1,1,1,.7f));

                float scale=Mathf.Min(w/1280,h/720);
                GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
                float width=w/scale,height=h/scale;
                half=width/2;
                var ink=new Color32(9,25,43,255);
                var soft=new Color32(222,235,244,255);
                var gold=new Color32(255,202,83,255);
                var aqua=new Color32(102,249,222,255);
                for(int i=0;i<2;i++)
                {
                    bool gym=i==0;
                    float left=half*i, x=left+48;
                    float weight=gym ? 1-emphasis : emphasis;
                    Color accent=gym ? gold : aqua;
                    float y=height-221-9*weight;
                    Fill(new Rect(x,y,45,25),accent);
                    Text(new Rect(x,y-1,45,26),gym ? "F1" : "F2",16,ink,true,TextAnchor.MiddleCenter);
                    Text(new Rect(x+58,y-1,320,26),gym ? "TRAINING" : "BEACH VOLLEYBALL",16,accent,true);
                    Text(new Rect(x-3,y+28,half-90,82),gym ? "训练场" : "沙滩排球 2v2",50,Color.white,true);
                    Text(new Rect(x,y+111,half-86,35),gym ? "自由练习各项技术，逐球回放动作" : "与 AI 搭档组队，挑战双人沙排",20,soft);
                    Fill(new Rect(left+48,height-62,half-96,1),new Color(1,1,1,.34f));
                    Fill(new Rect(left+48,height-64,(half-96)*weight,4),accent);
                }
                Fill(new Rect(46,35,6,26),gold);
                Fill(new Rect(56,35,6,26),aqua);
                Text(new Rect(75,27,400,40),"PROJECT VOLLEY",23,Color.white,true);
                Text(new Rect(width-310,26,262,40),"v"+Application.version,17,Color.white,false,TextAnchor.MiddleRight);
                Text(new Rect(48,height-51,half-60,38),"←  →    选择模式       Enter    进入",16,soft);
                Text(new Rect(width-274,height-51,226,38),"Esc    退出游戏",16,soft,false,TextAnchor.MiddleRight);
            }
            finally {GUI.color=tint;GUI.matrix=matrix;}
        }

        public void Dispose() => UnityEngine.Object.Destroy(shade);
    }
}
