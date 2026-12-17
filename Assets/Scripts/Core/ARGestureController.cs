using System;
using UnityEngine;

namespace ARGlobe
{
    /// <summary>Phân biệt chạm, kéo xoay và chụm để zoom bằng Input Manager.</summary>
    public class ARGestureController : MonoBehaviour
    {
        public enum RotationMode { Turntable, Trackball }

        [Header("Tốc độ tương tác")]
        [Tooltip("Góc xoay theo độ trên mỗi pixel kéo.")]
        public float rotationSpeed = 0.5f;
        public float zoomSpeed = 0.005f;
        public float minScale = 0.5f;
        public float maxScale = 4f;

        [Header("Kiểu xoay")]
        public RotationMode rotationMode = RotationMode.Turntable;
        [Tooltip("Ở chế độ Turntable, giới hạn độ nghiêng của trục Bắc–Nam so với màn hình. Chọn 90° để nhìn thẳng vào cực.")]
        [Range(10f, 90f)] public float maxTiltDeg = 90f;
        [Tooltip("Camera làm hệ quy chiếu khi xoay. Để trống để dùng Camera.main.")]
        public Camera viewCamera;

        [Header("Chạm và kéo")]
        [Tooltip("Khoảng di chuyển để bắt đầu kéo, tính bằng mm trên màn hình.")]
        public float tapSlopMm = 3f;
        [Tooltip("Ngưỡng dự phòng theo pixel khi thiết bị không cung cấp Screen.dpi.")]
        public float tapMaxMovePx = 20f;
        [Tooltip("Thời gian chạm tối đa tính bằng giây.")]
        public float tapMaxDuration = 0.35f;

        [Tooltip("Chỉ bắt đầu kéo nếu ngón tay chạm vào quả cầu.")]
        public bool requireStartOnGlobe = false;

        public event Action<Vector2> Tapped;
        internal event Action Manipulating;

        GlobeView _view;
        int _fingerId = -1;
        Vector2 _startPos;
        Vector2 _lastPos;
        float _startTime;
        bool _dragging;
        float _prevPinchDist;
        bool _pinching;

        Camera ViewCamera => viewCamera != null ? viewCamera : Camera.main;

        float TapSlopPx
        {
            get
            {
                float dpi = Screen.dpi;
                if (dpi > 1f && tapSlopMm > 0f) return Mathf.Max(8f, dpi / 25.4f * tapSlopMm);
                return tapMaxMovePx;
            }
        }

        void Awake()
        {
            _view = GetComponent<GlobeView>();
        }

        void ResetGesture()
        {
            _fingerId = -1;
            _pinching = false;
        }

        void OnDisable() => ResetGesture();
        void OnApplicationPause(bool paused)
        {
            if (paused) ResetGesture();
        }

        void Update()
        {
            if (_view != null && !_view.CanInteract)
            {
                ResetGesture();
                return;
            }

            switch (Input.touchCount)
            {
                case 1:
                    UpdateSingleTouch(Input.GetTouch(0));
                    break;
                case 2:
                    UpdatePinch(Input.GetTouch(0), Input.GetTouch(1));
                    break;
                default:
                    ResetGesture();
                    break;
            }
        }

        void UpdateSingleTouch(Touch touch)
        {
            _pinching = false;
            if (touch.phase == TouchPhase.Began)
            {
                _fingerId = -1;
                if (IsPointerOverUI(touch.fingerId) || (requireStartOnGlobe && !IsPointerOverGlobe(touch.position)))
                    return;

                _fingerId = touch.fingerId;
                _startPos = _lastPos = touch.position;
                _startTime = Time.unscaledTime;
                _dragging = false;
                return;
            }

            // Sau khi mất dấu hoặc chụm, phải nhấc tay và chạm lại.
            if (_fingerId != touch.fingerId) return;
            // Với cú vuốt nhanh, vị trí có thể chỉ vượt ngưỡng ở mẫu cuối.
            if (!_dragging && (touch.position - _startPos).magnitude >= TapSlopPx)
                _dragging = true;
            if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
            {
                _fingerId = -1;
                if (touch.phase == TouchPhase.Ended && !_dragging && Time.unscaledTime - _startTime < tapMaxDuration)
                    Tapped?.Invoke(touch.position);
                return;
            }

            Vector2 delta = touch.position - _lastPos;
            _lastPos = touch.position;
            if (_dragging && delta.sqrMagnitude > 0f)
                ApplyRotation(delta.x * rotationSpeed, delta.y * rotationSpeed);
        }

