using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    [DefaultExecutionOrder(-50)]
    public class GlobeView : MonoBehaviour
    {
        public Renderer globe;
        [Tooltip("Bán kính cục bộ của mesh Sphere mặc định là 0,5.")]
        public float radius = 0.5f;
        [Tooltip("Bù kinh độ nếu bản đồ bị lệch. Để 0 cho bản đồ gốc.")]
        public float lonOffsetDeg = 0f;
        [SerializeField] MeshRenderer shadowReceiver;
        const float MarkerShadowDistance = 3f;
        static readonly int PaletteId = Shader.PropertyToID("_Palette");
        static readonly int HighlightId = Shader.PropertyToID("_Highlight");
        static readonly int ContinentsId = Shader.PropertyToID("_ContinentsOn");

        Texture2D _palette;
        readonly Color32[] _colors = new Color32[256];
        Material _mat;

        Mesh _cachedMesh;
        Vector3[] _vertices;
        Vector2[] _uvs;
        int[] _triangles;
        Vector3 _primeMeridian;
        Vector3 _eastMeridian;
        Vuforia.ObserverBehaviour _observer;
        ARGestureController _gestures;
        float _previousShadowDistance;
        bool _enabledSoftShadows;
        bool _shadowActive;

        internal bool IsVisible => globe != null && globe.enabled && globe.gameObject.activeInHierarchy;
        internal bool CanInteract => IsVisible && ARTrackingSmoother.IsTracked(_observer);

        void Awake()
        {
            if (globe == null) globe = GetComponent<Renderer>();
            if (globe == null)
                throw new InvalidOperationException("GlobeView: assign the Sphere Renderer.");

            _observer = GetComponentInParent<Vuforia.ObserverBehaviour>();
            _gestures = GetComponent<ARGestureController>();
            _mat = globe.material;
            _palette = new Texture2D(256, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            _mat.SetTexture(PaletteId, _palette);
            Apply();
            SetHighlight(-1);
            if (shadowReceiver != null) shadowReceiver.enabled = false;
        }

        void SetShadowVisible(bool active)
        {
            if (shadowReceiver != null) shadowReceiver.enabled = active;
            else active = false;
            if (_shadowActive == active) return;
            _shadowActive = active;
            if (active)
            {
                if (QualitySettings.shadowDistance > MarkerShadowDistance)
                {
                    _previousShadowDistance = QualitySettings.shadowDistance;
                    QualitySettings.shadowDistance = MarkerShadowDistance;
                }
                if (QualitySettings.shadows == ShadowQuality.HardOnly &&
                    RenderSettings.sun != null && RenderSettings.sun.shadows == LightShadows.Soft)
                {
                    _enabledSoftShadows = true;
                    QualitySettings.shadows = ShadowQuality.All;
                }
                return;
            }
            if (_previousShadowDistance > 0f && QualitySettings.shadowDistance == MarkerShadowDistance)
                QualitySettings.shadowDistance = _previousShadowDistance;
            if (_enabledSoftShadows && QualitySettings.shadows == ShadowQuality.All)
                QualitySettings.shadows = ShadowQuality.HardOnly;
            _previousShadowDistance = 0f;
            _enabledSoftShadows = false;
        }

        void OnDisable() => SetShadowVisible(false);

        public void ClearPalette() => Array.Clear(_colors, 0, _colors.Length);

        public void SetMapColor(int id, Color color)
        {
            if (id <= 0 || id >= _colors.Length) return;
            color.a = 1f;
            _colors[id] = color;
        }

        public void Apply()
        {
            _palette.SetPixels32(_colors);
            _palette.Apply(false);
        }

        public void SetHighlight(int countryId)
        {
            _mat.SetFloat(HighlightId, countryId);
        }

        public void ShowContinents(bool on)
        {
            _mat.SetFloat(ContinentsId, on ? 1f : 0f);
        }

        internal float RadiusAtUnitScale
        {
            get
            {
                Transform parent = globe.transform.parent;
                return radius * (parent != null ? Mathf.Abs(parent.lossyScale.x) : 1f);
            }
        }

        void LateUpdate()
        {
            bool visible = CanInteract;
            Camera camera = _gestures != null ? _gestures.ViewCamera : Camera.main;
            if (visible && _gestures != null && camera != null) ClampZoom(camera);
            SetShadowVisible(visible && camera != null);
        }

        void ClampZoom(Camera camera)
        {
            float limit = LimitZoomBeforeNearClip(camera, _gestures.maxScale);
            if (limit > 0f && globe.transform.localScale.x > limit)
                globe.transform.localScale = Vector3.one * limit;
        }

        internal float LimitZoomBeforeNearClip(Camera camera, float maximum)
        {
            float depth = camera.WorldToScreenPoint(globe.transform.position).z - camera.nearClipPlane;
            float worldRadius = RadiusAtUnitScale;
            return depth > 0f && worldRadius > 0f
                ? Mathf.Min(maximum, 0.9f * depth / worldRadius)
                : maximum;
        }

        internal Region FacingRegion(Camera camera, HashSet<string> scope, float minFacing = float.NegativeInfinity)
        {
            Transform sphere = globe.transform;
            Vector3 toCamera = camera.transform.position - sphere.position;
            if (toCamera.sqrMagnitude < 1e-10f) return null;
            Vector3 localDirection = sphere.InverseTransformDirection(toCamera.normalized);

            Region best = null;
            float bestDot = minFacing;
            foreach (var region in DataStore.Regions)
            {
                if (scope != null && !scope.Contains(region.id)) continue;
                float dot = Vector3.Dot(RegionDirection(region), localDirection);
                if (dot <= bestDot) continue;
                bestDot = dot;
                best = region;
            }
            return best;
        }

        internal Vector3 RegionDirection(Region region)
        {
            float u = Mathf.Repeat((region.lon + lonOffsetDeg + 180f) / 360f, 1f);
            float v = (region.lat + 90f) / 180f;
            return MapDirection(u, v).normalized;
        }

        internal Vector3 MapDirection(float u, float v)
        {
            if (_primeMeridian == Vector3.zero)
            {
                _primeMeridian = LatLonToLocal(0f, -lonOffsetDeg).normalized;
                _eastMeridian = LatLonToLocal(0f, 90f - lonOffsetDeg).normalized;
            }

            float longitude = (u - 0.5f) * 2f * Mathf.PI;
            float latitude = (v - 0.5f) * Mathf.PI;
            Vector3 equator = Mathf.Cos(longitude) * _primeMeridian + Mathf.Sin(longitude) * _eastMeridian;
            return Mathf.Cos(latitude) * equator + Mathf.Sin(latitude) * Vector3.up;
        }

        void CacheMesh()
        {
            MeshFilter mf = globe.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
                throw new InvalidOperationException("GlobeView: Renderer needs a MeshFilter and Sphere mesh.");

            Mesh mesh = mf.sharedMesh;
            if (_cachedMesh == mesh && _vertices?.Length == mesh.vertexCount) return;
            if (!mesh.isReadable)
                throw new InvalidOperationException("GlobeView: mesh is not readable. Enable mesh Read/Write in model import settings.");

            _vertices = mesh.vertices;
            _uvs = mesh.uv;
            _triangles = mesh.triangles;
            if (_uvs.Length != _vertices.Length || _triangles.Length == 0)
                throw new InvalidOperationException("GlobeView: mesh needs UV0 and triangles.");
            _cachedMesh = mesh;
        }

        public Vector3 LatLonToLocal(float lat, float lon)
        {
            CacheMesh();

            float u = Mathf.Repeat((lon + lonOffsetDeg + 180f) / 360f, 1f);
            float v = (Mathf.Clamp(lat, -89.999f, 89.999f) + 90f) / 180f;
            Vector2 p = new Vector2(u, v);
            const float eps = 0.00001f;

            for (int i = 0; i < _triangles.Length; i += 3)
            {
                int ia = _triangles[i];
                int ib = _triangles[i + 1];
                int ic = _triangles[i + 2];
                Vector2 a = _uvs[ia];
                Vector2 b = _uvs[ib];
                Vector2 c = _uvs[ic];

                Vector2 ab = b - a;
                Vector2 ac = c - a;
                Vector2 ap = p - a;
                float area = ab.x * ac.y - ab.y * ac.x;
                if (Mathf.Abs(area) < 1e-12f) continue;

                float wb = (ap.x * ac.y - ap.y * ac.x) / area;
                float wc = (ab.x * ap.y - ab.y * ap.x) / area;
                float wa = 1f - wb - wc;
                if (wa < -eps || wb < -eps || wc < -eps) continue;

                Vector3 local = wa * _vertices[ia] + wb * _vertices[ib] + wc * _vertices[ic];
                return local.normalized * radius;
            }

            throw new InvalidOperationException(
                "GlobeView: target UV not covered by mesh. Use a Sphere with full equirectangular UV0.");
        }

        void OnDestroy()
        {
            if (_palette != null) Destroy(_palette);
            if (_mat != null) Destroy(_mat);
        }
    }
}
