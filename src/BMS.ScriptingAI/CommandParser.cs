// Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

using System.Globalization;
using BMS.Components;

namespace BMS.ScriptingAI;

public abstract record ParsedCommand;
public sealed record HelpCommand : ParsedCommand;
public sealed record UndoCommand : ParsedCommand;
public sealed record RedoCommand : ParsedCommand;
public sealed record DeleteCommand : ParsedCommand;
public sealed record AutoClassifyCommand : ParsedCommand;
public sealed record MirrorXCommand : ParsedCommand;
public sealed record RenameCommand(string Name) : ParsedCommand;
public sealed record ClassifyCommand(ComponentCategory Category) : ParsedCommand;
public sealed record MaterialCommand(StructuralMaterial Material) : ParsedCommand;
public sealed record ExtrudeCommand(float Amount) : ParsedCommand;
public sealed record MoveCommand(float X, float Y, float Z) : ParsedCommand;
public sealed record RotateCommand(float X, float Y, float Z) : ParsedCommand;
public sealed record ScaleCommand(float X, float Y, float Z) : ParsedCommand;
public sealed record ScaleAxisCommand(int Axis, float Factor) : ParsedCommand;
public sealed record RooflineCommand(float Meters, bool Raise) : ParsedCommand;
public sealed record FlareRearCommand(float Meters) : ParsedCommand;
public sealed record TaperFrontCommand(float Meters) : ParsedCommand;
public sealed record CreateBoxCommand(float Width, float Length, float Height) : ParsedCommand;
public sealed record CreatePlaneCommand(float Width, float Length) : ParsedCommand;
public sealed record CreateCylinderCommand(float Radius, float Height, int Segments) : ParsedCommand;
public sealed record CreateShellCommand(string Style, float Length) : ParsedCommand;
public sealed record LoftProfilesCommand : ParsedCommand;
public sealed record SweepDashCommand : ParsedCommand;
public sealed record CutPlaneCommand(string Axis, float Offset) : ParsedCommand;
public sealed record CutBoxCommand(float Width, float Length, float Height) : ParsedCommand;
public sealed record CutCylinderCommand(float Radius) : ParsedCommand;
public sealed record CutWheelArchCommand(float Radius) : ParsedCommand;
public sealed record CutWindowCommand(float Width, float Height) : ParsedCommand;
public sealed record CabinOffsetCommand(float Thickness) : ParsedCommand;
public sealed record AlignGroundCommand : ParsedCommand;
public sealed record CenterXCommand : ParsedCommand;
public sealed record PaintCommand(string Hex) : ParsedCommand;
public sealed record GlossCommand(float Value) : ParsedCommand;
public sealed record MetallicCommand(float Value) : ParsedCommand;
public sealed record ParseError(string Message) : ParsedCommand;
public sealed record HostCommand(string Text) : ParsedCommand;

/// <summary>
/// Parses plain-English design commands. Matching is case-insensitive.
/// Lengths accept an optional mm, cm, or m suffix and are stored as meters.
/// </summary>
public static class CommandParser
{
    public static readonly string[] Examples =
    {
        "create box 1.8 4.4 1.4",
        "create plane 2 4",
        "create cylinder 0.33 0.22",
        "create coupe 4.4",
        "create sedan 4.6",
        "create truck 5.2",
        "extrude 0.15",
        "move 0 0 0.1",
        "scale 1 1 1.1",
        "scale width 1.05",
        "scale length 1.05",
        "scale height 0.95",
        "rotate 0 0 15",
        "lower roofline 0.08",
        "raise roofline 0.05",
        "flare rear 0.04",
        "taper front 0.06",
        "mirror x",
        "classify headlight",
        "material aluminum",
        "auto classify",
        "rename Door Left",
        "loft profiles",
        "sweep dash",
        "cut window 0.7 0.35",
        "cut wheel arch 0.34",
        "cabin offset 0.06",
        "align ground",
        "center x",
        "paint #3d6ea8",
        "cut plane x 0",
        "cut box 0.4 0.4 0.3",
        "cut cylinder 0.2",
        "delete",
        "undo",
        "redo",
        "generate jbeam",
        "validate jbeam",
        "export mod",
        "set engine inline 200",
        "set material aluminum",
        "set safety modern",
        "create terrain",
        "toggle jbeam",
        "help"
    };

