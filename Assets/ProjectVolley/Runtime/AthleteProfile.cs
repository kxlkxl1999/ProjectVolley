using UnityEngine;

namespace ProjectVolley
{
    /// <summary>Shared calibration profile for all athletes, in metres and seconds.</summary>
    [CreateAssetMenu(menuName = "Project Volley/Athlete profile")]
    public sealed class AthleteProfile : ScriptableObject
    {
        [Header("身体尺寸（米）")]
        [Min(0.1f)] public float height = 1.82f;
        [Min(0.1f)] public float armSpan = 1.86f;
        [Min(0.1f)] public float standingReach = 2.36f;

        [Header("垂直抬升（米）")]
        [Min(0)] public float quickRise = 0.29f;
        [Min(0)] public float standingRise = 0.58f;
        [Min(0)] public float runningRise = 0.84f;
        [Header("空格按住时长（秒）")]
        [Min(0)] public float tapSeconds = 0.07f;
        [Min(0.01f)] public float fullSeconds = 0.147f;

        [Header("移动上限（米每秒）")]
        [Min(0)] public float forwardSpeed = 3.2f;
        [Min(0)] public float sprintSpeed = 6.8f;
        [Min(0)] public float lateralSpeed = 4.5f;
        [Min(0)] public float backwardSpeed = 3.6f;

        [Header("加速与制动（米每二次方秒）")]
        [Min(0)] public float acceleration = 8f;
        [Min(0)] public float braking = 11f;

        public float JumpRise(float holdSeconds, float approachQuality)
        {
            return CalibrationMath.JumpHeight(holdSeconds, approachQuality, tapSeconds,
                fullSeconds, quickRise, standingRise, runningRise);
        }

        private void OnValidate()
        {
            fullSeconds = Mathf.Max(fullSeconds, tapSeconds + 0.01f);
            standingRise = Mathf.Max(quickRise, standingRise);
            runningRise = Mathf.Max(standingRise, runningRise);
            sprintSpeed = Mathf.Max(forwardSpeed, sprintSpeed);
        }
    }
}
