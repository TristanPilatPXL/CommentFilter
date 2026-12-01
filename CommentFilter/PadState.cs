using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CommentFilter
{
    internal static class PadState
    {
        static readonly object slot = new object();
        static readonly HashSet<string> uit = new HashSet<string>();
        static readonly Dictionary<string, int> bekend = new Dictionary<string, int>();

        static string? sleutel;

        public static event Action? BekendGewijzigd;
        public static event Action? VinkjesGewijzigd;

        public static bool ZorgVoorSolution()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var nieuw = HuidigeSleutel();
            lock (slot)
            {
                if (nieuw == sleutel)
                    return false;
                sleutel = nieuw;
                uit.Clear();
                bekend.Clear();
                foreach (var pad in Lees(nieuw))
                    uit.Add(pad);
            }
            BekendGewijzigd?.Invoke();
            VinkjesGewijzigd?.Invoke();
            return true;
        }

        static string? HuidigeSleutel()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution oplossing))
                return null;
            oplossing.GetSolutionInfo(out string map, out string bestand, out string _);
            var s = string.IsNullOrEmpty(bestand) ? map : bestand;
            return string.IsNullOrEmpty(s) ? null : s.TrimEnd('\\', '/').ToLowerInvariant();
        }

        static string Bestandspad(string s)
        {
            using (var sha = SHA1.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                var naam = BitConverter.ToString(hash).Replace("-", "").Substring(0, 16);
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommentFilter", naam + ".txt");
            }
        }

        static List<string> Lees(string? s)
        {
            var lijst = new List<string>();
            if (s == null)
                return lijst;
            try
            {
                var pad = Bestandspad(s);
                if (File.Exists(pad))
                    lijst.AddRange(File.ReadAllLines(pad).Skip(1).Where(x => x.Length > 0));
            }
            catch
            {
            }
            return lijst;
        }

        static void Bewaar()
        {
            string? s;
            string[] lijst;
            lock (slot)
            {
                s = sleutel;
                lijst = uit.OrderBy(x => x).ToArray();
            }
            if (s == null)
                return;
            try
            {
                var pad = Bestandspad(s);
                Directory.CreateDirectory(Path.GetDirectoryName(pad)!);
                File.WriteAllLines(pad, new[] { s }.Concat(lijst));
            }
            catch
            {
            }
        }

        public static bool IsUit(string pad)
        {
            lock (slot)
                return uit.Contains(pad);
        }

        public static bool IsBekend(string pad)
        {
            lock (slot)
                return bekend.ContainsKey(pad);
        }

        public static List<KeyValuePair<string, int>> Lijst()
        {
            lock (slot)
                return bekend.OrderBy(k => k.Key).ToList();
        }

        public static void ZetUit(string pad, bool verberg)
        {
            bool veranderd;
            lock (slot)
                veranderd = verberg ? uit.Add(pad) : uit.Remove(pad);
            if (veranderd)
            {
                Bewaar();
                VinkjesGewijzigd?.Invoke();
            }
        }

        public static void ToonAlles()
        {
            bool veranderd;
            lock (slot)
            {
                veranderd = uit.Count > 0;
                uit.Clear();
            }
            if (veranderd)
            {
                Bewaar();
                VinkjesGewijzigd?.Invoke();
            }
        }

        public static void VoegBekendToe(IEnumerable<string> paden)
        {
            bool nieuw = false;
            lock (slot)
            {
                foreach (var p in paden)
                {
                    if (!bekend.ContainsKey(p))
                    {
                        bekend[p] = 0;
                        nieuw = true;
                    }
                }
            }
            if (nieuw)
                BekendGewijzigd?.Invoke();
        }

        public static void ZetTelling(Dictionary<string, int> telling)
        {
            lock (slot)
            {
                bekend.Clear();
                foreach (var kv in telling)
                    bekend[kv.Key] = kv.Value;
            }
            BekendGewijzigd?.Invoke();
        }
    }

    internal static class PadCatalogus
    {
        const int MaxBestanden = 5000;

        static readonly string[] Negeer = { "bin", "obj", ".git", ".vs", "node_modules", "packages" };
        static readonly Regex Kop = new Regex(@"(?://!|<!--\s*!)\s*=+\s*([A-Z]+)-\d+:", RegexOptions.Compiled);

        public static Task ScanAsync(string map)
        {
            return Task.Run(() =>
            {
                try
                {
                    var telling = new Dictionary<string, int>();
                    foreach (var bestand in Bestanden(map).Take(MaxBestanden))
                    {
                        IEnumerable<string> regels;
                        try
                        {
                            regels = File.ReadAllLines(bestand);
                        }
                        catch
                        {
                            continue;
                        }

                        foreach (var regel in regels)
                        {
                            var m = Kop.Match(regel);
                            if (!m.Success)
                                continue;
                            var pad = m.Groups[1].Value;
                            telling.TryGetValue(pad, out int aantal);
                            telling[pad] = aantal + 1;
                        }
                    }
                    PadState.ZetTelling(telling);
                }
                catch
                {
                }
            });
        }

        static IEnumerable<string> Bestanden(string map)
        {
            var stapel = new Stack<string>();
            stapel.Push(map);
            while (stapel.Count > 0)
            {
                var d = stapel.Pop();

                string[] mappen;
                try
                {
                    mappen = Directory.GetDirectories(d);
                }
                catch
                {
                    continue;
                }
                foreach (var m in mappen)
                {
                    if (!Negeer.Contains(Path.GetFileName(m), StringComparer.OrdinalIgnoreCase))
                        stapel.Push(m);
                }

                string[] bestanden;
                try
                {
                    bestanden = Directory.GetFiles(d);
                }
                catch
                {
                    continue;
                }
                foreach (var f in bestanden)
                {
                    var ext = Path.GetExtension(f);
                    if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) || ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase))
                        yield return f;
                }
            }
        }
    }
}
