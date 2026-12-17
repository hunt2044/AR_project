using UnityEngine;
using UnityEngine.UI;

namespace ARGlobe
{
    /// <summary>Tạo và tái sử dụng sprite cho khung, chấm đô thị và nút điều khiển.</summary>
    internal static class UISprites
    {
        const int RoundSize = 132;
        const float RoundRadius = 64f;
        const int IconSize = 64;
        const int FrameSize = 24;
        const int FrameBorder = 8;

        static Sprite _round, _frame, _chevron, _close, _search;

        static Sprite Frame { get { if (_frame == null) _frame = MakeFrame(); return _frame; } }

        /// <summary>Dat Image thanh khung vien vuong voi do day (don vi canvas).</summary>
        public static void SetFrame(Image img, float thickness)
        {
            if (img == null) return;
            img.sprite = Frame;
            img.type = Image.Type.Sliced;
            img.fillCenter = false;
            img.pixelsPerUnitMultiplier = FrameBorder / Mathf.Max(0.5f, thickness);
        }

        static Sprite MakeFrame()
        {
            var tex = NewTex(FrameSize);
            tex.filterMode = FilterMode.Point;
            var px = new Color32[FrameSize * FrameSize];
            for (int y = 0; y < FrameSize; y++)
                for (int x = 0; x < FrameSize; x++)
                {
                    bool edge = x < FrameBorder || y < FrameBorder || x >= FrameSize - FrameBorder || y >= FrameSize - FrameBorder;
                    px[y * FrameSize + x] = new Color32(255, 255, 255, (byte)(edge ? 255 : 0));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, FrameSize, FrameSize), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, Vector4.one * FrameBorder);
        }

        static Sprite Round { get { if (_round == null) _round = MakeRound(); return _round; } }
        public static Sprite Chevron { get { if (_chevron == null) _chevron = MakeIcon(IconChevron); return _chevron; } }
        public static Sprite Close { get { if (_close == null) _close = MakeIcon(IconClose); return _close; } }

        /// <summary>Dat ban kinh bo goc (don vi canvas) cho Image dung sprite Round.</summary>
        public static void SetRadius(Image img, float radius)
        {
            if (img == null) return;
            img.sprite = Round;
            img.type = Image.Type.Sliced;
            img.fillCenter = true;
            img.pixelsPerUnitMultiplier = RoundRadius / Mathf.Max(0.5f, radius);
        }

        //--------------------------------------------------------------------
        static Texture2D NewTex(int size)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            t.hideFlags = HideFlags.DontSave;
            return t;
        }

        static Sprite MakeRound()
        {
            var tex = DrawShape(RoundSize, RoundDistance);
            return Sprite.Create(tex, new Rect(0, 0, RoundSize, RoundSize), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, Vector4.one * RoundRadius);
        }

        static float RoundDistance(Vector2 p)
        {
            const float half = RoundSize * 0.5f;
            float x = Mathf.Max(Mathf.Abs(p.x - half) - (half - RoundRadius), 0f);
            float y = Mathf.Max(Mathf.Abs(p.y - half) - (half - RoundRadius), 0f);
            return Mathf.Sqrt(x * x + y * y) - RoundRadius;
        }

        static Sprite MakeIcon(Shape shape)
        {
            var tex = DrawShape(IconSize, shape);
            return Sprite.Create(tex, new Rect(0, 0, IconSize, IconSize), new Vector2(0.5f, 0.5f), 100f);
        }

        delegate float Shape(Vector2 p);   // Khoảng cách có dấu, âm ở bên trong.

        static Texture2D DrawShape(int size, Shape shape)
        {
            var tex = NewTex(size);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = shape(new Vector2(x + 0.5f, y + 0.5f));
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - d) * 255f);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        static float Seg(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
            return (p - (a + ab * t)).magnitude;
        }

        // toa do texture: goc (0,0) duoi trai, y huong len
        static float IconChevron(Vector2 p)
        {
            const float hw = 2.6f;
            return Mathf.Min(Seg(p, new Vector2(18, 40), new Vector2(32, 26)),
                             Seg(p, new Vector2(32, 26), new Vector2(46, 40))) - hw;
        }

        public static Sprite Search => _search != null ? _search : _search = MakeIcon(IconSearch);

        static float IconSearch(Vector2 p)
        {
            float ring = Mathf.Abs((p - new Vector2(26, 38)).magnitude - 17f);
            return Mathf.Min(ring, Seg(p, new Vector2(38, 26), new Vector2(55, 9))) - 2.8f;
        }

        static float IconClose(Vector2 p)
        {
            const float hw = 2.6f;
            return Mathf.Min(Seg(p, new Vector2(20, 20), new Vector2(44, 44)),
                             Seg(p, new Vector2(20, 44), new Vector2(44, 20))) - hw;
        }
    }
}
