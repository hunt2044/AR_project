using UnityEngine;

namespace ARGlobe
{
    /// <summary>Cập nhật chú giải đô thị theo châu lục hướng về camera.</summary>
    [RequireComponent(typeof(LayerManager))]
    public class RegionFacingTracker : MonoBehaviour
    {
        [Tooltip("Khoảng cách giữa các lần cập nhật (giây).")]
        public float interval = 0.2f;
        [Tooltip("Tích vô hướng tối thiểu để coi là đang hướng về camera.")]
        [Range(0f, 1f)] public float minFacing = 0.25f;

        LayerManager _layerManager;
        Camera _cam;
        float _remaining;

        void Awake()
        {
            _layerManager = GetComponent<LayerManager>();
        }

        void Update()
        {
            if (_layerManager == null) return;
            if (_layerManager.CurrentViewId != "L3")
            {
                _remaining = 0f; // Cập nhật ngay khi quay lại L3.
                return;
            }

            _remaining -= Time.unscaledDeltaTime;
            if (_remaining > 0f) return;
            _remaining = interval;

            var view = _layerManager.view;
            if (_cam == null) _cam = Camera.main;
            Region region = view != null && view.CanInteract && _cam != null
                ? view.FacingRegion(_cam, _layerManager.ActiveRegions, minFacing)
                : null;
            _layerManager.SetLegendRegion(region?.id ?? "");
        }
    }
}
