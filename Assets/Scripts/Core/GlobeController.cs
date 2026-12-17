using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    public class GlobeController : MonoBehaviour
    {
        public Transform globeRoot;
        public GlobeView view;
        public Camera arCamera;

        const float FocusDuration = 0.32f;
        const float OverviewDuration = 0.6f;
        const float ScreenMargin = 0.05f;
        const float MinimumFocusAngle = 10f;
        const float CountryZoomLimit = 2f;
        const float CountryContextAngle = 20f;

        Coroutine _running;
        GlobePose? _overview;
        GlobePose? _returnTarget;

        readonly struct GlobePose
        {
            public readonly Vector3 position;
            public readonly Quaternion rotation;
            public readonly Vector3 scale;

            public GlobePose(Vector3 position, Quaternion rotation, Vector3 scale)
            {
                this.position = position;
                this.rotation = rotation;
                this.scale = scale;
            }
        }

        internal void FocusSelection(Vector3 direction, IReadOnlyList<Vector3> footprint,
            Vector3 tappedDirection, Rect available, float zoomLimit, bool country)
        {
            var cam = arCamera != null ? arCamera : Camera.main;
            if (cam == null || globeRoot == null || view == null || view.globe == null ||
                !view.CanInteract || direction == Vector3.zero) return;

            Transform globe = view.globe.transform;
            Rect viewport = cam.pixelRect;
            Rect frame = Rect.MinMaxRect(Mathf.Max(viewport.xMin, available.xMin),
                Mathf.Max(viewport.yMin, available.yMin), Mathf.Min(viewport.xMax, available.xMax),
                Mathf.Min(viewport.yMax, available.yMax));
            if (frame.width <= 0f || frame.height <= 0f) return;

            float margin = Mathf.Min(viewport.width, viewport.height) * ScreenMargin;
            margin = Mathf.Min(margin, Mathf.Min(frame.width, frame.height) * 0.2f);
            frame = Rect.MinMaxRect(frame.xMin + margin, frame.yMin + margin,
                frame.xMax - margin, frame.yMax - margin);

            // Giữ độ sâu của marker, chỉ dời tâm quả cầu trong mặt phẳng màn hình.
            float depth = cam.WorldToScreenPoint(globe.position).z;
            if (depth <= cam.nearClipPlane) return;
            Vector3 center = cam.ScreenToWorldPoint(new Vector3(frame.center.x, frame.center.y, depth));
            Vector3 towardCamera = TowardCamera(cam, center);
            Quaternion aim = FacingDelta(cam, globe, direction, towardCamera);
            Quaternion globeRotation = aim * globe.rotation;
            float radius = view.RadiusAtUnitScale;
            if (radius <= 0f) return;

            // Chỉ giới hạn khi tự căn quốc gia. Zoom tay vẫn dùng giới hạn của cử chỉ.
            if (country) zoomLimit = Mathf.Min(zoomLimit, CountryZoomLimit);
            float scale = FitScale(cam, frame, center, globeRotation, radius,
                country ? CountryContextAngle : MinimumFocusAngle,
                direction, footprint, tappedDirection, view.LimitZoomBeforeNearClip(cam, zoomLimit));
            if (scale <= 0f) return;

            Transform anchor = globeRoot.parent;
            Vector3 rootPosition = center - aim * (globe.position - globeRoot.position);
            var pose = new GlobePose(anchor != null ? anchor.InverseTransformPoint(rootPosition) : rootPosition,
                LocalRotation(aim * globeRoot.rotation), Vector3.one * scale);
            _overview ??= _returnTarget ?? ReadPose();
            MoveTo(pose, FocusDuration, returning: false);
        }

        static float FitScale(Camera cam, Rect frame, Vector3 center, Quaternion rotation,
            float radius, float contextAngle, Vector3 direction, IReadOnlyList<Vector3> footprint, Vector3 tappedDirection,
            float zoomLimit)
        {
            Rect viewport = cam.pixelRect;
            // Khoảng cách có dấu tới bốn mép, trong tọa độ clip đồng nhất.
            Vector4 edges = new Vector4(
                1f - 2f * (frame.xMin - viewport.xMin) / viewport.width,
                2f * (frame.xMax - viewport.xMin) / viewport.width - 1f,
                1f - 2f * (frame.yMin - viewport.yMin) / viewport.height,
                2f * (frame.yMax - viewport.yMin) / viewport.height - 1f);
            Matrix4x4 projection = cam.projectionMatrix * cam.worldToCameraMatrix;
            Vector4 centerEdges = EdgeDistances(projection * new Vector4(center.x, center.y, center.z, 1f), edges);
            Matrix4x4 projectOffset = projection * Matrix4x4.TRS(Vector3.zero, rotation, Vector3.one * radius);
            float scale = zoomLimit;
            float leastFacing = 1f;

            for (int i = 0; i < footprint.Count; i++)
            {
                Vector3 point = footprint[i];
                leastFacing = Mathf.Min(leastFacing, Vector3.Dot(direction, point));
                scale = FitPoint(scale, point, projectOffset, edges, centerEdges);
            }

            if (tappedDirection != Vector3.zero)
                scale = FitPoint(scale, tappedDirection, projectOffset, edges, centerEdges);

            // Với điểm đô thị hoặc quốc gia rất nhỏ, giữ lại một phần bản đồ xung quanh.
            Vector3 east = Vector3.Cross(Vector3.up, direction).normalized;
            if (east == Vector3.zero) east = Vector3.right;
            Vector3 north = Vector3.Cross(direction, east);
            float spread = Mathf.Tan(contextAngle * Mathf.Deg2Rad);
            scale = FitPoint(scale, (direction + east * spread).normalized, projectOffset, edges, centerEdges);
            scale = FitPoint(scale, (direction - east * spread).normalized, projectOffset, edges, centerEdges);
            scale = FitPoint(scale, (direction + north * spread).normalized, projectOffset, edges, centerEdges);
            scale = FitPoint(scale, (direction - north * spread).normalized, projectOffset, edges, centerEdges);

            // Hạn chế các mảng đất lớn bị cuộn ra sau chân trời khi camera ở gần.
            if (!cam.orthographic)
            {
                float toCamera = Vector3.Distance(cam.transform.position, center);
                scale = Mathf.Min(scale, 0.96f * Mathf.Max(0.32f, leastFacing) * toCamera / radius);
            }
            return scale;
        }

        static float FitPoint(float scale, Vector3 point, Matrix4x4 projection, Vector4 edges, Vector4 center)
        {
            Vector4 delta = EdgeDistances(projection * new Vector4(point.x, point.y, point.z, 0f), edges);
            for (int i = 0; i < 4; i++)
                if (delta[i] < 0f) scale = Mathf.Min(scale, center[i] / -delta[i]);
            return scale;
        }

        static Vector4 EdgeDistances(Vector4 clip, Vector4 edges)
        {
            return new Vector4(clip.x + edges.x * clip.w, edges.y * clip.w - clip.x,
                clip.y + edges.z * clip.w, edges.w * clip.w - clip.y);
        }

        static Vector3 TowardCamera(Camera cam, Vector3 center)
        {
            return cam.orthographic ? -cam.transform.forward : (cam.transform.position - center).normalized;
        }

        static Quaternion FacingDelta(Camera cam, Transform globe, Vector3 localDirection, Vector3 towardCamera)
        {
            Quaternion aim = Quaternion.FromToRotation(globe.TransformDirection(localDirection), towardCamera);
            Vector3 north = Vector3.ProjectOnPlane(aim * globe.up, towardCamera);
            Vector3 screenUp = Vector3.ProjectOnPlane(cam.transform.up, towardCamera);
            if (north.sqrMagnitude > 0.000001f && screenUp.sqrMagnitude > 0.000001f)
                aim = Quaternion.AngleAxis(Vector3.SignedAngle(north, screenUp, towardCamera), towardCamera) * aim;
            return aim;
        }

        Quaternion LocalRotation(Quaternion worldRotation)
        {
            return globeRoot.parent != null
                ? Quaternion.Inverse(globeRoot.parent.rotation) * worldRotation
                : worldRotation;
        }

        GlobePose ReadPose()
        {
            return new GlobePose(globeRoot.localPosition, globeRoot.localRotation, view.globe.transform.localScale);
        }

        void ApplyPose(GlobePose pose)
        {
            globeRoot.SetLocalPositionAndRotation(pose.position, pose.rotation);
            view.globe.transform.localScale = pose.scale;
        }

        void MoveTo(GlobePose target, float duration, bool returning)
        {
            CancelMotion();
            if (duration <= 0f)
                ApplyPose(target);
            else if (isActiveAndEnabled)
            {
                if (returning) _returnTarget = target;
                _running = StartCoroutine(Animate(ReadPose(), target, duration, returning));
            }
        }

        IEnumerator Animate(GlobePose from, GlobePose to, float duration, bool returning)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                yield return null;
                if (view.globe == null || (!returning && !view.CanInteract)) break;
                elapsed += Time.unscaledDeltaTime;
                float progress = Mathf.Clamp01(elapsed / duration);
                // The return starts and finishes with zero velocity and acceleration.
                float t = returning
                    ? progress * progress * progress * (progress * (6f * progress - 15f) + 10f)
                    : Mathf.SmoothStep(0f, 1f, progress);
                ApplyPose(new GlobePose(Vector3.Lerp(from.position, to.position, t),
                    Quaternion.Slerp(from.rotation, to.rotation, t), Vector3.Lerp(from.scale, to.scale, t)));
            }
            _running = null;
            _returnTarget = null;
        }

        internal void CancelMotion()
        {
            if (_running != null) StopCoroutine(_running);
            _running = null;
            _returnTarget = null;
        }

        internal void RestoreOverview()
        {
            if (!_overview.HasValue) return;
            GlobePose target = _overview.Value;
            _overview = null;
            if (globeRoot == null || view == null || view.globe == null) return;
            bool visible = view.globe.enabled && view.globe.gameObject.activeInHierarchy;
            MoveTo(target, visible ? OverviewDuration : 0f, returning: true);
        }

        void OnDisable()
        {
            GlobePose? target = _overview ?? _returnTarget;
            _overview = null;
            CancelMotion();
            if (target.HasValue && globeRoot != null && view != null && view.globe != null)
                ApplyPose(target.Value);
        }
    }
}
