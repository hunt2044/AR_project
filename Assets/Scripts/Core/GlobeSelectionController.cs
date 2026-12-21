using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace ARGlobe
{
    [RequireComponent(typeof(GlobeView), typeof(ARGestureController), typeof(MeshCollider))]
    public class GlobeSelectionController : MonoBehaviour
    {
        public LayerManager layerManager;
        public ObservationUI ui;
        public Camera eventCamera;
        [Tooltip("Bản đồ ID (R: quốc gia, G: châu lục, B: đảo nhỏ), cần Read/Write. Để trống để lấy từ material _IdTex.")]
        public Texture2D idTexture;

        const string NoData = FillLayer.NoDataLabel;
        static readonly NumberFormatInfo NumberFormat = new NumberFormatInfo
        {
            NumberGroupSeparator = " ",
            NumberDecimalSeparator = ","
        };

        ARGestureController _gestures;
        GlobeController _controller;
        GlobeView _view;
        MeshCollider _meshCollider;
        List<Vector3>[] _countryFootprints;
        List<Vector3>[] _regionFootprints;
        IReadOnlyList<Vector3> _selectedFootprint;
        Vector3 _selectedDirection;
        Vector3 _tappedDirection;
        bool _countrySelected;

        void Awake()
        {
            _gestures = GetComponent<ARGestureController>();
            _view = GetComponent<GlobeView>();
            _meshCollider = GetComponent<MeshCollider>();
            if (eventCamera == null) eventCamera = Camera.main;
            if (idTexture == null) idTexture = _view.globe.sharedMaterial.GetTexture("_IdTex") as Texture2D;
            if (idTexture == null || !idTexture.isReadable)
            {
                Debug.LogWarning("Bản đồ ID cần bật Read/Write trong Import Settings.", this);
                idTexture = null;
            }
            if (ui == null || layerManager == null || !layerManager.TryGetComponent(out _controller))
            {
                Debug.LogError("Cần gán ObservationUI và Manager có GlobeController.", this);
                enabled = false;
            }
        }

        void OnEnable()
        {
            _gestures.Tapped += OnTapped;
            _gestures.Manipulating += _controller.CancelMotion;
            ui.SearchSelected += SelectSearchResult;
            ui.InfoClosed += OnInfoClosed;
            ui.NearbyCitySelected += ShowCity;
            ui.ScreenLayoutChanged += ReframeSelection;
        }

        void OnDisable()
        {
            if (_gestures != null)
            {
                _gestures.Tapped -= OnTapped;
                if (_controller != null) _gestures.Manipulating -= _controller.CancelMotion;
            }
            if (ui != null)
            {
                ui.SearchSelected -= SelectSearchResult;
                ui.InfoClosed -= OnInfoClosed;
                ui.NearbyCitySelected -= ShowCity;
                ui.ScreenLayoutChanged -= ReframeSelection;
            }
        }

        void OnInfoClosed()
        {
            layerManager.ClearSelection();
            _selectedDirection = Vector3.zero;
            _selectedFootprint = null;
            _controller.RestoreOverview();
        }

        bool SelectSearchResult(GlobeSearch.Result result)
        {
            if (!_view.CanInteract) return false;
            string target;
            if (result.city != null) target = "L3";
            else if (result.region != null) target = "L0";
            else if (result.area != null) target = "L5";
            else if (layerManager.CurrentView?.selectable == "country" && layerManager.IsInScope(result.country))
                target = layerManager.CurrentViewId;
            else target = "L1";
            if (target != layerManager.CurrentViewId) layerManager.SetView(target);
            if (layerManager.CurrentViewId != target) return false;

            CityRef marker = result.city != null ? layerManager.FindCity(result.city) : null;
            if (result.city != null && marker == null) return false;

            ui.CloseSearch();
            if (marker != null) ShowCity(marker);
            else if (result.region != null) ShowRegion(result.region.mapId, Vector3.zero, eventCamera);
            else if (result.area != null) ShowAsiaRegion(result.area.value, Vector3.zero);
            else
            {
                var c = result.country;
                Vector3 anchor = _view.MapDirection((c.lon_anchor + 180f) / 360f, (c.lat_anchor + 90f) / 180f);
                ShowCountry(c, layerManager.CurrentView, anchor);
            }
            return true;
        }

        void OnTapped(Vector2 screenPos)
        {
            if (ui.SearchOpen || !_view.CanInteract) return;
            var view = layerManager.CurrentView;
            if (view == null || string.IsNullOrEmpty(view.selectable) || view.selectable == "none") return;

            var cam = eventCamera != null ? eventCamera : Camera.main;
            if (cam == null) return;

            Physics.SyncTransforms();
            if (!Physics.Raycast(cam.ScreenPointToRay(screenPos), out var hit)) return;
            if (view.selectable == "city")
            {
                if (hit.collider.TryGetComponent(out CityRef marker)) ShowCity(marker);
                return;
            }
            if (hit.collider != _meshCollider) return;

            Vector2Int ids = MapIdsAt(hit.textureCoord);
            Vector3 direction = _view.globe.transform.InverseTransformPoint(hit.point).normalized;
            if (view.selectable == "region")
            {
                ShowRegion(ids.y, direction, cam);
                return;
            }

            if (ids.x <= 0 || !DataStore.CountryById.TryGetValue(ids.x, out var raw)) return;
            if (view.selectable == "country") ShowCountry(raw, view, direction);
            else if (view.selectable == "asia_region") ShowAsiaRegion(DataStore.Resolve(raw).asia_region, direction);
        }

        void ShowCountry(Country raw, ObservationView view, Vector3 direction)
        {
            if (!layerManager.IsInScope(raw)) return;
            var disp = DataStore.Resolve(raw);

            bool demographic = view.id == "L1" || view.id == "L2";
            bool polar = demographic && disp.region_sgk == "Antarctica";
            bool estimate = demographic && disp.density_source == "tinh tu da giac";
            string populationLabel = "Dân số";
            if (demographic && disp.pop_source?.Length == 6 && disp.pop_source.StartsWith("NE", StringComparison.Ordinal))
                populationLabel += " (" + disp.pop_source.Substring(2) + ")";

            var stats = new List<InfoStat>();
            if (!polar) stats.Add(NumRow(populationLabel, disp.population, "người"));
            stats.Add(NumRow("Diện tích", disp.area_km2, "km²"));
            if (!polar)
            {
                stats.Add(NumRow(estimate ? "Mật độ (ước tính)" : "Mật độ dân số (2020)", disp.density_2020, "người/km²"));
                stats.Add(NumRow("Tỉ lệ dân đô thị (2020)", disp.urban_pct_2020, "%"));
            }

            if (view.id == "L4" || disp.eu_member == 1)
            {
                stats.Add(new InfoStat("Thành viên EU", disp.eu_member == 1 ? "Có" : "Không", ""));
                if (disp.eu_member == 1)
                    stats.Add(new InfoStat("Năm gia nhập",
                        disp.eu_join_year > 0 ? disp.eu_join_year.ToString(CultureInfo.InvariantCulture) : NoData, ""));
            }

            layerManager.Highlight(raw.id);
            ui.ShowInfo(disp.DisplayName, RegionNameVi(disp.region_sgk), stats, "");
            CacheFootprints();
            Focus(_countryFootprints?[raw.id], direction, direction, country: true);
        }

        void ShowAsiaRegion(string value, Vector3 direction)
        {
            if (string.IsNullOrEmpty(value)) return;

            var categories = DataStore.FindLayer("L5")?.cats;
            if (categories == null) return;
            var cat = Array.Find(categories, c => c.value == value);
            if (cat == null) return;

            var names = new List<string>();
            var seen = new HashSet<string>();
            var footprint = new List<Vector3>();
            CacheFootprints();
            foreach (var country in DataStore.Countries)
            {
                var display = DataStore.Resolve(country);
                if (display.asia_region != value) continue;
                if (_countryFootprints?[country.id] is List<Vector3> points) footprint.AddRange(points);
                if (seen.Add(display.iso3)) names.Add(display.DisplayName);
            }

            var stats = new List<InfoStat> { new InfoStat("Số quốc gia và vùng lãnh thổ", FmtVN(names.Count), "") };
            layerManager.ClearSelection();
            ui.ShowInfo(cat.label, "Khu vực châu Á", stats,
                names.Count > 0 ? "Gồm: " + string.Join(", ", names) : "");
            Focus(footprint, direction, direction);
        }

        void ShowRegion(int id, Vector3 direction, Camera camera)
        {
            var scope = layerManager.ActiveRegions;
            Region region = id == 0
                ? _view.FacingRegion(camera, scope.Count == 0 ? null : scope)
                : Array.Find(DataStore.Regions, r => r.mapId == id);
            if (region == null || (scope.Count != 0 && !scope.Contains(region.id))) return;

            layerManager.ClearSelection();
            ui.ShowInfo(region.name_vi, "", null, region.location_text, DataStore.ParseColor(region.color));
            CacheFootprints();
            Focus(_regionFootprints?[region.mapId], _view.RegionDirection(region), id > 0 ? direction : Vector3.zero);
        }

        void ShowCity(CityRef marker)
        {
            if (marker == null || !marker.gameObject.activeInHierarchy || !_view.CanInteract
                || layerManager.CurrentViewId != "L3") return;
            City city = marker.city;
            if (city == null) return;
            layerManager.ClearSelection();

            string subtitle = "";
            if (!string.IsNullOrEmpty(city.iso3) && DataStore.CountryByIso.TryGetValue(city.iso3, out var home))
                subtitle = home.DisplayName;
            if (string.IsNullOrEmpty(subtitle)) subtitle = RegionNameVi(city.region_sgk);
            if (city.is_capital == 1)
                subtitle = string.IsNullOrEmpty(subtitle) ? "Thủ đô" : subtitle + " · Thủ đô";

            long population = city.DisplayPopulation;
            string label = city.sgk_population > 0 ? "Dân số (SGK)"
                : population > 0 ? "Dân số (tham khảo)" : "Dân số";
            var stats = new List<InfoStat> { NumRow(label, population, "người") };

            var nearby = new List<CityRef>();
            Transform dot = marker.transform;
            foreach (var hit in Physics.OverlapSphere(dot.position, marker.WorldRadius))
            {
                if (hit.transform.parent == dot.parent && hit.TryGetComponent(out CityRef other)
                    && other != marker && other.city != null)
                    nearby.Add(other);
            }
            nearby.Sort((a, b) => b.city.DisplayPopulation.CompareTo(a.city.DisplayPopulation));
            ui.ShowInfo(city.DisplayName, subtitle, stats, "", nearby: nearby);
            Focus(null, marker.direction, marker.direction);
        }

        Vector2Int MapIdsAt(Vector2 uv)
        {
            var tex = idTexture;
            if (tex == null) return Vector2Int.zero;
            int x = Mathf.Clamp(Mathf.FloorToInt(uv.x * tex.width), 0, tex.width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(uv.y * tex.height), 0, tex.height - 1);
            Color32 pixel = tex.GetPixel(x, y);
            return new Vector2Int(pixel.r, pixel.g);
        }

        void CacheFootprints()
        {
            if (idTexture == null || _countryFootprints != null) return;
            int width = idTexture.width, height = idTexture.height;
            int channels = idTexture.format switch
            {
                TextureFormat.RGB24 => 3,
                TextureFormat.RGBA32 => 4,
                _ => 0
            };
            var pixels = channels > 0 ? idTexture.GetPixelData<byte>(0) : default;
            Color32 ReadId(int x, int y)
            {
                if (!pixels.IsCreated) return idTexture.GetPixel(x, y);
                int i = (y * width + x) * channels;
                return new Color32(pixels[i], pixels[i + 1], pixels[i + 2], 255);
            }

            _countryFootprints = new List<Vector3>[256];
            _regionFootprints = new List<Vector3>[256];
            int strideX = Mathf.Max(1, width / 360);
            int strideY = Mathf.Max(1, height / 180);
            for (int y = strideY / 2; y < height; y += strideY)
            for (int x = strideX / 2; x < width; x += strideX)
            {
                Color32 id = ReadId(x, y);
                if (id.r == 0 && id.g == 0) continue;
                Vector3 point = _view.MapDirection((x + 0.5f) / width, (y + 0.5f) / height);
                if (id.r > 0) (_countryFootprints[id.r] ??= new List<Vector3>()).Add(point);
                if (id.g > 0) (_regionFootprints[id.g] ??= new List<Vector3>()).Add(point);
            }

            if (DataStore.CountryByIso.TryGetValue(DataStore.VietnamIsoCode, out var vietnam))
                IncludeVietnamIslands(vietnam.id, ReadId);
        }

        void IncludeVietnamIslands(int country, Func<int, int, Color32> readId)
        {
            int width = idTexture.width, height = idTexture.height;
            int west = Mathf.FloorToInt((110f + 180f) / 360f * width);
            int east = Mathf.CeilToInt((119f + 180f) / 360f * width);
            int south = Mathf.FloorToInt((6f + 90f) / 180f * height);
            int north = Mathf.CeilToInt((18f + 90f) / 180f * height);
            int left = east, right = west - 1, bottom = north, top = south - 1;
            for (int y = south; y < north; y++)
            for (int x = west; x < east; x++)
            {
                Color32 id = readId(x, y);
                if (id.r != country || id.b != 255) continue;
                left = Mathf.Min(left, x);
                right = Mathf.Max(right, x);
                bottom = Mathf.Min(bottom, y);
                top = Mathf.Max(top, y);
            }
            if (left > right) return;

            var points = _countryFootprints[country] ??= new List<Vector3>();
            float u0 = (float)left / width, u1 = (right + 1f) / width;
            float v0 = (float)bottom / height, v1 = (top + 1f) / height;
            points.Add(_view.MapDirection(u0, v0));
            points.Add(_view.MapDirection(u0, v1));
            points.Add(_view.MapDirection(u1, v0));
            points.Add(_view.MapDirection(u1, v1));
        }

        void Focus(IReadOnlyList<Vector3> footprint, Vector3 fallbackDirection, Vector3 tappedDirection, bool country = false)
        {
            _selectedFootprint = footprint ?? Array.Empty<Vector3>();
            Vector3 center = Vector3.zero;
            foreach (Vector3 point in _selectedFootprint)
                center += point * Mathf.Sqrt(Mathf.Max(0f, 1f - point.y * point.y));
            _selectedDirection = center.sqrMagnitude > 0.000001f ? center.normalized : fallbackDirection;
            _tappedDirection = tappedDirection;
            _countrySelected = country;
            ReframeSelection();
        }

        void ReframeSelection()
        {
            if (_selectedDirection == Vector3.zero) return;
            _controller.FocusSelection(_selectedDirection, _selectedFootprint, _tappedDirection,
                ui.GetGlobeScreenRect(), _gestures.maxScale, _countrySelected);
        }

        static string RegionNameVi(string regionId)
        {
            return DataStore.FindRegion(regionId)?.name_vi ?? regionId ?? "";
        }

        static InfoStat NumRow(string label, double value, string unit)
        {
            return value < 0 ? new InfoStat(label, NoData, "") : new InfoStat(label, FmtVN(value), unit);
        }

        static string FmtVN(double value) => value.ToString("#,##0.##", NumberFormat);
    }
}
