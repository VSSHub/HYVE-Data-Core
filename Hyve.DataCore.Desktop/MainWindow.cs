using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Controls.Shapes;
using Hyve.DataCore;

namespace Hyve.DataCore.Desktop;

public sealed class MainWindow : Window
{
    private readonly HyveDataCoreEngine _engine = new();
    private readonly TextBox _coreNameBox = new() { Text = "My Data Core" };
    private readonly TextBox _corePathBox = new() { IsReadOnly = true };
    private readonly TextBox _passwordBox = new() { PasswordChar = '*' };
    private readonly ComboBox _recoveryBox = new();
    private readonly ComboBox _kdfBox = new();
    private readonly TextBox _keyFileBox = new() { IsReadOnly = true };
    private readonly TextBlock _statusText = new();
    private readonly TextBlock _filesText = new();
    private readonly TextBlock _chunksText = new();
    private readonly TextBlock _storageText = new();
    private readonly TextBlock _recoveryText = new();
    private readonly TextBlock _shardsText = new();
    private readonly TextBlock _entropyText = new();
    private readonly TextBlock _activityText = new();
    private readonly TextBlock _tutorialStatusText = new();
    private readonly TextBlock _tutorialActionText = new();
    private readonly ListBox _filesList = new();
    private readonly ListBox _psoList = new();
    private readonly ObservableCollection<FileListItem> _files = [];
    private readonly ObservableCollection<PsoListItem> _pso = [];

    private TabControl? _mainTabs;
    private string? _corePath;
    private CoreInspectionReport? _inspection;
    private CancellationTokenSource? _operationCancellation;
    private IProgress<HyveOperationProgress>? _operationProgress;

    public MainWindow()
    {
        Title = "HYVE Data Core";
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "branding", "hyve-data-core.ico");
        if (File.Exists(iconPath))
        {
            Icon = new WindowIcon(iconPath);
        }

        Width = 1180;
        Height = 760;
        MinWidth = 980;
        MinHeight = 660;
        Background = new SolidColorBrush(Color.Parse("#f5f7f8"));

        _recoveryBox.ItemsSource = new[] { "standard", "strong", "max" };
        _recoveryBox.SelectedIndex = 0;
        _kdfBox.ItemsSource = new[] { "PBKDF2", "Argon2id" };
        _kdfBox.SelectedIndex = 0;
        _filesList.ItemsSource = _files;
        _psoList.ItemsSource = _pso;

