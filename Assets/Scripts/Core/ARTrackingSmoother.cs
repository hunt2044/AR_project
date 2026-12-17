using UnityEngine;
using Vuforia;

namespace ARGlobe
{
    // Apply the settled pose before the HUD projects the city labels in LateUpdate.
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

        Vector3 _offsetPosition;
        Quaternion _offsetRotation;
        ObserverBehaviour _observer;
        Transform _filterSpace;
        Pose _filteredPose;
        bool _initialized;

        void Awake()
        {
            if (trackingTarget == null)
                trackingTarget = transform.parent;

            if (trackingTarget == null ||
                trackingTarget == transform ||
                trackingTarget.IsChildOf(transform))
            {
                Debug.LogError(
                    "ARTrackingSmoother: gán ImageTarget làm trackingTarget.",
                    this
                );

                enabled = false;
                return;
            }

            _offsetPosition = trackingTarget.InverseTransformPoint(transform.position);
            _offsetRotation = Quaternion.Inverse(trackingTarget.rotation) * transform.rotation;
            _observer = trackingTarget.GetComponent<ObserverBehaviour>();
        }

        void OnEnable() => ResetSmoothing();

        void LateUpdate()
        {
            if (trackingTarget == null) return;
            if (_observer != null && _observer.TargetStatus.Status != Status.TRACKED &&
                _observer.TargetStatus.Status != Status.EXTENDED_TRACKED)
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

            // The relative pose determines screen jitter regardless of which object Vuforia moves.
            Vector3 position = trackingTarget.TransformPoint(_offsetPosition);
            Quaternion rotation = trackingTarget.rotation * _offsetRotation;
            if (space != null)
            {
                position = space.InverseTransformPoint(position);
                rotation = Quaternion.Inverse(space.rotation) * rotation;
            }

            Pose pose = FilterPose(new Pose(position, rotation), Time.unscaledDeltaTime);
            transform.SetPositionAndRotation(space != null ? space.TransformPoint(pose.position) : pose.position,
                space != null ? space.rotation * pose.rotation : pose.rotation);
        }

        Pose FilterPose(Pose sample, float deltaTime)
        {
            if (!_initialized)
            {
                _filteredPose = sample;
                _initialized = true;
                return sample;
            }

            float distance = Vector3.Distance(_filteredPose.position, sample.position);
            float angle = Quaternion.Angle(_filteredPose.rotation, sample.rotation);
            float positionWeight = Weight(positionSharpness, distance, SmallPositionError, LargePositionError, deltaTime);
            float rotationWeight = Weight(rotationSharpness, angle, SmallAngleError, LargeAngleError, deltaTime);
            _filteredPose = new Pose(Vector3.Lerp(_filteredPose.position, sample.position, positionWeight),
                Quaternion.Slerp(_filteredPose.rotation, sample.rotation, rotationWeight));
            return _filteredPose;
        }

        static float Weight(float sharpness, float error, float smallError, float largeError, float deltaTime)
        {
            // Reject small pose changes while catching up quickly to deliberate movement.
            float motion = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(smallError, largeError, error));
            float response = Mathf.Lerp(Mathf.Max(0.1f, sharpness), Mathf.Max(sharpness, MovingSharpness), motion);
            return 1f - Mathf.Exp(-response * deltaTime);
        }

        public void ResetSmoothing() => _initialized = false;
    }
}
