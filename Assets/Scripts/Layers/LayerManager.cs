using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    public class LayerManager : MonoBehaviour
    {
        internal const string CityTint = "SCOPE_TINT";

        public GlobeView view;
        [Header("Đô thị (L3)")]
        public Material cityDotMaterial;
        [SerializeField] CityRef cityPrefab;
        public Color scopeTintColor = new Color(0.91f, 0.87f, 0.78f);
        public string defaultViewId = "L0";

        [Header("Chú giải theo châu lục (L3)")]
        [Tooltip("Khoảng cách giữa các lần cập nhật (giây).")]
        public float interval = 0.2f;
        [Tooltip("Tích vô hướng tối thiểu để coi là đang hướng về camera.")]
        [Range(0f, 1f)] public float minFacing = 0.25f;

        public event Action<ObservationView> ViewChanged;
        public event Action LegendChanged;

        readonly Dictionary<string, IGlobeLayer> _layers = new();
        readonly HashSet<string> _activeObjects = new();
        readonly LayerContext _ctx = new();
        GlobeController _controller;
        CitiesLayer _cityLayer;
        ObservationView _currentView;
        string _legendRegion = "";
        float _legendCountdown;

        public IReadOnlyList<ObservationView> Views => DataStore.Views ?? Array.Empty<ObservationView>();
        public string CurrentViewId => _currentView?.id ?? defaultViewId;
        public ObservationView CurrentView => _currentView ?? DataStore.FindView(defaultViewId);
        internal HashSet<string> ActiveRegions => _ctx.scope;
        Camera ViewCamera => _controller != null && _controller.arCamera != null ? _controller.arCamera : Camera.main;

        void Awake()
        {
            DataStore.Load();
            _ctx.view = view;
            TryGetComponent(out _controller);
            foreach (var def in DataStore.LayerDefs)
            {
                if (def.type == "cities")
                    _layers[def.id] = new CitiesLayer(cityPrefab, view, cityDotMaterial);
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

        IGlobeLayer GetLayer(string id) => _layers.TryGetValue(id, out var layer) ? layer : null;

        public void SetView(string viewId)
        {
            var next = DataStore.FindView(viewId);
            if (next == null)
            {
                Debug.LogWarning("Không tìm thấy lớp bản đồ " + viewId, this);
                return;
            }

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
            _ctx.includeReferenceCities = next.includeReferenceCities;
            _ctx.scope.Clear();
            if (next.scope != null) _ctx.scope.UnionWith(next.scope);

            view.ClearPalette();
            view.ShowContinents(fill != null && fill.UsesContinents);
            if (fillId == CityTint)
            {
                foreach (var country in DataStore.Countries)
                    if (_ctx.InScope(country)) view.SetMapColor(country.id, scopeTintColor);
            }
            else fill?.Show(_ctx);

            view.Apply();
            ClearSelection();
            foreach (var id in _activeObjects) GetLayer(id).Show(_ctx);
            _currentView = next;
        }

        void Update()
        {
            if (CurrentViewId != "L3")
            {
                _legendCountdown = 0f;
                return;
            }

            _legendCountdown -= Time.unscaledDeltaTime;
            if (_legendCountdown > 0f) return;
            _legendCountdown = interval;

            Camera camera = ViewCamera;
            Region region = view != null && view.CanInteract && camera != null
                ? view.FacingRegion(camera, _ctx.scope, minFacing)
                : null;
            SetLegendRegion(region?.id);
        }

        void SetLegendRegion(string regionId)
        {
            regionId ??= "";
            if (_legendRegion == regionId) return;
            _legendRegion = regionId;
            LegendChanged?.Invoke();
        }

        public LegendData GetLegend()
        {
            var data = new LegendData { title = CurrentView?.label ?? "" };
            string fillId = CurrentView?.fill ?? "";
            if (fillId == CityTint)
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
            else if (GetLayer(fillId) is FillLayer fill)
                fill.AddLegend(_ctx, data);
            return data;
        }

        internal void UpdateCityLabels(ObservationUI ui)
        {
            if (_cityLayer == null || !_cityLayer.IsShown) return;
            _cityLayer.UpdateLabels(ViewCamera, ui);
        }

        internal CityRef FindCity(City city) => _cityLayer?.FindCity(city);

        internal void Highlight(int countryId) => view.SetHighlight(countryId);
        internal void ClearSelection() => view.SetHighlight(-1);
        internal bool IsInScope(Country country) => _ctx.InScope(country);
    }

    public class LegendData
    {
        public string title;
        public readonly List<LegendItem> items = new();
        public string note = "";
    }

    public readonly struct LegendItem
    {
        public readonly Color color;
        public readonly string label;
        public LegendItem(Color color, string label)
        {
            this.color = color;
            this.label = label;
        }
    }

    public class LayerContext
    {
        public GlobeView view;
        public readonly HashSet<string> scope = new();
        public bool includeReferenceCities;

        public bool InScope(Country country) => ContainsDisplay(DataStore.Resolve(country));

        internal bool ContainsDisplay(Country display) =>
            scope.Contains(display.region_sgk)
            || (display.also_regions != null && scope.Overlaps(display.also_regions));
    }

    public interface IGlobeLayer
    {
        void Show(LayerContext ctx);
        void Hide();
    }

    public class FillLayer : IGlobeLayer
    {
        public const string NoDataLabel = "Chưa có dữ liệu";

        readonly LayerDef _def;
        readonly LegendItem _noData;
        readonly List<LegendItem> _legend = new();
        bool _hasNoData;

        public bool UsesContinents => _def.type == "region";

        public FillLayer(LayerDef def)
        {
            _def = def;
            string missing = string.IsNullOrEmpty(def.noDataColor) ? "#8E8E8E" : def.noDataColor;
            _noData = new LegendItem(DataStore.ParseColor(missing), NoDataLabel);

            if (UsesContinents)
            {
                foreach (var region in DataStore.Regions)
                    _legend.Add(new LegendItem(DataStore.ParseColor(region.color), region.name_vi));
            }
            else if (def.type == "bins")
            {
                foreach (var bin in def.bins)
                    _legend.Add(new LegendItem(DataStore.ParseColor(bin.color), bin.label));
            }
            else if (def.type == "category")
            {
                foreach (var cat in def.cats)
                    _legend.Add(new LegendItem(DataStore.ParseColor(cat.color), cat.label));
            }
        }

        internal void AddLegend(LayerContext ctx, LegendData data)
        {
            if (UsesContinents)
            {
                for (int i = 0; i < DataStore.Regions.Length; i++)
                    if (ctx.scope.Contains(DataStore.Regions[i].id)) data.items.Add(_legend[i]);
                return;
            }

            if (_def.type == "bins") data.title = _def.title;
            data.items.AddRange(_legend);
            if (_hasNoData) data.items.Add(_noData);
        }

        public void Show(LayerContext ctx)
        {
            _hasNoData = false;
            if (UsesContinents)
            {
                for (int i = 0; i < DataStore.Regions.Length; i++)
                {
                    var region = DataStore.Regions[i];
                    if (ctx.scope.Contains(region.id)) ctx.view.SetMapColor(region.mapId, _legend[i].color);
                }
                return;
            }

            foreach (var country in DataStore.Countries)
            {
                var display = DataStore.Resolve(country);
                if (!ctx.ContainsDisplay(display) && !(_def.id == "L4" && display.eu_member == 1)) continue;
                int index = LegendIndex(display);
                if (index < 0) _hasNoData = true;
                ctx.view.SetMapColor(country.id, index < 0 ? _noData.color : _legend[index].color);
            }
        }

        public void Hide() { }

        int LegendIndex(Country country)
        {
            if (_def.type == "bins")
            {
                float value = _def.field switch
                {
                    "density_2020" => country.density_2020,
                    "urban_pct_2020" => country.urban_pct_2020,
                    _ => -1f
                };
                if (value < 0f) return -1;
                for (int i = 0; i < _def.bins.Length; i++)
                    if (value >= _def.bins[i].min) return i;
            }
            else if (_def.type == "category")
            {
                string value = _def.field switch
                {
                    "eu_member" => country.eu_member.ToString(),
                    "asia_region" => country.asia_region,
                    _ => null
                };
                for (int i = 0; i < _def.cats.Length; i++)
                    if (_def.cats[i].value == value) return i;
            }
            return -1;
        }
    }
}