        Content = BuildLayout();
        UpdateTutorialContext(null);
    }

    private Control BuildLayout()
    {
        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            }
        };

        root.Children.Add(BuildHeader());
        root.Children.Add(BuildMain());
        root.Children.Add(BuildActivity());

        Grid.SetRow(root.Children[1], 1);
        Grid.SetRow(root.Children[2], 2);
        return root;
    }

    private Control BuildHeader()
    {
        var container = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush("#d7dee2"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 16)
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto)
            },
            RowSpacing = 12
        };

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        brand.Children.Add(BuildLogoMark(58));

        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(new TextBlock
        {
            Text = "HYVE Data Core",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("#12212b")
        });
        title.Children.Add(new TextBlock
        {
            Text = "Pattern-Based Encrypted Storage",
            FontSize = 13,
            Foreground = Brush("#667782")
        });
        brand.Children.Add(title);
        grid.Children.Add(brand);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        actions.Children.Add(Button("Create", CreateCoreAsync));
        actions.Children.Add(Button("Open", OpenCoreAsync));
        actions.Children.Add(Button("Keyfile", PickKeyFileAsync));
        actions.Children.Add(Button("Add Files", AddFilesAsync));
        actions.Children.Add(Button("Add Folder", AddFolderAsync));
        actions.Children.Add(Button("Verify", VerifyAsync));
        actions.Children.Add(Button("Doctor", DoctorAsync));
        actions.Children.Add(Button("Restore", RestoreAsync));
        actions.Children.Add(Button("Export", ExportReportAsync));
        actions.Children.Add(Button("Learn", ShowTutorialAsync));
        actions.Children.Add(PlainButton("Cancel", CancelCurrentOperationAsync));
        grid.Children.Add(actions);
        Grid.SetColumn(actions, 1);

        var inputs = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(180)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(180)),
                new ColumnDefinition(new GridLength(150))
            },
            ColumnSpacing = 10
        };
        inputs.Children.Add(Field("Name", _coreNameBox));
        inputs.Children.Add(Field("Core", _corePathBox));
        inputs.Children.Add(Field("Password", _passwordBox));
        inputs.Children.Add(Field("Recovery", _recoveryBox));
        Grid.SetColumn(inputs.Children[1], 1);
        Grid.SetColumn(inputs.Children[2], 2);
        Grid.SetColumn(inputs.Children[3], 3);
        grid.Children.Add(inputs);
        Grid.SetRow(inputs, 1);
        Grid.SetColumnSpan(inputs, 2);

        var securityInputs = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(180)),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10
        };
        securityInputs.Children.Add(Field("Key Derivation", _kdfBox));
        securityInputs.Children.Add(Field("Keyfile", _keyFileBox));
        Grid.SetColumn(securityInputs.Children[1], 1);
        grid.Children.Add(securityInputs);
        Grid.SetRow(securityInputs, 2);
        Grid.SetColumnSpan(securityInputs, 2);

        container.Child = grid;
        return container;
    }

    private Control BuildMain()
    {
        _mainTabs = new TabControl
        {
            Margin = new Thickness(20)
        };

        _mainTabs.Items.Add(new TabItem
        {
            Header = "Dashboard",
            Content = BuildDashboard()
        });
        _mainTabs.Items.Add(new TabItem
        {
            Header = "Tutorial",
            Content = BuildTutorial()
        });

        return _mainTabs;
    }

    private Control BuildDashboard()
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(300)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(360))
            },
            ColumnSpacing = 16
        };

        grid.Children.Add(BuildStatusPanel());
        grid.Children.Add(BuildFilePanel());
        grid.Children.Add(BuildPsoPanel());
        Grid.SetColumn(grid.Children[1], 1);
        Grid.SetColumn(grid.Children[2], 2);
        return grid;
    }

    private Control BuildTutorial()
    {
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(360))
            },
            ColumnSpacing = 16
        };

        var main = new StackPanel { Spacing = 14 };
        main.Children.Add(TutorialHero());
        main.Children.Add(TutorialSection(
            "Five-minute first run",
            "1. Type a core name and a strong password. Choose a recovery policy: standard for normal use, strong or max when repair capacity matters more than storage size.",
            "2. Select Create and choose a folder. HYVE creates a .hyvedata core, writes the manifest, stores encryption settings, creates the SQLite index, and prepares recovery metadata.",
            "3. Select Add Files or Add Folder. HYVE reads each file, records its original SHA-256 hash, compresses the stream, encrypts it into chunks, writes PSO metadata, and builds recovery shards.",
            "4. Select Verify. A healthy result means the manifest, index digest, chunk hashes, PSO metadata, and recovery shards agree with each other.",
            "5. Select Restore into an empty folder. HYVE reassembles chunks, decrypts them, decompresses the stream, writes the original files, and validates each restored file hash."));

        main.Children.Add(TutorialSection(
            "What a .hyvedata core contains",
            "core_manifest.json: the archive identity, version, creation time, recovery policy, and top-level settings.",
            "encryption.json: the key derivation settings and salt. The password is never stored.",
            "file_index.db: the SQLite index that maps files to chunks and PSO records.",
            "chunks/: encrypted AES-GCM payload files. These are the protected data blocks.",
            "pso/: Pattern Signature Object files that describe encrypted chunk structure for verification and future analysis.",
            "integrity/: signatures and digests used to catch accidental edits, missing data, and tampering.",
            "recovery/: Reed-Solomon data and parity shards used by Doctor when repair is possible."));

        main.Children.Add(TutorialSection(
            "How storing works",
            "HYVE does not save a plain copy of your file. It turns the file into a storage system with several layers.",
            "The pipeline is: original file -> SHA-256 hash -> Brotli compression -> AES-256-GCM encryption -> chunk files -> chunk hashes -> PSO metadata -> recovery shards -> root integrity signature.",
            "Compression happens before encryption because encrypted data should look random and does not compress well.",
            "Encryption happens before chunk storage so every chunk on disk is authenticated ciphertext, not readable file content."));

        main.Children.Add(TutorialSection(
            "How restore works",
            "Restore runs the pipeline backward, but only after checking the archive structure first.",
            "HYVE verifies chunk existence and hashes, checks PSO consistency, reassembles encrypted chunks in order, decrypts them with AES-GCM, decompresses the stream, and writes the original file path.",
            "After writing each file, HYVE hashes the restored bytes and compares them to the original SHA-256 value. If the hash does not match, restore fails instead of pretending the file is good."));

        main.Children.Add(TutorialSection(
            "What PSO means",
            "PSO stands for Pattern Signature Object. In this build, a PSO is verification and analysis metadata for an encrypted chunk.",
            "A PSO records entropy, byte distribution, a compact frequency map, the chunk hash, and creation time.",
            "PSO does not replace your chunk data in v0.4. It strengthens inspection today and leaves room for future reconstruction and visualization work later."));

        main.Children.Add(TutorialSection(
            "Repair expectations",
            "Doctor uses Reed-Solomon recovery shards. It can repair only when enough valid shards remain for the affected chunk group.",
            "standard uses 4 data shards + 2 parity shards. strong uses 6 data shards + 3 parity shards. max uses 8 data shards + 4 parity shards.",
            "If corruption exceeds the selected policy, HYVE reports Unrecoverable and restore should fail correctly. That is safer than silently returning damaged data.",
            "Best practice: run Verify after adding files, run Doctor only when Verify reports a problem, then run Verify again."));

        main.Children.Add(TutorialSection(
            "Security model",
            "Your password is transformed with PBKDF2-SHA256 and a unique salt. That derived key unlocks the archive.",
            "Each encrypted chunk uses AES-256-GCM with its own nonce. GCM authenticates the chunk, so changed ciphertext is detected during verification or restore.",
            "HYVE cannot recover a lost password. Keep the password separate from the archive, and test restore before relying on a core as your only backup.",
            "The current MVP is a local, software-first engine. It does not use cloud storage, hardware devices, AI repair, RF hardware, DNA storage, or quantum systems."));

        main.Children.Add(TutorialSection(
            "Status meanings",
            "Healthy: all required data and metadata validated.",
            "MissingChunks: one or more encrypted chunk files are gone. Run Doctor to attempt repair.",
            "CorruptedChunks: one or more chunk hashes, PSO records, or recovery shards do not match. Run Doctor, then Verify again.",
            "Unrecoverable: the archive cannot currently be repaired with the available data. Use another backup or an earlier copy of the core."));

        var side = new StackPanel { Spacing = 14 };
        side.Children.Add(TutorialLivePanel());
        side.Children.Add(TutorialChecklist());
        side.Children.Add(TutorialCliExamples());

        grid.Children.Add(main);
        grid.Children.Add(side);
        Grid.SetColumn(side, 1);

        scroll.Content = grid;
        return scroll;
    }

    private Control BuildStatusPanel()
    {
        var panel = Panel("Archive", out var body);
        body.Children.Add(StatusLine("Status", _statusText, 18, FontWeight.SemiBold));
        body.Children.Add(StatusLine("Files", _filesText));
        body.Children.Add(StatusLine("Chunks", _chunksText));
        body.Children.Add(StatusLine("Storage", _storageText));
        body.Children.Add(StatusLine("Recovery", _recoveryText));
        body.Children.Add(StatusLine("Shards", _shardsText));
        body.Children.Add(StatusLine("Entropy", _entropyText));
        return panel;
    }

    private Control BuildFilePanel()
    {
        var panel = Panel("Files", out var body);
        _filesList.BorderThickness = new Thickness(0);
        _filesList.Background = Brushes.Transparent;
        _filesList.ItemTemplate = new FuncDataTemplate<FileListItem>((item, _) =>
            item is null ? new TextBlock() : new Border
            {
                Padding = new Thickness(10, 8),
                BorderBrush = Brush("#e0e6e9"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = RowGrid(
                    new TextBlock { Text = item.Id, Foreground = Brush("#52636e") },
                    new TextBlock { Text = item.Path, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = item.Size, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brush("#52636e") })
            });
        body.Children.Add(_filesList);
        return panel;
    }

    private Control BuildPsoPanel()
    {
        var panel = Panel("PSO", out var body);
        _psoList.BorderThickness = new Thickness(0);
        _psoList.Background = Brushes.Transparent;
        _psoList.ItemTemplate = new FuncDataTemplate<PsoListItem>((item, _) =>
        {
            if (item is null)
            {
                return new TextBlock();
            }

            return new Border
            {
                Padding = new Thickness(10, 8),
                BorderBrush = Brush("#e0e6e9"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = new StackPanel
                {
                    Spacing = 5,
                    Children =
                    {
                        TwoColumnGrid(
                            new TextBlock { Text = item.ChunkId, Foreground = Brush("#12212b") },
                            new TextBlock { Text = item.ScoreText, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Brush("#52636e") }),
                        new ProgressBar
                        {
                            Minimum = 0,
                            Maximum = 1,
                            Value = item.Entropy,
                            Height = 6,
                            CornerRadius = new CornerRadius(3),
                            Foreground = Brush(item.Entropy > 0.9 ? "#168a68" : "#b88711"),
                            Background = Brush("#e7ecef")
                        }
                    }
                }
            };
        });
        body.Children.Add(_psoList);
        return panel;
    }

    private Control TutorialHero()
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(92)),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 14
        };

        grid.Children.Add(BuildLogoMark(76));

        var text = new StackPanel
        {
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = "HYVE Data Core Tutorial",
                    FontSize = 22,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brush("#12212b")
                },
                Paragraph("This guide explains what HYVE is doing, what each action means, and how to prove a core can protect and restore your files before you trust it with important data.")
            }
        };

        grid.Children.Add(text);
        Grid.SetColumn(text, 1);

        return new Border
        {
            Background = Brush("#ffffff"),
            BorderBrush = Brush("#d7dee2"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16),
            Child = grid
        };
    }

    private Control TutorialLivePanel()
    {
        _tutorialStatusText.TextWrapping = TextWrapping.Wrap;
        _tutorialStatusText.Foreground = Brush("#12212b");
        _tutorialStatusText.FontWeight = FontWeight.SemiBold;
        _tutorialActionText.TextWrapping = TextWrapping.Wrap;
        _tutorialActionText.Foreground = Brush("#344650");

        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                SectionTitle("Current core guide"),
                _tutorialStatusText,
                _tutorialActionText
            }
        };

        return TutorialBox(body);
    }

    private Control TutorialChecklist()
    {
        var body = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                SectionTitle("Trust checklist"),
                Paragraph("- Create a test core with files you can afford to delete."),
                Paragraph("- Add data, then Verify immediately."),
                Paragraph("- Restore into a separate empty folder."),
                Paragraph("- Compare restored files with the originals."),
                Paragraph("- Corrupt or remove a copied chunk and confirm Verify detects it."),
                Paragraph("- Run Doctor and confirm it repairs or fails clearly."),
                Paragraph("- Keep at least one independent backup outside the .hyvedata core.")
            }
        };

        return TutorialBox(body);
    }

    private Control TutorialCliExamples()
    {
        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                SectionTitle("CLI reference"),
                Paragraph("The desktop app and CLI use the same engine. These commands are useful for repeatable tests and support reports."),
                CodeBlock(
                    "hyvedatacore create --name \"My Data Core\" --out \"./mydata.hyvedata\" --password-stdin",
                    "hyvedatacore add --core \"./mydata.hyvedata\" --path \"./files\" --password-stdin",
                    "hyvedatacore verify --core \"./mydata.hyvedata\" --password-stdin",
                    "hyvedatacore doctor --core \"./mydata.hyvedata\" --password-stdin",
                    "hyvedatacore restore --core \"./mydata.hyvedata\" --out \"./restore\" --password-stdin",
                    "hyvedatacore export-report --core \"./mydata.hyvedata\" --out \"./hyve-report.json\" --password-stdin")
            }
        };

        return TutorialBox(body);
    }

    private static Control TutorialSection(string title, params string[] paragraphs)
    {
        var body = new StackPanel
        {
            Spacing = 8
        };

        body.Children.Add(SectionTitle(title));
        foreach (var paragraph in paragraphs)
        {
            body.Children.Add(Paragraph(paragraph));
        }

        return TutorialBox(body);
    }

    private static Border TutorialBox(Control child)
    {
        return new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush("#d7dee2"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Child = child
        };
    }

    private static TextBlock SectionTitle(string text)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("#12212b"),
            TextWrapping = TextWrapping.Wrap
        };
    }

    private static TextBlock Paragraph(string text)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 13,
            LineHeight = 19,
            Foreground = Brush("#344650"),
            TextWrapping = TextWrapping.Wrap
        };
    }

    private static TextBox CodeBlock(params string[] lines)
    {
        return new TextBox
        {
            Text = string.Join(Environment.NewLine, lines),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Foreground = Brush("#12212b"),
            Background = Brush("#eef3f4"),
            BorderBrush = Brush("#d7dee2"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            MinHeight = 168
        };
    }

    private Control BuildActivity()
    {
        return new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush("#d7dee2"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 10),
            Child = _activityText
        };
    }

    private Border Panel(string title, out StackPanel body)
    {
        body = new StackPanel
        {
            Background = Brushes.White,
            Spacing = 10
        };

        var border = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush("#d7dee2"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Child = body
        };

        body.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("#12212b")
        });

        return border;
    }

    private static Control Field(string label, Control control)
    {
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = label, FontSize = 12, Foreground = Brush("#52636e") },
                control
            }
        };
    }

    private static Control StatusLine(string label, TextBlock value, double fontSize = 14, FontWeight? weight = null)
    {
        value.FontSize = fontSize;
        value.FontWeight = weight ?? FontWeight.Normal;
        value.Foreground = Brush("#12212b");
        value.Text = "-";

        return new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = label, FontSize = 12, Foreground = Brush("#52636e") },
                value
            }
        };
    }

    private static Grid RowGrid(Control left, Control middle, Control right)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(95)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(88))
            }
        };
        grid.Children.Add(left);
        grid.Children.Add(middle);
        grid.Children.Add(right);
        Grid.SetColumn(middle, 1);
        Grid.SetColumn(right, 2);
        return grid;
    }

    private static Grid TwoColumnGrid(Control left, Control right)
    {
        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(70))
            }
        };
        grid.Children.Add(left);
        grid.Children.Add(right);
        Grid.SetColumn(right, 1);
        return grid;
    }

    private static Control BuildLogoMark(double size)
    {
        var canvas = new Canvas
        {
            Width = size,
            Height = size
        };

        var scale = size / 100d;
        AddPolygon(canvas, scale, "#102029", [(50, 6), (88, 28), (88, 72), (50, 94), (12, 72), (12, 28)]);
        AddPolygon(canvas, scale, "#27C7B8", [(50, 14), (80, 32), (80, 68), (50, 86), (20, 68), (20, 32)]);
        AddPolygon(canvas, scale, "#102029", [(50, 27), (68, 38), (68, 62), (50, 73), (32, 62), (32, 38)]);
        AddPolygon(canvas, scale, "#F8FBFC", [(50, 36), (60, 42), (60, 58), (50, 64), (40, 58), (40, 42)]);
        AddPolygon(canvas, scale, "#102029", [(50, 42), (56, 46), (56, 54), (50, 58), (44, 54), (44, 46)]);
        AddLine(canvas, scale, 40, 42, 22, 32);
        AddLine(canvas, scale, 60, 42, 78, 32);
        AddLine(canvas, scale, 40, 58, 22, 68);
        AddLine(canvas, scale, 60, 58, 78, 68);
        AddLine(canvas, scale, 50, 36, 50, 20);
        AddLine(canvas, scale, 50, 64, 50, 80);
        foreach (var point in new[] { (22d, 32d), (78d, 32d), (22d, 68d), (78d, 68d), (50d, 20d), (50d, 80d) })
        {
            AddCircle(canvas, scale, point.Item1, point.Item2, 3.2, "#F8FBFC");
        }

        AddCircle(canvas, scale, 50, 50, 3.6, "#F2B84B");
        return canvas;
    }

    private static void AddPolygon(Canvas canvas, double scale, string color, IReadOnlyList<(double X, double Y)> points)
    {
        var polygon = new Polygon
        {
            Fill = Brush(color),
            Points = [.. points.Select(point => new Point(point.X * scale, point.Y * scale))]
        };
        canvas.Children.Add(polygon);
    }

    private static void AddLine(Canvas canvas, double scale, double x1, double y1, double x2, double y2)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = new Point(x1 * scale, y1 * scale),
            EndPoint = new Point(x2 * scale, y2 * scale),
            Stroke = Brush("#F2B84B"),
            StrokeThickness = 3.2 * scale,
            StrokeLineCap = PenLineCap.Round
        });
    }

    private static void AddCircle(Canvas canvas, double scale, double x, double y, double radius, string color)
    {
        var ellipse = new Ellipse
        {
            Width = radius * 2 * scale,
            Height = radius * 2 * scale,
            Fill = Brush(color)
        };
        Canvas.SetLeft(ellipse, (x - radius) * scale);
        Canvas.SetTop(ellipse, (y - radius) * scale);
        canvas.Children.Add(ellipse);
    }

    private Button Button(string text, Func<Task> action)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 78,
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6)
        };
        button.Click += async (_, _) => await RunUiActionAsync(action);
        return button;
    }

    private Button PlainButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 78,
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6)
        };
        button.Click += async (_, _) => await action();
        return button;
    }

    private async Task RunUiActionAsync(Func<Task> action)
    {
        try
        {
            _operationCancellation?.Dispose();
            _operationCancellation = new CancellationTokenSource();
            _operationProgress = new Progress<HyveOperationProgress>(progress =>
            {
                var count = progress.Completed.HasValue && progress.Total.HasValue
                    ? $" {progress.Completed}/{progress.Total}"
                    : string.Empty;
                var item = string.IsNullOrWhiteSpace(progress.Item) ? string.Empty : $" - {progress.Item}";
                Log($"{progress.Operation}: {progress.Phase}{count}{item}");
            });
            SetBusy(true);
            await action();
        }
        catch (OperationCanceledException)
        {
            Log("Operation cancelled");
        }
        catch (Exception ex)
        {
            Log(ex.Message);
        }
        finally
        {
            SetBusy(false);
            _operationCancellation?.Dispose();
            _operationCancellation = null;
            _operationProgress = null;
        }
    }

    private Task ShowTutorialAsync()
    {
        if (_mainTabs is not null)
        {
            _mainTabs.SelectedIndex = 1;
        }

        return Task.CompletedTask;
    }

    private Task CancelCurrentOperationAsync()
    {
        _operationCancellation?.Cancel();
        Log("Cancellation requested");
        return Task.CompletedTask;
    }

    private async Task CreateCoreAsync()
    {
        var parent = await PickFolderAsync("Create core");
        if (parent is null)
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(_coreNameBox.Text) ? "My Data Core" : _coreNameBox.Text.Trim();
        var folderName = name.EndsWith(".hyvedata", StringComparison.OrdinalIgnoreCase)
            ? name
            : $"{name.Replace(' ', '_')}.hyvedata";
        var path = System.IO.Path.Combine(parent, folderName);
        var recovery = RecoveryPolicy.FromName(_recoveryBox.SelectedItem?.ToString());
        await Task.Run(() => _engine.Create(name, path, GetPassword(), new CoreCreationOptions
        {
            RecoveryPolicy = recovery,
            KeyDerivation = GetKeyDerivation(),
            KeyFilePath = GetKeyFilePath()
        }, _operationProgress, CurrentCancellationToken));
        _corePath = path;
        _corePathBox.Text = path;
        Log($"Created {System.IO.Path.GetFileName(path)}");
        await RefreshAsync();
    }

    private async Task OpenCoreAsync()
    {
        var path = await PickFolderAsync("Open core");
        if (path is null)
        {
            return;
        }

        _corePath = path;
        _corePathBox.Text = path;
        await RefreshAsync();
    }

    private async Task PickKeyFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select keyfile",
            AllowMultiple = false
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            _keyFileBox.Text = path;
            Log($"Keyfile selected: {System.IO.Path.GetFileName(path)}");
        }
    }

    private async Task AddFilesAsync()
    {
        var core = RequireCore();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add files",
            AllowMultiple = true
        });
        foreach (var file in files)
        {
            if (file.TryGetLocalPath() is { } path)
            {
                await Task.Run(() => _engine.Add(core, path, GetPassword(), GetAccessOptions(), _operationProgress, CurrentCancellationToken));
            }
        }

        Log($"Added {files.Count} file(s)");
        await RefreshAsync();
    }

    private async Task AddFolderAsync()
    {
        var core = RequireCore();
        var folder = await PickFolderAsync("Add folder");
        if (folder is null)
        {
            return;
        }

        await Task.Run(() => _engine.Add(core, folder, GetPassword(), GetAccessOptions(), _operationProgress, CurrentCancellationToken));
        Log($"Added {System.IO.Path.GetFileName(folder)}");
        await RefreshAsync();
    }

    private async Task VerifyAsync()
    {
        var core = RequireCore();
        var report = await Task.Run(() => _engine.Verify(core, GetPassword(), GetAccessOptions(), _operationProgress, CurrentCancellationToken));
        Log($"Verify: {report.Status}");
        await RefreshAsync();
    }

    private async Task DoctorAsync()
    {
        var core = RequireCore();
        var repair = await Task.Run(() => _engine.Repair(core, GetPassword(), GetAccessOptions(), _operationProgress, CurrentCancellationToken));
        Log($"Doctor: {repair.BeforeStatus} -> {repair.AfterStatus}");
        await RefreshAsync();
    }

    private async Task RestoreAsync()
    {
        var core = RequireCore();
        var output = await PickFolderAsync("Restore");
        if (output is null)
        {
            return;
        }

        var restored = await Task.Run(() => _engine.Restore(core, output, GetPassword(), GetAccessOptions(), _operationProgress, CurrentCancellationToken));
        Log($"Restored {restored.Count} file(s)");
        await RefreshAsync();
    }

    private async Task ExportReportAsync()
    {
        var core = RequireCore();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export report",
            SuggestedFileName = "hyve-report.json",
            DefaultExtension = "json"
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        var report = await Task.Run(() => _engine.Inspect(core, GetPassword(), GetAccessOptions(), _operationProgress, CurrentCancellationToken));
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Log($"Exported {System.IO.Path.GetFileName(path)}");
    }

    private async Task RefreshAsync()
    {
        var core = RequireCore();
        var password = GetPassword();
        var access = GetAccessOptions();
        var inspection = await Task.Run(() => _engine.Inspect(core, password, access, _operationProgress, CurrentCancellationToken));
        var files = await Task.Run(() => _engine.ListFiles(core, password, access));
        _inspection = inspection;

        _statusText.Text = inspection.Status.ToString();
        _statusText.Foreground = Brush(inspection.Status == IntegrityStatus.Healthy ? "#168a68" : "#b33b32");
        _filesText.Text = inspection.FileCount.ToString();
        _chunksText.Text = inspection.ChunkCount.ToString();
        _storageText.Text = $"{FormatBytes(inspection.OriginalBytes)} -> {FormatBytes(inspection.EncryptedChunkBytes)}";
        _recoveryText.Text = $"{inspection.RecoveryDataShards} data + {inspection.RecoveryParityShards} parity";
        _shardsText.Text = $"{inspection.ValidRecoveryShards} valid / {inspection.MissingRecoveryShards} missing / {inspection.CorruptedRecoveryShards} corrupted";
        _entropyText.Text = $"{inspection.AverageEntropy:0.000000} avg";

        _files.Clear();
        foreach (var file in files)
        {
            _files.Add(new FileListItem(file.Id, file.Path, FormatBytes(file.Size)));
        }

        _pso.Clear();
        foreach (var pso in inspection.PsoSummaries.OrderBy(p => p.ChunkId))
        {
            _pso.Add(new PsoListItem(pso.ChunkId, pso.EntropyScore));
        }

        UpdateTutorialContext(inspection);
    }

    private void UpdateTutorialContext(CoreInspectionReport? inspection)
    {
        if (string.IsNullOrWhiteSpace(_corePath))
        {
            _tutorialStatusText.Text = "No core selected.";
            _tutorialStatusText.Foreground = Brush("#52636e");
            _tutorialActionText.Text = "Start with Create for a new .hyvedata core, or Open an existing core. Add a password before running Verify, Doctor, Restore, or Export.";
            return;
        }

        if (inspection is null)
        {
            _tutorialStatusText.Text = $"Core selected: {System.IO.Path.GetFileName(_corePath)}";
            _tutorialStatusText.Foreground = Brush("#52636e");
            _tutorialActionText.Text = "Enter the password and run Verify. HYVE will inspect the manifest, index digest, chunks, PSO records, and recovery shards.";
            return;
        }

        _tutorialStatusText.Text = $"{inspection.Status} - {inspection.FileCount} file(s), {inspection.ChunkCount} chunk(s), {inspection.ValidRecoveryShards} valid recovery shard(s).";
        _tutorialStatusText.Foreground = Brush(inspection.Status == IntegrityStatus.Healthy ? "#168a68" : "#b33b32");
        _tutorialActionText.Text = inspection.Status switch
        {
            IntegrityStatus.Healthy => "This core is currently healthy. A good next proof is Restore into an empty folder and confirm the restored files open correctly.",
            IntegrityStatus.MissingChunks => "One or more chunks are missing. Run Doctor to attempt Reed-Solomon repair, then run Verify again before restoring.",
            IntegrityStatus.CorruptedChunks => "One or more chunks, PSO records, or recovery shards do not match. Run Doctor, then Verify again. Restore should be attempted only after a healthy result.",
            IntegrityStatus.Unrecoverable => "The core cannot currently be repaired with the available data. Keep this report, preserve the damaged core, and restore from another backup if you have one.",
            _ => "Run Verify again and export a report if the status is unclear."
        };
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    private string RequireCore()
    {
        return !string.IsNullOrWhiteSpace(_corePath)
            ? _corePath
            : throw new InvalidOperationException("No core selected.");
    }

    private string GetPassword()
    {
        return !string.IsNullOrEmpty(_passwordBox.Text)
            ? _passwordBox.Text
            : throw new InvalidOperationException("Password is required.");
    }

    private CoreAccessOptions GetAccessOptions()
    {
        return new CoreAccessOptions { KeyFilePath = GetKeyFilePath() };
    }

    private string? GetKeyFilePath()
    {
        return string.IsNullOrWhiteSpace(_keyFileBox.Text) ? null : _keyFileBox.Text;
    }

    private KeyDerivationMode GetKeyDerivation()
    {
        return string.Equals(_kdfBox.SelectedItem?.ToString(), "Argon2id", StringComparison.OrdinalIgnoreCase)
            ? KeyDerivationMode.Argon2id
            : KeyDerivationMode.Pbkdf2;
    }

    private CancellationToken CurrentCancellationToken => _operationCancellation?.Token ?? CancellationToken.None;

    private void SetBusy(bool busy)
    {
        Cursor = busy ? new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Wait) : null;
    }

    private void Log(string message)
    {
        _activityText.Text = $"{DateTime.Now:t}  {message}";
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var size = (double)bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} {units[unit]}" : $"{size:0.##} {units[unit]}";
    }

    private static IBrush Brush(string color)
    {
        return new SolidColorBrush(Color.Parse(color));
    }

    private sealed record FileListItem(string Id, string Path, string Size);
    private sealed record PsoListItem(string ChunkId, double Entropy)
    {
        public string ScoreText => Entropy.ToString("0.000000");
    }
}
