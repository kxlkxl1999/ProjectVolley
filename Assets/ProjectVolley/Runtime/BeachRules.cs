using System;

namespace ProjectVolley
{
    // FIVB Beach Volleyball Rules 2025–2028, sections 6–9, 12, 14 and 18.
    // Team and player ids stay fixed when changing ends. The controller supplies
    // one event per distinct hit, including accidental body contacts.
    internal sealed class BeachRules
    {
        private readonly int[] points = new int[2], sets = new int[2], next = new int[2];
        private int opener;

        internal bool Quick { get; private set; }
        internal bool Swapped { get; private set; }
        internal bool SideChanged { get; private set; }
        internal int Server { get; private set; }
        internal int FirstServer { get; private set; }
        internal int ServingTeam => Server / 2;
        internal int SetNumber { get; private set; }
        internal int Target => Quick ? 7 : SetNumber == 3 ? 15 : 21;
        internal int Points(int team) => points[team];
        internal int Sets(int team) => sets[team];
        internal int NextServer(int team) => next[team];

        internal int LastPlayer { get; private set; }
        internal int LastTeam => LastPlayer < 0 ? -1 : LastPlayer / 2;
        internal int RallyTeam => LastServe ? -1 : LastTeam;
        internal bool LastServe { get; private set; }
        internal bool LastBlock { get; private set; }
        internal int Touches { get; private set; }
        internal bool Live => LastPlayer >= 0 && !RallyOver;
        internal bool RallyOver => Winner >= 0;
        internal bool SetOver { get; private set; }
        internal bool MatchOver => MatchWinner >= 0;
        internal int Winner { get; private set; }
        internal int MatchWinner { get; private set; }
        internal string Reason { get; private set; }

        internal BeachRules(bool quick = true, int firstServer = 0) => Reset(quick,firstServer);

        internal void Reset(bool quick = true, int firstServer = 0, bool swapped = false)
        {
            CheckPlayer(firstServer);
            Quick = quick;
            opener = firstServer;
            Swapped = swapped;
            sets[0] = sets[1] = 0;
            SetNumber = 1;
            MatchWinner = -1;
            StartSet(opener);
            Ready();
        }

        private static void CheckPlayer(int id)
        {
            if ((uint)id > 3) throw new ArgumentOutOfRangeException(nameof(id));
        }

        private void StartSet(int player)
        {
            points[0] = points[1] = 0;
            next[0] = 0;
            next[1] = 2;
            next[opener / 2] = opener;
            next[player / 2] = Server = FirstServer = player;
        }

        private void Ready()
        {
            SideChanged = SetOver = LastBlock = LastServe = false;
            LastPlayer = Winner = -1;
            Touches = 0;
            Reason = string.Empty;
        }

        // Keep the last point's scoreboard and court orientation for the
        // result display. A simulated toss can supply the next set's opener.
        // Without a toss the opponents open set two and set one repeats in three.
        internal void NextRally() => NextRally(SetNumber == 1 ? (1-opener/2)*2 : opener);

        internal void NextRally(int openingPlayer)
        {
            if (!RallyOver || MatchOver) return;
            if (SetOver) CheckPlayer(openingPlayer);
            if (SideChanged) Swapped = !Swapped;
            if (SetOver)
            {
                SetNumber++;
                StartSet(openingPlayer);
            }
            else Server = next[Winner];
            Ready();
        }

        internal bool Serve(int player, bool footFault = false, float elapsedSeconds = 0)
        {
            if (Live || RallyOver) return false;
            CheckPlayer(player);
            if (player != Server) return Reject(player,"发球次序错误");
            if (elapsedSeconds > 5) return Reject(player,"发球超时");
            if (footFault) return Reject(player,"发球踩线或越区");
            LastPlayer = player;
            LastServe = true;
            return true;
        }

        internal bool Touch(int player, bool block = false)
        {
            if (!Live) return false;
            CheckPlayer(player);
            bool sameTeam = LastTeam == player/2;
            if (LastServe && sameTeam) return Reject(player,"发球触及本队球员");
            if (LastServe && block) return Reject(player,"拦发球犯规");
            if (sameTeam && Touches >= 3) return Reject(player,"四次击球");
            if (player == LastPlayer && !LastBlock) return Reject(player,"连击");

            // A block must intercept an opponent's ball. A player using the
            // same pose on a teammate's ball gets no consecutive-hit exemption.
            LastBlock = block && !sameTeam;
            LastPlayer = player;
            LastServe = false;
            Touches = sameTeam ? Touches+1 : 1;
            return true;
        }

        private bool Reject(int player, string reason)
        {
            Fault(player,reason);
            return false;
        }

        internal void Fault(int player, string reason)
        {
            if (RallyOver) return;
            CheckPlayer(player);
            Point(1-player/2,reason);
        }

