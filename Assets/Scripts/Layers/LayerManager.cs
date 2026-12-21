using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    public class LayerManager : MonoBehaviour
    {
        internal const string NoDataLabel = "Chưa có dữ liệu";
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

        GlobeController _controller;
        CitiesLayer _cities;
        ObservationView _currentView;
        CardData _legend;
        string _legendRegion;
        float _legendCountdown;

        public IReadOnlyList<ObservationView> Views => DataStore.Views;
        public ObservationView CurrentView => _currentView ?? DataStore.FindView(defaultViewId);
        public string CurrentViewId => CurrentView?.id ?? defaultViewId;
        Camera ViewCamera => _controller != null ? _controller.ViewCamera : Camera.main;

        void Awake()
        {
            DataStore.Load();
            TryGetComponent(out _controller);
            _cities = new CitiesLayer(cityPrefab, view, cityDotMaterial);
        }

        void Start()
        {
            if (_currentView == null) SetView(defaultViewId);
        }

        void OnDestroy() => _cities?.Dispose();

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
            var fill = DataStore.FindLayer(next.fill);
            if (next.fill != CityTint && !string.IsNullOrEmpty(next.fill) && (fill == null || fill.type == "cities"))
                throw new InvalidOperationException("Không tìm thấy lớp tô màu " + next.fill);

            bool showCities = next.objects?.Length > 0;
            if (showCities)
                foreach (var id in next.objects)
                    if (DataStore.FindLayer(id)?.type != "cities")
                        throw new InvalidOperationException("Không tìm thấy lớp đối tượng " + id);

            _cities.Hide();
            _legendRegion = null;
            _legendCountdown = 0f;
            _legend = new CardData { title = next.label, items = new() };
            view.BeginPalette(fill?.type == "region");
            if (next.fill == CityTint)
            {
                foreach (var country in DataStore.Countries)
                    if (next.InScope(country)) view.SetMapColor(country.id, scopeTintColor);
            }
            else if (fill != null) FillMap(next, fill);
            view.Apply();
            if (showCities) _cities.Show(next);
            _currentView = next;
        }

        void Update()
        {
            if (!_cities.IsShown) return;
            _legendCountdown -= Time.unscaledDeltaTime;
            if (_legendCountdown > 0f) return;
            _legendCountdown = interval;

            var camera = ViewCamera;
            var region = view.CanInteract && camera != null
                ? view.FacingRegion(camera, CurrentView, minFacing) : null;
            if (_legendRegion == region?.id) return;
            _legendRegion = region?.id;
            LegendChanged?.Invoke();
        }

        public CardData GetLegend()
        {
            if (!_cities.IsShown) return _legend ?? new CardData();
            var data = new CardData { title = CurrentView.label, items = new() };
            if (_legendRegion != null) _cities.AddLegendItems(_legendRegion, data.items);
            if (data.items.Count > 0)
            {
                string title = DataStore.FindCityLevelSet(_legendRegion)?.legendTitle;
                if (!string.IsNullOrEmpty(title)) data.title = title;
            }
            else
            {
                data.note = _legendRegion == "Antarctica"
                    ? "Châu Nam Cực không có đô thị thường trú. Xoay quả cầu để xem vùng khác."
                    : "Xoay quả cầu đến vùng có chấm đô thị để xem chú giải.";
            }
            return data;
        }

        internal void UpdateCityLabels(ObservationUI ui)
        {
            if (_cities.IsShown) _cities.UpdateLabels(ViewCamera, ui);
        }

        internal CityRef FindCity(City city) => _cities.FindCity(city);

        void FillMap(ObservationView next, LayerDef layer)
        {
            var items = _legend.items;
            if (layer.type == "region")
            {
                foreach (var region in DataStore.Regions)
                {
                    if (!next.ContainsRegion(region.id)) continue;
                    var color = DataStore.ParseColor(region.color);
                    items.Add(new LegendItem(color, region.name_vi));
                    view.SetMapColor(region.mapId, color);
                }
                return;
            }

            if (layer.type == "bins")
            {
                _legend.title = layer.title;
                foreach (var bin in layer.bins)
                    items.Add(new LegendItem(DataStore.ParseColor(bin.color), bin.label));
            }
            else if (layer.type == "category")
            {
                foreach (var cat in layer.cats)
                    items.Add(new LegendItem(DataStore.ParseColor(cat.color), cat.label));
            }

            var missing = DataStore.ParseColor(string.IsNullOrEmpty(layer.noDataColor) ? "#8E8E8E" : layer.noDataColor);
            bool hasMissing = false;
            foreach (var country in DataStore.Countries)
            {
                var display = DataStore.Resolve(country);
                if (!next.ContainsDisplay(display) && !(layer.id == "L4" && display.eu_member == 1)) continue;
                int index = LegendIndex(layer, display);
                if (index < 0) hasMissing = true;
                view.SetMapColor(country.id, index < 0 ? missing : items[index].color);
            }
            if (hasMissing) items.Add(new LegendItem(missing, NoDataLabel));
        }

        static int LegendIndex(LayerDef layer, Country country)
        {
            if (layer.type == "bins")
            {
                float value = layer.field switch
                {
                    "density_2020" => country.density_2020,
                    "urban_pct_2020" => country.urban_pct_2020,
                    _ => -1f
                };
                if (value < 0f) return -1;
                for (int i = 0; i < layer.bins.Length; i++)
                    if (value >= layer.bins[i].min) return i;
            }
            else if (layer.type == "category")
            {
                string value = layer.field switch
                {
                    "eu_member" => country.eu_member.ToString(),
                    "asia_region" => country.asia_region,
                    _ => null
                };
                for (int i = 0; i < layer.cats.Length; i++)
                    if (layer.cats[i].value == value) return i;
            }
            return -1;
        }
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
}
