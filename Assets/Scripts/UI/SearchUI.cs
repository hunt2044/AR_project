using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ARGlobe
{
    // Part of ObservationUI so search uses the same fonts, frames and safe area.
    public partial class ObservationUI
    {
        internal event Func<GlobeSearch.Result, bool> SearchSelected;
        internal bool SearchOpen => _searchPanel != null && _searchPanel.gameObject.activeSelf;

        sealed class SearchRow
        {
            public RectTransform rect;
            public Text title, detail;
            public int index;
        }

        readonly List<GlobeSearch.Result> _matches = new();
        readonly List<SearchRow> _searchRows = new();
        GlobeSearch _search;
        RectTransform _searchButton, _searchPanel, _searchBar, _cancelSearch, _searchList;
        InputField _query;
        ScrollRect _results;
        Text _message;
        float _searchWidth, _rowHeight, _keyboardHeight;
        GlobeSearch.Result _waiting;
        bool _cancelRequested;

        RectTransform SearchButton(string name, Transform parent, Sprite sprite, UnityEngine.Events.UnityAction action)
        {
            var rect = NewRect(name, parent);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = AddImage(rect, CPanel, true);
            button.onClick.AddListener(action);
            var icon = NewRect("Icon", rect);
            Stretch(icon);
            icon.anchorMin = Vector2.one * 0.24f;
            icon.anchorMax = Vector2.one * 0.76f;
            AddImage(icon, CInk, false).sprite = sprite;
            return rect;
        }

        void BuildSearch()
        {
            _searchButton = SearchButton("Search", _root, UISprites.Search, OpenSearch);
            AddFrame(_searchButton);
            _searchPanel = NewRect("SearchPanel", _root);
            Stretch(_searchPanel);
            AddImage(_searchPanel, new Color(0, 0, 0, 0.16f), true);
            _searchBar = NewRect("SearchBar", _searchPanel);
            AddImage(_searchBar, CPanel, true);

            var field = NewRect("Query", _searchBar);
            var background = AddImage(field, CPanel, true);
            var value = NewText("Value", field, CInk, TextAnchor.MiddleLeft);
            var placeholder = NewText("Placeholder", field, CMuted, TextAnchor.MiddleLeft);
            placeholder.text = "Tìm quốc gia, đô thị, khu vực";
            Stretch(value.rectTransform);
            Stretch(placeholder.rectTransform);
            _query = field.gameObject.AddComponent<InputField>();
            _query.targetGraphic = background;
            _query.textComponent = value;
            _query.placeholder = placeholder;
            _query.characterLimit = 80;
            _query.shouldHideMobileInput = true;
            _query.customCaretColor = true;
            _query.caretColor = accentColor;
            _query.onValueChanged.AddListener(FindPlaces);
            _query.onEndEdit.AddListener(_ => _cancelRequested = _query.wasCanceled);
            _cancelSearch = SearchButton("Cancel", _searchBar, UISprites.Close, CloseSearch);
            AddFrame(_searchBar);

            _searchList = NewRect("Results", _searchPanel);
            AddImage(_searchList, CPanel, true);
            _results = _searchList.gameObject.AddComponent<ScrollRect>();
            _results.horizontal = false;
            _results.movementType = ScrollRect.MovementType.Clamped;
            _results.scrollSensitivity = 60;
            var viewport = NewRect("Viewport", _searchList);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            _results.viewport = viewport;
            _results.content = NewRect("Content", viewport);
            _results.onValueChanged.AddListener(_ => BindRows());

            // Four visible results and one extra for partially visible items.
            for (int i = 0; i < 5; i++)
            {
                var rect = NewRect("Result", _results.content);
                var row = new SearchRow { rect = rect, index = -1 };
                var button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = AddImage(rect, CPanel, true);
                var colors = button.colors;
                colors.highlightedColor = CHover;
                colors.pressedColor = accentColor;
                button.colors = colors;
                button.onClick.AddListener(() => Choose(row.index));
                row.title = NewText("Title", rect, CInk, TextAnchor.MiddleLeft);
                row.detail = NewText("Detail", rect, CMuted, TextAnchor.MiddleLeft);
                var line = NewRect("Line", rect);
                Stretch(line);
                line.anchorMax = Vector2.right;
                line.sizeDelta = new Vector2(0, 2);
                AddImage(line, CHair, false);
                _searchRows.Add(row);
            }
            _message = NewText("Message", _searchList, CMuted, TextAnchor.MiddleCenter);
            Stretch(_message.rectTransform);
            AddFrame(_searchList);
            _searchPanel.gameObject.SetActive(false);
        }

        void OpenSearch()
        {
            _cancelRequested = false;
            _search ??= new GlobeSearch();
            _searchButton.gameObject.SetActive(false);
            _hint.gameObject.SetActive(false);
            _card.gameObject.SetActive(false);
            _sheet.gameObject.SetActive(false);
            CityLabels.gameObject.SetActive(false);
            _searchPanel.gameObject.SetActive(true);
            _query.SetTextWithoutNotify("");
            FindPlaces("");
            _query.Select();
            _query.ActivateInputField();
        }

        internal void CloseSearch()
        {
            _waiting = null;
            _query.DeactivateInputField();
            _searchPanel.gameObject.SetActive(false);
            _searchButton.gameObject.SetActive(true);
            _hint.gameObject.SetActive(!_trackingFound);
            _sheet.gameObject.SetActive(true);
            RefreshCard();
        }

        void Choose(int index)
        {
            if (index < 0 || index >= _matches.Count) return;
            var item = _matches[index];
            if (layerManager.view.CanInteract && SearchSelected?.Invoke(item) == true) return;
            _query.DeactivateInputField();
            _waiting = layerManager.view.CanInteract ? null : item;
            _message.text = _waiting == null ? "Không thể mở kết quả này."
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
                var item = _waiting;
                _waiting = null;
                if (SearchSelected?.Invoke(item) == true) return;
                _message.text = "Không thể mở kết quả này.";
            }
            if (_keyboardHeight != TouchScreenKeyboard.area.yMax) ResizeResults();
        }

        void FindPlaces(string query)
        {
            _waiting = null;
            _search.Find(query, _matches);
            _message.text = query.Trim().Length > 0 && _matches.Count == 0 ? "Không tìm thấy kết quả" : "";
            _results.StopMovement();
            _results.content.anchoredPosition = Vector2.zero;
            ResizeResults();
        }

        void LayoutSearch(float safeWidth, float m, float edge)
        {
            float side = 46f * m;
            _searchWidth = Mathf.Min(safeWidth - 2 * edge, 400 * m);
            _rowHeight = 55 * m;
            Place(_searchButton, Vector2.one, Vector2.one, new Vector2(-edge, -edge), Vector2.one * side);
            Place(_searchBar, Vector2.one, Vector2.one, new Vector2(-edge, -edge), new Vector2(_searchWidth, side));
            Place(_cancelSearch, Vector2.one, Vector2.one, Vector2.zero, Vector2.one * side);
            Place((RectTransform)_query.transform, Vector2.up, Vector2.up, new Vector2(14 * m, 0),
                new Vector2(_searchWidth - side - 14 * m, side));
            SetFont(_query.textComponent, FontKind.Regular, 16 * m);
            SetFont((Text)_query.placeholder, FontKind.Regular, 14 * m);
            SetFont(_message, FontKind.SemiBold, 13 * m);
            foreach (var row in _searchRows)
            {
                Place(row.title.rectTransform, Vector2.up, Vector2.up, new Vector2(14 * m, -5 * m),
                    new Vector2(_searchWidth - 28 * m, 24 * m));
                Place(row.detail.rectTransform, Vector2.up, Vector2.up, new Vector2(14 * m, -28 * m),
                    new Vector2(_searchWidth - 28 * m, 21 * m));
                SetFont(row.title, FontKind.SemiBold, 16 * m);
                SetFont(row.detail, FontKind.Regular, 12 * m);
                foreach (var label in new[] { row.title, row.detail })
                {
                    label.resizeTextForBestFit = true;
                    label.resizeTextMaxSize = label.fontSize;
                    label.resizeTextMinSize = Mathf.RoundToInt(10 * m);
                    label.verticalOverflow = VerticalWrapMode.Truncate;
                }
            }
            if (SearchOpen) ResizeResults();
        }

        void ResizeResults()
        {
            _keyboardHeight = TouchScreenKeyboard.area.yMax;
            bool message = _message.text.Length > 0;
            int count = message ? 1 : _matches.Count;
            _searchList.gameObject.SetActive(count > 0);
            _message.gameObject.SetActive(message);
            _results.viewport.gameObject.SetActive(!message);
            var safe = Screen.safeArea;
            float available = (safe.yMax - Mathf.Max(safe.yMin, _keyboardHeight))
                * 1080f / Mathf.Min(Screen.width, Screen.height) - 66 * _m;
            float height = Mathf.Min(Mathf.Max(_rowHeight, available), Mathf.Min(4, count) * _rowHeight);
            Place(_searchList, Vector2.one, Vector2.one, new Vector2(-8 * _m, -58 * _m), new Vector2(_searchWidth, height));
            Place(_results.content, Vector2.up, Vector2.up, Vector2.zero, new Vector2(_searchWidth, count * _rowHeight));
            _results.vertical = count * _rowHeight > height;
            BindRows();
        }

        void BindRows()
        {
            if (!SearchOpen || _rowHeight <= 0) return;
            int first = Mathf.Max(0, Mathf.FloorToInt(_results.content.anchoredPosition.y / _rowHeight));
            for (int i = 0; i < _searchRows.Count; i++)
            {
                var row = _searchRows[i];
                int index = first + i;
                row.rect.gameObject.SetActive(index < _matches.Count);
                if (index >= _matches.Count) continue;
                row.index = index;
                row.title.text = _matches[index].title;
                row.detail.text = _matches[index].detail;
                Place(row.rect, Vector2.up, Vector2.up, new Vector2(0, -index * _rowHeight),
                    new Vector2(_searchWidth, _rowHeight));
            }
        }
    }
}
