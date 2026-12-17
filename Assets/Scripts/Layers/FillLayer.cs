using System.Collections.Generic;

namespace ARGlobe
{
    /// <summary>Dùng cùng một bảng màu để tô bản đồ và vẽ chú giải.</summary>
    public class FillLayer : IGlobeLayer
    {
        public const string NoDataLabel = "Chưa có dữ liệu";

        readonly LayerDef _def;
        readonly LegendItem _noData;
        readonly List<LegendItem> _legend = new List<LegendItem>();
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
                // Tra số liệu theo display_as nhưng giữ ID gốc khi tô texture.
                var display = DataStore.Resolve(country);
                if (!ctx.InScope(country) && !(_def.id == "L4" && display.eu_member == 1)) continue;
                int index = LegendIndex(display);
                if (index < 0) _hasNoData = true;
                ctx.view.SetMapColor(country.id, index < 0 ? _noData.color : _legend[index].color);
            }
        }

        public void Hide() { } // LayerManager xóa bảng màu khi chuyển lớp.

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
