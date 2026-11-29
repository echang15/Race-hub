using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RaceHub.Core;
using RaceHub.Core.Drivers;

namespace RaceHubSimHub
{
    /// <summary>
    /// The "Race Hub" tab inside SimHub. Built in code (no XAML) so it compiles anywhere. Shows where
    /// to open the dashboards, manages the driver roster, and holds the few settings worth changing.
    /// </summary>
    public class SettingsControl : UserControl
    {
        private readonly RaceHub _plugin;
        private readonly DispatcherTimer _timer;

        private readonly TextBlock _serverStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _dataStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        private readonly StackPanel _urlPanel = new StackPanel();
        private readonly ListBox _drivers = new ListBox { MinHeight = 120, MaxHeight = 260, Margin = new Thickness(0, 6, 0, 6) };
        private readonly TextBox _newName = new TextBox { Width = 200 };
        private readonly TextBox _newCode = new TextBox { Width = 60, MaxLength = 3 };
        private readonly ComboBox _newColor = new ComboBox { Width = 150 };
        private readonly TextBlock _recordStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        private string _urlSignature = "";
        private string _driverSignature = "";

        private static readonly (string Name, string Hex)[] Colors =
        {
            ("Blue", "#338ced"), ("Orange", "#e76624"), ("Teal", "#00a888"), ("Amber", "#d28e05"),
            ("Pink", "#e24d8b"), ("Green", "#0aac23"), ("Violet", "#9887ef"), ("Red", "#eb6263"),
        };

