using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ARGlobe
{
    [Serializable]
    public class Country
    {
        public int id;
        public string iso3;
        public string name, name_vi;
        public string region_sgk;
        public string asia_region, pop_source;
        public string[] also_regions;
        public int eu_member;
        public float area_km2, lat_anchor, lon_anchor;
        public long population;
        public float density_2020, urban_pct_2020;
        public string density_source;
        public string display_as;
        public int eu_join_year = -1;

        public string DisplayName => string.IsNullOrEmpty(name_vi) ? name : name_vi;
    }

    [Serializable]
    public class City
    {
        public string name, name_vi, iso3, region_sgk;
        public float lat, lon;
        public long population;
        public int is_capital;
        public int sgk;
        public int sgk_level;
        public string sgk_name;
        public int sgk_population = -1;

        public string DisplayName => !string.IsNullOrEmpty(sgk_name) ? sgk_name
            : !string.IsNullOrEmpty(name_vi) ? name_vi : name;

        public long DisplayPopulation => sgk_population > 0 ? sgk_population
            : population > 0 ? population : -1;
    }

    [Serializable]
    public class Region
    {
        public string id, name_vi, color;
        public int mapId;
        public float lat, lon;
        public string location_text;
    }

    [Serializable] public class Bin { public float min; public string color, label; }
    [Serializable] public class Cat { public string value, color, label; }
    [Serializable] public class CityLevel { public int level; public long min; public string color, label; public float radius; }

    [Serializable] public class ObservationView
    {
        public string id;
        public string label;
        public string fill;
        public string[] objects;
        public string[] scope;
        public string selectable;
        public bool includeReferenceCities;
    }

    [Serializable] public class CityLevelSet
    {
        public string region;
        public string legendTitle;
        public CityLevel[] levels;

        public CityLevel LevelFor(City city)
        {
            if (levels == null) return null;
            foreach (var item in levels)
            {
                if (city.sgk == 1 ? item.level == city.sgk_level
                    : item.min >= 0 && city.population > 0 && city.population >= item.min)
                    return item;
            }
            return null;
        }
    }

    [Serializable] class ObservationViewsFile
    {
        public ObservationView[] views = Array.Empty<ObservationView>();
        public string cityFilter = "sgk";
        public CityLevelSet[] cityLevelSets = Array.Empty<CityLevelSet>();
    }

    [Serializable]
    public class LayerDef
    {
        public string id, type, field, title, noDataColor;
        public Bin[] bins;
        public Cat[] cats;
        public CityLevel[] levels;
    }

    [Serializable] class CountryFile { public Country[] countries = Array.Empty<Country>(); }
    [Serializable] class CityFile { public City[] cities = Array.Empty<City>(); }
    [Serializable] class RegionFile { public Region[] regions = Array.Empty<Region>(); }
    [Serializable] class LayerFile { public LayerDef[] layers = Array.Empty<LayerDef>(); }

    public static class DataStore
    {
        internal const string VietnamIsoCode = "VNM";

        public static Country[] Countries { get; private set; }
        public static City[] Cities { get; private set; }
        public static Region[] Regions { get; private set; }
        public static LayerDef[] LayerDefs { get; private set; }
        public static ObservationView[] Views { get; private set; }
        static string _cityFilter;
        static readonly Dictionary<string, CityLevelSet> CityLevels = new();
        public static Dictionary<int, Country> CountryById { get; private set; }
        public static Dictionary<string, Country> CountryByIso { get; private set; }
        static bool _loaded;

        public static void Load()
        {
            if (_loaded) return;
            Countries = Read<CountryFile>("countries").countries;
            Cities = Read<CityFile>("cities").cities;
            Regions = Read<RegionFile>("regions").regions;
            LayerDefs = Read<LayerFile>("layers").layers;

            var viewsFile = Read<ObservationViewsFile>("observation_views");
            Views = viewsFile.views;
            _cityFilter = viewsFile.cityFilter;
            foreach (var set in viewsFile.cityLevelSets) CityLevels[set.region] = set;

            CountryById = new Dictionary<int, Country>();
            CountryByIso = new Dictionary<string, Country>();
            foreach (var c in Countries)
            {
                CountryById[c.id] = c;
                CountryByIso[c.iso3] = c;
            }
            _loaded = true;
        }

        public static Country Resolve(Country c)
        {
            if (!string.IsNullOrEmpty(c.display_as) && CountryByIso.TryGetValue(c.display_as, out var target))
                return target;
            return c;
        }

        public static CityLevelSet FindCityLevelSet(string region) =>
            region != null && CityLevels.TryGetValue(region, out var set) ? set : null;

        internal static Region FindRegion(string id) => Array.Find(Regions, region => region.id == id);
        public static LayerDef FindLayer(string id) => Array.Find(LayerDefs, layer => layer.id == id);
        internal static ObservationView FindView(string id) => Array.Find(Views, view => view.id == id);

        internal static bool UsesTextbook => string.Equals(_cityFilter, "sgk", StringComparison.OrdinalIgnoreCase);

        internal static CityLevel FindCityLevel(City city, bool includeReferences)
        {
            if (!UsesTextbook)
                return Array.Find(FindLayer("L3").levels, level => city.population >= level.min);
            if (!includeReferences && city.sgk != 1) return null;
            return FindCityLevelSet(city.region_sgk)?.LevelFor(city);
        }

        public static Color ParseColor(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;
        }

        static T Read<T>(string file)
        {
            var ta = Resources.Load<TextAsset>(file);
            if (ta == null) throw new InvalidOperationException($"Thiếu Assets/Resources/{file}.json");
            return JsonUtility.FromJson<T>(ta.text);
        }
    }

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

        readonly List<Result> _index = new();
        readonly List<Result>[] _ranked = { new(), new(), new() };

        internal GlobeSearch()
        {
            foreach (var r in DataStore.Regions)
                Add(new Result { title = r.name_vi, detail = "Châu lục", region = r }, r.id);
            foreach (var a in DataStore.FindLayer("L5").cats)
                Add(new Result { title = a.value, detail = "Khu vực châu Á", area = a }, a.label);
            var countries = new LayerContext();
            countries.scope.UnionWith(DataStore.FindView("L1").scope);
            var cities = DataStore.FindView("L3");
            foreach (var c in DataStore.Countries)
            {
                if (!countries.InScope(c)) continue;
                Add(new Result { country = c, title = c.DisplayName,
                    detail = "Quốc gia / vùng lãnh thổ · " + DataStore.FindRegion(c.region_sgk)?.name_vi },
                    c.name, c.iso3);
            }
            foreach (var c in DataStore.Cities)
            {
                if (cities == null || Array.IndexOf(cities.scope, c.region_sgk) < 0) continue;
                if (DataStore.FindCityLevel(c, cities.includeReferenceCities) == null) continue;
                var home = DataStore.CountryByIso.TryGetValue(c.iso3 ?? "", out var country)
                    ? country.DisplayName : DataStore.FindRegion(c.region_sgk)?.name_vi;
                Add(new Result { city = c, title = c.DisplayName, detail = "Đô thị · " + home }, c.name_vi, c.name);
            }
        }

        void Add(Result result, params string[] aliases)
        {
            result.names = new string[aliases.Length + 1];
            result.names[0] = Fold(result.title);
            for (int i = 0; i < aliases.Length; i++) result.names[i + 1] = Fold(aliases[i]);
            _index.Add(result);
        }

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
