using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BattlecastBuilder
{
    class BuildRequest
    {
        public string Apk, Obb, Output, KeyFile, KeyPassword;
        /// <summary>The player's own iPad version, optional: the real Kaos and sharper characters.</summary>
        public string Ipa;
        /// <summary>null: the server goes inside the game. Otherwise the address of a PC that runs server.py.</summary>
        public string Server;
        /// <summary>Repair the relief that the original game never showed. false: graphics as they were in 2016.</summary>
        public bool Relief = true;
    }

    class Builder
    {
        const string Dll = "assets/bin/Data/Managed/Assembly-CSharp.dll", Manifest = "AndroidManifest.xml";
        const string DllBefore = "@@DLL0@@", DllAfter = "@@DLL1@@", ManifestAfter = "@@MAN1@@";
        const string GameData = "assets/battlecast/game.obb";
        const string OldUrl = "https://orca-gate.prod.beachheadstudio.com", PhoneUrl = "http://127.0.0.1:8000";
        static readonly string[] ServerFiles = { "stdlib.zip", "cacert.pem", "phone_main.py", "server.py", "battlecast-definitions.txt", "localization.json" };

        /// <summary>Progress from 0 to 1, and what is happening.</summary>
        public Action<double, string> Progress = delegate { };
        public volatile bool Cancelled;
        long done, total = 1;
        string stage = "";

        void Step(long bytes)
        {
            if (Cancelled) throw new OperationCanceledException();
            done += bytes;
            Progress(Math.Min(0.99, (double)done / total), stage);
        }
        void Stage(string text) { stage = text; Step(0); }

        static ZipSource Payload() { return new ZipSource(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")); }
        static byte[] Sha(byte[] data) { using (var sha = SHA256.Create()) return sha.ComputeHash(data); }
        static string Hex(byte[] data) { return BitConverter.ToString(Sha(data)).Replace("-", "").ToLowerInvariant(); }

        // --- Checks, also used by the window as soon as a file is chosen ---------------------------

        /// <summary>null when this is the original game, otherwise what is wrong.</summary>
        public static string CheckApk(string path)
        {
            try
            {
                using (var zip = Chosen.Apk(path))
                {
                    if (!zip.Has(Dll)) return "This is not Skylanders Battlecast.";
                    if (Hex(zip.Read(Dll)) == DllBefore && !zip.Has("classes2.dex")) return null;
                    return zip.Has("assets/battlecast/server.py") || zip.Has("classes2.dex")
                        ? "This APK is already modified. Choose the original one."
                        : "Not the original 1.4.1187 version (another version, or already modified).";
                }
            }
            catch (BuildException e) { return e.Message; }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
        }

        public static string CheckObb(string path)
        {
            try
            {
                string name; long size; uint? crc;
                using (Stream data = Chosen.Obb(path, out name, out size, out crc))
                {
                    if (size < 50L << 20) return "This is not the game's data file.";
                    if (data.CanSeek && !new ZipSource(data).Items.Exists(i => i.Name.StartsWith("assets/", StringComparison.Ordinal))) return "This is not the game's data file.";
                    Match m = Regex.Match(name, @"^main\.(\d+)\.");
                    return m.Success && m.Groups[1].Value != "1187" ? "This data file is for version " + m.Groups[1].Value + ". Version 1187 is needed." : null;
                }
            }
            catch (BuildException) { return "This is not the game's data file, or it is incomplete."; }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
        }

        const string AppleData = "/Data/Raw/AssetBundles/", AndroidData = "assets/AssetBundles/", Common = "shared_assets.sab", People = "battlemode/characters/", Scenes = "scenes/";

        /// <summary>The path of a graphics file of the iPad version, such as "scenes/air.shq". null for anything else.</summary>
        static string ApplePath(ZipItem item)
        {
            int at = item.Name.IndexOf(AppleData, StringComparison.Ordinal);
            if (at < 0 || item.IsFolder || item.Name.EndsWith(".manifest", StringComparison.Ordinal) || item.Name.EndsWith(".json", StringComparison.Ordinal)) return null;
            string path = item.Name.Substring(at + AppleData.Length);
            return path == "AssetBundles" ? null : path;        // the list itself: Android has the same one
        }

        public static string CheckIpa(string path)
        {
            try
            {
                using (var zip = Chosen.Ipa(path))
                {
                    ZipItem info = zip.Items.Find(i => Regex.IsMatch(i.Name, @"^Payload/[^/]+\.app/Info\.plist$"));
                    if (info == null || !zip.Items.Exists(i => i.Name.EndsWith(AppleData + People + "kaos.shq", StringComparison.Ordinal))) return "This is not the iPad version of the game, or its models are not inside.";
                    return Encoding.ASCII.GetString(ZipSource.Unpack(info, zip.Raw(info))).Contains("1.4.3673") ? null : "Another version of the game. Version 1.4.3673 is needed.";
                }
            }
            catch (BuildException e) { return e.Message; }
            catch (IOException e) { return e.Message; }
            catch (UnauthorizedAccessException e) { return e.Message; }
        }

        /// <summary>What the iPad version gave, in one sentence. Empty when it was not used.</summary>
        public string Report = "";

        /// <summary>true when the relief of some characters could be repaired.</summary>
        public bool Relief;

        /// <summary>Name and content of the files for the start screen, which puts them where the game looks first.</summary>
        /// <param name="ipa">null without the iPad version: only the repaired file.</param>
        IEnumerable<KeyValuePair<string, byte[]>> BetterFiles(ZipSource ipa, ZipSource game, ICollection<string> replaced, bool repair)
        {
            var list = new StringBuilder();
            byte[] common = null; bool shown = false; ZipItem shared = game.Find(AndroidData + Common);
            // Without this repair the game is the same as in 2016: never a reason to stop.
            if (shared != null) try { common = Models.Repair(ZipSource.Unpack(shared, game.Raw(shared)), repair, out shown); }
                catch (OutOfMemoryException) { }
                catch (InvalidDataException) { }
                catch (ArgumentException) { }
                catch (IndexOutOfRangeException) { }
            Relief = common != null && shown;
            if (common != null)
            {
                Entry(list, common, Common);
                yield return new KeyValuePair<string, byte[]>("models/" + Common, common);
            }
            if (ipa != null) foreach (var f in AppleFiles(ipa, game, replaced, list)) yield return f;
            if (list.Length > 0) yield return new KeyValuePair<string, byte[]>("models.txt", Encoding.UTF8.GetBytes(list.ToString()));
        }

        /// <summary>One line of models.txt.</summary>
        static void Entry(StringBuilder list, byte[] data, string path)
        {
            list.Append(Crc32.Of(data).ToString("x8")).Append(' ').Append(data.Length).Append(' ').Append(path).Append('\n');
        }

        IEnumerable<KeyValuePair<string, byte[]>> AppleFiles(ZipSource ipa, ZipSource game, ICollection<string> replaced, StringBuilder list)
        {
            Func<string, byte[]> mine = path =>
            {
                ZipItem item = game.Find(AndroidData + path);
                return item == null ? null : ZipSource.Unpack(item, game.Raw(item));
            };
            var shaders = new Dictionary<string, List<Shading>>();
            foreach (string path in new[] { "battlemode/vfx.sab", "ar/objects" }) if (game.Has(AndroidData + path)) Models.Learn(shaders, mine(path));
            int before = list.Length, people = 0, scenes = 0, failed = 0; bool kaos = false;
            foreach (ZipItem item in ipa.Items)
            {
                string path = ApplePath(item);
                if (path == null || path == Common) continue;
                bool hq = path.EndsWith(".shq", StringComparison.Ordinal), scene = hq && path.StartsWith(Scenes, StringComparison.Ordinal);
                string android = hq ? path.Substring(0, path.Length - 4) + ".slq" : path;
                byte[] data = null, old = mine(android);
                long left = item.Size;
                Action<long> step = n => { n = Math.Min(n, left); left -= n; Step(n); };
                try
                {
                    int changed;
                    if (scene || hq && old == null)
                    {
                        // The iPad's scenes have more in them: real shadows, more objects. They are taken as a whole.
                        var known = new Dictionary<string, List<Shading>>();
                        if (old != null) Models.Learn(known, old);
                        foreach (var s in shaders)
                        {
                            List<Shading> first;
                            if (!known.TryGetValue(s.Key, out first)) known[s.Key] = first = new List<Shading>();
                            first.AddRange(s.Value);
                        }
                        data = Models.Whole(ZipSource.Unpack(item, ipa.Raw(item)), known, step);
                        android = path;
                    }
                    else if (old != null) data = Models.Sharper(old, ZipSource.Unpack(item, ipa.Raw(item)), path == "gui/atlases", step, out changed);
                }
                catch (BuildException) { throw; }
                catch (OperationCanceledException) { throw; }
                catch (OutOfMemoryException) { throw new BuildException("Not enough memory to convert the iPad version. Close other programs, then try again."); }
                catch (Exception e)
                {
                    // One character or one scene can stay as it is. The rest is linked: all of it, or nothing.
                    if (!hq) throw new BuildException("The iPad version could not be converted (" + path + ": " + e.Message + ").");
                    failed++;
                }
                Step(left);
                if (data == null) continue;
                if (scene) scenes++;
                else if (path == People + "kaos.shq") kaos = true;
                else if (hq) people++;
                Entry(list, data, android);
                // The Android file is not needed any more: for a scene, the one with less in it.
                replaced.Add(AndroidData + (hq ? path.Substring(0, path.Length - 4) + ".slq" : android));
                yield return new KeyValuePair<string, byte[]>("models/" + android, data);
            }
            if (list.Length == before) throw new BuildException("The iPad version could not be read.");
            Report = string.Format("From the iPad version: {0}, {1} characters, {2} scenes, and the menus, cards and effects in HD.{3}",
                kaos ? "the real Kaos" : "no Kaos", people, scenes, failed > 0 ? " " + failed + " kept as they are." : "");
        }

        /// <summary>Unity only accepts the data file whose end has the fingerprint written in this file of the APK.</summary>
        const string Settings = "assets/bin/Data/settings.xml";
        static string Fingerprint(Stream obb)
        {
            obb.Position = obb.Length - Math.Min(obb.Length, 0x10016);
            using (var md5 = MD5.Create()) return BitConverter.ToString(md5.ComputeHash(obb)).Replace("-", "").ToLowerInvariant();
        }

        // --- Changes -------------------------------------------------------------------------------

        /// <summary>Applies a BSDIFF patch. Its three parts are stored separately in the payload.</summary>
        static byte[] Patch(ZipSource payload, string name, byte[] old)
        {
            byte[] control = payload.Read(name + ".control"), diff = payload.Read(name + ".diff"), extra = payload.Read(name + ".extra");
            var result = new MemoryStream();
            int o = 0, d = 0, e = 0;
            for (int i = 0; i < control.Length; i += 24)
            {
                int add = (int)BitConverter.ToInt64(control, i), copy = (int)BitConverter.ToInt64(control, i + 8), skip = (int)BitConverter.ToInt64(control, i + 16);
                for (int k = 0; k < add; k++) result.WriteByte((byte)(diff[d + k] + (o + k >= 0 && o + k < old.Length ? old[o + k] : 0)));
                result.Write(extra, e, copy);
                d += add; e += copy; o += add + skip;
            }
            return result.ToArray();
        }

        /// <summary>The address is a .NET string: length byte, UTF-16 text, zero byte.</summary>
        static void SetServer(byte[] dll, string url)
        {
            Func<string, byte[]> entry = t => Der.Join(new[] { (byte)(t.Length * 2 + 1) }, Encoding.Unicode.GetBytes(t), new byte[] { 0 });
            byte[] old = entry(OldUrl), text = entry(url), blank = new byte[old.Length];
            int found = -1;
            for (int i = 0; i <= dll.Length - old.Length; i++)
            {
                int k = 0;
                while (k < old.Length && dll[i + k] == old[k]) k++;
                if (k < old.Length) continue;
                if (found >= 0) throw new BuildException("Unexpected game code.");
                found = i;
            }
            if (found < 0) throw new BuildException("Unexpected game code.");
            Buffer.BlockCopy(blank, 0, dll, found, blank.Length);
            Buffer.BlockCopy(text, 0, dll, found, text.Length);
        }

        // --- Build ---------------------------------------------------------------------------------

        public void Build(BuildRequest r)
        {
            string trouble = CheckApk(r.Apk);
            if (trouble != null) throw new BuildException(trouble);
            bool phone = r.Server == null;
            string obb = phone && !string.IsNullOrEmpty(r.Obb) ? r.Obb : null;
            if (obb != null && (trouble = CheckObb(obb)) != null) throw new BuildException(trouble);
            string ipa = obb != null && !string.IsNullOrEmpty(r.Ipa) ? r.Ipa : null, unpacked = null;
            if (ipa != null && (trouble = CheckIpa(ipa)) != null) throw new BuildException(trouble);
            string url = phone ? PhoneUrl : r.Server.Trim().TrimEnd(new[] { '/' });
            if (!Regex.IsMatch(url, @"^http://[A-Za-z0-9.\-]+(:\d+)?$") || url.Length > OldUrl.Length)
                throw new BuildException("The server address must look like http://192.168.1.20:8000");
            string output = Path.GetFullPath(r.Output), part = output + ".part";
            foreach (string used in new[] { r.Apk, obb, ipa })
                if (used != null && string.Equals(Path.GetFullPath(used), output, StringComparison.OrdinalIgnoreCase))
                    throw new BuildException("The new APK must not replace one of the original files. Choose another name.");
            string obbName; long obbSize = 0, apkSize = 0; uint? obbCrc;
            bool packed = false;        // compressed inside an .xapk: unpacked for a moment
            if (obb != null) using (Stream data = Chosen.Obb(obb, out obbName, out obbSize, out obbCrc)) packed = !data.CanSeek;
            using (ZipSource zip = Chosen.Apk(r.Apk)) foreach (ZipItem i in zip.Items) apkSize += i.Packed;
            long appleSize = 0;
            if (ipa != null) using (ZipSource zip = Chosen.Ipa(ipa)) foreach (ZipItem i in zip.Items) if (ApplePath(i) != null) appleSize += i.Size;
            long needed = apkSize + obbSize + (20L << 20) + (ipa != null ? appleSize * 2 + obbSize : packed ? obbSize : 0);
            try
            {
                long free = new DriveInfo(Path.GetPathRoot(output)).AvailableFreeSpace;
                if (free < needed) throw new BuildException(string.Format("Not enough free space there: {0} MB needed, {1} MB free.", needed >> 20, free >> 20));
            }
            catch (ArgumentException) { }       // network folder: no way to know
            Directory.CreateDirectory(Path.GetDirectoryName(output));

            Stage("Preparing the signing key");
            SigningKey key = string.IsNullOrEmpty(r.KeyFile) ? SigningKey.Automatic(SigningKey.DefaultPath) : SigningKey.Load(r.KeyFile, r.KeyPassword);
            try
            {
                using (var source = Chosen.Apk(r.Apk))
                using (var payload = Payload())
                using (var target = new ApkTarget(part))
                {
                    var digests = new List<KeyValuePair<string, byte[]>>();
                    total = obbSize + (20L << 20) + appleSize;
                    foreach (ZipItem i in source.Items) total += i.Size;

                    Stage("Changing the game code");
                    var changed = new Dictionary<string, byte[]>();
                    byte[] dll = Patch(payload, "dll", source.Read(Dll));
                    if (Hex(dll) != DllAfter) throw new BuildException("The change did not apply correctly. Download this program again.");
                    SetServer(dll, url);
                    changed[Dll] = dll;
                    if (phone)
                    {
                        byte[] manifest = Patch(payload, "manifest", source.Read(Manifest));
                        if (Hex(manifest) != ManifestAfter) throw new BuildException("This APK is modified. Choose the original one.");
                        changed[Manifest] = manifest;
                    }

                    Stage("Copying the game");
                    var processors = new SortedSet<string>();
                    foreach (ZipItem item in source.Items)
                    {
                        if (item.IsFolder || Regex.IsMatch(item.Name, @"^META-INF/(MANIFEST\.MF|[^/]+\.(SF|RSA|DSA|EC))$", RegexOptions.IgnoreCase)) continue;
                        Match cpu = Regex.Match(item.Name, @"^lib/([^/]+)/[^/]+\.so$");
                        if (cpu.Success) processors.Add(cpu.Groups[1].Value);
                        byte[] data;
                        if (ipa != null && item.Name == Settings) continue;         // written with the data file
                        if (changed.TryGetValue(item.Name, out data)) target.Add(item.Name, data);
                        else
                        {
                            byte[] raw = source.Raw(item);
                            data = ZipSource.Unpack(item, raw);
                            target.Copy(item.Name, item.Method, item.Crc, item.Size, raw);
                        }
                        digests.Add(new KeyValuePair<string, byte[]>(item.Name, Sha(data)));
                        Step(item.Size);
                    }

                    if (phone)
                    {
                        Stage("Adding the server");
                        var added = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("classes2.dex", "classes2.dex") };
                        foreach (string cpu in processors)
                            foreach (string engine in new[] { "libbattlecast_arm.so", "libbattlecast_x86.so" })
                                added.Add(new KeyValuePair<string, string>("lib/" + cpu + "/" + engine, engine));
                        foreach (string name in ServerFiles) added.Add(new KeyValuePair<string, string>("assets/battlecast/" + name, name));
                        foreach (var a in added)
                        {
                            ZipItem item = payload.Find(a.Value);
                            byte[] raw = payload.Raw(item);
                            digests.Add(new KeyValuePair<string, byte[]>(a.Key, Sha(ZipSource.Unpack(item, raw))));
                            target.Copy(a.Key, item.Method, item.Crc, item.Size, raw);
                            Step(item.Size / 2);
                        }
                    }
                    if (obb != null)
                    {
                        Stage("Reading the game data");
                        Stream data = Chosen.Obb(obb, out obbName, out obbSize, out obbCrc);
                        FileStream copy = null; uint crc = 0;
                        if (!data.CanSeek) copy = File.Create(unpacked = output + ".data.part");
                        if (copy != null || ipa != null && obbCrc != null)
                        {
                            var block = new byte[1 << 20]; long done = 0;
                            for (int n; (n = data.Read(block, 0, block.Length)) > 0; done += n)
                            {
                                if (copy != null) copy.Write(block, 0, n);
                                crc = Crc32.Add(crc, block, n);
                                Step(0);
                            }
                            if (done != obbSize || obbCrc != null && crc != obbCrc) throw new BuildException("The game data is damaged. Copy or download it again.");
                        }
                        if (copy != null) { data.Dispose(); data = copy; }
                        using (var game = new ZipSource(data))
                        {
                            var replaced = new HashSet<string>();
                            Stage(ipa != null ? "Converting the iPad version" : "Repairing the graphics");
                            using (ZipSource apple = ipa == null ? null : Chosen.Ipa(ipa))
                                foreach (var f in BetterFiles(apple, game, replaced, r.Relief))
                                {
                                    string name = "assets/battlecast/" + f.Key;
                                    target.Add(name, f.Value);
                                    digests.Add(new KeyValuePair<string, byte[]>(name, Sha(f.Value)));
                                }
                            Stage("Adding the game data");
                            string settings = ipa != null && source.Has(Settings) ? Encoding.UTF8.GetString(source.Read(Settings)) : "", key0 = Fingerprint(data);
                            if (ipa != null && settings.Contains(key0))
                            {
                                data = game.Without(replaced);
                                settings = settings.Replace(key0, Fingerprint(data));
                            }
                            data.Position = 0;
                            digests.Add(new KeyValuePair<string, byte[]>(GameData, target.AddFile(GameData, data, data.Length, ipa == null && copy == null ? obbCrc : null, Step)));
                            if (settings != "")
                            {
                                byte[] text = Encoding.UTF8.GetBytes(settings);
                                target.Add(Settings, text);
                                digests.Add(new KeyValuePair<string, byte[]>(Settings, Sha(text)));
                            }
                        }
                    }

                    Stage("Signing");
                    foreach (var f in SignatureFiles(digests, key)) target.Add(f.Key, f.Value);
                    Stage("Finishing");
                    target.Finish();
                }
                if (File.Exists(output)) File.Delete(output);
                File.Move(part, output);
            }
            finally
            {
                foreach (string left in new[] { part, unpacked })
                    if (left != null && File.Exists(left)) try { File.Delete(left); } catch (IOException) { }
            }
            Progress(1, "Done");
        }

        /// <summary>One "name: value" line of a signature file, wrapped at 70 bytes.</summary>
        static byte[] Line(string name, string value)
        {
            byte[] raw = Encoding.UTF8.GetBytes(name + ": " + value);
            var m = new MemoryStream();
            m.Write(raw, 0, Math.Min(70, raw.Length));
            for (int i = 70; i < raw.Length; i += 69) { m.Write(new byte[] { 13, 10, 32 }, 0, 3); m.Write(raw, i, Math.Min(69, raw.Length - i)); }
            m.Write(new byte[] { 13, 10 }, 0, 2);
            return m.ToArray();
        }

        static List<KeyValuePair<string, byte[]>> SignatureFiles(List<KeyValuePair<string, byte[]>> digests, SigningKey key)
        {
            byte[] end = { 13, 10 };
            var manifest = new MemoryStream(); var body = new MemoryStream();
            byte[] head = Encoding.ASCII.GetBytes("Manifest-Version: 1.0\r\nCreated-By: Battlecast patcher\r\n\r\n");
            manifest.Write(head, 0, head.Length);
            foreach (var d in digests)
            {
                byte[] part = Der.Join(Line("Name", d.Key), Line("SHA-256-Digest", Convert.ToBase64String(d.Value)), end);
                manifest.Write(part, 0, part.Length);
                byte[] line = Der.Join(Line("Name", d.Key), Line("SHA-256-Digest", Convert.ToBase64String(Sha(part))), end);
                body.Write(line, 0, line.Length);
            }
            byte[] sf = Der.Join(Encoding.ASCII.GetBytes("Signature-Version: 1.0\r\n"),
                Line("SHA-256-Digest-Manifest", Convert.ToBase64String(Sha(manifest.ToArray()))), end, body.ToArray());
            return new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("META-INF/MANIFEST.MF", manifest.ToArray()),
                new KeyValuePair<string, byte[]>("META-INF/BATTLECA.SF", sf),
                new KeyValuePair<string, byte[]>("META-INF/BATTLECA.RSA", key.Block(sf))
            };
        }
    }
}
