// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BMS.Blueprint;
using BMS.Core;

namespace BMS.App;

/// <summary>Blueprint Creator: upload a 4-view sheet and generate a BeamNG car.</summary>
public sealed class BlueprintWizardWindow : Window
{
    private static readonly IBrush Page = Brush("#0E1014");
    private static readonly IBrush Card = Brush("#16181D");
    private static readonly IBrush Preview = Brush("#101216");
    private static readonly IBrush Line = Brush("#2A2F38");
    private static readonly IBrush Orange = Brush("#FF6B00");
    private static readonly IBrush MutedBrush = Brush("#8B93A1");
    private static readonly IBrush White = Brush("#F4F6F8");

    private readonly StudioSession _session;
    private readonly TextBlock _exampleHeader = HeaderLabel("BLUEPRINT EXAMPLE");
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
    private readonly TextBox _carName = new()
    {
        Watermark = "e.g. Hirochi Apex GT (2026)",
        Background = Brush("#101216"),
        Foreground = White,
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(12, 10),
        FontSize = 14
    };
    private readonly TextBlock _status = new()
    {
        Text = "UPLOAD A BLUEPRINT TO GENERATE",
        Foreground = White,
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        LetterSpacing = 0.6,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock _percent = new()
    {
        Text = "0%",
        Foreground = Orange,
        FontWeight = FontWeight.Bold,
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly ProgressBar _progress = new()
    {
        Minimum = 0,
        Maximum = 100,
        Height = 6,
        Foreground = Orange,
        Background = Brush("#23272F"),
        CornerRadius = new CornerRadius(3)
    };
    private readonly TextBlock _error = new()
    {
        Foreground = Brush("#FF8A7A"),
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        IsVisible = false
    };
    private readonly Border[] _anglePills = new Border[4];
    private readonly TextBlock[] _angleMarks = new TextBlock[4];
    private readonly Button _generate;
    private readonly Button _import;
    private string? _photoPath;
    private bool _viewsReady;
    private bool _nameTouched;
    private bool _busy;
    private CancellationTokenSource? _cancel;

    public bool Built { get; private set; }

    public BlueprintWizardWindow(StudioSession session)
    {
        _session = session;
        Title = "BeamNG Blueprint Creator";
        Width = 1280;
        Height = 720;
        MinWidth = 1160;
        MinHeight = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Page;

        _import = DarkButton("IMPORT BLUEPRINT", orangeEdge: true);
        _import.Content = ImportLabel();
        _generate = new Button
        {
            Content = "GENERATE BEAMNG MOD  >",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(16, 14),
            FontWeight = FontWeight.Bold,
            FontSize = 15,
            Background = Orange,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12)
        };

        _preview.Source = LoadExampleBitmap();
        Content = BuildLayout();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        _carName.TextChanged += (_, _) =>
        {
            if (_carName.IsKeyboardFocusWithin) _nameTouched = true;
        };
        _import.Click += async (_, _) => await ChooseAsync();
        _generate.Click += async (_, _) => await GenerateAsync();
        SetAngles(false);
    }

    private Control BuildLayout()
    {
        var root = new DockPanel { Margin = new Thickness(22, 16, 22, 18) };
        var header = BuildHeader();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var shell = new Border
        {
            Margin = new Thickness(0, 14, 0, 0),
            Padding = new Thickness(18),
            Background = Card,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18)
        };
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("1.38*,1*") };
        columns.Children.Add(BuildLeft());
        var right = BuildRight();
        Grid.SetColumn(right, 1);
        columns.Children.Add(right);
        shell.Child = columns;
        root.Children.Add(shell);
        return root;
    }

    private Control BuildHeader()
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 48 };
        var back = DarkButton("< BACK", orangeEdge: false);
        back.Click += (_, _) =>
        {
            if (_busy) _cancel?.Cancel();
            Close();
        };
        header.Children.Add(back);

        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 10
        };
        title.Children.Add(new BeamNgMark());
        title.Children.Add(new TextBlock
        {
            Text = "BEAMNG",
            Foreground = Orange,
            FontWeight = FontWeight.Bold,
            FontSize = 20,
            LetterSpacing = 1.1,
            VerticalAlignment = VerticalAlignment.Center
        });
        title.Children.Add(new TextBlock
        {
            Text = "BLUEPRINT CREATOR",
            Foreground = White,
            FontWeight = FontWeight.Bold,
            FontSize = 20,
            LetterSpacing = 1.1,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

        var settings = DarkButton("⚙   SETTINGS", orangeEdge: false);
        settings.Click += async (_, _) => await ShowSettingsAsync();
        Grid.SetColumn(settings, 2);
        header.Children.Add(settings);
        return header;
    }

    private Control BuildLeft()
    {
        var left = new DockPanel { Margin = new Thickness(0, 0, 16, 0) };
        DockPanel.SetDock(_exampleHeader, Dock.Top);
        left.Children.Add(_exampleHeader);

        var checks = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            Margin = new Thickness(0, 12, 0, 0),
            Height = 78
        };
        checks.Children.Add(CheckCard("CAR NAME", "Included on the sheet"));
        var angles = CheckCard("4 ANGLES", "Side, Front, Top, Rear");
        Grid.SetColumn(angles, 1);
        checks.Children.Add(angles);
        var clean = CheckCard("CLEAN LAYOUT", "Flat orthographic PNG / JPG");
        Grid.SetColumn(clean, 2);
        checks.Children.Add(clean);
        DockPanel.SetDock(checks, Dock.Bottom);
        left.Children.Add(checks);

        var frame = new Border
        {
            Margin = new Thickness(0, 10, 0, 0),
            Background = Preview,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            Child = _preview
        };
        left.Children.Add(frame);
        return left;
    }

    private Control BuildRight()
    {
        var right = new StackPanel { Spacing = 10, Margin = new Thickness(8, 0, 0, 0) };
        right.Children.Add(HeaderLabel("YOUR BLUEPRINT"));
        right.Children.Add(new TextBlock
        {
            Text = "CAR NAME",
            Foreground = MutedBrush,
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            LetterSpacing = 0.8
        });
        right.Children.Add(_carName);

        var drop = new BlueprintDropZone { MinHeight = 148 };
        drop.Child = new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        ((StackPanel)drop.Child).Children.Add(new UploadMark { HorizontalAlignment = HorizontalAlignment.Center });
        ((StackPanel)drop.Child).Children.Add(new TextBlock
        {
            Text = "DROP BLUEPRINT IMAGE",
            FontWeight = FontWeight.Bold,
            FontSize = 15,
            Foreground = White,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        ((StackPanel)drop.Child).Children.Add(new TextBlock
        {
            Text = "or click to browse (PNG, JPG)",
            Foreground = MutedBrush,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        drop.PointerPressed += async (_, _) => await ChooseAsync();
        DragDrop.SetAllowDrop(drop, true);
        drop.AddHandler(DragDrop.DropEvent, OnDrop);
        right.Children.Add(drop);
        right.Children.Add(_import);

        var pills = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            Margin = new Thickness(0, 4, 0, 2)
        };
        var labels = new[] { "1   SIDE", "2   FRONT", "3   TOP", "4   REAR" };
        for (var i = 0; i < 4; i++)
        {
            var pill = AnglePill(labels[i], out var mark);
            _anglePills[i] = pill;
            _angleMarks[i] = mark;
            Grid.SetColumn(pill, i % 2);
            Grid.SetRow(pill, i / 2);
            pill.Margin = new Thickness(i % 2 == 0 ? 0 : 6, i < 2 ? 0 : 6, i % 2 == 0 ? 6 : 0, 0);
            pills.Children.Add(pill);
        }
        right.Children.Add(pills);
        right.Children.Add(_generate);

        var progressHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 4, 2, 0) };
        progressHead.Children.Add(_status);
        Grid.SetColumn(_percent, 1);
        progressHead.Children.Add(_percent);
        right.Children.Add(progressHead);
        right.Children.Add(_progress);
        right.Children.Add(_error);
        return right;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (_busy) return;
        var path = e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(IsBlueprintImage);
        if (path == null) return;
        await AcceptImageAsync(path);
    }

    private async Task ChooseAsync()
    {
        if (_busy) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import blueprint image",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Blueprint image") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } }
            }
        });
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path == null) return;
        await AcceptImageAsync(path);
    }

    private async Task AcceptImageAsync(string path)
    {
        _photoPath = path;
        _nameTouched = false;
        _error.IsVisible = false;
        try
        {
            _preview.Source = new Bitmap(path);
            _exampleHeader.Text = "UPLOADED BLUEPRINT";
        }
        catch (Exception ex)
        {
            ShowError("Could not open that image. " + ex.Message);
            return;
        }

        SetStatus("READING BLUEPRINT...", 0);
        var detected = false;
        string? name = null;
        try
        {
            detected = await Task.Run(() => BlueprintMorphAnalyzer.DetectIsFourViewBlueprint(path));
            name = CarModelName.FromFilename(path);
            if (string.IsNullOrWhiteSpace(name))
            {
                var caption = await BlueprintCaptionOcr.ReadBannerTextAsync(path);
                name = CarModelName.FromCaption(caption);
            }
        }
        catch
        {
            detected = false;
        }

        _viewsReady = detected;
        SetAngles(detected);
        if (!_nameTouched && !string.IsNullOrWhiteSpace(name))
            _carName.Text = name;
        var pixels = (_preview.Source as Bitmap)?.PixelSize;
        var resolution = pixels == null ? "unknown" : pixels.Value.Width + "x" + pixels.Value.Height;
        AppRunLogger.Write("blueprint uploaded path=" + path + " resolution=" + resolution + " carName=" + (_carName.Text ?? ""));
        SetStatus(detected ? "4 ORTHOGRAPHIC VIEWS DETECTED" : "BLUEPRINT LOADED", 0);
    }

    private async Task GenerateAsync()
    {
        if (_busy) return;
        if (string.IsNullOrWhiteSpace(_photoPath))
        {
            ShowError("Import a blueprint image first.");
            return;
        }

        _error.IsVisible = false;
        _busy = true;
        _generate.IsEnabled = false;
        _import.IsEnabled = false;
        _cancel = new CancellationTokenSource();
        SetStatus("STARTING LOCAL HUNYUAN3D AND BLENDER...", 2);
        var token = _cancel.Token;
        var photo = _photoPath;
        var carName = _carName.Text?.Trim();
        var mode = _viewsReady ? "blueprint" : "auto";
        AppRunLogger.Write("generate requested path=" + photo + " mode=" + mode + " carName=" + (carName ?? ""));
        try
        {
            var progress = new Progress<LocalAiProgress>(update =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    var percent = update.Percent >= 0 ? update.Percent : (int)_progress.Value;
                    var line = string.IsNullOrWhiteSpace(update.Line) ? _status.Text ?? "" : update.Line;
                    SetStatus(line, percent);
                });
            });
            var built = await Task.Run(async () => await BlueprintHy3dPipeline.GenerateAsync(photo, mode, progress, token, carName), token);
            _session.Edit("Hunyuan3D Blender car", () => BlueprintHy3dPipeline.ApplyToProject(_session.Project, built));
            if (!string.IsNullOrWhiteSpace(carName))
                _session.Project.Name = carName;
            Built = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            AppRunLogger.Write("generate cancelled");
            _busy = false;
            _generate.IsEnabled = true;
            _import.IsEnabled = true;
            SetStatus("GENERATION CANCELLED", (int)_progress.Value);
        }
        catch (Exception ex)
        {
            AppRunLogger.WriteException("generate", ex);
            _busy = false;
            _generate.IsEnabled = true;
            _import.IsEnabled = true;
            ShowError(ex.Message);
        }
        finally
        {
            _cancel?.Dispose();
            _cancel = null;
        }
    }

    private async Task ShowSettingsAsync()
    {
        var dialog = new Window
        {
            Title = "Settings",
            Width = 480,
            Height = 520,
            MinHeight = 520,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Page,
            CanResize = false
        };
        var beam = new TextBox
        {
            Text = _session.Settings.BeamNGInstallFolder ?? "",
            Watermark = "BeamNG.drive folder",
            Background = Card,
            Foreground = White,
            BorderBrush = Line,
            CornerRadius = new CornerRadius(8)
        };
        var mods = new TextBox
        {
            Text = _session.Project.BeamNGModsFolder ?? "",
            Watermark = "BeamNG mods folder",
            Background = Card,
            Foreground = White,
            BorderBrush = Line,
            CornerRadius = new CornerRadius(8)
        };
        var mechanical = new CheckBox
        {
            Content = "Include Undercarriage/Mechanical",
            IsChecked = _session.Settings.IncludeMechanicalMeshes,
            Foreground = White
        };
        var browseBeam = DarkButton("CHOOSE BEAMNG.DRIVE FOLDER", false);
        browseBeam.Click += async (_, _) =>
        {
            var folders = await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose BeamNG.drive folder" });
            var path = folders.Count == 0 ? null : folders[0].TryGetLocalPath();
            if (path != null) beam.Text = path;
        };
        var browseMods = DarkButton("CHOOSE MODS FOLDER", false);
        browseMods.Click += async (_, _) =>
        {
            var folders = await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "BeamNG mods folder" });
            var path = folders.Count == 0 ? null : folders[0].TryGetLocalPath();
            if (path != null) mods.Text = path;
        };
        var done = new Button
        {
            Content = "DONE",
            Background = Orange,
            Foreground = Brushes.White,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(18, 8),
            CornerRadius = new CornerRadius(8)
        };
        done.Click += (_, _) =>
        {
            _session.Settings.BeamNGInstallFolder = string.IsNullOrWhiteSpace(beam.Text) ? null : beam.Text.Trim();
            _session.Settings.IncludeMechanicalMeshes = mechanical.IsChecked == true;
            _session.Settings.Save();
            if (!string.IsNullOrWhiteSpace(mods.Text))
                _session.Project.BeamNGModsFolder = mods.Text.Trim();
            dialog.Close();
        };
        dialog.Content = new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(18),
            Background = Card,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "SETTINGS", FontWeight = FontWeight.Bold, FontSize = 18, Foreground = White },
                    new TextBlock { Text = "BEAMNG.DRIVE FOLDER", Foreground = MutedBrush, FontSize = 11, FontWeight = FontWeight.Bold },
                    beam,
                    browseBeam,
                    new TextBlock { Text = "BEAMNG.DRIVE MODS FOLDER", Foreground = MutedBrush, FontSize = 11, FontWeight = FontWeight.Bold },
                    mods,
                    browseMods,
                    mechanical,
                    done
                }
            }
        };
        await dialog.ShowDialog(this);
    }

    private void SetAngles(bool ready)
    {
        for (var i = 0; i < 4; i++)
        {
            _angleMarks[i].Text = ready ? "✓" : "○";
            _angleMarks[i].Foreground = ready ? Orange : Brush("#6C7380");
            _anglePills[i].BorderBrush = ready ? Orange : Line;
            _anglePills[i].Background = ready ? Brush("#24180F") : Brush("#15181D");
        }
    }

    private void SetStatus(string line, int percent)
    {
        _status.Text = (line ?? "").Trim().ToUpperInvariant();
        var clamped = Math.Clamp(percent, 0, 100);
        _progress.Value = clamped;
        _percent.Text = clamped + "%";
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.IsVisible = true;
        SetStatus(message, (int)_progress.Value);
    }

    private static Border CheckCard(string title, string detail)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = Orange,
            Child = new TextBlock
            {
                Text = "✓",
                Foreground = Brushes.White,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            }
        });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, Foreground = White, FontWeight = FontWeight.Bold, FontSize = 12 });
        text.Children.Add(new TextBlock { Text = detail, Foreground = MutedBrush, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);
        return new Border
        {
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(10, 8),
            Background = Brush("#14171C"),
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = row
        };
    }

    private static Border AnglePill(string label, out TextBlock mark)
    {
        mark = new TextBlock
        {
            Text = "○",
            FontSize = 14,
            Foreground = Brush("#6C7380"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(mark);
        row.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = White,
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        });
        return new Border
        {
            Padding = new Thickness(10, 8),
            Background = Brush("#14171C"),
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = row
        };
    }

    private static Button DarkButton(string text, bool orangeEdge) => new()
    {
        Content = text,
        Padding = new Thickness(14, 8),
        Background = Brush("#16181D"),
        Foreground = White,
        BorderBrush = orangeEdge ? Orange : Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        FontWeight = FontWeight.SemiBold,
        HorizontalAlignment = orangeEdge ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };

    private static TextBlock HeaderLabel(string text) => new()
    {
        Text = text,
        Foreground = MutedBrush,
        FontSize = 11,
        FontWeight = FontWeight.Bold,
        LetterSpacing = 1.0,
        Margin = new Thickness(2, 0, 0, 0)
    };

    private static bool IsBlueprintImage(string? path) =>
        path != null && (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase));

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    private static Bitmap LoadExampleBitmap()
    {
        using var stream = AssetLoader.Open(new Uri("avares://BeamNGModStudio/Assets/hirochi_apex_gt_example.png"));
        return new Bitmap(stream);
    }

    private static Control ImportLabel()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        row.Children.Add(new UploadMark { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock
        {
            Text = "IMPORT BLUEPRINT",
            Foreground = White,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        return row;
    }

    private sealed class BeamNgMark : Control
    {
        public BeamNgMark()
        {
            Width = 26;
            Height = 24;
        }

        public override void Render(DrawingContext context)
        {
            var pen = new Pen(Orange, 2.2);
            var top = new Point(13, 4);
            var left = new Point(4, 20);
            var right = new Point(22, 20);
            context.DrawLine(pen, top, left);
            context.DrawLine(pen, left, right);
            context.DrawLine(pen, right, top);
            context.DrawEllipse(Orange, null, top, 3.1, 3.1);
            context.DrawEllipse(Orange, null, left, 3.1, 3.1);
            context.DrawEllipse(Orange, null, right, 3.1, 3.1);
        }
    }

    private sealed class UploadMark : Control
    {
        public UploadMark()
        {
            Width = 28;
            Height = 24;
        }

        public override void Render(DrawingContext context)
        {
            var pen = new Pen(Orange, 1.8);
            var w = Bounds.Width;
            var h = Bounds.Height;
            context.DrawLine(pen, new Point(w * 0.5, h * 0.12), new Point(w * 0.5, h * 0.62));
            context.DrawLine(pen, new Point(w * 0.5, h * 0.12), new Point(w * 0.32, h * 0.32));
            context.DrawLine(pen, new Point(w * 0.5, h * 0.12), new Point(w * 0.68, h * 0.32));
            context.DrawLine(pen, new Point(w * 0.18, h * 0.58), new Point(w * 0.18, h * 0.86));
            context.DrawLine(pen, new Point(w * 0.18, h * 0.86), new Point(w * 0.82, h * 0.86));
            context.DrawLine(pen, new Point(w * 0.82, h * 0.86), new Point(w * 0.82, h * 0.58));
        }
    }
}
