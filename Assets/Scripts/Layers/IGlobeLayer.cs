using System.Collections.Generic;
using UnityEngine;

namespace ARGlobe
{
    public readonly struct LegendItem
    {
        public readonly Color color;
        public readonly string label;
        public LegendItem(Color color, string label)
        {
            this.color = color;
            this.label = label;
        }
    }

    public class LayerContext
    {
        public GlobeView view;
        public readonly HashSet<string> scope = new HashSet<string>();
        public bool includeReferenceCities;

        public bool InScope(Country country)
        {
            var display = DataStore.Resolve(country);
            return scope.Contains(display.region_sgk)
                || (display.also_regions != null && scope.Overlaps(display.also_regions));
        }
    }

    public interface IGlobeLayer
    {
        void Show(LayerContext ctx);
        void Hide();
    }
}
