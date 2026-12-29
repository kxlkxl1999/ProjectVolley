using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        private static void VerifySwingTiming(TrainingTrial t)
        {
            var hand = t.Body.Root.Find("Right hand");
            foreach (bool easy in new[] { false, true })
            {
                float delay = easy ? .125f : .050f;
                float advance = easy ? .040f : .018f;
                if (Mathf.Abs(ActionTiming.Start(1,2,.18f,easy) - 1 - delay) > .0001f ||
                    Mathf.Abs(ActionTiming.Start(1,1,.18f,easy) - 1 + advance) > .0001f)
                    throw new InvalidOperationException("Unexpected action timing limits");

                // Exercise both ends of the correction window and a late miss.
                // Measure the local wrist so running or jumping cannot hide a pause.
                foreach (int click in new[] { easy ? 37 : 29, 24, easy ? 19 : 22, 1, -1 })
                {
                    t.Begin(Drill.Spike,easy,0);
                    float[] speeds = new float[9];
                    for (int n=Mathf.RoundToInt(t.Report.predictedTime/Dt); n>=-34; n--)
                    {
                        MotionInput input = AttackExample(n,false,easy);
                        input.Pass = click > 0 && (n==click || (n==10 && click>10));
                        Vector3 before = hand.localPosition;
                        t.Tick(input);
                        int step = t.Report.passed ? Mathf.RoundToInt((t.Clock-t.Report.contactTime)/Dt) : -1;
                        if (step>4) continue;
                        float speed = (hand.localPosition-before).magnitude/Dt;
                        if (step<=0)
                        {
                            Array.Copy(speeds,1,speeds,0,4);
                            speeds[4] = speed;
                        }
                        else speeds[4+step] = speed;
                    }
                    var r = t.Report;
                    if (r.passed != (click>1) || r.presses != (click>0 ? 1 : 0))
                        throw new InvalidOperationException($"Swing {r.mode}/{click}: {r.action} hits={r.presses} gap={r.closestArmGap}");
                    if (!r.passed) continue;
                    float expected = r.predictedTime-Dt-AttackLead;
                    if (Mathf.Abs(r.scheduledActionTime-expected)>.001f)
                        throw new InvalidOperationException($"Unaligned swing {r.mode}/{click}: {r.scheduledActionTime} vs {expected}");
                    Debug.Log($"Swing {r.mode}/{click} offset={(r.scheduledActionTime-r.clickTime)*1000:F1} ms, wrist m/s " +
                        string.Join(" ",Array.ConvertAll(speeds,v=>v.ToString("F2"))));
                    if (Mathf.Min(speeds)<3 || Mathf.Max(speeds)>2.25f*Mathf.Min(speeds))
                        throw new InvalidOperationException($"Wrist stalled at contact {r.mode}/{click}");
                }
            }
        }

        private void CheckPowerFinish(bool power)
        {
            if (power != powerStroke.Active)
                throw new InvalidOperationException($"Wrong follow-through for {Drill} {Report.action}");
            if (!power) return;
            int step = Mathf.RoundToInt((Clock-Report.contactTime)/Dt);
            if (step>50) return;
            var prefix = powerStroke.side > 0 ? "Right " : "Left ";
            var shoulder = Body.Root.Find(prefix+"upper arm").localPosition;
            var wrist = Body.Root.Find(prefix+"hand");
            var arm = wrist.localPosition - shoulder;
            var waist = Body.Root.Find("Shorts");
            var belt = wrist.localPosition-waist.localPosition;
            var finger = wrist.Find(prefix+"middle 1").Find(prefix+"middle 2").Find(prefix+"middle 3");
            if (step<=36 && Mathf.Max(finger.position.z,wrist.position.z)>-.008f)
                throw new InvalidOperationException($"Power {Drill} +{step} clipped the net: {wrist.position:F3} {finger.position:F3}");
            if (Easy && (step==0 || step==12 || step==15 || step==35))
                Debug.Log($"Power {Drill} +{step} arm={arm:F3} length={arm.magnitude:F3} belt={belt:F3} netZ={wrist.position.z:F3}");
            if (step>=7 && step<=16 && arm.magnitude<.59f)
                throw new InvalidOperationException($"Power {Drill} elbow collapsed at +{step}: {arm:F3}");
            if (step==(IsServe ? 14 : 12) && (arm.z < .51f || Mathf.Abs(arm.y)>.245f))
                throw new InvalidOperationException($"Power {Drill} did not sweep forward at shoulder height: {arm:F3}");
            if (step==36 && (Mathf.Abs(belt.y)>.17f || belt.z<.12f || belt.z>.34f ||
                belt.x*powerStroke.side < .01f || belt.x*powerStroke.side > .19f))
                throw new InvalidOperationException($"Power {Drill} missed waist: {belt:F3}");
            if (step==12 || step==36)
            {
                var pose = wrist.localPosition;
                var turn = wrist.localRotation;
                UpdateView();
                if ((pose-wrist.localPosition).sqrMagnitude>1e-8f || Quaternion.Angle(turn,wrist.localRotation)>.1f)
                    throw new InvalidOperationException($"Power {Drill} +{step} changed on camera refresh");
            }
        }
    }

    /// <summary>Batch checks through the same tick, arm transforms and contacts as live play.</summary>
    public static class TrainingChecks
    {
        public static void Verify(AthleteProfile profile, Shader shader)
        {
            BeachMatch.Verify();
            BeachMatch.VerifyMatches(shader);
            var root = new GameObject("Temporary training checks");
            try
            {
                var trial = new TrainingTrial(profile, new AthleteView(root.transform, shader));
                VerifyArticulation(trial.Body);
                VerifyPreparation(trial);
                CheckMovement(trial, profile);
                var idle = Feed(trial, Drill.Front, false, false);
                Require(!idle.passed && idle.presses == 0 && idle.landed, "passive contact", idle);
                var shortBall = Feed(trial, Drill.Short, true, true);
                Require(!shortBall.contacted && shortBall.landed, "short ball out of reach", shortBall);
                var approach = Feed(trial, Drill.Short, false, true, runForward: true);
                Require(approach.passed && approach.moveAtTouch.sqrMagnitude < 0.001f &&
                        Mathf.Abs(approach.playerAtTouch.z + 2.575f) < 0.06f,
                    $"DEF-001 run and brake, velocity={approach.moveAtTouch}", approach);

                var early = Feed(trial, Drill.Front, false, true, pressLead: 60);
                var late = Feed(trial, Drill.Front, false, true, pressLead: -3);
                Require(early.presses == 1 && early.clickTime < early.predictedTime - 0.45f &&
                        !early.passed && early.landed, "Pro early click expired", early);
                Require(late.presses == 1 && late.clickTime > late.predictedTime &&
                        !late.passed && late.landed, "Pro late click cannot rescue", late);

                var easy = Feed(trial, Drill.Front, true, true, 80);
                var center = Feed(trial, Drill.Front, false, true);
                var push = Feed(trial, Drill.Front, false, true, force: 60);
                var cushion = Feed(trial, Drill.Front, false, true, force: -60);
                Require(push.outgoing.z > center.outgoing.z + 0.1f &&
                        cushion.outgoing.z < center.outgoing.z - 0.1f &&
                        push.setterCrossing.z > center.setterCrossing.z + 0.10f &&
                        cushion.setterCrossing.z < center.setterCrossing.z - 0.10f,
                    $"Pro force: cushion={cushion.outgoing}/{cushion.setterCrossing}, " +
                    $"neutral={center.outgoing}/{center.setterCrossing}, push={push.outgoing}", push);
                var left = Feed(trial, Drill.Front, false, true, -80);
                var right = Feed(trial, Drill.Front, false, true, 80);
                var after = Feed(trial, Drill.Front, false, true, 80, true);
                var replay = Feed(trial, Drill.Front, false, true, 80);
                Require(easy.mouseAdjustment == Vector2.zero, "Easy ignores trim", easy);
                Require(left.setterCrossing.x < center.setterCrossing.x - 0.1f &&
                        right.setterCrossing.x > center.setterCrossing.x + 0.1f,
                    $"Pro trim: left={left.setterCrossing}, center={center.setterCrossing}", right);
                Require((after.setterCrossing - right.setterCrossing).magnitude < 0.001f &&
                        after.mouseAdjustment.x > 0, "trim after click", after);
                Require((replay.landingCenter - right.landingCenter).magnitude < 0.001f &&
                        (replay.outgoing - right.outgoing).magnitude < 0.001f &&
                        replay.contactTime == right.contactTime, "repeat same feed", replay);
                Feed(trial, Drill.Left, false, true);
                Feed(trial, Drill.Right, false, true);
                TrainingTrial.VerifyBody(trial);
                TrainingTrial.VerifyPractice(trial);
            }
            finally
            {
                // AthleteView creates its own temporary meshes and shared colour materials.
                var generated = new HashSet<UnityEngine.Object>();
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>())
                    generated.Add(filter.sharedMesh);
                foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                    generated.Add(skin.sharedMesh);
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    foreach (var material in renderer.sharedMaterials) generated.Add(material);
                UnityEngine.Object.DestroyImmediate(root);
                foreach (var obj in generated) if (obj) UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        private static void VerifyPreparation(TrainingTrial t)
        {
            t.Begin(Drill.Front,true,1.5f);
            var root = t.Body.Root;
            var head = root.Find("Head");
            var startHead = head.rotation;
            t.Tick(new MotionInput { Mouse = Vector2.right*160 });
            float firstTurn = Quaternion.Angle(startHead,head.rotation);
            if (firstTurn < .5f || firstTurn > 3.6f || Mathf.Abs(t.Player.Yaw-16.8f)>.1f)
                throw new InvalidOperationException($"Free camera must respond before the neck settles: {firstTurn:F2}");
            for (int i=0;i<11;i++) t.Tick(default);
            if (Vector3.Angle(root.forward,Vector3.forward)>.1f || head.forward.x<.24f)
                throw new InvalidOperationException("Small look should lead with the head");
            t.Tick(new MotionInput { Mouse = Vector2.right*280 });
            float yaw = Vector3.Angle(root.forward,Vector3.forward);
            if (yaw<.1f || yaw>2f) throw new InvalidOperationException("Large look should ease the body around");

            t.Begin(Drill.High,true,0);
            float height=0;
            for (int i=0; i<220; ++i)
            {
                t.Tick(default);
                t.Body.ArmPoints(out _,out var hand,out _,out _);
                if (t.Remaining>0) height=Mathf.Max(height,hand.y);
                if (i==219 && (t.Report.passed || height<1.46f || hand.y>1.28f))
                    throw new InvalidOperationException($"Unplayed high feed: peak={height}, rest={hand.y}");
            }
        }

        private static void VerifyArticulation(AthleteView body)
        {
            var nodes = body.Root.GetComponentsInChildren<Transform>();
            Transform Bone(string name) => Array.Find(nodes,n=>n.name==name)
                ?? throw new InvalidOperationException("Missing joint: " + name);
            Transform left = Bone("Left hand"), right = Bone("Right hand");
            Transform lThumb = Bone("Left thumb 3"), rThumb = Bone("Right thumb 3");
            var shoulder = Bone("Left shoulder");
            // The left trailing heel is off the floor halfway through a
            // rightward recovery. The shin must end at the rotated socket.
            body.Pose(Vector3.zero,0,Vector3.zero,true,.3f,1,0,false,
                lateralPlant:1,stepRecovery:.24f);
            var ankle = Bone("Court shoe").TransformPoint(Vector3.up*.097f);
            var shinEnd = Bone("Calf and knee pad").TransformPoint(Vector3.up);
            if (Vector3.Distance(ankle,shinEnd)>.0001f)
                throw new InvalidOperationException($"Trailing ankle detached: shoe={ankle:F5}, shin={shinEnd:F5}");
            float Fan() => Vector3.Distance(Bone("Left index 3").position, Bone("Left little 3").position);
            void Receive(float w, float lateral=0, float pulse=0) =>
                body.Pose(Vector3.zero,0,Vector3.zero,true,.3f,w,0,false,
                    platformHeight:.89f, platformSide:lateral, impact:pulse);
            Receive(0);
            Vector3 rest = shoulder.localPosition;
            float ready = Fan();
            for (int frame=1; frame<=24; ++frame)
            {
                Receive(frame/24f);
                body.ArmPoints(out var elbow, out var wrist, out _, out _);
                float forearm = Vector3.Distance(wrist,elbow);
                if (forearm < .29f || forearm > .35f || Vector3.Distance(shoulder.position,elbow) > .36f)
                    throw new InvalidOperationException($"Invalid arm length while joining hands, forearm {forearm}");
            }
            foreach (float lateral in new[] { -.25f, 0, .25f })
            {
                Receive(.76f,lateral);
                float joined = (left.position-right.position).magnitude;
                Receive(1,lateral);
                var raised = lateral > 0 ? Bone("Right shoulder") : shoulder;
                var shrug = raised.localPosition;
                float gap = Vector3.Distance(lThumb.position,rThumb.position);
                if (joined > .08f || gap < .018f || gap > .026f ||
                    Vector3.Dot(lThumb.forward,rThumb.forward)<.99f ||
                    shrug.y-rest.y < .01f || shrug.z-rest.z < .08f)
                    throw new InvalidOperationException($"Grip or shoulder: wrists {joined}, thumbs {gap}, shoulder {shrug-rest}");
                if (lateral != 0 && (Bone("Right shoulder").localPosition.y-shoulder.localPosition.y)*Mathf.Sign(lateral)<.05f)
                    throw new InvalidOperationException("Side platform missing shoulder lift");
                Receive(1,lateral,1);
                if (raised.localPosition.y >= shrug.y-.008f)
                    throw new InvalidOperationException("Forearm reception lost the impact recoil");
            }
            Receive(0);
            body.RaiseArms(1,1,.215f,0,.74f,HandShape.Block);
            if (Fan() <= ready+.017f) throw new InvalidOperationException("Block fingers did not spread");
            var hand = left.GetComponent<SkinnedMeshRenderer>();
            if (!hand || hand.bones.Length != 16 || hand.sharedMesh.bindposes.Length != 16)
                throw new InvalidOperationException("Hand skin not bound to all digits");
        }

        private static TrialReport Feed(TrainingTrial t, Drill drill, bool easy, bool click,
            float trim = 0, bool adjustAfterClick = false, float force = 0,
            int? pressLead = null, bool runForward = false)
        {
            t.Begin(drill, easy, 1.4f);
            int side = drill == Drill.Left ? -1 : drill == Drill.Right ? 1 : 0;
            int at = Mathf.RoundToInt((1.4f + t.Report.predictedTime) / TrainingTrial.Dt);
            int press = at - (pressLead ?? (easy ? 38 : 20));
            int shift = press + (adjustAfterClick ? 7 : -7);
            for (int i = 0; i < 780 && !t.Ball.Landed; i++)
            {
                // The default profile travels about 2.44 m after 98 ticks of W and braking.
                // Never teleport to the target or modify the feed to force a reception.
                t.Tick(new MotionInput {
                    Move = runForward && i < 98 ? Vector2.up : i < 59 ? Vector2.right * side : Vector2.zero,
                    Pass = click && i == press,
                    Mouse = i == shift ? new Vector2(trim, force) : Vector2.zero
                });
            }
            var r = t.Report;
            if (click && !pressLead.HasValue && (drill != Drill.Short || runForward))
                Require(r.contacted && r.passed && r.presses == 1 && r.landed &&
                        r.passApex > TrainingTrial.PassPlane && r.measuredAtSetter &&
                        Mathf.Abs(r.playerAtTouch.x - side * 1.65f) < 0.10f, "receive", r);
            return r;
        }

        private static void Require(bool ok, string check, TrialReport r)
        {
            if (!ok) throw new InvalidOperationException(
                $"Training {check} {r.drill}/{r.mode} result={r.result} part={r.bodyPart} " +
                $"click={r.clickTime:F3} contact={r.contactTime:F3} gap={r.closestArmGap:F4} " +
                $"feet={r.playerAtTouch} apex={r.passApex:F3} crossing={r.setterCrossing} " +
                $"trim={r.mouseAdjustment} landed={r.landed} landing={r.landingCenter}");
        }

        private static void CheckMovement(TrainingTrial t, AthleteProfile profile)
        {
            var p = t.Player;
            void Check(bool ok, string label)
            {
                if (!ok) throw new InvalidOperationException(
                    $"Movement {label} t={t.Clock:F3} feet={p.Feet} velocity={p.Velocity} " +
                    $"hold={p.LastCharge:F3} rise={p.LastRise:F3} jumps={p.Jumps} grounded={p.Grounded}");
            }
            t.Begin(Drill.Front, false, 10f);
            for (int i = 0; i < 60; i++) t.Tick(new MotionInput { Move = Vector2.up });
            Check(p.Feet.z > PlayerMotor.Start.z + 0.5f && p.Speed > 0, "run");
            for (int i = 0; i < 60; i++) t.Tick(default);
            Check(p.Speed < 0.001f, "brake");

            // Reproduce a sprint and weight transfer without needing a ball.
            t.Begin(Drill.Front,false,10f);
            p.Feet = new Vector3(0,0,-13);
            var chest = t.Body.Root.Find("Raglan jersey");
            float steps = 0;
            for (int i=0; i<168; i++)
            {
                float previous = p.Stride;
                t.Tick(new MotionInput { Move=Vector2.up, Sprint=true });
                if (i>=108) steps += Mathf.Repeat(p.Stride-previous,Mathf.PI*2)/Mathf.PI;
            }
            float tilt = chest.up.z;
            Check(steps>1.8f && steps<2.4f && tilt>.32f,"sprint pace and lean");
            for (int i=0; i<30; i++) t.Tick(default);
            Check(chest.up.z<tilt-.15f && p.Drive.z<-.45f && p.Speed>0,"braking weight transfer");
            for (int i=0; i<135; i++) t.Tick(default);
            Check(p.Drive.magnitude<.01f && p.Speed<.001f,"braking recovery");

            void Jump(int chargeTicks, bool sprint, float expected, int extension)
            {
                t.Begin(Drill.Front, false, 10f);
                var run = new MotionInput { Move = sprint ? Vector2.up : Vector2.zero, Sprint = sprint };
                if (sprint)
                {
                    p.Feet = new Vector3(0, 0, -11);
                    for (int i = 0; i < 72; i++) t.Tick(run);
                }
                for (int i = 0; i < chargeTicks; i++)
                {
                    run.JumpDown = i == 0;
                    t.Tick(run);
                    Check(p.Grounded && p.Jumps == 0, "early takeoff");
                }
                run.JumpDown = false;
                run.JumpUp = true;
                t.Tick(run);
                Check(p.Pushing && p.Grounded && p.Jumps==0 && p.Velocity.y==0, "extension from support");
                run.JumpUp = false;
                int supporting=0;
                while (p.Pushing && supporting++<20)
                {
                    Check(p.Grounded && p.Feet.y==0,"no lift until toe-off");
                    t.Tick(run);
                }
                Check(supporting==extension,$"takeoff duration {supporting}/{extension}");
                Check(!p.Grounded && p.Jumps == 1 && p.Velocity.y > 0, "release");
                float carry = p.Velocity.z, peak = p.Feet.y;
                Check(!sprint || carry > 0, "approach carry");
                for (int i = 0; i < 180 && !p.Grounded; i++)
                {
                    t.Tick(new MotionInput { Move = Vector2.down });
                    peak = Mathf.Max(peak, p.Feet.y);
                    Check(Mathf.Abs(p.Velocity.z - carry) < 0.001f, "airborne steering");
                }
                Check(p.Grounded && Mathf.Abs(peak - expected) < 0.005f,
                    $"jump height actual={peak:F4} expected={expected:F4}");
            }
            Jump(1, false, profile.standingRise,17);
            Jump(5, false, profile.standingRise,17);
            Jump(9, false, profile.standingRise,18);
            Jump(42, false, profile.standingRise,19);
            Jump(42, true, profile.runningRise,16);

            // A movement comment can arrive well after the ball replay ends.
            t.Begin(Drill.Front,false,0);
            for(int i=0;i<600;i++) t.Tick(default);
            for(int i=0;i<960;i++)
                t.Tick(new MotionInput { Move=i%240<120 ? Vector2.right : Vector2.left });
            for(int i=0;i<240;i++) t.Tick(default);
            string snapshot=t.Snapshot("side",false);
            var recent=JsonUtility.FromJson<TrialReport>(snapshot).afterPlay;
            int bytes = System.Text.Encoding.UTF8.GetByteCount(snapshot);
            Debug.Log($"Late footwork window {recent.Length} samples, {bytes} bytes");
            Check(recent.Length==360 && recent[359].clock>recent[0].clock+5.9f &&
                recent[359].velocity.magnitude<.001f &&
                recent[359].centreMm.y>700 && recent[359].leftFootQ.w!=0 &&
                bytes<700000, "late footwork window");
            t.Begin(Drill.Front,false,0);
            Check(string.IsNullOrEmpty(t.SnapshotData("side",false).action) &&
                !t.Snapshot("side",false).Contains("\"leftShoe\""), "late footwork reset");
        }
    }
}
