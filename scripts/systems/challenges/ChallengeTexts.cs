using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace Kuros.Systems.Challenges;

/// <summary>挑战文案的唯一运行入口；CSV是源文件，不由资源导出工具生成或覆盖。</summary>
public static class ChallengeTexts
{
    public const string CsvPath = "res://data/challenge_texts.csv";
    private static ChallengeTextCatalog? _catalog;
    private static bool _attempted;
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);

    public static bool TryReload(out string error) => TryReload(CsvPath, out error);

    // 工具/隔离检查可从临时副本验证重载；正式运行始终使用CsvPath。
    internal static bool TryReload(string path, out string error)
    {
        _attempted = true;
        if (!ChallengeTextCatalog.TryLoad(path, out var candidate, out error)) return false;
        _catalog = candidate; Reported.Clear(); return true;
    }

    public static string Get(string key, params (string Name, object Value)[] values)
    {
        if (!_attempted && !TryReload(out var loadError)) Report("load", loadError);
        string error = "No valid challenge text catalog is loaded.";
        if (_catalog != null && _catalog.TryFormat(key, values, out var text, out error)) return text;
        Report(key, error);
        return "[" + key + "]"; // 错误明确可见，不回退到另一份脚本文案。
    }

    private static void Report(string key, string error)
    {
        if (Reported.Add(key)) GD.PushError($"[ChallengeTexts] {CsvPath}: {error}");
    }

    // 仅规定程序所需键和参数，不在代码中保存第二份默认文案。
    internal static readonly IReadOnlyDictionary<string, string> Contracts = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["name.ClearWaves"] = "", ["name.DamageLimit"] = "", ["name.TimedClear"] = "",
        ["name.PreserveFurniture"] = "", ["name.Counters"] = "", ["name.External"] = "",
        ["description.ClearWaves"] = "extra_waves", ["description.DamageLimit"] = "max_hits",
        ["description.TimedClear"] = "seconds", ["description.PreserveFurniture"] = "target",
        ["description.Counters"] = "target", ["description.External"] = "",
        ["progress.ClearWaves"] = "description", ["progress.DamageLimit"] = "current|target",
        ["progress.TimedClear"] = "", ["progress.PreserveFurniture"] = "current|target",
        ["progress.Counters"] = "current|target", ["progress.External"] = "description",
        ["hud.wave"] = "current|total", ["hud.remaining"] = "remaining", ["hud.elapsed"] = "elapsed",
        ["hud.failed"] = "", ["join.names"] = "", ["join.objectives"] = "", ["join.reasons"] = "",
        ["status.unavailable"] = "", ["status.entry_closed"] = "", ["status.succeeded"] = "completed|total",
        ["status.clearing_suffix"] = "", ["status.running"] = "wave|waves|elapsed|objectives",
        ["status.with_name"] = "name|description",
        ["legacy.progress.DamageLimit"] = "current|target", ["legacy.progress.TimedClear"] = "seconds",
        ["legacy.progress.PreserveFurniture"] = "current|target", ["legacy.progress.Counters"] = "current|target",
        ["legacy.progress.External"] = "",
        ["failure.damage_limit"] = "current|target", ["failure.timed_out"] = "",
        ["failure.furniture"] = "target", ["failure.counters"] = "target",
        ["failure.player_unavailable"] = "", ["failure.wave"] = "reason",
        ["bubble.failed_title"] = "", ["bubble.failed_body"] = "", ["action.start"] = "",
        ["error.not_connected"] = "", ["error.enter_area"] = "", ["error.cannot_retry"] = "",
        ["error.cannot_start"] = "", ["error.conditions"] = "", ["error.no_arena"] = "",
        ["error.settings"] = "", ["error.no_configuration"] = "", ["error.base_waves"] = "",
        ["error.extra_waves"] = "required|available", ["error.wave_configuration"] = "wave",
        ["error.no_combination"] = "", ["error.selection_settings"] = "", ["error.too_many_combinations"] = "",
        ["console.start"] = ""
    };
}

/// <summary>只读CSV目录：严格验证全部必需键和占位符后才可用于运行或替换旧缓存。</summary>
public sealed class ChallengeTextCatalog
{
    private sealed record Entry(string Template, HashSet<string> Parameters);
    private readonly Dictionary<string, Entry> _entries;
    private static readonly Regex Name = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
    private static readonly Regex Key = new(@"^[A-Za-z][A-Za-z0-9_.]*$", RegexOptions.CultureInvariant);
    private static readonly Regex Token = new(@"\{(?<name>[A-Za-z_][A-Za-z0-9_]*)(?::(?<format>0(?:\.[0#]{1,3})?))?\}", RegexOptions.CultureInvariant);
    public int Count => _entries.Count;
    private ChallengeTextCatalog(Dictionary<string, Entry> entries) => _entries = entries;

