using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace BlightBlossom.Client
{
    /// <summary>
    /// Sickly-looking copies of every disease-tracked crop texture, one per symptom stage,
    /// generated at startup and added to the block texture atlas. When a sick crop is drawn,
    /// its mesh's texture coordinates are pointed at the tinted copies.
    ///
    /// (The chunk renderer takes block colour only from the texture and lighting, so tinting
    /// the texture is the way to change a crop's colour.)
    /// </summary>
    public static class TintedTextures
    {
        class Remap
        {
            public TextureAtlasPosition Orig;
            public TextureAtlasPosition[] ByStage = new TextureAtlasPosition[4];
        }

        static Dictionary<int, Remap[]> byBlock = new Dictionary<int, Remap[]>();

        /// <summary>How far each stage is pulled toward the sick colour (index = stage).</summary>
        static readonly float[] mix = { 0f, 0.3f, 0.55f, 0.8f };

        public static int TexturesMade { get; private set; }

        public static void Build(ICoreClientAPI capi, System.Func<Block, bool> isTracked)
        {
            var atlas = capi.BlockTextureAtlas;
            var shared = new Dictionary<string, Remap>();
            var newMap = new Dictionary<int, Remap[]>();
            var farmlandShapeField = AccessTools.Field(typeof(BlockCrop), "onFarmlandCshape");
            TexturesMade = 0;

            foreach (var block in capi.World.Blocks)
            {
                if (block?.Code == null || block.CropProps == null || !isTracked(block)) continue;

                var list = new List<Remap>();
                foreach (var loc in CollectTextures(capi, block, farmlandShapeField))
                {
                    string key = loc.ToString();
                    if (!shared.TryGetValue(key, out var r))
                    {
                        r = MakeRemap(capi, atlas, loc);
                        shared[key] = r;
                    }
                    if (r != null && !list.Contains(r)) list.Add(r);
                }
                if (list.Count > 0) newMap[block.BlockId] = list.ToArray();
            }

            for (int i = 0; i < atlas.AtlasTextures.Count; i++) atlas.RegenMipMaps(i);
            byBlock = newMap;
        }

        static IEnumerable<AssetLocation> CollectTextures(ICoreClientAPI capi, Block block, System.Reflection.FieldInfo farmlandShapeField)
        {
            var seen = new HashSet<string>();
            var result = new List<AssetLocation>();
            void add(AssetLocation l)
            {
                if (l != null && seen.Add(l.ToString())) result.Add(l);
            }

            if (block.Textures != null)
                foreach (var ct in block.Textures.Values) add(ct?.Base);

            void addShape(CompositeShape cs)
            {
                if (cs?.Base == null) return;
                var shapeLoc = cs.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
                var shape = Shape.TryGet(capi, shapeLoc);
                if (shape?.Textures == null) return;
                foreach (var kv in shape.Textures)
                {
                    // Block-defined textures override the shape's own.
                    if (block.Textures != null && block.Textures.ContainsKey(kv.Key)) continue;
                    add(kv.Value);
                }
            }

            addShape(block.Shape);
            if (block is BlockCrop && farmlandShapeField?.GetValue(block) is CompositeShape fs) addShape(fs);
            return result;
        }

        static Remap MakeRemap(ICoreClientAPI capi, ITextureAtlasAPI atlas, AssetLocation loc)
        {
            try
            {
                var orig = atlas[loc];
                if (orig == null) return null;

                var asset = capi.Assets.TryGet(loc.Clone().WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png"));
                if (asset == null) return null;

                int w, h;
                int[] px;
                using (var bmp = asset.ToBitmap(capi))
                {
                    w = bmp.Width; h = bmp.Height; px = bmp.Pixels;
                }
                if (px == null || px.Length < w * h) return null;

                var r = new Remap { Orig = orig };
                for (int stage = 1; stage <= 3; stage++)
                {
                    byte[] png = Png.EncodeRgba(w, h, Tint(px, w * h, mix[stage], stage == 3));
                    var name = new AssetLocation(BlightBlossomModSystem.ModId, "symptom/" + stage + "/" + loc.Domain + "/" + loc.Path);
                    if (atlas.InsertTextureCached(name, png, out _, out var pos, 0.005f)) { r.ByStage[stage] = pos; TexturesMade++; }
                }
                return r;
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[blightblossom] Could not make symptom texture for {0}: {1}", loc, e.Message);
                return null;
            }
        }

        /// <summary>Pixels are ARGB ints. Pulls colour toward a dry yellow-brown, keeping the shading.</summary>
        static byte[] Tint(int[] argb, int count, float amount, bool darken)
        {
            var rgba = new byte[count * 4];
            for (int i = 0; i < count; i++)
            {
                int c = argb[i];
                int a = (c >> 24) & 255, r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
                if (a > 0)
                {
                    float lum = 0.3f * r + 0.59f * g + 0.11f * b;
                    float tr = lum * 1.10f + 22, tg = lum * 0.92f + 8, tb = lum * 0.42f;
                    float dark = darken ? 0.85f : 1f;
                    r = Clamp((r + (tr - r) * amount) * dark);
                    g = Clamp((g + (tg - g) * amount) * dark);
                    b = Clamp((b + (tb - b) * amount) * dark);
                }
                rgba[i * 4] = (byte)r; rgba[i * 4 + 1] = (byte)g; rgba[i * 4 + 2] = (byte)b; rgba[i * 4 + 3] = (byte)a;
            }
            return rgba;
        }

        static int Clamp(float v) => v < 0 ? 0 : v > 255 ? 255 : (int)v;

        /// <summary>Called from the crop tesselation patch (chunk tesselation thread).</summary>
        public static void Apply(Block block, ref MeshData mesh, int stage)
        {
            if (stage <= 0 || mesh?.Uv == null) return;
            var map = byBlock;
            if (!map.TryGetValue(block.BlockId, out var remaps)) return;

            var m = mesh.Clone();
            int vpf = m.VerticesPerFace > 0 ? m.VerticesPerFace : 4;
            int faces = m.VerticesCount / vpf;

            for (int f = 0; f < faces; f++)
            {
                int v0 = f * vpf;
                float cu = 0, cv = 0;
                for (int k = 0; k < vpf; k++) { cu += m.Uv[(v0 + k) * 2]; cv += m.Uv[(v0 + k) * 2 + 1]; }
                cu /= vpf; cv /= vpf;

                Remap hit = null;
                foreach (var r in remaps)
                {
                    var o = r.Orig;
                    if (cu >= o.x1 && cu <= o.x2 && cv >= o.y1 && cv <= o.y2) { hit = r; break; }
                }
                var t = hit?.ByStage[stage];
                if (t == null) continue;

                if (t.atlasTextureId != hit.Orig.atlasTextureId && !SwitchAtlas(m, f, t.atlasTextureId)) continue;

                var o2 = hit.Orig;
                float sx = (t.x2 - t.x1) / Math.Max(1e-6f, o2.x2 - o2.x1);
                float sy = (t.y2 - t.y1) / Math.Max(1e-6f, o2.y2 - o2.y1);
                for (int k = 0; k < vpf; k++)
                {
                    int i = (v0 + k) * 2;
                    m.Uv[i] = t.x1 + (m.Uv[i] - o2.x1) * sx;
                    m.Uv[i + 1] = t.y1 + (m.Uv[i + 1] - o2.y1) * sy;
                }
            }
            mesh = m;
        }

        /// <summary>Points one face at another atlas page, if the mesh tracks pages per face.</summary>
        static bool SwitchAtlas(MeshData m, int face, int atlasTextureId)
        {
            if (m.TextureIds == null || m.TextureIndices == null || face >= m.TextureIndices.Length) return false;
            int idx = Array.IndexOf(m.TextureIds, atlasTextureId);
            if (idx < 0)
            {
                if (m.TextureIds.Length >= 255) return false;
                idx = m.TextureIds.Length;
                var ids = new int[idx + 1];
                Array.Copy(m.TextureIds, ids, idx);
                ids[idx] = atlasTextureId;
                m.TextureIds = ids;
            }
            m.TextureIndices[face] = (byte)idx;
            return true;
        }
    }

    /// <summary>Minimal PNG writer (8-bit RGBA, no interlace).</summary>
    public static class Png
    {
        static readonly uint[] crcTable = MakeCrcTable();

        static uint[] MakeCrcTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        static uint Crc(byte[] type, byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (var b in type) c = crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
            foreach (var b in data) c = crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }

        static void WriteBE(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            WriteBE(s, (uint)data.Length);
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            WriteBE(s, Crc(t, data));
        }

        public static byte[] EncodeRgba(int w, int h, byte[] rgba)
        {
            using var outMs = new MemoryStream();
            outMs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);

            using (var ihdr = new MemoryStream())
            {
                WriteBE(ihdr, (uint)w); WriteBE(ihdr, (uint)h);
                ihdr.WriteByte(8); ihdr.WriteByte(6); ihdr.WriteByte(0); ihdr.WriteByte(0); ihdr.WriteByte(0);
                Chunk(outMs, "IHDR", ihdr.ToArray());
            }

            using (var raw = new MemoryStream())
            {
                using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
                {
                    for (int y = 0; y < h; y++)
                    {
                        z.WriteByte(0);
                        z.Write(rgba, y * w * 4, w * 4);
                    }
                }
                Chunk(outMs, "IDAT", raw.ToArray());
            }

            Chunk(outMs, "IEND", new byte[0]);
            return outMs.ToArray();
        }
    }
}
