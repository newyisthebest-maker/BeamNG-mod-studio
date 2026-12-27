// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.IO.Compression;
using System.Text;

namespace BMS.JBeam;

public sealed class ModPackageRequest
{
    public JBeamVehicle Vehicle { get; set; } = new();
    public string DaeXml { get; set; } = "";
    public string MaterialsJson { get; set; } = "";
    public string OutputZipPath { get; set; } = "";
}

/// <summary>Packages a BeamNG vehicle folder into a .zip the game can load from the mods directory.</summary>
public static class ModPackager
{
    public static string WriteVehicleZip(ModPackageRequest request)
    {
        var vehicle = request.Vehicle;
        var id = vehicle.ModId;
        var zipPath = request.OutputZipPath;
        var directory = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(zipPath)) File.Delete(zipPath);

        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var root = "vehicles/" + id + "/";
        Write(zip, root + "info.json", JBeamWriter.WriteInfo(vehicle));
        Write(zip, root + "main.materials.json", string.IsNullOrWhiteSpace(request.MaterialsJson) ? JBeamWriter.WriteMaterials(vehicle, Array.Empty<(string, string)>()) : request.MaterialsJson);
        Write(zip, root + id + ".jbeam", vehicle.MainJBeam);
        Write(zip, root + id + "_body.jbeam", vehicle.BodyJBeam);
        Write(zip, root + id + "_engine.jbeam", vehicle.EngineJBeam);
        Write(zip, root + id + "_suspension.jbeam", vehicle.SuspensionJBeam);
        Write(zip, root + id + "_panels.jbeam", vehicle.PanelsJBeam);
        Write(zip, root + id + ".dae", request.DaeXml);
        Write(zip, root + id + ".pc", JBeamWriter.WritePc(vehicle));
        return zipPath;
    }

    public static string WriteMechanicalZip(string modId, string engineJBeam, string outputZipPath)
    {
        var id = JBeamGenerator.Sanitize(modId);
        var directory = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        if (File.Exists(outputZipPath)) File.Delete(outputZipPath);
        using var zip = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);
        var root = "vehicles/" + id + "/";
        Write(zip, root + "info.json", "{\n  \"Name\": \"" + id + "\",\n  \"Author\": \"BeamNG Mod Studio\",\n  \"Type\": \"Powertrain\"\n}\n");
        Write(zip, root + id + "_engine.jbeam", engineJBeam);
        return outputZipPath;
    }

    public static string InstallZip(string zipPath, string modsFolder)
    {
        Directory.CreateDirectory(modsFolder);
        var dest = Path.Combine(modsFolder, Path.GetFileName(zipPath));
        File.Copy(zipPath, dest, overwrite: true);
        return dest;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(text ?? "");
    }
}
