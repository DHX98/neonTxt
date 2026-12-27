using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NeonTxt
{
    public static class DefaultAssocHelper
    {
        /// <summary>
        /// Launches Windows 11's official OpenWith chooser directly for a .txt file,
        /// allowing the user to select "neonTxt" -> "Always" (始终) in one click.
        /// </summary>
        public static void OpenNativeTxtChooser(string notesRoot)
        {
            try
            {
                string metaDir = Path.Combine(notesRoot, ".meta");
                Directory.CreateDirectory(metaDir);
                string probeTxt = Path.Combine(metaDir, "_default_assoc_probe.txt");
                if (!File.Exists(probeTxt))
                {
                    NoteStore.WriteUtf8NoBom(probeTxt, "neonTxt .txt 默认应用关联测试文件（可随时删除）");
                }
                string openWithExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenWith.exe");
                if (File.Exists(openWithExe))
                {
                    Process.Start(new ProcessStartInfo(openWithExe, "\"" + probeTxt + "\"") { UseShellExecute = true });
                    return;
                }
                Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + probeTxt) { UseShellExecute = true });
            }
            catch
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=neonTxt") { UseShellExecute = true }); } catch { }
            }
        }
    }

    public class ArchiveConfirmDialog : Window
    {
        private readonly List<CheckBox> _fileBoxes = new List<CheckBox>();
        private readonly Button _modelDropdownBtn;
        public List<string> SelectedFiles { get; private set; }
        public string SelectedModel { get; private set; }

        private static readonly string[] ModelChoices = new string[]
        {
            "gemini-4-hydrogen-medium",
            "gemini-4-hydrogen-low",
            "gemini-4-hydrogen-high",
            "gemini-4-carbon-medium"
        };

        public ArchiveConfirmDialog(List<NoteItem> pendingItems, string defaultModel, ThemePalette theme)
        {
            Title = "确认调用 Antigravity 归档";
            Width = 560;
            Height = 480;
            MinWidth = 460;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;
            Background = theme.WindowBg;
            Foreground = theme.TextPrimary;
            FontFamily = MinimalControls.UiFont;
            MinimalControls.ApplyMinimalScrollBars(this, theme);
            SourceInitialized += delegate { ThemePalette.ApplyWindowTitleBarTheme(this, theme.IsDark); };

            SelectedFiles = new List<string>();
            SelectedModel = defaultModel;

            int totalChars = 0;
            for (int i = 0; i < pendingItems.Count; i++) totalChars += pendingItems[i].CharCount;

            Grid root = new Grid { Margin = new Thickness(22, 18, 22, 20) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Soft minimalist header notice
            Border notice = new Border
            {
                Background = theme.AccentSoftBg,
                BorderBrush = theme.AccentSoftBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, 0, 0, 14)
            };
            StackPanel ns = new StackPanel();
            ns.Children.Add(new TextBlock
            {
                Text = "额度确认 · 即将调用本机 Antigravity 执行双索引归档",
                FontFamily = MinimalControls.DisplayFont,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13.5,
                Foreground = theme.TextPrimary
            });
            ns.Children.Add(new TextBlock
            {
                Text = string.Format("共 {0} 篇待归档（约 {1} 字）。AI 将按内容生成 ≤ 8 字分类与标题，移入 by_category/ 并建立 by_date/ 单份硬链接与今日总结。",
                    pendingItems.Count, totalChars),
                FontSize = 12,
                Foreground = theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            notice.Child = ns;
            Grid.SetRow(notice, 0);
            root.Children.Add(notice);

            // Minimal custom model dropdown row
            DockPanel modelRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            modelRow.Children.Add(new TextBlock
            {
                Text = "模型",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
                Foreground = theme.TextSecondary,
                Margin = new Thickness(2, 0, 10, 0)
            });

            _modelDropdownBtn = MinimalControls.CreateSubtleDropdownButton(SelectedModel, theme);
            _modelDropdownBtn.Width = 250;
            _modelDropdownBtn.HorizontalAlignment = HorizontalAlignment.Left;
            _modelDropdownBtn.Click += delegate
            {
                ContextMenu cm = MinimalControls.CreateThemedContextMenu(theme);
                for (int i = 0; i < ModelChoices.Length; i++)
                {
                    string m = ModelChoices[i];
                    cm.Items.Add(MinimalControls.CreateThemedMenuItem(m, m == SelectedModel, theme, delegate
                    {
                        SelectedModel = m;
                        MinimalControls.SetDropdownButtonText(_modelDropdownBtn, m);
                    }));
                }
                cm.PlacementTarget = _modelDropdownBtn;
                cm.IsOpen = true;
            };
            modelRow.Children.Add(_modelDropdownBtn);

            modelRow.Children.Add(new TextBlock
            {
                Text = "推荐 hydrogen，轻快且省额度",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11.5,
                Foreground = theme.TextMuted,
                Margin = new Thickness(10, 0, 0, 0)
            });
            Grid.SetRow(modelRow, 1);
            root.Children.Add(modelRow);

            // Clean borderless list surface
            Border listBox = new Border
            {
                Background = theme.SidebarBg,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8)
            };
            ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            StackPanel sp = new StackPanel();

            for (int i = 0; i < pendingItems.Count; i++)
            {
                NoteItem item = pendingItems[i];
                Border row = new Border
                {
                    Background = theme.SurfaceBg,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 12, 8),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                DockPanel dp = new DockPanel();
                CheckBox cb = new CheckBox
                {
                    IsChecked = true,
                    Tag = item.FileName,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                _fileBoxes.Add(cb);
                DockPanel.SetDock(cb, Dock.Left);
                dp.Children.Add(cb);

                StackPanel info = new StackPanel();
                DockPanel top = new DockPanel();
                TextBlock len = new TextBlock
                {
                    Text = string.Format("{0} 字", item.CharCount),
                    FontSize = 11,
                    Foreground = theme.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(len, Dock.Right);
                top.Children.Add(len);
                top.Children.Add(new TextBlock
                {
                    Text = item.FileName,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = theme.TextPrimary
                });
                info.Children.Add(top);
                info.Children.Add(new TextBlock
                {
                    Text = item.PreviewLine,
                    FontSize = 11.5,
                    Foreground = theme.TextSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                dp.Children.Add(info);
                row.Child = dp;
                sp.Children.Add(row);
            }

            sv.Content = sp;
            listBox.Child = sv;
            Grid.SetRow(listBox, 2);
            root.Children.Add(listBox);

            StackPanel helperRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 12) };
            Button btnAll = MinimalControls.CreateGhostLabelButton(null, "全选", null, theme);
            btnAll.Click += delegate { foreach (CheckBox b in _fileBoxes) b.IsChecked = true; };
            Button btnNone = MinimalControls.CreateGhostLabelButton(null, "全不选", null, theme);
            btnNone.Margin = new Thickness(4, 0, 0, 0);
            btnNone.Click += delegate { foreach (CheckBox b in _fileBoxes) b.IsChecked = false; };
            helperRow.Children.Add(btnAll);
            helperRow.Children.Add(btnNone);
            Grid.SetRow(helperRow, 3);
            root.Children.Add(helperRow);

            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button btnCancel = MinimalControls.CreateActionButton("取消", theme, false);
            btnCancel.Width = 84;
            btnCancel.IsCancel = true;
            btnCancel.Click += delegate { DialogResult = false; Close(); };

            Button btnOk = MinimalControls.CreateActionButton("确认调用 Antigravity", theme, true);
            btnOk.Margin = new Thickness(10, 0, 0, 0);
            btnOk.IsDefault = true;
            btnOk.Click += delegate
            {
                SelectedFiles.Clear();
                foreach (CheckBox b in _fileBoxes)
                {
                    if (b.IsChecked == true && b.Tag is string) SelectedFiles.Add((string)b.Tag);
                }
                if (SelectedFiles.Count == 0)
                {
                    MessageBox.Show(this, "请至少勾选 1 篇待归档笔记，或点击取消。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                DialogResult = true;
                Close();
            };

            footer.Children.Add(btnCancel);
            footer.Children.Add(btnOk);
            Grid.SetRow(footer, 4);
            root.Children.Add(footer);

            Content = root;
        }
    }

    public class ArchiveResultDialog : Window
    {
        public string OpenFileRequested { get; private set; }

        public ArchiveResultDialog(ArchiveRunResult result, string notesRoot, ThemePalette theme)
        {
            Title = result.ok ? "AI 双索引归档完成" : "AI 归档失败";
            Width = 560;
            Height = 430;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = theme.WindowBg;
            Foreground = theme.TextPrimary;
            FontFamily = MinimalControls.UiFont;
            MinimalControls.ApplyMinimalScrollBars(this, theme);
            SourceInitialized += delegate { ThemePalette.ApplyWindowTitleBarTheme(this, theme.IsDark); };

            Grid root = new Grid { Margin = new Thickness(22, 18, 22, 20) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            string headerText = result.ok
                ? string.Format("已完成 {0} 篇双索引归档 · 耗时 {1:F1}s · 磁盘仅存单份原件", result.movedCount, result.durationSeconds)
                : "归档调用失败";

            TextBlock header = new TextBlock
            {
                Text = headerText,
                FontFamily = MinimalControls.DisplayFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = result.ok ? theme.TextPrimary : theme.DotInbox,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            Border box = new Border
            {
                Background = theme.SidebarBg,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10)
            };

            if (!result.ok)
            {
                box.Child = new TextBox
                {
                    Text = result.error ?? "未知错误",
                    IsReadOnly = true,
                    TextWrapping = TextWrapping.Wrap,
                    Background = Brushes.Transparent,
                    Foreground = theme.TextPrimary,
                    BorderThickness = new Thickness(0),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
            }
            else
            {
                ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                StackPanel sp = new StackPanel();
                if (result.moved != null)
                {
                    for (int i = 0; i < result.moved.Count; i++)
                    {
                        ArchivedItemInfo m = result.moved[i];
                        Border card = new Border
                        {
                            Background = theme.SurfaceBg,
                            CornerRadius = new CornerRadius(8),
                            Padding = new Thickness(12, 9, 12, 9),
                            Margin = new Thickness(0, 0, 0, 6)
                        };
                        StackPanel cs = new StackPanel();
                        DockPanel top = new DockPanel();
                        TextBlock dateTxt = new TextBlock
                        {
                            Text = m.noteDate ?? "",
                            FontSize = 11,
                            Foreground = theme.TextMuted,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        DockPanel.SetDock(dateTxt, Dock.Right);
                        top.Children.Add(dateTxt);

                        StackPanel left = new StackPanel { Orientation = Orientation.Horizontal };
                        left.Children.Add(new Border
                        {
                            Background = theme.AccentSoftBg,
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(6, 1, 6, 1),
                            Margin = new Thickness(0, 0, 8, 0),
                            Child = new TextBlock { Text = m.category, Foreground = theme.Accent, FontSize = 11, FontWeight = FontWeights.SemiBold }
                        });
                        left.Children.Add(new TextBlock
                        {
                            Text = m.title,
                            Foreground = theme.TextPrimary,
                            FontSize = 12.5,
                            FontWeight = FontWeights.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        top.Children.Add(left);
                        cs.Children.Add(top);

                        if (!string.IsNullOrWhiteSpace(m.summary))
                        {
                            cs.Children.Add(new TextBlock
                            {
                                Text = m.summary,
                                Foreground = theme.TextSecondary,
                                FontSize = 11.5,
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(0, 4, 0, 0)
                            });
                        }
                        card.Child = cs;
                        sp.Children.Add(card);
                    }
                }
                sv.Content = sp;
                box.Child = sv;
            }
            Grid.SetRow(box, 1);
            root.Children.Add(box);

            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            if (result.ok && !string.IsNullOrWhiteSpace(result.digestPath))
            {
                string fullDigest = Path.Combine(notesRoot, result.digestPath.Replace('/', '\\'));
                Button btnDigest = MinimalControls.CreateActionButton("查看今日总结", theme, true);
                btnDigest.Margin = new Thickness(0, 0, 8, 0);
                btnDigest.Click += delegate { OpenFileRequested = fullDigest; Close(); };
                footer.Children.Add(btnDigest);
            }
            Button btnCat = MinimalControls.CreateActionButton("分类目录", theme, false);
            btnCat.Margin = new Thickness(0, 0, 8, 0);
            btnCat.Click += delegate { try { Process.Start("explorer.exe", Path.Combine(notesRoot, "archive", "by_category")); } catch { } };
            footer.Children.Add(btnCat);

            Button btnDate = MinimalControls.CreateActionButton("日期目录", theme, false);
            btnDate.Margin = new Thickness(0, 0, 8, 0);
            btnDate.Click += delegate { try { Process.Start("explorer.exe", Path.Combine(notesRoot, "archive", "by_date")); } catch { } };
            footer.Children.Add(btnDate);

            Button btnClose = MinimalControls.CreateActionButton("关闭", theme, false);
            btnClose.IsDefault = true;
            btnClose.Click += delegate { Close(); };
            footer.Children.Add(btnClose);

            Grid.SetRow(footer, 2);
            root.Children.Add(footer);
            Content = root;
        }
    }

    public class SettingsDialog : Window
    {
        private readonly TextBox _rootBox;
        private readonly Button _modelDropdownBtn;
        private readonly Button _fontDropdownBtn;
        private readonly CheckBox _autoAdoptCheck;
        private string _selectedModel;
        private string _selectedFontStyle;
        public AppSettings ResultSettings { get; private set; }

        private static readonly string[] ModelChoices = new string[]
        {
            "gemini-4-hydrogen-medium",
            "gemini-4-hydrogen-low",
            "gemini-4-hydrogen-high",
            "gemini-4-carbon-medium"
        };

        public SettingsDialog(AppSettings current, ThemePalette theme)
        {
            Title = "neonTxt 偏好设置";
            Width = 520;
            Height = 470;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            Background = theme.WindowBg;
            Foreground = theme.TextPrimary;
            FontFamily = MinimalControls.UiFont;
            SourceInitialized += delegate { ThemePalette.ApplyWindowTitleBarTheme(this, theme.IsDark); };

            _selectedModel = current.AiModel;
            _selectedFontStyle = current.FontStyle == "Mono" ? "Mono" : "Sans";

            Grid root = new Grid { Margin = new Thickness(24, 20, 24, 20) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            StackPanel form = new StackPanel();

            form.Children.Add(MakeSectionLabel("笔记根目录（inbox / archive/by_category / archive/by_date / digests）", theme));
            Border rootBorder = new Border
            {
                Background = theme.SurfaceBg,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 5, 10, 5)
            };
            _rootBox = new TextBox
            {
                Text = current.NotesRoot,
                Background = Brushes.Transparent,
                Foreground = theme.TextPrimary,
                BorderThickness = new Thickness(0),
                CaretBrush = theme.Accent,
                FontSize = 12.5
            };
            rootBorder.Child = _rootBox;
            form.Children.Add(rootBorder);

            // Model + Font two-column row
            Grid twoCol = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel col1 = new StackPanel();
            col1.Children.Add(MakeSectionLabel("默认归档模型", theme));
            _modelDropdownBtn = MinimalControls.CreateSubtleDropdownButton(_selectedModel, theme);
            _modelDropdownBtn.Height = 32;
            _modelDropdownBtn.Click += delegate
            {
                ContextMenu cm = MinimalControls.CreateThemedContextMenu(theme);
                for (int i = 0; i < ModelChoices.Length; i++)
                {
                    string m = ModelChoices[i];
                    cm.Items.Add(MinimalControls.CreateThemedMenuItem(m, m == _selectedModel, theme, delegate
                    {
                        _selectedModel = m;
                        MinimalControls.SetDropdownButtonText(_modelDropdownBtn, m);
                    }));
                }
                cm.PlacementTarget = _modelDropdownBtn;
                cm.IsOpen = true;
            };
            col1.Children.Add(_modelDropdownBtn);
            Grid.SetColumn(col1, 0);
            twoCol.Children.Add(col1);

            StackPanel col2 = new StackPanel();
            col2.Children.Add(MakeSectionLabel("正文排版字体", theme));
            _fontDropdownBtn = MinimalControls.CreateSubtleDropdownButton(_selectedFontStyle == "Mono" ? "等宽字体 (Mono)" : "简约正文 (Sans)", theme);
            _fontDropdownBtn.Height = 32;
            _fontDropdownBtn.Click += delegate
            {
                ContextMenu cm = MinimalControls.CreateThemedContextMenu(theme);
                cm.Items.Add(MinimalControls.CreateThemedMenuItem("简约正文 (Sans)", _selectedFontStyle == "Sans", theme, delegate
                {
                    _selectedFontStyle = "Sans";
                    MinimalControls.SetDropdownButtonText(_fontDropdownBtn, "简约正文 (Sans)");
                }));
                cm.Items.Add(MinimalControls.CreateThemedMenuItem("等宽字体 (Mono)", _selectedFontStyle == "Mono", theme, delegate
                {
                    _selectedFontStyle = "Mono";
                    MinimalControls.SetDropdownButtonText(_fontDropdownBtn, "等宽字体 (Mono)");
                }));
                cm.PlacementTarget = _fontDropdownBtn;
                cm.IsOpen = true;
            };
            col2.Children.Add(_fontDropdownBtn);
            Grid.SetColumn(col2, 2);
            twoCol.Children.Add(col2);
            form.Children.Add(twoCol);

            // Auto adopt desktop new txt
            _autoAdoptCheck = new CheckBox
            {
                IsChecked = current.AutoAdoptDesktopNewTxt,
                Content = "双击桌面“新建文本文档.txt”或空 txt 时自动收纳进收件箱",
                Foreground = theme.TextPrimary,
                FontSize = 12.5,
                Margin = new Thickness(0, 18, 0, 4)
            };
            form.Children.Add(_autoAdoptCheck);
            form.Children.Add(new TextBlock
            {
                Text = "开启后自动转存到 inbox/ 并将桌面原空文件移入回收站；非桌面文件绝不移动。",
                FontSize = 11.5,
                Foreground = theme.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(22, 0, 0, 16)
            });

            // Default .txt association card
            Border assocCard = new Border
            {
                Background = theme.SidebarBg,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 10, 12, 10)
            };
            DockPanel assocDock = new DockPanel();
            Button btnAssoc = MinimalControls.CreateActionButton("选择默认打开方式", theme, false);
            btnAssoc.Height = 30;
            btnAssoc.Click += delegate { DefaultAssocHelper.OpenNativeTxtChooser(current.NotesRoot); };
            DockPanel.SetDock(btnAssoc, Dock.Right);
            assocDock.Children.Add(btnAssoc);

            StackPanel assocInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            assocInfo.Children.Add(new TextBlock { Text = "双击 .txt 默认用 neonTxt 打开", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = theme.TextPrimary });
            assocInfo.Children.Add(new TextBlock { Text = "弹窗中点选 neonTxt → 始终 即可完成系统绑定", FontSize = 11, Foreground = theme.TextMuted, Margin = new Thickness(0, 2, 0, 0) });
            assocDock.Children.Add(assocInfo);
            assocCard.Child = assocDock;
            form.Children.Add(assocCard);

            form.Children.Add(new TextBlock
            {
                Text = "快捷键：Ctrl+N 新建 · Ctrl+K 模糊搜索 · Ctrl+B 侧边栏 · Ctrl+F 查找 · Ctrl+S 保存 · Ctrl+Shift+N 新窗口",
                FontSize = 11,
                Foreground = theme.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 14, 2, 0)
            });

            Grid.SetRow(form, 0);
            root.Children.Add(form);

            StackPanel btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            Button cancel = MinimalControls.CreateActionButton("取消", theme, false);
            cancel.Width = 82;
            cancel.IsCancel = true;
            cancel.Click += delegate { DialogResult = false; Close(); };

            Button ok = MinimalControls.CreateActionButton("保存", theme, true);
            ok.Width = 86;
            ok.Margin = new Thickness(10, 0, 0, 0);
            ok.IsDefault = true;
            ok.Click += delegate
            {
                string nr = (_rootBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(nr))
                {
                    MessageBox.Show(this, "笔记根目录不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                ResultSettings = new AppSettings
                {
                    NotesRoot = nr,
                    Theme = current.Theme,
                    FontSize = current.FontSize,
                    FontStyle = _selectedFontStyle,
                    WordWrap = current.WordWrap,
                    SidebarVisible = current.SidebarVisible,
                    SidebarWidth = current.SidebarWidth,
                    IndexMode = current.IndexMode,
                    AiModel = _selectedModel,
                    AutoAdoptDesktopNewTxt = _autoAdoptCheck.IsChecked == true,
                    WindowWidth = current.WindowWidth,
                    WindowHeight = current.WindowHeight
                };
                DialogResult = true;
                Close();
            };

            btns.Children.Add(cancel);
            btns.Children.Add(ok);
            Grid.SetRow(btns, 1);
            root.Children.Add(btns);
            Content = root;
        }

        private static TextBlock MakeSectionLabel(string text, ThemePalette theme)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                Foreground = theme.TextSecondary,
                Margin = new Thickness(2, 0, 0, 6)
            };
        }
    }

    public class InputDialog : Window
    {
        private readonly TextBox _input;
        public string Value { get { return _input.Text; } }

        public InputDialog(string title, string prompt, string initialValue, ThemePalette theme)
        {
            Title = title;
            Width = 400;
            Height = 175;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            Background = theme.WindowBg;
            Foreground = theme.TextPrimary;
            FontFamily = MinimalControls.UiFont;
            SourceInitialized += delegate { ThemePalette.ApplyWindowTitleBarTheme(this, theme.IsDark); };

            StackPanel sp = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
            sp.Children.Add(new TextBlock { Text = prompt, Foreground = theme.TextSecondary, FontSize = 12, Margin = new Thickness(2, 0, 0, 8) });
            Border bd = new Border
            {
                Background = theme.SurfaceBg,
                BorderBrush = theme.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6)
            };
            _input = new TextBox
            {
                Text = initialValue ?? "",
                Background = Brushes.Transparent,
                Foreground = theme.TextPrimary,
                BorderThickness = new Thickness(0),
                CaretBrush = theme.Accent,
                FontSize = 13
            };
            bd.Child = _input;
            sp.Children.Add(bd);

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            Button cancel = MinimalControls.CreateActionButton("取消", theme, false);
            cancel.Width = 78;
            cancel.IsCancel = true;
            cancel.Click += delegate { DialogResult = false; Close(); };

            Button ok = MinimalControls.CreateActionButton("确定", theme, true);
            ok.Width = 78;
            ok.Margin = new Thickness(8, 0, 0, 0);
            ok.IsDefault = true;
            ok.Click += delegate { DialogResult = true; Close(); };

            row.Children.Add(cancel);
            row.Children.Add(ok);
            sp.Children.Add(row);

            Content = sp;
            Loaded += delegate { _input.Focus(); _input.SelectAll(); };
        }
    }
}
