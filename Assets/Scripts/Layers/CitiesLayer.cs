using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ARGlobe
{
    internal sealed class CitiesLayer : IDisposable
    {
        const float LabelZoomStart = 1.6f;
        const float LabelZoomOpaque = 1.9f;

        readonly CityRef _prefab;
        readonly GlobeView _view;
        readonly Material _dotMaterial;
        readonly Dictionary<string, Material> _mats = new();
        readonly List<CityRef> _entries = new();
        readonly List<Rect> _labelBounds = new();
        GameObject _root;
        HashSet<string> _cachedScope;
        bool _cachedReferences;
        CanvasGroup _labels;

        readonly Dictionary<string, SortedDictionary<int, LegendItem>> _usedByRegion = new();

        public CitiesLayer(CityRef prefab, GlobeView view, Material dotMaterial)
        {
            _prefab = prefab;
            _view = view;
            _dotMaterial = dotMaterial != null ? dotMaterial : prefab.GetComponent<MeshRenderer>().sharedMaterial;
        }

        internal bool IsShown { get; private set; }

        Material MatFor(string colorHex)
        {
            if (_mats.TryGetValue(colorHex, out var m)) return m;
            m = new Material(_dotMaterial) { color = DataStore.ParseColor(colorHex) };
            _mats.Add(colorHex, m);
            return m;
        }

        public void Show(ObservationView layer)
        {
            bool references = DataStore.UsesTextbook && layer.includeReferenceCities;
            if (_root == null || _cachedScope == null || _cachedReferences != references || !_cachedScope.SetEquals(layer.scope))
                BuildMarkers(layer, references);

            IsShown = true;
            SyncVisibility();
        }

        void BuildMarkers(ObservationView layer, bool references)
        {
            ClearEntries();
            _root = new GameObject("CitiesLayer");
            _root.SetActive(false);
            _root.transform.SetParent(_view.globe.transform, false);

            foreach (var (city, level) in DataStore.CitiesFor(layer))
            {
                var marker = Object.Instantiate(_prefab, _root.transform, false);
                float scale = references && city.sgk != 1 ? 0.65f : 1.15f;
                marker.Bind(city, _view.LatLonToLocal(city.lat, city.lon).normalized,
                    _view.radius + 0.002f, level.radius * 2f * scale, MatFor(level.color));
                _entries.Add(marker);

                if (!_usedByRegion.TryGetValue(city.region_sgk, out var used))
                {
                    used = new SortedDictionary<int, LegendItem>();
                    _usedByRegion.Add(city.region_sgk, used);
                }
                if (!used.ContainsKey(level.level))
                    used.Add(level.level, new LegendItem(DataStore.ParseColor(level.color), level.label));
            }

            _entries.Sort((a, b) => DataStore.UsesTextbook
                ? b.city.DisplayPopulation.CompareTo(a.city.DisplayPopulation)
                : b.city.population.CompareTo(a.city.population));
            _cachedScope = new HashSet<string>(layer.scope);
            _cachedReferences = references;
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
            return _entries.Find(entry => entry.city == city);
        }

        void SyncVisibility()
        {
            bool visible = IsShown && _view.CanInteract;
            if (_root.activeSelf == visible) return;
            _root.SetActive(visible);
            if (!visible) return;
            foreach (var entry in _entries) entry.Show();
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

        bool PlaceLabel(CityRef entry, ObservationUI ui, RectTransform root, Camera camera, Rect available,
            Vector2 min, Vector2 max)
        {
            Transform dot = entry.transform;
            Vector3 center = camera.WorldToScreenPoint(dot.position);
            if (center.z <= camera.nearClipPlane || !available.Contains(center) || !camera.pixelRect.Contains(center))
                return false;

            Vector3 top = camera.WorldToScreenPoint(dot.position + camera.transform.up * entry.WorldRadius);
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
            foreach (var material in _mats.Values) Object.Destroy(material);
            _mats.Clear();
        }

        void ClearEntries()
        {
            Hide();
            _cachedScope = null;
            foreach (var entry in _entries)
                if (entry.label != null) Object.Destroy(entry.label.gameObject);
            _entries.Clear();
            _usedByRegion.Clear();
            if (_root != null) Object.Destroy(_root);
            _root = null;
        }
    }
}
