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

        internal Camera ViewCamera => arCamera != null ? arCamera : Camera.main;

        GlobePose? _overview;
        GlobePose? _returnTarget;

        readonly struct GlobePose
        {
            public readonly Vector3 position;
            public readonly Quaternion rotation;
            public readonly float zoom;

            public GlobePose(Vector3 position, Quaternion rotation, float zoom)
            {
                this.position = position;
                this.rotation = rotation;
                this.zoom = zoom;
            }
        }

        internal void FocusSelection(Vector3 direction, IReadOnlyList<Vector3> footprint,
            Vector3 tappedDirection, Rect available, float zoomLimit, bool country)
        {
            var cam = ViewCamera;
            if (cam == null || globeRoot == null || view == null || !view.CanInteract || direction == Vector3.zero) return;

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

            float depth = cam.WorldToScreenPoint(globe.position).z;
            if (depth <= cam.nearClipPlane) return;
            Vector3 center = cam.ScreenToWorldPoint(new Vector3(frame.center.x, frame.center.y, depth));
            Quaternion globeRotation = FacingRotation(cam, globe, direction, center);
            float radius = view.RadiusAtUnitScale;
            if (radius <= 0f) return;

            if (country) zoomLimit = Mathf.Min(zoomLimit, CountryZoomLimit);
            float scale = FitScale(cam, frame, center, globeRotation, radius,
                country ? CountryContextAngle : MinimumFocusAngle,
                direction, footprint, tappedDirection, view.LimitZoomBeforeNearClip(cam, zoomLimit));
            if (scale <= 0f) return;

            Transform anchor = globeRoot.parent;
            Vector3 rootPosition = center - (globe.position - globeRoot.position);
            var pose = new GlobePose(anchor != null ? anchor.InverseTransformPoint(rootPosition) : rootPosition,
                Quaternion.Inverse(globeRoot.rotation) * globeRotation, scale);
            _overview ??= _returnTarget ?? ReadPose();
            MoveTo(pose, FocusDuration, returning: false);
        }

        static float FitScale(Camera cam, Rect frame, Vector3 center, Quaternion rotation,
            float radius, float contextAngle, Vector3 direction, IReadOnlyList<Vector3> footprint, Vector3 tappedDirection,
            float zoomLimit)
        {
            var bottomLeft = cam.ScreenPointToRay(frame.min);
            var bottomRight = cam.ScreenPointToRay(new Vector2(frame.xMax, frame.yMin));
            var topRight = cam.ScreenPointToRay(frame.max);
            var topLeft = cam.ScreenPointToRay(new Vector2(frame.xMin, frame.yMax));
            var sides = new[]
            {
                Side(bottomLeft, bottomRight), Side(bottomRight, topRight),
                Side(topRight, topLeft), Side(topLeft, bottomLeft)
            };
            float scale = zoomLimit;
            float leastFacing = 1f;

            void FitPoint(Vector3 point)
            {
                Vector3 offset = rotation * point * radius;
                foreach (var side in sides)
                {
                    float outward = -Vector3.Dot(side.normal, offset);
                    if (outward > 0f)
                        scale = Mathf.Min(scale, side.GetDistanceToPoint(center) / outward);
                }
            }

            for (int i = 0; i < footprint.Count; i++)
            {
                Vector3 point = footprint[i];
                leastFacing = Mathf.Min(leastFacing, Vector3.Dot(direction, point));
                FitPoint(point);
            }

            if (tappedDirection != Vector3.zero) FitPoint(tappedDirection);

            Vector3 east = Vector3.Cross(Vector3.up, direction).normalized;
            if (east == Vector3.zero) east = Vector3.right;
            Vector3 north = Vector3.Cross(direction, east);
            float spread = Mathf.Tan(contextAngle * Mathf.Deg2Rad);
            FitPoint((direction + east * spread).normalized);
            FitPoint((direction - east * spread).normalized);
            FitPoint((direction + north * spread).normalized);
            FitPoint((direction - north * spread).normalized);

            if (!cam.orthographic)
            {
                float toCamera = Vector3.Distance(cam.transform.position, center);
                scale = Mathf.Min(scale, 0.96f * Mathf.Max(0.32f, leastFacing) * toCamera / radius);
            }
            return scale;
        }

        static Plane Side(Ray from, Ray to) =>
            new Plane(from.origin, from.GetPoint(1f), to.GetPoint(1f));

        static Quaternion FacingRotation(Camera cam, Transform globe, Vector3 localDirection, Vector3 center)
        {
            Vector3 towardCamera = cam.orthographic ? -cam.transform.forward : (cam.transform.position - center).normalized;
            Quaternion aim = Quaternion.FromToRotation(globe.TransformDirection(localDirection), towardCamera);
            Vector3 north = Vector3.ProjectOnPlane(aim * globe.up, towardCamera);
            Vector3 screenUp = Vector3.ProjectOnPlane(cam.transform.up, towardCamera);
            if (north.sqrMagnitude > 0.000001f && screenUp.sqrMagnitude > 0.000001f)
                aim = Quaternion.AngleAxis(Vector3.SignedAngle(north, screenUp, towardCamera), towardCamera) * aim;
            return aim * globe.rotation;
        }

        GlobePose ReadPose()
        {
            var globe = view.globe.transform;
            return new GlobePose(globeRoot.localPosition, globe.localRotation, view.Zoom);
        }

        void ApplyPose(GlobePose pose)
        {
            globeRoot.localPosition = pose.position;
            view.globe.transform.localRotation = pose.rotation;
            view.Zoom = pose.zoom;
        }

        void MoveTo(GlobePose target, float duration, bool returning)
        {
            StopAllCoroutines();
            _returnTarget = null;
            if (duration <= 0f || !isActiveAndEnabled)
            {
                ApplyPose(target);
                return;
            }
            if (returning) _returnTarget = target;
            StartCoroutine(Animate(ReadPose(), target, duration, returning));
        }

        IEnumerator Animate(GlobePose from, GlobePose to, float duration, bool returning)
        {
            float elapsed = 0f;
            while (true)
            {
                yield return null;
                if (view.globe == null || (!returning && !view.CanInteract)) break;
                elapsed += Time.unscaledDeltaTime;
                if (elapsed >= duration)
                {
                    ApplyPose(to);
                    break;
                }
                float progress = elapsed / duration;
                float t = returning
                    ? progress * progress * progress * (progress * (6f * progress - 15f) + 10f)
                    : Mathf.SmoothStep(0f, 1f, progress);
                ApplyPose(new GlobePose(Vector3.Lerp(from.position, to.position, t),
                    Quaternion.Slerp(from.rotation, to.rotation, t), Mathf.Lerp(from.zoom, to.zoom, t)));
            }
            _returnTarget = null;
        }

        internal void CancelMotion()
        {
            StopAllCoroutines();
            if (_returnTarget.HasValue) ApplyPose(_returnTarget.Value);
            _returnTarget = null;
        }

        internal void RestoreOverview()
        {
            if (!_overview.HasValue) return;
            GlobePose target = _overview.Value;
            _overview = null;
            if (globeRoot == null || view == null || view.globe == null) return;
            MoveTo(target, view.IsVisible ? OverviewDuration : 0f, returning: true);
        }

        void OnDisable()
        {
            GlobePose? target = _overview ?? _returnTarget;
            _overview = null;
            StopAllCoroutines();
            _returnTarget = null;
            if (target.HasValue && globeRoot != null && view != null && view.globe != null)
                ApplyPose(target.Value);
        }
    }
}
