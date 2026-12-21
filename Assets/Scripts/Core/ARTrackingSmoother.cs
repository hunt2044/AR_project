using UnityEngine;
using Vuforia;

namespace ARGlobe
{
    [DefaultExecutionOrder(-100)]
    public class ARTrackingSmoother : MonoBehaviour
    {
        [Header("Tracking target")]
        [Tooltip("Kéo ImageTarget vào đây.")]
        public Transform trackingTarget;
        public Camera trackingCamera;

        [Header("Độ bám tracking")]
        [Min(0.1f), Tooltip("Độ bám vị trí khi marker gần như đứng yên.")]
        public float positionSharpness = 4f;

        [Min(0.1f), Tooltip("Độ bám góc xoay khi marker gần như đứng yên.")]
        public float rotationSharpness = 4f;

        const float MovingSharpness = 32f;
        const float SmallPositionError = 0.004f;
        const float LargePositionError = 0.035f;
        const float SmallAngleError = 0.8f;
        const float LargeAngleError = 7f;

        Pose _offset;
        ObserverBehaviour _observer;
        Transform _filterSpace;
        Pose? _filteredPose;

        void Awake()
        {
            if (trackingTarget == null)
                trackingTarget = transform.parent;

            if (trackingTarget == null || trackingTarget.IsChildOf(transform))
            {
                Debug.LogError("ARTrackingSmoother cần ImageTarget làm trackingTarget.", this);
                enabled = false;
                return;
            }

            _offset = RelativeTo(trackingTarget, new Pose(transform.position, transform.rotation));
            _observer = trackingTarget.GetComponent<ObserverBehaviour>();
        }

        internal static bool IsTracked(ObserverBehaviour observer) =>
            observer == null || (observer.isActiveAndEnabled && observer.TargetStatus.Status == Status.TRACKED);

        static Pose RelativeTo(Transform space, Pose pose) =>
            new Pose(space.InverseTransformPoint(pose.position), Quaternion.Inverse(space.rotation) * pose.rotation);

        void OnEnable() => ResetSmoothing();

        void LateUpdate()
        {
            if (trackingTarget == null) return;
            if (!IsTracked(_observer))
            {
                ResetSmoothing();
                return;
            }

            var camera = trackingCamera != null ? trackingCamera : Camera.main;
            Transform space = camera != null ? camera.transform : null;
            if (space != _filterSpace)
            {
                _filterSpace = space;
                ResetSmoothing();
            }

            Pose sample = _offset.GetTransformedBy(trackingTarget);
            if (space != null) sample = RelativeTo(space, sample);
            var filtered = FilterPose(sample, Time.unscaledDeltaTime);
            _filteredPose = filtered;
            Pose world = space != null ? filtered.GetTransformedBy(space) : filtered;
            transform.SetPositionAndRotation(world.position, world.rotation);
        }

        Pose FilterPose(Pose sample, float deltaTime)
        {
            if (!_filteredPose.HasValue) return sample;
            Pose previous = _filteredPose.Value;
            float distance = Vector3.Distance(previous.position, sample.position);
            float angle = Quaternion.Angle(previous.rotation, sample.rotation);
            float positionWeight = Weight(positionSharpness, distance, SmallPositionError, LargePositionError, deltaTime);
            float rotationWeight = Weight(rotationSharpness, angle, SmallAngleError, LargeAngleError, deltaTime);
            return new Pose(Vector3.Lerp(previous.position, sample.position, positionWeight),
                Quaternion.Slerp(previous.rotation, sample.rotation, rotationWeight));
        }

        static float Weight(float sharpness, float error, float smallError, float largeError, float deltaTime)
        {
            float motion = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(smallError, largeError, error));
            float response = Mathf.Lerp(Mathf.Max(0.1f, sharpness), Mathf.Max(sharpness, MovingSharpness), motion);
            return 1f - Mathf.Exp(-response * deltaTime);
        }

        public void ResetSmoothing() => _filteredPose = null;
    }
}
