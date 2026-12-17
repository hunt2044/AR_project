using System;
using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    // ---- Cac class nay khop voi file JSON trong Assets/Resources (JsonUtility chi doc duoc field public, khong doc Dictionary).
    // Gia tri thieu trong JSON duoc ghi la -1 (vi du urban_pct_2020 chua nhap).

    [Serializable]
    public class Country
    {
        public int id;                 // 1..242, khop voi kenh R cua country_id_4096.png
        public string iso3;
        public string name, name_vi;
        public string region_sgk;      // Europe, Asia, Africa, NorthAmerica, LatinAmerica, Oceania, Antarctica, Other
        public string asia_region, pop_source;
        public string[] also_regions;  // vung phu: LB Nga thuoc Europe va con duoc tinh vao Asia (SGK to ca Nga tren ban do chau A)
        public int eu_member;          // 1 = thanh vien EU27
        public float area_km2, lat_anchor, lon_anchor;
        public long population;
        public float density_2020, urban_pct_2020;
        public string density_source;
        public string display_as;           // neu khong rong: lay thong tin tu quoc gia co id iso3 nay (vi du HKG/MAC -> CHN)
        public int eu_join_year = -1;       // nam gia nhap EU, -1 neu chua co / khong phai EU
    }

    [Serializable]
    public class City
    {
        public string name, name_vi, iso3, region_sgk;
        public float lat, lon;
        public long population;
        public int is_capital;
        public int sgk;                         // 1 = co tren luoc do SGK, 0 = khong
        public int sgk_level;                   // nhom do thi theo SGK
        public string sgk_name;                 // ten dien tu SGK
        public int sgk_population = -1;         // so dan theo SGK (-1 = chua co)

        public string DisplayName => !string.IsNullOrEmpty(sgk_name) ? sgk_name
            : !string.IsNullOrEmpty(name_vi) ? name_vi : name;

        // A missing count must not hide a city or change its textbook classification.
        public long DisplayPopulation => sgk_population > 0 ? sgk_population
            : population > 0 ? population : -1;
    }


    [Serializable]
    public class Region
    {
        public string id, name_vi, color;
        public int mapId;  // Kênh G của bản đồ ID. 0 là đại dương.
        public float lat, lon;
        public string location_text;
    }

    [Serializable] public class Bin { public float min; public string color, label; }
    [Serializable] public class Cat { public string value, color, label; }
    [Serializable] public class CityLevel { public int level; public long min; public string color, label; public float radius; }   // min: so dan toi thieu cua muc

    [Serializable] public class ObservationView
    {
        public string id;           // L0, L1, L2, L3, L4, L5
        public string label;        // hien thi tren dropdown
        public string fill;         // L0, L1, L2, L4, L5 hoac SCOPE_TINT
        public string[] objects;    // layer doi tuong, vi du ["L3"]
        public string[] scope;      // cac region_sgk duoc bat
        public string selectable;   // region | country | city | asia_region
        public bool includeReferenceCities;
    }

    [Serializable] public class CityLevelSet
    {
        public string region;          // region_sgk
        public string legendTitle;
        public CityLevel[] levels;     // su dung class CityLevel co san: level, min, color, label, radius

        public CityLevel LevelFor(City city)
        {
            if (levels == null) return null;
            // SGK categories are authoritative even if the reference estimate differs.
            // Negative thresholds are reserved for special SGK categories.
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
        public string id, type, field, title, noDataColor;   // type: region | bins | category | cities
        public Bin[] bins;             // bins: sap giam dan theo min, lay bin dau tien co value >= min
        public Cat[] cats;
        public CityLevel[] levels;
    }

    [Serializable] class CountryFile { public Country[] countries = Array.Empty<Country>(); }
    [Serializable] class CityFile { public City[] cities = Array.Empty<City>(); }
    [Serializable] class RegionFile { public Region[] regions = Array.Empty<Region>(); }
    [Serializable] class LayerFile { public LayerDef[] layers = Array.Empty<LayerDef>(); }

    /// <summary>Nap du lieu mot lan tu Assets/Resources/*.json. Dung Resources (khong dung StreamingAssets)
    /// vi tren Android StreamingAssets nam trong APK, File.ReadAllText khong doc duoc.</summary>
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

        /// <summary>Tra ve quoc gia chinh thuc de hien thi: neu co display_as va tim thay theo iso3
        /// thi tra ve quoc gia do, nguoc lai tra ve c.</summary>
        public static Country Resolve(Country c)
        {
            if (!string.IsNullOrEmpty(c.display_as) && CountryByIso.TryGetValue(c.display_as, out var target))
                return target;
            return c;
        }

        /// <summary>Tra ve chu giai do thi cua mot vung (theo CityLevelSet), hoac null neu khong co.</summary>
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
