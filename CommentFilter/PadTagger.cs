using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace CommentFilter
{
    [Export(typeof(ITaggerProvider))]
    [ContentType("CSharp")]
    [ContentType("XAML")]
    [ContentType("XML")]
    [TagType(typeof(IOutliningRegionTag))]
    internal sealed class PadTaggerProvider : ITaggerProvider
    {
        public ITagger<T> CreateTagger<T>(ITextBuffer buffer) where T : ITag
        {
            return (buffer.Properties.GetOrCreateSingletonProperty(() => new PadTagger(buffer)) as ITagger<T>)!;
        }
    }

    internal sealed class PadRegionTag : IOutliningRegionTag
    {
        public string[] Paden { get; }
        public bool Verborgen => Paden.All(PadState.IsUit);

        public bool IsDefaultCollapsed => Verborgen;
        public bool IsImplementation => false;
        public object CollapsedForm => new System.Windows.Controls.Border { Width = 0, Height = 0 };
        public object CollapsedHintForm { get; set; }

        public PadRegionTag(string[] paden, string collapsedForm, string hint)
        {
            Paden = paden;
            CollapsedHintForm = hint;
        }
    }

    internal sealed class PadTagger : ITagger<IOutliningRegionTag>
    {
        sealed class Patronen
        {
            public Regex Kop = null!;
            public Regex Pijl = null!;
        }

        sealed class Gebied
        {
            public Span Span;
            public string[] Paden = null!;
            public string Label = null!;
            public ITagSpan<IOutliningRegionTag> TagSpan = null!;
        }

        static readonly Regex Label = new Regex(@"\b([A-Z]+)-\d+\b", RegexOptions.Compiled);

        static readonly Patronen Cs = new Patronen
        {
            Kop = new Regex(@"^\s*//!\s*=+\s*([A-Z]+)-(\d+):", RegexOptions.Compiled),
            Pijl = new Regex(@"^\s*//\?", RegexOptions.Compiled),
        };

        static readonly Patronen Xaml = new Patronen
        {
            Kop = new Regex(@"^\s*<!--\s*!\s*=+\s*([A-Z]+)-(\d+):", RegexOptions.Compiled),
            Pijl = new Regex(@"^\s*<!--\s*\?", RegexOptions.Compiled),
        };

        readonly ITextBuffer buffer;
        readonly object slot = new object();
        ITextSnapshot? gescandSnapshot;
        List<Gebied> gebieden = new List<Gebied>();
        Dictionary<string, PadRegionTag> tags = new Dictionary<string, PadRegionTag>();

        public event EventHandler<SnapshotSpanEventArgs>? TagsChanged;

        public PadTagger(ITextBuffer buffer)
        {
            this.buffer = buffer;
            buffer.Changed += (s, e) =>
            {
                var snap = e.After;
                TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(new SnapshotSpan(snap, 0, snap.Length)));
            };
        }

        public IEnumerable<ITagSpan<IOutliningRegionTag>> GetTags(NormalizedSnapshotSpanCollection spans)
        {
            if (spans.Count == 0)
                return Enumerable.Empty<ITagSpan<IOutliningRegionTag>>();

            var snapshot = spans[0].Snapshot;
            List<Gebied> lijst;
            lock (slot)
            {
                Scan(snapshot);
                lijst = gebieden;
            }

            var uit = new List<ITagSpan<IOutliningRegionTag>>();
            foreach (var g in lijst)
            {
                if (spans.IntersectsWith(new NormalizedSnapshotSpanCollection(g.TagSpan.Span)))
                    uit.Add(g.TagSpan);
            }
            return uit;
        }

        void Scan(ITextSnapshot snapshot)
        {
            if (snapshot == gescandSnapshot)
                return;

            var p = buffer.ContentType.IsOfType("XAML") || buffer.ContentType.IsOfType("XML") ? Xaml : Cs;
            int n = snapshot.LineCount;
            var tekst = new string[n];
            for (int i = 0; i < n; i++)
                tekst[i] = snapshot.GetLineFromLineNumber(i).GetText();

            var bezet = new bool[n];
            var nieuw = new List<Gebied>();
            var koppen = new HashSet<string>();

            for (int i = 0; i < n; i++)
            {
                var m = p.Kop.Match(tekst[i]);
                if (!m.Success)
                    continue;

                int laatste = i;
                while (laatste + 1 < n && p.Pijl.IsMatch(tekst[laatste + 1]))
                    laatste++;
                for (int k = i; k <= laatste; k++)
                    bezet[k] = true;

                var pad = m.Groups[1].Value;
                koppen.Add(pad);
                nieuw.Add(new Gebied
                {
                    Span = Bereik(snapshot, i, laatste),
                    Paden = new[] { pad },
                    Label = pad + "-" + m.Groups[2].Value,
                });
                i = laatste;
            }

            PadState.VoegBekendToe(koppen);

            string? sleutel = null;
            string[] groepPaden = Array.Empty<string>();
            string groepLabel = "";
            int start = -1;
            for (int i = 0; i <= n; i++)
            {
                string? nieuweSleutel = null;
                string[] paden = Array.Empty<string>();
                string label = "";
                if (i < n && !bezet[i] && p.Pijl.IsMatch(tekst[i]))
                {
                    var labels = Label.Matches(tekst[i]).Cast<Match>()
                        .Where(x => PadState.IsBekend(x.Groups[1].Value))
                        .Select(x => x.Value).Distinct().ToArray();
                    if (labels.Length > 0)
                    {
                        paden = labels.Select(x => x.Substring(0, x.LastIndexOf('-'))).Distinct().ToArray();
                        label = string.Join(" · ", labels);
                        nieuweSleutel = string.Join("|", paden);
                    }
                }

                if (nieuweSleutel != sleutel)
                {
                    if (sleutel != null)
                        nieuw.Add(new Gebied { Span = Bereik(snapshot, start, i - 1), Paden = groepPaden, Label = groepLabel });
                    sleutel = nieuweSleutel;
                    groepPaden = paden;
                    groepLabel = label;
                    start = i;
                }
            }

            nieuw.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));

            var teller = new Dictionary<string, int>();
            var gebruikt = new Dictionary<string, PadRegionTag>();
            foreach (var g in nieuw)
            {
                teller.TryGetValue(g.Label, out int k);
                teller[g.Label] = k + 1;
                var tagSleutel = g.Label + "#" + k;
                var snapSpan = new SnapshotSpan(snapshot, g.Span);
                if (!tags.TryGetValue(tagSleutel, out var tag) || !tag.Paden.SequenceEqual(g.Paden))
                    tag = new PadRegionTag(g.Paden, "", "");
                tag.CollapsedHintForm = snapSpan.GetText();
                gebruikt[tagSleutel] = tag;
                g.TagSpan = new TagSpan<IOutliningRegionTag>(snapSpan, tag);
            }
            tags = gebruikt;
            gebieden = nieuw;
            gescandSnapshot = snapshot;
        }

        static Span Bereik(ITextSnapshot snapshot, int eerste, int laatste)
        {
            var a = snapshot.GetLineFromLineNumber(eerste);
            var b = snapshot.GetLineFromLineNumber(laatste);
            int start = eerste > 0 ? snapshot.GetLineFromLineNumber(eerste - 1).End.Position : a.Start.Position;
            return Span.FromBounds(start, b.End.Position);
        }
    }
}
