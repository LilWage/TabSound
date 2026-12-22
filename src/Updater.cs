// Updates PartySoundboard from its releases on GitHub. Nothing is installed without a click, only the program itself is
// replaced, and settings, room and sound stay as they are.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace PartySoundboard
{
    public class Release
    {
        public string Tag, Url, Sha256;
        public long Size;
        public Version Number;
        public bool Ready { get { return Url != null; } } // GitHub needs a few minutes to build the download
    }

    public static class Updater
    {
#if UPDATETEST
        // only in the program the checks build for themselves
        const string Latest = "http://localhost:47811/latest";
        static readonly string[] From = { "http://localhost:47811/download/" };
#else
        // the project's number stays the same when it gets another name
        const string Latest = "https://api.github.com/repositories/1503133763/releases/latest";
        static readonly string[] From = { "https://github.com/LilWage/PartySoundboard/releases/download/", "https://github.com/LilWage/TabSound/releases/download/" };
#endif
        const int MaxSize = 20 * 1024 * 1024;

        /// This version, e.g. "v1.2". build.bat takes it from the release's tag.
        public static string Current
        {
            get
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("version.txt"))
                {
                    if (s == null) return "v0.0";
                    using (var r = new StreamReader(s)) return r.ReadToEnd().Trim();
                }
            }
        }

        /// "v1.2" and "1.2.0" are the same number; null if it isn't one.
        public static Version Number(string tag)
        {
            if (tag == null) return null;
            string[] p = tag.Trim().TrimStart('v', 'V').Split('.');
            if (p.Length > 4) return null;
            var n = new int[4];
            for (int i = 0; i < p.Length; i++)
                if (p[i].Length == 0 || p[i].Length > 6 || !p[i].All(c => c >= '0' && c <= '9') || !int.TryParse(p[i], out n[i])) return null;
            return new Version(n[0], n[1], n[2], n[3]);
        }

        public static bool IsNewer(Release r)
        {
            var mine = Number(Current);
            return r != null && r.Number != null && mine != null && r.Number > mine;
        }

        /// What GitHub says about the latest release; null if it makes no sense.
        public static Release Parse(string json)
        {
            try
            {
                var m = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                var r = new Release { Tag = m["tag_name"] as string };
                r.Number = Number(r.Tag);
                if (r.Number == null) return null;
                foreach (var x in (object[])m["assets"])
                {
                    var a = (Dictionary<string, object>)x;
                    string url = a["browser_download_url"] as string, digest = a.ContainsKey("digest") ? a["digest"] as string : null;
                    string name = a["name"] as string;
                    // TabSound.zip is the same program, for versions before v2
                    if ((name != "PartySoundboard.zip" && (name != "TabSound.zip" || r.Url != null)) || url == null || !From.Any(f => url.StartsWith(f, StringComparison.Ordinal))) continue;
                    if (digest == null || !digest.StartsWith("sha256:") || digest.Length != 71) continue;
                    r.Url = url;
                    r.Sha256 = digest.Substring(7).ToLowerInvariant();
                    r.Size = Convert.ToInt64(a["size"]);
                }
                return r;
            }
            catch (Exception) { return null; }
        }

        public static Release Check()
        {
            var r = Parse(Encoding.UTF8.GetString(Get(Latest, 2 * 1024 * 1024)));
            if (r == null) throw new InvalidDataException("GitHub's answer made no sense.");
            return r;
        }

        /// The new program, checked against the checksum GitHub made of the download.
        public static byte[] Download(Release r)
        {
            if (!r.Ready || r.Size <= 0 || r.Size > MaxSize) throw new InvalidDataException("There is no download yet.");
            return Unpack(Get(r.Url, MaxSize), r.Size, r.Sha256);
        }

        public static byte[] Unpack(byte[] zip, long size, string sha256)
        {
            using (var sha = SHA256.Create())
                if (zip.Length != size || Room.Hex(sha.ComputeHash(zip)) != sha256) throw new InvalidDataException("The download was damaged. Try again.");
            using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                var e = z.Entries.Where(x => x.FullName.Replace('\\', '/') == "PartySoundboard/PartySoundboard.exe" || x.FullName.Replace('\\', '/') == "TabSound/TabSound.exe").ToArray();
                if (e.Length != 1 || e[0].Length > MaxSize) throw new InvalidDataException("The download has no program in it.");
                using (var s = e[0].Open())
                {
                    byte[] exe = ReadAll(s, MaxSize);
                    if (exe.Length < 1024 || exe[0] != 'M' || exe[1] != 'Z') throw new InvalidDataException("The download has no program in it.");
                    return exe;
                }
            }
        }

        static string Old(string exe) { return Path.Combine(Path.GetDirectoryName(exe), Path.GetFileNameWithoutExtension(exe) + ".old.exe"); }

        /// Puts the new program in place of the running one. Windows lets a running program be renamed, not
        /// overwritten. If anything goes wrong, the old one is back where it was.
        public static void Install(byte[] program, string exe)
        {
            string fresh = exe + ".new", old = Old(exe);
            using (var f = new FileStream(fresh, FileMode.Create, FileAccess.Write))
            {
                f.Write(program, 0, program.Length);
                f.Flush(true); // really on the disk, even if the PC goes off right after this
            }
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(fresh, exe); }
                catch { File.Move(old, exe); throw; }
            }
            catch
            {
                try { File.Delete(fresh); } catch { }
                throw;
            }
        }

        /// The new version waits for this one to end; see Program.Main.
        public static void Restart(string exe, string args)
        {
            Process.Start(new ProcessStartInfo(exe, ("--after " + Process.GetCurrentProcess().Id + " " + args).Trim()) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
        }

        /// Nothing is installed without a click on a button that names that version.
        public static bool Agreed(string onButton, Release r) { return onButton == Offer(r); }
        public static string Offer(Release r) { return "Update to " + r.Tag; }

        /// Removes what the last update left behind. Only once the new version works: until then the old one can still be opened.
        public static void CleanUp(string exe)
        {
            try { File.Delete(Old(exe)); } catch { }
            try { File.Delete(exe + ".new"); } catch { }
            if (!string.Equals(Path.GetFileName(exe), NewName, StringComparison.OrdinalIgnoreCase)) return;
            try { File.Delete(Path.Combine(Path.GetDirectoryName(exe), "TabSound.old.exe")); } catch { }
        }

        const string NewName = "PartySoundboard.exe";

        /// An update from TabSound is still called TabSound.exe: goes on as PartySoundboard.exe. The old file stays, so
        /// shortcuts to it keep working, and only opens the new one. True if that one runs now.
        public static bool TakeNewName(string exe, string[] args)
        {
            if (!string.Equals(Path.GetFileName(exe), "TabSound.exe", StringComparison.OrdinalIgnoreCase) || args.Contains("--screenshot")) return false;
            string fresh = Path.Combine(Path.GetDirectoryName(exe), NewName);
            try
            {
                bool first = !File.Exists(fresh);
                if (first)
                {
                    File.Copy(exe, fresh + ".new", true);
                    File.Move(fresh + ".new", fresh);
                }
                Restart(fresh, (args.Contains("--local") ? "--local" : "") + (first ? "" : " --quiet"));
                return true;
            }
            catch { return false; } // then under the old name
        }

        static byte[] Get(string url, int max)
        {
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "PartySoundboard";
            q.Timeout = 15000;
            q.ReadWriteTimeout = 30000;
            using (var a = (HttpWebResponse)q.GetResponse())
            {
                // GitHub forwards downloads to its file server: never to an unencrypted one
                if (a.ResponseUri.Scheme != new Uri(url).Scheme) throw new InvalidDataException("The download isn't encrypted.");
                using (var s = a.GetResponseStream()) return ReadAll(s, max);
            }
        }

        static byte[] ReadAll(Stream s, int max)
        {
            var m = new MemoryStream();
            var b = new byte[65536];
            int n;
            while ((n = s.Read(b, 0, b.Length)) > 0)
            {
                m.Write(b, 0, n);
                if (m.Length > max) throw new InvalidDataException("The download is too large.");
            }
            return m.ToArray();
        }
    }
}
