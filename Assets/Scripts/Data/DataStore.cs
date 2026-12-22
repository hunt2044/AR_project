using System;
using System.Collections.Generic;
using System.Linq;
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
        public string eu_territory_of;
        public bool InEuropeanUnion => eu_member == 1 || !string.IsNullOrEmpty(eu_territory_of);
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
        public int is_capital, sgk, sgk_level;
        public string sgk_name;
        public int sgk_population = -1;

        public string DisplayName => !string.IsNullOrEmpty(sgk_name) ? sgk_name
            : !string.IsNullOrEmpty(name_vi) ? name_vi : name;

        public string HomeName => DataStore.CountryByIso.TryGetValue(iso3 ?? "", out var home)
            ? home.DisplayName : DataStore.RegionName(region_sgk);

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

        public bool ContainsRegion(string region) => scope != null && Array.IndexOf(scope, region) >= 0;

        // SGK pp. 107 and 119 split Russia and Turkey along the continental boundary.
        internal int ClipMapId => id switch
        {
            "L4" => DataStore.EuropeMapId,
            "L5" => DataStore.AsiaMapId,
            _ => -1
        };

        internal bool AllowsPixel(int countryId, int continentId) =>
            ClipMapId < 0 || !DataStore.SplitByContinent(countryId) || continentId == ClipMapId;

        public bool InScope(Country country) => ContainsDisplay(DataStore.Resolve(country));

        internal bool ContainsDisplay(Country display)
        {
            if (id == "L4" && display.InEuropeanUnion) return true;
            if (ContainsRegion(display.region_sgk)) return true;
            if (display.also_regions == null) return false;
            foreach (string region in display.also_regions)
                if (ContainsRegion(region)) return true;
            return false;
        }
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
                if (city.sgk == 1)
                {
                    if (item.level == city.sgk_level) return item;
                }
                else if (item.min >= 0 && city.population > 0 && city.population >= item.min)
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

        internal static int RussiaId { get; private set; }
        internal static int TurkeyId { get; private set; }
        internal static bool SplitByContinent(int id) => id == RussiaId || id == TurkeyId;
        internal static int EuropeMapId { get; private set; }
        internal static int AsiaMapId { get; private set; }

        public static Country[] Countries { get; private set; }
        public static City[] Cities { get; private set; }
        public static Region[] Regions { get; private set; }
        public static LayerDef[] LayerDefs { get; private set; }
        public static ObservationView[] Views { get; private set; }
        internal static bool UsesTextbook { get; private set; }
        static Dictionary<string, CityLevelSet> _cityLevels;
        public static Dictionary<int, Country> CountryById { get; private set; }
        public static Dictionary<string, Country> CountryByIso { get; private set; }

        public static void Load()
        {
            if (CountryByIso != null) return;
            Countries = Read<CountryFile>("countries").countries;
            Cities = Read<CityFile>("cities").cities;
            Regions = Read<RegionFile>("regions").regions;
            LayerDefs = Read<LayerFile>("layers").layers;

            var viewsFile = Read<ObservationViewsFile>("observation_views");
            Views = viewsFile.views;
            UsesTextbook = string.Equals(viewsFile.cityFilter, "sgk", StringComparison.OrdinalIgnoreCase);
            _cityLevels = viewsFile.cityLevelSets.ToDictionary(set => set.region);
            CountryById = Countries.ToDictionary(country => country.id);
            CountryByIso = Countries.ToDictionary(country => country.iso3);
            RussiaId = CountryByIso["RUS"].id;
            TurkeyId = CountryByIso["TUR"].id;
            EuropeMapId = Array.Find(Regions, region => region.id == "Europe").mapId;
            AsiaMapId = Array.Find(Regions, region => region.id == "Asia").mapId;
        }

        public static Country Resolve(Country c)
        {
            if (!string.IsNullOrEmpty(c.display_as) && CountryByIso.TryGetValue(c.display_as, out var target))
                return target;
            return c;
        }

        public static CityLevelSet FindCityLevelSet(string region) =>
            region != null && _cityLevels.TryGetValue(region, out var set) ? set : null;

        internal static string RegionName(string id) => Array.Find(Regions, region => region.id == id)?.name_vi ?? id ?? "";
        public static LayerDef FindLayer(string id) => Array.Find(LayerDefs, layer => layer.id == id);
        internal static ObservationView FindView(string id) => Array.Find(Views, view => view.id == id);

        internal static IEnumerable<(City city, CityLevel level)> CitiesFor(ObservationView view)
        {
            if (view == null) yield break;
            var defaults = UsesTextbook ? null : FindLayer("L3").levels;
            foreach (var city in Cities)
            {
                if (!view.ContainsRegion(city.region_sgk)) continue;
                if (UsesTextbook && !view.includeReferenceCities && city.sgk != 1) continue;
                var level = UsesTextbook
                    ? FindCityLevelSet(city.region_sgk)?.LevelFor(city)
                    : Array.Find(defaults, item => city.population >= item.min);
                if (level != null) yield return (city, level);
            }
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
            var countries = DataStore.FindView("L1");
            foreach (var c in DataStore.Countries)
            {
                if (!countries.InScope(c)) continue;
                Add(new Result { country = c, title = c.DisplayName,
                    detail = "Quốc gia / vùng lãnh thổ · " + DataStore.RegionName(c.region_sgk) },
                    c.name, c.iso3);
            }
            foreach (var (city, _) in DataStore.CitiesFor(DataStore.FindView("L3")))
                Add(new Result { city = city, title = city.DisplayName, detail = "Đô thị · " + city.HomeName },
                    city.name_vi, city.name);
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
