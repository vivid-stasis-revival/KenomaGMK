using System.Text.Json;
using System.Text.Json.Nodes;

namespace KenomaGMK.Core;

/// <summary>音符皮肤布局契约和兼容读取；源精灵尺寸、裁切区域与逻辑显示矩形分别记录和校验。</summary>
public sealed class NoteSkinProfile
{
    readonly Dictionary<string, NoteSkinFrame> frames;
    public string Root { get; }
    public string Format { get; }
    public bool ExactLaneFrames { get; }
    public IReadOnlyList<string> Warnings { get; }
    public IEnumerable<NoteSkinFrame> Frames => frames.Values;
    public IReadOnlyList<string> SkinNames { get; }
    public string Description => (ExactLaneFrames ? $"{Format} / exact lanes" : Format) + (SkinNames.Count > 1
        ? " / skins: " + string.Join(", ", SkinNames)
        : "");

    NoteSkinProfile(string root, string format, bool exactLaneFrames, Dictionary<string, NoteSkinFrame> frames,
        List<string> warnings, IReadOnlyList<string>? skinNames = null)
    {
        Root = root;
        Format = format;
        ExactLaneFrames = exactLaneFrames;
        this.frames = frames;
        Warnings = warnings;
        SkinNames = skinNames is { Count: > 0 } ? skinNames : ["normal"];
        Validate();
    }

    public NoteSkinFrame? Chip(int lane, int skin = 0) => Find(lane < 2 ? "chip_L" : "chip_R", skin);
    public NoteSkinFrame? ChipMine(int lane, int skin = 0) => Find(lane < 2 ? "chip_mine_L" : "chip_mine_R", skin);
    public NoteSkinFrame? HoldHead(int lane, int skin = 0) => Find(lane < 2 ? "hold_head_L" : "hold_head_R", skin);
    public NoteSkinFrame? HoldBody(int lane, int skin = 0) => Find(lane < 2 ? "hold_body_L" : "hold_body_R", skin);
    public NoteSkinFrame? HoldEnd(int lane, int skin = 0)
        => frames.GetValueOrDefault(Scoped(lane < 2 ? "hold_end_L" : "hold_end_R", Resolve(skin))) ?? HoldHead(lane, skin);
    public NoteSkinFrame? Bumper(int lane, int skin = 0) => Find("bumper_" + Side(lane), skin);
    public NoteSkinFrame? BumperMine(int lane, int skin = 0) => Find("bumper_mine_" + Side(lane), skin);
    public NoteSkinFrame? JudgeBumper(int lane, int skin = 0) => Find("judge_bumper_" + Side(lane), skin);

    public NoteSkinFrame Get(string key) => frames.TryGetValue(key, out var frame)
        ? frame : throw new InvalidDataException("Note skin mapping is missing " + key + ".");

    NoteSkinFrame? Find(string key, int skin)
    {
        int resolved = Resolve(skin);
        return resolved == 0 ? Get(key) : frames.GetValueOrDefault(Scoped(key, resolved));
    }

    public int Resolve(int skin) => skin > 0 && skin < SkinNames.Count ? skin : 0;
    public static string Scoped(string key, int skin) => skin <= 0 ? key : skin + "/" + key;
    static string Side(int lane) => lane switch
    {
        0 => "L",
        1 => "M",
        2 => "R",
        _ => throw new ArgumentOutOfRangeException(nameof(lane))
    };

    void Validate()
    {
        string[] required = ["chip_L", "chip_R", "chip_mine_L", "chip_mine_R", "hold_head_L", "hold_head_R", "hold_body_L", "hold_body_R",
            "bumper_L", "bumper_M", "bumper_R", "bumper_mine_L", "bumper_mine_M", "bumper_mine_R", "judge_bumper_L", "judge_bumper_M",
            "judge_bumper_R"];
        foreach (string key in required)
            if (!frames.ContainsKey(key)) throw new InvalidDataException("Note skin is incomplete: " + key + ".");
        foreach (var (key, f) in frames)
        {
            if (!File.Exists(f.File)) throw new FileNotFoundException("Note skin texture is missing: " + key, f.File);
            if (!float.IsFinite(f.LocalX) || !float.IsFinite(f.LocalY) || !float.IsFinite(f.Width) || !float.IsFinite(f.Height)
                || f.Width <= 0 || f.Height <= 0)
                throw new InvalidDataException("Invalid note skin geometry: " + key + ".");
            if (!float.IsFinite(f.UvX) || !float.IsFinite(f.UvY) || !float.IsFinite(f.UvW) || !float.IsFinite(f.UvH)
                || f.UvX < 0 || f.UvY < 0 || f.UvW <= 0 || f.UvH <= 0 || f.UvX + f.UvW > 1.0001f || f.UvY + f.UvH > 1.0001f)
                throw new InvalidDataException("Invalid note skin UV crop: " + key + ".");
        }
    }

