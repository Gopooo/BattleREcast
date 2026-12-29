// Repair(): repairs shaders of the original game. The rest: models of the iPad version, taken from the player's own .ipa and rewritten for Android.
// Both versions use the same Unity: only the texture compression and the platform number differ.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BattlecastBuilder
{
    /// <summary>A Unity asset bundle ("UnityFS", or "UnityWeb" for scenes, which has the same content).</summary>
    class Bundle
    {
        class Node { public long Offset, Size; public uint Flags; public string Name; public List<ArraySegment<byte>> New; }
        const int Chunk = 1 << 17;

        string kind, player, engine; uint format, extra; readonly byte[] hash = new byte[16];
        readonly List<Node> nodes = new List<Node>();
        byte[] data;

        static uint U32(byte[] b, ref int p) { p += 4; return (uint)(b[p - 4] << 24 | b[p - 3] << 16 | b[p - 2] << 8 | b[p - 1]); }
        static long I64(byte[] b, ref int p) { long high = U32(b, ref p); return high << 32 | U32(b, ref p); }
        static string Text(byte[] b, ref int p)
        {
            int end = Array.IndexOf(b, (byte)0, p);
            string s = Encoding.UTF8.GetString(b, p, end - p);
            p = end + 1;
            return s;
        }

        public Bundle(byte[] file)
        {
            int p = 0;
            kind = Text(file, ref p); format = U32(file, ref p);
            if (kind != "UnityFS" && kind != "UnityWeb" && kind != "UnityRaw" || format != 6) throw new InvalidDataException("not a Unity 5.3 bundle");
            player = Text(file, ref p); engine = Text(file, ref p);
            I64(file, ref p);
            int packed = (int)U32(file, ref p), size = (int)U32(file, ref p); uint flags = U32(file, ref p);
            if (kind != "UnityFS") p++;
            extra = flags & 0x100;
            int body = p + packed, place = p;
            if ((flags & 0x80) != 0) { place = file.Length - packed; body = p; }
            byte[] info = Unpack(file, place, packed, size, flags & 63);
            p = 0;
            Buffer.BlockCopy(info, 0, hash, 0, 16); p = 16;
            var blocks = new List<int[]>(); long total = 0;
            for (uint n = U32(info, ref p); n > 0; n--)
            {
                int full = (int)U32(info, ref p), small = (int)U32(info, ref p), how = info[p] << 8 | info[p + 1];
                p += 2; total += full;
                blocks.Add(new[] { full, small, how & 63, body });
                body += small;
            }
            for (uint n = U32(info, ref p); n > 0; n--)
                nodes.Add(new Node { Offset = I64(info, ref p), Size = I64(info, ref p), Flags = U32(info, ref p), Name = Text(info, ref p) });
            data = new byte[total];
            var starts = new int[blocks.Count];
            for (int i = 1; i < starts.Length; i++) starts[i] = starts[i - 1] + blocks[i - 1][0];
            Parallel.For(0, starts.Length, i => Buffer.BlockCopy(Unpack(file, blocks[i][3], blocks[i][1], blocks[i][0], (uint)blocks[i][2]), 0, data, starts[i], blocks[i][0]));
        }

        static byte[] Unpack(byte[] b, int start, int packed, int size, uint how)
        {
            var result = new byte[size];
            if (how == 0) Buffer.BlockCopy(b, start, result, 0, size);
            else if (how == 1) new Lzma().Decode(b, start, packed, result);
            else if (how == 2 || how == 3) Lz4.Decode(b, start, packed, result);
            else throw new InvalidDataException("compression " + how);
            return result;
        }

        public int Files { get { return nodes.Count; } }
        public Assets Open(int i) { return new Assets(data, (int)nodes[i].Offset, (int)nodes[i].Size); }
        /// <summary>New content for a file, in pieces: these bundles are too large to be copied each time.</summary>
        public void Set(int i, List<ArraySegment<byte>> content) { nodes[i].New = content; }

        static void U32(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void I64(Stream s, long v) { U32(s, (uint)(v >> 32)); U32(s, (uint)v); }
        static void Text(Stream s, string t) { byte[] b = Encoding.UTF8.GetBytes(t); s.Write(b, 0, b.Length); s.WriteByte(0); }

        public byte[] Save()
        {
            var pieces = new List<ArraySegment<byte>>(); long total = 0;
            var places = new long[nodes.Count]; var sizes = new long[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                places[i] = total;
                var part = nodes[i].New ?? new List<ArraySegment<byte>> { new ArraySegment<byte>(data, (int)nodes[i].Offset, (int)nodes[i].Size) };
                foreach (var p in part) { pieces.Add(p); total += p.Count; }
                sizes[i] = total - places[i];
            }
            int count = (int)((total + Chunk - 1) / Chunk), batch = Math.Max(16, 8 * Environment.ProcessorCount), piece = 0, inside = 0;
            var body = new MemoryStream((int)Math.Min(total / 2 + Chunk, int.MaxValue / 2));
            var lengths = new int[count];
            var plain = new byte[batch][]; var packed = new byte[batch][];
            for (int first = 0; first < count; first += batch)
            {
                int here = Math.Min(batch, count - first);
                for (int i = 0; i < here; i++)
                {
                    var b = new byte[Math.Min(Chunk, total - (long)(first + i) * Chunk)];
                    for (int done = 0; done < b.Length; )
                    {
                        ArraySegment<byte> p = pieces[piece];
                        int n = Math.Min(p.Count - inside, b.Length - done);
                        Buffer.BlockCopy(p.Array, p.Offset + inside, b, done, n);
                        done += n; inside += n;
                        if (inside == p.Count) { piece++; inside = 0; }
                    }
                    plain[i] = b;
                }
                Parallel.For(0, here, i => { byte[] small = Lz4.Encode(plain[i], 0, plain[i].Length); packed[i] = small.Length < plain[i].Length ? small : plain[i]; });
                for (int i = 0; i < here; i++) { body.Write(packed[i], 0, packed[i].Length); lengths[first + i] = packed[i].Length; }
            }
            var info = new MemoryStream();
            info.Write(hash, 0, 16); U32(info, (uint)count);
            for (int i = 0; i < count; i++)
            {
                int size = (int)Math.Min(Chunk, total - (long)i * Chunk);
                U32(info, (uint)size); U32(info, (uint)lengths[i]);
                info.WriteByte(0); info.WriteByte((byte)(lengths[i] < size ? 3 : 0));
            }
            U32(info, (uint)nodes.Count);
            for (int i = 0; i < nodes.Count; i++) { I64(info, places[i]); I64(info, sizes[i]); U32(info, nodes[i].Flags); Text(info, nodes[i].Name); }
            byte[] list = info.ToArray(), shortList = Lz4.Encode(list, 0, list.Length);
            var head = new MemoryStream();
            Text(head, kind); U32(head, format); Text(head, player); Text(head, engine);
            long all = head.Length + (kind == "UnityFS" ? 20 : 21) + shortList.Length + body.Length;
            I64(head, all); U32(head, (uint)shortList.Length); U32(head, (uint)list.Length); U32(head, 0x43 | extra);
            if (kind != "UnityFS") head.WriteByte(0);
            head.Write(shortList, 0, shortList.Length);
            var file = new byte[all];
            Buffer.BlockCopy(head.GetBuffer(), 0, file, 0, (int)head.Length);
            Buffer.BlockCopy(body.GetBuffer(), 0, file, (int)head.Length, (int)body.Length);
            return file;
        }
    }

    /// <summary>The objects inside a bundle (Unity 5.3 format).</summary>
    class Assets
    {
        public class Item
        {
            public long Id; public int Class, Field, Start, Length;
            byte[] file, changed;
            public Item(byte[] file) { this.file = file; }
            /// <summary>A copy of the object, or its new content.</summary>
            public byte[] Data
            {
                get { if (changed != null) return changed; var b = new byte[Length]; Buffer.BlockCopy(file, Start, b, 0, Length); return b; }
                set { changed = value; }
            }
            public ArraySegment<byte> Piece { get { return changed != null ? new ArraySegment<byte>(changed) : new ArraySegment<byte>(file, Start, Length); } }
        }
        const int Android = 13;

        readonly byte[] head; readonly int platform;        // everything before the objects
        public readonly List<Item> Items = new List<Item>();
        /// <summary>The other files that this one uses, in order.</summary>
        public readonly string Links = "";
        const long AtlasScript = -277190597121967197;
        public bool ForAndroid { get { return BitConverter.ToInt32(head, platform) == Android; } }
        public void MakeAndroid() { Buffer.BlockCopy(BitConverter.GetBytes(Android), 0, head, platform, 4); }

        static int Big(byte[] b, int p) { return b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]; }
        static void Big(byte[] b, int p, int v) { b[p] = (byte)(v >> 24); b[p + 1] = (byte)(v >> 16); b[p + 2] = (byte)(v >> 8); b[p + 3] = (byte)v; }

        public Assets(byte[] all, int from, int size)
        {
            if (size < 20 || Big(all, from + 8) != 15 || all[from + 16] != 0 || Big(all, from + 4) != size) throw new InvalidDataException("not a Unity 5.3 file");
            byte[] file = head = new byte[Big(all, from + 12)];
            Buffer.BlockCopy(all, from, head, 0, head.Length);
            int p = 20;
            while (file[p++] != 0) { }
            platform = p; p += 4;
            bool trees = file[p++] != 0;
            int types = BitConverter.ToInt32(file, p); p += 4;
            for (; types > 0; types--)
            {
                int kind = BitConverter.ToInt32(file, p); p += 4 + (kind < 0 ? 32 : 16);
                if (trees) p += 8 + 24 * BitConverter.ToInt32(file, p) + BitConverter.ToInt32(file, p + 4);
            }
            int count = BitConverter.ToInt32(file, p); p += 4;
            for (int i = 0; i < count; i++)
            {
                p = p + 3 & ~3;
                Items.Add(new Item(all)
                {
                    Id = BitConverter.ToInt64(file, p), Field = p + 8, Class = BitConverter.ToUInt16(file, p + 20),
                    Start = from + head.Length + BitConverter.ToInt32(file, p + 8), Length = BitConverter.ToInt32(file, p + 12)
                });
                p += 25;
            }
            count = BitConverter.ToInt32(file, p); p += 4;
            for (int i = 0; i < count; i++) p = (p + 4 + 3 & ~3) + 8;
            count = BitConverter.ToInt32(file, p); p += 4;
            var links = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                while (file[p++] != 0) { }
                int name = p += 20;
                while (file[p++] != 0) { }
                links.Append(Encoding.UTF8.GetString(file, name, p - name - 1)).Append('\n');
            }
            Links = links.ToString();
        }

        /// <summary>The name that most kinds of objects start with.</summary>
        public static string Name(byte[] b)
        {
            int n = b.Length < 4 ? -1 : BitConverter.ToInt32(b, 0);
            return n < 0 || n > b.Length - 4 ? "" : Encoding.UTF8.GetString(b, 4, n);
        }

        /// <summary>The list of places of the small pictures inside a large one (UIAtlas), in pixels.</summary>
        public bool IsAtlas(Item item)
        {
            if (item.Class != 114 || item.Length < 28) return false;
            byte[] b = item.Data;
            long script = BitConverter.ToInt64(b, 20);
            if (BitConverter.ToInt32(b, 16) != 0) return script == AtlasScript;
            Item found = Items.Find(i => i.Id == script);
            return found != null && found.Class == 115 && Name(found.Data) == "UIAtlas";
        }

        public List<ArraySegment<byte>> Save()
        {
            var order = new List<Item>(Items);
            order.Sort((a, b) => a.Start.CompareTo(b.Start));
            var pieces = new List<ArraySegment<byte>> { new ArraySegment<byte>(head) };
            var blank = new byte[8]; int end = 0;
            foreach (Item i in order)
            {
                int gap = (end + 7 & ~7) - end;
                if (gap > 0) pieces.Add(new ArraySegment<byte>(blank, 0, gap));
                end += gap;
                ArraySegment<byte> p = i.Piece;
                Buffer.BlockCopy(BitConverter.GetBytes(end), 0, head, i.Field, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(p.Count), 0, head, i.Field + 4, 4);
                if (p.Count > 0) pieces.Add(p);
                end += p.Count;
            }
            Big(head, 4, head.Length + end);
            return pieces;
        }
    }

    /// <summary>A Texture2D of Unity 5.3.</summary>
    class Picture
    {
        public const int Class = 28;
        public string Name; public int Width, Height, Format, Mips; public byte[] Pixels;
        readonly byte[] head, middle;       // everything between the sizes and the pixels, kept as it is
        public readonly bool Plain;         // one 2D image, stored here

        public Picture(byte[] b)
        {
            int n = BitConverter.ToInt32(b, 0), p = 4 + n + 3 & ~3;
            Name = Encoding.UTF8.GetString(b, 4, n);
            head = Part(b, 0, p);
            Width = BitConverter.ToInt32(b, p); Height = BitConverter.ToInt32(b, p + 4);
            int whole = BitConverter.ToInt32(b, p + 8); Format = BitConverter.ToInt32(b, p + 12); Mips = BitConverter.ToInt32(b, p + 16);
            middle = Part(b, p + 20, 36);   // readable flags, count, dimension, filter, aniso, bias, wrap, lightmap, colour space
            int size = BitConverter.ToInt32(b, p + 56);
            Pixels = Part(b, p + 60, size);
            int q = p + 60 + size + 3 & ~3;
            Plain = BitConverter.ToInt32(middle, 4) == 1 && BitConverter.ToInt32(middle, 8) == 2 && whole == size && size > 0
                && BitConverter.ToInt32(b, q + 4) == 0 && BitConverter.ToInt32(b, q + 8) == 0 && q + 12 == b.Length;
        }

        static byte[] Part(byte[] b, int p, int n) { var r = new byte[n]; Buffer.BlockCopy(b, p, r, 0, n); return r; }

        public byte[] Save()
        {
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write(head); w.Write(Width); w.Write(Height); w.Write(Pixels.Length); w.Write(Format); w.Write(Mips); w.Write(middle);
            w.Write(Pixels.Length); w.Write(Pixels);
            while (m.Length % 4 != 0) w.Write((byte)0);
            w.Write(0); w.Write(0); w.Write(0);
            return m.ToArray();
        }

        public bool FromApple { get { return Plain && Format >= 30 && Format <= 33; } }
        /// <summary>Every pixel is stored as it is, so any device reads it.</summary>
        public bool Exact { get { return Plain && (Format == 1 || Format >= 3 && Format <= 5); } }

        /// <summary>Directions rather than colours: small errors show as squares in the light.</summary>
        bool Normals { get { return BitConverter.ToInt32(middle, 28) == 4; } }

        /// <summary>Apple's compression (PVRTC) to one that Android reads: the same choice as the game made for this picture,
        /// uncompressed (<paramref name="android"/> 3, 4, 5...), ETC1 (34) or ETC2.</summary>
        public void Convert(int android)
        {
            bool two = Format < 32, alpha = (Format & 1) != 0, first = true, exact = android < 30, smooth = android != 34 || Normals;
            var all = new MemoryStream();
            int w = Width, h = Height, p = 0;
            for (int i = 0; i < Mips; i++)
            {
                int size = two ? Math.Max(w, 16) * Math.Max(h, 8) / 4 : Math.Max(w, 8) * Math.Max(h, 8) / 2;
                uint[] image = Pvrtc.Decode(Pixels, p, w, h, two);
                if (first && alpha) { alpha = false; foreach (uint c in image) if (c >> 24 != 255) { alpha = true; break; } }
                first = false;
                byte[] packed;
                if (exact)
                {
                    int n = alpha ? 4 : 3;
                    packed = new byte[image.Length * n];
                    for (int k = 0, o = 0; k < image.Length; k++, o += n)
                    {
                        uint c = image[k];
                        packed[o] = (byte)c; packed[o + 1] = (byte)(c >> 8); packed[o + 2] = (byte)(c >> 16);
                        if (alpha) packed[o + 3] = (byte)(c >> 24);
                    }
                }
                else packed = Etc.Encode(image, w, h, alpha, smooth);
                all.Write(packed, 0, packed.Length);
                p += size; w = Math.Max(1, w / 2); h = Math.Max(1, h / 2);
            }
            if (p != Pixels.Length) throw new InvalidDataException("texture size");
            Pixels = all.ToArray(); Format = exact ? alpha ? 4 : 3 : alpha ? 47 : smooth ? 45 : 34;
        }

        /// <summary>Takes the pixels of the same picture in a larger size.</summary>
        public void Replace(Picture better)
        {
            Width = better.Width; Height = better.Height; Format = better.Format; Mips = better.Mips; Pixels = better.Pixels;
        }
    }

    /// <summary>A shader of Unity 5.3: a description, and the compiled programs.</summary>
    class Shading
    {
        public const int Class = 48;
        public readonly string Label;       // the name in the description: many shaders have no other
        readonly byte[] data; readonly int script, links;
        public Shading(byte[] b)
        {
            data = b;
            script = Skip(b, 0);
            string text = Encoding.UTF8.GetString(b, script + 4, BitConverter.ToInt32(b, script));
            string[] parts = text.Split(new[] { '"' }, 3);
            Label = parts.Length > 1 ? parts[1] : "";
            links = Skip(b, Skip(b, Skip(b, script)) + 4);
        }
        static int Skip(byte[] b, int p) { return p + 4 + BitConverter.ToInt32(b, p) + 3 & ~3; }

        /// <summary>The situations that the programs are made for (shadows, light maps...).</summary>
        public HashSet<string> Cases()
        {
            var all = new HashSet<string>();
            int p = Skip(data, Skip(data, script)), size = BitConverter.ToInt32(data, p), packed = BitConverter.ToInt32(data, p + 4);
            if (packed == 0) return all;
            var b = new byte[size];
            Lz4.Decode(data, p + 8, packed, b);
            for (int i = BitConverter.ToInt32(b, 0); i > 0; i--)
            {
                int q = BitConverter.ToInt32(b, 8 * i - 4), kind = BitConverter.ToInt32(b, q + 4);
                var words = new List<string>();
                q += 24;
                for (int k = BitConverter.ToInt32(b, q - 4); k > 0; k--) { words.Add(Encoding.ASCII.GetString(b, q + 4, BitConverter.ToInt32(b, q))); q = Skip(b, q); }
                words.Sort(StringComparer.Ordinal);
                all.Add(kind + " " + string.Join(" ", words.ToArray()));
            }
            return all;
        }

        /// <summary>This shader with the programs of another platform. What it is linked to stays.</summary>
        public byte[] With(Shading other)
        {
            var m = new MemoryStream();
            m.Write(data, 0, script); m.Write(other.data, other.script, other.links - other.script); m.Write(data, links, data.Length - links);
            return m.ToArray();
        }
        public int Links { get { return BitConverter.ToInt32(data, links); } }

        string Description { get { return Encoding.UTF8.GetString(data, script + 4, BitConverter.ToInt32(data, script)); } }
        /// <summary>It did not compile when the game was made: Unity uses its fallback, a simpler shader.</summary>
        public bool Broken { get { return Description.Contains("had shader errors"); } }

        static string Between(string text, string from, string to, out int start, out int end)
        {
            start = text.IndexOf(from, StringComparison.Ordinal); end = text.LastIndexOf(to, StringComparison.Ordinal);
            if (start < 0 || end < start) throw new InvalidDataException("shader");
            return text.Substring(start, end - start);
        }

        /// <summary>This broken shader with the programs of its twin that works, and the light that the twin lacks.
        /// Everything comes from the game itself: the twin has the same line of light in its programs for slow devices.</summary>
        public byte[] Repaired(Shading twin)
        {
            const string Programs = "Program \"vp\" {", End = "\n }\n}\n";
            string mine = Description, theirs = twin.Description; int start, end, x, y;
            theirs = theirs.Substring(theirs.IndexOf("Name \"FORWARD\"", StringComparison.Ordinal));
            string good = Between(theirs, Programs, End, out x, out y);
            Between(mine, Programs, End, out start, out end);
            byte[] text = Encoding.UTF8.GetBytes(mine.Substring(0, start) + good + mine.Substring(end));

            int p = Skip(twin.data, Skip(twin.data, twin.script)), packed = BitConverter.ToInt32(twin.data, p + 4);
            var b = new byte[BitConverter.ToInt32(twin.data, p)];
            Lz4.Decode(twin.data, p + 8, packed, b);
            int count = BitConverter.ToInt32(b, 0), place = 4 + 8 * count, lit = 0;
            var table = new MemoryStream(); var body = new MemoryStream(); var w = new BinaryWriter(table);
            w.Write(count);
            for (int i = 0; i < count; i++)
            {
                int from = BitConverter.ToInt32(b, 4 + 8 * i), size = BitConverter.ToInt32(b, 8 + 8 * i), q = from + 24;
                for (int k = BitConverter.ToInt32(b, from + 20); k > 0; k--) q = Skip(b, q);
                string code = Encoding.UTF8.GetString(b, q + 4, BitConverter.ToInt32(b, q)); int after = Skip(b, q);
                var one = new MemoryStream();
                one.Write(b, from, q - from);
                if (code.Contains("_BumpMap")) { code = Lit(code); lit++; }
                byte[] raw = Encoding.UTF8.GetBytes(code);
                one.Write(BitConverter.GetBytes(raw.Length), 0, 4); one.Write(raw, 0, raw.Length);
                while (one.Length % 4 != 0) one.WriteByte(0);
                one.Write(b, after, from + size - after);
                w.Write(place); w.Write((int)one.Length); place += (int)one.Length;
                one.WriteTo(body);
            }
            if (lit == 0) throw new InvalidDataException("shader");
            body.WriteTo(table);
            byte[] all = table.ToArray(), small = Lz4.Encode(all, 0, all.Length);

            var m = new MemoryStream(); var o = new BinaryWriter(m);
            o.Write(data, 0, script); o.Write(text.Length); o.Write(text);
            while (m.Length % 4 != 0) o.Write((byte)0);
            int path = Skip(data, script);
            o.Write(data, path, Skip(data, path) - path);
            o.Write(all.Length); o.Write(small.Length); o.Write(small);
            while (m.Length % 4 != 0) o.Write((byte)0);
            o.Write(data, links, data.Length - links);
            return m.ToArray();
        }

        /// <summary>This shader with every variable of its vertex programs set to zero at the start. The game forgot some, and reads them:
        /// each graphics chip then shows what it finds there, black or random colours. null when there is nothing to do.</summary>
        public byte[] Steady()
        {
            int p = Skip(data, Skip(data, script)), packed = BitConverter.ToInt32(data, p + 4), fixes = 0;
            if (packed == 0) return null;
            var b = new byte[BitConverter.ToInt32(data, p)];
            Lz4.Decode(data, p + 8, packed, b);
            int count = BitConverter.ToInt32(b, 0), place = 4 + 8 * count;
            var table = new MemoryStream(); var body = new MemoryStream(); var w = new BinaryWriter(table);
            w.Write(count);
            for (int i = 0; i < count; i++)
            {
                int from = BitConverter.ToInt32(b, 4 + 8 * i), size = BitConverter.ToInt32(b, 8 + 8 * i), q = from + 24;
                for (int k = BitConverter.ToInt32(b, from + 20); k > 0; k--) q = Skip(b, q);
                string code = Encoding.UTF8.GetString(b, q + 4, BitConverter.ToInt32(b, q)); int after = Skip(b, q);
                int start = code.IndexOf("#ifdef VERTEX", StringComparison.Ordinal), end = code.IndexOf("#ifdef FRAGMENT", StringComparison.Ordinal);
                if (start >= 0 && end > start)
                    code = code.Substring(0, start) + Regex.Replace(code.Substring(start, end - start), @"(?m)^( +(?:lowp|mediump|highp) (float|vec[234]) \w+);(\r?)$",
                        m => { fixes++; return m.Groups[1].Value + " = " + m.Groups[2].Value + "(0.0);" + m.Groups[3].Value; }) + code.Substring(end);
                byte[] raw = Encoding.UTF8.GetBytes(code);
                var one = new MemoryStream();
                one.Write(b, from, q - from);
                one.Write(BitConverter.GetBytes(raw.Length), 0, 4); one.Write(raw, 0, raw.Length);
                while (one.Length % 4 != 0) one.WriteByte(0);
                one.Write(b, after, from + size - after);
                w.Write(place); w.Write((int)one.Length); place += (int)one.Length;
                one.WriteTo(body);
            }
            if (fixes == 0) return null;
            body.WriteTo(table);
            byte[] all = table.ToArray(), small = Lz4.Encode(all, 0, all.Length);
            var result = new MemoryStream(); var o = new BinaryWriter(result);
            o.Write(data, 0, p); o.Write(all.Length); o.Write(small.Length); o.Write(small);
            while (result.Length % 4 != 0) o.Write((byte)0);
            o.Write(data, links, data.Length - links);
            return result.ToArray();
        }

        /// <summary>Adds the light of a character's own parts (lava, eyes...): colour x mask x strength, as in the game's other shaders.</summary>
        static string Lit(string code)
        {
            if (code.Contains("_EmissionLM")) return code;
            int f = code.IndexOf("#ifdef FRAGMENT", StringComparison.Ordinal);
            string vertex = code.Substring(0, f), pixel = code.Substring(f);
            Match read = Regex.Match(pixel, @"(tmpvar_\d+) = texture2D \(_MainTex, \w+\);"), result = Regex.Match(pixel, @"  gl_FragData\[0\] = (\w+);");
            Match colour = Regex.Match(pixel, @"(tmpvar_\d+) = \(" + read.Groups[1].Value + @" \* _Color\);");
            const string Colour = "uniform mediump vec4 _Color;";
            if (!read.Success || !result.Success || !colour.Success || !pixel.Contains(Colour)) throw new InvalidDataException("shader");
            string r = result.Groups[1].Value, c = colour.Groups[1].Value;
            pixel = pixel.Insert(result.Index, string.Format("  {0}.xyz = ({0}.xyz + ((({1}.xyz * {1}.w) * _EmissionColor.xyz) * (_ExposureIBL.w * _EmissionLM)));\n", r, c));
            return vertex + pixel.Replace(Colour, Colour + "\nuniform mediump vec4 _EmissionColor;\nuniform mediump float _EmissionLM;");
        }
    }

    static class Models
    {
        public const int Script = 114, Sprite = 213;

        /// <summary>The Android version of the shaders in a bundle.</summary>
        public static void Learn(Dictionary<string, List<Shading>> known, byte[] android)
        {
            var bundle = new Bundle(android);
            for (int f = 0; f < bundle.Files; f++)
                foreach (Assets.Item i in bundle.Open(f).Items)
                {
                    if (i.Class != Shading.Class) continue;
                    var s = new Shading(i.Data); List<Shading> list;
                    if (!known.TryGetValue(s.Label, out list)) known[s.Label] = list = new List<Shading>();
                    list.Add(s);
                }
        }

        const string BrokenRelief = "Custom/Character/Self-Illumin Bumped Specular IBL(BHS)", GoodRelief = "Custom/Character/Bumped Specular IBL(BHS)";

        /// <summary>They read a colour that the game never sets: random colours on the wings of Whirlwind, the knives of Stealth Elf, golden cards...</summary>
        static readonly string[] Forgetful = { "Custom/Character/Specular IBL(BHS)", "Custom/Character/Transparent/Bumped Specular Cutout IBL(BHS)",
            "Custom/NotCard/GoldUber", "Custom/Card/GoldenPortraitUber_Frame", "Custom/Card/Golden/Portrait/background", "Custom/Card/Golden/Portrait/Character" };

        /// <summary>The game's common file with its shaders repaired: the ones that show random colours on some devices and, when asked, the one
        /// that draws the relief of some characters (Eruptor, Hex, Stealth Elf...). It was already broken in the original game: their relief is
        /// in the files, but was never shown. null when there is nothing to repair.</summary>
        public static byte[] Repair(byte[] android, bool relief, out bool shown)
        {
            var bundle = new Bundle(android); bool done = false; shown = false;
            for (int f = 0; f < bundle.Files; f++)
            {
                Assets assets = bundle.Open(f); Assets.Item broken = null; Shading bad = null, good = null; bool here = false;
                foreach (Assets.Item i in assets.Items)
                {
                    if (i.Class != Shading.Class) continue;
                    var s = new Shading(i.Data);
                    if (s.Label == BrokenRelief && s.Broken) { broken = i; bad = s; }
                    else if (s.Label == GoodRelief && !s.Broken) good = s;
                    else if (Array.IndexOf(Forgetful, s.Label) >= 0)
                    {
                        byte[] steady = s.Steady();
                        if (steady != null) { i.Data = steady; here = true; }
                    }
                }
                if (relief && broken != null && good != null) { broken.Data = bad.Repaired(good); here = shown = true; }
                if (here) { bundle.Set(f, assets.Save()); done = true; }
            }
            return done ? bundle.Save() : null;
        }

        /// <summary>A model or a scene that Android does not have like this. Every texture is converted; shaders are replaced by
        /// Android's when it has them for at least the same situations.</summary>
        public static byte[] Whole(byte[] apple, Dictionary<string, List<Shading>> known, Action<long> step)
        {
            var bundle = new Bundle(apple);
            for (int f = 0; f < bundle.Files; f++)
            {
                Assets assets = bundle.Open(f);
                foreach (Assets.Item i in assets.Items)
                    if (i.Class == Shading.Class)
                    {
                        var mine = new Shading(i.Data); List<Shading> list;
                        if (!known.TryGetValue(mine.Label, out list)) continue;
                        HashSet<string> needed = mine.Cases();
                        Shading good = list.Find(s => s.Links == mine.Links && needed.IsSubsetOf(s.Cases()));
                        if (good != null) i.Data = mine.With(good);
                    }
                    else if (i.Class == Picture.Class)
                    {
                        var picture = new Picture(i.Data);
                        if (!picture.FromApple) continue;       // the others are the same everywhere
                        step(picture.Pixels.Length);
                        picture.Convert(45);
                        i.Data = picture.Save();
                    }
                assets.MakeAndroid();
                bundle.Set(f, assets.Save());
            }
            return bundle.Save();
        }

        /// <summary>The Android file with the iPad's textures where these are better. null when there are none.
        /// <paramref name="every"/>: all of them, for the large pictures cut into buttons and icons.</summary>
        public static byte[] Sharper(byte[] android, byte[] apple, bool every, Action<long> step, out int changed)
        {
            changed = 0;
            var bundle = new Bundle(android); var other = new Bundle(apple);
            if (bundle.Files != other.Files) throw new InvalidDataException("files");
            for (int f = 0; f < bundle.Files; f++)
            {
                Assets assets = bundle.Open(f), theirs = other.Open(f); int here = 0;
                if (!assets.ForAndroid) throw new InvalidDataException("platform");
                var better = new Dictionary<long, Assets.Item>();
                foreach (Assets.Item i in theirs.Items) better[i.Id] = i;
                var replaced = new HashSet<long>();
                foreach (Assets.Item i in assets.Items)
                {
                    Assets.Item good;
                    if (i.Class != Picture.Class || !better.TryGetValue(i.Id, out good) || good.Class != i.Class) continue;
                    var mine = new Picture(i.Data); var fine = new Picture(good.Data);
                    if (!mine.Plain || !fine.Plain || mine.Name != fine.Name || mine.Mips > 1 != fine.Mips > 1) continue;
                    bool same = fine.Width == mine.Width && fine.Height == mine.Height, larger = fine.Width > mine.Width && fine.Height > mine.Height;
                    if (!larger && !(same && fine.Exact && mine.Format > 30) && !(same && every && fine.FromApple)) continue;
                    if (!fine.Exact && !fine.FromApple && fine.Format != 13) continue;
                    step(fine.Pixels.Length);
                    if (fine.FromApple) fine.Convert(mine.Format);
                    mine.Replace(fine);
                    i.Data = mine.Save();
                    replaced.Add(i.Id); here++;
                }
                foreach (Assets.Item i in assets.Items)
                {
                    Assets.Item good;
                    if (i.Class != Script && i.Class != Sprite || !better.TryGetValue(i.Id, out good) || good.Class != i.Class || Same(i.Data, good.Data)) continue;
                    // Places inside a picture are counted in pixels: they come with it.
                    if (i.Class == Script ? !assets.IsAtlas(i) : !Uses(i.Data, replaced)) continue;
                    if (assets.Links != theirs.Links || i.Data.Length != good.Data.Length) throw new InvalidDataException("atlas");
                    i.Data = good.Data; here++;
                }
                if (here > 0) bundle.Set(f, assets.Save());
                changed += here;
            }
            other = null;
            return changed == 0 ? null : bundle.Save();
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static bool Uses(byte[] b, HashSet<long> ids)
        {
            for (int p = 0; p + 8 <= b.Length; p += 4) if (ids.Contains(BitConverter.ToInt64(b, p))) return true;
            return false;
        }
    }

    static class Lz4
    {
        public static void Decode(byte[] b, int p, int packed, byte[] result)
        {
            int end = p + packed, o = 0;
            while (p < end)
            {
                int token = b[p++], n = token >> 4;
                if (n == 15) { int x; do { x = b[p++]; n += x; } while (x == 255); }
                Buffer.BlockCopy(b, p, result, o, n); p += n; o += n;
                if (p >= end) break;
                int back = b[p] | b[p + 1] << 8; p += 2;
                n = token & 15;
                if (n == 15) { int x; do { x = b[p++]; n += x; } while (x == 255); }
                for (n += 4; n > 0; n--, o++) result[o] = result[o - back];
            }
            if (o != result.Length) throw new InvalidDataException("lz4");
        }

        static void Length(MemoryStream m, int n) { for (; n >= 255; n -= 255) m.WriteByte(255); m.WriteByte((byte)n); }

        public static byte[] Encode(byte[] b, int start, int size)
        {
            var m = new MemoryStream(size / 2 + 64);
            var head = new int[1 << 15]; var before = new int[size];        // chains of earlier places with the same 4 bytes
            for (int i = 0; i < head.Length; i++) head[i] = -1;
            int end = start + size, last = start, p = start, limit = end - 12;
            while (p < limit)
            {
                uint v = BitConverter.ToUInt32(b, p); int h = (int)(v * 2654435761u >> 17);
                int best = 0, from = 0;
                for (int c = head[h], tries = 24; c >= 0 && p - (start + c) < 65536 && tries > 0; c = before[c], tries--)
                {
                    int q = start + c;
                    if (BitConverter.ToUInt32(b, q) != v || best > 0 && b[q + best] != b[p + best]) continue;
                    int n = 4;
                    while (p + n < end - 5 && b[q + n] == b[p + n]) n++;
                    if (n > best) { best = n; from = q; }
                }
                before[p - start] = head[h]; head[h] = p - start;
                if (best < 4) { p++; continue; }
                int plain = p - last;
                m.WriteByte((byte)(Math.Min(plain, 15) << 4 | Math.Min(best - 4, 15)));
                if (plain >= 15) Length(m, plain - 15);
                m.Write(b, last, plain);
                m.WriteByte((byte)(p - from)); m.WriteByte((byte)(p - from >> 8));
                if (best - 4 >= 15) Length(m, best - 4 - 15);
                int stop = Math.Min(p + best, limit);
                for (int k = p + 1; k < stop; k++)
                {
                    h = (int)(BitConverter.ToUInt32(b, k) * 2654435761u >> 17);
                    before[k - start] = head[h]; head[h] = k - start;
                }
                last = p = p + best;
            }
            int rest = end - last;
            m.WriteByte((byte)(Math.Min(rest, 15) << 4));
            if (rest >= 15) Length(m, rest - 15);
            m.Write(b, last, rest);
            return m.ToArray();
        }
    }

    /// <summary>LZMA, for game data that uses it.</summary>
    class Lzma
    {
        const int Half = 1024;
        byte[] b; int p; uint range, code;

        static ushort[] New(int n) { var t = new ushort[n]; for (int i = 0; i < n; i++) t[i] = Half; return t; }

        int Bit(ushort[] t, int i)
        {
            uint bound = (range >> 11) * t[i]; int bit;
            if (code < bound) { range = bound; t[i] += (ushort)(2048 - t[i] >> 5); bit = 0; }
            else { range -= bound; code -= bound; t[i] -= (ushort)(t[i] >> 5); bit = 1; }
            if (range < 1 << 24) { range <<= 8; code = code << 8 | b[p++]; }
            return bit;
        }
        int Tree(ushort[] t, int from, int bits) { int m = 1; for (int i = 0; i < bits; i++) m = m << 1 | Bit(t, from + m); return m - (1 << bits); }
        int Reverse(ushort[] t, int from, int bits) { int m = 1, v = 0; for (int i = 0; i < bits; i++) { int x = Bit(t, from + m); m = m << 1 | x; v |= x << i; } return v; }

        class Lengths { public ushort[] Choice = New(2), Low = New(128), Middle = New(128), High = New(256); }
        int Length(Lengths l, int state)
        {
            if (Bit(l.Choice, 0) == 0) return Tree(l.Low, state << 3, 3);
            if (Bit(l.Choice, 1) == 0) return 8 + Tree(l.Middle, state << 3, 3);
            return 16 + Tree(l.High, 0, 8);
        }

        public void Decode(byte[] source, int start, int packed, byte[] o)
        {
            b = new byte[packed + 8]; Buffer.BlockCopy(source, start, b, 0, packed);
            int lc = b[0] % 9, lp = b[0] / 9 % 5, pb = b[0] / 45;
            p = 6; range = uint.MaxValue; code = 0;             // 5 bytes of settings, then a zero byte
            for (int i = 0; i < 4; i++) code = code << 8 | b[p++];
            ushort[] literal = New(0x300 << lc + lp), match = New(192), rep = New(12), rep0 = New(12), rep1 = New(12), rep2 = New(12), repLong = New(192),
                slot = New(256), special = New(128), align = New(16);
            var plain = new Lengths(); var again = new Lengths();
            int r0 = 0, r1 = 0, r2 = 0, r3 = 0, state = 0, n = 0;
            while (n < o.Length)
            {
                int ps = n & (1 << pb) - 1, length;
                if (Bit(match, (state << 4) + ps) == 0)
                {
                    int before = n > 0 ? o[n - 1] : 0, t = 0x300 * (((n & (1 << lp) - 1) << lc) + (before >> 8 - lc)), m = 1;
                    if (state >= 7)
                    {
                        int old = o[n - r0 - 1];
                        while (m < 0x100)
                        {
                            int high = old >> 7 & 1; old <<= 1;
                            int x = Bit(literal, t + (1 + high << 8) + m);
                            m = m << 1 | x;
                            if (high != x) break;
                        }
                    }
                    while (m < 0x100) m = m << 1 | Bit(literal, t + m);
                    o[n++] = (byte)m;
                    state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                    continue;
                }
                if (Bit(rep, state) != 0)
                {
                    if (Bit(rep0, state) == 0)
                    {
                        if (Bit(repLong, (state << 4) + ps) == 0) { state = state < 7 ? 9 : 11; o[n] = o[n - r0 - 1]; n++; continue; }
                    }
                    else
                    {
                        int d;
                        if (Bit(rep1, state) == 0) d = r1;
                        else { if (Bit(rep2, state) == 0) d = r2; else { d = r3; r3 = r2; } r2 = r1; }
                        r1 = r0; r0 = d;
                    }
                    length = Length(again, ps); state = state < 7 ? 8 : 11;
                }
                else
                {
                    r3 = r2; r2 = r1; r1 = r0;
                    length = Length(plain, ps); state = state < 7 ? 7 : 10;
                    int s = Tree(slot, Math.Min(length, 3) << 6, 6);
                    if (s < 4) r0 = s;
                    else
                    {
                        int bits = (s >> 1) - 1;
                        r0 = (2 | s & 1) << bits;
                        if (s < 14) r0 += Reverse(special, r0 - s, bits);
                        else
                        {
                            int v = 0;
                            for (int i = bits - 4; i > 0; i--)
                            {
                                range >>= 1; int x = code >= range ? 1 : 0;
                                if (x == 1) code -= range;
                                v = v << 1 | x;
                                if (range < 1 << 24) { range <<= 8; code = code << 8 | b[p++]; }
                            }
                            r0 += (v << 4) + Reverse(align, 0, 4);
                        }
                    }
                    if (r0 == -1) break;
                }
                for (length += 2; length > 0 && n < o.Length; length--, n++) o[n] = o[n - r0 - 1];
            }
            if (n != o.Length) throw new InvalidDataException("lzma");
        }
    }

    /// <summary>PVRTC 1, 2 and 4 bits per pixel. Pixels are 0xAABBGGRR.</summary>
    static class Pvrtc
    {
        struct Rgba { public int R, G, B, A; }

        static int Spread(int v) { v &= 0xFFFF; v = (v | v << 8) & 0x00FF00FF; v = (v | v << 4) & 0x0F0F0F0F; v = (v | v << 2) & 0x33333333; return (v | v << 1) & 0x55555555; }

        /// <summary>Blocks are stored in Morton order, over the square part common to both sides.</summary>
        static int Place(int x, int y, int bw, int bh)
        {
            int small = Math.Min(bw, bh), bits = 0;
            while (1 << bits < small) bits++;
            int low = Spread(y & small - 1) | Spread(x & small - 1) << 1;
            return low | ((bw > bh ? x : y) >> bits) << 2 * bits;
        }

        static Rgba ColorA(uint c)
        {
            if ((c & 0x8000) != 0)
            {
                int r = (int)(c >> 10 & 31), g = (int)(c >> 5 & 31), b = (int)(c >> 1 & 15);
                return new Rgba { R = r, G = g, B = b << 1 | b >> 3, A = 15 };
            }
            else
            {
                int a = (int)(c >> 12 & 7), r = (int)(c >> 8 & 15), g = (int)(c >> 4 & 15), b = (int)(c >> 1 & 7);
                return new Rgba { R = r << 1 | r >> 3, G = g << 1 | g >> 3, B = b << 2 | b >> 1, A = a << 1 };
            }
        }
        static Rgba ColorB(uint c)
        {
            c >>= 16;
            if ((c & 0x8000) != 0) return new Rgba { R = (int)(c >> 10 & 31), G = (int)(c >> 5 & 31), B = (int)(c & 31), A = 15 };
            int a = (int)(c >> 12 & 7), r = (int)(c >> 8 & 15), g = (int)(c >> 4 & 15), b = (int)(c & 15);
            return new Rgba { R = r << 1 | r >> 3, G = g << 1 | g >> 3, B = b << 1 | b >> 3, A = a << 1 };
        }

        public static uint[] Decode(byte[] data, int start, int width, int height, bool two)
        {
            int cw = two ? 8 : 4, w = Math.Max(width, two ? 16 : 8), h = Math.Max(height, 8), bw = w / cw, bh = h / 4;
            var mod = new uint[bw * bh]; var ca = new Rgba[bw * bh]; var cb = new Rgba[bw * bh]; var hard = new bool[bw * bh];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                {
                    int p = start + 8 * Place(x, y, bw, bh), i = y * bw + x;
                    mod[i] = BitConverter.ToUInt32(data, p);
                    uint c = BitConverter.ToUInt32(data, p + 4);
                    ca[i] = ColorA(c); cb[i] = ColorB(c); hard[i] = (c & 1) != 0;
                }
            // How much of colour B each pixel takes, in eighths. 100 is added where the pixel is transparent.
            var part = new int[w * h];
            for (int y = 0; y < bh; y++)
                for (int x = 0; x < bw; x++)
                {
                    int i = y * bw + x; uint m = mod[i];
                    for (int v = 0; v < 4; v++)
                        for (int u = 0; u < cw; u++)
                        {
                            int o = (y * 4 + v) * w + x * cw + u, value;
                            if (!two)
                            {
                                int bits = (int)(m >> 2 * (v * 4 + u) & 3);
                                value = hard[i] ? bits == 0 ? 0 : bits == 1 ? 4 : bits == 2 ? 104 : 8 : bits == 0 ? 0 : bits == 1 ? 3 : bits == 2 ? 5 : 8;
                            }
                            else if (!hard[i]) value = (m >> v * 8 + u & 1) != 0 ? 8 : 0;
                            else value = (u + v & 1) == 0 ? Checker(m, u, v) : -1;      // the others are guessed from their neighbours
                            part[o] = value;
                        }
                }
            if (two)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int o = y * w + x;
                        if (part[o] >= 0) continue;
                        uint m = mod[y / 4 * bw + x / 8];
                        int up = part[(y + h - 1) % h * w + x], down = part[(y + 1) % h * w + x], left = part[y * w + (x + w - 1) % w], right = part[y * w + (x + 1) % w];
                        int kind = (m & 1) == 0 ? 0 : (m >> 20 & 1) != 0 ? 2 : 1;       // all four, across, or up and down
                        part[o] = -100 - (kind == 0 ? (up + down + left + right + 2) / 4 : kind == 1 ? (left + right + 1) / 2 : (up + down + 1) / 2);
                    }
            var image = new uint[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    // Colours are smooth between the centres of four blocks.
                    int sx = x - cw / 2, sy = y - 2, bx = sx < 0 ? -1 : sx / cw, by = sy < 0 ? -1 : sy / 4, fx = sx - bx * cw, fy = sy - by * 4;
                    int x0 = (bx + bw) % bw, x1 = (bx + 1) % bw, y0 = (by + bh) % bh * bw, y1 = (by + 1) % bh * bw;
                    Rgba a = Mix(ca[y0 + x0], ca[y0 + x1], ca[y1 + x0], ca[y1 + x1], fx, fy, cw), b = Mix(cb[y0 + x0], cb[y0 + x1], cb[y1 + x0], cb[y1 + x1], fx, fy, cw);
                    int k = part[y * w + x];
                    if (k < 0) k = -100 - k;
                    bool clear = k >= 100;
                    if (clear) k -= 100;
                    int r = a.R * (8 - k) + b.R * k >> 3, g = a.G * (8 - k) + b.G * k >> 3, l = a.B * (8 - k) + b.B * k >> 3, t = clear ? 0 : a.A * (8 - k) + b.A * k >> 3;
                    image[y * width + x] = (uint)(r | g << 8 | l << 16 | t << 24);
                }
            return image;
        }

        static int Checker(uint m, int u, int v)
        {
            int bit = v * 8 + (u & ~1);
            uint bits;
            // In this mode two bits hold the kind of guess: the pixels stored there are read from a single bit.
            if (bit == 0) bits = (m & 2) != 0 ? 3u : 0u;
            else if (bit == 20 && (m & 1) != 0) bits = (m >> 21 & 1) != 0 ? 3u : 0u;
            else bits = m >> bit & 3;
            return bits == 0 ? 0 : bits == 1 ? 3 : bits == 2 ? 5 : 8;
        }

        static Rgba Mix(Rgba p, Rgba q, Rgba r, Rgba s, int fx, int fy, int cw)
        {
            int a = (cw - fx) * (4 - fy), b = fx * (4 - fy), c = (cw - fx) * fy, d = fx * fy, up = cw == 8 ? 1 : 0;
            int red = p.R * a + q.R * b + r.R * c + s.R * d >> up, green = p.G * a + q.G * b + r.G * c + s.G * d >> up,
                blue = p.B * a + q.B * b + r.B * c + s.B * d >> up, alpha = p.A * a + q.A * b + r.A * c + s.A * d >> up;
            return new Rgba { R = (red >> 6) + (red >> 1), G = (green >> 6) + (green >> 1), B = (blue >> 6) + (blue >> 1), A = (alpha >> 4) + alpha };
        }
    }

    /// <summary>ETC1 for colours, EAC for transparency.</summary>
    static class Etc
    {
        static readonly int[,] Table = { { 2, 8 }, { 5, 17 }, { 9, 29 }, { 13, 42 }, { 18, 60 }, { 24, 80 }, { 33, 106 }, { 47, 183 } };
        static readonly int[,] AlphaTable = {
            { -3, -6, -9, -15, 2, 5, 8, 14 }, { -3, -7, -10, -13, 2, 6, 9, 12 }, { -2, -5, -8, -13, 1, 4, 7, 12 }, { -2, -4, -6, -13, 1, 3, 5, 12 },
            { -3, -6, -8, -12, 2, 5, 7, 11 }, { -3, -7, -9, -11, 2, 6, 8, 10 }, { -4, -7, -8, -11, 3, 6, 7, 10 }, { -3, -5, -8, -11, 2, 4, 7, 10 },
            { -2, -6, -8, -10, 1, 5, 7, 9 }, { -2, -5, -8, -10, 1, 4, 7, 9 }, { -2, -4, -8, -10, 1, 3, 7, 9 }, { -2, -5, -7, -10, 1, 4, 6, 9 },
            { -3, -4, -7, -10, 2, 3, 6, 9 }, { -1, -2, -3, -10, 0, 1, 2, 9 }, { -4, -6, -8, -9, 3, 5, 7, 8 }, { -3, -5, -7, -9, 2, 4, 6, 8 } };

        /// <summary><paramref name="smooth"/>: also the flat gradients of ETC2, which show no steps.</summary>
        public static byte[] Encode(uint[] image, int width, int height, bool alpha, bool smooth)
        {
            int bw = (width + 3) / 4, bh = (height + 3) / 4, size = alpha ? 16 : 8;
            var result = new byte[bw * bh * size];
            Parallel.For(0, bh, y =>
            {
                var block = new uint[16];
                for (int x = 0; x < bw; x++)
                {
                    for (int v = 0; v < 4; v++)
                        for (int u = 0; u < 4; u++) block[v * 4 + u] = image[Math.Min(y * 4 + v, height - 1) * width + Math.Min(x * 4 + u, width - 1)];
                    int p = (y * bw + x) * size;
                    if (alpha) { Alpha(block, result, p); p += 8; }
                    Color(block, result, p, smooth);
                }
            });
            return result;
        }

        static int Clamp(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

        /// <summary>Best table and pixel codes for one half of a block around a base colour.</summary>
        static int Half(uint[] block, int flip, int half, int r, int g, int b, int limit, out int table, out uint codes)
        {
            int best = limit; table = 0; codes = 0;
            for (int t = 0; t < 8; t++)
            {
                int error = 0; uint bits = 0;
                int small = Table[t, 0], large = Table[t, 1];
                for (int i = 0; i < 8 && error < best; i++)
                {
                    int x = flip == 0 ? half * 2 + (i & 1) : i & 3, y = flip == 0 ? i >> 1 : half * 2 + (i >> 2);
                    uint c = block[y * 4 + x];
                    int cr = (int)(c & 255), cg = (int)(c >> 8 & 255), cb = (int)(c >> 16 & 255), near = int.MaxValue, code = 0;
                    int light = (cr - r) * 3 + (cg - g) * 6 + (cb - b), sign = light < 0 ? -1 : 1;
                    for (int k = 0; k < 2; k++)         // the other sign is never better, except at the ends of the range where it is close
                    {
                        int m = sign * (k == 0 ? small : large), dr = cr - Clamp(r + m), dg = cg - Clamp(g + m), db = cb - Clamp(b + m);
                        int e = dr * dr * 3 + dg * dg * 6 + db * db;
                        if (e < near) { near = e; code = k | (sign < 0 ? 2 : 0); }
                    }
                    error += near;
                    int place = x * 4 + y;
                    bits |= (uint)(code & 1) << place | (uint)(code >> 1) << 16 + place;
                }
                if (error < best) { best = error; table = t; codes = bits; }
            }
            return best;
        }

        static void Color(uint[] block, byte[] o, int p, bool smooth)
        {
            int best = int.MaxValue; uint high = 0, low = 0;
            for (int flip = 0; flip < 2; flip++)
            {
                var sum = new int[2, 3];
                for (int i = 0; i < 16; i++)
                {
                    int half = flip == 0 ? (i & 3) >> 1 : i >> 3;
                    sum[half, 0] += (int)(block[i] & 255); sum[half, 1] += (int)(block[i] >> 8 & 255); sum[half, 2] += (int)(block[i] >> 16 & 255);
                }
                for (int mode = 0; mode < 2; mode++)    // two 4-bit colours, or a 5-bit colour and a small difference
                {
                    var c = new int[2, 3]; int top = mode == 0 ? 15 : 31; bool fits = true;
                    for (int h = 0; h < 2; h++) for (int k = 0; k < 3; k++) c[h, k] = (sum[h, k] * top + 1020) / 2040;
                    if (mode == 1) for (int k = 0; k < 3; k++) { int d = c[1, k] - c[0, k]; fits &= d >= -4 && d <= 3; }
                    if (!fits) continue;
                    int ta, tb; uint ca, cb;
                    Func<int, int> wide = v => mode == 0 ? v * 17 : v << 3 | v >> 2;
                    int error = Half(block, flip, 0, wide(c[0, 0]), wide(c[0, 1]), wide(c[0, 2]), best, out ta, out ca);
                    if (error >= best) continue;
                    int rest = Half(block, flip, 1, wide(c[1, 0]), wide(c[1, 1]), wide(c[1, 2]), best - error, out tb, out cb);
                    if (error + rest >= best) continue;
                    best = error + rest; low = ca | cb;
                    high = (uint)(ta << 5 | tb << 2 | mode << 1 | flip);
                    for (int k = 0; k < 3; k++)
                        high |= (uint)(mode == 0 ? c[0, k] << 4 | c[1, k] : c[0, k] << 3 | c[1, k] - c[0, k] & 7) << 24 - 8 * k;
                }
            }
            if (smooth && best > 0) Plane(block, best, ref high, ref low);
            for (int i = 0; i < 4; i++) { o[p + i] = (byte)(high >> 24 - 8 * i); o[p + 4 + i] = (byte)(low >> 24 - 8 * i); }
        }

        static int Wide(int v, int bits) { return bits == 6 ? v << 2 | v >> 4 : v << 1 | v >> 6; }

        /// <summary>One colour at the first corner, one 4 pixels to the right, one 4 pixels below, and a flat gradient between them.</summary>
        static void Plane(uint[] block, int best, ref uint high, ref uint low)
        {
            int[] q = new int[9]; int total = 0;
            for (int k = 0; k < 3; k++)
            {
                // Best plane through the 16 values (least squares), then the exact steps around it.
                int sum = 0, across = 0, down = 0, bits = k == 1 ? 7 : 6, top = (1 << bits) - 1, weight = k == 0 ? 3 : k == 1 ? 6 : 1;
                for (int i = 0; i < 16; i++) { int v = (int)(block[i] >> 8 * k & 255); sum += v; across += v * (2 * (i & 3) - 3); down += v * (2 * (i >> 2) - 3); }
                double middle = sum / 16.0, dx = across / 40.0, dy = down / 40.0, corner = middle - 1.5 * (dx + dy);      // per pixel
                var c = new[] { corner, corner + 4 * dx, corner + 4 * dy };
                for (int i = 0; i < 3; i++) q[k * 3 + i] = Math.Max(0, Math.Min(top, (int)Math.Round(c[i] * top / 255)));
                int error = Miss(block, k, bits, q[k * 3], q[k * 3 + 1], q[k * 3 + 2]);
                for (bool again = true; again && error > 0; )
                {
                    again = false;
                    for (int i = 0; i < 3; i++)
                        for (int d = -1; d <= 1; d += 2)
                        {
                            int was = q[k * 3 + i], now = was + d;
                            if (now < 0 || now > top) continue;
                            q[k * 3 + i] = now;
                            int e = Miss(block, k, bits, q[k * 3], q[k * 3 + 1], q[k * 3 + 2]);
                            if (e < error) { error = e; again = true; } else q[k * 3 + i] = was;
                        }
                }
                total += error * weight;
                if (total >= best) return;
            }
            uint ro = (uint)q[0], rh = (uint)q[1], rv = (uint)q[2], go = (uint)q[3], gh = (uint)q[4], gv = (uint)q[5], bo = (uint)q[6], bh = (uint)q[7], bv = (uint)q[8];
            uint h = ro << 25 | (go >> 6) << 24 | (go & 63) << 17 | (bo >> 5) << 16 | (bo >> 3 & 3) << 11 | (bo & 7) << 7 | (rh >> 1) << 2 | 2 | rh & 1;
            // The free bits say "gradient": red and green stay in range as a difference, blue does not.
            h |= (~(h >> 30) & 1) << 31 | (~(h >> 22) & 1) << 23;
            uint a = h >> 12 & 1, b = h >> 11 & 1, c2 = h >> 9 & 1, d2 = h >> 8 & 1, full = a & c2 | (1 - a) & b & c2 & d2 | a & b & (1 - c2) & d2;
            h |= full * 7 << 13 | (1 - full) << 10;
            high = h; low = gh << 25 | bh << 19 | rv << 13 | gv << 6 | bv;
        }

        static int Miss(uint[] block, int k, int bits, int o, int h, int v)
        {
            o = Wide(o, bits); h = Wide(h, bits); v = Wide(v, bits);
            int error = 0;
            for (int i = 0; i < 16; i++)
            {
                int d = Clamp((i & 3) * (h - o) + (i >> 2) * (v - o) + 4 * o + 2 >> 2) - (int)(block[i] >> 8 * k & 255);
                error += d * d;
            }
            return error;
        }

        static void Alpha(uint[] block, byte[] o, int p)
        {
            int min = 255, max = 0;
            foreach (uint c in block) { int a = (int)(c >> 24); if (a < min) min = a; if (a > max) max = a; }
            if (min == max) { Store(o, p, min, 1, 13, 0x924924924924UL); return; }      // code 4 of table 13 adds 0
            int best = int.MaxValue, bestBase = 0, bestStep = 1, bestTable = 0; ulong bestCodes = 0;
            for (int t = 0; t < 16; t++)
            {
                int down = AlphaTable[t, 3], up = AlphaTable[t, 7], step = Math.Max(1, (max - min + (up - down) / 2) / (up - down));
                for (int s = Math.Max(1, step - 1); s <= Math.Min(15, step + 1); s++)
                {
                    int center = Clamp((min + max - (up + down) * s + 1) / 2), error = 0; ulong codes = 0;
                    for (int i = 0; i < 16 && error < best; i++)
                    {
                        int a = (int)(block[(i & 3) * 4 + (i >> 2)] >> 24), near = int.MaxValue, code = 0;     // by columns
                        for (int k = 0; k < 8; k++) { int e = a - Clamp(center + AlphaTable[t, k] * s); e *= e; if (e < near) { near = e; code = k; } }
                        error += near; codes = codes << 3 | (uint)code;
                    }
                    if (error < best) { best = error; bestBase = center; bestStep = s; bestTable = t; bestCodes = codes; }
                }
            }
            Store(o, p, bestBase, bestStep, bestTable, bestCodes);
        }

        static void Store(byte[] o, int p, int center, int step, int table, ulong codes)
        {
            o[p] = (byte)center; o[p + 1] = (byte)(step << 4 | table);
            for (int i = 0; i < 6; i++) o[p + 2 + i] = (byte)(codes >> 40 - 8 * i);
        }
    }
}
