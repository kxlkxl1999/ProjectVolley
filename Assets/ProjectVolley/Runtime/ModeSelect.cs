using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    // IMGUI and pointer input use the same two bounds, including hover lift.
    internal sealed class ModeSelect : IDisposable
    {
        internal enum Choice { None, Training, Beach, Quit }
        readonly Font font;
        readonly Texture2D gym, beach, shade;
        GUIStyle style;
        int selected, pressed=-1;
        Vector2 pointer;
        float emphasis;
        static readonly Color Gold=new Color32(255,204,88,255);
        static readonly Color Sea=new Color32(108,248,215,255);
        static readonly Color Ink=new Color32(9,26,44,255);

        internal ModeSelect(Font font)
        {
            this.font=font;
            gym=Resources.Load<Texture2D>("Volley/TrainingIcon");
            beach=Resources.Load<Texture2D>("Volley/BeachIcon");
            shade=new Texture2D(1,128,TextureFormat.RGBA32,false);
            for(int i=0;i<128;i++)
            {
                float y=i/127f;
                float a=Mathf.SmoothStep(.70f,0,Mathf.InverseLerp(0,.34f,y))+
                    .51f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.78f,1,y));
                shade.SetPixel(0,i,new Color(.018f,.055f,.104f,a));
            }
            shade.wrapMode=TextureWrapMode.Clamp;
            shade.Apply(false,true);
        }

        internal void Open(bool sand)
        {
            pressed=-1;
            emphasis=selected=sand ? 1 : 0;
            pointer=Mouse.current?.position.ReadValue() ?? Vector2.zero;
        }
        internal void Cancel() => pressed=-1;
        static float Scale => Mathf.Min(Screen.width/1280f,Screen.height/720f);
        float Weight(int i) => i==0 ? 1-emphasis : emphasis;

        Rect Bounds(int i)
        {
            float w=Screen.width/Scale, h=Screen.height/Scale;
            float x=w*.5f+(i==0 ? -1 : 1)*Mathf.Min(.275f*w,425);
            float y=h-159;
            return new Rect(x-174,y-94,348,188);
        }

        bool Hit(int i,Vector2 point)
        {
            // Include the raised lip and the shadow throughout the hover.
            // Lifting a card must not break an already pressed pointer.
            var hit=Bounds(i);
            hit.yMin-=Weight(i)*6;
            return hit.Contains(point);
        }
        internal Choice Tick()
        {
            var k=Keyboard.current;
            var m=Mouse.current;
            if(m!=null && Scale>0)
            {
                var at=m.position.ReadValue();
                var point=new Vector2(at.x,Screen.height-at.y)/Scale;
                int side=Hit(0,point) ? 0 : Hit(1,point) ? 1 : -1;
                if(side>=0 && (pointer!=at || m.leftButton.wasPressedThisFrame)) selected=side;
                pointer=at;
                if(m.leftButton.wasPressedThisFrame)pressed=side;
                if(m.leftButton.wasReleasedThisFrame)
                {
                    bool pick=side>=0 && pressed==side;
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
            emphasis=Mathf.MoveTowards(emphasis,selected,Time.unscaledDeltaTime*7);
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

        static void Fill(Rect r,Color tint,float radius=0)
        {
            GUI.color=Color.white;
            GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,tint,0,radius);
        }

        void Button(int i)
        {
            var r=Bounds(i);
            bool train=i==0;
            float a=Weight(i);
            Color accent=train ? Gold : Sea;
            r.y-=a*6;
            if(pressed==i)r.y+=3;
            var shadow=Bounds(i);
            shadow.y+=7;
            Fill(shadow,new Color(.012f,.045f,.08f,.28f),17);
            Fill(r,Color.Lerp(new Color(1,1,1,.42f),accent,a),17);
            float line=1.5f+1.7f*a;
            r=new Rect(r.x+line,r.y+line,r.width-2*line,r.height-2*line);
            Fill(r,Color.Lerp(new Color32(9,29,48,244),new Color32(17,48,69,255),a),15);
            float x=r.center.x, y=r.center.y;
            float v=139+6*a;
            GUI.color=Color.white;
            GUI.DrawTexture(new Rect(x-v*.5f,y-83,v,v*.75f),train ? gym : beach,ScaleMode.ScaleToFit);
            Fill(new Rect(r.x+15,r.y+14,41,25),accent,5);
            Text(new Rect(r.x+15,r.y+13,41,25),train?"F1":"F2",15,Ink,true,TextAnchor.MiddleCenter);
            Text(new Rect(x-156,y+19,312,44),train?"训练场":"沙滩排球",32,Color.white,true,TextAnchor.MiddleCenter);
            Text(new Rect(x-156,y+58,312,22),train?"自由练习    /    技术清单":"2 v 2    /    AI 搭档",17,accent,false,TextAnchor.MiddleCenter);
        }

        internal void Draw(float fade)
        {
            if(Event.current.type!=EventType.Repaint || Scale<=0)return;
            style??=new GUIStyle {font=font,clipping=TextClipping.Clip};
            var tint=GUI.color;
            var matrix=GUI.matrix;
            try
            {
                float scale=Scale,w=Screen.width/scale,h=Screen.height/scale;
                GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
                if(fade>0)Fill(new Rect(0,0,w,h),new Color(.018f,.06f,.1f,fade));
                GUI.color=Color.white;
                GUI.DrawTexture(new Rect(0,0,w,h),shade);
                Fill(new Rect(41,34,6,27),Gold);
                Fill(new Rect(51,34,6,27),Sea);
                Text(new Rect(70,26,400,40),"PROJECT VOLLEY",23,Color.white,true);
                Text(new Rect(w-286,25,244,40),"v"+Application.version,17,Color.white,false,TextAnchor.MiddleRight);
                Button(0);
                Button(1);
                Text(new Rect(40,h-52,500,38),"←  →    选择模式       Enter    进入",17,Color.white);
                Text(new Rect(w-286,h-52,244,38),"Esc    退出游戏",17,Color.white,false,TextAnchor.MiddleRight);
            }
            finally {GUI.color=tint;GUI.matrix=matrix;}
        }
        public void Dispose() => UnityEngine.Object.Destroy(shade);
    }
}
