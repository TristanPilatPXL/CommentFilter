using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Outlining;
using Microsoft.VisualStudio.Utilities;

namespace CommentFilter
{
    [Export(typeof(IWpfTextViewCreationListener))]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class PadWeergaven : IWpfTextViewCreationListener
    {
        static readonly List<(IWpfTextView view, IOutliningManagerService service)> Open = new List<(IWpfTextView, IOutliningManagerService)>();
        static bool geabonneerd;

        [Import]
        internal IOutliningManagerService Outlining { get; set; } = null!;

        public void TextViewCreated(IWpfTextView view)
        {
            PadState.ZorgVoorSolution();
            lock (Open)
            {
                Open.Add((view, Outlining));
                if (!geabonneerd)
                {
                    PadState.VinkjesGewijzigd += PasToe;
                    geabonneerd = true;
                }
            }
            view.Closed += (s, e) =>
            {
                lock (Open)
                    Open.RemoveAll(x => x.view == view);
            };

            var manager = Outlining.GetOutliningManager(view);
            if (manager != null)
                manager.RegionsChanged += (s, e) => Toepassen(view, manager, false);
        }

        static void PasToe()
        {
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

                List<(IWpfTextView view, IOutliningManagerService service)> kopie;
                lock (Open)
                    kopie = Open.ToList();

                foreach (var (view, service) in kopie)
                {
                    if (view.IsClosed)
                        continue;
                    var manager = service.GetOutliningManager(view);
                    if (manager != null)
                        Toepassen(view, manager, true);
                }
            });
        }

        static void Toepassen(IWpfTextView view, IOutliningManager manager, bool ookOpenen)
        {
            if (view.IsClosed)
                return;

            var alles = new SnapshotSpan(view.TextSnapshot, 0, view.TextSnapshot.Length);
            manager.CollapseAll(alles, c => c.Tag is PadRegionTag t && t.Verborgen).ToList();
            if (ookOpenen)
                manager.ExpandAll(alles, c => c.Tag is PadRegionTag t && !t.Verborgen).ToList();
        }
    }
}
