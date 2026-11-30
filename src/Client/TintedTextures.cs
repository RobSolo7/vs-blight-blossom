using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace BlightBlossom.Client
{
    /// <summary>
    /// Sick-looking copies of crop textures, made on demand: the first time a crop shows a
    /// disease, that crop's textures are copied with that disease's look (all three stages)
    /// and added to the block texture atlas. Nothing is made for crops that never get sick.
    /// Built from whatever textures are loaded, so theme/texture packs carry through.
    ///
    /// (The chunk renderer takes block colour only from textures and light, so a texture
    /// swap is the way to change how a crop looks.)
    /// </summary>
    public static class TintedTextures
    {
        class Remap
        {
            public TextureAtlasPosition Orig;
            public TextureAtlasPosition[] ByStage = new TextureAtlasPosition[4];
        }

        // (blockId, look) -> remaps for that block's textures. Written on the main thread,
        // read on the tesselation thread.
        static ConcurrentDictionary<(int, string), Remap[]> byBlock = new ConcurrentDictionary<(int, string), Remap[]>();
        // Requests from the tesselation thread, built on the main thread.
        static readonly ConcurrentDictionary<(int, string), byte> requested = new ConcurrentDictionary<(int, string), byte>();
        // (texture, look) -> remap, shared by every block that uses that texture.
        static readonly Dictionary<(string, string), Remap> byTexture = new Dictionary<(string, string), Remap>();

        public static int TexturesMade { get; private set; }
        public static bool Enabled = true;

        static System.Reflection.FieldInfo farmlandShapeField;

        /// <summary>Forget everything (texture reload, leaving the world).</summary>
        public static void Reset()
        {
            byBlock = new ConcurrentDictionary<(int, string), Remap[]>();
            requested.Clear();
            byTexture.Clear();
            TexturesMade = 0;
        }

        public static bool HasPending => !requested.IsEmpty;

        /// <summary>Main thread: build everything the renderer asked for. Returns what was built.</summary>
        public static List<(int blockId, string look)> BuildPending(ICoreClientAPI capi)
        {
            var built = new List<(int, string)>();
            if (requested.IsEmpty) return built;
            var atlas = capi.BlockTextureAtlas;
            farmlandShapeField ??= AccessTools.Field(typeof(BlockCrop), "onFarmlandCshape");
            var pages = new HashSet<int>();

            foreach (var key in requested.Keys.ToList())
            {
                requested.TryRemove(key, out _);
                if (byBlock.ContainsKey(key)) continue;

                var block = capi.World.GetBlock(key.Item1);
                var list = new List<Remap>();
                if (block?.Code != null)
                {
                    foreach (var loc in CollectTextures(capi, block))
                    {
                        var tkey = (loc.ToString(), key.Item2);
                        if (!byTexture.TryGetValue(tkey, out var r))
                        {
                            r = MakeRemap(capi, atlas, loc, key.Item2, pages);
                            byTexture[tkey] = r;
                        }
                        if (r != null && !list.Contains(r)) list.Add(r);
                    }
                }
                byBlock[key] = list.ToArray();
                built.Add(key);
            }

            foreach (int page in pages) atlas.RegenMipMaps(page);
            return built;
        }

        static IEnumerable<AssetLocation> CollectTextures(ICoreClientAPI capi, Block block)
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
                    if (block.Textures != null && block.Textures.ContainsKey(kv.Key)) continue;
                    add(kv.Value);
                }
            }

            addShape(block.Shape);
            if (block is BlockCrop && farmlandShapeField?.GetValue(block) is CompositeShape fs) addShape(fs);
            return result;
        }

        static Remap MakeRemap(ICoreClientAPI capi, ITextureAtlasAPI atlas, AssetLocation loc, string look, HashSet<int> pages)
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
                int seed = SymptomLooks.SeedFor(loc.ToString());
                for (int stage = 1; stage <= 3; stage++)
                {
                    byte[] png = Png.EncodeRgba(w, h, SymptomLooks.Apply(px, w, h, look, stage, seed));
                    var name = new AssetLocation(BlightBlossomModSystem.ModId, "symptom/" + look + "/" + stage + "/" + loc.Domain + "/" + loc.Path);
                    if (atlas.InsertTextureCached(name, png, out _, out var pos, 0.005f))
                    {
                        r.ByStage[stage] = pos;
                        pages.Add(pos.atlasNumber);
                        TexturesMade++;
                    }
                }
                return r;
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[blightblossom] Could not make symptom texture for {0}: {1}", loc, e.Message);
                return null;
            }
        }

        /// <summary>
        /// Chunk tesselation thread. Points a sick crop's mesh at its symptom textures, or asks
        /// for them to be made if this is the first time this crop has had this disease.
        /// </summary>
        public static void Apply(Block block, ref MeshData mesh, string look, int stage)
        {
            if (!Enabled || stage <= 0 || mesh?.Uv == null || block == null) return;
            var key = (block.BlockId, look ?? SymptomLooks.Wilt);
            if (!byBlock.TryGetValue(key, out var remaps))
            {
                requested.TryAdd(key, 0);
                return;
            }
            if (remaps.Length == 0) return;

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
