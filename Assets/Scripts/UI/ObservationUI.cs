using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ARGlobe
{
    /// <summary>Mot o so lieu tren the thong tin (vd. "Mat do" / "154" / "nguoi/km²").</summary>
    [Serializable]
    public class InfoStat
    {
        public string label, value, unit;
        public InfoStat(string label, string value, string unit) { this.label = label; this.value = value; this.unit = unit; }
    }

    /// <summary>Hiển thị bộ chọn lớp, chú giải, thông tin vùng chọn và hướng dẫn nhận marker.</summary>
    [RequireComponent(typeof(Canvas))]
    public partial class ObservationUI : MonoBehaviour
    {
        [Header("Tham chieu")]
        public LayerManager layerManager;
        [Tooltip("Assets/Fonts/Barlow-Regular.ttf. Để trống để dùng font mặc định của Unity.")]
        public Font fontRegular;
        [Tooltip("Assets/Fonts/Barlow-SemiBold.ttf")]
        public Font fontSemiBold;
        [Tooltip("Assets/Fonts/IBMPlexMono-Medium.ttf cho chữ số.")]
        public Font fontMono;

        [Header("Bo cuc")]
        [Tooltip("Phong to / thu nho toan bo UI.")]
        [Range(0.6f, 1.6f)] public float uiScale = 1f;
        [Tooltip("Man hinh ngang: ti le chieu rong khung Lop tren ca hang.")]
        [Range(0.25f, 0.6f)] public float landscapeSheetRatio = 0.38f;
        [Tooltip("Man hinh ngang: chieu rong toi da cua hang (don vi canvas, cao chuan 1080).")]
        public float landscapeMaxRowWidth = 1800f;
        [Tooltip("Man hinh ngang: the thong tin cao toi da = chieu cao khung Lop x he so nay; dai hon thi cuon.")]
        [Range(1f, 2f)] public float landscapeCardMaxHeightRatio = 1.3f;
        [Tooltip("Man hinh doc: the thong tin cao toi da = chieu cao vung an toan x he so nay; dai hon thi cuon.")]
        [Range(0.2f, 0.6f)] public float portraitCardMaxHeightRatio = 0.36f;

        [Header("Mau")]
        public Color accentColor = new Color(1f, 0.353f, 0.122f);   // #FF5A1F

        /// <summary>Nguoi dung bam nut dong (hoac doi lop) khi the dang hien thong tin doi tuong.</summary>
        public event Action InfoClosed;
        internal event Action<CityRef> NearbyCitySelected;
        internal event Action ScreenLayoutChanged;

        static readonly Color CPanel = Color.white;
        static readonly Color CInk   = DataStore.ParseColor("#121416");
        static readonly Color CMuted = DataStore.ParseColor("#5E6368");
        static readonly Color CHair  = DataStore.ParseColor("#D5D8DB");
        static readonly Color CHover = DataStore.ParseColor("#EEF0F1");
        static readonly Color CHintBg = new Color(0.071f, 0.078f, 0.086f, 0.94f);

        CanvasScaler _scaler;
        internal CanvasGroup CityLabels { get; private set; }
        RectTransform _root, _hint, _hintLed, _card, _sheet, _sheetLed, _scroll, _content, _rows, _stats,
                      _headerLine, _close, _closeIcon, _ddMarker, _ddSep, _itemLine;
        Text _hintText, _title, _subtitle, _note, _sheetLabel, _sheetIndex;
        Image _hintLedImg, _titleSwatch;
        readonly List<Image> _frames = new List<Image>();   // vien 1.5 px thiet ke
        readonly Vector3[] _panelCorners = new Vector3[4];
        ScrollRect _scrollRect;
        GridLayoutGroup _rowsGrid;
        VerticalLayoutGroup _contentLayout, _statsLayout;
        Dropdown _dropdown;

        // trang thai
        bool _trackingFound;
        bool _infoMode;
        string _infoTitle = "", _infoSubtitle = "", _infoBody = "";
        Color? _infoColor;
        readonly List<InfoStat> _infoStats = new List<InfoStat>();
        IReadOnlyList<CityRef> _nearby;
        bool _portrait = true;
        float _m = 2.7f;            // so don vi canvas cho 1 "px" thiet ke
        float _cardMaxH, _cardMinH;
        int _legendCols = 1;
        Rect _lastSafe;
        Vector2Int _lastScreen;

        //====================================================================
        // vong doi
        //====================================================================
        void Awake()
        {
            Build();
            BuildSearch();
        }

        void Start()
        {
            if (layerManager == null) layerManager = FindAnyObjectByType<LayerManager>();
            if (layerManager != null)
            {
                layerManager.ViewChanged += OnViewChanged;
                layerManager.LegendChanged += OnLegendChanged;
                PopulateDropdown();
            }
            else Debug.LogWarning("[ARGlobe] ObservationUI: chua gan LayerManager.");

            ApplyLayout();
        }

        void Update()
        {
            if (Screen.width != _lastScreen.x || Screen.height != _lastScreen.y || Screen.safeArea != _lastSafe)
                ApplyLayout();

            UpdateSearch();

            // den bao nhap nhay khi dang tim the danh dau
            if (_hintLedImg != null && _hint.gameObject.activeSelf)
            {
                var c = accentColor;
                c.a = Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f ? 1f : 0.25f;
                _hintLedImg.color = c;
            }
        }

        void LateUpdate()
        {
            if (!SearchOpen && layerManager != null) layerManager.UpdateCityLabels(this);
        }

        void OnDestroy()
        {
            if (_dropdown != null) _dropdown.onValueChanged.RemoveListener(OnDropdownChanged);
            if (layerManager != null)
            {
                layerManager.ViewChanged -= OnViewChanged;
                layerManager.LegendChanged -= OnLegendChanged;
            }
        }

        //====================================================================
        // API cong khai
        //====================================================================
        /// <summary>Hiển thị thông tin đối tượng được chọn trên thẻ chú giải.</summary>
        public void ShowInfo(string title, string subtitle, IList<InfoStat> stats, string body,
            Color? color = null, IReadOnlyList<CityRef> nearby = null)
        {
            _infoMode = true;
            _infoTitle = title ?? "";
            _infoSubtitle = subtitle ?? "";
            _infoBody = body ?? "";
            _infoColor = color;
            _nearby = nearby;
            _infoStats.Clear();
            if (stats != null) _infoStats.AddRange(stats);
            RefreshCard();
        }

        internal Rect GetGlobeScreenRect(bool updateLayout = true)
        {
            if (updateLayout) Canvas.ForceUpdateCanvases();
            Rect available = Screen.safeArea;
            float panelTop = Mathf.Max(PanelTop(_card), PanelTop(_sheet));
            available.yMin = Mathf.Clamp(panelTop, available.yMin, available.yMax);
            if (_searchButton != null && _searchButton.gameObject.activeInHierarchy)
            {
                _searchButton.GetWorldCorners(_panelCorners);
                float searchBottom = RectTransformUtility.WorldToScreenPoint(null, _panelCorners[0]).y;
                available.yMax = Mathf.Clamp(searchBottom, available.yMin, available.yMax);
            }
            return available;
        }

        float PanelTop(RectTransform panel)
        {
            if (panel == null || !panel.gameObject.activeInHierarchy) return 0f;
            panel.GetWorldCorners(_panelCorners);
            return RectTransformUtility.WorldToScreenPoint(null, _panelCorners[1]).y;
        }

        /// <summary>Dong thong tin doi tuong, quay ve chu giai. Phat InfoClosed neu dang mo.</summary>
        public void CloseInfo()
        {
            if (!_infoMode) return;
            _infoMode = false;
            _nearby = null;
            _infoStats.Clear();
            RefreshCard();
            InfoClosed?.Invoke();
        }

        void OnDropdownChanged(int index)
        {
            if (layerManager == null) return;
            var views = layerManager.Views;
            if (index >= 0 && index < views.Count)
                layerManager.SetView(views[index].id);
        }

        public void OnTrackingFound()
        {
            _trackingFound = true;
            if (_hint != null) _hint.gameObject.SetActive(false);
        }

        public void OnTrackingLost()
        {
            _trackingFound = false;
            if (_hint != null) _hint.gameObject.SetActive(!SearchOpen);
        }

        //====================================================================
        // su kien LayerManager
        //====================================================================
        void OnViewChanged(ObservationView v)
        {
            if (v != null) SyncDropdown(v.id);
            if (_infoMode) CloseInfo();   // doi lop -> dong the thong tin (LayerManager da xoa chon)
            else RefreshCard();
        }

        void OnLegendChanged()
        {
            if (!_infoMode) RefreshCard();
        }

        //====================================================================
        // dung UI
        //====================================================================
        void Build()
        {
            _scaler = GetComponent<CanvasScaler>();
            if (_scaler == null) _scaler = gameObject.AddComponent<CanvasScaler>();
            if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();

            _root = NewRect("ARGlobeUI", transform);
            Stretch(_root);

            var cityLabels = NewRect("City Labels", _root);
            Stretch(cityLabels);
            cityLabels.gameObject.AddComponent<Canvas>();
            CityLabels = cityLabels.gameObject.AddComponent<CanvasGroup>();
            CityLabels.blocksRaycasts = false;
            cityLabels.gameObject.SetActive(false);

            // --- goi y tracking ---
            _hint = NewRect("Hint", _root);
            AddImage(_hint, CHintBg, false);
            _hintLed = NewRect("Led", _hint);
            _hintLedImg = AddImage(_hintLed, accentColor, false);
            _hintText = NewText("Text", _hint, Color.white, TextAnchor.MiddleCenter);
            Stretch(_hintText.rectTransform);
            _hintText.text = Upper("Hướng camera vào thẻ đánh dấu");
            _hint.gameObject.SetActive(!_trackingFound);

            // --- the thong tin / chu giai ---
            _card = NewRect("InfoCard", _root);
            AddImage(_card, CPanel, true);                  // chan cham xuyen xuong qua cau

            _title = NewText("Title", _card, CInk, TextAnchor.UpperLeft);
            var swatch = NewRect("SelectedRegionColor", _card);
            _titleSwatch = AddImage(swatch, Color.white, false);
            AddFrame(swatch);
            _subtitle = NewText("Subtitle", _card, CMuted, TextAnchor.UpperLeft);
            _headerLine = NewRect("HeaderLine", _card);
            AddImage(_headerLine, CHair, false);

            _close = NewRect("Close", _card);
            var closeBackground = AddImage(_close, CPanel, true);
            var btn = _close.gameObject.AddComponent<Button>();
            btn.targetGraphic = closeBackground;
            var cb = btn.colors;
            cb.normalColor = Color.white; cb.highlightedColor = CHover; cb.pressedColor = CHair; cb.selectedColor = Color.white;
            btn.colors = cb;
            btn.onClick.AddListener(CloseInfo);
            AddFrame(_close);
            _closeIcon = NewRect("Icon", _close);
            var ci = AddImage(_closeIcon, CInk, false);
            ci.sprite = UISprites.Close; ci.type = Image.Type.Simple; ci.preserveAspect = true;
            _closeIcon.anchorMin = _closeIcon.anchorMax = new Vector2(0.5f, 0.5f);

            _scroll = NewRect("Scroll", _card);
            AddImage(_scroll, new Color(1f, 1f, 1f, 0f), true);
            _scroll.gameObject.AddComponent<RectMask2D>();
            _scrollRect = _scroll.gameObject.AddComponent<ScrollRect>();
            _scrollRect.horizontal = false;
            _scrollRect.vertical = true;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;
            _scrollRect.inertia = true;
            _scrollRect.scrollSensitivity = 20f;

            _content = NewRect("Content", _scroll);
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;
            _content.sizeDelta = Vector2.zero;
            _contentLayout = AddVerticalLayout(_content);
            var fit = _content.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _scrollRect.viewport = _scroll;
            _scrollRect.content = _content;

            _rows = NewRect("Rows", _content);
            _rowsGrid = _rows.gameObject.AddComponent<GridLayoutGroup>();
            _rowsGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            _rowsGrid.startAxis = GridLayoutGroup.Axis.Horizontal;
            _rowsGrid.childAlignment = TextAnchor.UpperLeft;

            _stats = NewRect("Stats", _content);
            _statsLayout = AddVerticalLayout(_stats);
            _note = NewText("Note", _content, CMuted, TextAnchor.UpperLeft);

            AddFrame(_card);                          // ve sau cung -> nam tren noi dung

            // --- khung "LOP THONG TIN" ---
            _sheet = NewRect("LayerSheet", _root);
            AddImage(_sheet, CPanel, true);
            _sheetLed = NewRect("Led", _sheet);
            AddImage(_sheetLed, accentColor, false);
            _sheetLabel = NewText("Label", _sheet, CMuted, TextAnchor.MiddleLeft);
            _sheetLabel.text = Upper("Lớp thông tin");
            _sheetIndex = NewText("Index", _sheet, CMuted, TextAnchor.MiddleRight);
            _dropdown = BuildDropdown(_sheet);
            AddFrame(_sheet);
        }

        Dropdown BuildDropdown(RectTransform parent)
        {
            var res = new DefaultControls.Resources { dropdown = UISprites.Chevron };
            var go = DefaultControls.CreateDropdown(res);
            go.name = "LayerDropdown";
            go.transform.SetParent(parent, false);
            var dd = go.GetComponent<Dropdown>();
            // Do not leave the old and new selection marks visible during a fade
            // when the first L3 frame takes longer to construct on mobile.
            dd.alphaFadeSpeed = 0f;

            var bg = go.GetComponent<Image>();
            bg.sprite = null;
            bg.type = Image.Type.Simple;
            bg.color = CPanel;
            bg.raycastTarget = true;
            var cbd = dd.colors;
            cbd.normalColor = Color.white; cbd.highlightedColor = Color.white; cbd.pressedColor = CHover; cbd.selectedColor = Color.white;
            dd.colors = cbd;
            AddFrame((RectTransform)go.transform);

            // o vuong cam ben trai + vach ngan o mui ten
            _ddMarker = NewRect("Marker", go.transform);
            AddImage(_ddMarker, accentColor, false);
            _ddSep = NewRect("Separator", go.transform);
            AddImage(_ddSep, CInk, false);

            if (dd.captionText != null) { dd.captionText.color = CInk; dd.captionText.alignment = TextAnchor.MiddleLeft; }
            var arrow = go.transform.Find("Arrow");
            if (arrow != null)
            {
                var ai = arrow.GetComponent<Image>();
                if (ai != null) { ai.sprite = UISprites.Chevron; ai.color = CInk; ai.preserveAspect = true; }
            }

            // danh sach xo xuong
            var tpl = dd.template;
            if (tpl != null)
            {
                var ti = tpl.GetComponent<Image>();
                if (ti != null) { ti.sprite = null; ti.type = Image.Type.Simple; ti.color = CPanel; }
                var sr = tpl.GetComponent<ScrollRect>();
                if (sr != null && sr.verticalScrollbar != null)
                {
                    var bar = sr.verticalScrollbar.gameObject;
                    sr.verticalScrollbar = null;
                    Destroy(bar);
                }
                var vp = tpl.Find("Viewport");
                if (vp != null)
                {
                    var vi = vp.GetComponent<Image>();
                    if (vi != null) { vi.sprite = null; vi.type = Image.Type.Simple; vi.color = Color.white; }
                }
                AddFrame(tpl);
            }
            if (dd.itemText != null)
            {
                dd.itemText.color = CInk;
                var item = dd.itemText.transform.parent;
                var toggle = item != null ? item.GetComponent<Toggle>() : null;
                if (toggle != null)
                {
                    var ib = toggle.targetGraphic as Image;
                    if (ib != null) { ib.sprite = null; ib.type = Image.Type.Simple; ib.color = CHover; }
                    var cb = toggle.colors;
                    cb.normalColor = new Color(1f, 1f, 1f, 0f);
                    cb.highlightedColor = Color.white;
                    cb.pressedColor = Color.white;
                    cb.selectedColor = new Color(1f, 1f, 1f, 0f);
                    cb.colorMultiplier = 1f;
                    cb.fadeDuration = 0.05f;
                    toggle.colors = cb;
                    // muc dang chon: thanh cam ben trai (thay dau tick)
                    var mark = toggle.graphic as Image;
                    if (mark != null) { mark.sprite = null; mark.type = Image.Type.Simple; mark.color = accentColor; }
                    // vach manh giua cac muc
                    _itemLine = NewRect("Item Line", item);
                    AddImage(_itemLine, CHair, false);
                }
            }

            dd.ClearOptions();
            dd.onValueChanged.AddListener(OnDropdownChanged);
            return dd;
        }

        //====================================================================
        // dropdown
        //====================================================================
        void PopulateDropdown()
        {
            if (_dropdown == null || layerManager == null) return;
            var options = new List<string>();
            var views = layerManager.Views;
            for (int i = 0; i < views.Count; i++) options.Add(views[i].label);
            _dropdown.AddOptions(options);
            SyncDropdown(layerManager.CurrentViewId);
        }

        void SyncDropdown(string viewId)
        {
            if (_dropdown == null || layerManager == null) return;
            var views = layerManager.Views;
            int index = 0;
            for (int i = 0; i < views.Count; i++)
                if (views[i].id == viewId) { index = i; break; }
            _dropdown.SetValueWithoutNotify(index);
            _dropdown.RefreshShownValue();
            if (_sheetIndex != null)
                _sheetIndex.text = (index + 1).ToString("00") + " / " + Mathf.Max(1, views.Count).ToString("00");
        }

        //====================================================================
        // bo cuc
        //====================================================================
        void ApplyLayout()
        {
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            _lastSafe = Screen.safeArea;
            if (Screen.width <= 0 || Screen.height <= 0) return;

            _portrait = Screen.height >= Screen.width;
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            _scaler.referenceResolution = _portrait ? new Vector2(1080f, 1920f) : new Vector2(1920f, 1080f);
            _scaler.matchWidthOrHeight = _portrait ? 0f : 1f;
            _scaler.referencePixelsPerUnit = 100f;
            float unitsPerPx = _portrait ? 1080f / Screen.width : 1080f / Screen.height;

            // vung an toan
            Rect safe = _lastSafe;
            _root.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            _root.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
            _root.offsetMin = Vector2.zero;
            _root.offsetMax = Vector2.zero;
            float safeW = safe.width * unitsPerPx;
            float safeH = safe.height * unitsPerPx;

            float M = (_portrait ? 2.7f : 2.3f) * uiScale;
            _m = M;
            float line = Mathf.Max(2f, 1.5f * M);
            foreach (var f in _frames) UISprites.SetFrame(f, line);

            // so do khung Lop
            float edge = 8f * M;
            float padX = 20f * M;
            float topPad = 18f * M;
            float labelH = 14f * M;
            float labelGap = 10f * M;
            float ddH = 44f * M;
            float botPad = 18f * M;
            float sheetH = topPad + labelH + labelGap + ddH + botPad;
            float sheetW, cardW;

            if (_portrait)
            {
                sheetW = safeW - 2f * edge;
                cardW = sheetW - 2f * padX;
                Place(_sheet, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, edge), new Vector2(sheetW, sheetH));
                Place(_card, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, edge + sheetH + 12f * M), new Vector2(cardW, 100f));
                _cardMaxH = safeH * portraitCardMaxHeightRatio;
                _cardMinH = 0f;
                _legendCols = 1;
            }
            else
            {
                float gap = 12f * M;
                float rowW = Mathf.Min(safeW - 2f * edge, landscapeMaxRowWidth * uiScale);
                sheetW = rowW * landscapeSheetRatio;
                cardW = rowW - sheetW - gap;
                float left = -rowW * 0.5f;
                Place(_sheet, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(left, edge), new Vector2(sheetW, sheetH));
                Place(_card, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(left + sheetW + gap, edge), new Vector2(cardW, sheetH));
                _cardMaxH = sheetH * landscapeCardMaxHeightRatio;
                _cardMinH = sheetH;
                _legendCols = 2;
            }

            // hang nhan: [den cam] LOP THONG TIN ............ 02 / 06
            float led = 6f * M;
            Place(_sheetLed, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(padX, -topPad - labelH * 0.5f), new Vector2(led, led));
            var lr = _sheetLabel.rectTransform;
            Place(lr, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(padX + led + 8f * M, -topPad), new Vector2(sheetW * 0.6f, labelH));
            SetFont(_sheetLabel, FontKind.SemiBold, 11.5f * M);
            var ir = _sheetIndex.rectTransform;
            Place(ir, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-padX, -topPad), new Vector2(sheetW * 0.3f, labelH));
            SetFont(_sheetIndex, FontKind.Mono, 11f * M);

            var ddRt = _dropdown.GetComponent<RectTransform>();
            ddRt.anchorMin = new Vector2(0f, 0f);
            ddRt.anchorMax = new Vector2(1f, 0f);
            ddRt.pivot = new Vector2(0.5f, 0f);
            ddRt.sizeDelta = new Vector2(-2f * padX, ddH);
            ddRt.anchoredPosition = new Vector2(0f, botPad);
            StyleDropdown(ddH, M, line);

            LayoutSearch(safeW, M, edge);

            // goi y tracking
            float hintH = 34f * M;
            Place(_hint, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -edge * 2f),
                new Vector2(Mathf.Min(safeW - 2f * edge - 104f * M, 300f * M), hintH));
            Place(_hintLed, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f * M, 0f), new Vector2(6f * M, 6f * M));
            _hintText.rectTransform.offsetMin = new Vector2(24f * M, 0f);
            _hintText.rectTransform.offsetMax = new Vector2(-12f * M, 0f);
            SetFont(_hintText, FontKind.SemiBold, 12f * M);

            // nut dong
            float closeS = 28f * M;
            _close.sizeDelta = new Vector2(closeS, closeS);
            _closeIcon.sizeDelta = new Vector2(closeS * 0.6f, closeS * 0.6f);
            _closeIcon.anchoredPosition = Vector2.zero;

            RefreshCard();
            ScreenLayoutChanged?.Invoke();
        }

        void StyleDropdown(float ddH, float M, float line)
        {
            float cell = ddH;                                     // o mui ten vuong
            float marker = 8f * M;
            Place(_ddMarker, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f * M, 0f), new Vector2(marker, marker));
            _ddSep.anchorMin = new Vector2(1f, 0f);
            _ddSep.anchorMax = new Vector2(1f, 1f);
            _ddSep.pivot = new Vector2(0.5f, 0.5f);
            _ddSep.sizeDelta = new Vector2(line, 0f);
            _ddSep.anchoredPosition = new Vector2(-cell, 0f);

            if (_dropdown.captionText != null)
            {
                SetFont(_dropdown.captionText, FontKind.SemiBold, 16.5f * M);
                var r = _dropdown.captionText.rectTransform;
                r.offsetMin = new Vector2(14f * M + marker + 12f * M, 2f);
                r.offsetMax = new Vector2(-(cell + 10f * M), -2f);
            }
            var arrow = _dropdown.transform.Find("Arrow") as RectTransform;
            if (arrow != null)
            {
                arrow.anchorMin = arrow.anchorMax = new Vector2(1f, 0.5f);
                arrow.pivot = new Vector2(0.5f, 0.5f);
                arrow.sizeDelta = new Vector2(20f * M, 20f * M);
                arrow.anchoredPosition = new Vector2(-cell * 0.5f, 0f);
            }

            float itemH = 44f * M;
            int count = layerManager != null ? Mathf.Max(1, layerManager.Views.Count) : 6;
            var tpl = _dropdown.template;
            if (tpl != null)
            {
                tpl.sizeDelta = new Vector2(0f, count * itemH + 2f * line);
                tpl.anchoredPosition = new Vector2(0f, -4f * M);
                var vp = tpl.Find("Viewport") as RectTransform;
                if (vp != null)
                {
                    vp.anchorMin = Vector2.zero; vp.anchorMax = Vector2.one; vp.pivot = new Vector2(0f, 1f);
                    vp.offsetMin = new Vector2(line, line); vp.offsetMax = new Vector2(-line, -line);
                }
            }
            if (_dropdown.itemText != null)
            {
                SetFont(_dropdown.itemText, FontKind.Regular, 16f * M);
                var item = _dropdown.itemText.transform.parent as RectTransform;
                if (item != null)
                {
                    item.sizeDelta = new Vector2(item.sizeDelta.x, itemH);
                    var content = item.parent as RectTransform;
                    if (content != null) content.sizeDelta = new Vector2(content.sizeDelta.x, itemH);
                    var toggle = item.GetComponent<Toggle>();
                    if (toggle != null)
                    {
                        var ib = toggle.targetGraphic as Image;
                        if (ib != null) Stretch(ib.rectTransform);
                        var mark = toggle.graphic as Image;
                        if (mark != null)
                        {
                            var mr = mark.rectTransform;
                            mr.anchorMin = new Vector2(0f, 0f); mr.anchorMax = new Vector2(0f, 1f);
                            mr.pivot = new Vector2(0f, 0.5f);
                            mr.sizeDelta = new Vector2(4f * M, 0f);
                            mr.anchoredPosition = Vector2.zero;
                        }
                    }
                }
                if (_itemLine != null)
                {
                    _itemLine.anchorMin = new Vector2(0f, 0f); _itemLine.anchorMax = new Vector2(1f, 0f);
                    _itemLine.pivot = new Vector2(0.5f, 0f);
                    _itemLine.sizeDelta = new Vector2(0f, Mathf.Max(1f, M));
                    _itemLine.anchoredPosition = Vector2.zero;
                }
                var lr = _dropdown.itemText.rectTransform;
                lr.offsetMin = new Vector2(18f * M, 1f);
                lr.offsetMax = new Vector2(-12f * M, -1f);
            }
        }

        //====================================================================
        // the thong tin / chu giai
        //====================================================================
        void RefreshCard()
        {
            if (_card == null || SearchOpen) return;
            float M = _m;

            string title, subtitle, note;
            List<LegendItem> items = null;
            bool circles = false;

            if (_infoMode)
            {
                title = _infoTitle; subtitle = _infoSubtitle; note = _infoBody;
            }
            else
            {
                var data = layerManager != null ? layerManager.GetLegend() : null;
                if (data == null) { _card.gameObject.SetActive(false); return; }
                title = data.title ?? "";
                note = data.note ?? "";
                items = data.items;
                subtitle = items != null && items.Count > 0 ? "Chú giải" : "";
                var cv = layerManager.CurrentView;
                circles = cv != null && cv.fill == "SCOPE_TINT";   // L3: cham do thi -> o mau tron
            }

            bool hasRows = !_infoMode && items != null && items.Count > 0;
            bool hasStats = _infoMode && _infoStats.Count > 0;
            bool show = _infoMode || hasRows || !string.IsNullOrEmpty(note);
            _card.gameObject.SetActive(show);
            if (!show) return;

            // dau the
            _title.text = title;
            SetFont(_title, FontKind.SemiBold, 18f * M);
            bool showSwatch = _infoMode && _infoColor.HasValue;
            _titleSwatch.gameObject.SetActive(showSwatch);
            if (showSwatch) _titleSwatch.color = _infoColor.Value;
            _subtitle.text = Upper(subtitle);
            SetFont(_subtitle, FontKind.SemiBold, 10.5f * M);
            _subtitle.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));
            _close.gameObject.SetActive(_infoMode);

            // noi dung
            _rows.gameObject.SetActive(hasRows);
            ClearChildren(_rows);
            if (hasRows) foreach (var it in items) CreateLegendRow(it, circles, M);

            _stats.gameObject.SetActive(hasStats);
            ClearChildren(_stats);
            if (hasStats) BuildStats(M);
            if (hasStats && _nearby != null && _nearby.Count > 0) BuildNearbyCities(M);

            _note.text = note;
            SetFont(_note, FontKind.Regular, 13f * M);
            _note.color = _infoMode ? CInk : CMuted;
            _note.gameObject.SetActive(!string.IsNullOrEmpty(note));

            _contentLayout.spacing = 8f * M;

            LayoutCard();
        }

        void LayoutCard()
        {
            float M = _m;
            float p = 14f * M;
            float w = _card.sizeDelta.x;
            float closeS = 28f * M;
            bool closeOn = _close.gameObject.activeSelf;

            // dau the
            bool swatchOn = _titleSwatch.gameObject.activeSelf;
            float titleInset = swatchOn ? 20f * M : 0f;
            float textW = w - 2f * p - titleInset - (closeOn ? closeS + 8f * M : 0f);
            var tr = _title.rectTransform;
            Place(tr, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(p + titleInset, -p), new Vector2(textW, 10f));
            float th = Mathf.Ceil(_title.preferredHeight);
            tr.sizeDelta = new Vector2(textW, th);
            if (swatchOn)
            {
                float swatchSize = 12f * M;
                Place(_titleSwatch.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(p, -p - 4f * M), new Vector2(swatchSize, swatchSize));
            }
            float headerH = th;
            if (_subtitle.gameObject.activeSelf)
            {
                var sr = _subtitle.rectTransform;
                Place(sr, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(p + titleInset, -p - th - 3f * M), new Vector2(textW, 10f));
                float sh = Mathf.Ceil(_subtitle.preferredHeight);
                sr.sizeDelta = new Vector2(textW, sh);
                headerH += 3f * M + sh;
            }
            if (closeOn)
            {
                Place(_close, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-p * 0.7f, -p * 0.7f), new Vector2(closeS, closeS));
                headerH = Mathf.Max(headerH, closeS - p * 0.3f);
            }

            // vach duoi dau the
            float hairH = Mathf.Max(1f, M);
            float lineGap = 8f * M;
            _headerLine.anchorMin = new Vector2(0f, 1f); _headerLine.anchorMax = new Vector2(1f, 1f);
            _headerLine.pivot = new Vector2(0.5f, 1f);
            _headerLine.sizeDelta = new Vector2(-2f * p, hairH);
            _headerLine.anchoredPosition = new Vector2(0f, -(p + headerH + lineGap));

            // vung cuon
            float cw = w - 2f * p;
            _scroll.anchorMin = new Vector2(0f, 1f);
            _scroll.anchorMax = new Vector2(1f, 1f);
            _scroll.pivot = new Vector2(0.5f, 1f);
            _scroll.sizeDelta = new Vector2(-2f * p, 10f);

            bool continentLegend = _rows.gameObject.activeSelf && layerManager.CurrentViewId == "L0";
            if (_rows.gameObject.activeSelf)
            {
                float gx = 16f * M;
                int cols = _rows.childCount >= 4 ? _legendCols : 1;
                if (continentLegend)
                    cols = Mathf.Clamp(Mathf.FloorToInt((cw + gx) / (112f * M + gx)), 1, _portrait ? 2 : 3);
                _rowsGrid.constraintCount = cols;
                _rowsGrid.spacing = new Vector2(gx, (_portrait ? 4f : 2f) * M);
                _rowsGrid.cellSize = new Vector2((cw - gx * (cols - 1)) / cols, (_portrait ? 24f : 22f) * M);
            }
            if (_stats.gameObject.activeSelf) _statsLayout.spacing = 10f * M;

            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            float contentH = LayoutUtility.GetPreferredHeight(_content);
            float top = p + headerH + lineGap + hairH + lineGap;   // noi dung bat dau duoi vach

            float cardMaxHeight = _cardMaxH + (continentLegend && !_portrait ? 24f * M : 0f);
            float maxScroll = Mathf.Max(40f * M, cardMaxHeight - (top + p));
            float scrollH = Mathf.Min(contentH, maxScroll);
            float cardH = top + scrollH + p;
            if (_cardMinH > 0f && cardH < _cardMinH)
            {
                cardH = _cardMinH;
                scrollH = Mathf.Min(contentH, cardH - (top + p));
            }

            _scroll.sizeDelta = new Vector2(-2f * p, scrollH);
            _scroll.anchoredPosition = new Vector2(0f, -top);
            _content.anchoredPosition = Vector2.zero;             // ve dau danh sach
            _scrollRect.velocity = Vector2.zero;
            _scrollRect.enabled = contentH > scrollH + 0.5f;     // khong cuon neu vua
            _card.sizeDelta = new Vector2(w, cardH);
        }

        void CreateLegendRow(LegendItem item, bool circle, float M)
        {
            var row = NewRect("Row", _rows);
            float s = 12f * M;
            var sw = NewRect("Swatch", row);
            Place(sw, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(s, s));
            var si = AddImage(sw, item.color, false);
            if (circle)
            {
                UISprites.SetRadius(si, s * 0.5f);              // cham do thi: tron
            }
            else
            {
                AddFrame(sw, thin: true);
            }

            var t = NewText("Label", row, CInk, TextAnchor.MiddleLeft);
            var trt = t.rectTransform;
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(s + 8f * M, 0f); trt.offsetMax = Vector2.zero;
            t.text = item.label;
            SetFont(t, FontKind.Regular, 13.5f * M);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;                     // nhan dai thi thu nho chu vua o
            t.resizeTextMinSize = Mathf.RoundToInt(10f * M);
            t.resizeTextMaxSize = Mathf.RoundToInt(13.5f * M);
        }

        void BuildNearbyCities(float M)
        {
            var heading = NewText("Nearby", _stats, CMuted, TextAnchor.MiddleLeft);
            heading.text = "Chọn đô thị lân cận";
            SetFont(heading, FontKind.SemiBold, 13f * M);
            foreach (var marker in _nearby)
            {
                if (marker == null) continue;
                var row = NewRect("CityChoice", _stats);
                row.gameObject.AddComponent<LayoutElement>().minHeight = 42f * M;
                var background = AddImage(row, CHover, true);
                var button = row.gameObject.AddComponent<Button>();
                button.targetGraphic = background;
                button.onClick.AddListener(() => NearbyCitySelected?.Invoke(marker));
                var label = NewText("Name", row, CInk, TextAnchor.MiddleCenter);
                Stretch(label.rectTransform);
                label.text = marker.city.DisplayName;
                SetFont(label, FontKind.SemiBold, 15f * M);
            }
        }

        void BuildStats(float M)
        {
            float availableWidth = _card.sizeDelta.x - 28f * M;
            int columns = Mathf.Clamp(Mathf.FloorToInt(availableWidth / (135f * M)), 1, _portrait ? 2 : 3);
            RectTransform row = null;
            for (int i = 0; i < _infoStats.Count; i++)
            {
                if (i % columns == 0)
                {
                    row = NewRect("StatRow", _stats);
                    var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                    layout.spacing = 14f * M;
                    layout.childControlWidth = true;
                    layout.childControlHeight = true;
                    layout.childForceExpandWidth = false;
                    layout.childForceExpandHeight = true;
                }
                else
                {
                    var div = NewRect("Divider", row);
                    AddImage(div, CHair, false);
                    var le = div.gameObject.AddComponent<LayoutElement>();
                    le.minWidth = le.preferredWidth = Mathf.Max(1f, M);
                }
                var st = _infoStats[i];
                var cell = NewRect("Stat", row);
                var cle = cell.gameObject.AddComponent<LayoutElement>();
                cle.minWidth = cle.preferredWidth = 0f;
                cle.flexibleWidth = 1f;
                AddVerticalLayout(cell).spacing = 2f * M;

                var l = NewText("Label", cell, CMuted, TextAnchor.UpperLeft);
                l.text = Upper(st.label ?? "");
                SetFont(l, FontKind.SemiBold, 10f * M);

                var val = NewText("Value", cell, CInk, TextAnchor.MiddleLeft);
                val.text = (st.value ?? "").Replace(' ', '\u00a0');
                SetFont(val, FontKind.Mono, 20f * M);
                val.verticalOverflow = VerticalWrapMode.Truncate;
                val.resizeTextForBestFit = true;
                val.resizeTextMinSize = Mathf.RoundToInt(12f * M);
                val.resizeTextMaxSize = Mathf.RoundToInt(20f * M);
                val.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f * M;

                if (!string.IsNullOrEmpty(st.unit))
                {
                    var unit = NewText("Unit", cell, CMuted, TextAnchor.UpperLeft);
                    unit.text = st.unit;
                    SetFont(unit, FontKind.Mono, 11f * M);
                }
            }
        }

        //====================================================================
        // tien ich
        //====================================================================
        enum FontKind { Regular, SemiBold, Mono }

        Font FontFor(FontKind kind)
        {
            if (kind == FontKind.Mono && fontMono != null) return fontMono;
            if (kind == FontKind.SemiBold && fontSemiBold != null) return fontSemiBold;
            if (fontRegular != null) return fontRegular;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        void SetFont(Text t, FontKind kind, float size)
        {
            if (t == null) return;
            t.font = FontFor(kind);
            bool fakeBold = kind == FontKind.SemiBold && fontSemiBold == null;
            t.fontStyle = fakeBold ? FontStyle.Bold : FontStyle.Normal;
            t.fontSize = Mathf.Max(8, Mathf.RoundToInt(size));
        }

        static Text NewText(string name, Transform parent, Color color, TextAnchor align)
        {
            var rt = NewRect(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.supportRichText = false;
            return t;
        }

        internal Text CreateCityLabel(string name)
        {
            var label = NewText(name, CityLabels.transform, Color.white, TextAnchor.MiddleCenter);
            label.text = name;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            SetFont(label, FontKind.SemiBold, 34f * uiScale);
            var rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(label.preferredWidth + 12f, label.fontSize * 1.25f);
            var outline = label.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.04f, 0.08f, 0.14f, 0.95f);
            outline.effectDistance = new Vector2(2f, -2f);
            return label;
        }

        static VerticalLayoutGroup AddVerticalLayout(RectTransform parent)
        {
            var layout = parent.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return layout;
        }

        void AddFrame(RectTransform parent, bool thin = false)
        {
            var frame = NewRect("Frame", parent);
            Stretch(frame);
            var image = AddImage(frame, CInk, false);
            UISprites.SetFrame(image, thin ? Mathf.Max(1f, _m) : Mathf.Max(2f, 1.5f * _m));
            // Viền mảnh của ô chú giải được tạo lại mỗi lần cập nhật thẻ.
            if (!thin) _frames.Add(image);
        }

        static string Upper(string s)
        {
            return string.IsNullOrEmpty(s) ? "" : s.ToUpperInvariant();
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        static Image AddImage(RectTransform rt, Color color, bool raycast)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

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

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        }

        static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = pivot;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
        }
    }
}
