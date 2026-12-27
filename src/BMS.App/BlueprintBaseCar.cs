// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.JBeam;

namespace BMS.App;

/// <summary>Picks a clean stock BeamNG car, or an embedded artist GLB, for blueprint morphing.</summary>
public static class BlueprintBaseCar
{
    public static string EmbeddedFile(string bodyClass) => bodyClass switch
    {
        "Coupe" => "body_sports_coupe.glb",
        "SportsCar" => "body_supercar.glb",
        "Hatchback" => "body_hatchback.glb",
        "SUV" => "body_suv.glb",
        "Pickup" => "body_pickup.glb",
        _ => "body_sedan.glb"
    };

    public static string[] PreferredIds(string bodyClass) => bodyClass switch
    {
        "Coupe" => ["etkc", "barstow", "bolide", "scintilla"],
        "SportsCar" => ["scintilla", "bolide", "etkc", "barstow"],
        "SportSedan" => ["sunburst2", "etk800", "bastion", "pessima"],
        "Muscle" => ["bastion", "barstow", "etk800"],
        "Classic" => ["pessima", "barstow", "etk800"],
        "Hatchback" => ["vivace", "covet"],
        "SUV" => ["roamer"],
        "Pickup" => ["pickup"],
        _ => ["etk800", "sunburst2", "bastion", "pessima"]
    };

    public static BeamNGVehicleZip? Pick(IReadOnlyList<BeamNGVehicleZip> cars, string bodyClass, string? preferredVehicle = null)
    {
        var stock = cars.Where(c => !c.IsProp && !c.IsUserMod).ToList();
        if (stock.Count == 0)
            stock = cars.Where(c => !c.IsProp).ToList();
        if (stock.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(preferredVehicle))
        {
            var hinted = stock.FirstOrDefault(c => c.Id.Equals(preferredVehicle, StringComparison.OrdinalIgnoreCase));
            if (hinted != null) return hinted;
        }

        foreach (var id in PreferredIds(bodyClass))
        {
            var hit = stock.FirstOrDefault(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }

        var typeHint = bodyClass switch
        {
            "SUV" => "suv",
            "Pickup" => "truck",
            "Hatchback" => "hatch",
            "Coupe" => "coupe",
            "SportsCar" => "sport",
            _ => "sedan"
        };
        var typed = stock.FirstOrDefault(c =>
            c.Type.Contains(typeHint, StringComparison.OrdinalIgnoreCase)
            || c.DisplayName.Contains(typeHint, StringComparison.OrdinalIgnoreCase)
            || c.Id.Contains(typeHint, StringComparison.OrdinalIgnoreCase));
        return typed ?? stock[0];
    }
}
