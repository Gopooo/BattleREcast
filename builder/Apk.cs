// Battlecast Builder: reads the player's own APK, adds the changes and signs the result.
// No game file is inside this program, only the differences and the server.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace BattlecastBuilder
{
    /// <summary>A problem to show to the player, already in plain words.</summary>
    class BuildException : Exception { public BuildException(string text) : base(text) { } }

    class ZipItem
    {
        public string Name; public ushort Method; public uint Crc; public long Packed, Size, Header;
        public bool IsFolder { get { return Name.EndsWith("/", StringComparison.Ordinal); } }
    }

    /// <summary>Just enough ZIP reading for an APK. Entries can be copied without unpacking them.</summary>
    class ZipSource : IDisposable
    {
        readonly Stream file;
        long listStart; byte[] list, end;
        public readonly List<ZipItem> Items = new List<ZipItem>();
        readonly Dictionary<string, ZipItem> byName = new Dictionary<string, ZipItem>();

        public ZipSource(Stream source)
        {
            file = source;
            int tail = (int)Math.Min(file.Length, 65557);
            end = ReadAt(file.Length - tail, tail);
            int p = tail - 22;
            while (p >= 0 && BitConverter.ToUInt32(end, p) != 0x06054b50) p--;
            if (p < 0) throw new BuildException("This file is damaged or is not an APK.");
            int count = BitConverter.ToUInt16(end, p + 10);
            listStart = BitConverter.ToUInt32(end, p + 16);
            list = ReadAt(listStart, (int)BitConverter.ToUInt32(end, p + 12));
            end = new ArraySegment<byte>(end, p, tail - p).ToArray();
            for (int i = 0, q = 0; i < count; i++)
            {
                if (q + 46 > list.Length || BitConverter.ToUInt32(list, q) != 0x02014b50) throw new BuildException("This file is damaged.");
                int name = BitConverter.ToUInt16(list, q + 28), extra = BitConverter.ToUInt16(list, q + 30);
                var item = new ZipItem
                {
                    Name = Encoding.UTF8.GetString(list, q + 46, name), Method = BitConverter.ToUInt16(list, q + 10),
                    Crc = BitConverter.ToUInt32(list, q + 16), Packed = BitConverter.ToUInt32(list, q + 20),
                    Size = BitConverter.ToUInt32(list, q + 24), Header = BitConverter.ToUInt32(list, q + 42)
                };
                for (int x = q + 46 + name, stop = x + extra; x + 4 <= stop; x += 4 + BitConverter.ToUInt16(list, x + 2))
                {
                    if (BitConverter.ToUInt16(list, x) != 1) continue;      // ZIP64 sizes, used by some tools even when not needed
                    int v = x + 4;
                    if (item.Size == uint.MaxValue) { item.Size = BitConverter.ToInt64(list, v); v += 8; }
                    if (item.Packed == uint.MaxValue) { item.Packed = BitConverter.ToInt64(list, v); v += 8; }
                    if (item.Header == uint.MaxValue) item.Header = BitConverter.ToInt64(list, v);
                }
                Items.Add(item);
                byName[item.Name] = item;
                q += 46 + name + extra + BitConverter.ToUInt16(list, q + 32);
            }
        }

        byte[] ReadAt(long place, int size)
        {
            file.Position = place;
            var data = new byte[size];
            for (int n, done = 0; done < size; done += n)
                if ((n = file.Read(data, done, size - done)) <= 0) throw new BuildException("This file is incomplete. Copy or download it again.");
            return data;
        }

        public bool Has(string name) { return byName.ContainsKey(name); }
        public ZipItem Find(string name) { ZipItem i; return byName.TryGetValue(name, out i) ? i : null; }

        /// <summary>The bytes as stored in the file, still compressed.</summary>
        public byte[] Raw(ZipItem item)
        {
            byte[] head = ReadAt(item.Header, 30);
            return ReadAt(item.Header + 30 + BitConverter.ToUInt16(head, 26) + BitConverter.ToUInt16(head, 28), checked((int)item.Packed));
        }

        /// <summary>For an entry too large for memory. Closing the result closes this file too.</summary>
        public Stream Flow(ZipItem item)
        {
            byte[] head = ReadAt(item.Header, 30);
            var part = new Portion(file, item.Header + 30 + BitConverter.ToUInt16(head, 26) + BitConverter.ToUInt16(head, 28), item.Packed);
            if (item.Method == 0) return part;
            if (item.Method != 8) throw new BuildException("Unknown compression in this file: " + item.Name);
            return new DeflateStream(part, CompressionMode.Decompress);
        }

        public static byte[] Unpack(ZipItem item, byte[] raw)
        {
            byte[] data = raw;
            if (item.Method == 8)
            {
                data = new byte[item.Size];
                using (var z = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress))
                    for (int n, done = 0; done < data.Length; done += n)
                        if ((n = z.Read(data, done, data.Length - done)) <= 0) throw new BuildException("This file is damaged: " + item.Name);
            }
            else if (item.Method != 0) throw new BuildException("Unknown compression in this file: " + item.Name);
            if (Crc32.Of(data) != item.Crc) throw new BuildException("This file is damaged: " + item.Name);
            return data;
        }

        public byte[] Read(string name)
        {
            ZipItem item = Find(name);
            if (item == null) throw new BuildException("Missing in this file: " + name);
            return Unpack(item, Raw(item));
        }

        /// <summary>The same file without some entries. Everything else is kept byte for byte, at the same place modulo 4.</summary>
        public Stream Without(ICollection<string> names)
        {
            var order = new List<ZipItem>(Items);
            order.Sort((a, b) => a.Header.CompareTo(b.Header));
            var all = new Joined(); var places = new Dictionary<ZipItem, long>();
            for (int i = 0; i < order.Count; i++)
            {
                ZipItem item = order[i];
                if (names.Contains(item.Name)) continue;
                all.Add(new MemoryStream(new byte[(item.Header - all.Length) % 4 + 4 & 3]));
                places[item] = all.Length;
                all.Add(new Portion(file, item.Header, (i + 1 < order.Count ? order[i + 1].Header : listStart) - item.Header));
            }
            long start = all.Length; int count = 0;
            var m = new MemoryStream();
            for (int i = 0, q = 0; i < Items.Count; i++)
            {
                int size = 46 + BitConverter.ToUInt16(list, q + 28) + BitConverter.ToUInt16(list, q + 30) + BitConverter.ToUInt16(list, q + 32);
                long place;
                if (places.TryGetValue(Items[i], out place))
                {
                    m.Write(list, q, 42); m.Write(BitConverter.GetBytes((uint)place), 0, 4); m.Write(list, q + 46, size - 46);
                    count++;
                }
                q += size;
            }
            long length = m.Length;
            m.Write(end, 0, 8); m.Write(BitConverter.GetBytes((ushort)count), 0, 2); m.Write(BitConverter.GetBytes((ushort)count), 0, 2);
            m.Write(BitConverter.GetBytes((uint)length), 0, 4); m.Write(BitConverter.GetBytes((uint)start), 0, 4); m.Write(end, 20, end.Length - 20);
            all.Add(m);
            return all;
        }

        public void Dispose() { file.Dispose(); }
    }

    /// <summary>Several streams, one after the other.</summary>
    class Joined : Stream
    {
        readonly List<Stream> parts = new List<Stream>(); readonly List<long> starts = new List<long>();
        long length, place; int now;
        public void Add(Stream s) { if (s.Length == 0) return; parts.Add(s); starts.Add(length); length += s.Length; }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position { get { return place; } set { place = value; now = 0; } }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (place >= length || count <= 0) return 0;
            while (place >= starts[now] + parts[now].Length) now++;
            Stream s = parts[now];
            s.Position = place - starts[now];
            int n = s.Read(buffer, offset, count);
            place += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) { return Position = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? place + offset : length + offset; }
        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }

    /// <summary>A part of a larger file, seen as a file.</summary>
    class Portion : Stream
    {
        readonly Stream file; readonly long start, length; long place;
        public Portion(Stream file, long start, long length) { this.file = file; this.start = start; this.length = length; }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return length; } }
        public override long Position { get { return place; } set { place = value; } }
        public override int Read(byte[] buffer, int offset, int count)
        {
            count = (int)Math.Min(count, length - place);
            if (count <= 0) return 0;
            file.Position = start + place;
            int n = file.Read(buffer, offset, count);
            place += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            return place = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? place + offset : length + offset;
        }
        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        protected override void Dispose(bool disposing) { if (disposing) file.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>What the player chose: an .apk, an .obb, or an .xapk, which is a ZIP file with both inside.</summary>
    static class Chosen
    {
        static FileStream Open(string path)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16); }
            catch (FileNotFoundException) { throw new BuildException("File not found: " + path); }
            catch (DirectoryNotFoundException) { throw new BuildException("File not found: " + path); }
        }

        static ZipSource OpenZip(string path)
        {
            FileStream f = Open(path);
            try { return new ZipSource(f); } catch (Exception) { f.Dispose(); throw; }
        }

        static ZipItem Inside(ZipSource zip, string ending)
        {
            ZipItem best = null;
            if (!zip.Has("AndroidManifest.xml"))
                foreach (ZipItem i in zip.Items)
                    if (i.Name.EndsWith(ending, StringComparison.OrdinalIgnoreCase) && (best == null || i.Size > best.Size)) best = i;
            return best;
        }

        public static ZipSource Apk(string path)
        {
            ZipSource zip = OpenZip(path);
            try
            {
                ZipItem inner = Inside(zip, ".apk");
                if (inner == null) return zip;
                byte[] data = ZipSource.Unpack(inner, zip.Raw(inner));
                zip.Dispose();
                return new ZipSource(new MemoryStream(data, false));
            }
            catch (Exception) { zip.Dispose(); throw; }
        }

        public static ZipSource Ipa(string path) { return OpenZip(path); }

        /// <summary>The game data, its original file name, its size, and its CRC when it comes from an .xapk.</summary>
        public static Stream Obb(string path, out string name, out long size, out uint? crc)
        {
            name = Path.GetFileName(path); crc = null;
            ZipSource zip = null;
            try { zip = OpenZip(path); } catch (BuildException) { if (!File.Exists(path)) throw; }
            ZipItem inner = zip == null ? null : Inside(zip, ".obb");
            if (inner == null)
            {
                if (zip != null) zip.Dispose();
                FileStream f = Open(path);
                size = f.Length;
                return f;
            }
            name = inner.Name.Substring(inner.Name.LastIndexOf('/') + 1); size = inner.Size; crc = inner.Crc;
            try { return zip.Flow(inner); } catch (Exception) { zip.Dispose(); throw; }
        }

        public static bool HasObb(string path)
        {
            try { using (ZipSource zip = OpenZip(path)) return Inside(zip, ".obb") != null; }
            catch (BuildException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    static class Crc32
    {
        static readonly uint[] Table = Make();
        static uint[] Make()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; }
            return t;
        }
        public static uint Add(uint crc, byte[] data, int count)
        {
            crc = ~crc;
            for (int i = 0; i < count; i++) crc = Table[(crc ^ data[i]) & 255] ^ (crc >> 8);
            return ~crc;
        }
        public static uint Of(byte[] data) { return Add(0, data, data.Length); }
    }

    /// <summary>Writes the new APK. Stored files start on a multiple of 4, as Android wants.</summary>
    class ApkTarget : IDisposable
    {
        const ushort Date = (2016 - 1980) << 9 | 10 << 5 | 18;
        readonly FileStream file;
        readonly MemoryStream list = new MemoryStream();
        int count;
        public ApkTarget(string path) { file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20); }

        static byte[] Head(ushort method, uint crc, long packed, long size, int name, int extra)
        {
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write(0x04034b50u); w.Write((ushort)20); w.Write((ushort)0); w.Write(method); w.Write((ushort)0); w.Write(Date);
            w.Write(crc); w.Write((uint)packed); w.Write((uint)size); w.Write((ushort)name); w.Write((ushort)extra);
            return m.ToArray();
        }

        long Begin(string name, ushort method, uint crc, long packed, long size)
        {
            byte[] n = Encoding.UTF8.GetBytes(name), extra = new byte[0];
            long place = file.Position;
            if (method == 0)
            {
                int pad = (int)((4 - (place + 30 + n.Length + 6) % 4) % 4);
                extra = new byte[6 + pad];
                extra[0] = 0x35; extra[1] = 0xD9; extra[2] = (byte)(2 + pad); extra[4] = 4;
            }
            byte[] head = Head(method, crc, packed, size, n.Length, extra.Length);
            file.Write(head, 0, head.Length); file.Write(n, 0, n.Length); file.Write(extra, 0, extra.Length);
            return place;
        }

        void End(string name, ushort method, uint crc, long packed, long size, long place)
        {
            byte[] n = Encoding.UTF8.GetBytes(name); var w = new BinaryWriter(list);
            w.Write(0x02014b50u); w.Write((ushort)20); w.Write((ushort)20); w.Write((ushort)0); w.Write(method); w.Write((ushort)0); w.Write(Date);
            w.Write(crc); w.Write((uint)packed); w.Write((uint)size); w.Write((ushort)n.Length);
            w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write((uint)place); w.Write(n);
            count++;
        }

        public void Copy(string name, ushort method, uint crc, long size, byte[] raw)
        {
            long place = Begin(name, method, crc, raw.Length, size);
            file.Write(raw, 0, raw.Length);
            End(name, method, crc, raw.Length, size, place);
        }

        public void Add(string name, byte[] data)
        {
            var packed = new MemoryStream();
            using (var z = new DeflateStream(packed, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
            Copy(name, 8, Crc32.Of(data), data.Length, packed.ToArray());
        }

        /// <summary>A large file, stored as is. Returns its SHA-256.</summary>
        public byte[] AddFile(string name, Stream source, long size, uint? expected, Action<long> step)
        {
            using (var sha = SHA256.Create())
            {
                long done = 0; uint crc = 0;
                long place = Begin(name, 0, 0, size, size);
                var block = new byte[1 << 20];
                for (int n; (n = source.Read(block, 0, block.Length)) > 0; done += n)
                {
                    file.Write(block, 0, n);
                    crc = Crc32.Add(crc, block, n);
                    sha.TransformBlock(block, 0, n, null, 0);
                    step(n);
                }
                sha.TransformFinalBlock(block, 0, 0);
                if (done != size || expected != null && expected != crc) throw new BuildException("The game data is damaged. Copy or download it again.");
                long end = file.Position;
                file.Position = place + 14;
                file.Write(BitConverter.GetBytes(crc), 0, 4);
                file.Position = end;
                End(name, 0, crc, size, size, place);
                return sha.Hash;
            }
        }

        public void Finish()
        {
            long place = file.Position;
            list.WriteTo(file);
            var w = new BinaryWriter(file);
            w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)count); w.Write((ushort)count);
            w.Write((uint)list.Length); w.Write((uint)place); w.Write((ushort)0);
            w.Flush(); file.Flush(true);
        }

        public void Dispose() { file.Dispose(); }
    }

    /// <summary>ASN.1 pieces for the certificate and the signature block.</summary>
    static class Der
    {
        public static byte[] Join(params byte[][] parts)
        {
            var m = new MemoryStream();
            foreach (byte[] p in parts) m.Write(p, 0, p.Length);
            return m.ToArray();
        }
        public static byte[] Tag(byte tag, params byte[][] parts)
        {
            byte[] body = Join(parts), size;
            if (body.Length < 128) size = new[] { (byte)body.Length };
            else if (body.Length < 256) size = new byte[] { 0x81, (byte)body.Length };
            else if (body.Length < 65536) size = new byte[] { 0x82, (byte)(body.Length >> 8), (byte)body.Length };
            else size = new byte[] { 0x83, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length };
            return Join(new[] { tag }, size, body);
        }
        public static byte[] Seq(params byte[][] parts) { return Tag(0x30, parts); }
        /// <summary>A positive number, given with its most significant byte first.</summary>
        public static byte[] Number(byte[] big)
        {
            int i = 0;
            while (i < big.Length - 1 && big[i] == 0) i++;
            var n = new byte[big.Length - i + (big[i] > 127 ? 1 : 0)];
            Buffer.BlockCopy(big, i, n, n.Length - (big.Length - i), big.Length - i);
            return Tag(2, n);
        }
        static readonly byte[] Nothing = { 5, 0 };
        static byte[] Oid(params byte[] body) { return Tag(6, body); }
        public static readonly byte[] Sha256 = Seq(Oid(0x60, 0x86, 0x48, 1, 0x65, 3, 4, 2, 1), Nothing);
        public static readonly byte[] Rsa = Seq(Oid(0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 1, 1), Nothing);
        public static readonly byte[] Sha256Rsa = Seq(Oid(0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 1, 11), Nothing);
        public static readonly byte[] Data = Oid(0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 7, 1);
        public static readonly byte[] SignedData = Oid(0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 1, 7, 2);
        public static readonly byte[] CommonName = Oid(0x55, 4, 3);

        /// <summary>Splits a sequence into its elements, each one with its tag and size.</summary>
        public static List<byte[]> Split(byte[] whole)
        {
            int place = 0, end = Open(whole, ref place);
            var parts = new List<byte[]>();
            while (place < end)
            {
                int start = place;
                place = Open(whole, ref place);
                var part = new byte[place - start];
                Buffer.BlockCopy(whole, start, part, 0, part.Length);
                parts.Add(part);
            }
            return parts;
        }
        static int Open(byte[] d, ref int place)
        {
            int size = d[++place]; place++;
            if (size > 127) { int n = size & 127; size = 0; while (n-- > 0) size = size << 8 | d[place++]; }
            return place + size;
        }
        /// <summary>Content of an element, without its tag and size.</summary>
        public static byte[] Body(byte[] element)
        {
            int place = 0, end = Open(element, ref place);
            var body = new byte[end - place];
            Buffer.BlockCopy(element, place, body, 0, body.Length);
            return body;
        }
    }

    /// <summary>The key that signs the APK: made once on this PC, or the player's own one.</summary>
    class SigningKey
    {
        byte[] certificate; Func<byte[], byte[]> sign;
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battlecast Builder");
        public static string DefaultPath { get { return Path.Combine(Folder, "signing-key.pem"); } }

        static byte[] Sign(byte[] data, byte[] modulus, byte[] exponent)
        {
            // RSA PKCS#1 v1.5 with SHA-256
            byte[] hash; using (var sha = SHA256.Create()) hash = sha.ComputeHash(data);
            byte[] info = Der.Seq(Der.Sha256, Der.Tag(4, hash)), block = new byte[modulus.Length];
            for (int i = 1; i < block.Length; i++) block[i] = 0xFF;
            block[1] = 1; block[block.Length - info.Length - 1] = 0;
            Buffer.BlockCopy(info, 0, block, block.Length - info.Length, info.Length);
            byte[] result = BigInteger.ModPow(Big(block), Big(exponent), Big(modulus)).ToByteArray(), fixedSize = new byte[modulus.Length];
            for (int i = 0; i < fixedSize.Length && i < result.Length; i++) fixedSize[fixedSize.Length - 1 - i] = result[i];
            return fixedSize;
        }
        static BigInteger Big(byte[] big)
        {
            var little = new byte[big.Length + 1];
            for (int i = 0; i < big.Length; i++) little[i] = big[big.Length - 1 - i];
            return new BigInteger(little);
        }

        /// <summary>The automatic key. Created the first time, then always the same: updates need it.</summary>
        public static SigningKey Automatic(string path)
        {
            if (!File.Exists(path))
            {
                RSAParameters k;
                using (var rsa = new RSACryptoServiceProvider(2048)) { rsa.PersistKeyInCsp = false; k = rsa.ExportParameters(true); }
                byte[] name = Der.Seq(Der.Tag(0x31, Der.Seq(Der.CommonName, Der.Tag(12, Encoding.UTF8.GetBytes("Battlecast local build")))));
                var serial = new byte[16]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(serial);
                serial[0] = (byte)(serial[0] & 0x7F | 1);
                byte[] publicKey = Der.Seq(Der.Rsa, Der.Tag(3, new byte[] { 0 }, Der.Seq(Der.Number(k.Modulus), Der.Number(k.Exponent))));
                byte[] body = Der.Seq(Der.Tag(0xA0, Der.Number(new byte[] { 2 })), Der.Number(serial), Der.Sha256Rsa, name,
                    Der.Seq(Der.Tag(23, Encoding.ASCII.GetBytes("200101000000Z")), Der.Tag(24, Encoding.ASCII.GetBytes("21191231000000Z"))), name, publicKey);
                byte[] cert = Der.Seq(body, Der.Sha256Rsa, Der.Tag(3, new byte[] { 0 }, Sign(body, k.Modulus, k.D)));
                byte[] key = Der.Seq(Der.Number(new byte[] { 0 }), Der.Number(k.Modulus), Der.Number(k.Exponent), Der.Number(k.D), Der.Number(k.P),
                    Der.Number(k.Q), Der.Number(k.DP), Der.Number(k.DQ), Der.Number(k.InverseQ));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                File.WriteAllText(path + ".new", Pem("RSA PRIVATE KEY", key) + Pem("CERTIFICATE", cert));
                File.Move(path + ".new", path);
            }
            return FromPem(path);
        }

        static string Pem(string kind, byte[] data)
        {
            var t = new StringBuilder("-----BEGIN " + kind + "-----\n"); string b = Convert.ToBase64String(data);
            for (int i = 0; i < b.Length; i += 64) t.Append(b, i, Math.Min(64, b.Length - i)).Append('\n');
            return t.Append("-----END " + kind + "-----\n").ToString();
        }

        static byte[] PemPart(string text, string kind)
        {
            string a = "-----BEGIN " + kind + "-----"; int i = text.IndexOf(a), j = text.IndexOf("-----END " + kind + "-----");
            if (i < 0 || j < i) throw new BuildException("The signing key file is damaged.");
            return Convert.FromBase64String(text.Substring(i + a.Length, j - i - a.Length).Replace("\r", "").Replace("\n", ""));
        }

        static SigningKey FromPem(string path)
        {
            string text = File.ReadAllText(path);
            List<byte[]> k = Der.Split(PemPart(text, "RSA PRIVATE KEY"));
            byte[] modulus = Trim(Der.Body(k[1])), secret = Trim(Der.Body(k[3]));
            return new SigningKey { certificate = PemPart(text, "CERTIFICATE"), sign = d => Sign(d, modulus, secret) };
        }
        static byte[] Trim(byte[] n)
        {
            if (n.Length < 2 || n[0] != 0) return n;
            var t = new byte[n.Length - 1]; Buffer.BlockCopy(n, 1, t, 0, t.Length); return t;
        }

        public static SigningKey Load(string path, string password)
        {
            if (!File.Exists(path)) throw new BuildException("Signing key not found: " + path);
            if (path.EndsWith(".pem", StringComparison.OrdinalIgnoreCase)) return FromPem(path);
            byte[] data = File.ReadAllBytes(path);
            if (data.Length > 4 && data[0] == 0xFE && data[1] == 0xED) throw new BuildException("This key is in the old Java format (JKS). Convert it to .p12 first.");
            X509Certificate2 cert;
            try { cert = new X509Certificate2(data, password ?? "", X509KeyStorageFlags.Exportable); }
            catch (CryptographicException) { throw new BuildException("The signing key could not be opened: wrong password, or not a .p12 file."); }
            RSA rsa = cert.HasPrivateKey ? cert.GetRSAPrivateKey() : null;
            if (rsa == null) throw new BuildException("There is no RSA private key in this file.");
            return new SigningKey { certificate = cert.RawData, sign = d =>
            {
                byte[] result = rsa.SignData(d, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                GC.KeepAlive(cert);         // Windows forgets the key when the certificate is collected
                return result;
            } };
        }

        /// <summary>Content of META-INF/*.RSA: a PKCS#7 signature of the .SF file.</summary>
        public byte[] Block(byte[] signedFile)
        {
            List<byte[]> body = Der.Split(Der.Split(certificate)[0]);
            int i = body[0][0] == 0xA0 ? 1 : 0;             // the version is optional
            byte[] serial = body[i], issuer = body[i + 2], one = Der.Number(new byte[] { 1 });
            byte[] signer = Der.Seq(one, Der.Seq(issuer, serial), Der.Sha256, Der.Rsa, Der.Tag(4, sign(signedFile)));
            return Der.Seq(Der.SignedData, Der.Tag(0xA0, Der.Seq(one, Der.Tag(0x31, Der.Sha256), Der.Seq(Der.Data), Der.Tag(0xA0, certificate), Der.Tag(0x31, signer))));
        }
    }
}