        void UpdatePinch(Touch first, Touch second)
        {
            _fingerId = -1;
            if (first.phase == TouchPhase.Began || second.phase == TouchPhase.Began)
            {
                _pinching = !IsPointerOverUI(first.fingerId) && !IsPointerOverUI(second.fingerId);
                _prevPinchDist = Vector2.Distance(first.position, second.position);
            }
            else if (_pinching && (first.phase == TouchPhase.Moved || second.phase == TouchPhase.Moved))
            {
                float distance = Vector2.Distance(first.position, second.position);
                ApplyZoom((distance - _prevPinchDist) * zoomSpeed);
                _prevPinchDist = distance;
            }

            if (first.phase == TouchPhase.Ended || first.phase == TouchPhase.Canceled ||
                second.phase == TouchPhase.Ended || second.phase == TouchPhase.Canceled)
                _pinching = false;
        }

        void ApplyRotation(float yawDeg, float pitchDeg)
        {
            var cam = ViewCamera;
            if (cam == null) return;
            Manipulating?.Invoke();
            Vector3 camUp = cam.transform.up;
            Vector3 camRight = cam.transform.right;

            if (rotationMode == RotationMode.Trackball)
            {
                transform.Rotate(camUp, -yawDeg, Space.World);
                transform.Rotate(camRight, pitchDeg, Space.World);
                return;
            }

            // Kéo ngang xoay quanh trục Bắc–Nam của quả cầu.
            Vector3 pole = transform.up;
            float sign = Vector3.Dot(pole, camUp) >= 0f ? 1f : -1f;
            transform.Rotate(pole, -yawDeg * sign, Space.World);

            // Kéo dọc thay đổi độ nghiêng quanh trục ngang của màn hình.
            Vector3 poleOnPlane = Vector3.ProjectOnPlane(transform.up, camRight);
            if (poleOnPlane.sqrMagnitude > 1e-6f)
            {
                float tilt = Vector3.SignedAngle(camUp, poleOnPlane, camRight);
                float target = Mathf.Clamp(tilt + pitchDeg, -maxTiltDeg, maxTiltDeg);
                pitchDeg = target - tilt;
            }
            if (Mathf.Abs(pitchDeg) > 1e-4f)
                transform.Rotate(camRight, pitchDeg, Space.World);
        }

        void ApplyZoom(float amount)
        {
            if (Mathf.Approximately(amount, 0f)) return;
            Manipulating?.Invoke();
            var cam = ViewCamera;
            float limit = cam != null && _view != null && _view.globe != null
                ? _view.LimitZoomBeforeNearClip(cam, maxScale)
                : maxScale;
            float s = Mathf.Clamp(transform.localScale.x + amount, Mathf.Min(minScale, limit), limit);
            transform.localScale = Vector3.one * s;
        }

        static bool IsPointerOverUI(int fingerId)
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            return es != null && es.IsPointerOverGameObject(fingerId);
        }

        bool IsPointerOverGlobe(Vector2 screenPos)
        {
            var cam = ViewCamera;
            if (cam == null) return false;
            Ray ray = cam.ScreenPointToRay(screenPos);
            return Physics.Raycast(ray, out var hit) && (hit.transform == transform || hit.transform.IsChildOf(transform));
        }
    }
}
