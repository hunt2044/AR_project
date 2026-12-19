using System;
using System.Collections.Generic;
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
        public static IReadOnlyList<ObservationView> Views { get; private set; }
        public static string CityFilter { get; private set; }
        public static CityLevelSet[] CityLevelSets { get; private set; }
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
            CityFilter = viewsFile.cityFilter;
            CityLevelSets = viewsFile.cityLevelSets;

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

        public static CityLevelSet FindCityLevelSet(string region)
        {
            if (CityLevelSets == null) return null;
            foreach (var s in CityLevelSets)
                if (s.region == region) return s;
            return null;
        }

        internal static Region FindRegion(string id)
        {
            foreach (var region in Regions)
                if (region.id == id) return region;
            return null;
        }

        public static LayerDef FindLayer(string id)
        {
            foreach (var d in LayerDefs) if (d.id == id) return d;
            return null;
        }

        public static Color ParseColor(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;
        }

        static T Read<T>(string file)
        {
            var ta = Resources.Load<TextAsset>(file);
            if (ta == null) throw new Exception("Thieu Assets/Resources/" + file + ".json");
            return JsonUtility.FromJson<T>(ta.text);
        }
    }
}
