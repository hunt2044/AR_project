using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ARGlobe
{
    /// <summary>Quản lý chấm, nhãn và chú giải theo vùng cho lớp đô thị.</summary>
    public class CitiesLayer : IGlobeLayer, IDisposable
    {
        class Entry
        {
            public City city;
            public GameObject dot;
            public MeshRenderer renderer;
            public SphereCollider collider;
            public Vector3 direction;
            public Text label;
        }

        const float LabelZoomStart = 1.6f;
        const float LabelZoomOpaque = 1.9f;

        readonly LayerDef _def;
        readonly GlobeView _view;
        readonly Material _dotMaterial;
        readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
        readonly List<Entry> _entries = new List<Entry>();
        readonly List<Rect> _labelBounds = new List<Rect>();
        GameObject _root;
        HashSet<string> _cachedScope;
        bool _cachedReferences;
        CanvasGroup _labels;

        // vung (region_sgk) -> (level -> muc chu giai) cua cac cham dang hien, sap theo level
        readonly Dictionary<string, SortedDictionary<int, LegendItem>> _usedByRegion =
            new Dictionary<string, SortedDictionary<int, LegendItem>>();

        public CitiesLayer(LayerDef def, GlobeView view, Material dotMaterial)
        {
            _def = def;
            _view = view;
            _dotMaterial = dotMaterial;
        }

        internal bool IsShown { get; private set; }

        Material MatFor(string colorHex)
        {
            if (_mats.TryGetValue(colorHex, out var m)) return m;
            m = _dotMaterial != null ? new Material(_dotMaterial) : new Material(Shader.Find("Unlit/Color"));
            m.color = DataStore.ParseColor(colorHex);
            _mats[colorHex] = m;
            return m;
        }

        public void Show(LayerContext ctx)
        {
            bool useSgk = string.Equals(DataStore.CityFilter, "sgk", StringComparison.OrdinalIgnoreCase);
            bool references = useSgk && ctx.includeReferenceCities;
            if (useSgk && _root != null && _cachedScope != null
                && _cachedReferences == references && _cachedScope.SetEquals(ctx.scope))
            {
                IsShown = true;
                SyncVisibility();
                return;
            }
            ClearEntries();
            // Reuse the globe's sphere mesh, with explicit component references for
            // IL2CPP. CreatePrimitive can lose its collider in a stripped player.
            Mesh sphere = _view.globe.GetComponent<MeshFilter>().sharedMesh;
            _root = new GameObject("CitiesLayer");
            _root.SetActive(false);
            _root.transform.SetParent(_view.globe.transform, false);

            foreach (var city in DataStore.Cities)
            {
                if (!ctx.scope.Contains(city.region_sgk)) continue;
                if (useSgk && city.sgk != 1 && !references) continue;
                var lv = useSgk
                    ? DataStore.FindCityLevelSet(city.region_sgk)?.LevelFor(city)
                    : Array.Find(_def.levels, level => city.population >= level.min);
                if (lv == null) continue;

                var dot = new GameObject(city.name);
                dot.transform.SetParent(_root.transform, false);
                Vector3 dir = _view.LatLonToLocal(city.lat, city.lon).normalized;
                dot.transform.localPosition = dir * (_view.radius + 0.002f);
                // Smaller reference dots leave the original SGK landmarks readable.
                float scale = references && city.sgk != 1 ? 0.65f : 1.15f;
                dot.transform.localScale = Vector3.one * (lv.radius * 2f * scale);
                dot.AddComponent<MeshFilter>().sharedMesh = sphere;
                var collider = dot.AddComponent<SphereCollider>();
                collider.radius = 0.5f;
                var rend = dot.AddComponent<MeshRenderer>();
                rend.sharedMaterial = MatFor(lv.color);
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rend.receiveShadows = false;
                dot.AddComponent<CityRef>().city = city;

                if (!_usedByRegion.TryGetValue(city.region_sgk, out var used))
                {
                    used = new SortedDictionary<int, LegendItem>();
                    _usedByRegion.Add(city.region_sgk, used);
                }
                if (!used.ContainsKey(lv.level))
                    used.Add(lv.level, new LegendItem(DataStore.ParseColor(lv.color), lv.label));

                _entries.Add(new Entry { city = city, dot = dot, direction = dir,
                    renderer = rend, collider = collider });
            }

            // The most populous cities get the label when nearby dots would overlap.
            _entries.Sort((a, b) => useSgk
                ? b.city.DisplayPopulation.CompareTo(a.city.DisplayPopulation)
                : b.city.population.CompareTo(a.city.population));

            _cachedScope = useSgk ? new HashSet<string>(ctx.scope) : null;
            _cachedReferences = references;
            IsShown = true;
            SyncVisibility();
        }

        internal void AddLegendItems(string region, List<LegendItem> items)
        {
            if (_usedByRegion.TryGetValue(region, out var used))
                items.AddRange(used.Values);
        }

        internal CityRef FindCity(City city)
        {
            if (!IsShown) return null;
            SyncVisibility();
            return _entries.Find(entry => entry.city == city)?.dot.GetComponent<CityRef>();
        }

        void SyncVisibility()
        {
            bool visible = IsShown && _view.CanInteract;
            if (_root.activeSelf == visible) return;
            _root.SetActive(visible);
            // Vuforia can disable components at loss and skip inactive children on reacquisition.
            if (!visible) return;
            foreach (var entry in _entries)
            {
                entry.renderer.enabled = true;
                entry.collider.enabled = true;
            }
        }

        internal void UpdateLabels(Camera camera, ObservationUI ui)
        {
            SyncVisibility();
            _labels = ui.CityLabels;
            Transform globe = _view.globe.transform;
            float opacity = Mathf.InverseLerp(LabelZoomStart, LabelZoomOpaque, globe.localScale.x);
            bool visible = opacity > 0f && camera != null && camera.isActiveAndEnabled
                && _root.activeInHierarchy && _entries.Count > 0;
            _labels.gameObject.SetActive(visible);
            if (!visible) return;

            _labels.alpha = opacity;
            var root = (RectTransform)_labels.transform;
            Rect available = ui.GetGlobeScreenRect(updateLayout: false);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, available.min, null, out Vector2 min);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, available.max, null, out Vector2 max);

            Vector3 toCamera = camera.orthographic ? -camera.transform.forward : camera.transform.position - globe.position;
            float horizon = camera.orthographic ? 0f : _view.radius * Mathf.Abs(globe.lossyScale.x);
            Quaternion rotation = globe.rotation;
            _labelBounds.Clear();
            foreach (var entry in _entries)
            {
                bool on = Vector3.Dot(rotation * entry.direction, toCamera) > horizon
                    && PlaceLabel(entry, ui, root, camera, available, min, max);
                if (entry.label != null) entry.label.gameObject.SetActive(on);
            }
        }

        bool PlaceLabel(Entry entry, ObservationUI ui, RectTransform root, Camera camera, Rect available,
            Vector2 min, Vector2 max)
        {
            Transform dot = entry.dot.transform;
            Vector3 center = camera.WorldToScreenPoint(dot.position);
            if (center.z <= camera.nearClipPlane || !available.Contains(center) || !camera.pixelRect.Contains(center))
                return false;

            float radius = Mathf.Abs(dot.lossyScale.x) * 0.5f;
            Vector3 top = camera.WorldToScreenPoint(dot.position + camera.transform.up * radius);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, top, null, out Vector2 position);
            position.y += 5f;

            if (entry.label == null) entry.label = ui.CreateCityLabel(entry.city.DisplayName);
            var rect = entry.label.rectTransform;
            Vector2 size = rect.sizeDelta;
            Rect bounds = new Rect(position.x - size.x * 0.5f, position.y, size.x, size.y);
            if (bounds.xMin < min.x || bounds.xMax > max.x || bounds.yMax > max.y) return false;
            foreach (Rect other in _labelBounds)
                if (bounds.Overlaps(other)) return false;

            _labelBounds.Add(bounds);
            rect.anchoredPosition = position;
            return true;
        }

        public void Hide()
        {
            IsShown = false;
            if (_root != null) _root.SetActive(false);
            if (_labels != null) _labels.gameObject.SetActive(false);
            _labels = null;
        }

        public void Dispose()
        {
            ClearEntries();
            foreach (var material in _mats.Values) UnityEngine.Object.Destroy(material);
            _mats.Clear();
        }

        void ClearEntries()
        {
            Hide();
            _cachedScope = null;
            foreach (var entry in _entries)
                if (entry.label != null) UnityEngine.Object.Destroy(entry.label.gameObject);
            _entries.Clear();
            _usedByRegion.Clear();
            if (_root != null)
                UnityEngine.Object.Destroy(_root);
            _root = null;
        }
    }
}