        public SettingsControl(RaceHub plugin)
        {
            _plugin = plugin;
            var root = new StackPanel { Margin = new Thickness(16), MaxWidth = 920, HorizontalAlignment = HorizontalAlignment.Left };
            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            root.Children.Add(new TextBlock { Text = "Race Hub", FontSize = 26, FontWeight = FontWeights.SemiBold });
            root.Children.Add(Para("TV broadcast dashboard and hot-seat timing. Open the pages below in a browser on any device on your home network."));

            // Status
            var status = Section(root, "Status");
            status.Children.Add(_serverStatus);
            status.Children.Add(_dataStatus);

            // Dashboards
            var dash = Section(root, "Open the dashboards");
            dash.Children.Add(Para("TV: open the TV link on the laptop connected to your TV (full screen with F11). Phone: open the Setup page on the PC and scan its QR code with your iPhone, or type the Driver link into Safari."));
            dash.Children.Add(_urlPanel);

            // Drivers
            var drivers = Section(root, "Drivers (hot-seat)");
            drivers.Children.Add(Para("Everyone who'll take a turn. The highlighted driver gets the next lap. You can also switch drivers from the phone (tap the name) or with a wheel button (see below)."));
            drivers.Children.Add(_drivers);
            var driverButtons = Row(
                Btn("Set as driving", (s, e) => WithSelectedDriver(d => _plugin.Host.SetActiveDriver(d.Id))),
                Btn("Remove", (s, e) => WithSelectedDriver(d =>
                {
                    if (MessageBox.Show($"Remove {d.Name}? Their times this session stay on the board.", "Race Hub", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                        _plugin.Host.RemoveDriver(d.Id);
                })));
            drivers.Children.Add(driverButtons);
            foreach (var c in Colors) _newColor.Items.Add(new ComboBoxItem { Content = c.Name, Tag = c.Hex });
            _newColor.SelectedIndex = 0;
            drivers.Children.Add(Row(
                Label("Name"), _newName, Label("Code"), _newCode, Label("Colour"), _newColor,
                Btn("Add driver", (s, e) => AddDriver())));
            drivers.Children.Add(Para("Code is the 3-letter broadcast tag (e.g. ALX). Leave it empty to use the first three letters of the last name."));

            // Timing
            var timing = Section(root, "Timing");
            var kind = new ComboBox { Width = 220 };
            kind.Items.Add(new ComboBoxItem { Content = "Automatic (rally games = stages)", Tag = "auto" });
            kind.Items.Add(new ComboBoxItem { Content = "Circuit laps", Tag = "circuit" });
            kind.Items.Add(new ComboBoxItem { Content = "Rally stages", Tag = "stage" });
            kind.SelectedIndex = _plugin.Settings.RunKind == "circuit" ? 1 : _plugin.Settings.RunKind == "stage" ? 2 : 0;
            kind.SelectionChanged += (s, e) =>
            {
                _plugin.Settings.RunKind = (string)((ComboBoxItem)kind.SelectedItem).Tag;
                _plugin.ApplyTimingSettings();
            };
            timing.Children.Add(Row(Label("Run type"), kind));

            var sectors = NumberBox(_plugin.Settings.CircuitSegments, v => { _plugin.Settings.CircuitSegments = v; _plugin.ApplyTimingSettings(); });
            var splits = NumberBox(_plugin.Settings.StageSplits, v => { _plugin.Settings.StageSplits = v; _plugin.ApplyTimingSettings(); });
            timing.Children.Add(Row(Label("Sectors per lap when the game has none"), sectors, Label("Splits per stage when the game has none"), splits));

            var comparePrev = new CheckBox { Content = "Colour sectors against your previous lap instead of your personal best", IsChecked = _plugin.Settings.ComparePreviousRun, Margin = new Thickness(0, 6, 0, 0) };
            comparePrev.Click += (s, e) => { _plugin.Settings.ComparePreviousRun = comparePrev.IsChecked == true; _plugin.ApplyTimingSettings(); };
            timing.Children.Add(comparePrev);
            timing.Children.Add(Row(
                Btn("Delete the current / last lap", (s, e) => _plugin.Host.InvalidateRun()),
                Btn("Reset times for this track", (s, e) =>
                {
                    if (MessageBox.Show("Clear every time for the current track and car?", "Race Hub", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                        _plugin.Host.ResetSession();
                })));
            timing.Children.Add(Para("Sector-count changes apply to tracks you haven't driven yet this session."));

            // Demo
            var demo = Section(root, "Test without a game");
            var demoOn = new CheckBox { Content = "Demo mode: a simulated car laps with your drivers (pauses while a game is running)", IsChecked = _plugin.Settings.DemoMode };
            var demoKind = new ComboBox { Width = 160 };
            demoKind.Items.Add(new ComboBoxItem { Content = "Circuit", Tag = "circuit" });
            demoKind.Items.Add(new ComboBoxItem { Content = "Rally stage", Tag = "stage" });
            demoKind.SelectedIndex = _plugin.Settings.DemoKind == "stage" ? 1 : 0;
            demoOn.Click += (s, e) => { _plugin.Settings.DemoMode = demoOn.IsChecked == true; _plugin.ApplyDemoMode(); };
            demoKind.SelectionChanged += (s, e) =>
            {
                _plugin.Settings.DemoKind = (string)((ComboBoxItem)demoKind.SelectedItem).Tag;
                if (_plugin.Settings.DemoMode) _plugin.ApplyDemoMode();
                else _plugin.MarkSettingsDirty();
            };
            demo.Children.Add(Row(demoOn, demoKind));

            // Recording
            var rec = Section(root, "Telemetry recording");
            rec.Children.Add(Para("Saves what the game sends (compressed) so it can be replayed in the simulator. Useful for checking a new game, and for improving Race Hub. About 10–15 MB per hour."));
            var recOn = new CheckBox { Content = "Record telemetry while driving", IsChecked = _plugin.Settings.RecordTelemetry };
            recOn.Click += (s, e) => { _plugin.Settings.RecordTelemetry = recOn.IsChecked == true; _plugin.MarkSettingsDirty(); };
            rec.Children.Add(recOn);
            rec.Children.Add(_recordStatus);
            rec.Children.Add(Row(Btn("Open recordings folder", (s, e) => OpenFolder(Path.Combine(_plugin.DataFolder, "recordings")))));

            // Network
            var net = Section(root, "Network");
            var port = new TextBox { Width = 80, Text = _plugin.Settings.Port.ToString(CultureInfo.InvariantCulture) };
            net.Children.Add(Row(Label("Port"), port, Btn("Apply", (s, e) =>
            {
                if (int.TryParse(port.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p >= 1024 && p <= 65535)
                {
                    _plugin.ApplyPort(p);
                    _urlSignature = "";
                }
                else MessageBox.Show("Pick a port between 1024 and 65535.", "Race Hub");
            })));
            net.Children.Add(Para("If the TV laptop or phone can't connect: Windows Firewall must allow SimHub on Private networks, and your home Wi-Fi must be set to Private. To add a firewall rule, copy this command and run it in PowerShell as Administrator:"));
            net.Children.Add(Row(Btn("Copy firewall command", (s, e) => Copy(FirewallCommand()))));

            // Wheel buttons
            var wheel = Section(root, "Wheel buttons and SimHub");
            wheel.Children.Add(Para("Map wheel buttons in SimHub → Controls and events → add a mapping and pick one of these actions: RaceHub.NextDriver, RaceHub.PreviousDriver, RaceHub.InvalidateRun, RaceHub.ResetSession, RaceHub.ToggleRecording."));
            wheel.Children.Add(Para("Race Hub values (driver, live delta, best times…) also appear in SimHub's property list under RaceHub, for Dash Studio or LED effects. Events such as RaceHub.SessionRecord and RaceHub.SegmentSessionBest can trigger other SimHub effects."));

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) => { Refresh(); _timer.Start(); };
            Unloaded += (s, e) => _timer.Stop();
        }

        // ------------------------------------------------------------------ refresh

        private void Refresh()
        {
            try
            {
                var st = _plugin.Host.GetStatus();
                if (st.ServerError != null)
                {
                    _serverStatus.Text = "⚠ " + st.ServerError + " — change the port under Network.";
                    _serverStatus.Foreground = Brushes.OrangeRed;
                }
                else
                {
                    _serverStatus.Text = $"Web server running on port {st.Port} · {st.Clients} screen{(st.Clients == 1 ? "" : "s")} connected";
                    _serverStatus.ClearValue(TextBlock.ForegroundProperty);
                }

                if (st.LastSampleAgeS.HasValue && st.LastSampleAgeS < 3)
                    _dataStatus.Text = $"Receiving data: {st.Game} · {st.Track} · {st.Car} · {PhaseText(st.Phase)} · {st.Runs} timed run{(st.Runs == 1 ? "" : "s")}";
                else
                    _dataStatus.Text = "Waiting for a game. Start AMS2 or AC Rally, or turn on demo mode below to test your screens.";

                var sig = string.Join("|", st.Urls);
                if (sig != _urlSignature)
                {
                    _urlSignature = sig;
                    BuildUrls(st.Urls);
                }

                var drivers = _plugin.Host.GetDrivers();
                var dsig = drivers.ActiveDriverId + "|" + string.Join("|", drivers.Drivers.Select(d => d.Id + d.Name + d.Code + d.Color));
                if (dsig != _driverSignature)
                {
                    _driverSignature = dsig;
                    BuildDriverList(drivers);
                }

                var rec = _plugin.Recorder;
                if (rec != null && rec.IsRecording)
                    _recordStatus.Text = $"Recording: {Path.GetFileName(rec.CurrentFile)} · {rec.Samples:N0} frames";
                else
                    _recordStatus.Text = _plugin.Settings.RecordTelemetry ? "Will start recording when the game sends data." : "Not recording.";
            }
            catch (Exception ex)
            {
                _serverStatus.Text = "Status unavailable: " + ex.Message;
            }
        }

        private static string PhaseText(string phase)
        {
            switch (phase)
            {
                case "Running": return "timing a run";
                case "OutLap": return "out lap";
                case "PreStart": return "at the start";
                case "Finished": return "finished";
                default: return "idle";
            }
        }

        private void BuildUrls(System.Collections.Generic.List<string> urls)
        {
            _urlPanel.Children.Clear();
            foreach (var baseUrl in urls.Take(2))
            {
                _urlPanel.Children.Add(UrlRow("TV", baseUrl + "/tv"));
                _urlPanel.Children.Add(UrlRow("Driver (iPhone)", baseUrl + "/driver"));
                _urlPanel.Children.Add(UrlRow("Setup page with QR codes", baseUrl + "/"));
                _urlPanel.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 4), Opacity = 0.3 });
            }
            if (urls.Count > 2)
                _urlPanel.Children.Add(Para("Other addresses on this PC: " + string.Join(", ", urls.Skip(2))));
        }

        private UIElement UrlRow(string label, string url)
        {
            return Row(
                new TextBlock { Text = label, Width = 190, VerticalAlignment = VerticalAlignment.Center },
                new TextBox { Text = url, IsReadOnly = true, Width = 300, VerticalAlignment = VerticalAlignment.Center },
                Btn("Open", (s, e) => OpenUrl(url)),
                Btn("Copy", (s, e) => Copy(url)));
        }

        private void BuildDriverList(DriversSnapshot snapshot)
        {
            string? selectedId = (_drivers.SelectedItem as ListBoxItem)?.Tag as string;
            _drivers.Items.Clear();
            foreach (var d in snapshot.Drivers)
            {
                var swatch = new Border { Width = 14, Height = 22, CornerRadius = new CornerRadius(3), Background = Brush(d.Color), Margin = new Thickness(0, 0, 10, 0) };
                var text = new TextBlock { Text = $"{d.Name}  ({d.Code})", VerticalAlignment = VerticalAlignment.Center, FontSize = 15 };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2) };
                row.Children.Add(swatch);
                row.Children.Add(text);
                if (d.Id == snapshot.ActiveDriverId)
                {
                    text.FontWeight = FontWeights.SemiBold;
                    row.Children.Add(new TextBlock { Text = "  — driving", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
                }
                var item = new ListBoxItem { Content = row, Tag = d.Id };
                _drivers.Items.Add(item);
                if (d.Id == selectedId) _drivers.SelectedItem = item;
            }
        }

        private void WithSelectedDriver(Action<Driver> action)
        {
            if (!(_drivers.SelectedItem is ListBoxItem item) || !(item.Tag is string id))
            {
                MessageBox.Show("Select a driver in the list first.", "Race Hub");
                return;
            }
            var d = _plugin.Host.GetDrivers().Drivers.FirstOrDefault(x => x.Id == id);
            if (d != null) action(d);
            Refresh();
        }

        private void AddDriver()
        {
            var name = _newName.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show("Type the driver's name first.", "Race Hub");
                return;
            }
            var color = (_newColor.SelectedItem as ComboBoxItem)?.Tag as string;
            _plugin.Host.AddDriver(name, string.IsNullOrWhiteSpace(_newCode.Text) ? null : _newCode.Text, color);
            _newName.Text = "";
            _newCode.Text = "";
            _newColor.SelectedIndex = (_newColor.SelectedIndex + 1) % Colors.Length;
            Refresh();
        }

