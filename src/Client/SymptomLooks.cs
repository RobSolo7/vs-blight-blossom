using System;

namespace BlightBlossom.Client
{
    /// <summary>
    /// How each type of disease changes a crop texture. Pure pixel code with no game
    /// dependencies, so the same code draws the in-game textures and the preview sheets.
    ///
    /// Input pixels are ARGB ints (as Vintage Story bitmaps give them); output is RGBA bytes.
    /// Patterns are deterministic per texture (seeded from its name) so they don't flicker
    /// between stages: a heavier stage grows the same blotches rather than moving them.
    /// </summary>
    public static class SymptomLooks
    {
        public const string Wilt = "wilt";         // pale yellow, then dull brown
        public const string Dusting = "dusting";   // grey-white speckles spreading to a coat
        public const string Blight = "blight";     // dark brown-black blotches that merge
        public const string Rust = "rust";         // orange flecks, then rusty leaves
        public const string Mosaic = "mosaic";     // patchy yellow-green mottling
        public const string Dieback = "dieback";   // tips yellow, then brown, working down

        public static readonly string[] All = { Wilt, Dusting, Blight, Rust, Mosaic, Dieback };

        public static byte[] Apply(int[] argb, int w, int h, string look, int stage, int seed)
        {
            var rgba = new byte[w * h * 4];
            int top = h, bottom = 0;
            for (int i = 0; i < w * h; i++)
                if (((argb[i] >> 24) & 255) > 0) { int yy = i / w; if (yy < top) top = yy; if (yy > bottom) bottom = yy; }
            if (top > bottom) { top = 0; bottom = h - 1; }
            float s = stage <= 0 ? 0 : stage >= 3 ? 1f : stage == 2 ? 0.62f : 0.32f; // overall strength
            // Patterns are laid out on a 32-pixel grid so they look the same at any texture size.
            float scale = 32f / Math.Max(1, Math.Max(w, h));

            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                int c = argb[i];
                int a = (c >> 24) & 255;
                float r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;

                if (a > 0 && s > 0)
                {
                    float fx = x * scale, fy = y * scale;
                    float lum = 0.3f * r + 0.59f * g + 0.11f * b;

                    switch (look)
                    {
                        case Dusting:
                        {
                            // Slight greying of the whole leaf, plus clustered white specks.
                            Mix(ref r, ref g, ref b, lum * 0.95f + 10, lum * 0.95f + 10, lum * 0.9f + 8, 0.25f * s);
                            float n = Noise(fx * 0.9f, fy * 0.9f, seed) * 0.6f + Hash(x, y, seed + 7) * 0.4f;
                            float cover = 0.16f + 0.4f * s;
                            if (n < cover)
                            {
                                float k = Math.Min(1f, (cover - n) * 6f) * (0.55f + 0.25f * s);
                                Mix(ref r, ref g, ref b, 228, 226, 214, k);
                            }
                            break;
                        }
                        case Blight:
                        {
                            // Yellow halo, dark centre. Large soft blotches that grow and merge.
                            float n = Noise(fx * 0.3f, fy * 0.3f, seed);
                            float edge = 0.26f + 0.42f * s;
                            if (n < edge)
                            {
                                float depth = (edge - n) / edge;
                                if (depth < 0.3f) Mix(ref r, ref g, ref b, lum * 1.1f + 70, lum * 1.0f + 55, lum * 0.3f, 0.75f);
                                else Mix(ref r, ref g, ref b, 92 + lum * 0.15f, 56 + lum * 0.1f, 28, 0.75f + 0.25f * depth);
                            }
                            else Mix(ref r, ref g, ref b, lum * 1.1f + 30, lum * 1.0f + 18, lum * 0.4f, 0.25f * s);
                            break;
                        }
                        case Rust:
                        {
                            // Small orange pustules; by the end the leaf itself is rust-coloured.
                            Mix(ref r, ref g, ref b, lum * 1.15f + 40, lum * 0.7f + 10, lum * 0.25f, 0.45f * s * s);
                            float n = Hash(x, y, seed) * 0.7f + Noise(fx * 0.6f, fy * 0.6f, seed + 3) * 0.3f;
                            float cover = 0.12f + 0.38f * s;
                            if (n < cover) Mix(ref r, ref g, ref b, 214, 104, 32, 0.75f + 0.2f * s);
                            break;
                        }
                        case Mosaic:
                        {
                            // Irregular light and dark green-yellow patches.
                            float n = Noise(fx * 0.45f, fy * 0.45f, seed);
                            if (n < 0.55f) Mix(ref r, ref g, ref b, lum * 1.1f + 75, lum * 1.15f + 70, lum * 0.3f, (0.55f + 0.35f * s) * Math.Min(1f, (0.55f - n) * 4f));
                            else Mix(ref r, ref g, ref b, r * 0.85f, g * 0.95f, b * 0.7f, 0.3f * s);
                            if (s >= 1f) Mix(ref r, ref g, ref b, r * 0.85f, g * 0.8f, b * 0.7f, 0.5f);
                            break;
                        }
                        case Dieback:
                        {
                            // From the top of the texture (leaf tips) down: yellow front, brown behind it.
                            float front = 0.15f + 0.7f * s + (Noise(fx * 0.5f, 0, seed) - 0.5f) * 0.15f;
                            float t = (float)(y - top) / Math.Max(1, bottom - top);
                            if (t < front)
                            {
                                float behind = (front - t) / Math.Max(0.01f, front);
                                if (behind < 0.35f) Mix(ref r, ref g, ref b, lum * 1.1f + 30, lum * 0.95f + 20, lum * 0.35f, 0.75f);
                                else Mix(ref r, ref g, ref b, lum * 0.75f + 35, lum * 0.55f + 20, lum * 0.3f + 5, 0.85f);
                            }
                            break;
                        }
                        default: // Wilt
                        {
                            float mix = 0.3f + 0.5f * s;
                            // Pale, bleached straw: reads as sick on green leaves and on already-golden grain.
                            if (s < 0.9f) Mix(ref r, ref g, ref b, lum * 0.95f + 62, lum * 0.92f + 52, lum * 0.5f + 22, mix);
                            else Mix(ref r, ref g, ref b, lum * 0.95f + 30, lum * 0.75f + 18, lum * 0.38f, 0.85f);
                            if (stage >= 3) { r *= 0.88f; g *= 0.86f; b *= 0.86f; }
                            break;
                        }
                    }
                }

                rgba[i * 4] = Clamp(r);
                rgba[i * 4 + 1] = Clamp(g);
                rgba[i * 4 + 2] = Clamp(b);
                rgba[i * 4 + 3] = (byte)a;
            }
            return rgba;
        }

        static void Mix(ref float r, ref float g, ref float b, float tr, float tg, float tb, float k)
        {
            if (k <= 0) return;
            if (k > 1) k = 1;
            r += (tr - r) * k; g += (tg - g) * k; b += (tb - b) * k;
        }

        static byte Clamp(float v) => v < 0 ? (byte)0 : v > 255 ? (byte)255 : (byte)v;

        /// <summary>0..1 per pixel.</summary>
        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 144665);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>Smooth value noise, 0..1.</summary>
        static float Noise(float x, float y, int seed)
        {
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            float tx = x - x0, ty = y - y0;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
            float a = Hash(x0, y0, seed), b = Hash(x0 + 1, y0, seed);
            float c = Hash(x0, y0 + 1, seed), d = Hash(x0 + 1, y0 + 1, seed);
            return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * ty;
        }

        /// <summary>Stable seed from a texture name, so patterns don't shift between runs.</summary>
        public static int SeedFor(string name)
        {
            unchecked
            {
                int h = 17;
                foreach (char ch in name ?? "") h = h * 31 + ch;
                return h;
            }
        }
    }
}