    public static bool TryLoad(string path, out ChallengeTextCatalog? catalog, out string error)
    {
        catalog = null;
        if (!FileAccess.FileExists(path)) { error = "CSV file is missing: " + path; return false; }
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) { error = "Cannot open CSV: " + path; return false; }
        return TryParse(file.GetAsText(), out catalog, out error);
    }

    public static bool TryParse(string csv, out ChallengeTextCatalog? catalog, out string error)
    {
        catalog = null;
        try
        {
            var rows = ParseCsv(csv.TrimStart('\uFEFF'));
            if (rows.Count == 0) throw new FormatException("CSV is empty.");
            var headers = rows[0];
            string[] expected = { "Key", "Text", "Parameters", "Usage" };
            if (headers.Length != expected.Length || !headers.ToHashSet(StringComparer.Ordinal).SetEquals(expected))
                throw new FormatException("Headers must be Key,Text,Parameters,Usage (each exactly once).");
            int keyColumn = Array.IndexOf(headers, "Key"), textColumn = Array.IndexOf(headers, "Text"), parameterColumn = Array.IndexOf(headers, "Parameters");
            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            for (int i = 1; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.Length == 1 && row[0].Length == 0) continue;
                if (row.Length != headers.Length) throw new FormatException($"Record {i + 1}: expected {headers.Length} columns.");
                string key = row[keyColumn].Trim(), template = row[textColumn].Replace(@"\n", "\n");
                if (!Key.IsMatch(key) || entries.ContainsKey(key)) throw new FormatException($"Record {i + 1}: invalid/duplicate key '{key}'.");
                if (template.Length == 0 || string.IsNullOrWhiteSpace(template) && key != "join.objectives")
                    throw new FormatException($"{key}: text is empty.");
                var parameters = row[parameterColumn].Length == 0 ? Array.Empty<string>() : row[parameterColumn].Split('|');
                var declared = parameters.ToHashSet(StringComparer.Ordinal);
                if (parameters.Any(p => !Name.IsMatch(p)) || declared.Count != parameters.Length)
                    throw new FormatException($"{key}: invalid/duplicate parameter names.");
                string escaped = EscapeBraces(template);
                var actual = Token.Matches(escaped).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
                string unmatched = Token.Replace(escaped, "");
                if (unmatched.Contains('{') || unmatched.Contains('}') || !actual.SetEquals(declared))
                    throw new FormatException($"{key}: placeholders must match Parameters exactly ({row[parameterColumn]}).");
                entries.Add(key, new(escaped, declared));
            }
            foreach (var (key, parameters) in ChallengeTexts.Contracts)
            {
                if (!entries.TryGetValue(key, out var entry)) throw new FormatException("Required key is missing: " + key);
                var expectedParameters = parameters.Length == 0 ? Array.Empty<string>() : parameters.Split('|');
                if (!entry.Parameters.SetEquals(expectedParameters)) throw new FormatException(key + ": Parameters do not match the caller contract.");
            }
            catalog = new(entries); error = ""; return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        { error = ex.Message; return false; }
    }

    public bool TryFormat(string key, (string Name, object Value)[] values, out string text, out string error)
    {
        text = "";
        try
        {
            if (!_entries.TryGetValue(key, out var entry)) throw new FormatException("Unknown key: " + key);
            var arguments = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);
            if (entry.Parameters.Any(p => !arguments.ContainsKey(p))) throw new FormatException(key + ": a required argument is missing.");
            text = Token.Replace(entry.Template, match =>
            {
                object value = arguments[match.Groups["name"].Value];
                string format = match.Groups["format"].Value;
                if (format.Length > 0 && value is not IFormattable) throw new FormatException(key + ": numeric format requires a number.");
                return value is IFormattable formattable ? formattable.ToString(format.Length == 0 ? null : format, CultureInfo.InvariantCulture)
                    : value?.ToString() ?? "";
            }).Replace('\u0001', '{').Replace('\u0002', '}');
            error = ""; return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        { error = ex.Message; return false; }
    }

    private static string EscapeBraces(string text) => text.Replace("{{", "\u0001").Replace("}}", "\u0002");

    private static List<string[]> ParseCsv(string csv)
    {
        var records = new List<string[]>(); var row = new List<string>(); var cell = new StringBuilder();
        bool quoted = false, closed = false;
        for (int i = 0; i < csv.Length; i++)
        {
            char ch = csv[i];
            if (quoted)
            {
                if (ch == '"') { if (i + 1 < csv.Length && csv[i + 1] == '"') { cell.Append('"'); i++; } else { quoted = false; closed = true; } }
                else cell.Append(ch);
            }
            else if (ch is ',' or '\n' or '\r')
            {
                row.Add(cell.ToString()); cell.Clear(); closed = false;
                if (ch != ',') { if (ch == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n') i++; records.Add(row.ToArray()); row.Clear(); }
            }
            else if (ch == '"' && cell.Length == 0 && !closed) quoted = true;
            else { if (closed || ch == '"') throw new FormatException("Malformed CSV quoting."); cell.Append(ch); }
        }
        if (quoted) throw new FormatException("Unclosed CSV quote.");
        if (cell.Length > 0 || row.Count > 0 || closed) { row.Add(cell.ToString()); records.Add(row.ToArray()); }
        return records;
    }
}