    public static ParsedCommand Parse(string input)
    {
        var tokens = Tokenize(input);
        if (tokens.Count == 0) return new ParseError("Type a command, or type help.");

        var head = tokens[0].ToLowerInvariant();
        if (head == "help" || head == "?") return new HelpCommand();
        if (head is "generate" or "validate" or "export" or "toggle" ||
            (head == "set" && tokens.Count >= 2 && tokens[1].ToLowerInvariant() is "engine" or "material" or "safety") ||
            (head == "create" && tokens.Count >= 2 && tokens[1].Equals("terrain", StringComparison.OrdinalIgnoreCase)))
            return new HostCommand(string.Join(" ", tokens));
        if (head == "undo") return new UndoCommand();
        if (head == "redo") return new RedoCommand();
        if (head == "delete" || head == "remove") return new DeleteCommand();
        if (head == "mirror" && tokens.Count >= 2 && tokens[1].Equals("x", StringComparison.OrdinalIgnoreCase))
            return new MirrorXCommand();
        if (head == "auto" && tokens.Count >= 2 && tokens[1].Equals("classify", StringComparison.OrdinalIgnoreCase))
            return new AutoClassifyCommand();
        if (head == "autoclassify") return new AutoClassifyCommand();
        if (head == "loft" && tokens.Count >= 2 && tokens[1].Equals("profiles", StringComparison.OrdinalIgnoreCase))
            return new LoftProfilesCommand();
        if (head == "sweep" && tokens.Count >= 2 && tokens[1].Equals("dash", StringComparison.OrdinalIgnoreCase))
            return new SweepDashCommand();
        if (head == "align" && tokens.Count >= 2 && tokens[1].Equals("ground", StringComparison.OrdinalIgnoreCase))
            return new AlignGroundCommand();
        if (head == "center" && tokens.Count >= 2 && tokens[1].Equals("x", StringComparison.OrdinalIgnoreCase))
            return new CenterXCommand();
        if (head == "cabin" && tokens.Count >= 3 && tokens[1].Equals("offset", StringComparison.OrdinalIgnoreCase))
            return NeedLength(tokens, 2, out var thick) ? new CabinOffsetCommand(thick) : new ParseError("Usage: cabin offset <meters>");
        if (head == "paint" && tokens.Count >= 2)
            return new PaintCommand(tokens[1]);
        if (head == "gloss" && tokens.Count >= 2 && TryFloat(tokens[1], out var gloss))
            return new GlossCommand(gloss);
        if (head == "metallic" && tokens.Count >= 2 && TryFloat(tokens[1], out var metal))
            return new MetallicCommand(metal);
        if (head == "cut" && tokens.Count >= 2)
        {
            var kind = tokens[1].ToLowerInvariant();
            if (kind == "plane")
            {
                var axis = tokens.Count >= 3 ? tokens[2] : "x";
                var offset = 0f;
                if (tokens.Count >= 4 && !TryLength(tokens[3], out offset))
                    return new ParseError("Usage: cut plane <x|y|z> <offset>");
                return new CutPlaneCommand(axis, offset);
            }
            if (kind == "box")
                return NeedLengths(tokens, 2, 3, out var boxCut) ? new CutBoxCommand(boxCut[0], boxCut[1], boxCut[2]) : new ParseError("Usage: cut box <width> <length> <height>");
            if (kind == "cylinder")
                return NeedLength(tokens, 2, out var radius) ? new CutCylinderCommand(radius) : new ParseError("Usage: cut cylinder <radius>");
            if (kind == "wheel" && tokens.Count >= 3 && tokens[2].Equals("arch", StringComparison.OrdinalIgnoreCase))
                return NeedLength(tokens, 3, out var arch) ? new CutWheelArchCommand(arch) : new ParseError("Usage: cut wheel arch <radius>");
            if (kind == "window")
                return NeedLengths(tokens, 2, 2, out var win) ? new CutWindowCommand(win[0], win[1]) : new ParseError("Usage: cut window <width> <height>");
            return new ParseError("Usage: cut plane, cut box, cut cylinder, cut wheel arch, or cut window.");
        }

        if (head == "rename")
        {
            var name = string.Join(" ", tokens.Skip(1)).Trim().Trim('"');
            return name.Length == 0 ? new ParseError("Usage: rename <name>") : new RenameCommand(name);
        }

        if (head == "classify")
        {
            var text = string.Join(" ", tokens.Skip(1));
            if (!CategoryNames.TryParse(text, out var category))
                return new ParseError($"Unknown category '{text}'. Try classify headlight.");
            return new ClassifyCommand(category);
        }

        if (head == "material")
        {
            var text = string.Join(" ", tokens.Skip(1));
            if (!CategoryNames.TryParseMaterial(text, out var material))
                return new ParseError($"Unknown material '{text}'. Try material aluminum.");
            return new MaterialCommand(material);
        }

        if (head == "extrude")
            return NeedLength(tokens, 1, out var amount) ? new ExtrudeCommand(amount) : new ParseError("Usage: extrude <meters>");

        if (head == "move")
            return NeedVec(tokens, out var mx, out var my, out var mz) ? new MoveCommand(mx, my, mz) : new ParseError("Usage: move <x> <y> <z>");
        if (head == "rotate")
            return NeedFloats(tokens, 3, out var rot) ? new RotateCommand(rot[0], rot[1], rot[2]) : new ParseError("Usage: rotate <x> <y> <z>  (degrees)");
        if (head == "scale" && tokens.Count >= 3 && tokens[1].Equals("width", StringComparison.OrdinalIgnoreCase))
            return TryFloat(tokens[2], out var sw) ? new ScaleAxisCommand(0, sw) : new ParseError("Usage: scale width <factor>");
        if (head == "scale" && tokens.Count >= 3 && tokens[1].Equals("length", StringComparison.OrdinalIgnoreCase))
            return TryFloat(tokens[2], out var sl) ? new ScaleAxisCommand(1, sl) : new ParseError("Usage: scale length <factor>");
        if (head == "scale" && tokens.Count >= 3 && tokens[1].Equals("height", StringComparison.OrdinalIgnoreCase))
            return TryFloat(tokens[2], out var sh) ? new ScaleAxisCommand(2, sh) : new ParseError("Usage: scale height <factor>");
        if (head == "scale")
            return NeedFloats(tokens, 3, out var sc) ? new ScaleCommand(sc[0], sc[1], sc[2]) : new ParseError("Usage: scale <x> <y> <z>");

        if (head == "lower" && tokens.Count >= 3 && tokens[1].Equals("roofline", StringComparison.OrdinalIgnoreCase))
            return NeedLength(tokens, 2, out var low) ? new RooflineCommand(low, false) : new ParseError("Usage: lower roofline <meters>");
        if (head == "raise" && tokens.Count >= 3 && tokens[1].Equals("roofline", StringComparison.OrdinalIgnoreCase))
            return NeedLength(tokens, 2, out var raise) ? new RooflineCommand(raise, true) : new ParseError("Usage: raise roofline <meters>");
        if (head == "flare" && tokens.Count >= 3 && tokens[1].Equals("rear", StringComparison.OrdinalIgnoreCase))
            return NeedLength(tokens, 2, out var flare) ? new FlareRearCommand(flare) : new ParseError("Usage: flare rear <meters>");
        if (head == "taper" && tokens.Count >= 3 && tokens[1].Equals("front", StringComparison.OrdinalIgnoreCase))
            return NeedLength(tokens, 2, out var taper) ? new TaperFrontCommand(taper) : new ParseError("Usage: taper front <meters>");

        if (head == "create" && tokens.Count >= 2)
        {
            var kind = tokens[1].ToLowerInvariant();
            if (kind == "box")
                return NeedLengths(tokens, 2, 3, out var box) ? new CreateBoxCommand(box[0], box[1], box[2]) : new ParseError("Usage: create box <width> <length> <height>");
            if (kind == "plane")
                return NeedLengths(tokens, 2, 2, out var plane) ? new CreatePlaneCommand(plane[0], plane[1]) : new ParseError("Usage: create plane <width> <length>");
            if (kind == "cylinder")
            {
                if (!NeedLengths(tokens, 2, 2, out var cyl))
                    return new ParseError("Usage: create cylinder <radius> <height> [segments]");
                var segments = 24;
                if (tokens.Count >= 5 && int.TryParse(tokens[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    segments = parsed;
                return new CreateCylinderCommand(cyl[0], cyl[1], segments);
            }
            if (kind is "coupe" or "sedan" or "truck")
                return NeedLength(tokens, 2, out var len) ? new CreateShellCommand(kind, len) : new ParseError($"Usage: create {kind} <length>");
            return new ParseError($"Unknown shape '{kind}'. Try create box, plane, cylinder, coupe, sedan, or truck.");
        }

        var suggestion = Suggest(input).FirstOrDefault();
        return new ParseError(suggestion == null
            ? $"Unknown command '{input.Trim()}'. Type help."
            : $"Unknown command '{input.Trim()}'. Did you mean: {suggestion}?");
    }

    public static IReadOnlyList<string> Suggest(string partial)
    {
        var text = (partial ?? "").Trim();
        if (text.Length == 0) return Examples.Take(8).ToArray();
        return Examples.Where(e => e.StartsWith(text, StringComparison.OrdinalIgnoreCase) || e.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Take(8)
            .ToArray();
    }

    public static string HelpText() =>
        "Local commands (no network, no AI service):\n" + string.Join("\n", Examples.Select(e => "  " + e)) +
        "\nLengths may use mm, cm, or m. Example: create sedan 4600mm";

    private static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(input)) return tokens;
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in input.Trim())
        {
            if (ch == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(ch) && !quoted)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }
            current.Append(ch);
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    private static bool NeedLength(List<string> tokens, int index, out float meters)
    {
        meters = 0;
        return tokens.Count > index && TryLength(tokens[index], out meters);
    }

    private static bool NeedLengths(List<string> tokens, int start, int count, out float[] values)
    {
        values = new float[count];
        if (tokens.Count < start + count) return false;
        for (var i = 0; i < count; i++)
        {
            if (!TryLength(tokens[start + i], out values[i])) return false;
        }
        return true;
    }

    private static bool NeedVec(List<string> tokens, out float x, out float y, out float z)
    {
        x = y = z = 0;
        if (!NeedLengths(tokens, 1, 3, out var v)) return false;
        x = v[0]; y = v[1]; z = v[2];
        return true;
    }

    private static bool NeedFloats(List<string> tokens, int count, out float[] values)
    {
        values = new float[count];
        if (tokens.Count < 1 + count) return false;
        for (var i = 0; i < count; i++)
        {
            if (!TryFloat(tokens[1 + i], out values[i])) return false;
        }
        return true;
    }

    public static bool TryLength(string token, out float meters)
    {
        meters = 0;
        var text = token.Trim().ToLowerInvariant();
        var scale = 1f;
        if (text.EndsWith("mm", StringComparison.Ordinal)) { scale = 0.001f; text = text[..^2]; }
        else if (text.EndsWith("cm", StringComparison.Ordinal)) { scale = 0.01f; text = text[..^2]; }
        else if (text.EndsWith("m", StringComparison.Ordinal) && text.Length > 1 && !char.IsLetter(text[^2])) { scale = 1f; text = text[..^1]; }
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return false;
        meters = value * scale;
        return true;
    }

    private static bool TryFloat(string token, out float value) =>
        float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
