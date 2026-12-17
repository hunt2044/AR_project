using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    /// <summary>Đồng bộ lớp bản đồ, đối tượng và chú giải của chế độ quan sát.</summary>
    public class LayerManager : MonoBehaviour
    {
        const string CityTint = "SCOPE_TINT";

        public GlobeView view;
        [Header("Đô thị (L3)")]
        public Material cityDotMaterial;
        public Color scopeTintColor = new Color(0.91f, 0.87f, 0.78f);
        public string defaultViewId = "L0";

        public event Action<ObservationView> ViewChanged;
        public event Action LegendChanged;

        readonly Dictionary<string, IGlobeLayer> _layers = new Dictionary<string, IGlobeLayer>();
        readonly HashSet<string> _activeObjects = new HashSet<string>();
        readonly LayerContext _ctx = new LayerContext();
        GlobeController _controller;
        CitiesLayer _cityLayer;
        ObservationView _currentView;
        string _fillId = "";
        string _legendRegion = "";

        public IReadOnlyList<ObservationView> Views => DataStore.Views ?? Array.Empty<ObservationView>();
        public string CurrentViewId => _currentView?.id ?? defaultViewId;
        public ObservationView CurrentView => _currentView ?? FindView(defaultViewId);
        internal HashSet<string> ActiveRegions => _ctx.scope;

        void Awake()
        {
            DataStore.Load();
            _ctx.view = view;
            TryGetComponent(out _controller);
            foreach (var def in DataStore.LayerDefs)
            {
                if (def.type == "cities")
                    _layers[def.id] = new CitiesLayer(def, view, cityDotMaterial);
                else
                    _layers[def.id] = new FillLayer(def);
            }
            _cityLayer = GetLayer("L3") as CitiesLayer;
        }

        void Start()
        {
            if (_currentView == null) SetView(defaultViewId);
        }

        void OnDestroy()
        {
            foreach (var layer in _layers.Values)
                if (layer is IDisposable disposable) disposable.Dispose();
        }

        ObservationView FindView(string id)
        {
            foreach (var item in Views)
                if (item.id == id) return item;
            return null;
        }

        IGlobeLayer GetLayer(string id) => _layers.TryGetValue(id, out var layer) ? layer : null;

        public void SetView(string viewId)
        {
            var next = FindView(viewId);
            if (next == null)
            {
                Debug.LogWarning("Không tìm thấy lớp bản đồ " + viewId, this);
                return;
            }

            // Chỉ cập nhật menu sau khi bảng màu và tất cả chấm đã sẵn sàng.
            var previous = _currentView;
            var previousRegion = _legendRegion;
            try
            {
                ApplyView(next);
            }
            catch (Exception error) when (previous != null && previous != next)
            {
                Debug.LogException(error, this);
                ApplyView(previous);
                _legendRegion = previousRegion;
            }
            ViewChanged?.Invoke(_currentView);
        }

        void ApplyView(ObservationView next)
        {
            string fillId = next.fill ?? "";
            var fill = GetLayer(fillId) as FillLayer;
            if (fill == null && fillId != CityTint && fillId.Length > 0)
                throw new InvalidOperationException("Không tìm thấy lớp tô màu " + fillId);
            if (next.objects != null)
                foreach (var id in next.objects)
                    if (string.IsNullOrEmpty(id) || GetLayer(id) == null)
                        throw new InvalidOperationException("Không tìm thấy lớp đối tượng " + id);

            foreach (var id in _activeObjects) GetLayer(id)?.Hide();
            _activeObjects.Clear();
            if (next.objects != null) _activeObjects.UnionWith(next.objects);

            _legendRegion = "";
            _fillId = fillId;
            _ctx.includeReferenceCities = next.includeReferenceCities;
            _ctx.scope.Clear();
            if (next.scope != null) _ctx.scope.UnionWith(next.scope);

            view.ClearPalette();
            view.ShowContinents(fill != null && fill.UsesContinents);
            if (_fillId == CityTint)
            {
                foreach (var country in DataStore.Countries)
                    if (_ctx.InScope(country)) view.SetMapColor(country.id, scopeTintColor);
            }
            else if (fill != null)
                fill.Show(_ctx);

            view.Apply();
            ClearSelection();
            foreach (var id in _activeObjects) GetLayer(id).Show(_ctx);
            _currentView = next;
        }

        internal void SetLegendRegion(string regionId)
        {
            regionId ??= "";
            if (_legendRegion == regionId) return;
            _legendRegion = regionId;
            LegendChanged?.Invoke();
        }

        public LegendData GetLegend()
        {
            var data = new LegendData { title = CurrentView?.label ?? "" };
            if (_fillId == CityTint)
            {
                string region = _ctx.scope.Contains(_legendRegion) ? _legendRegion : "";
                _cityLayer?.AddLegendItems(region, data.items);
                if (data.items.Count > 0)
                {
                    string title = DataStore.FindCityLevelSet(region)?.legendTitle;
                    if (!string.IsNullOrEmpty(title)) data.title = title;
                }
                else
                {
                    data.note = region == "Antarctica"
                        ? "Châu Nam Cực không có đô thị thường trú. Xoay quả cầu để xem vùng khác."
                        : "Xoay quả cầu đến vùng có chấm đô thị để xem chú giải.";
                }
            }
            else if (GetLayer(_fillId) is FillLayer fill)
                fill.AddLegend(_ctx, data);
            return data;
        }

        internal void UpdateCityLabels(ObservationUI ui)
        {
            if (_cityLayer == null || !_cityLayer.IsShown) return;
            Camera camera = _controller != null ? _controller.arCamera : null;
            _cityLayer.UpdateLabels(camera != null ? camera : Camera.main, ui);
        }

        internal CityRef FindCity(City city) => _cityLayer?.FindCity(city);

        internal void Highlight(int countryId) => view.SetHighlight(countryId);
        internal void ClearSelection() => view.SetHighlight(-1);
        internal bool IsInScope(Country country) => _ctx.InScope(country);
    }

    public class LegendData
    {
        public string title;
        public readonly List<LegendItem> items = new List<LegendItem>();
        public string note = "";
    }
}
