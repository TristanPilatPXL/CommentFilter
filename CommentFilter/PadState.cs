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
    internal sealed class PadStap
    {
        public string Pad = "";
        public string Label = "";
        public int Nummer;
        public string Tekst = "";
        public string Bestand = "";
        public int Regel;
    }

    internal static class PadState
    {
        static readonly object slot = new object();
        static readonly HashSet<string> uit = new HashSet<string>();
        static readonly Dictionary<string, int> bekend = new Dictionary<string, int>();
        static readonly Dictionary<string, List<PadStap>> stappen = new Dictionary<string, List<PadStap>>();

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
                stappen.Clear();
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

        public static List<PadStap> Stappen(string pad)
        {
            lock (slot)
                return stappen.TryGetValue(pad, out var lijst) ? lijst.ToList() : new List<PadStap>();
        }

        public static void ZetScan(Dictionary<string, List<PadStap>> nieuw)
        {
            lock (slot)
            {
                bekend.Clear();
                stappen.Clear();
                foreach (var kv in nieuw)
                {
                    bekend[kv.Key] = kv.Value.Count;
                    stappen[kv.Key] = kv.Value.OrderBy(s => s.Nummer).ThenBy(s => s.Bestand, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Regel).ToList();
                }
            }
            BekendGewijzigd?.Invoke();
        }
    }

    internal static class PadCatalogus
    {
        const int MaxBestanden = 5000;

        static readonly string[] Negeer = { "bin", "obj", ".git", ".vs", "node_modules", "packages" };
        static readonly Regex Kop = new Regex(@"(?://!|<!--\s*!)\s*=+\s*([A-Z]+)-(\d+):\s*(.*)$", RegexOptions.Compiled);
        static readonly Regex Staart = new Regex(@"\s*=+\s*(-->)?\s*$|\s*-->\s*$", RegexOptions.Compiled);

        public static Task ScanAsync(string map)
        {
            return Task.Run(() =>
            {
                try
                {
                    var gevonden = new Dictionary<string, List<PadStap>>();
                    foreach (var bestand in Bestanden(map).Take(MaxBestanden))
                    {
                        string[] regels;
                        try
                        {
                            regels = File.ReadAllLines(bestand);
                        }
                        catch
                        {
                            continue;
                        }

                        for (int i = 0; i < regels.Length; i++)
                        {
                            var m = Kop.Match(regels[i]);
                            if (!m.Success)
                                continue;
                            var pad = m.Groups[1].Value;
                            if (!gevonden.TryGetValue(pad, out var lijst))
                                gevonden[pad] = lijst = new List<PadStap>();
                            int.TryParse(m.Groups[2].Value, out int nummer);
                            lijst.Add(new PadStap
                            {
                                Pad = pad,
                                Label = pad + "-" + m.Groups[2].Value,
                                Nummer = nummer,
                                Tekst = Staart.Replace(m.Groups[3].Value, "").Trim(),
                                Bestand = bestand,
                                Regel = i + 1,
                            });
                        }
                    }
                    PadState.ZetScan(gevonden);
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
