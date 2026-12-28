using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectVolley
{
    // A separate pose for the character viewer. No training clocks, recorded
    // joints, random seeds or replay camera controls are touched here.
    internal sealed class PlayerShowcase
    {
        private readonly AthleteView model;
        private readonly Transform skull;
        private readonly Camera view;
        private readonly Transform player,ball;
        private readonly WovenNet net;
        private readonly Font font;
        private Vector3 position;
        private Quaternion rotation;
        private float fov, pitch, yaw, zoom, goal;
        private GUIStyle style;
        internal bool Visible { get; private set; }
        private static readonly Vector3 Point=new Vector3(0,0,-4.82f);

        internal PlayerShowcase(FeedPreview lab,Transform currentBall,Font text)
        {
            font=text;
            model=new AthleteView(lab.transform,lab.courtShader);
            model.Root.name="Club portrait";
            skull=model.Root.Find("Head");
            view=lab.view;
            net=lab.NetView;
            player=lab.Trial.Body.Root;
            ball=currentBall;
        }

        internal void Open()
        {
            position=view.transform.position;
            rotation=view.transform.rotation;
            fov=view.fieldOfView;
            player.gameObject.SetActive(false);
            ball.gameObject.SetActive(false);
            net.Present(default);
            model.Root.gameObject.SetActive(true);
            Visible=true;
            pitch=4;
            yaw=25;
            goal=zoom=.74f;
            Pose(0);
        }

        internal void Close(NetState state)
        {
            Visible=false;
            model.Root.gameObject.SetActive(false);
            player.gameObject.SetActive(true);
            ball.gameObject.SetActive(true);
            view.fieldOfView=fov;
            view.transform.SetPositionAndRotation(position,rotation);
            net.Present(state);
        }

        internal bool ExitRequested()
        {
            var k=Keyboard.current;
            if (k!=null)
            {
                if (k.iKey.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame || k.mKey.wasPressedThisFrame)
                    return true;
                if (k.spaceKey.wasPressedThisFrame) goal=goal>.65f ? 0 : 1;
                if (k.leftArrowKey.isPressed) yaw+=Time.unscaledDeltaTime*80;
                if (k.rightArrowKey.isPressed) yaw-=Time.unscaledDeltaTime*80;
            }
            var mouse=Mouse.current;
            if(mouse!=null)
            {
                var point=mouse.position.ReadValue();
                if(mouse.leftButton.wasPressedThisFrame && Back.Contains(new Vector2(point.x,Screen.height-point.y)/Scale))
                    return true;
                if(mouse.leftButton.isPressed || mouse.rightButton.isPressed)
                {
                    Vector2 drag=mouse.delta.ReadValue();
                    yaw-=drag.x*.32f;
                    pitch=Mathf.Clamp(pitch+drag.y*.20f,-16,48);
                }
                goal=Mathf.Clamp01(goal+.13f*Mathf.Clamp(mouse.scroll.ReadValue().y,-1,1));
            }
            zoom=Mathf.Lerp(zoom,goal,1-Mathf.Exp(-15*Time.unscaledDeltaTime));
            Pose(Time.unscaledTime);
            return false;
        }

        internal void Preview(float t)
        {
            zoom=1-.98f*Mathf.SmoothStep(0,1,(t-.03f)*3.1f)+.73f*Mathf.SmoothStep(0,1,(t-.74f)*3.85f);
            yaw=26+349*Mathf.SmoothStep(0,1,(t-.06f)/.85f);
            pitch=1.8f+6*Mathf.Sin(t*Mathf.PI);
            Pose(t*6);
        }

        private void Pose(float time)
        {
            model.Pose(Point,0,Vector3.zero,true,.095f+.019f*Mathf.Sin(time*2.4f),0,0,false);
            model.IdleBlink(time);
            var focus=Point+Vector3.up*1.61f+new Vector3(Mathf.Sin(time*.82f)*.72f,.08f*Mathf.Sin(time*2),5);
            model.LookAtBall(focus,false);
            float length=Mathf.Lerp(3.74f,.83f,zoom);
            Vector3 target=Vector3.Lerp(Point+Vector3.up*.96f,skull.position,zoom);
            var eye=target+Quaternion.Euler(-pitch,yaw,0)*Vector3.forward*length;
            eye.y=Mathf.Max(.15f,eye.y);
            view.fieldOfView=36;
            view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(target-eye));
        }

        private static float Scale => Mathf.Max(.01f,Mathf.Min(Screen.width/1280f,Screen.height/720f));
        private Rect Back => new Rect(Screen.width/Scale-199,28,169,49);
        internal void Draw()
        {
            style ??= new GUIStyle { font=font, alignment=TextAnchor.MiddleCenter };
            var old=GUI.matrix;
            float h=Screen.height/Scale;
            GUI.matrix=Matrix4x4.Scale(new Vector3(Scale,Scale,1));
            Color mint=new Color32(97,237,202,255), dark=new Color32(11,25,47,237);
            void Tag(Rect area,string title,Color panel,Color text,int size)
            {
                GUI.color=panel;
                GUI.DrawTexture(area,Texture2D.whiteTexture);
                GUI.color=Color.white;
                style.fontSize=size;
                style.normal.textColor=text;
                GUI.Label(area,title,style);
            }
            Tag(new Rect(30,28,80,49),"11",mint,dark,28);
            Tag(new Rect(110,28,152,49),"训练队服",dark,Color.white,20);
            Tag(Back,"返回    I / Esc",dark,mint,18);
            Tag(new Rect(30,h-77,439,48),"拖动旋转     滚轮缩放     空格切换全身和近景",dark,Color.white,17);
            GUI.matrix=old;
        }
    }
}