        private string FirewallCommand() =>
            $"New-NetFirewallRule -DisplayName \"Race Hub\" -Direction Inbound -Protocol TCP -LocalPort {_plugin.Settings.Port} -Action Allow -Profile Private";

        // ------------------------------------------------------------------ small builders

        private static StackPanel Section(Panel root, string title)
        {
            root.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 22, 0, 6) });
            var panel = new StackPanel();
            root.Children.Add(panel);
            return panel;
        }

        private static TextBlock Para(string text) =>
            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 2, 0, 6) };

        private static TextBlock Label(string text) =>
            new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

        private static Button Btn(string text, RoutedEventHandler onClick)
        {
            var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 8, 0) };
            b.Click += onClick;
            return b;
        }

        private static StackPanel Row(params UIElement[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            foreach (var c in children)
            {
                if (c is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(0, 0, 8, 0);
                row.Children.Add(c);
            }
            return row;
        }

        private static TextBox NumberBox(int value, Action<int> onChange)
        {
            var box = new TextBox { Width = 50, Text = value.ToString(CultureInfo.InvariantCulture) };
            box.LostFocus += (s, e) =>
            {
                if (int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= 1 && v <= 12) onChange(v);
                else box.Text = value.ToString(CultureInfo.InvariantCulture);
            };
            return box;
        }

        private static Brush Brush(string hex)
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
            catch { return Brushes.Gray; }
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("Could not open the browser: " + ex.Message, "Race Hub"); }
        }

        private static void OpenFolder(string folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("Could not open the folder: " + ex.Message, "Race Hub"); }
        }

        private static void Copy(string text)
        {
            try { Clipboard.SetText(text); }
            catch { MessageBox.Show(text, "Copy this"); }
        }
    }
}