    /// <summary>按候选目录依次尝试并返回第一个可用皮肤。</summary>
    public static NoteSkinProfile Load(string assetsRoot)
    {
        string[] candidates = [Path.Combine(assetsRoot, "NoteSkinFull", "NotesExact"), Path.Combine(assetsRoot, "NotesExact"),
            Path.Combine(assetsRoot, "Notes")];
        var failures = new List<string>();
        foreach (string root in candidates)
        {
            if (!Directory.Exists(root)) continue;
            string manifest = Path.Combine(root, "manifest.json");
            if (!File.Exists(manifest))
            {
                if (Path.GetFileName(root).Equals("Notes", StringComparison.OrdinalIgnoreCase))
                {
                    try { return LoadLegacyWithoutManifest(root); }
                    catch (Exception ex) { failures.Add("Notes: " + ex.GetBaseException().Message); }
                }
                continue;
            }
            try { return LoadDirectory(root); }
            catch (Exception ex) { failures.Add(Path.GetFileName(root) + ": " + ex.GetBaseException().Message); }
        }
        if (failures.Count > 0) throw new InvalidDataException("No usable note skin: " + string.Join(" | ", failures));
        throw new DirectoryNotFoundException("No note skin manifest found. Expected Assets/Notes/manifest.json or a v2 NoteSkinFull/NotesExact dump.");
    }

    /// <summary>从指定目录解析并校验音符皮肤包。</summary>
    public static NoteSkinProfile LoadDirectory(string root)
    {
        root = Path.GetFullPath(root);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        var json = doc.RootElement;
        string format = json.TryGetProperty("format", out var fmt) && fmt.ValueKind == JsonValueKind.String ? fmt.GetString()! : "legacy-vsnotes";
        return format switch
        {
            "vividstasis-default-notes-v1" => LoadCompactV1(root, json),
            "vividstasis-default-note-skin-exact-lanes-v2" => LoadRawV2(root, json, exact: true),
            "vividstasis-vsnotes-raw-source-v2" => LoadRawV2(root, json, exact: false),
            _ => LoadLegacy(root, json)
        };
    }

