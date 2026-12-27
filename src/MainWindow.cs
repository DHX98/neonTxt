using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NeonTxt
{
    public class MainWindow : Window
    {
        private AppSettings _settings;
        private ThemePalette _theme;
        private NoteStore _store;
        private FileSystemWatcher _watcher;

        private readonly DispatcherTimer _autoSaveTimer;
        private readonly DispatcherTimer _fsRefreshTimer;
        private readonly DispatcherTimer _searchDebounceTimer;
        private readonly DispatcherTimer _cursorThrottleTimer;
        private readonly object _diskWriteLock = new object();

        private List<NoteItem> _allNotes = new List<NoteItem>();
        private List<string> _availableCategories = new List<string>();
        private List<string> _availableDates = new List<string>();

        private string _indexMode = "category";
        private string _activeBucket = "all";
        private string _activeCategory = "全部分类";
        private string _activeDate = "全部日期";
        private string _activeDateRange = "all";

        private string _currentFilePath = null;
        private NoteItem _currentNoteMeta = null;
        private string _lastSavedText = string.Empty;
        private int _cachedCharCount = 0;
        private bool _isExternalFile = false;
        private bool _isDirty = false;
        private bool _suppressTextChanged = false;
        private bool _isArchiving = false;
        private bool _scrollBarsApplied = false;
        private int _scanGeneration = 0;

        // Self-write suppression prevents FileSystemWatcher from redundantly rescanning our own save
        private string _lastSelfWritePath = null;
        private int _lastSelfWriteTick = 0;

        // Top Header
        private Border _headerBorder;
        private Ellipse _brandDot;
        private TextBlock _brandText;
        private Button _btnSidebar;
        private Button _btnNew;
        private Button _btnOpen;
        private Button _btnFolders;
        private Button _btnTheme;
        private Button _btnSettings;
        private Button _btnAiArchive;
        private TextBlock _aiBtnLabel;

        // Sidebar
        private Border _sidebarBorder;
        private ColumnDefinition _sidebarCol;
        private ColumnDefinition _splitterCol;
        private GridSplitter _splitter;
        private Border _searchContainer;
        private TextBlock _searchIcon;
        private TextBox _searchBox;
        private TextBlock _searchPlaceholder;
        private Button _clearSearchBtn;

        private Border _segmentTrack;
        private Button _btnModeCategory;
        private Button _btnModeDate;

        private StackPanel _categoryFilterPanel;
        private StackPanel _dateFilterPanel;
        private Button _btnBucketAll;
        private Button _btnBucketInbox;
        private Button _btnBucketArchive;
        private Button _btnBucketDigests;
        private Button _btnCategoryDropdown;

        private Button _btnDateAll;
        private Button _btnDateToday;
        private Button _btnDateWeek;
        private Button _btnDateDropdown;

        private TextBlock _listCountLabel;
        private ListBox _noteList;
        private TextBlock _emptyListHint;

        // Editor Side
        private Grid _editorPane;
        private Border _externalBanner;
        private TextBlock _externalBannerText;
        private Button _btnAdoptMove;
        private Button _btnAdoptCopy;
        private Button _btnDismissBanner;

        private Border _findBar;
        private Border _findInputWrap;
        private Border _replaceInputWrap;
        private TextBox _findBox;
        private TextBox _replaceBox;
        private TextBlock _findStatusText;
        private TextBlock _findLabel;
        private TextBlock _replaceLabel;

        private Border _docHeaderWrap;
        private Ellipse _docStatusDot;
        private TextBlock _docCategoryLabel;
        private TextBlock _docTitleLabel;
        private TextBlock _docMetaRight;
        private Border _docHeaderHairline;

        private TextBox _editor;
        private TextBlock _editorPlaceholder;

        // Minimal Footer
        private Border _footerBorder;
        private Ellipse _footerSaveDot;
        private TextBlock _statusSaveText;
        private TextBlock _statusPathText;
        private Button _btnFooterFont;
        private Button _btnFooterWrap;
        private TextBlock _statusCursorText;
        private TextBlock _statusInboxText;

        public MainWindow(string initialFilePath)
        {
            _settings = AppSettings.Load();
            _theme = _settings.Theme == "Light" ? ThemePalette.CreateLight() : ThemePalette.CreateDark();
            _indexMode = _settings.IndexMode == "date" ? "date" : "category";
            _store = new NoteStore(_settings.NotesRoot);

            Title = "neonTxt";
            Width = _settings.WindowWidth;
            Height = _settings.WindowHeight;
            MinWidth = 680;
            MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = MinimalControls.UiFont;
            AllowDrop = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _autoSaveTimer.Tick += delegate
            {
                _autoSaveTimer.Stop();
                SaveCurrentDocument(false, true);
            };

            _fsRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _fsRefreshTimer.Tick += delegate
            {
                _fsRefreshTimer.Stop();
                RefreshNoteListAsync();
            };

            _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _searchDebounceTimer.Tick += delegate
            {
                _searchDebounceTimer.Stop();
                ApplySearchAndFilter();
            };

            _cursorThrottleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _cursorThrottleTimer.Tick += delegate
            {
                _cursorThrottleTimer.Stop();
                UpdateStatusCursorOnly();
            };

            BuildLayout();
            ApplyTheme(false);
            SyncIndexModeVisibility();
            SetupShortcuts();

            SourceInitialized += delegate { ThemePalette.ApplyWindowTitleBarTheme(this, _theme.IsDark); };

            // File-first instant startup: show editor immediately, run disk scan + watcher + scrollbar XAML off critical path!
            Loaded += delegate
            {
                if (!string.IsNullOrWhiteSpace(initialFilePath))
                {
                    OpenFileSmart(initialFilePath);
                }
                else
                {
                    StartNewManagedDraft();
                }

                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    if (!_scrollBarsApplied)
                    {
                        MinimalControls.ApplyMinimalScrollBars(this, _theme);
                        _scrollBarsApplied = true;
                    }
                    SetupFileWatcher();
                    RefreshNoteListAsync();
                }));
            };
            Closing += OnWindowClosing;
            DragOver += OnDragOver;
            Drop += OnDropFiles;
        }

        public void HandleExternalActivation(string payload)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                Topmost = true;
                Topmost = false;
                Focus();

                if (string.IsNullOrEmpty(payload) || payload == "__NEW__")
                {
                    StartNewManagedDraft();
                }
                else
                {
                    OpenFileSmart(payload);
                }
            }));
        }

        private void BuildLayout()
        {
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // === 1. Minimalist Top Header (46px) ===
            _headerBorder = new Border
            {
                Height = 46,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 0, 14, 0)
            };
            DockPanel headerDock = new DockPanel { LastChildFill = false };

            StackPanel leftCluster = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _btnSidebar = MinimalControls.CreateGhostIconButton("\uE700", "展开 / 收起侧边栏 (Ctrl+B)", _theme);
            _btnSidebar.Click += delegate { ToggleSidebar(); };
            leftCluster.Children.Add(_btnSidebar);

            _btnNew = MinimalControls.CreateGhostIconButton("\uE710", "新建空白笔记 (Ctrl+N)", _theme);
            _btnNew.Margin = new Thickness(4, 0, 0, 0);
            _btnNew.Click += delegate { StartNewManagedDraft(); };
            leftCluster.Children.Add(_btnNew);

            StackPanel brandStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            _brandDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
            _brandText = new TextBlock
            {
                Text = "neonTxt",
                FontFamily = MinimalControls.DisplayFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandStack.Children.Add(_brandDot);
            brandStack.Children.Add(_brandText);
            leftCluster.Children.Add(brandStack);

            DockPanel.SetDock(leftCluster, Dock.Left);
            headerDock.Children.Add(leftCluster);

            StackPanel rightCluster = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            StackPanel aiContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            aiContent.Children.Add(new TextBlock
            {
                Text = "✦",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 1)
            });
            _aiBtnLabel = new TextBlock
            {
                Text = "AI 归档",
                FontFamily = MinimalControls.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            aiContent.Children.Add(_aiBtnLabel);

            _btnAiArchive = new Button
            {
                Content = aiContent,
                ToolTip = "调用 Antigravity 双索引分类归档（点击先弹额度确认窗）",
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            _btnAiArchive.Click += delegate { TriggerAiArchiveWithConfirm(); };
            rightCluster.Children.Add(_btnAiArchive);

            _btnOpen = MinimalControls.CreateGhostIconButton("\uE8E5", "打开本地文件 (Ctrl+O)", _theme);
            _btnOpen.Margin = new Thickness(10, 0, 0, 0);
            _btnOpen.Click += delegate { OpenFileDialogAndLoad(); };
            rightCluster.Children.Add(_btnOpen);

            _btnFolders = MinimalControls.CreateGhostIconButton("\uE8B7", "打开分类 / 日期归档目录", _theme);
            _btnFolders.Margin = new Thickness(2, 0, 0, 0);
            _btnFolders.Click += delegate { ShowFolderQuickMenu(); };
            rightCluster.Children.Add(_btnFolders);

            _btnTheme = MinimalControls.CreateGhostIconButton("\uE793", "切换深色 / 暖纸浅色主题", _theme);
            _btnTheme.Margin = new Thickness(2, 0, 0, 0);
            _btnTheme.Click += delegate { ToggleTheme(); };
            rightCluster.Children.Add(_btnTheme);

            _btnSettings = MinimalControls.CreateGhostIconButton("\uE713", "偏好设置与 .txt 默认关联", _theme);
            _btnSettings.Margin = new Thickness(2, 0, 0, 0);
            _btnSettings.Click += delegate { OpenSettingsDialog(); };
            rightCluster.Children.Add(_btnSettings);

            DockPanel.SetDock(rightCluster, Dock.Right);
            headerDock.Children.Add(rightCluster);

            _headerBorder.Child = headerDock;
            Grid.SetRow(_headerBorder, 0);
            root.Children.Add(_headerBorder);

            // === 2. Body Split ===
            Grid body = new Grid();
            _sidebarCol = new ColumnDefinition
            {
                Width = _settings.SidebarVisible ? new GridLength(_settings.SidebarWidth) : new GridLength(0),
                MinWidth = _settings.SidebarVisible ? 225 : 0,
                MaxWidth = 520
            };
            _splitterCol = new ColumnDefinition { Width = _settings.SidebarVisible ? new GridLength(3) : new GridLength(0) };
            ColumnDefinition editorCol = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
            body.ColumnDefinitions.Add(_sidebarCol);
            body.ColumnDefinitions.Add(_splitterCol);
            body.ColumnDefinitions.Add(editorCol);

            // === Left Sidebar ===
            _sidebarBorder = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
            Grid sideGrid = new Grid { Margin = new Thickness(12, 12, 12, 8) };
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _searchContainer = new Border
            {
                Height = 34,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 6, 0),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _searchIcon = new TextBlock
            {
                Text = "\uE721",
                FontFamily = MinimalControls.IconFont,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0)
            };
            Grid.SetColumn(_searchIcon, 0);
            searchGrid.Children.Add(_searchIcon);

            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += delegate
            {
                bool hasText = !string.IsNullOrEmpty(_searchBox.Text);
                _searchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
                _clearSearchBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;

                if (_allNotes.Count <= 150)
                {
                    ApplySearchAndFilter();
                }
                else
                {
                    _searchDebounceTimer.Stop();
                    _searchDebounceTimer.Start();
                }
            };
            _searchBox.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Down && _noteList.Items.Count > 0)
                {
                    _noteList.SelectedIndex = 0;
                    _noteList.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && _noteList.Items.Count > 0)
                {
                    _searchDebounceTimer.Stop();
                    ApplySearchAndFilter();
                    SearchResult first = _noteList.Items.Count > 0 ? (_noteList.Items[0] as SearchResult) : null;
                    if (first != null) OpenManagedNoteItem(first.Item);
                    _editor.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    _searchBox.Text = "";
                    _editor.Focus();
                    e.Handled = true;
                }
            };
            Grid.SetColumn(_searchBox, 1);
            searchGrid.Children.Add(_searchBox);

            _searchPlaceholder = new TextBlock
            {
                Text = "搜索标题、拼音或正文…",
                FontSize = 12,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_searchPlaceholder, 1);
            searchGrid.Children.Add(_searchPlaceholder);

            _clearSearchBtn = MinimalControls.CreateGhostIconButton("\uE711", "清空搜索", _theme);
            _clearSearchBtn.Width = 22;
            _clearSearchBtn.Height = 22;
            _clearSearchBtn.Visibility = Visibility.Collapsed;
            _clearSearchBtn.Click += delegate { _searchBox.Text = ""; _searchBox.Focus(); };
            Grid.SetColumn(_clearSearchBtn, 2);
            searchGrid.Children.Add(_clearSearchBtn);

            _searchContainer.Child = searchGrid;
            Grid.SetRow(_searchContainer, 0);
            sideGrid.Children.Add(_searchContainer);

            // Segmented Control: [按分类] | [按日期]
            _segmentTrack = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 10)
            };
            System.Windows.Controls.Primitives.UniformGrid segGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Rows = 1 };
            _btnModeCategory = new Button
            {
                Content = "按分类",
                Height = 26,
                BorderThickness = new Thickness(0),
                FontSize = 12,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            _btnModeCategory.Click += delegate { SwitchIndexMode("category"); };

            _btnModeDate = new Button
            {
                Content = "按日期",
                Height = 26,
                BorderThickness = new Thickness(0),
                FontSize = 12,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            _btnModeDate.Click += delegate { SwitchIndexMode("date"); };

            segGrid.Children.Add(_btnModeCategory);
            segGrid.Children.Add(_btnModeDate);
            _segmentTrack.Child = segGrid;
            Grid.SetRow(_segmentTrack, 1);
            sideGrid.Children.Add(_segmentTrack);

            // Subtle Filter Strip
            StackPanel filterHost = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };

            _categoryFilterPanel = new StackPanel();
            StackPanel bucketRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _btnBucketAll = MakeQuietTab("全部", "all", true);
            _btnBucketInbox = MakeQuietTab("待归档", "inbox", true);
            _btnBucketArchive = MakeQuietTab("已归档", "archive", true);
            _btnBucketDigests = MakeQuietTab("总结", "digests", true);
            bucketRow.Children.Add(_btnBucketAll);
            bucketRow.Children.Add(_btnBucketInbox);
            bucketRow.Children.Add(_btnBucketArchive);
            bucketRow.Children.Add(_btnBucketDigests);
            _categoryFilterPanel.Children.Add(bucketRow);

            _btnCategoryDropdown = MinimalControls.CreateSubtleDropdownButton("全部分类", _theme);
            _btnCategoryDropdown.Click += delegate { OpenCategoryMenu(); };
            _categoryFilterPanel.Children.Add(_btnCategoryDropdown);
            filterHost.Children.Add(_categoryFilterPanel);

            _dateFilterPanel = new StackPanel { Visibility = Visibility.Collapsed };
            StackPanel dateRangeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _btnDateAll = MakeQuietTab("全部", "all", false);
            _btnDateToday = MakeQuietTab("今天", "today", false);
            _btnDateWeek = MakeQuietTab("近 7 天", "week", false);
            dateRangeRow.Children.Add(_btnDateAll);
            dateRangeRow.Children.Add(_btnDateToday);
            dateRangeRow.Children.Add(_btnDateWeek);
            _dateFilterPanel.Children.Add(dateRangeRow);

            _btnDateDropdown = MinimalControls.CreateSubtleDropdownButton("全部日期", _theme);
            _btnDateDropdown.Click += delegate { OpenDateMenu(); };
            _dateFilterPanel.Children.Add(_btnDateDropdown);
            filterHost.Children.Add(_dateFilterPanel);

            _listCountLabel = new TextBlock
            {
                Text = "0 篇笔记",
                FontSize = 11,
                Margin = new Thickness(4, 8, 2, 0)
            };
            filterHost.Children.Add(_listCountLabel);

            Grid.SetRow(filterHost, 2);
            sideGrid.Children.Add(filterHost);

            // Virtualized Borderless Editorial Note List (120 FPS even with 5,000+ notes)
            Grid listHost = new Grid();
            _noteList = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_noteList, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(_noteList, true);
            VirtualizingStackPanel.SetIsVirtualizing(_noteList, true);
            VirtualizingStackPanel.SetVirtualizationMode(_noteList, VirtualizationMode.Recycling);

            _noteList.SelectionChanged += delegate
            {
                SearchResult sr = _noteList.SelectedItem as SearchResult;
                if (sr != null && !string.Equals(_currentFilePath, sr.Item.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    OpenManagedNoteItem(sr.Item);
                }
            };
            _noteList.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { _editor.Focus(); e.Handled = true; }
            };
            _noteList.ContextMenuOpening += delegate { RebuildNoteListContextMenu(); };
            listHost.Children.Add(_noteList);

            _emptyListHint = new TextBlock
            {
                Text = "暂无笔记\n在右侧直接输入即自动保存",
                FontSize = 11.5,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 48),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            listHost.Children.Add(_emptyListHint);
            Grid.SetRow(listHost, 3);
            sideGrid.Children.Add(listHost);

            _sidebarBorder.Child = sideGrid;
            Grid.SetColumn(_sidebarBorder, 0);
            body.Children.Add(_sidebarBorder);

            _splitter = new GridSplitter
            {
                Width = 3,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeWE
            };
            _splitter.DragCompleted += delegate
            {
                if (_sidebarCol.ActualWidth >= 210)
                {
                    _settings.SidebarWidth = _sidebarCol.ActualWidth;
                    _settings.Save();
                }
            };
            Grid.SetColumn(_splitter, 1);
            body.Children.Add(_splitter);

            // === Right Writing Canvas ===
            _editorPane = new Grid();
            Grid editorPane = _editorPane;
            editorPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            editorPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            editorPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            editorPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // External banner & Find bar are built lazily on first demand to minimize startup visual tree!

            // Quiet Editorial Document Header
            _docHeaderWrap = new Border { Padding = new Thickness(38, 18, 38, 0) };
            StackPanel docHeaderStack = new StackPanel();
            DockPanel docMetaRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };

            _docMetaRight = new TextBlock
            {
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_docMetaRight, Dock.Right);
            docMetaRow.Children.Add(_docMetaRight);

            StackPanel docTitleCluster = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _docStatusDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
            _docCategoryLabel = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            _docTitleLabel = new TextBlock
            {
                FontFamily = MinimalControls.DisplayFont,
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            docTitleCluster.Children.Add(_docStatusDot);
            docTitleCluster.Children.Add(_docCategoryLabel);
            docTitleCluster.Children.Add(_docTitleLabel);
            docMetaRow.Children.Add(docTitleCluster);

            docHeaderStack.Children.Add(docMetaRow);
            _docHeaderHairline = new Border { Height = 1 };
            docHeaderStack.Children.Add(_docHeaderHairline);
            _docHeaderWrap.Child = docHeaderStack;
            Grid.SetRow(_docHeaderWrap, 2);
            editorPane.Children.Add(_docHeaderWrap);

            // Main Airy Writing TextBox + whisper-quiet placeholder
            Grid editorHost = new Grid();
            FontFamily editorFont = _settings.FontStyle == "Mono" ? MinimalControls.MonoFont : MinimalControls.UiFont;
            _editor = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = _settings.WordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(38, 16, 38, 48),
                FontFamily = editorFont,
                FontSize = _settings.FontSize,
                UndoLimit = 200
            };
            _editor.TextChanged += OnEditorTextChanged;
            _editor.SelectionChanged += delegate
            {
                // Coalesce rapid arrow-key cursor moves (zero full-text string allocation!)
                if (!_cursorThrottleTimer.IsEnabled)
                {
                    _cursorThrottleTimer.Start();
                }
            };
            _editor.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    AdjustFontSize(e.Delta > 0 ? 1 : -1);
                    e.Handled = true;
                }
            };
            editorHost.Children.Add(_editor);

            _editorPlaceholder = new TextBlock
            {
                Text = "开始记录日报、想法或临时 Prompt…（输入即自动保存至收件箱）",
                FontFamily = editorFont,
                FontSize = _settings.FontSize,
                Margin = new Thickness(41, 17, 38, 0),
                VerticalAlignment = VerticalAlignment.Top,
                TextWrapping = TextWrapping.Wrap,
                IsHitTestVisible = false,
                Opacity = 0.55
            };
            editorHost.Children.Add(_editorPlaceholder);
            Grid.SetRow(editorHost, 3);
            editorPane.Children.Add(editorHost);

            Grid.SetColumn(editorPane, 2);
            body.Children.Add(editorPane);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            // === 3. Whisper-Quiet Footer (28px) ===
            _footerBorder = new Border
            {
                Height = 28,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 0, 14, 0)
            };
            DockPanel fb = new DockPanel();

            StackPanel footerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _btnFooterFont = MakeFooterQuietBtn(_settings.FontStyle == "Mono" ? "Mono" : "Sans", "切换正文无衬线 / 等宽字体");
            _btnFooterFont.Click += delegate { ToggleFontStyle(); };
            footerRight.Children.Add(_btnFooterFont);

            _btnFooterWrap = MakeFooterQuietBtn(_settings.WordWrap ? "换行" : "不换行", "切换自动换行");
            _btnFooterWrap.Margin = new Thickness(6, 0, 0, 0);
            _btnFooterWrap.Click += delegate { ToggleWordWrap(); };
            footerRight.Children.Add(_btnFooterWrap);

            _statusCursorText = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            footerRight.Children.Add(_statusCursorText);

            _statusInboxText = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Text = "待归档 0" };
            footerRight.Children.Add(_statusInboxText);

            DockPanel.SetDock(footerRight, Dock.Right);
            fb.Children.Add(footerRight);

            StackPanel footerLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _footerSaveDot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) };
            _statusSaveText = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            _statusPathText = new TextBlock
            {
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Cursor = Cursors.Hand,
                ToolTip = "点击在资源管理器中定位当前文件"
            };
            _statusPathText.MouseLeftButtonUp += delegate
            {
                if (!string.IsNullOrEmpty(_currentFilePath) && File.Exists(_currentFilePath))
                {
                    try { Process.Start("explorer.exe", "/select,\"" + _currentFilePath + "\""); } catch { }
                }
            };
            footerLeft.Children.Add(_footerSaveDot);
            footerLeft.Children.Add(_statusSaveText);
            footerLeft.Children.Add(_statusPathText);
            fb.Children.Add(footerLeft);

            _footerBorder.Child = fb;
            Grid.SetRow(_footerBorder, 2);
            root.Children.Add(_footerBorder);

            Content = root;
        }

        private Button MakeQuietTab(string text, string key, bool isBucket)
        {
            Button b = new Button
            {
                Content = text,
                Tag = key,
                Height = 24,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 2, 0),
                BorderThickness = new Thickness(0),
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            b.Click += delegate
            {
                if (isBucket)
                {
                    _activeBucket = key;
                }
                else
                {
                    _activeDateRange = key;
                    _activeDate = "全部日期";
                    MinimalControls.SetDropdownButtonText(_btnDateDropdown, "全部日期");
                }
                UpdateFilterStyles();
                ApplySearchAndFilter();
            };
            return b;
        }

        private Button MakeFooterQuietBtn(string text, string tooltip)
        {
            return new Button
            {
                Content = text,
                ToolTip = tooltip,
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 11,
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
        }

        private void OpenCategoryMenu()
        {
            ContextMenu cm = MinimalControls.CreateThemedContextMenu(_theme);
            for (int i = 0; i < _availableCategories.Count; i++)
            {
                string cat = _availableCategories[i];
                cm.Items.Add(MinimalControls.CreateThemedMenuItem(cat, cat == _activeCategory, _theme, delegate
                {
                    _activeCategory = cat;
                    MinimalControls.SetDropdownButtonText(_btnCategoryDropdown, cat);
                    ApplySearchAndFilter();
                }));
            }
            cm.PlacementTarget = _btnCategoryDropdown;
            cm.IsOpen = true;
        }

        private void OpenDateMenu()
        {
            ContextMenu cm = MinimalControls.CreateThemedContextMenu(_theme);
            for (int i = 0; i < _availableDates.Count; i++)
            {
                string d = _availableDates[i];
                cm.Items.Add(MinimalControls.CreateThemedMenuItem(d, d == _activeDate, _theme, delegate
                {
                    _activeDate = d;
                    if (d != "全部日期") _activeDateRange = "all";
                    MinimalControls.SetDropdownButtonText(_btnDateDropdown, d);
                    UpdateFilterStyles();
                    ApplySearchAndFilter();
                }));
            }
            cm.PlacementTarget = _btnDateDropdown;
            cm.IsOpen = true;
        }

        private void ShowFolderQuickMenu()
        {
            ContextMenu cm = MinimalControls.CreateThemedContextMenu(_theme);
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("按 AI 分类目录 (by_category)", false, _theme, delegate { OpenDirSafe(_store.ByCategoryDir); }));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("按日期索引目录 (by_date)", false, _theme, delegate { OpenDirSafe(_store.ByDateDir); }));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("待归档收件箱 (inbox)", false, _theme, delegate { OpenDirSafe(_store.InboxDir); }));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("每日总结 (digests)", false, _theme, delegate { OpenDirSafe(_store.DigestsDir); }));
            cm.Items.Add(MinimalControls.CreateThemedMenuSeparator(_theme));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("打开笔记根目录", false, _theme, delegate { OpenDirSafe(_store.NotesRoot); }));
            cm.PlacementTarget = _btnFolders;
            cm.IsOpen = true;
        }

        private static void OpenDirSafe(string dirPath)
        {
            try { Directory.CreateDirectory(dirPath); Process.Start("explorer.exe", dirPath); } catch { }
        }

        private void RebuildNoteListContextMenu()
        {
            SearchResult selected = _noteList.SelectedItem as SearchResult;
            string revealLabel = "定位原件（按分类目录）";
            if (selected != null)
            {
                if (selected.Item.Bucket == "inbox") revealLabel = "定位文件（收件箱）";
                else if (selected.Item.Bucket == "digests") revealLabel = "定位文件（每日总结）";
            }

            ContextMenu cm = MinimalControls.CreateThemedContextMenu(_theme);
            cm.Items.Add(MinimalControls.CreateThemedMenuItem(revealLabel, false, _theme, delegate
            {
                SearchResult sr = _noteList.SelectedItem as SearchResult;
                if (sr != null && File.Exists(sr.Item.FullPath))
                {
                    try { Process.Start("explorer.exe", "/select,\"" + sr.Item.FullPath + "\""); } catch { }
                }
            }));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("定位日期索引（按日期目录）", false, _theme, delegate
            {
                SearchResult sr = _noteList.SelectedItem as SearchResult;
                if (sr != null && !string.IsNullOrEmpty(sr.Item.DateLinkFullPath) && File.Exists(sr.Item.DateLinkFullPath))
                {
                    try { Process.Start("explorer.exe", "/select,\"" + sr.Item.DateLinkFullPath + "\""); } catch { }
                }
                else
                {
                    MessageBox.Show(this, "该笔记尚未归档生成日期硬链接索引。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("重命名…", false, _theme, delegate
            {
                SearchResult sr = _noteList.SelectedItem as SearchResult;
                if (sr == null) return;
                string curBase = Path.GetFileNameWithoutExtension(sr.Item.FullPath);
                InputDialog dlg = new InputDialog("重命名笔记", "输入新文件名（无需扩展名）：", curBase, _theme);
                dlg.Owner = this;
                if (dlg.ShowDialog() == true)
                {
                    try
                    {
                        bool wasCurrent = string.Equals(_currentFilePath, sr.Item.FullPath, StringComparison.OrdinalIgnoreCase);
                        string newPath = _store.RenameNote(sr.Item, dlg.Value);
                        if (wasCurrent) _currentFilePath = newPath;
                        RefreshNoteListAsync();
                        UpdateTitleAndStatus();
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "重命名失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }));
            cm.Items.Add(MinimalControls.CreateThemedMenuSeparator(_theme));
            cm.Items.Add(MinimalControls.CreateThemedMenuItem("移入回收站（同步清理双索引）", false, _theme, delegate
            {
                SearchResult sr = _noteList.SelectedItem as SearchResult;
                if (sr == null) return;
                MessageBoxResult res = MessageBox.Show(
                    this,
                    string.Format("确定将「{0}」移入回收站？日期硬链接也将同步清理。", sr.Item.FileName),
                    "删除确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    bool wasCurrent = string.Equals(_currentFilePath, sr.Item.FullPath, StringComparison.OrdinalIgnoreCase);
                    _store.DeleteNoteToRecycleBin(sr.Item);
                    if (wasCurrent) StartNewManagedDraft();
                    RefreshNoteListAsync();
                }
            }));
            _noteList.ContextMenu = cm;
        }

        private void EnsureExternalBannerCreated()
        {
            if (_externalBanner != null) return;
            _externalBanner = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(28, 12, 28, 0),
                Padding = new Thickness(12, 7, 10, 7),
                Visibility = Visibility.Collapsed
            };
            DockPanel extDock = new DockPanel();
            StackPanel extBtns = new StackPanel { Orientation = Orientation.Horizontal };
            _btnAdoptMove = MinimalControls.CreateActionButton("移入收件箱", _theme, true);
            _btnAdoptMove.Height = 26;
            _btnAdoptMove.FontSize = 11.5;
            _btnAdoptMove.Padding = new Thickness(10, 0, 10, 0);
            _btnAdoptMove.Click += delegate { AdoptCurrentExternalFile(true); };

            _btnAdoptCopy = MinimalControls.CreateActionButton("存副本", _theme, false);
            _btnAdoptCopy.Height = 26;
            _btnAdoptCopy.FontSize = 11.5;
            _btnAdoptCopy.Padding = new Thickness(10, 0, 10, 0);
            _btnAdoptCopy.Margin = new Thickness(6, 0, 0, 0);
            _btnAdoptCopy.Click += delegate { AdoptCurrentExternalFile(false); };

            _btnDismissBanner = MinimalControls.CreateGhostIconButton("\uE711", "隐藏提示", _theme);
            _btnDismissBanner.Width = 26;
            _btnDismissBanner.Height = 26;
            _btnDismissBanner.Margin = new Thickness(4, 0, 0, 0);
            _btnDismissBanner.Click += delegate { _externalBanner.Visibility = Visibility.Collapsed; };

            extBtns.Children.Add(_btnAdoptMove);
            extBtns.Children.Add(_btnAdoptCopy);
            extBtns.Children.Add(_btnDismissBanner);
            DockPanel.SetDock(extBtns, Dock.Right);
            extDock.Children.Add(extBtns);

            _externalBannerText = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            extDock.Children.Add(_externalBannerText);
            _externalBanner.Child = extDock;
            Grid.SetRow(_externalBanner, 0);
            _editorPane.Children.Add(_externalBanner);
            ApplyExternalBannerTheme();
        }

        private void ApplyExternalBannerTheme()
        {
            if (_externalBanner == null) return;
            _externalBanner.Background = _theme.BannerBg;
            _externalBanner.BorderBrush = _theme.BannerBorder;
            _externalBannerText.Foreground = _theme.BannerFg;
            _btnAdoptMove.Background = _theme.Accent;
            _btnAdoptMove.Foreground = _theme.AccentText;
            _btnAdoptMove.BorderBrush = _theme.Accent;
            _btnAdoptMove.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.AccentHover, 6);
            _btnAdoptCopy.Background = _theme.SurfaceBg;
            _btnAdoptCopy.Foreground = _theme.TextPrimary;
            _btnAdoptCopy.BorderBrush = _theme.Hairline;
            _btnAdoptCopy.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 6);
            _btnDismissBanner.Foreground = _theme.TextSecondary;
            _btnDismissBanner.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 7);
        }

        private void EnsureFindBarCreated()
        {
            if (_findBar != null) return;
            _findBar = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(28, 10, 28, 0),
                Padding = new Thickness(12, 6, 8, 6),
                Visibility = Visibility.Collapsed
            };
            WrapPanel findWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            _findLabel = new TextBlock { Text = "查找", VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
            _findInputWrap = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 6, 0) };
            _findBox = new TextBox { Width = 155, Height = 22, Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12 };
            _findBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { FindNextInEditor(true); e.Handled = true; }
                else if (e.Key == Key.Escape) { _findBar.Visibility = Visibility.Collapsed; _editor.Focus(); e.Handled = true; }
            };
            _findInputWrap.Child = _findBox;

            Button btnFindPrev = MinimalControls.CreateGhostLabelButton(null, "上一个", "向上查找", _theme);
            btnFindPrev.Height = 26;
            btnFindPrev.Click += delegate { FindNextInEditor(false); };
            Button btnFindNext = MinimalControls.CreateGhostLabelButton(null, "下一个", "向下查找", _theme);
            btnFindNext.Height = 26;
            btnFindNext.Margin = new Thickness(0, 0, 8, 0);
            btnFindNext.Click += delegate { FindNextInEditor(true); };

            _replaceLabel = new TextBlock { Text = "替换", VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
            _replaceInputWrap = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 6, 0) };
            _replaceBox = new TextBox { Width = 130, Height = 22, Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12 };
            _replaceInputWrap.Child = _replaceBox;

            Button btnRep = MinimalControls.CreateGhostLabelButton(null, "替换", null, _theme);
            btnRep.Height = 26;
            btnRep.Click += delegate { ReplaceCurrentInEditor(); };
            Button btnRepAll = MinimalControls.CreateGhostLabelButton(null, "全部", null, _theme);
            btnRepAll.Height = 26;
            btnRepAll.Click += delegate { ReplaceAllInEditor(); };

            _findStatusText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 11, Margin = new Thickness(6, 0, 6, 0) };
            Button btnCloseFind = MinimalControls.CreateGhostIconButton("\uE711", "关闭 (Esc)", _theme);
            btnCloseFind.Width = 24;
            btnCloseFind.Height = 24;
            btnCloseFind.Click += delegate { _findBar.Visibility = Visibility.Collapsed; _editor.Focus(); };

            findWrap.Children.Add(_findLabel);
            findWrap.Children.Add(_findInputWrap);
            findWrap.Children.Add(btnFindPrev);
            findWrap.Children.Add(btnFindNext);
            findWrap.Children.Add(_replaceLabel);
            findWrap.Children.Add(_replaceInputWrap);
            findWrap.Children.Add(btnRep);
            findWrap.Children.Add(btnRepAll);
            findWrap.Children.Add(_findStatusText);
            findWrap.Children.Add(btnCloseFind);
            _findBar.Child = findWrap;
            Grid.SetRow(_findBar, 1);
            _editorPane.Children.Add(_findBar);
            ApplyFindBarTheme();
        }

        private void ApplyFindBarTheme()
        {
            if (_findBar == null) return;
            _findBar.Background = _theme.SidebarBg;
            _findBar.BorderBrush = _theme.Hairline;
            _findLabel.Foreground = _theme.TextSecondary;
            _replaceLabel.Foreground = _theme.TextSecondary;
            _findInputWrap.Background = _theme.SurfaceBg;
            _findInputWrap.BorderBrush = _theme.Hairline;
            _replaceInputWrap.Background = _theme.SurfaceBg;
            _replaceInputWrap.BorderBrush = _theme.Hairline;
            _findBox.Foreground = _theme.TextPrimary;
            _findBox.CaretBrush = _theme.Accent;
            _replaceBox.Foreground = _theme.TextPrimary;
            _replaceBox.CaretBrush = _theme.Accent;
            _findStatusText.Foreground = _theme.TextMuted;

            WrapPanel fw = _findBar.Child as WrapPanel;
            if (fw != null)
            {
                foreach (UIElement el in fw.Children)
                {
                    Button b = el as Button;
                    if (b != null)
                    {
                        b.Foreground = _theme.TextSecondary;
                        b.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 6);
                    }
                }
            }
        }

        private void ApplyTheme(bool applyScrollBarsNow)
        {
            Background = _theme.WindowBg;
            Foreground = _theme.TextPrimary;
            if (applyScrollBarsNow)
            {
                MinimalControls.ApplyMinimalScrollBars(this, _theme);
                _scrollBarsApplied = true;
            }

            _headerBorder.Background = _theme.HeaderBg;
            _headerBorder.BorderBrush = _theme.Hairline;
            _brandDot.Fill = _theme.Accent;
            _brandText.Foreground = _theme.TextPrimary;

            foreach (Button gb in new Button[] { _btnSidebar, _btnNew, _btnOpen, _btnFolders, _btnTheme, _btnSettings, _clearSearchBtn })
            {
                gb.Foreground = _theme.TextSecondary;
                gb.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 7);
            }

            _btnAiArchive.Background = _theme.AccentSoftBg;
            _btnAiArchive.BorderBrush = _theme.AccentSoftBorder;
            _btnAiArchive.Foreground = _theme.Accent;
            _btnAiArchive.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.AccentSoftHover, 15);

            _sidebarBorder.Background = _theme.SidebarBg;
            _sidebarBorder.BorderBrush = _theme.Hairline;
            _searchContainer.Background = _theme.SurfaceBg;
            _searchContainer.BorderBrush = _theme.Hairline;
            _searchIcon.Foreground = _theme.TextMuted;
            _searchBox.Foreground = _theme.TextPrimary;
            _searchBox.CaretBrush = _theme.Accent;
            _searchPlaceholder.Foreground = _theme.TextMuted;

            _segmentTrack.Background = _theme.SurfaceBg;
            _listCountLabel.Foreground = _theme.TextMuted;
            _emptyListHint.Foreground = _theme.TextMuted;

            foreach (Button dd in new Button[] { _btnCategoryDropdown, _btnDateDropdown })
            {
                dd.Background = _theme.SurfaceBg;
                dd.Foreground = _theme.TextPrimary;
                dd.BorderBrush = _theme.Hairline;
                dd.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 7);
            }

            ApplyExternalBannerTheme();
            ApplyFindBarTheme();

            _docCategoryLabel.Foreground = _theme.TextSecondary;
            _docTitleLabel.Foreground = _theme.TextPrimary;
            _docMetaRight.Foreground = _theme.TextMuted;
            _docHeaderHairline.Background = _theme.Hairline;

            _editor.Background = _theme.EditorBg;
            _editor.Foreground = _theme.TextPrimary;
            _editor.CaretBrush = _theme.Accent;
            _editor.SelectionBrush = _theme.Accent;
            _editorPlaceholder.Foreground = _theme.TextMuted;

            _footerBorder.Background = _theme.HeaderBg;
            _footerBorder.BorderBrush = _theme.Hairline;
            _statusSaveText.Foreground = _theme.TextSecondary;
            _statusPathText.Foreground = _theme.TextMuted;
            _statusCursorText.Foreground = _theme.TextMuted;
            _statusInboxText.Foreground = _theme.TextSecondary;

            foreach (Button fb in new Button[] { _btnFooterFont, _btnFooterWrap })
            {
                fb.Foreground = _theme.TextSecondary;
                fb.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 4);
            }

            UpdateFilterStyles();
            RebuildNoteListAppearance();
            UpdateTitleAndStatus();
            ThemePalette.ApplyWindowTitleBarTheme(this, _theme.IsDark);
        }

        private void UpdateFilterStyles()
        {
            bool catActive = (_indexMode == "category");
            StyleSegment(_btnModeCategory, catActive);
            StyleSegment(_btnModeDate, !catActive);

            Button[] buckets = new Button[] { _btnBucketAll, _btnBucketInbox, _btnBucketArchive, _btnBucketDigests };
            for (int i = 0; i < buckets.Length; i++)
            {
                bool active = string.Equals(buckets[i].Tag as string, _activeBucket, StringComparison.OrdinalIgnoreCase);
                StyleQuietTab(buckets[i], active);
            }

            Button[] ranges = new Button[] { _btnDateAll, _btnDateToday, _btnDateWeek };
            for (int i = 0; i < ranges.Length; i++)
            {
                bool active = (_activeDate == "全部日期") && string.Equals(ranges[i].Tag as string, _activeDateRange, StringComparison.OrdinalIgnoreCase);
                StyleQuietTab(ranges[i], active);
            }
        }

        private void StyleSegment(Button btn, bool active)
        {
            btn.Background = active ? _theme.ElevatedBg : Brushes.Transparent;
            btn.BorderBrush = active ? _theme.Hairline : Brushes.Transparent;
            btn.BorderThickness = new Thickness(active ? 1 : 0);
            btn.Foreground = active ? _theme.TextPrimary : _theme.TextMuted;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            btn.Template = MinimalControls.CreateRoundedButtonTemplate(active ? _theme.ElevatedBg : _theme.HoverBg, 6);
        }

        private void StyleQuietTab(Button btn, bool active)
        {
            btn.Background = active ? _theme.HoverBg : Brushes.Transparent;
            btn.Foreground = active ? _theme.TextPrimary : _theme.TextMuted;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            btn.Template = MinimalControls.CreateRoundedButtonTemplate(_theme.HoverBg, 6);
        }

        private void RebuildNoteListAppearance()
        {
            _noteList.ItemContainerStyle = MinimalControls.CreateNoteListItemStyle(_theme);

            DataTemplate dt = new DataTemplate(typeof(SearchResult));
            FrameworkElementFactory stack = new FrameworkElementFactory(typeof(StackPanel));

            FrameworkElementFactory row1 = new FrameworkElementFactory(typeof(DockPanel));

            FrameworkElementFactory dateTxt = new FrameworkElementFactory(typeof(TextBlock));
            dateTxt.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Item.NoteDate"));
            dateTxt.SetValue(TextBlock.ForegroundProperty, _theme.TextMuted);
            dateTxt.SetValue(TextBlock.FontSizeProperty, 10.5);
            dateTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            dateTxt.SetValue(TextBlock.MarginProperty, new Thickness(8, 0, 0, 0));
            dateTxt.SetValue(DockPanel.DockProperty, Dock.Right);
            row1.AppendChild(dateTxt);

            FrameworkElementFactory titleTxt = new FrameworkElementFactory(typeof(TextBlock));
            titleTxt.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Item.DisplayTitle"));
            titleTxt.SetValue(TextBlock.ForegroundProperty, _theme.TextPrimary);
            titleTxt.SetValue(TextBlock.FontSizeProperty, 13.0);
            titleTxt.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            titleTxt.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            titleTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            row1.AppendChild(titleTxt);
            stack.AppendChild(row1);

            FrameworkElementFactory row2 = new FrameworkElementFactory(typeof(DockPanel));
            row2.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 0));

            FrameworkElementFactory tagBorder = new FrameworkElementFactory(typeof(Border));
            tagBorder.SetValue(Border.BackgroundProperty, _theme.TagBg);
            tagBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            tagBorder.SetValue(Border.PaddingProperty, new Thickness(5, 1, 5, 1));
            tagBorder.SetValue(Border.MarginProperty, new Thickness(8, 0, 0, 0));
            tagBorder.SetValue(DockPanel.DockProperty, Dock.Right);

            FrameworkElementFactory tagTxt = new FrameworkElementFactory(typeof(TextBlock));
            tagTxt.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Item.Category"));
            tagTxt.SetValue(TextBlock.ForegroundProperty, _theme.TagFg);
            tagTxt.SetValue(TextBlock.FontSizeProperty, 10.0);
            tagBorder.AppendChild(tagTxt);
            row2.AppendChild(tagBorder);

            FrameworkElementFactory snipTxt = new FrameworkElementFactory(typeof(TextBlock));
            snipTxt.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Snippet"));
            snipTxt.SetValue(TextBlock.ForegroundProperty, _theme.TextSecondary);
            snipTxt.SetValue(TextBlock.FontSizeProperty, 11.5);
            snipTxt.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            snipTxt.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            row2.AppendChild(snipTxt);
            stack.AppendChild(row2);

            dt.VisualTree = stack;
            _noteList.ItemTemplate = dt;
        }

        private void SwitchIndexMode(string mode)
        {
            _indexMode = (mode == "date") ? "date" : "category";
            _settings.IndexMode = _indexMode;
            _settings.Save();
            SyncIndexModeVisibility();
            UpdateFilterStyles();
            ApplySearchAndFilter();
        }

        private void SyncIndexModeVisibility()
        {
            bool isDate = (_indexMode == "date");
            _categoryFilterPanel.Visibility = isDate ? Visibility.Collapsed : Visibility.Visible;
            _dateFilterPanel.Visibility = isDate ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetupShortcuts()
        {
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

                if (ctrl && !shift && e.Key == Key.N) { StartNewManagedDraft(); e.Handled = true; }
                else if (ctrl && shift && e.Key == Key.N) { SpawnIndependentWindow(); e.Handled = true; }
                else if (ctrl && e.Key == Key.O) { OpenFileDialogAndLoad(); e.Handled = true; }
                else if (ctrl && e.Key == Key.S) { SaveCurrentDocument(true, false); e.Handled = true; }
                else if (ctrl && (e.Key == Key.K || e.Key == Key.P))
                {
                    if (!_settings.SidebarVisible) ToggleSidebar();
                    _searchBox.Focus();
                    _searchBox.SelectAll();
                    e.Handled = true;
                }
                else if (ctrl && e.Key == Key.B) { ToggleSidebar(); e.Handled = true; }
                else if (ctrl && e.Key == Key.F)
                {
                    EnsureFindBarCreated();
                    _findBar.Visibility = Visibility.Visible;
                    if (!string.IsNullOrEmpty(_editor.SelectedText) && !_editor.SelectedText.Contains("\n"))
                    {
                        _findBox.Text = _editor.SelectedText;
                    }
                    _findBox.Focus();
                    _findBox.SelectAll();
                    e.Handled = true;
                }
                else if (ctrl && (e.Key == Key.OemPlus || e.Key == Key.Add)) { AdjustFontSize(1); e.Handled = true; }
                else if (ctrl && (e.Key == Key.OemMinus || e.Key == Key.Subtract)) { AdjustFontSize(-1); e.Handled = true; }
            };
        }

        private void SetupFileWatcher()
        {
            try
            {
                if (_watcher != null) { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); }
                _store.EnsureFolders();
                _watcher = new FileSystemWatcher(_store.NotesRoot)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName
                };
                FileSystemEventHandler handler = delegate(object s, FileSystemEventArgs e)
                {
                    if (IsSuppressedSelfWrite(e.FullPath)) return;
                    Dispatcher.BeginInvoke(new Action(delegate { _fsRefreshTimer.Stop(); _fsRefreshTimer.Start(); }));
                };
                RenamedEventHandler renameHandler = delegate
                {
                    Dispatcher.BeginInvoke(new Action(delegate { _fsRefreshTimer.Stop(); _fsRefreshTimer.Start(); }));
                };
                _watcher.Created += handler;
                _watcher.Deleted += handler;
                _watcher.Changed += handler;
                _watcher.Renamed += renameHandler;
                _watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        private bool IsSuppressedSelfWrite(string changedPath)
        {
            string selfPath = _lastSelfWritePath;
            if (string.IsNullOrEmpty(selfPath) || string.IsNullOrEmpty(changedPath)) return false;
            int elapsed = unchecked(Environment.TickCount - _lastSelfWriteTick);
            return elapsed >= 0 && elapsed < 900 && string.Equals(selfPath, changedPath, StringComparison.OrdinalIgnoreCase);
        }

        private void RefreshNoteListAsync()
        {
            int gen = Interlocked.Increment(ref _scanGeneration);
            Task.Run(delegate
            {
                List<NoteItem> scanned = _store.ScanAll();
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate
                {
                    if (gen != _scanGeneration) return;
                    ApplyScannedNotes(scanned);
                }));
            });
        }

        private void RefreshNoteListSync()
        {
            Interlocked.Increment(ref _scanGeneration);
            ApplyScannedNotes(_store.ScanAll());
        }

        private void ApplyScannedNotes(List<NoteItem> scanned)
        {
            _allNotes = scanned ?? new List<NoteItem>();
            _currentNoteMeta = LookupCurrentMeta(_currentFilePath);
            RebuildDropdownListsAndBadges();
            ApplySearchAndFilter();
            UpdateTitleAndStatus();
        }

        private void RebuildDropdownListsAndBadges()
        {
            var catSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var dateSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int inboxCount = 0;

            for (int i = 0; i < _allNotes.Count; i++)
            {
                NoteItem n = _allNotes[i];
                if (!string.IsNullOrEmpty(n.Category)) catSet.Add(n.Category);
                if (!string.IsNullOrEmpty(n.NoteDate)) dateSet.Add(n.NoteDate);
                if (n.Bucket == "inbox" && n.CharCount > 0) inboxCount++;
            }

            _availableCategories = catSet
                .OrderBy(c => c == "待归档" ? "0" : (c == "每日总结" ? "2" : "1" + c))
                .ToList();
            _availableCategories.Insert(0, "全部分类");
            if (!_availableCategories.Contains(_activeCategory)) _activeCategory = "全部分类";
            MinimalControls.SetDropdownButtonText(_btnCategoryDropdown, _activeCategory);

            _availableDates = dateSet.OrderByDescending(d => d).ToList();
            _availableDates.Insert(0, "全部日期");
            if (!_availableDates.Contains(_activeDate)) _activeDate = "全部日期";
            MinimalControls.SetDropdownButtonText(_btnDateDropdown, _activeDate);

            _aiBtnLabel.Text = inboxCount > 0 ? string.Format("AI 归档 · {0}", inboxCount) : "AI 归档";
            _statusInboxText.Text = string.Format("待归档 {0}", inboxCount);
        }

        private void ApplySearchAndFilter()
        {
            List<SearchResult> results = FuzzyMatcher.Search(
                _allNotes,
                _searchBox.Text,
                _indexMode,
                _activeBucket,
                _activeCategory,
                _activeDate,
                _activeDateRange);

            _noteList.ItemsSource = results;
            _listCountLabel.Text = string.Format("{0} 篇笔记", results.Count);
            _emptyListHint.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                for (int i = 0; i < results.Count; i++)
                {
                    if (string.Equals(results[i].Item.FullPath, _currentFilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        _noteList.SelectedIndex = i;
                        break;
                    }
                }
            }
        }

        private NoteItem LookupCurrentMeta(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            for (int i = 0; i < _allNotes.Count; i++)
            {
                if (string.Equals(_allNotes[i].FullPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    return _allNotes[i];
                }
            }
            return null;
        }

        private bool ConfirmLeaveDirtyExternalIfNeeded()
        {
            if (!_isDirty) return true;
            if (!_isExternalFile) { SaveCurrentDocument(false, false); return true; }
            MessageBoxResult r = MessageBox.Show(
                this,
                string.Format("外部文件「{0}」有未保存修改，是否先保存？", Path.GetFileName(_currentFilePath)),
                "保存提示",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.Yes) SaveCurrentDocument(true, false);
            return true;
        }

        private void StartNewManagedDraft()
        {
            if (!ConfirmLeaveDirtyExternalIfNeeded()) return;
            _autoSaveTimer.Stop();
            _currentFilePath = null;
            _currentNoteMeta = null;
            _lastSavedText = string.Empty;
            _cachedCharCount = 0;
            _isExternalFile = false;
            _isDirty = false;
            if (_externalBanner != null) _externalBanner.Visibility = Visibility.Collapsed;

            _suppressTextChanged = true;
            _editor.Text = string.Empty;
            _suppressTextChanged = false;
            _noteList.SelectedIndex = -1;

            _editorPlaceholder.Visibility = Visibility.Visible;
            UpdateTitleAndStatus();
            UpdateStatusCursorOnly();
            _editor.Focus();
        }

        private void OpenManagedNoteItem(NoteItem item)
        {
            if (item == null || !File.Exists(item.FullPath)) return;
            if (!ConfirmLeaveDirtyExternalIfNeeded()) return;

            _autoSaveTimer.Stop();
            _currentFilePath = item.FullPath;
            _currentNoteMeta = item;
            _isExternalFile = false;
            _isDirty = false;
            if (_externalBanner != null) _externalBanner.Visibility = Visibility.Collapsed;

            string text = NoteStore.ReadTextSmart(item.FullPath);
            _lastSavedText = text;
            _cachedCharCount = text.Length;

            _suppressTextChanged = true;
            _editor.Text = text;
            _editor.CaretIndex = text.Length;
            _suppressTextChanged = false;

            _editorPlaceholder.Visibility = _cachedCharCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateTitleAndStatus();
            UpdateStatusCursorOnly();
        }

        private void OpenFileSmart(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            string fullPath;
            try { fullPath = Path.GetFullPath(filePath); }
            catch { return; }

            if (!File.Exists(fullPath))
            {
                try { NoteStore.WriteUtf8NoBom(fullPath, ""); }
                catch { StartNewManagedDraft(); return; }
            }

            if (!ConfirmLeaveDirtyExternalIfNeeded()) return;
            _autoSaveTimer.Stop();

            if (_store.IsManagedPath(fullPath))
            {
                fullPath = _store.ResolveCanonicalIfDateLink(fullPath);
                _currentFilePath = fullPath;
                _currentNoteMeta = LookupCurrentMeta(fullPath);
                _isExternalFile = false;
                _isDirty = false;
                _externalBanner.Visibility = Visibility.Collapsed;

                string content = NoteStore.ReadTextSmart(fullPath);
                _lastSavedText = content;
                _cachedCharCount = content.Length;

                _suppressTextChanged = true;
                _editor.Text = content;
                _suppressTextChanged = false;

                _editorPlaceholder.Visibility = _cachedCharCount == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateTitleAndStatus();
                UpdateStatusCursorOnly();
                _editor.Focus();
                return;
            }

            if (_settings.AutoAdoptDesktopNewTxt && NoteStore.LooksLikeNewDesktopTempTxt(fullPath))
            {
                string adoptedPath = _store.AdoptExternalFile(fullPath, true);
                _currentFilePath = adoptedPath;
                _isExternalFile = false;
                _isDirty = false;
                _externalBanner.Visibility = Visibility.Collapsed;

                string content = NoteStore.ReadTextSmart(adoptedPath);
                _lastSavedText = content;
                _cachedCharCount = content.Length;
                _currentNoteMeta = UpsertInMemoryNote(adoptedPath, content);

                _suppressTextChanged = true;
                _editor.Text = content;
                _suppressTextChanged = false;

                _editorPlaceholder.Visibility = _cachedCharCount == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateTitleAndStatus();
                _statusSaveText.Text = "已自动收纳至收件箱";
                UpdateStatusCursorOnly();
                _editor.Focus();
                return;
            }

            _currentFilePath = fullPath;
            _currentNoteMeta = null;
            _isExternalFile = true;
            _isDirty = false;
            string extText = NoteStore.ReadTextSmart(fullPath);
            _lastSavedText = extText;
            _cachedCharCount = extText.Length;

            _suppressTextChanged = true;
            _editor.Text = extText;
            _suppressTextChanged = false;

            EnsureExternalBannerCreated();
            bool isDesktop = NoteStore.IsDesktopPath(fullPath);
            _externalBannerText.Text = isDesktop
                ? string.Format("桌面文件 · {0}（可一键移入收件箱并参与 AI 分类归档）", Path.GetFileName(fullPath))
                : string.Format("外部文件 · {0}（原位编辑，不自动移动）", fullPath);
            _btnAdoptMove.Visibility = isDesktop ? Visibility.Visible : Visibility.Collapsed;
            _externalBanner.Visibility = Visibility.Visible;

            _editorPlaceholder.Visibility = _cachedCharCount == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateTitleAndStatus();
            UpdateStatusCursorOnly();
            _editor.Focus();
        }

        private void AdoptCurrentExternalFile(bool moveSource)
        {
            if (!_isExternalFile || string.IsNullOrEmpty(_currentFilePath)) return;
            try
            {
                string text = _editor.Text ?? string.Empty;
                if (_isDirty) NoteStore.WriteUtf8NoBom(_currentFilePath, text);
                string adopted = _store.AdoptExternalFile(_currentFilePath, moveSource);
                _currentFilePath = adopted;
                _isExternalFile = false;
                _isDirty = false;
                _lastSavedText = text;
                if (_externalBanner != null) _externalBanner.Visibility = Visibility.Collapsed;
                _currentNoteMeta = UpsertInMemoryNote(adopted, text);
                UpdateTitleAndStatus();
                _statusSaveText.Text = moveSource ? "已移入收件箱" : "已存副本至收件箱";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "收纳失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextChanged) return;
            _isDirty = true;

            int len = (_editor.Text ?? string.Empty).Length;
            _cachedCharCount = len;
            _editorPlaceholder.Visibility = len == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateDocMetaCountOnly();

            if (!_isExternalFile)
            {
                _footerSaveDot.Fill = _theme.DotInbox;
                _statusSaveText.Text = "编辑中…";
                _autoSaveTimer.Stop();
                _autoSaveTimer.Start();
            }
            else
            {
                _footerSaveDot.Fill = _theme.DotInbox;
                _statusSaveText.Text = "未保存 (Ctrl+S)";
                UpdateTitleAndStatus();
            }
        }

        /// <summary>
        /// High-speed incremental save: skips unchanged content, avoids full disk rescan via O(1) upsert,
        /// and performs async background disk write on auto-save so UI never stutters while typing.
        /// </summary>
        private void SaveCurrentDocument(bool explicitCtrlS, bool asyncDiskFlush)
        {
            string text = _editor.Text ?? string.Empty;

            if (_isExternalFile)
            {
                if (!explicitCtrlS || string.IsNullOrEmpty(_currentFilePath)) return;
                try
                {
                    lock (_diskWriteLock)
                    {
                        NoteStore.WriteUtf8NoBom(_currentFilePath, text);
                    }
                    _lastSavedText = text;
                    _isDirty = false;
                    UpdateTitleAndStatus();
                    _footerSaveDot.Fill = _theme.DotArchive;
                    _statusSaveText.Text = "已保存";
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "保存失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return;
            }

            if (string.IsNullOrEmpty(_currentFilePath))
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    _isDirty = false;
                    UpdateTitleAndStatus();
                    return;
                }
                _currentFilePath = _store.CreateNewInboxPath(null);
            }
            else if (!explicitCtrlS && string.Equals(text, _lastSavedText, StringComparison.Ordinal))
            {
                _isDirty = false;
                _footerSaveDot.Fill = _theme.DotArchive;
                _statusSaveText.Text = "已自动保存";
                return;
            }

            string targetPath = _currentFilePath;
            _lastSelfWritePath = targetPath;
            _lastSelfWriteTick = Environment.TickCount;
            _lastSavedText = text;
            _isDirty = false;

            if (asyncDiskFlush)
            {
                Task.Run(delegate
                {
                    try
                    {
                        lock (_diskWriteLock)
                        {
                            _lastSelfWritePath = targetPath;
                            _lastSelfWriteTick = Environment.TickCount;
                            NoteStore.WriteUtf8NoBom(targetPath, text);
                        }
                    }
                    catch (Exception ex)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            _statusSaveText.Text = "保存失败：" + ex.Message;
                        }));
                    }
                });
            }
            else
            {
                try
                {
                    lock (_diskWriteLock)
                    {
                        NoteStore.WriteUtf8NoBom(targetPath, text);
                    }
                }
                catch (Exception ex)
                {
                    _statusSaveText.Text = "保存失败：" + ex.Message;
                    return;
                }
            }

            // O(1) incremental sidebar update instead of scanning 500+ files on disk
            _currentNoteMeta = UpsertInMemoryNote(targetPath, text);
            UpdateTitleAndStatus();
            _footerSaveDot.Fill = _theme.DotArchive;
            _statusSaveText.Text = "已保存 " + DateTime.Now.ToString("HH:mm:ss");
        }

        private NoteItem UpsertInMemoryNote(string fullPath, string text)
        {
            NoteItem updated = _store.UpsertSingleManagedNote(fullPath, text);
            int existingIdx = -1;
            for (int i = 0; i < _allNotes.Count; i++)
            {
                if (string.Equals(_allNotes[i].FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    existingIdx = i;
                    break;
                }
            }
            if (existingIdx >= 0) _allNotes.RemoveAt(existingIdx);
            _allNotes.Insert(0, updated);

            RebuildDropdownListsAndBadges();
            ApplySearchAndFilter();
            return updated;
        }

        private void UpdateTitleAndStatus()
        {
            int len = _cachedCharCount;

            if (string.IsNullOrEmpty(_currentFilePath))
            {
                Title = "neonTxt — 新建笔记";
                _docStatusDot.Fill = _theme.DotInbox;
                _docCategoryLabel.Text = "待归档";
                _docTitleLabel.Text = "新建笔记";
                _docMetaRight.Text = string.Format("{0} · {1} 字", DateTime.Now.ToString("yyyy-MM-dd"), len);
                _footerSaveDot.Fill = _theme.TextMuted;
                _statusSaveText.Text = "输入即自动保存";
                _statusPathText.Text = _store.InboxDir.TrimEnd('\\') + "\\(自动命名).txt";
                return;
            }

            string name = Path.GetFileName(_currentFilePath);
            string dirtyMark = (_isExternalFile && _isDirty) ? "* " : "";
            string tag = _isExternalFile ? " [外部]" : "";
            Title = string.Format("{0}{1}{2} — neonTxt", dirtyMark, name, tag);
            _statusPathText.Text = _currentFilePath;

            if (_isExternalFile)
            {
                _docStatusDot.Fill = _theme.Accent;
                _docCategoryLabel.Text = NoteStore.IsDesktopPath(_currentFilePath) ? "桌面文件" : "外部文件";
                _docTitleLabel.Text = Path.GetFileNameWithoutExtension(_currentFilePath);
                _docMetaRight.Text = string.Format("{0} 字", len);
            }
            else
            {
                NoteItem meta = _currentNoteMeta;
                string bucket = meta != null ? meta.Bucket : "inbox";
                _docStatusDot.Fill = bucket == "archive" ? _theme.DotArchive : (bucket == "digests" ? _theme.DotDigest : _theme.DotInbox);
                _docCategoryLabel.Text = meta != null ? meta.Category : "待归档";
                _docTitleLabel.Text = meta != null ? meta.DisplayTitle : Path.GetFileNameWithoutExtension(_currentFilePath);
                string dateStr = meta != null ? meta.NoteDate : DateTime.Now.ToString("yyyy-MM-dd");
                _docMetaRight.Text = string.Format("{0} · {1} 字", dateStr, len);
            }

            if (!_isDirty)
            {
                _footerSaveDot.Fill = _theme.DotArchive;
                _statusSaveText.Text = _isExternalFile ? "已保存" : "已自动保存";
            }
        }

        private void UpdateDocMetaCountOnly()
        {
            int len = _cachedCharCount;
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                _docMetaRight.Text = string.Format("{0} · {1} 字", DateTime.Now.ToString("yyyy-MM-dd"), len);
            }
            else if (_isExternalFile)
            {
                _docMetaRight.Text = string.Format("{0} 字", len);
            }
            else
            {
                string dateStr = (_currentNoteMeta != null && !string.IsNullOrEmpty(_currentNoteMeta.NoteDate))
                    ? _currentNoteMeta.NoteDate
                    : DateTime.Now.ToString("yyyy-MM-dd");
                _docMetaRight.Text = string.Format("{0} · {1} 字", dateStr, len);
            }
        }

        private void UpdateStatusCursorOnly()
        {
            int caret = _editor.CaretIndex;
            int line = _editor.GetLineIndexFromCharacterIndex(caret);
            int lineStart = line >= 0 ? _editor.GetCharacterIndexFromLineIndex(line) : 0;
            int col = Math.Max(0, caret - lineStart);
            _statusCursorText.Text = string.Format("行 {0}, 列 {1} · {2:F0}px", Math.Max(1, line + 1), col + 1, _editor.FontSize);
        }

        private async void TriggerAiArchiveWithConfirm()
        {
            if (_isArchiving)
            {
                MessageBox.Show(this, "当前已有 AI 归档任务正在运行，请稍候。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!_isExternalFile && _isDirty) SaveCurrentDocument(false, false);

            RefreshNoteListSync();
            List<NoteItem> pending = _allNotes.Where(n => n.Bucket == "inbox" && n.CharCount > 0).ToList();
            if (pending.Count == 0)
            {
                MessageBox.Show(this, "收件箱（inbox）目前没有待归档的非空 .txt 文件，无需调用 Antigravity，不消耗额度。", "无需归档", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ArchiveConfirmDialog confirm = new ArchiveConfirmDialog(pending, _settings.AiModel, _theme);
            confirm.Owner = this;
            if (confirm.ShowDialog() != true) return;

            List<string> chosenFiles = confirm.SelectedFiles;
            string chosenModel = confirm.SelectedModel;
            if (chosenModel != _settings.AiModel) { _settings.AiModel = chosenModel; _settings.Save(); }

            _isArchiving = true;
            _btnAiArchive.IsEnabled = false;
            _aiBtnLabel.Text = "归档中…";
            _footerSaveDot.Fill = _theme.Accent;
            _statusSaveText.Text = string.Format("Antigravity ({0}) 归档 {1} 篇中…", chosenModel, chosenFiles.Count);

            ArchiveRunResult res = await ArchiveRunner.RunAsync(_store.NotesRoot, chosenModel, chosenFiles);

            _isArchiving = false;
            _btnAiArchive.IsEnabled = true;

            if (res.ok && res.moved != null && !string.IsNullOrEmpty(_currentFilePath))
            {
                string curName = Path.GetFileName(_currentFilePath);
                for (int i = 0; i < res.moved.Count; i++)
                {
                    if (string.Equals(res.moved[i].file, curName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(res.moved[i].destPath))
                    {
                        _currentFilePath = res.moved[i].destPath;
                        break;
                    }
                }
            }

            RefreshNoteListSync();

            ArchiveResultDialog resultDlg = new ArchiveResultDialog(res, _store.NotesRoot, _theme);
            resultDlg.Owner = this;
            resultDlg.ShowDialog();
            if (!string.IsNullOrEmpty(resultDlg.OpenFileRequested) && File.Exists(resultDlg.OpenFileRequested))
            {
                OpenFileSmart(resultDlg.OpenFileRequested);
            }
        }

        private void OpenFileDialogAndLoad()
        {
            OpenFileDialog dlg = new OpenFileDialog
            {
                Filter = "文本文件 (*.txt;*.md;*.log)|*.txt;*.md;*.log|所有文件 (*.*)|*.*",
                Title = "打开文本文件"
            };
            if (dlg.ShowDialog(this) == true) OpenFileSmart(dlg.FileName);
        }

        private void ToggleSidebar()
        {
            _settings.SidebarVisible = !_settings.SidebarVisible;
            if (_settings.SidebarVisible)
            {
                _sidebarCol.MinWidth = 225;
                _sidebarCol.Width = new GridLength(_settings.SidebarWidth);
                _splitterCol.Width = new GridLength(3);
            }
            else
            {
                _sidebarCol.MinWidth = 0;
                _sidebarCol.Width = new GridLength(0);
                _splitterCol.Width = new GridLength(0);
            }
            _settings.Save();
        }

        private void ToggleTheme()
        {
            _theme = _theme.IsDark ? ThemePalette.CreateLight() : ThemePalette.CreateDark();
            _settings.Theme = _theme.IsDark ? "Dark" : "Light";
            _settings.Save();
            ApplyTheme(true);
        }

        private void ToggleWordWrap()
        {
            _settings.WordWrap = !_settings.WordWrap;
            _editor.TextWrapping = _settings.WordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            _btnFooterWrap.Content = _settings.WordWrap ? "换行" : "不换行";
            _settings.Save();
        }

        private void ToggleFontStyle()
        {
            _settings.FontStyle = (_settings.FontStyle == "Mono") ? "Sans" : "Mono";
            FontFamily ff = _settings.FontStyle == "Mono" ? MinimalControls.MonoFont : MinimalControls.UiFont;
            _editor.FontFamily = ff;
            _editorPlaceholder.FontFamily = ff;
            _btnFooterFont.Content = _settings.FontStyle;
            _settings.Save();
        }

        private void AdjustFontSize(double delta)
        {
            double next = Math.Max(11.0, Math.Min(32.0, Math.Round(_editor.FontSize + delta)));
            _editor.FontSize = next;
            _editorPlaceholder.FontSize = next;
            _settings.FontSize = next;
            _settings.Save();
            UpdateStatusCursorOnly();
        }

        private void OpenSettingsDialog()
        {
            SettingsDialog dlg = new SettingsDialog(_settings, _theme);
            dlg.Owner = this;
            if (dlg.ShowDialog() == true && dlg.ResultSettings != null)
            {
                bool rootChanged = !string.Equals(_settings.NotesRoot, dlg.ResultSettings.NotesRoot, StringComparison.OrdinalIgnoreCase);
                _settings = dlg.ResultSettings;
                _settings.Save();
                FontFamily ff = _settings.FontStyle == "Mono" ? MinimalControls.MonoFont : MinimalControls.UiFont;
                _editor.FontFamily = ff;
                _editorPlaceholder.FontFamily = ff;
                _btnFooterFont.Content = _settings.FontStyle;
                if (rootChanged)
                {
                    _store.SetNotesRoot(_settings.NotesRoot);
                    SetupFileWatcher();
                    RefreshNoteListAsync();
                }
            }
        }

        private void SpawnIndependentWindow()
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                Process.Start(new ProcessStartInfo(exePath, "--new-window") { UseShellExecute = true });
            }
            catch { }
        }

        private void FindNextInEditor(bool forward)
        {
            string query = _findBox.Text ?? "";
            if (query.Length == 0) { _findStatusText.Text = ""; return; }
            string text = _editor.Text ?? "";
            if (text.Length == 0) { _findStatusText.Text = "无匹配"; return; }

            int idx;
            if (forward)
            {
                int start = Math.Min(text.Length, _editor.SelectionStart + _editor.SelectionLength);
                idx = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) idx = text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                int start = Math.Max(0, _editor.SelectionStart - 1);
                idx = text.LastIndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) idx = text.LastIndexOf(query, text.Length - 1, StringComparison.OrdinalIgnoreCase);
            }

            if (idx >= 0)
            {
                _editor.Focus();
                _editor.Select(idx, query.Length);
                int line = _editor.GetLineIndexFromCharacterIndex(idx);
                if (line >= 0) _editor.ScrollToLine(line);
                _findStatusText.Text = "已定位";
            }
            else
            {
                _findStatusText.Text = "未找到";
            }
        }

        private void ReplaceCurrentInEditor()
        {
            string query = _findBox.Text ?? "";
            if (query.Length == 0) return;
            if (string.Equals(_editor.SelectedText, query, StringComparison.OrdinalIgnoreCase))
            {
                int start = _editor.SelectionStart;
                string rep = _replaceBox.Text ?? "";
                _editor.SelectedText = rep;
                _editor.Select(start, rep.Length);
            }
            FindNextInEditor(true);
        }

        private void ReplaceAllInEditor()
        {
            string query = _findBox.Text ?? "";
            if (query.Length == 0) return;
            string rep = _replaceBox.Text ?? "";
            string text = _editor.Text ?? "";
            int count = 0;
            int idx = 0;
            var sb = new System.Text.StringBuilder();
            while (true)
            {
                int found = text.IndexOf(query, idx, StringComparison.OrdinalIgnoreCase);
                if (found < 0) { sb.Append(text.Substring(idx)); break; }
                sb.Append(text.Substring(idx, found - idx));
                sb.Append(rep);
                idx = found + query.Length;
                count++;
            }
            if (count > 0) _editor.Text = sb.ToString();
            _findStatusText.Text = string.Format("替换 {0} 处", count);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDropFiles(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0) OpenFileSmart(files[0]);
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!ConfirmLeaveDirtyExternalIfNeeded()) { e.Cancel = true; return; }
            if (!_isExternalFile && _isDirty) SaveCurrentDocument(false, false);

            // Ensure any in-flight async save finishes flushing to disk before process exit
            lock (_diskWriteLock) { }

            if (WindowState == WindowState.Normal)
            {
                _settings.WindowWidth = Width;
                _settings.WindowHeight = Height;
            }
            _settings.Save();
            try { if (_watcher != null) { _watcher.EnableRaisingEvents = false; _watcher.Dispose(); } } catch { }
        }
    }
}
