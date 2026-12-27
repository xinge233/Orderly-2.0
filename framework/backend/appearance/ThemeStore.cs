using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Orderly.Runtime;

public sealed record ThemePack(string Id, string Title, string Version, int Api, string Base, string? Target = null,
    string? Match = null, string? Accent = null, string? Layout = null, int? Radius = null, string? Program = null, string[]? Slots = null);
public sealed record ThemeInstall(ThemePack Pack, string Hash, bool Enabled, string Path);
public sealed record AppearanceState(ThemeInstall[] Installed, JsonElement? Preferences, bool Safe);

public sealed partial class Workspace
{
    const string ThemeScope = "appearance:installed";
    static bool ThemeKey(string? key) => key != null && Regex.IsMatch(key, @"\A[a-z][a-z0-9-]{0,47}\z");

    public AppearanceState Appearance(bool safe = false)
    {
        lock (gate)
        {
            var prefs = store.Get<Dictionary<string,JsonElement>>("appearance","profile");
            return new(safe ? [] : store.All<ThemeInstall>(ThemeScope).Where(p => p.Pack.Version != "").ToArray(),
                safe || prefs == null ? null : JsonSerializer.SerializeToElement(prefs), safe);
        }
    }

    public void Preferences(JsonElement? value)
    {
        lock (gate)
        {
            if (value is JsonElement p && (p.ValueKind != JsonValueKind.Object || p.GetRawText().Length > 49152 ||
                !p.TryGetProperty("schema",out var v) || v.GetInt32() != 1)) throw Error("外观设置格式无效。");
            store.Put("appearance","profile", value);
        }
    }

    static string Explain(ThemeInstall item) =>
        $"{item.Pack.Title}  ·  {item.Pack.Id}  v{item.Pack.Version}\n来源  {item.Path}\nSHA-256  {item.Hash}\n\n" +
        (item.Pack.Program == null ? "声明式主题，只使用内置布局与受控样式。" :
        "可编程主题！将在后台线程运行 JavaScript，不能视为安全沙箱。仅安装自己编写或已审查的代码。不会向其提供业务数据。\n\n" + item.Pack.Program);

    public void InstallTheme(string path, Func<string,bool> approve)
    {
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > 32768) throw Error("主题包大小上限为 32 KiB。");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        ThemePack t;
        try { t = JsonSerializer.Deserialize<ThemePack>(bytes, Strict) ?? throw Error("主题为空。"); }
        catch (JsonException) { throw Error("主题格式不受支持或包含未知字段。"); }
        if (!ThemeKey(t.Id) || !t.Id.StartsWith("user-") || t.Api != 1 ||
            !Regex.IsMatch(t.Version ?? "", @"\A\d{1,5}\.\d{1,5}\.\d{1,5}\z") ||
            string.IsNullOrWhiteSpace(t.Title) || t.Title.Length > 40 || Regex.IsMatch(t.Title, @"[\p{Cc}\p{Cf}<>]") ||
            t.Match != null && !ThemeKey(t.Match) || t.Radius is < 0 or > 28 ||
            t.Accent != null && !Regex.IsMatch(t.Accent,@"\A#[a-fA-F0-9]{6}\z") ||
            t.Layout is not (null or "side" or "top") ||
            (t.Target == null ? !ThemeKey(t.Base) || t.Match != null ||
                t.Slots != null && (t.Slots.Distinct().Count()!=t.Slots.Length || !t.Slots.Contains("home") ||
                    t.Slots.Any(s=>s is not ("banner" or "home" or "toolbar" or "assistant" or "floating"))) :
                t.Slots != null || !Owns(t.Target) || t.Base is null || !Regex.IsMatch(t.Base, @"\A[a-z][a-z0-9-]{0,31}\z") || t.Layout != null))
            throw Error("请检查主题标识、接口、适用范围和视觉参数。");
        var install = new ThemeInstall(t, Convert.ToHexString(SHA256.HashData(bytes)), true, Path.GetFullPath(path));
        var previous = Appearance().Installed.SingleOrDefault(x => x.Pack.Id == t.Id);
        if (!approve(Explain(install) + (previous == null ? "" : $"\n\n替换原版本 {previous.Pack.Version}  {previous.Hash}")))
            throw new OperationCanceledException();
        lock (gate) store.Put(ThemeScope, t.Id, install);
    }

    public void ChangeTheme(string id, string action, Func<string,bool> approve)
    {
        var item = Appearance().Installed.Single(x => x.Pack.Id == id);
        var updated = action switch {
            "disableTheme" => item with { Enabled = false },
            "enableTheme" => item with { Enabled = true },
            "removeTheme" => item with { Enabled = false, Pack = item.Pack with { Version = "", Program = null } },
            _ => throw Error("不支持的主题操作。")
        };
        if (action != "disableTheme" && !approve(Explain(item))) throw new OperationCanceledException();
        lock (gate) store.Put(ThemeScope, id, updated);
    }
}
