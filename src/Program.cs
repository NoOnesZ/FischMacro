#if !ROMULTI_EXTENSION
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace FischMacro
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            NativeMethods.EnablePerMonitorDpiAwareness();

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose
            };
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string cfgPath = Path.Combine(exeDir, "fischmacro-config.json");
            string notice;
            var cfg = MacroConfig.Load(cfgPath, out notice);
            var engine = new MacroEngine(cfg) { StartupNotice = notice };

            var theme = cfg.DarkTheme ? MacroTheme.CreateDark() : MacroTheme.CreateLight();
            var view = new FischMacroView(
                engine,
                cfgPath,
                theme,
                () => NativeMethods.FindRobloxWindow(),
                null);

            // Use WPF WorkArea (already in 96-DPI DIPs & taskbar-aware) so high-DPI monitors never spawn off-screen!
            var wa = SystemParameters.WorkArea;
            double winW = Math.Min(980, Math.Max(680, wa.Width - 32));
            double winH = Math.Min(770, Math.Max(520, wa.Height - 32));
            var win = new Window
            {
                Title = "FischMacro — Smart Roblox Fisch Macro",
                Width = winW,
                Height = winH,
                MinWidth = Math.Min(860, winW),
                MinHeight = Math.Min(620, winH),
                Topmost = cfg.AlwaysOnTop,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = wa.Left + Math.Max(16, wa.Width - winW - 24),
                Top = wa.Top + Math.Max(16, (wa.Height - winH) * 0.14),
                Background = theme.BgCanvas
            };

            // Minimal brand & window-preference top bar
            var shell = new Grid();
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var topBar = new Border
            {
                Background = theme.BgSurface,
                BorderBrush = theme.BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 7, 14, 7)
            };
            var barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brandRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var brandName = new TextBlock
            {
                Text = "FischMacro",
                Foreground = theme.TextPrimary,
                FontWeight = FontWeights.Bold,
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandRow.Children.Add(brandName);

            var verPill = new Border
            {
                Background = theme.AccentBg,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 1, 7, 1),
                Margin = new Thickness(8, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var verText = new TextBlock
            {
                Text = "v" + MacroConfig.AppVersion,
                Foreground = theme.Accent,
                FontWeight = FontWeights.SemiBold,
                FontSize = 10.5
            };
            verPill.Child = verText;
            brandRow.Children.Add(verPill);

            var titleBlock = new TextBlock
            {
                Text = "Smart Roblox Fisch Macro",
                Foreground = theme.TextMuted,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandRow.Children.Add(titleBlock);
            Grid.SetColumn(brandRow, 0);
            barGrid.Children.Add(brandRow);

            var rightControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var topmostCb = UiFactory.MakeToggle(theme, "Always On Top", cfg.AlwaysOnTop);
            topmostCb.Margin = new Thickness(0, 0, 14, 0);
            topmostCb.Checked += (s, e) => { win.Topmost = true; view.SetAlwaysOnTop(true); };
            topmostCb.Unchecked += (s, e) => { win.Topmost = false; view.SetAlwaysOnTop(false); };
            rightControls.Children.Add(topmostCb);

            var themeBtn = UiFactory.MakeButton(theme, cfg.DarkTheme ? "Light Mode" : "Dark Mode", theme.BgElevated, theme.TextPrimary, null);
            themeBtn.Padding = new Thickness(10, 4, 10, 4);
            themeBtn.FontSize = 11;
            themeBtn.Click += (s, e) =>
            {
                bool nextDark = !engine.GetConfigSnapshot().DarkTheme;
                var nextTheme = nextDark ? MacroTheme.CreateDark() : MacroTheme.CreateLight();
                win.Background = nextTheme.BgCanvas;
                topBar.Background = nextTheme.BgSurface;
                topBar.BorderBrush = nextTheme.BorderSubtle;
                brandName.Foreground = nextTheme.TextPrimary;
                verPill.Background = nextTheme.AccentBg;
                verText.Foreground = nextTheme.Accent;
                titleBlock.Foreground = nextTheme.TextMuted;
                topmostCb.Style = UiFactory.CreateToggleCheckBoxStyle(nextTheme);
                themeBtn.Content = nextDark ? "Light Mode" : "Dark Mode";
                themeBtn.Background = nextTheme.BgElevated;
                themeBtn.Foreground = nextTheme.TextPrimary;
                themeBtn.BorderBrush = nextTheme.BorderSubtle;
                themeBtn.Style = UiFactory.CreateButtonStyle(nextTheme);
                view.RaiseThemeToggle(nextDark);
            };
            rightControls.Children.Add(themeBtn);

            Grid.SetColumn(rightControls, 1);
            barGrid.Children.Add(rightControls);
            topBar.Child = barGrid;

            Grid.SetRow(topBar, 0);
            shell.Children.Add(topBar);

            Grid.SetRow(view, 1);
            shell.Children.Add(view);

            win.Content = shell;
            win.Closed += (s, e) =>
            {
                view.Dispose();
                engine.Dispose();
            };

            app.Run(win);
        }
    }
}
#endif
