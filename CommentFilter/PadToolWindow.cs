using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace CommentFilter
{
    [Guid("e1f4a7b9-3c52-4a68-8d17-6b0c9e2f5a44")]
    public sealed class PadToolWindow : ToolWindowPane
    {
        public PadToolWindow() : base(null)
        {
            Caption = "CommentFilter";
            Content = new PadPaneel();
        }
    }

    internal sealed class PadPaneel : UserControl
    {
        readonly StackPanel lijst = new StackPanel();
        readonly System.Collections.Generic.HashSet<string> geopend = new System.Collections.Generic.HashSet<string>();

        public PadPaneel()
        {
            var wortel = new DockPanel { Margin = new Thickness(8) };

            var knoppen = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var alles = new Button { Content = "Alles tonen", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
            alles.Click += (s, e) => PadState.ToonAlles();
            var vernieuw = new Button { Content = "Vernieuwen", Padding = new Thickness(8, 2, 8, 2) };
            vernieuw.Click += (s, e) => Vernieuw();
            knoppen.Children.Add(alles);
            knoppen.Children.Add(vernieuw);
            DockPanel.SetDock(knoppen, Dock.Top);

            wortel.Children.Add(knoppen);
            wortel.Children.Add(new ScrollViewer { Content = lijst, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = wortel;

            SetResourceReference(BackgroundProperty, EnvironmentColors.ToolWindowBackgroundBrushKey);
            SetResourceReference(ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);

            var klok = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            klok.Tick += (s, e) =>
            {
                if (PadState.ZorgVoorSolution())
                    Vernieuw();
            };

            Loaded += (s, e) =>
            {
                PadState.BekendGewijzigd += OpLijst;
                PadState.VinkjesGewijzigd += OpVinkjes;
                Bouw();
                Vernieuw();
                klok.Start();
            };
            Unloaded += (s, e) =>
            {
                klok.Stop();
                PadState.BekendGewijzigd -= OpLijst;
                PadState.VinkjesGewijzigd -= OpVinkjes;
            };
        }

        void OpLijst()
        {
            Dispatcher.BeginInvoke(new Action(Bouw));
        }

        void OpVinkjes()
        {
            Dispatcher.BeginInvoke(new Action(Synchroniseer));
        }

        void Bouw()
        {
            lijst.Children.Clear();
            var paden = PadState.Lijst();
            if (paden.Count == 0)
            {
                var leeg = new TextBlock { Text = "Geen paden gevonden. Open een map of solution met padcommentaar.", TextWrapping = TextWrapping.Wrap };
                leeg.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
                lijst.Children.Add(leeg);
                return;
            }

            foreach (var kv in paden)
            {
                var pad = kv.Key;
                var cb = new CheckBox
                {
                    Content = kv.Value > 0 ? pad + " (" + kv.Value + ")" : pad,
                    Tag = pad,
                    IsChecked = !PadState.IsUit(pad),
                    Margin = new Thickness(0, 2, 0, 2),
                };
                cb.SetResourceReference(ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
                cb.Click += (s, e) => PadState.ZetUit(pad, cb.IsChecked != true);

                var stappen = PadState.Stappen(pad);
                if (stappen.Count == 0)
                {
                    lijst.Children.Add(cb);
                    continue;
                }

                var stapLijst = new ListBox { BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, Margin = new Thickness(16, 2, 0, 6) };
                stapLijst.SetResourceReference(ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
                ScrollViewer.SetHorizontalScrollBarVisibility(stapLijst, ScrollBarVisibility.Disabled);
                foreach (var stap in stappen)
                {
                    var tekst = new TextBlock
                    {
                        Text = stap.Label + "   " + stap.Tekst + "   (" + Path.GetFileName(stap.Bestand) + ")",
                        TextWrapping = TextWrapping.Wrap,
                    };
                    tekst.SetResourceReference(TextBlock.ForegroundProperty, EnvironmentColors.ToolWindowTextBrushKey);
                    stapLijst.Items.Add(new ListBoxItem { Content = tekst, Tag = stap });
                }
                stapLijst.MouseDoubleClick += (s, e) =>
                {
                    if (stapLijst.SelectedItem is ListBoxItem item && item.Tag is PadStap gekozen)
                        OpenStap(gekozen);
                };

                var uitklap = new Expander { Header = cb, Content = stapLijst, IsExpanded = geopend.Contains(pad) };
                uitklap.Expanded += (s, e) => geopend.Add(pad);
                uitklap.Collapsed += (s, e) => geopend.Remove(pad);
                lijst.Children.Add(uitklap);
            }
        }

        System.Collections.Generic.IEnumerable<CheckBox> Vinkjes()
        {
            foreach (var kind in lijst.Children)
            {
                if (kind is CheckBox cb)
                    yield return cb;
                else if (kind is Expander uitklap && uitklap.Header is CheckBox kop)
                    yield return kop;
            }
        }

        void Synchroniseer()
        {
            foreach (var cb in Vinkjes())
            {
                if (cb.Tag is string pad)
                    cb.IsChecked = !PadState.IsUit(pad);
            }
        }

        static void OpenStap(PadStap stap)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            PadState.ZetUit(stap.Pad, false);
            try
            {
                VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, stap.Bestand, VSConstants.LOGVIEWID_TextView, out _, out _, out IVsWindowFrame venster);
                var weergave = VsShellUtilities.GetTextView(venster);
                weergave.SetCaretPos(stap.Regel - 1, 0);
                weergave.CenterLines(stap.Regel - 1, 1);
            }
            catch
            {
            }
        }

        static void Vernieuw()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            PadState.ZorgVoorSolution();
            if (Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution oplossing)
            {
                oplossing.GetSolutionInfo(out string map, out string _, out string _);
                if (!string.IsNullOrEmpty(map) && Directory.Exists(map))
                    _ = PadCatalogus.ScanAsync(map);
            }
        }
    }
}
