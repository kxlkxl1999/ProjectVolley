using System;
using UnityEngine;

namespace ProjectVolley
{
    internal sealed partial class TrainingTrial
    {
        // Exercise actual input edges. For the same starting stance, moving
        // the command one step cannot invert the order of two toe-offs.
        private static void VerifyTakeoffTiming(TrainingTrial t)
        {
            foreach (var drill in new[] { Drill.JumpSet, Drill.Block, Drill.JumpPower })
            foreach (bool easy in new[] { false, true })
            {
                int baseline=-1;
                foreach (int shift in new[] { -5, -1, 0, 1, 5, 1000 })
                {
                    bool hold=shift==1000;
                    t.Begin(drill,easy,.2f);
                    int command=-1, departure=-1;
                    float toeGap=0;
                    for (int frame=0;frame<360;frame++)
                    {
                        int left=Mathf.RoundToInt(t.Remaining/Dt);
                        MotionInput input;
                        if (t.ServeJump)
                        {
                            input=ServeExample(t);
                            input.JumpDown=!hold && t.Tracking && t.AuditServeJump(shift);
                        }
                        else input=new MotionInput {
                            JumpDown=left==84, JumpUp=!hold && left==NetRelease-shift
                        };
                        if (t.ServeJump ? input.JumpDown : input.JumpUp) command=frame;
                        t.Tick(input);
                        if (!t.Player.Grounded)
                        {
                            departure=frame;
                            break;
                        }
                        if (t.Player.Pushing) toeGap=t.Body.LowestSole();
                        if (left<=0 && hold) break;
                    }
                    if (hold)
                    {
                        if (departure!=-1) throw new InvalidOperationException("Uncommanded takeoff "+drill);
                        continue;
                    }
                    if (baseline<0) baseline=departure-shift;
                    if (command<0 || departure-command!=ExtensionTicks || departure-shift!=baseline || toeGap>.005f)
                        throw new InvalidOperationException($"Takeoff {drill} {easy} shift={shift}, " +
                            $"command={command}, departure={departure}, baseline={baseline}, toe gap={toeGap:F4}");
                }
            }
        }

        // A moving hand can do work even if a stationary wall cannot.
        // Check both a quiet touch and an impossible request with strong
        // spin. A common change of reference frame must make no difference.
        private static void VerifyStrikeLimits()
        {
            const float inertia=2f/3*VolleyBall.Radius*VolleyBall.Radius;
            foreach (var desired in new[] { Vector3.forward*8, Vector3.back*7, new Vector3(8,4,29) })
            {
                var reference=Vector3.zero;
                foreach (var shift in new[] { Vector3.zero, new Vector3(-4,2,10) })
                {
                    var report=new TrialReport {
                        surfaceVelocity=shift+Vector3.forward*5, surfaceNormal=Vector3.forward,
                        incoming=shift+Vector3.back*4, spinAtTouch=Vector3.up*5
                    };
                    var launch=desired+shift;
                    var spin=Vector3.right*(desired.y>0 ? 100 : 3);
                    LimitStroke(report,ref launch,ref spin);
                    var relative=launch-report.surfaceVelocity;
                    float energy=relative.sqrMagnitude+inertia*spin.sqrMagnitude;
                    float budget=(report.incoming-report.surfaceVelocity).sqrMagnitude+inertia*25;
                    if (shift==Vector3.zero) reference=launch;
                    if (energy>budget+.001f || relative.z<-.0001f ||
                        (reference+shift-launch).magnitude>.0001f ||
                        desired.z==8 && (desired+shift-launch).sqrMagnitude>1e-8f)
                        throw new InvalidOperationException($"Strike limit {desired} {launch} {energy}/{budget}");
                }
            }
        }
    }

    public sealed partial class AthleteView
    {
        internal float LowestSole()
        {
            float result=float.PositiveInfinity;
            for (int i=0;i<2;i++)
            {
                var shoe=limbs[i].shoe;
                result=Mathf.Min(result,shoe.position.y-SoleHeight(i,shoe.localRotation));
            }
            return result;
        }
    }
}
