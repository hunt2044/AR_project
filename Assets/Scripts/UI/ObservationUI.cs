using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ARGlobe
{
    [Serializable]
    public class InfoStat
    {
        public string label, value, unit;
        public InfoStat(string label, string value, string unit) { this.label = label; this.value = value; this.unit = unit; }
    }

    [RequireComponent(typeof(Canvas))]
    public class ObservationUI : MonoBehaviour
    {
        [Header("Tham chiếu")]
        public LayerManager layerManager;
        [SerializeField] RectTransform _root;
        [SerializeField] CanvasGroup _cityLabels;
        [SerializeField] Text _cityLabelTemplate;
        [SerializeField] Sprite _circle;
        [SerializeField] Layout _portraitLayout, _landscapeLayout;

        [Header("Chiều cao tối đa của thẻ")]
        [Range(1f, 2f)] public float landscapeCardMaxHeightRatio = 1.3f;
        [Range(0.2f, 0.6f)] public float portraitCardMaxHeightRatio = 0.36f;

        [Serializable]
        sealed class Layout
        {
            public RectTransform root, hint, sheet, card, header, headerLine;
            public Image hintLedImage, titleSwatch;
            public Button close;
            public Text sheetIndex, title, subtitle, note;
            public Dropdown dropdown;
            public ScrollRect scrollRect;
            public GridLayoutGroup rowsGrid;
            public VerticalLayoutGroup statsLayout;
            public float headerGap, minScrollHeight;

            [Header("Mẫu trong Templates")]
            public LayoutElement legendRow, divider;
            public Image frameTemplate;
            public Button nearbyTemplate;
            public Text nearbyTitle, statLabel, statValue, statUnit;
            public HorizontalLayoutGroup statRow;
            public VerticalLayoutGroup statCell;

            [Header("Tìm kiếm")]
            public RectTransform searchButton, searchPanel, searchList;
            public Button cancelSearch;
            public InputField query;
            public ScrollRect results;
            public Text message;
            public SearchRow[] searchRows;
        }

        [Serializable]
        sealed class SearchRow
        {
            public RectTransform rect;
            public Text title, detail;
            [NonSerialized] public int index;
        }

        public event Action InfoClosed;
        internal event Action<CityRef> NearbyCitySelected;
        internal event Action ScreenLayoutChanged;

        internal event Func<GlobeSearch.Result, bool> SearchSelected;
        internal CanvasGroup CityLabels => _cityLabels;
        internal bool SearchOpen => _ui.searchPanel.gameObject.activeSelf;

        Layout _ui;
        bool Portrait => _ui == _portraitLayout;
        RectTransform Rows => (RectTransform)_ui.rowsGrid.transform;
        RectTransform Stats => (RectTransform)_ui.statsLayout.transform;
        readonly Vector3[] _panelCorners = new Vector3[4];

        bool _trackingFound;
        bool _infoMode;
        string _infoTitle = "", _infoSubtitle = "", _infoBody = "";
        Color? _infoColor;
        IReadOnlyList<InfoStat> _infoStats;
        IReadOnlyList<CityRef> _nearby;
        Rect _lastSafe;
        Vector2Int _lastScreen;
        readonly List<GlobeSearch.Result> _matches = new();
        GlobeSearch _search;
        float _rowHeight, _keyboardHeight;
        GlobeSearch.Result _waiting;
        bool _cancelRequested;

        void Awake()
        {
            _ui = Screen.height >= Screen.width ? _portraitLayout : _landscapeLayout;
            Bind(_portraitLayout);
            Bind(_landscapeLayout);
        }

        void Bind(Layout layout)
        {
            layout.searchPanel.gameObject.SetActive(false);
            layout.legendRow.transform.parent.gameObject.SetActive(false);
            layout.sheet.gameObject.SetActive(true);
            layout.searchButton.gameObject.SetActive(true);
            layout.root.gameObject.SetActive(layout == _ui);
            layout.close.onClick.AddListener(CloseInfo);
            layout.dropdown.onValueChanged.AddListener(OnDropdownChanged);
            layout.searchButton.GetComponent<Button>().onClick.AddListener(OpenSearch);
            layout.cancelSearch.onClick.AddListener(CloseSearch);
            layout.query.onValueChanged.AddListener(FindPlaces);
            layout.query.onEndEdit.AddListener(_ => _cancelRequested = layout.query.wasCanceled);
            layout.results.onValueChanged.AddListener(_ => BindRows());
            foreach (var row in layout.searchRows)
                row.rect.GetComponent<Button>().onClick.AddListener(() => Choose(row.index));
        }

        void Start()
        {
            if (layerManager == null)
            {
                Debug.LogError("ObservationUI cần LayerManager.", this);
                enabled = false;
                return;
            }
            layerManager.ViewChanged += OnViewChanged;
            layerManager.LegendChanged += OnLegendChanged;
            PopulateDropdown(_portraitLayout.dropdown);
            PopulateDropdown(_landscapeLayout.dropdown);
            ApplyLayout();
        }

        void Update()
        {
            if (Screen.width != _lastScreen.x || Screen.height != _lastScreen.y || Screen.safeArea != _lastSafe)
                ApplyLayout();

            UpdateSearch();

            if (_ui.hint.gameObject.activeSelf)
                _ui.hintLedImage.canvasRenderer.SetAlpha(Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f ? 1f : 0.25f);
        }

        void LateUpdate()
        {
            if (!SearchOpen) layerManager.UpdateCityLabels(this);
        }

        void OnDestroy()
        {
            if (layerManager != null)
            {
                layerManager.ViewChanged -= OnViewChanged;
                layerManager.LegendChanged -= OnLegendChanged;
            }
        }

        public void ShowInfo(string title, string subtitle, IReadOnlyList<InfoStat> stats, string body,
            Color? color = null, IReadOnlyList<CityRef> nearby = null)
        {
            _infoMode = true;
            _infoTitle = title ?? "";
            _infoSubtitle = subtitle ?? "";
            _infoBody = body ?? "";
            _infoColor = color;
            _nearby = nearby;
            _infoStats = stats;
            RefreshCard();
        }

        internal Rect GetGlobeScreenRect(bool updateLayout = true)
        {
            if (updateLayout) Canvas.ForceUpdateCanvases();
            Rect available = Screen.safeArea;
            float panelTop = Mathf.Max(PanelTop(_ui.card), PanelTop(_ui.sheet));
            available.yMin = Mathf.Clamp(panelTop, available.yMin, available.yMax);
            if (_ui.searchButton.gameObject.activeInHierarchy)
            {
                _ui.searchButton.GetWorldCorners(_panelCorners);
                float searchBottom = RectTransformUtility.WorldToScreenPoint(null, _panelCorners[0]).y;
                available.yMax = Mathf.Clamp(searchBottom, available.yMin, available.yMax);
            }
            return available;
        }

        float PanelTop(RectTransform panel)
        {
            if (!panel.gameObject.activeInHierarchy) return 0f;
            panel.GetWorldCorners(_panelCorners);
            return RectTransformUtility.WorldToScreenPoint(null, _panelCorners[1]).y;
        }

        public void CloseInfo()
        {
            if (!_infoMode) return;
            _infoMode = false;
            _nearby = null;
            _infoStats = null;
            RefreshCard();
            InfoClosed?.Invoke();
        }

        void OnDropdownChanged(int index)
        {
            var views = layerManager.Views;
            if (index >= 0 && index < views.Count)
                layerManager.SetView(views[index].id);
        }

        public void OnTrackingFound()
        {
            _trackingFound = true;
            if (_ui != null) _ui.hint.gameObject.SetActive(false);
        }

        public void OnTrackingLost()
        {
            _trackingFound = false;
            if (_ui != null) _ui.hint.gameObject.SetActive(!SearchOpen);
        }

        void OnViewChanged(ObservationView v)
        {
            SyncDropdown(v.id);
            if (_infoMode) CloseInfo();
            else RefreshCard();
        }

        void OnLegendChanged()
        {
            if (!_infoMode) RefreshCard();
        }

        void PopulateDropdown(Dropdown dropdown)
        {
            dropdown.ClearOptions();
            foreach (var view in layerManager.Views)
                dropdown.options.Add(new Dropdown.OptionData(view.label));
        }

        void SyncDropdown(string viewId)
        {
            var views = layerManager.Views;
            int index = 0;
            for (int i = 0; i < views.Count; i++)
                if (views[i].id == viewId) { index = i; break; }
            _ui.dropdown.SetValueWithoutNotify(index);
            _ui.dropdown.RefreshShownValue();
            _ui.sheetIndex.text = $"{index + 1:00} / {views.Count:00}";
        }

        void ApplyLayout()
        {
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            _lastSafe = Screen.safeArea;
            if (Screen.width <= 0 || Screen.height <= 0) return;

            _root.anchorMin = _lastSafe.min / (Vector2)_lastScreen;
            _root.anchorMax = _lastSafe.max / (Vector2)_lastScreen;
            var next = Screen.height >= Screen.width ? _portraitLayout : _landscapeLayout;
            if (next != _ui) SwitchLayout(next);

            _rowHeight = _ui.searchRows[0].rect.rect.height;
            _ui.hint.gameObject.SetActive(!_trackingFound && !SearchOpen);
            SyncDropdown(layerManager.CurrentViewId);
            Canvas.ForceUpdateCanvases();
            if (SearchOpen) ResizeResults();
            else RefreshCard();
            ScreenLayoutChanged?.Invoke();
        }

        void SwitchLayout(Layout next)
        {
            bool searching = SearchOpen;
            bool typing = _ui.query.isFocused;
            var old = _ui;
            old.root.gameObject.SetActive(false);
            _ui = next;
            _ui.searchPanel.gameObject.SetActive(searching);
            _ui.searchButton.gameObject.SetActive(!searching);
            _ui.sheet.gameObject.SetActive(!searching);
            _ui.card.gameObject.SetActive(false);
            _ui.root.gameObject.SetActive(true);
            if (!searching) return;

            _cancelRequested = false;
            _ui.query.SetTextWithoutNotify(old.query.text);
            _ui.message.text = old.message.text;
            if (typing)
            {
                _ui.query.Select();
                _ui.query.ActivateInputField();
            }
        }

        void RefreshCard()
        {
            if (SearchOpen) return;
            var legend = _infoMode ? null : layerManager.GetLegend();
            bool hasRows = legend != null && legend.items.Count > 0;
            bool hasStats = _infoStats?.Count > 0;
            string note = _infoMode ? _infoBody : legend.note;
            string subtitle = _infoMode ? _infoSubtitle : hasRows ? "Chú giải" : "";
            bool show = _infoMode || hasRows || !string.IsNullOrEmpty(note);
            _ui.card.gameObject.SetActive(show);
            if (!show) return;

            _ui.title.text = _infoMode ? _infoTitle : legend.title;
            bool showSwatch = _infoMode && _infoColor.HasValue;
            _ui.titleSwatch.transform.parent.gameObject.SetActive(showSwatch);
            if (showSwatch) _ui.titleSwatch.color = _infoColor.Value;
            _ui.subtitle.text = Upper(subtitle);
            _ui.subtitle.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));
            _ui.close.transform.parent.gameObject.SetActive(_infoMode);

            Rows.gameObject.SetActive(hasRows);
            ClearChildren(Rows);
            if (hasRows)
                foreach (var item in legend.items)
                    CreateLegendRow(item, layerManager.CurrentView.fill == LayerManager.CityTint);

            Stats.gameObject.SetActive(hasStats);
            ClearChildren(Stats);
            if (hasStats) BuildStats();
            if (hasStats && _nearby?.Count > 0) BuildNearbyCities();

            _ui.note.text = note;
            _ui.note.color = _infoMode ? _ui.title.color : _ui.subtitle.color;
            _ui.note.gameObject.SetActive(!string.IsNullOrEmpty(note));

            LayoutCard();
        }

        void LayoutCard()
        {
            var scroll = _ui.scrollRect;
            var viewport = scroll.viewport;
            float width = viewport.rect.width;
            bool continents = Rows.gameObject.activeSelf && layerManager.CurrentViewId == "L0";
            if (Rows.gameObject.activeSelf)
            {
                var grid = _ui.rowsGrid;
                float gap = grid.spacing.x;
                int columns = !Portrait && Rows.childCount >= 4 ? 2 : 1;
                if (continents)
                    columns = Mathf.Clamp(Mathf.FloorToInt((width + gap) / (_ui.legendRow.minWidth + gap)), 1, Portrait ? 2 : 3);
                grid.constraintCount = columns;
                grid.cellSize = new Vector2((width + gap) / columns - gap, grid.cellSize.y);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_ui.header);
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            float padding = -_ui.header.anchoredPosition.y;
            float lineY = padding + _ui.header.rect.height + _ui.headerGap;
            float top = lineY + _ui.headerLine.rect.height + _ui.headerGap;
            _ui.headerLine.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, lineY, _ui.headerLine.rect.height);

            float min = Portrait ? 0f : _ui.sheet.rect.height;
            float max = Portrait ? _root.rect.height * portraitCardMaxHeightRatio : min * landscapeCardMaxHeightRatio;
            if (continents && !Portrait) max += _ui.headerGap * 3f;
            float contentHeight = LayoutUtility.GetPreferredHeight(scroll.content);
            float height = Mathf.Min(contentHeight, Mathf.Max(_ui.minScrollHeight, max - top - padding));
            viewport.SetInsetAndSizeFromParentEdge(RectTransform.Edge.Top, top, height);
            _ui.card.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(min, top + height + padding));
            scroll.StopMovement();
            scroll.content.anchoredPosition = Vector2.zero;
            scroll.enabled = contentHeight > height + 0.5f;
        }

        void CreateLegendRow(LegendItem item, bool circle)
        {
            var row = Instantiate(_ui.legendRow, Rows);
            var swatch = row.GetComponentInChildren<Image>();
            swatch.color = item.color;
            if (circle) swatch.sprite = _circle;
            else Instantiate(_ui.frameTemplate, swatch.transform);
            row.GetComponentInChildren<Text>().text = item.label;
        }

        void BuildNearbyCities()
        {
            Instantiate(_ui.nearbyTitle, Stats);
            foreach (var marker in _nearby)
            {
                if (marker == null) continue;
                var button = Instantiate(_ui.nearbyTemplate, Stats);
                button.onClick.AddListener(() => NearbyCitySelected?.Invoke(marker));
                var label = button.GetComponentInChildren<Text>();
                label.text = marker.city.DisplayName;
            }
        }

        void BuildStats()
        {
            float availableWidth = _ui.scrollRect.viewport.rect.width;
            float cellWidth = ((RectTransform)_ui.statCell.transform).rect.width;
            int columns = Mathf.Clamp(Mathf.FloorToInt(availableWidth / cellWidth), 1, Portrait ? 2 : 3);
            HorizontalLayoutGroup row = null;
            for (int i = 0; i < _infoStats.Count; i++)
            {
                if (i % columns == 0) row = Instantiate(_ui.statRow, Stats);
                else Instantiate(_ui.divider, row.transform);
                AddStat(row.transform, _infoStats[i]);
            }
        }

        void AddStat(Transform row, InfoStat stat)
        {
            var cell = Instantiate(_ui.statCell, row);

            var label = Instantiate(_ui.statLabel, cell.transform);
            label.text = Upper(stat.label);

            var value = Instantiate(_ui.statValue, cell.transform);
            value.text = (stat.value ?? "").Replace(' ', '\u00a0');

            if (string.IsNullOrEmpty(stat.unit)) return;
            var unit = Instantiate(_ui.statUnit, cell.transform);
            unit.text = stat.unit;
        }

        void OpenSearch()
        {
            _cancelRequested = false;
            _search ??= new GlobeSearch();
            _ui.searchButton.gameObject.SetActive(false);
            _ui.hint.gameObject.SetActive(false);
            _ui.card.gameObject.SetActive(false);
            _ui.sheet.gameObject.SetActive(false);
            CityLabels.gameObject.SetActive(false);
            _ui.searchPanel.gameObject.SetActive(true);
            _ui.query.SetTextWithoutNotify("");
            FindPlaces("");
            _ui.query.Select();
            _ui.query.ActivateInputField();
        }

        internal void CloseSearch()
        {
            _waiting = null;
            _ui.query.DeactivateInputField();
            _ui.searchPanel.gameObject.SetActive(false);
            _ui.searchButton.gameObject.SetActive(true);
            _ui.hint.gameObject.SetActive(!_trackingFound);
            _ui.sheet.gameObject.SetActive(true);
            RefreshCard();
        }

        void Choose(int index)
        {
            if (index < 0 || index >= _matches.Count) return;
            TryOpen(_matches[index]);
        }

        void TryOpen(GlobeSearch.Result item)
        {
            if (layerManager.view.CanInteract && SearchSelected?.Invoke(item) == true) return;
            _ui.query.DeactivateInputField();
            _waiting = layerManager.view.CanInteract ? null : item;
            _ui.message.text = _waiting == null ? "Không thể mở kết quả này."
                : "Hướng camera vào thẻ để xem " + item.title;
            ResizeResults();
        }

        void UpdateSearch()
        {
            if (!SearchOpen) return;
            if (Input.GetKeyDown(KeyCode.Escape) || _cancelRequested)
            {
                CloseSearch();
                return;
            }
            if (_waiting != null && layerManager.view.CanInteract)
            {
                TryOpen(_waiting);
                return;
            }
            if (_keyboardHeight != TouchScreenKeyboard.area.yMax) ResizeResults();
        }

        void FindPlaces(string query)
        {
            _waiting = null;
            _search.Find(query, _matches);
            _ui.message.text = !string.IsNullOrWhiteSpace(query) && _matches.Count == 0 ? "Không tìm thấy kết quả" : "";
            _ui.results.StopMovement();
            ResizeResults();
        }

        void ResizeResults()
        {
            _keyboardHeight = TouchScreenKeyboard.area.yMax;
            bool message = _ui.message.text.Length > 0;
            int count = message ? 1 : _matches.Count;
            var list = _ui.searchList;
            var results = _ui.results;
            list.gameObject.SetActive(count > 0);
            _ui.message.gameObject.SetActive(message);
            results.viewport.gameObject.SetActive(!message);
            float keyboard = Mathf.Max(0f, _keyboardHeight - _lastSafe.yMin) * _root.rect.height / _lastSafe.height;
            float available = _root.rect.height + list.anchoredPosition.y - keyboard + _ui.searchButton.anchoredPosition.y;
            float height = Mathf.Min(Mathf.Max(_rowHeight, available), Mathf.Min(_ui.searchRows.Length - 1, count) * _rowHeight);
            list.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            results.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, count * _rowHeight);
            results.content.anchoredPosition = Vector2.zero;
            results.vertical = count * _rowHeight > height;
            BindRows();
        }

        void BindRows()
        {
            if (!SearchOpen || _rowHeight <= 0) return;
            int first = Mathf.Max(0, Mathf.FloorToInt(_ui.results.content.anchoredPosition.y / _rowHeight));
            for (int i = 0; i < _ui.searchRows.Length; i++)
            {
                var row = _ui.searchRows[i];
                int index = first + i;
                row.rect.gameObject.SetActive(index < _matches.Count);
                if (index >= _matches.Count) continue;
                row.index = index;
                row.title.text = _matches[index].title;
                row.detail.text = _matches[index].detail;
                row.rect.anchoredPosition = new Vector2(row.rect.anchoredPosition.x, -index * _rowHeight);
            }
        }

        internal Text CreateCityLabel(string name)
        {
            var label = Instantiate(_cityLabelTemplate, CityLabels.transform);
            label.name = label.text = name;
            label.gameObject.SetActive(true);
            label.rectTransform.sizeDelta = new Vector2(label.preferredWidth + 12f, label.fontSize * 1.25f);
            return label;
        }

        static string Upper(string value) => value?.ToUpperInvariant() ?? "";

        static void ClearChildren(RectTransform rt)
        {
            for (int i = rt.childCount - 1; i >= 0; i--)
            {
                var c = rt.GetChild(i).gameObject;
                c.SetActive(false);
                c.transform.SetParent(null, false);
                Destroy(c);
            }
        }
    }
}
