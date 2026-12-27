// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Numerics;
using Avalonia.Threading;
using BMS.Geometry;

namespace BMS.App;

public partial class MainWindow
{
    private async Task OpenArtistImportAsync()
    {
        var wizard = new ArtistImportWindow(_session);
        await wizard.ShowDialog(this);
        if (!wizard.Built) return;
        SnapshotLatticeRest();
        EnterBuiltCar("Artist car converted. Open in Blender if you want to inspect the .blend, then Export to BeamNG.");
    }

    private async Task OpenActiveBlendAsync()
    {
        try
        {
            ShowBlenderProgress(8, "Looking for Blender 4.5 LTS...");
            var blender = await BlenderEngineService.EnsureBlenderAsync(BlenderUiProgress(), CancellationToken.None);
            var blend = _session.Project.ArtistBlendPath;
            if (string.IsNullOrWhiteSpace(blend) || !File.Exists(blend))
            {
                blend = await SaveProjectBlendAsync(blender);
                _session.Project.ArtistBlendPath = blend;
            }
            BlenderEngineService.OpenBlend(blender, blend);
            _session.Log("Opened " + blend + " in Blender.");
        }
        catch (Exception ex)
        {
            _session.Log("Open in Blender failed: " + ex.Message);
            await Dialogs.ShowMessage(this, "Open in Blender", ex.Message);
        }
        finally
        {
            BlenderProgressOverlay.IsVisible = false;
        }
    }

    private async Task RenderShowroomShotAsync()
    {
        if (_session.Project.Objects.Count == 0)
        {
            await Dialogs.ShowMessage(this, "Render Showroom Shot", "Load a car before rendering a showroom shot.");
            return;
        }
        try
        {
            ShowBlenderProgress(10, "Preparing the showroom render...");
            var blender = await BlenderEngineService.EnsureBlenderAsync(BlenderUiProgress(), CancellationToken.None);
            var job = Path.Combine(BlenderEngineService.ToolsRoot(), "jobs", "showroom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(job);
            var input = _session.Project.ArtistBlendPath;
            if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
            {
                input = Path.Combine(job, "showroom_input.dae");
                File.WriteAllText(input, DaeExporter.Export(StudioExport.BuildDaeMeshes(_session.Project), "showroom"));
            }
            var png = Path.Combine(job, "showroom.png");
            var script = BlenderEngineService.ExtractScript("bng_render_showroom.py");
            ShowBlenderProgress(45, "Rendering the showroom shot in headless Blender...");
            await BlenderEngineService.RunScriptAsync(blender, script, ["--input", input, "--out", png], BlenderUiProgress(), CancellationToken.None);
            if (!File.Exists(png))
                throw new InvalidOperationException("Blender finished without writing the showroom PNG.");
            var saved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "BeamNGModStudio");
            Directory.CreateDirectory(saved);
            var dest = Path.Combine(saved, "showroom-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
            File.Copy(png, dest, overwrite: true);
            _session.Log("Saved showroom shot " + dest);
            var preview = new ShowroomShotWindow(dest);
            await preview.ShowDialog(this);
        }
        catch (Exception ex)
        {
            _session.Log("Showroom render failed: " + ex.Message);
            await Dialogs.ShowMessage(this, "Render Showroom Shot", ex.Message);
        }
        finally
        {
            BlenderProgressOverlay.IsVisible = false;
        }
    }

    private async Task<string> SaveProjectBlendAsync(string blender)
    {
        var job = Path.Combine(BlenderEngineService.ToolsRoot(), "jobs", "blend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(job);
        var dae = Path.Combine(job, "studio.dae");
        File.WriteAllText(dae, DaeExporter.Export(StudioExport.BuildDaeMeshes(_session.Project), "studio"));
        var blend = Path.Combine(job, "car_project.blend");
        var script = BlenderEngineService.ExtractScript("bng_render_showroom.py");
        // Reuse the showroom importer path by converting the live DAE into a .blend through Blender.
        var exprScript = Path.Combine(job, "save_blend.py");
        await File.WriteAllTextAsync(exprScript, """
            import bpy, sys
            args = sys.argv[sys.argv.index("--") + 1 :]
            src = args[args.index("--input") + 1]
            dest = args[args.index("--out") + 1]
            bpy.ops.wm.read_factory_settings(use_empty=True)
            bpy.ops.wm.collada_import(filepath=src)
            bpy.ops.wm.save_as_mainfile(filepath=dest)
            print("BMS_BLEND_OK")
            """);
        _ = script;
        await BlenderEngineService.RunScriptAsync(blender, exprScript, ["--input", dae, "--out", blend], BlenderUiProgress(), CancellationToken.None);
        return blend;
    }

    private async Task RefreshArtistDaeAsync()
    {
        var blend = _session.Project.ArtistBlendPath;
        if (string.IsNullOrWhiteSpace(blend) || !File.Exists(blend)) return;
        var molded = Math.Abs(_session.Project.LatticeLength - 1f) > 0.001f
            || Math.Abs(_session.Project.LatticeWidth - 1f) > 0.001f
            || Math.Abs(_session.Project.LatticeRoof - 1f) > 0.001f
            || Math.Abs(_session.Project.LatticeHood) > 0.001f
            || Math.Abs(_session.Project.LatticeOverhang) > 0.001f;
        if (!molded) return;
        try
        {
            var blender = BlenderEngineService.FindInstalledBlender();
            if (blender == null) return;
            var job = Path.GetDirectoryName(blend) ?? BlenderEngineService.ToolsRoot();
            var meta = Path.Combine(job, "lattice_controls.json");
            await File.WriteAllTextAsync(meta, $$"""
                {"length":{{_session.Project.LatticeLength.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"width":{{_session.Project.LatticeWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"roof":{{_session.Project.LatticeRoof.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"hood":{{_session.Project.LatticeHood.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"overhang":{{_session.Project.LatticeOverhang.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}
                """);
            var script = BlenderEngineService.ExtractScript("bng_lattice_export.py");
            await BlenderEngineService.RunScriptAsync(blender, script, ["--blend", blend, "--meta", meta, "--out", job], null, CancellationToken.None);
            var dae = Path.Combine(job, "car_beamng.dae");
            if (File.Exists(dae)) _session.Project.ArtistDaePath = dae;
            var moldedBlend = Path.Combine(job, "car_project.blend");
            if (File.Exists(moldedBlend)) _session.Project.ArtistBlendPath = moldedBlend;
        }
        catch (Exception ex)
        {
            _session.Log("Lattice export used the studio mesh. " + ex.Message);
        }
    }

    private IProgress<BlenderProgress> BlenderUiProgress() => new Progress<BlenderProgress>(update =>
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (update.Percent >= 0) BlenderProgressBar.Value = update.Percent;
            if (!string.IsNullOrWhiteSpace(update.Line)) BlenderProgressStatus.Text = update.Line;
        });
    });

    private void ShowBlenderProgress(int percent, string line)
    {
        BlenderProgressOverlay.IsVisible = true;
        BlenderProgressBar.Value = percent;
        BlenderProgressStatus.Text = line;
    }

    private void MoveLatticePoint(int index, Vector3 point)
    {
        if (_latticeCage == null || index < 0 || index >= _latticeCage.Length) return;
        if (_latticeRest.Count == 0) SnapshotLatticeRest();
        _latticeCage[index] = point;
        ApplyLatticeCage(SmoothLatticeMold.FromFlat(_latticeCage));
    }
}
