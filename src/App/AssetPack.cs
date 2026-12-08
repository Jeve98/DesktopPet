using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DesktopPet
{
    /// <summary>
    /// 그림·설정을 한 묶음으로 담는 에셋 팩. 안에서는 평범한 ZIP 구조
    ///   &lt;동작&gt;/0001.png, &lt;동작&gt;/anim.json, settings.json, lines.json
    /// 이고, 이 ZIP 전체를 암호화해서 배포용 exe 뒤에 붙인다.
    /// </summary>
    internal sealed class AssetPack
    {
        // 동작별 프레임 (파일이름, png 바이트). 이름순으로 이미 정렬돼 있다.
        public readonly Dictionary<string, List<KeyValuePair<string, byte[]>>> Motions =
            new Dictionary<string, List<KeyValuePair<string, byte[]>>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, byte[]> AnimJson = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> MotionLines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // 동작별 lines.txt
        public string SettingsJson;
        public string LinesJson;

        static readonly byte[] Magic = Encoding.ASCII.GetBytes("DPETPK01"); // 8바이트

        public bool HasMotion(string motion)
        {
            List<KeyValuePair<string, byte[]>> l;
            return Motions.TryGetValue(motion, out l) && l.Count > 0;
        }

        public int MotionCount { get { return Motions.Count; } }

        // ---------- ZIP 만들기 (폴더 → 평문 ZIP 바이트) ----------

        public static byte[] BuildZipFromFolder(string folder)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZipArchive zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    // 모든 애니메이션 폴더(예약 13개 + 사용자가 새로 추가한 폴더)를 담는다. ai 폴더(키·이력)는 제외.
                    foreach (string dir in Directory.GetDirectories(folder))
                    {
                        string motion = Path.GetFileName(dir);
                        if (string.Equals(motion, "ai", StringComparison.OrdinalIgnoreCase)) continue;
                        List<string> pngs = new List<string>(Directory.GetFiles(dir, "*.png"));
                        pngs.Sort(SpriteSet.NaturalCompare);
                        foreach (string f in pngs) AddFile(zip, motion + "/" + Path.GetFileName(f), f);
                        string anim = Path.Combine(dir, "anim.json");
                        if (File.Exists(anim)) AddFile(zip, motion + "/anim.json", anim);
                        string ltxt = Path.Combine(dir, "lines.txt");
                        if (File.Exists(ltxt)) AddFile(zip, motion + "/lines.txt", ltxt);
                    }
                    foreach (string name in new[] { "settings.json", "lines.json" })
                    {
                        string p = Path.Combine(folder, name);
                        if (File.Exists(p)) AddFile(zip, name, p);
                    }
                }
                return ms.ToArray();
            }
        }

        static void AddFile(ZipArchive zip, string entryName, string path)
        {
            ZipArchiveEntry e = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (Stream dst = e.Open())
            using (FileStream src = File.OpenRead(path))
                src.CopyTo(dst);
        }

        /// <summary>폴더에 그림이 하나라도 있으면 true (빈 폴더만 있으면 내보낼 게 없음).</summary>
        public static int CountPngs(string folder)
        {
            int n = 0;
            if (!Directory.Exists(folder)) return 0;
            foreach (string dir in Directory.GetDirectories(folder))
            {
                if (string.Equals(Path.GetFileName(dir), "ai", StringComparison.OrdinalIgnoreCase)) continue;
                n += Directory.GetFiles(dir, "*.png").Length;
            }
            return n;
        }

        // ---------- ZIP 읽기 (평문 ZIP 바이트 → AssetPack) ----------

        public static AssetPack FromZipBytes(byte[] zipBytes)
        {
            AssetPack pack = new AssetPack();
            using (MemoryStream ms = new MemoryStream(zipBytes, false))
            using (ZipArchive zip = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    if (name.EndsWith("/")) continue;
                    byte[] bytes = ReadAll(e);
                    if (name == "settings.json") { pack.SettingsJson = Utf8(bytes); continue; }
                    if (name == "lines.json") { pack.LinesJson = Utf8(bytes); continue; }
                    int slash = name.IndexOf('/');
                    if (slash <= 0) continue;
                    string motion = name.Substring(0, slash);
                    string file = name.Substring(slash + 1);
                    if (file.Equals("anim.json", StringComparison.OrdinalIgnoreCase)) { pack.AnimJson[motion] = bytes; continue; }
                    if (file.Equals("lines.txt", StringComparison.OrdinalIgnoreCase)) { pack.MotionLines[motion] = Utf8(bytes); continue; }
                    if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    List<KeyValuePair<string, byte[]>> list;
                    if (!pack.Motions.TryGetValue(motion, out list)) { list = new List<KeyValuePair<string, byte[]>>(); pack.Motions[motion] = list; }
                    list.Add(new KeyValuePair<string, byte[]>(file, bytes));
                }
            }
            foreach (List<KeyValuePair<string, byte[]>> list in pack.Motions.Values)
                list.Sort(delegate(KeyValuePair<string, byte[]> a, KeyValuePair<string, byte[]> b) { return SpriteSet.NaturalCompare(a.Key, b.Key); });
            return pack;
        }

        static byte[] ReadAll(ZipArchiveEntry e)
        {
            using (Stream s = e.Open())
            using (MemoryStream ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        static string Utf8(byte[] b)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return new UTF8Encoding(false).GetString(b, 3, b.Length - 3);
            return new UTF8Encoding(false).GetString(b);
        }

        // ---------- exe 뒤에 붙은 팩 ----------
        // 배치: [ ...원본 exe... ][ 암호화된 팩 blob ][ Magic 8 ][ blob 길이 Int64 8 ]

        /// <summary>exe 파일 끝에 암호화 팩이 붙어 있으면 읽어서 복호화한다. 없으면 null.</summary>
        public static AssetPack LoadFromExe(string exePath)
        {
            try
            {
                byte[] blob = ReadAppendedBlob(exePath);
                if (blob == null) return null;
                byte[] zip = Crypto.Decrypt(blob);
                return FromZipBytes(zip);
            }
            catch (Exception ex)
            {
                Log.Error("내장 팩 읽기", ex);
                return null;
            }
        }

        static byte[] ReadAppendedBlob(string exePath)
        {
            using (FileStream fs = File.OpenRead(exePath))
            {
                long len = fs.Length;
                if (len < 16) return null;
                fs.Seek(len - 16, SeekOrigin.Begin);
                byte[] footer = new byte[16];
                ReadExact(fs, footer, 16);
                for (int i = 0; i < 8; i++) if (footer[i] != Magic[i]) return null;
                long blobLen = BitConverter.ToInt64(footer, 8);
                if (blobLen <= 0 || blobLen > len - 16) return null;
                fs.Seek(len - 16 - blobLen, SeekOrigin.Begin);
                byte[] blob = new byte[blobLen];
                ReadExact(fs, blob, (int)blobLen);
                return blob;
            }
        }

        static void ReadExact(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) throw new EndOfStreamException();
                off += n;
            }
        }

        /// <summary>
        /// 현재 exe(baseExe)에서 기존에 붙은 팩을 떼어낸 '순수 exe' 바이트를 돌려준다.
        /// 다시 내보낼 때 팩이 겹겹이 쌓이지 않도록.
        /// </summary>
        public static byte[] ReadBaseExeBytes(string exePath)
        {
            byte[] all = File.ReadAllBytes(exePath);
            long len = all.Length;
            if (len >= 16)
            {
                bool magic = true;
                for (int i = 0; i < 8; i++) if (all[len - 16 + i] != Magic[i]) { magic = false; break; }
                if (magic)
                {
                    long blobLen = BitConverter.ToInt64(all, (int)(len - 8));
                    long baseLen = len - 16 - blobLen;
                    if (blobLen > 0 && baseLen > 0 && baseLen < len)
                    {
                        byte[] baseBytes = new byte[baseLen];
                        Array.Copy(all, 0, baseBytes, 0, baseLen);
                        return baseBytes;
                    }
                }
            }
            return all;
        }

        /// <summary>배포용 exe 를 만든다: 순수 exe + 암호화 팩 + 푸터.</summary>
        public static void ExportExe(string currentExe, string outPath, string assetFolder)
        {
            byte[] baseBytes = ReadBaseExeBytes(currentExe);
            byte[] zip = BuildZipFromFolder(assetFolder);
            byte[] blob = Crypto.Encrypt(zip);
            string tmp = outPath + ".tmp";
            using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                fs.Write(baseBytes, 0, baseBytes.Length);
                fs.Write(blob, 0, blob.Length);
                fs.Write(Magic, 0, Magic.Length);
                fs.Write(BitConverter.GetBytes((long)blob.Length), 0, 8);
            }
            if (File.Exists(outPath)) File.Delete(outPath);
            File.Move(tmp, outPath);
        }
    }
}