    static NoteSkinProfile LoadCompactV1(string root, JsonElement json)
    {
        var warnings = new List<string>();
        if (json.TryGetProperty("warnings", out var ws) && ws.ValueKind == JsonValueKind.Array)
            warnings.AddRange(ws.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
        var geometry = new Dictionary<string, (float W, float H, float OX, float OY)>(StringComparer.Ordinal);
        if (!json.TryGetProperty("source_sprites", out var sprites) || sprites.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("v1 note dump has no source_sprites metadata.");
        foreach (var sprite in sprites.EnumerateObject())
        {
            var v = sprite.Value;
            geometry[sprite.Name] = (Number(v, "width"), Number(v, "height"), Number(v, "origin_x"), Number(v, "origin_y"));
        }
        var files = new Dictionary<string, NoteSkinFrame>(StringComparer.Ordinal);
        if (!json.TryGetProperty("files", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("v1 note dump has no files table.");
        foreach (var row in rows.EnumerateArray())
        {
            string file = Text(row, "file"), source = Text(row, "source_sprite");
            int sourceFrame = Integer(row, "source_frame", 0);
            if (!geometry.TryGetValue(source, out var g))
                throw new InvalidDataException("Missing sprite geometry for " + source + ".");
            var frame = Frame(Path.Combine(root, file), Path.GetFileNameWithoutExtension(file), g.W, g.H, -g.OX, -g.OY,
                source, sourceFrame, (int)g.W, (int)g.H);
            AssignCompact(files, Path.GetFileNameWithoutExtension(file), frame);
        }
        FillFallbackPairs(files, overwriteRight: false);
        return new(root, "vividstasis-default-notes-v1", false, files, warnings);
    }

    static NoteSkinProfile LoadLegacyWithoutManifest(string root)
    {
        using var doc = JsonDocument.Parse("{}");
        return LoadLegacy(Path.GetFullPath(root), doc.RootElement);
    }

    static NoteSkinProfile LoadLegacy(string root, JsonElement json)
    {
        float chipW = 22, chipH = 7, bumperW = 45, bumperH = 7;
        if (json.TryGetProperty("logical_chip_size", out var chip) && chip.ValueKind == JsonValueKind.Array) (chipW, chipH) = Pair(chip, chipW, chipH);
        if (json.TryGetProperty("logical_bumper_size", out var bumper) && bumper.ValueKind == JsonValueKind.Array) (bumperW, bumperH) = Pair(bumper, bumperW, bumperH);
        var f = new Dictionary<string, NoteSkinFrame>(StringComparer.Ordinal);
        NoteSkinFrame Add(string key, string file, float w, float h, float ox, float oy) =>
            f[key] = Frame(Path.Combine(root, file), key, w, h, -ox, -oy, null, 0, null, null);
        var chipFrame = Add("chip_L", "chip.png", chipW, chipH, MathF.Floor(chipW / 2), MathF.Floor(chipH / 2));
        f["chip_R"] = Clone(chipFrame, "chip_R");
        var mineFrame = Add("chip_mine_L", "chip_mine.png", chipW, chipH, MathF.Floor(chipW / 2), MathF.Floor(chipH / 2));
        f["chip_mine_R"] = Clone(mineFrame, "chip_mine_R");
        var headFrame = Add("hold_head_L", "hold_head.png", chipW, chipH, MathF.Floor(chipW / 2), MathF.Floor(chipH / 2));
        f["hold_head_R"] = Clone(headFrame, "hold_head_R");
        Add("hold_body_L", "hold_body_L.png", chipW, 1, MathF.Floor(chipW / 2), 0);
        Add("hold_body_R", "hold_body_R.png", chipW, 1, MathF.Floor(chipW / 2), 0);
        foreach (string s in new[] { "L", "M", "R" })
            Add("bumper_" + s, "bumper_" + s + ".png", bumperW, bumperH, MathF.Floor(bumperW / 2), MathF.Floor(bumperH / 2));
        var bumperMine = Add("bumper_mine_L", "bumper_mine.png", bumperW, bumperH, MathF.Floor(bumperW / 2), MathF.Floor(bumperH / 2));
        f["bumper_mine_M"] = Clone(bumperMine, "bumper_mine_M");
        f["bumper_mine_R"] = Clone(bumperMine, "bumper_mine_R");
        foreach (string s in new[] { "L", "M", "R" })
            Add("judge_bumper_" + s, "judge_bumper_" + s + ".png", bumperW, bumperH, MathF.Floor(bumperW / 2), MathF.Floor(bumperH / 2));
        return new(root, "legacy-vsnotes", false, f, []);
    }

    static NoteSkinProfile LoadRawV2(string root, JsonElement json, bool exact)
    {
        var warnings = new List<string>();
        string dumpRoot = Directory.GetParent(root)?.FullName ?? root;
        var spriteGeometry = ReadSpriteGeometry(Path.Combine(dumpRoot, "metadata", "sprites.json"));
        var targetGeometry = ReadTargetGeometry(Path.Combine(dumpRoot, "metadata", "frames.json"));
        if (targetGeometry.Count == 0)
            warnings.Add("v2 raw-source pack has no metadata/frames.json; TargetX/TargetY are inferred and asymmetric padding may be approximate.");
        var f = new Dictionary<string, NoteSkinFrame>(StringComparer.Ordinal);
        if (!json.TryGetProperty("files", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("v2 note dump has no files table.");
        foreach (var row in rows.EnumerateArray())
        {
            string file = Text(row, "file"), source = Text(row, "source_sprite");
            int sourceFrame = Integer(row, "source_frame", 0);
            float tw, th, tx, ty, ox, oy;
            if (targetGeometry.TryGetValue(source + "#" + sourceFrame, out var t) && spriteGeometry.TryGetValue(source, out var s))
            {
                tw = t.W; th = t.H; tx = t.X; ty = t.Y; ox = s.OX; oy = s.OY;
            }
            else
            {
                (tw, th) = row.TryGetProperty("target_size", out var target) ? Pair(target, 22, 7) : (22, 7);
                (float bw, float bh) = row.TryGetProperty("bounding_size", out var bound) ? Pair(bound, tw, th) : (tw, th);
                ox = MathF.Floor(bw / 2); oy = MathF.Floor(bh / 2); tx = (bw - tw) / 2; ty = (bh - th) / 2;
            }
            int? physicalW = row.TryGetProperty("width", out var pw) && pw.TryGetInt32(out int pwi) ? pwi : null;
            int? physicalH = row.TryGetProperty("height", out var ph) && ph.TryGetInt32(out int phi) ? phi : null;
            int skin = Integer(row, "skin", 0);
            string key = Scoped(Path.GetFileNameWithoutExtension(file), skin);
            var frame = Frame(Path.Combine(root, file), key, tw, th, tx - ox, ty - oy, source, sourceFrame, physicalW, physicalH);
            if (exact) f[key] = frame;
            else AssignCompact(f, key, frame);
        }
        if (!exact) FillFallbackPairs(f, overwriteRight: true);
        return new(root, exact ? "vividstasis-default-note-skin-exact-lanes-v2" : "vividstasis-vsnotes-raw-source-v2",
            exact, f, warnings, ReadSkinNames(json));
    }

    static void FillFallbackPairs(Dictionary<string, NoteSkinFrame> f, bool overwriteRight)
    {
        if (f.TryGetValue("chip_L", out var chip) && (overwriteRight || !f.ContainsKey("chip_R")))
            f["chip_R"] = Clone(chip, "chip_R");
        if (f.TryGetValue("chip_mine_L", out var mine) && (overwriteRight || !f.ContainsKey("chip_mine_R")))
            f["chip_mine_R"] = Clone(mine, "chip_mine_R");
        if (f.TryGetValue("hold_head_L", out var head) && (overwriteRight || !f.ContainsKey("hold_head_R")))
            f["hold_head_R"] = Clone(head, "hold_head_R");
        if (f.TryGetValue("bumper_mine_L", out var bm))
        {
            if (overwriteRight || !f.ContainsKey("bumper_mine_M")) f["bumper_mine_M"] = Clone(bm, "bumper_mine_M");
            if (overwriteRight || !f.ContainsKey("bumper_mine_R")) f["bumper_mine_R"] = Clone(bm, "bumper_mine_R");
        }
    }

    static string[]? ReadSkinNames(JsonElement json)
    {
        if (!json.TryGetProperty("skins", out var skins) || skins.ValueKind != JsonValueKind.Array) return null;
        var names = new SortedDictionary<int, string>();
        foreach (var row in skins.EnumerateArray())
        {
            int index = Integer(row, "index", -1);
            if (index >= 0) names[index] = row.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : index.ToString();
        }
        return names.TakeWhile((pair, i) => pair.Key == i).Select(pair => pair.Value).ToArray();
    }

    static void AssignCompact(Dictionary<string, NoteSkinFrame> f, string name, NoteSkinFrame frame)
    {
        switch (name)
        {
            case "chip": f["chip_L"] = Clone(frame, "chip_L"); break;
            case "chip_mine": f["chip_mine_L"] = Clone(frame, "chip_mine_L"); break;
            case "hold_head": f["hold_head_L"] = Clone(frame, "hold_head_L"); break;
            case "hold_body_L":
            case "hold_body_R":
            case "bumper_L":
            case "bumper_M":
            case "bumper_R":
            case "judge_bumper_L":
            case "judge_bumper_M":
            case "judge_bumper_R":
                f[name] = Clone(frame, name);
                break;
            case "bumper_mine": f["bumper_mine_L"] = Clone(frame, "bumper_mine_L"); break;
        }
    }

    static NoteSkinFrame Frame(string file, string key, float w, float h, float x, float y, string? source, int sourceFrame,
        int? physicalW, int? physicalH, float uvX = 0, float uvY = 0, float uvW = 1, float uvH = 1) => new()
    {
        Key = key, File = Path.GetFullPath(file), Width = w, Height = h, LocalX = x, LocalY = y,
        SourceSprite = source, SourceFrame = sourceFrame, ExpectedTextureWidth = physicalW, ExpectedTextureHeight = physicalH,
        UvX = uvX, UvY = uvY, UvW = uvW, UvH = uvH
    };

    static NoteSkinFrame Clone(NoteSkinFrame f, string key) => new()
    {
        Key = key, File = f.File, Width = f.Width, Height = f.Height, LocalX = f.LocalX, LocalY = f.LocalY,
        SourceSprite = f.SourceSprite, SourceFrame = f.SourceFrame, ExpectedTextureWidth = f.ExpectedTextureWidth,
        ExpectedTextureHeight = f.ExpectedTextureHeight, UvX = f.UvX, UvY = f.UvY, UvW = f.UvW, UvH = f.UvH
    };

    static Dictionary<string, (float OX, float OY)> ReadSpriteGeometry(string path)
    {
        var result = new Dictionary<string, (float, float)>(StringComparer.Ordinal);
        if (!File.Exists(path)) return result;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
        foreach (var row in doc.RootElement.EnumerateArray())
            if (row.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                result[n.GetString()!] = (Number(row, "origin_x"), Number(row, "origin_y"));
        return result;
    }

    static Dictionary<string, (float X, float Y, float W, float H)> ReadTargetGeometry(string path)
    {
        var result = new Dictionary<string, (float, float, float, float)>(StringComparer.Ordinal);
        if (!File.Exists(path)) return result;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (!row.TryGetProperty("sprite", out var s) || s.ValueKind != JsonValueKind.String ||
                !row.TryGetProperty("target", out var t) || t.ValueKind != JsonValueKind.Object) continue;
            result[s.GetString()! + "#" + Integer(row, "frame", 0)] = (Number(t, "x"), Number(t, "y"), Number(t, "width"), Number(t, "height"));
        }
        return result;
    }

    /// <summary>产生指定素材目录的皮肤资源诊断 JSON。</summary>
    public static JsonObject Report(string assetsRoot)
    {
        try
        {
            var p = Load(assetsRoot);
            var b = p.Bumper(0)!;
            var skins = new JsonArray(p.SkinNames.Select(static s => (JsonNode?)JsonValue.Create(s)).ToArray());
            var warnings = new JsonArray(p.Warnings.Select(static w => (JsonNode?)JsonValue.Create(w)).ToArray());
            return new JsonObject
            {
                ["format"] = p.Format,
                ["root"] = p.Root,
                ["exactLaneFrames"] = p.ExactLaneFrames,
                ["skins"] = skins,
                ["warnings"] = warnings,
                ["bumper"] = new JsonObject
                {
                    ["drawWidth"] = b.Width,
                    ["drawHeight"] = b.Height,
                    ["localX"] = b.LocalX,
                    ["localY"] = b.LocalY,
                    ["uv"] = new JsonArray(JsonValue.Create(b.UvX), JsonValue.Create(b.UvY), JsonValue.Create(b.UvW), JsonValue.Create(b.UvH))
                }
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["format"] = "unavailable",
                ["root"] = null,
                ["exactLaneFrames"] = false,
                ["skins"] = new JsonArray(),
                ["warnings"] = new JsonArray(JsonValue.Create(ex.GetBaseException().Message))
            };
        }
    }

    static (float, float) Pair(JsonElement value, float a, float b)
    {
        if (value.ValueKind != JsonValueKind.Array) return (a, b);
        var items = value.EnumerateArray().Take(2).ToArray();
        return items.Length == 2 && items[0].TryGetSingle(out float x) && items[1].TryGetSingle(out float y) ? (x, y) : (a, b);
    }
    static string Text(JsonElement o, string name) => o.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new InvalidDataException("Missing string " + name + ".");
    static float Number(JsonElement o, string name) => o.TryGetProperty(name, out var v)
        && v.TryGetSingle(out float n) ? n : throw new InvalidDataException("Missing number " + name + ".");
    static int Integer(JsonElement o, string name, int fallback) => o.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : fallback;
}