        // The ground-contact point lies under the centre of the rigid sphere.
        // Lines are inside the 8 by 16 m rectangle. A net deflection does not
        // count as a new hit, so the last player still owns an out ball.
        internal void Land(float x, float z)
        {
            if (!Live) return;
            if (Math.Abs(x) > 4 || Math.Abs(z) > 8)
            {
                Fault(LastPlayer,LastServe ? "发球出界" : LastBlock ? "打手出界" : "最后触球出界");
                return;
            }
            int side = z == 0 ? LastTeam : ((z < 0) != Swapped ? 0 : 1);
            string reason = LastServe ? (side == LastTeam ? "发球未过网" : "发球直接得分") :
                LastBlock && side != LastTeam ? "拦网得分" : "界内落地";
            Point(1-side,reason);
        }

        internal void Point(int winningTeam, string reason)
        {
            // Several collision probes can fire on the same physics tick.
            if (RallyOver) return;
            if ((uint)winningTeam > 1) throw new ArgumentOutOfRangeException(nameof(winningTeam));
            Winner = winningTeam;
            Reason = reason ?? string.Empty;
            if (Winner != ServingTeam) next[ServingTeam] = Server ^ 1;
            int score = ++points[Winner];
            SetOver = score >= Target && score-points[1-Winner] >= 2;
            if (SetOver)
            {
                sets[Winner]++;
                if (sets[Winner] == (Quick ? 1 : 2)) MatchWinner = Winner;
            }
            int interval = SetNumber == 3 ? 5 : 7;
            SideChanged = !MatchOver && (SetOver || (points[0]+points[1])%interval == 0);
        }

        internal static void Verify()
        {
            var r = new BeachRules();
            void Check(bool ok, string name)
            {
                if (!ok) throw new InvalidOperationException("Beach rules: " + name);
            }
            void Win(int team)
            {
                r.Point(team,"test");
                r.NextRally();
            }

            Check(!r.Touch(1) && r.Serve(0,false,5) && r.Touches == 0,"serve");
            Check(r.Touch(2) && r.Touch(3) && r.Touch(2),"three hits");
            Check(r.Touch(1,true) && r.Touches == 1 && r.Touch(1) && r.Touch(0),"block and dig");
            Check(!r.Touch(1) && r.Winner == 1,"four hits");
            r.Land(0,6);
            r.Fault(3,"late");
            Check(r.Points(1) == 1 && r.Points(0) == 0,"single award");
            r.NextRally();
            Check(r.Server == 2 && r.Serve(2) && !r.Touch(0,true) && r.Winner == 1,"block serve");
            r.NextRally();
            Check(r.Server == 2 && r.Serve(2) && r.Touch(1) && !r.Touch(1),"double contact");
            r.NextRally();
            Check(r.Serve(2) && !r.Touch(3),"serve hits partner");
            r.NextRally();
            Check(r.Server == 1 && r.Serve(1),"first side out");
            r.Land(4,8);
            Check(r.Winner == 0,"corner in");
            r.NextRally();
            Check(r.Serve(1),"repeat serve");
            r.Land(-4.001f,4);
            r.NextRally();
            Check(r.Server == 3 && r.Serve(3) && r.Touch(0) && r.Touch(3,true),"second side out");
            r.Land(0,-8.1f);
            Check(r.Winner == 0 && r.SideChanged && !r.Swapped,"block out");
            r.NextRally();
            Check(r.Swapped && r.Server == 0 && r.Serve(0),"change ends");
            r.Land(-4,-8);
            Check(r.Winner == 0,"line after switch");

            r.Reset(true,3);
            Check(!r.Serve(2) && r.Winner == 0,"order fault");
            r.NextRally();
            Check(!r.Serve(0,true) && r.Winner == 1,"foot fault");
            r.NextRally();
            Check(!r.Serve(r.Server,false,5.01f) && r.Winner == 0,"service delay");
            r.NextRally();
            for (int i=0;i<5;i++) Win(0);
            Check(r.MatchWinner == 0 && r.Points(0) == 7,"quick match");

            r.Reset(false,1);
            for (int i=0;i<20;i++) { Win(0); Win(1); }
            Win(0);
            Check(!r.SetOver && r.SetNumber == 1 && r.Sets(0) == 0,"deuce");
            r.Point(0,"test");
            Check(r.SetOver && !r.MatchOver && r.Points(0) == 22,"set one");
            r.NextRally();
            Check(r.SetNumber == 2 && r.Server == 2 && r.Points(0) == 0,"set reset");
            for (int i=0;i<20;i++) Win(1);
            r.Point(1,"test");
            r.NextRally(3);
            Check(r.Target == 15 && r.Server == 3 && r.Sets(1) == 1,"deciding set");
            bool orientation = r.Swapped;
            for (int i=0;i<5;i++) Win(1);
            Check(r.Swapped != orientation,"five point switch");
            for (int i=5;i<15;i++) Win(1);
            Check(r.MatchWinner == 1 && r.Sets(1) == 2 && !r.SideChanged,"best of three");
        }
    }
}
