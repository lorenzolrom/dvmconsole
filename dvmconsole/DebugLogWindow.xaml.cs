// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Project contributors: DVMProject authors
*
*/
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for DebugLogWindow.xaml
    /// </summary>
    public partial class DebugLogWindow : Window
    {
        private enum Level
        {
            Debug,
            Info,
            Warning,
            Error
        }

        private sealed class LogLine
        {
            private static readonly Regex TIMESTAMP = new Regex(@"^\d\d/\d\d/\d{4} \d\d:\d\d:\d\d ", RegexOptions.CultureInvariant);

            private static readonly Regex CALLER = new Regex(@"^<\S+::.+?\)> ", RegexOptions.CultureInvariant);

            public string Raw { get; }
            public string Time { get; } = string.Empty;
            public string TimeOfDay => Time[(Time.IndexOf(' ') + 1)..];
            public string Text { get; }
            public Level Level { get; }
            public string LevelText => Level switch { Level.Warning => "WARN", Level.Error => "ERROR", Level.Debug => "DEBUG", _ => "INFO" };
            public Brush LevelBrush => Level switch
            {
                Level.Warning => Brushes.Orange,
                Level.Error => Brushes.OrangeRed,
                Level.Debug => Brushes.Gray,
                _ => Brushes.LimeGreen
            };

            public LogLine(string raw)
            {
                Raw = raw ?? string.Empty;
                Match match = TIMESTAMP.Match(Raw);
                Time = match.Value.TrimEnd();
                Text = Raw[match.Length..];
                Level = Text.StartsWith("ERROR", StringComparison.Ordinal) || Text.StartsWith("FAIL", StringComparison.Ordinal) ? Level.Error :
                    Text.StartsWith("WARN", StringComparison.Ordinal) ? Level.Warning :
                    Text.Contains("[DEBUG]", StringComparison.Ordinal) ? Level.Debug : Level.Info;
                foreach (string prefix in new[] { "ERROR: ", "WARN: " })
                    if (Text.StartsWith(prefix, StringComparison.Ordinal))
                        Text = Text[prefix.Length..];
                Match caller = CALLER.Match(Text);
                Text = Text[caller.Length..];
            }
        }

        private const int MAX_LINES = 500;
        private static readonly TimeSpan REFRESH_INTERVAL = TimeSpan.FromMilliseconds(100);

        // Log lines arrive on any thread and are shown together on a timer.
        private readonly object pendingSync = new object();
        private readonly Queue<string> pending = new Queue<string>();
        private readonly Queue<LogLine> lines = new Queue<LogLine>();
        private readonly ObservableCollection<LogLine> shown = new ObservableCollection<LogLine>();
        private readonly DispatcherTimer refreshTimer;

        public DebugLogWindow()
        {
            InitializeComponent();
            LevelBox.ItemsSource = new[] { "DEBUG", "INFO", "WARN", "ERROR" };
            LevelBox.SelectedIndex = (int)Level.Info;
            LogList.ItemsSource = shown;

            foreach (string line in Log.GetRecentLines())
                pending.Enqueue(line);
            Log.LogLineWritten += Log_LogLineWritten;
            refreshTimer = new DispatcherTimer(REFRESH_INTERVAL, DispatcherPriority.Background, (_, _) => ShowPending(), Dispatcher);

            Loaded += (_, _) =>
            {
                ShowPending();
                ScrollToEnd();
            };
            Closed += (_, _) =>
            {
                refreshTimer.Stop();
                Log.LogLineWritten -= Log_LogLineWritten;
            };
        }

        private void Log_LogLineWritten(string line)
        {
            lock (pendingSync)
            {
                while (pending.Count >= MAX_LINES)
                    pending.Dequeue();
                pending.Enqueue(line);
            }
        }

        private void ShowPending()
        {
            if (PauseAutoScrollCheckBox.IsChecked == true)
                return;

            List<LogLine> added;
            lock (pendingSync)
            {
                added = pending.Select(line => new LogLine(line)).ToList();
                pending.Clear();
            }
            if (added.Count == 0)
                return;

            foreach (LogLine line in added)
            {
                lines.Enqueue(line);
                if (IsShown(line))
                    shown.Add(line);
            }
            while (lines.Count > MAX_LINES)
            {
                LogLine old = lines.Dequeue();
                if (shown.Count > 0 && ReferenceEquals(shown[0], old))
                    shown.RemoveAt(0);
            }
            // Leave the list where the operator is reading.
            if (LogList.SelectedItems.Count == 0)
                ScrollToEnd();
        }

        private bool IsShown(LogLine line) => (int)line.Level >= LevelBox.SelectedIndex &&
            (FilterBox.Text.Length == 0 || line.Text.Contains(FilterBox.Text, StringComparison.CurrentCultureIgnoreCase));

        private void ScrollToEnd()
        {
            if (shown.Count > 0)
                LogList.ScrollIntoView(shown[^1]);
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsInitialized || LogList == null)
                return;
            shown.Clear();
            foreach (LogLine line in lines.Where(IsShown))
                shown.Add(line);
            ScrollToEnd();
        }

        private void PauseAutoScroll_Changed(object sender, RoutedEventArgs e)
        {
            ShowPending();
            if (PauseAutoScrollCheckBox.IsChecked != true)
                ScrollToEnd();
        }

        private void Copy_Click(object sender, RoutedEventArgs e) => CopyLines(shown);

        private void CopySelected_Executed(object sender, ExecutedRoutedEventArgs e) =>
            CopyLines(shown.Where(line => LogList.SelectedItems.Contains(line)));

        private void CopyLines(IEnumerable<LogLine> copied)
        {
            string text = string.Join(Environment.NewLine, copied.Select(line => line.Raw));
            if (text.Length == 0)
                return;
            try
            {
                Clipboard.SetDataObject(text, copy: true);
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                // Another application can hold the clipboard open.
                Log.WriteWarning($"Unable to copy the log: {ex.Message}");
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            lock (pendingSync)
                pending.Clear();
            lines.Clear();
            shown.Clear();
        }
    }
}
