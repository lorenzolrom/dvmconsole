// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*
*/

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using dvmconsole.Controls;
using MaterialDesignThemes.Wpf;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using DragEventArgs = System.Windows.DragEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListViewItem = System.Windows.Controls.ListViewItem;
using MenuItem = System.Windows.Controls.MenuItem;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace dvmconsole
{
    /// <summary>
    /// File > Edit Codeplug: a list of the open codeplug's parts, the chosen part's settings, and what is wrong with it.
    /// Card positions, patch members and tones aren't here: they are changed where they are used. What is edited is in
    /// <see cref="CodeplugEditor"/>, and unsaved changes are asked about before the window closes.
    /// </summary>
    public partial class CodeplugEditorWindow : Window
    {
        /// <summary>A line of the list of problems.</summary>
        private sealed record ProblemItem(CodeplugProblem Problem, bool Blocks)
        {
            public string Message => CodeplugEditor.Sentence(Problem.Message);
        }

        private readonly MainWindow console;
        private readonly CodeplugEditor editor;
        private readonly ObservableCollection<OutlineItem> outline = new();
        private readonly ObservableCollection<CardItem> cards = new();
        private List<EditorSection> sections = new();
        private List<EditorRow> tabRows = new(), cardRows = new();

        /// <summary>What the rows were made for. While that is the same they are only refreshed, so typing keeps its place.</summary>
        private (string Codeplug, EditorPage Page)? shownPage;
        private bool? shownStreams;
        private HashSet<Guid> shownCards;
        private bool isRefreshing;
        /// <summary>The codeplug that was just saved, until its next edit.</summary>
        private string savedEntry;

        private System.Windows.Point dragStart;
        private OutlineItem dragged;
        private EditorPage menuPage;

        internal CodeplugEditorWindow(MainWindow console, CodeplugEditor editor)
        {
            this.console = console;
            this.editor = editor;
            InitializeComponent();
            Outline.ItemsSource = outline;
            CardList.ItemsSource = cards;
            editor.Changed += Refresh;
            Closing += Window_Closing;
            Closed += (_, _) => editor.Changed -= Refresh;
            Refresh();
        }

        /// <summary>
        /// Something is being typed here, so a key that is also a PTT key must not transmit.
        /// </summary>
        internal bool IsTyping => IsActive && Keyboard.FocusedElement is TextBoxBase or PasswordBox;

        /*
        ** Showing the draft
        */

        private void Refresh()
        {
            if (isRefreshing)
                return;
            isRefreshing = true;
            try
            {
                bool isOpen = editor.Entry != null;
                StartPanel.Visibility = StartButtons.Visibility = Shown(!isOpen);
                EditorPanel.Visibility = Shown(isOpen);
                if (!isOpen)
                {
                    shownPage = null;
                    console.FillRecentCodeplugs(Recents);
                    RecentPanel.Visibility = Shown(Recents.Children.Count > 0);
                    StartError.Text = editor.Error;
                    StartError.Visibility = Shown(!string.IsNullOrEmpty(editor.Error));
                    return;
                }
                RefreshHeader();
                RefreshOutline();
                RefreshPage();
                RefreshFooter();
            }
            finally { isRefreshing = false; }
        }

        private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

        private void RefreshHeader()
        {
            NameText.Text = editor.Entry.Name;
            EditedText.Visibility = Shown(editor.IsDirty);
            UndoButton.IsEnabled = editor.CanUndo;
            RedoButton.IsEnabled = editor.CanRedo;
            // Revert is all there is for a new one.
            MoreButton.Visibility = Shown(!editor.IsUnsavedNew);
            MoreButton.ToolTip = editor.IsOpenInConsole ? "Duplicate, export or delete this codeplug." : "Show or delete this codeplug.";
        }

        private void RefreshOutline()
        {
            Follow(outline, OutlineItem.Build(editor), (left, right) => left.Is(right), (item, now) => item.Take(now));
            OutlineItem chosen = outline.FirstOrDefault(item => !item.IsHeading && item.Page == editor.Page);
            if (ReferenceEquals(Outline.SelectedItem, chosen))
                return;
            Outline.SelectedItem = chosen;
            if (chosen != null)
                Outline.ScrollIntoView(chosen);
        }

        private void RefreshPage()
        {
            bool isTab = editor.Page.Kind == EditorPageKind.Tab;
            PageScroll.Visibility = Shown(!isTab);
            TabPanel.Visibility = Shown(isTab);

            (string, EditorPage) page = (editor.Entry.Id, editor.Page);
            bool isNew = shownPage != page;
            if (isNew)
            {
                shownPage = page;
                shownCards = null;
                shownStreams = null;
                cards.Clear();
                sections = EditorPages.Build(editor, console.ShowGroupMembers);
                tabRows = isTab ? EditorPages.Tab(editor, editor.Page.Id) : new List<EditorRow>();
            }
            foreach (EditorSection section in sections)
                section.Refresh();
            foreach (EditorRow row in tabRows)
                row.Refresh();
            if (isNew)
            {
                PageSections.ItemsSource = sections;
                PageScroll.ScrollToTop();
                TabName.Content = tabRows.ElementAtOrDefault(0);
                TabColor.Content = tabRows.ElementAtOrDefault(1);
                TabTextColor.Content = tabRows.ElementAtOrDefault(2);
            }
            if (isTab)
                RefreshCards();
        }

        private void CardList_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
                FitColumns();
        }

        /// <summary>Gives the room the other columns leave to the name, or to a web stream's address.</summary>
        private void FitColumns()
        {
            if (CardList.View is not GridView view || CardList.ActualWidth <= 0)
                return;
            GridViewColumn wide = view.Columns[shownStreams == true ? 1 : 0];
            double others = view.Columns.Where(column => column != wide).Sum(column => column.ActualWidth > 0 ? column.ActualWidth : column.Width);
            wide.Width = Math.Max(120, CardList.ActualWidth - others - SystemParameters.VerticalScrollBarWidth - 20);
        }

        /// <summary>
        /// The table of a tab's channels or web streams, and the settings of the selected ones beside it.
        /// </summary>
        private void RefreshCards()
        {
            YamlItem tab = editor.Draft.Find(editor.Page.Id);
            bool streams = editor.ShowsStreams;
            ChannelsHalf.Content = $"Channels ({CodeplugDocument.Channels(tab).Count})";
            StreamsHalf.Content = $"Web Streams ({CodeplugDocument.Streams(tab).Count})";
            ChannelsHalf.IsChecked = !streams;
            StreamsHalf.IsChecked = streams;
            if (shownStreams != streams)
            {
                shownStreams = streams;
                cards.Clear();
                CardList.View = (ViewBase)FindResource(streams ? "StreamColumns" : "ChannelColumns");
                System.Windows.Automation.AutomationProperties.SetName(CardList, streams ? "Web Streams" : "Channels");
                AddCardButton.ToolTip = streams ? "Add a web stream." : "Add a channel like the selected one, or the last.";
                FitColumns();
            }

            Follow(cards, CardItem.Build(editor), (left, right) => left.Id == right.Id, (item, now) => item.Take(now));
            if (!editor.Cards.SetEquals(CardList.SelectedItems.Cast<CardItem>().Select(card => card.Id)))
            {
                CardList.SelectedItems.Clear();
                foreach (CardItem card in cards.Where(card => editor.Cards.Contains(card.Id)))
                    CardList.SelectedItems.Add(card);
                if (CardList.SelectedItem != null)
                    CardList.ScrollIntoView(CardList.SelectedItem);
            }

            bool any = editor.Cards.Count > 0;
            MoveUpButton.IsEnabled = editor.CanMoveCards(-1);
            MoveDownButton.IsEnabled = editor.CanMoveCards(1);
            SendButton.IsEnabled = any && editor.Draft.Zones.Count > 1;
            DeleteCardsButton.IsEnabled = any;

            bool isNew = shownCards?.SetEquals(editor.Cards) != true;
            if (isNew)
            {
                shownCards = editor.Cards.ToHashSet();
                cardRows = EditorPages.Cards(editor);
            }
            foreach (EditorRow row in cardRows)
                row.Refresh();
            if (isNew)
            {
                CardRows.ItemsSource = cardRows;
                CardScroll.ScrollToTop();
            }
            CardScroll.Visibility = Shown(any);
            NoCardsText.Visibility = Shown(!any);
            NoCardsText.Text = cards.Count > 0 ? "Select one or more rows to change them." : $"Add {(streams ? "a web stream" : "a channel")} to this tab.";
        }

        private void RefreshFooter()
        {
            ErrorText.Text = editor.Error;
            ErrorPanel.Visibility = Shown(!string.IsNullOrEmpty(editor.Error));

            int errors = editor.Errors.Count(), warnings = editor.Problems.Count - errors;
            string next = editor.FirstSteps;
            bool lists = editor.Problems.Count > 0 && next == null;
            ProblemsPanel.Visibility = Shown(lists && editor.ShowsProblems);
            List<ProblemItem> problems = lists && editor.ShowsProblems ? editor.Problems.Select(problem => new ProblemItem(problem, editor.Blocks(problem))).ToList() : new List<ProblemItem>();
            if (ProblemsList.ItemsSource is not List<ProblemItem> shown || !shown.SequenceEqual(problems))
                ProblemsList.ItemsSource = problems;

            static string Count(int count, string what) => count == 0 ? null : $"{count} {what}{(count == 1 ? string.Empty : "s")}";
            ProblemsText.Text = lists ? string.Join(", ", new[] { Count(errors, "error"), Count(warnings, "warning") }.Where(text => text != null)) : next ?? "No problems found";
            ProblemsIcon.Kind = !lists ? next == null ? PackIconKind.CheckCircleOutline : PackIconKind.InformationOutline : errors > 0 ? PackIconKind.AlertOctagon : PackIconKind.Alert;
            ProblemsButton.SetResourceReference(ForegroundProperty, !lists ? "MaterialDesignBody" : errors > 0 ? "ConsoleIconRed" : "ConsoleIconAmber");
            ProblemsButton.IsHitTestVisible = ProblemsButton.Focusable = lists;
            ProblemsButton.ToolTip = !lists ? null : errors > 0 ? "Errors must be corrected before saving." : "Loads with warnings.";

            bool isOpen = editor.IsOpenInConsole;
            ReconnectNote.Visibility = Shown(editor.IsDirty && isOpen && errors == 0);
            if (editor.IsDirty || savedEntry != editor.Entry.Id)
                savedEntry = null;
            SavedText.Visibility = Shown(savedEntry != null);
            RevertButton.IsEnabled = editor.IsDirty || editor.IsUnsavedNew || !string.IsNullOrEmpty(editor.Error);
            RevertButton.ToolTip = editor.IsUnsavedNew ? "Give up this new codeplug." : "Go back to the saved codeplug.";
            SaveButton.Content = isOpen ? "Save" : "Save and Open";
            SaveButton.IsEnabled = CanSave;
            SaveButton.ToolTip = isOpen ? "Save the changes and reconnect to every FNE system with them. (Ctrl+S)" : "Save and open, replacing the current codeplug. (Ctrl+S)";
        }

        private bool CanSave => editor.Entry != null && !editor.Errors.Any() && (editor.IsDirty || !editor.IsOpenInConsole);

        /// <summary>
        /// Makes a shown list the same as a new one, keeping the items that are still there, and with them the selection and
        /// the place it is scrolled to.
        /// </summary>
        private static void Follow<T>(ObservableCollection<T> shown, List<T> now, Func<T, T, bool> same, Action<T, T> take)
        {
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                // Mostly nothing was added or removed, so the same place is looked at first.
                T item = shown[i];
                if (!(i < now.Count && same(item, now[i])) && !now.Exists(other => same(item, other)))
                    shown.RemoveAt(i);
            }
            for (int i = 0; i < now.Count; i++)
            {
                int at = i;
                while (at < shown.Count && !same(shown[at], now[i]))
                    at++;
                if (at == shown.Count)
                    shown.Insert(i, now[i]);
                else
                {
                    if (at != i)
                        shown.Move(at, i);
                    take(shown[i], now[i]);
                }
            }
        }

        /// <summary>
        /// Patch members may have been changed in Groups meanwhile.
        /// </summary>
        private void Window_Activated(object sender, EventArgs e) => Refresh();

        /*
        ** The buttons at the top and bottom
        */

        private void OpenCodeplug_Click(object sender, RoutedEventArgs e) => console.OpenCodeplug_Click(sender, e);
        private void NewCodeplug_Click(object sender, RoutedEventArgs e) => console.NewCodeplug_Click(sender, e);
        private void Undo_Click(object sender, RoutedEventArgs e) => editor.Undo();
        private void Redo_Click(object sender, RoutedEventArgs e) => editor.Redo();
        private void Revert_Click(object sender, RoutedEventArgs e) => console.RevertEditedCodeplug();
        private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

        private async Task SaveAsync()
        {
            if (!CanSave)
                return;
            await console.SaveEditedCodeplugAsync();
            if (editor.Entry != null && editor.IsOpenInConsole && !editor.IsDirty && string.IsNullOrEmpty(editor.Error))
            {
                savedEntry = editor.Entry.Id;
                Refresh();
            }
        }

        /// <summary>
        /// Unsaved changes are asked about first. Saving takes a moment, so the window closes after that.
        /// </summary>
        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (e.Cancel || console.IsEnding || !editor.IsDirty)
                return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(async () =>
            {
                if (await console.MayCloseEditorAsync())
                    Close();
            });
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (editor.Entry == null)
                return;
            switch (Keyboard.Modifiers, e.Key)
            {
                case (ModifierKeys.Control, Key.S):
                    _ = SaveAsync();
                    break;
                case (ModifierKeys.Control, Key.Z):
                    editor.Undo();
                    break;
                case (ModifierKeys.Control, Key.Y):
                case (ModifierKeys.Control | ModifierKeys.Shift, Key.Z):
                    editor.Redo();
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        private void More_Click(object sender, RoutedEventArgs e)
        {
            CodeplugEntry entry = editor.Entry;
            if (entry == null)
                return;
            var menu = new ContextMenu();
            if (editor.IsOpenInConsole)
            {
                var duplicate = new MenuItem { Header = "_Duplicate" };
                duplicate.Click += async (_, _) => await console.DuplicateCodeplugAsync(entry);
                menu.Items.Add(duplicate);
                var export = new MenuItem { Header = "_Export" };
                foreach (MenuItem item in console.ExportItems(() => entry))
                    export.Items.Add(item);
                menu.Items.Add(export);
            }
            var show = new MenuItem { Header = "_Show in Explorer" };
            show.Click += (_, _) => ShowInExplorer(entry);
            menu.Items.Add(show);
            menu.Items.Add(new Separator());
            var delete = new MenuItem { Header = "_Move to Recycle Bin..." };
            delete.Click += async (_, _) => await console.DeleteCodeplugAsync(entry);
            menu.Items.Add(delete);
            OpenBelow(menu, MoreButton);
        }

        private static void OpenBelow(ContextMenu menu, UIElement button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void ShowInExplorer(CodeplugEntry entry)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{entry.CodeplugPath}\"") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log.WriteWarning($"Unable to show a codeplug in Explorer: {ex.Message}");
                editor.Error = "Explorer can't be opened.";
                editor.RaiseChanged();
            }
        }

        private void DismissError_Click(object sender, RoutedEventArgs e)
        {
            editor.Error = null;
            editor.RaiseChanged();
        }

        private void Problems_Click(object sender, RoutedEventArgs e)
        {
            editor.ShowsProblems = !editor.ShowsProblems;
            editor.RaiseChanged();
        }

        private void Problem_Click(object sender, RoutedEventArgs e)
        {
            if (Row<ProblemItem>(sender) is ProblemItem item)
                editor.Show(item.Problem);
        }

        private static T Row<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

        /*
        ** The list on the left
        */

        private void Outline_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isRefreshing)
                return;
            if (Outline.SelectedItem is OutlineItem { IsHeading: false } item)
                editor.Show(item.Page);
            else
                Refresh();   // something is always chosen
        }

        private void AddRecord_Click(object sender, RoutedEventArgs e)
        {
            if (Row<OutlineItem>(sender)?.Adds is EditorPageKind kind)
                editor.Add(kind);
        }

        private void Outline_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (Row<OutlineItem>(e.OriginalSource) is { IsRecord: true } item)
                menuPage = item.Page;
            else
                e.Handled = true;
        }

        private void DuplicateRecord_Click(object sender, RoutedEventArgs e) => editor.Duplicate(menuPage);
        private void DeleteRecord_Click(object sender, RoutedEventArgs e)
        {
            YamlItem record = editor.Draft.Find(menuPage.Id);
            if (record == null)
                return;
            bool holdsCards = menuPage.Kind == EditorPageKind.Tab && CodeplugDocument.Channels(record).Count + CodeplugDocument.Streams(record).Count > 0;
            string what = menuPage.Kind switch { EditorPageKind.System => "FNE system", EditorPageKind.Tab => "tab", _ => "group" };
            if (ConfirmWindow.Ask(this, $"Delete {what} \"{OutlineItem.NameOf(record)}\"{(holdsCards ? " and everything on it" : string.Empty)}?", null, "Delete"))
                editor.Delete(menuPage);
        }

        private void Outline_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            dragStart = e.GetPosition(Outline);
            dragged = Row<OutlineItem>(e.OriginalSource) is { IsRecord: true } item ? item : null;
        }

        private void Outline_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || dragged == null)
                return;
            Vector moved = e.GetPosition(Outline) - dragStart;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            OutlineItem item = dragged;
            dragged = null;
            try { DragDrop.DoDragDrop(Outline, item, System.Windows.DragDropEffects.Move); }
            finally { DropLine.Visibility = Visibility.Collapsed; }
        }

        /// <summary>
        /// Where something dropped now would go among the others of its kind.
        /// </summary>
        /// <returns>The one it goes in front of, or null for the end, and where that is on screen.</returns>
        private (Guid? Before, double Y) DropPlace(OutlineItem item, DragEventArgs e)
        {
            double end = 0;
            foreach (OutlineItem other in outline.Where(other => other.IsRecord && other.Page.Kind == item.Page.Kind))
            {
                // One scrolled out of view may have no row.
                if (Outline.ItemContainerGenerator.ContainerFromItem(other) is not ListBoxItem row)
                    continue;
                double top = row.TranslatePoint(new System.Windows.Point(), Outline).Y;
                if (e.GetPosition(row).Y < row.ActualHeight / 2)
                    return (other.Page.Id, top);
                end = top + row.ActualHeight;
            }
            return (null, end);
        }

        private void Outline_DragOver(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetData(typeof(OutlineItem)) is not OutlineItem item)
            {
                e.Effects = System.Windows.DragDropEffects.None;
                return;
            }
            e.Effects = System.Windows.DragDropEffects.Move;
            DropLine.Margin = new Thickness(10, Math.Clamp(DropPlace(item, e).Y - 1, 0, Math.Max(0, Outline.ActualHeight - 2)), 10, 0);
            DropLine.Visibility = Visibility.Visible;
        }

        private void Outline_DragLeave(object sender, DragEventArgs e) => DropLine.Visibility = Visibility.Collapsed;

        private void Outline_Drop(object sender, DragEventArgs e)
        {
            DropLine.Visibility = Visibility.Collapsed;
            if (e.Data.GetData(typeof(OutlineItem)) is OutlineItem item && outline.Contains(item))
                editor.Move(item.Page, DropPlace(item, e).Before);
        }

        /// <summary>
        /// Alt+Up and Alt+Down move the chosen one, as in Tab Manager.
        /// </summary>
        private void Outline_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers != ModifierKeys.Alt || key is not (Key.Up or Key.Down) || Outline.SelectedItem is not OutlineItem { IsRecord: true } item)
                return;
            e.Handled = true;
            List<Guid> ids = CodeplugEditor.Records(editor.Draft, item.Page.Kind).Select(record => record.Id).ToList();
            int from = ids.IndexOf(item.Page.Id);
            if (key == Key.Up ? from <= 0 : from < 0 || from == ids.Count - 1)
                return;
            int before = key == Key.Up ? from - 1 : from + 2;
            editor.Move(item.Page, before < ids.Count ? ids[before] : null);
        }

        /*
        ** Fields
        */

        /// <summary>
        /// Scrolls the page rather than changing the setting the mouse happens to be over.
        /// </summary>
        private void Choice_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is not ComboBox { IsDropDownOpen: false } box)
                return;
            e.Handled = true;
            (VisualTreeHelper.GetParent(box) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = box });
        }

        private void RowButton_Click(object sender, RoutedEventArgs e) => Row<ButtonRow>(sender)?.Press();

        private void Name_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            Rename_Click(sender, e);
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            if (Row<NameRow>(sender) is not { CanRename: true } row)
                return;
            row.Rename();
            console.CodeplugRenamed();
        }

        private void ChooseKeyFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose an encrypted key container. It is copied into the codeplug's folder.",
                Filter = "Key containers (*.ekc)|*.ekc|All Files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) == true)
                editor.UseKeyFile(dialog.FileName);
        }

        private void ChooseColor_Click(object sender, RoutedEventArgs e)
        {
            if (Row<ColorRow>(sender) is not ColorRow row)
                return;
            Color color = SwatchBrushConverter.Read(row.Text) is SolidColorBrush brush ? brush.Color : Colors.Gray;
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B) };
            if (dialog.ShowDialog(new Handle(this)) == System.Windows.Forms.DialogResult.OK)
                row.Text = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        }

        private void ClearColor_Click(object sender, RoutedEventArgs e)
        {
            if (Row<ColorRow>(sender) is ColorRow row)
                row.Text = string.Empty;
        }

        /// <summary>This window, for a Windows Forms dialog.</summary>
        private sealed class Handle(Window window) : System.Windows.Forms.IWin32Window
        {
            IntPtr System.Windows.Forms.IWin32Window.Handle { get; } = new WindowInteropHelper(window).Handle;
        }

        /*
        ** A tab's channels and web streams
        */

        private void ShowChannels_Click(object sender, RoutedEventArgs e) => editor.ShowStreams(false);
        private void ShowStreams_Click(object sender, RoutedEventArgs e) => editor.ShowStreams(true);
        private void AddCard_Click(object sender, RoutedEventArgs e) => editor.AddCard();
        private void MoveUp_Click(object sender, RoutedEventArgs e) => editor.MoveCards(-1);
        private void MoveDown_Click(object sender, RoutedEventArgs e) => editor.MoveCards(1);
        private void DeleteCards_Click(object sender, RoutedEventArgs e) => DeleteCards();

        private void DeleteCards()
        {
            if (editor.Cards.Count == 0)
                return;
            string what = editor.ShowsStreams ? "web stream" : "channel";
            string which = editor.Cards.Count == 1 && editor.Draft.Find(editor.Cards.First()) is YamlItem card
                ? $"{what} \"{OutlineItem.NameOf(card)}\"" : $"{editor.Cards.Count} {what}{(editor.Cards.Count == 1 ? string.Empty : "s")}";
            if (ConfirmWindow.Ask(this, $"Delete {which}?", null, "Delete"))
                editor.DeleteCards();
        }

        private void Send_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            foreach (YamlItem tab in editor.Draft.Zones.Where(zone => zone.Id != editor.Page.Id))
            {
                // A TextBlock keeps an underscore in a name from becoming an access key.
                var item = new MenuItem { Header = new TextBlock { Text = OutlineItem.NameOf(tab) } };
                item.Click += (_, _) => editor.SendCards(tab.Id);
                menu.Items.Add(item);
            }
            OpenBelow(menu, SendButton);
        }

        private void CardList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!isRefreshing)
                editor.Select(CardList.SelectedItems.Cast<CardItem>().Select(card => card.Id));
        }

        private void CardList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || e.OriginalSource is not ListViewItem)
                return;
            e.Handled = true;
            DeleteCards();
        }
    }

    /// <summary>
    /// The color a setting names, as the console reads it. Without one it is the console's usual color, or gray when the
    /// parameter says "none".
    /// </summary>
    public sealed class SwatchBrushConverter : IValueConverter
    {
        internal static Brush Read(string color)
        {
            if (string.IsNullOrWhiteSpace(color))
                return null;
            try { return (Brush)new BrushConverter().ConvertFrom(color.Trim()); }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException) { return null; }
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            Read(value as string) ?? (Equals(parameter, "none") ? System.Windows.Media.Brushes.Gray : ChannelBox.BLUE_GRADIENT);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>
    /// Lets the text of a PasswordBox be bound.
    /// </summary>
    public static class SecretText
    {
        /// <summary>It starts as null, so that the first value always arrives, also an empty one.</summary>
        public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached("Value", typeof(string), typeof(SecretText),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, ValueChanged));

        public static string GetValue(DependencyObject box) => (string)box.GetValue(ValueProperty);
        public static void SetValue(DependencyObject box, string value) => box.SetValue(ValueProperty, value);

        private static void ValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not PasswordBox box)
                return;
            box.PasswordChanged -= PasswordChanged;
            // Setting the same text would put the cursor at the start.
            string text = e.NewValue as string ?? string.Empty;
            if (box.Password != text)
                box.Password = text;
            box.PasswordChanged += PasswordChanged;
        }

        private static void PasswordChanged(object sender, RoutedEventArgs e)
        {
            var box = (PasswordBox)sender;
            box.SetCurrentValue(ValueProperty, box.Password);
        }
    }
}
