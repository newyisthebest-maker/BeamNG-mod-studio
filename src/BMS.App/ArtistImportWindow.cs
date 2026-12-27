// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BMS.Geometry;

namespace BMS.App;

/// <summary>Drops an artist car into the studio through silent headless Blender.</summary>
public sealed class ArtistImportWindow : Window
{
    private readonly StudioSession _session;
    private readonly StackPanel _body = new() { Spacing = 10 };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 100, Height = 10, IsVisible = false };
    private readonly TextBlock _status = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Foreground = Brushes.White,
        FontSize = 13
    };
    private readonly CancellationTokenSource _cancel = new();

    public bool Built { get; private set; }

    public ArtistImportWindow(StudioSession session)
    {
        _session = session;
        Title = "Import Artist 3D Car";
        Width = 720;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#111317");
        var root = new Border
        {
            Margin = new Thickness(28),
            Padding = new Thickness(28),
            Background = Brush("#181A20"),
            BorderBrush = Brush("#262A33"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Child = new DockPanel()
        };
        var dock = (DockPanel)root.Child!;
        var progress = new StackPanel { Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
        progress.Children.Add(_bar);
        progress.Children.Add(_status);
        DockPanel.SetDock(progress, Dock.Bottom);
        dock.Children.Add(progress);
        dock.Children.Add(new ScrollViewer { Content = _body });
        Content = root;
        ShowPick();
        Closed += (_, _) => _cancel.Cancel();
    }

    private void ShowPick()
    {
        _body.Children.Clear();
        _body.Children.Add(new TextBlock
        {
            Text = "IMPORT ARTIST 3D CAR",
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White
        });
        _body.Children.Add(new TextBlock
        {
            Text = "Drop a real artist car. Headless Blender 4.5 keeps the original quads, UVs, and panel gaps, then writes a BeamNG-ready project.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("#8B92A0")
        });
        var choose = new Button
        {
            Content = "CHOOSE .GLB .GLTF .FBX .OBJ .BLEND .DAE OR .ZIP",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Height = 44
        };
        choose.Click += async (_, _) => await ChooseAsync();
        _body.Children.Add(choose);
        _status.Text = "Blender 4.5 LTS downloads automatically if it is not already installed.";
    }

    private async Task ChooseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import artist 3D car",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Artist 3D car")
                {
                    Patterns = new[] { "*.glb", "*.gltf", "*.fbx", "*.obj", "*.blend", "*.dae", "*.zip" }
                }
            }
        });
        if (files.Count == 0) return;
        var path = files[0].TryGetLocalPath();
        if (path == null) return;
        await ConvertAsync(path);
    }

    public async Task ConvertAsync(string path)
    {
        _bar.IsVisible = true;
        _bar.Value = 4;
        _status.Text = "Preparing the artist car...";
        var progress = new Progress<BlenderProgress>(update =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (update.Percent >= 0) _bar.Value = update.Percent;
                if (!string.IsNullOrWhiteSpace(update.Line)) _status.Text = update.Line;
            });
        });
        try
        {
            var result = await ArtistCarConverter.ConvertAsync(path, progress, _cancel.Token);
            _session.Edit("Import artist car", () => ArtistCarConverter.ApplyToProject(_session.Project, result));
            Built = true;
            _bar.Value = 100;
            _status.Text = "Artist car is ready.";
            Close();
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Import canceled.";
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
