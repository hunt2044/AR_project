using System;
using System.Collections.Generic;
using System.Text;

namespace ARGlobe
{
    internal sealed class GlobeSearch
    {
        internal sealed class Result
        {
            public string title, detail;
            public Country country;
            public City city;
            public Region region;
            public Cat area;
            internal string[] names;
        }

        readonly List<Result> _index = new List<Result>();
        readonly List<Result>[] _ranked = { new(), new(), new() };

        internal GlobeSearch()
        {
            foreach (var r in DataStore.Regions)
                Add(new Result { title = r.name_vi, detail = "Châu lục", region = r }, r.id);
            foreach (var a in DataStore.FindLayer("L5").cats)
                Add(new Result { title = a.value, detail = "Khu vực châu Á", area = a }, a.label);
            var scope = new LayerContext();
            ObservationView cities = null;
            foreach (var view in DataStore.Views)
            {
                if (view.id == "L1") scope.scope.UnionWith(view.scope);
                if (view.id == "L3") cities = view;
            }
            foreach (var c in DataStore.Countries)
            {
                if (!scope.InScope(c)) continue;
                Add(new Result { country = c, title = CountryName(c),
                    detail = "Quốc gia / vùng lãnh thổ · " + DataStore.FindRegion(c.region_sgk)?.name_vi },
                    c.name, c.iso3);
            }
            foreach (var c in DataStore.Cities)
            {
                if (cities == null || Array.IndexOf(cities.scope, c.region_sgk) < 0) continue;
                if (DataStore.CityFilter == "sgk" && ((c.sgk != 1 && !cities.includeReferenceCities)
                    || DataStore.FindCityLevelSet(c.region_sgk)?.LevelFor(c) == null)) continue;
                var home = DataStore.CountryByIso.TryGetValue(c.iso3 ?? "", out var country)
                    ? CountryName(country) : DataStore.FindRegion(c.region_sgk)?.name_vi;
                Add(new Result { city = c, title = c.DisplayName, detail = "Đô thị · " + home }, c.name_vi, c.name);
            }
        }

        static string CountryName(Country c) => string.IsNullOrEmpty(c.name_vi) ? c.name : c.name_vi;

        void Add(Result result, params string[] aliases)
        {
            result.names = new string[aliases.Length + 1];
            result.names[0] = Fold(result.title);
            for (int i = 0; i < aliases.Length; i++) result.names[i + 1] = Fold(aliases[i]);
            _index.Add(result);
        }

        // Ignore accents, punctuation and spacing in both SGK and international names.
        static string Fold(string text)
        {
            var key = new StringBuilder();
            foreach (char c in (text ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) key.Append(c == 'đ' ? 'd' : c);
            return key.ToString();
        }

        internal void Find(string text, List<Result> matches)
        {
            matches.Clear();
            string key = Fold(text);
            if (key.Length == 0) return;
            foreach (var bucket in _ranked) bucket.Clear();
            foreach (var item in _index)
            {
                int rank = 3;
                foreach (string name in item.names)
                {
                    int position = name.IndexOf(key, StringComparison.Ordinal);
                    if (position < 0) continue;
                    rank = Math.Min(rank, position > 0 ? 2 : name.Length == key.Length ? 0 : 1);
                }
                if (rank < 3) _ranked[rank].Add(item);
            }
            foreach (var bucket in _ranked) matches.AddRange(bucket);
        }
    }
}
