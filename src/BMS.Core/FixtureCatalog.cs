// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using BMS.Components;

namespace BMS.Core;

public sealed class FixtureDef
{
    public string Id { get; init; } = "";
    public string File { get; init; } = "";
    public string Label { get; init; } = "";
    public string CategoryTab { get; init; } = "";
    public ComponentCategory Category { get; init; }
    public bool Paired { get; init; }
    public bool Wheel { get; init; }
    /// <summary>Local axis that should face out of the body. Headlights use -Y, taillights +Y.</summary>
    public float OutwardY { get; init; } = -1f;
}

public static class FixtureCatalog
{
    public static readonly string[] Tabs =
    {
        "Headlights", "Taillights", "Grilles", "Mirrors", "Spoilers",
        "Wheels", "Exhausts", "Scoops", "Handles", "Aero"
    };

    public static readonly FixtureDef[] All =
    {
        Item("headlight_modern_angular_led", "Modern Angular LED", "Headlights", ComponentCategory.Headlight, true, -1),
        Item("headlight_classic_dual_round", "Classic Dual Round", "Headlights", ComponentCategory.Headlight, true, -1),
        Item("headlight_aggressive_slit_led", "Aggressive Slit LED", "Headlights", ComponentCategory.Headlight, true, -1),
        Item("headlight_rally_quad_pod", "Rally Quad Pod", "Headlights", ComponentCategory.Headlight, true, -1),
        Item("headlight_popup_wedge", "Pop-Up Wedge", "Headlights", ComponentCategory.Headlight, true, -1),
        Item("headlight_truck_chrome_dual", "Truck Chrome Dual", "Headlights", ComponentCategory.Headlight, true, -1),

        Item("taillight_full_width_led", "Full-Width LED Lightbar", "Taillights", ComponentCategory.Taillight, true, 1),
        Item("taillight_twin_round_jdm", "Twin Round JDM", "Taillights", ComponentCategory.Taillight, true, 1),
        Item("taillight_muscle_tri_bar", "Muscle Tri-Bar", "Taillights", ComponentCategory.Taillight, true, 1),
        Item("taillight_modern_c_led", "Modern C-Shape LED", "Taillights", ComponentCategory.Taillight, true, 1),
        Item("taillight_vertical_truck", "Vertical Truck Tail", "Taillights", ComponentCategory.Taillight, true, 1),

        Item("grille_sport_honeycomb", "Sport Honeycomb Mesh", "Grilles", ComponentCategory.Radiator, false, -1),
        Item("grille_vertical_slats", "Vertical Slats", "Grilles", ComponentCategory.Radiator, false, -1),
        Item("grille_horizontal_chrome", "Horizontal Chrome Bars", "Grilles", ComponentCategory.Radiator, false, -1),
        Item("grille_open_intercooler", "Open Intercooler + Frame", "Grilles", ComponentCategory.Radiator, false, -1),
        Item("grille_classic_oval", "Classic Oval Mesh", "Grilles", ComponentCategory.Radiator, false, -1),

        Item("mirror_aero_sport", "Aero Sport Stalk", "Mirrors", ComponentCategory.Mirror, true, 0),
        Item("mirror_classic_round", "Classic Round Chrome", "Mirrors", ComponentCategory.Mirror, true, 0),
        Item("mirror_truck_tow", "Truck Tow Mirror", "Mirrors", ComponentCategory.Mirror, true, 0),

        Item("spoiler_gt_high_wing", "GT High Wing", "Spoilers", ComponentCategory.Wing, false, 1),
        Item("spoiler_ducktail", "Ducktail Lip", "Spoilers", ComponentCategory.Wing, false, 1),
        Item("spoiler_street_low", "Street Low Wing", "Spoilers", ComponentCategory.Wing, false, 1),
        Item("spoiler_roof_spoiler", "Roof Spoiler", "Spoilers", ComponentCategory.Wing, false, 1),

        Wheel("wheel_sport_5spoke", "5-Spoke Sport Alloy"),
        Wheel("wheel_multi_mesh", "Multi-Spoke Mesh"),
        Wheel("wheel_deep_dish_star", "Deep-Dish 5-Star Muscle"),
        Wheel("wheel_offroad_beadlock", "Off-Road Beadlock"),
        Wheel("wheel_classic_steelie", "Classic Steelie"),

        Item("exhaust_twin_round", "Twin Round Chrome", "Exhausts", ComponentCategory.Exhaust, false, 1),
        Item("exhaust_quad_performance", "Quad Performance", "Exhausts", ComponentCategory.Exhaust, false, 1),
        Item("exhaust_center_dual_oval", "Center Dual Oval", "Exhausts", ComponentCategory.Exhaust, false, 1),
        Item("exhaust_side_exit", "Side-Exit Truck", "Exhausts", ComponentCategory.Exhaust, true, 0),

        Item("scoop_wrx_turbo", "WRX Turbo Scoop", "Scoops", ComponentCategory.Hood, false, 0),
        Item("scoop_dual_extractors", "Dual Heat Extractors", "Scoops", ComponentCategory.Hood, false, 0),
        Item("scoop_muscle_shaker", "Muscle Shaker Blower", "Scoops", ComponentCategory.Hood, false, 0),
        Item("scoop_fender_vents", "Fender Side Vents", "Scoops", ComponentCategory.Fender, true, 0),

        Item("handle_flush_modern", "Flush Modern", "Handles", ComponentCategory.Door, true, 0),
        Item("handle_pull_grip", "Pull-Grip", "Handles", ComponentCategory.Door, true, 0),
        Item("handle_classic_chrome", "Classic Chrome", "Handles", ComponentCategory.Door, true, 0),

        Item("aero_carbon_splitter", "Carbon Front Splitter", "Aero", ComponentCategory.Bumper, false, -1),
        Item("aero_rear_diffuser", "Rear Diffuser with Fins", "Aero", ComponentCategory.Bumper, false, 1),
        Item("aero_bull_bar", "Front Bull Bar", "Aero", ComponentCategory.Bumper, false, -1),
        Item("aero_license_plate", "License Plate with Frame", "Aero", ComponentCategory.Bumper, false, 1),
    };

    public static FixtureDef? Find(string id) =>
        All.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || f.File.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<FixtureDef> InTab(string tab) => All.Where(f => f.CategoryTab == tab);

    private static FixtureDef Item(string id, string label, string tab, ComponentCategory category, bool paired, float outwardY) => new()
    {
        Id = id,
        File = id + ".glb",
        Label = label,
        CategoryTab = tab,
        Category = category,
        Paired = paired,
        OutwardY = outwardY
    };

    private static FixtureDef Wheel(string id, string label) => new()
    {
        Id = id,
        File = id + ".glb",
        Label = label,
        CategoryTab = "Wheels",
        Category = ComponentCategory.Wheel,
        Wheel = true
    };
}
