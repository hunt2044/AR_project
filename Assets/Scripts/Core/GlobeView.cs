using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{

    // After tracking smoothing (-100), before projecting city labels.
    [DefaultExecutionOrder(-50)]
    public class GlobeView : MonoBehaviour
    {
        public Renderer globe;
        [Tooltip("Sphere radius in mesh-local coordinates. Unity Sphere = 0.5")]
        public float radius = 0.5f;
        [Tooltip("Extra longitude adjustment. Keep 0 when using an unshifted equirectangular map.")]
        public float lonOffsetDeg = 0f;
        [Range(0f, 1f), Tooltip("Độ đậm của bóng trên marker. Đặt 0 để tắt bóng.")]
        public float shadowOpacity = 0.42f;

        [Range(0f, 0.8f), Tooltip("Đặt 0 để bóng nằm ngay dưới tâm quả cầu. Tăng để đèn chiếu chéo từ trên bên phải.")]
        public float lightSlant = 0f;

        const float MarkerShadowDistance = 3f;
        static readonly int ShadowOpacityId = Shader.PropertyToID("_Opacity");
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
        Light _sun;
        Quaternion _initialSunRotation;
        bool _aimedSun;
        float _previousShadowDistance;
        bool _enabledSoftShadows;
        MeshRenderer _shadow;
        Mesh _receiverMesh;
        Material _receiverMaterial;

        internal bool CanInteract
        {
            get
            {
                if (globe == null || !globe.enabled || !globe.gameObject.activeInHierarchy) return false;
                if (_observer == null) return true; // Standalone preview without an ImageTarget.
                var status = _observer.TargetStatus.Status;
                return _observer.isActiveAndEnabled &&
                    (status == Vuforia.Status.TRACKED || status == Vuforia.Status.EXTENDED_TRACKED);
            }
        }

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
            ClearPalette();
            Apply();
            SetHighlight(-1);
            var smoother = GetComponentInParent<ARTrackingSmoother>();
            Transform plane = smoother != null ? smoother.transform : _observer != null ? _observer.transform : null;
            if (plane != null) CreateShadow(plane, RenderSettings.sun);
        }

        void CreateShadow(Transform plane, Light sun)
        {
            if (sun == null || sun.type != LightType.Directional) return;
            Shader shader = Resources.Load<Shader>("GlobeShadow");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("GlobeView: không thể tải shader nhận bóng trên marker.", this);
                return;
            }

            _sun = sun;
            _initialSunRotation = sun.transform.rotation;
            _receiverMaterial = new Material(shader);
            _receiverMesh = new Mesh
            {
                name = "Globe shadow receiver",
                vertices = new[] { new Vector3(-1, 0, -1), new Vector3(-1, 0, 1),
                    new Vector3(1, 0, 1), new Vector3(1, 0, -1) },
                normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            _receiverMesh.UploadMeshData(true);
            var obj = new GameObject("GlobeShadow") { layer = globe.gameObject.layer };
            obj.transform.SetParent(plane, false);
            obj.AddComponent<MeshFilter>().sharedMesh = _receiverMesh;
            _shadow = obj.AddComponent<MeshRenderer>();
            _shadow.sharedMaterial = _receiverMaterial;
            _shadow.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _shadow.receiveShadows = true;
            _shadow.enabled = false;
        }

        void UpdateShadow(bool visible, Camera camera)
        {
            if (_shadow == null) return;
            bool lit = visible && camera != null && _sun != null && _sun.isActiveAndEnabled;
            _shadow.enabled = lit && shadowOpacity > 0f && _sun.intensity > 0f &&
                _sun.shadows != LightShadows.None && _sun.shadowStrength > 0f &&
                QualitySettings.shadows != ShadowQuality.Disable;
            SetMarkerShadowQuality(_shadow.enabled);
            if (!lit)
            {
                RestoreSun();
                return;
            }

            // By default the light points straight down onto the marker, independent of camera roll.
            Transform plane = _shadow.transform.parent;
            Vector3 up = plane.up;
            Vector3 toLight = up;
            if (lightSlant > 0f)
            {
                Vector3 upperRight = (camera.transform.right + 0.55f * camera.transform.up).normalized;
                toLight = (up + lightSlant * Vector3.ProjectOnPlane(upperRight, up)).normalized;
            }
            _sun.transform.rotation = Quaternion.FromToRotation(Vector3.forward, -toLight);
            _aimedSun = true;
            if (!_shadow.enabled) return;

            Vector3 center = globe.transform.position;
            float r = radius * Mathf.Abs(globe.transform.lossyScale.x);
            float height = Vector3.Dot(center - plane.position, up);
            // Size the receiver to contain the shadow, including at a slant. Only Unity's
            // shadow map determines which parts of this plane darken the camera feed.
            float incidence = Vector3.Dot(toLight, up);
            _shadow.transform.position = center - (height / incidence) * toLight + 0.0005f * up;
            float extent = 1.5f * r / (incidence * Mathf.Max(0.0001f, Mathf.Abs(plane.lossyScale.x)));
            _shadow.transform.localScale = new Vector3(extent, 1f, extent);
            _receiverMaterial.SetFloat(ShadowOpacityId, shadowOpacity);
        }

        void SetMarkerShadowQuality(bool active)
        {
            // The Android preset spreads a low-resolution map over 20 m for a 20 cm target.
            // Limit its range only while tracking, without editing the project's presets.
            if (active)
            {
                if (!Application.isPlaying) return;
                if (QualitySettings.shadowDistance > MarkerShadowDistance)
                {
                    _previousShadowDistance = QualitySettings.shadowDistance;
                    QualitySettings.shadowDistance = MarkerShadowDistance;
                }
                if (_sun.shadows == LightShadows.Soft && QualitySettings.shadows == ShadowQuality.HardOnly)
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

        void RestoreSun()
        {
            if (_aimedSun && _sun != null) _sun.transform.rotation = _initialSunRotation;
            _aimedSun = false;
        }

        void OnDisable()
        {
            if (_shadow != null) _shadow.enabled = false;
            SetMarkerShadowQuality(false);
            RestoreSun();
        }

        public void ClearPalette()
        {
            for (int i = 0; i < _colors.Length; i++)
                _colors[i] = new Color32(0, 0, 0, 0);
        }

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
            Camera camera = _gestures != null && _gestures.viewCamera != null ? _gestures.viewCamera : Camera.main;
            if (visible && _gestures != null && camera != null) ClampZoom(camera);
            UpdateShadow(visible, camera);
        }

        void ClampZoom(Camera camera)
        {
            // Camera motion can invalidate a zoom chosen earlier, even without touch input.
            float limit = LimitZoomBeforeNearClip(camera, _gestures.maxScale);
            if (limit > 0f && globe.transform.localScale.x > limit)
                globe.transform.localScale = Vector3.one * limit;
        }

        internal float LimitZoomBeforeNearClip(Camera camera, float maximum)
        {
            float depth = camera.WorldToScreenPoint(globe.transform.position).z - camera.nearClipPlane;
            return depth > 0f && RadiusAtUnitScale > 0f
                ? Mathf.Min(maximum, 0.9f * depth / RadiusAtUnitScale)
                : maximum;
        }

        // L0 selects the closest region over water. L3 also requires a minimum facing angle.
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

        // Unity's sphere leaves gaps between UV triangles near the poles. Region
        // centroids need a direction even when no triangle covers the exact UV.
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
                // Lấy hai trục từ UV của Sphere để khớp hướng của texture trên mesh.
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
            if (globe == null) globe = GetComponent<Renderer>();
            if (globe == null)
                throw new InvalidOperationException("GlobeView: missing Renderer.");

            MeshFilter mf = globe.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
                throw new InvalidOperationException("GlobeView: Renderer needs a MeshFilter and Sphere mesh.");

            Mesh mesh = mf.sharedMesh;
            if (_cachedMesh == mesh && _vertices != null) return;
            if (!mesh.isReadable)
                throw new InvalidOperationException("GlobeView: mesh is not readable. Enable mesh Read/Write in model import settings.");

            _vertices = mesh.vertices;
            _uvs = mesh.uv;
            _triangles = mesh.triangles;
            if (_uvs.Length != _vertices.Length || _triangles.Length == 0)
                throw new InvalidOperationException("GlobeView: mesh needs UV0 and triangles.");
            _cachedMesh = mesh;
        }

        // Returns coordinates LOCAL TO THE RENDERER'S MESH.
        // CitiesLayer already parents its dots to globe.transform, so the spaces match.
        // This assumes an origin-centered Sphere and the existing shader's direct UV sampling.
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

                if (p.x < Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - eps ||
                    p.x > Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + eps ||
                    p.y < Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - eps ||
                    p.y > Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + eps)
                    continue;

                Vector2 ab = b - a;
                Vector2 ac = c - a;
                Vector2 ap = p - a;
                float det = ab.x * ac.y - ab.y * ac.x;
                if (Mathf.Abs(det) < 1e-12f) continue;

                float wb = (ap.x * ac.y - ap.y * ac.x) / det;
                float wc = (ab.x * ap.y - ab.y * ap.x) / det;
                float wa = 1f - wb - wc;
                if (wa < -eps || wb < -eps || wc < -eps) continue;

                Vector3 local = wa * _vertices[ia]
                              + wb * _vertices[ib]
                              + wc * _vertices[ic];
                return local.normalized * radius;
            }

            throw new InvalidOperationException(
                "GlobeView: target UV not covered by mesh. Use a Sphere with full equirectangular UV0.");
        }

        void OnDestroy()
        {
            if (_shadow != null) Destroy(_shadow.gameObject);
            if (_receiverMesh != null) Destroy(_receiverMesh);
            if (_receiverMaterial != null) Destroy(_receiverMaterial);
            if (_palette != null) Destroy(_palette);
            if (_mat != null) Destroy(_mat);
        }
    }
}
