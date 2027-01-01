using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopClock;

public enum VerticalAlign
{
    Center,
    Top,
    Bottom
}

public enum TextColorMode
{
    Auto,
    Light,
    Dark
}

public enum BackdropMode
{
    Auto,
    Always,
    Never
}

public enum DisplayStyle
{
    Text,
    Led
}

public enum RepeatMode
{
    Once,
    Daily,
    Weekdays,
    Custom,
    Shift
}

public class ShiftDayTime
{
    public int Hour { get; set; } = 7;
    public int Minute { get; set; } = 0;

    public ShiftDayTime Clone() => (ShiftDayTime)MemberwiseClone();

    public void Normalize()
    {
        Hour = MathCompat.Clamp(Hour, 0, 23);
        Minute = MathCompat.Clamp(Minute, 0, 59);
    }
}

public class AlarmItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; set; } = true;
    public int Hour { get; set; } = 7;
    public int Minute { get; set; } = 0;
    public RepeatMode Repeat { get; set; } = RepeatMode.Once;
    public int WeekDaysMask { get; set; } = 0x1F; // bit0=周一 ... bit6=周日
    public bool DeleteAfterRing { get; set; } = false;
    public string Remark { get; set; } = "";
    public string OnceDate { get; set; } = ""; // 只响一次闹钟的计划日期 yyyy-MM-dd

    // 轮班制
    public int ShiftCycleDays { get; set; } = 4;
    public string ShiftStartDate { get; set; } = "";
    public List<ShiftDayTime> ShiftTimes { get; set; } = new List<ShiftDayTime>();

    public AlarmItem Clone()
    {
        var copy = (AlarmItem)MemberwiseClone();
        copy.ShiftTimes = ShiftTimes == null
            ? new List<ShiftDayTime>()
            : ShiftTimes.Select(t => t.Clone()).ToList();
        return copy;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
        Hour = MathCompat.Clamp(Hour, 0, 23);
        Minute = MathCompat.Clamp(Minute, 0, 59);
        WeekDaysMask &= 0x7F;
        if (Repeat == RepeatMode.Custom && WeekDaysMask == 0) WeekDaysMask = 0x1F;

        ShiftCycleDays = MathCompat.Clamp(ShiftCycleDays, 1, 30);
        if (ShiftTimes == null) ShiftTimes = new List<ShiftDayTime>();
        ShiftTimes.RemoveAll(t => t == null);
        while (ShiftTimes.Count < ShiftCycleDays)
            ShiftTimes.Add(new ShiftDayTime { Hour = Hour, Minute = Minute });
        if (ShiftTimes.Count > ShiftCycleDays)
            ShiftTimes.RemoveRange(ShiftCycleDays, ShiftTimes.Count - ShiftCycleDays);
        foreach (ShiftDayTime t in ShiftTimes) t.Normalize();

        if (!DateTime.TryParseExact(ShiftStartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
        {
            ShiftStartDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (Repeat == RepeatMode.Once)
        {
            if (!DateTime.TryParseExact(OnceDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _))
            {
                OnceDate = AlarmSchedule.ComputeOnceDate(Hour, Minute, DateTime.Now);
            }
        }
        else
        {
            OnceDate = "";
        }

        Remark = (Remark ?? string.Empty).Trim();
        if (Remark.Length > 80) Remark = Remark.Substring(0, 80);
    }
}

public class AppSettings
{
    public double RightMargin { get; set; } = 56;
    public VerticalAlign VerticalAlign { get; set; } = VerticalAlign.Center;
    public double VerticalOffset { get; set; } = 0;

    public string FontFamily { get; set; } = "Segoe UI";
    public double TimeFontSize { get; set; } = 96;
    public double WindowOpacity { get; set; } = 1.0;

    public bool ShowSeconds { get; set; } = true;
    public bool ShowDate { get; set; } = true;
    public bool Use24Hour { get; set; } = true;

    public DisplayStyle DisplayStyle { get; set; } = DisplayStyle.Led;

    public TextColorMode TextColor { get; set; } = TextColorMode.Auto;
    public BackdropMode Backdrop { get; set; } = BackdropMode.Never;

    public int RefreshIntervalSeconds { get; set; } = 10;

    // 倒计时
    public int CountdownMinutes { get; set; } = 5;
    public int CountdownSeconds { get; set; } = 0;
    public string CountdownRemark { get; set; } = "";

    // 定时闹钟列表
    public List<AlarmItem> Alarms { get; set; } = new List<AlarmItem>();

    public static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var map = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                if (map != null)
                {
                    var s = new AppSettings();
                    s.RightMargin = GetDouble(map, "RightMargin", s.RightMargin);
                    s.VerticalAlign = GetEnum(map, "VerticalAlign", s.VerticalAlign);
                    s.VerticalOffset = GetDouble(map, "VerticalOffset", s.VerticalOffset);
                    s.FontFamily = GetString(map, "FontFamily", s.FontFamily);
                    s.TimeFontSize = GetDouble(map, "TimeFontSize", s.TimeFontSize);
                    s.WindowOpacity = GetDouble(map, "WindowOpacity", s.WindowOpacity);
                    s.ShowSeconds = GetBool(map, "ShowSeconds", s.ShowSeconds);
                    s.ShowDate = GetBool(map, "ShowDate", s.ShowDate);
                    s.Use24Hour = GetBool(map, "Use24Hour", s.Use24Hour);
                    s.DisplayStyle = GetEnum(map, "DisplayStyle", s.DisplayStyle);
                    s.TextColor = GetEnum(map, "TextColor", s.TextColor);
                    s.Backdrop = GetEnum(map, "Backdrop", s.Backdrop);
                    s.RefreshIntervalSeconds = GetInt(map, "RefreshIntervalSeconds", s.RefreshIntervalSeconds);
                    s.CountdownMinutes = GetInt(map, "CountdownMinutes", s.CountdownMinutes);
                    s.CountdownSeconds = GetInt(map, "CountdownSeconds", s.CountdownSeconds);
                    s.CountdownRemark = GetString(map, "CountdownRemark", s.CountdownRemark);

                    s.Alarms = new List<AlarmItem>();
                    if (map.TryGetValue("Alarms", out object? alarmsObj)
                        && alarmsObj is System.Collections.IEnumerable arr
                        && !(alarmsObj is string))
                    {
                        foreach (object? entry in arr)
                        {
                            if (entry is Dictionary<string, object> am)
                            {
                                var item = new AlarmItem
                                {
                                    Id = GetString(am, "Id", Guid.NewGuid().ToString("N")),
                                    Enabled = GetBool(am, "Enabled", true),
                                    Hour = GetInt(am, "Hour", 7),
                                    Minute = GetInt(am, "Minute", 0),
                                    Repeat = GetEnum(am, "Repeat", RepeatMode.Once),
                                    WeekDaysMask = GetInt(am, "WeekDaysMask", 0x1F),
                                    DeleteAfterRing = GetBool(am, "DeleteAfterRing", false),
                                    OnceDate = GetString(am, "OnceDate", ""),
                                    ShiftCycleDays = GetInt(am, "ShiftCycleDays", 4),
                                    ShiftStartDate = GetString(am, "ShiftStartDate", ""),
                                    ShiftTimes = ParseShiftTimes(am),
                                    Remark = GetString(am, "Remark", "")
                                };
                                item.Normalize();
                                s.Alarms.Add(item);
                            }
                        }
                    }
                    else
                    {
                        // 旧版单闹钟配置迁移
                        var legacy = new AlarmItem
                        {
                            Enabled = GetBool(map, "AlarmEnabled", false),
                            Repeat = GetBool(map, "AlarmDaily", false) ? RepeatMode.Daily : RepeatMode.Once,
                            Remark = GetString(map, "AlarmRemark", "")
                        };
                        string legacyTime = GetString(map, "AlarmTime", "07:00");
                        if (TimeSpan.TryParseExact(legacyTime, @"hh\:mm", CultureInfo.InvariantCulture, out TimeSpan ts))
                        {
                            legacy.Hour = ts.Hours;
                            legacy.Minute = ts.Minutes;
                        }
                        legacy.Normalize();
                        s.Alarms.Add(legacy);
                    }

                    s.Normalize();
                    return s;
                }
            }
        }
        catch
        {
            // 配置损坏时回退到默认值
        }

        var defaults = new AppSettings();
        defaults.Save();
        return defaults;
    }

    public void Save()
    {
        try
        {
            var lines = new List<string>
            {
                "  \"RightMargin\": " + Fmt(RightMargin) + ",",
                "  \"VerticalAlign\": \"" + VerticalAlign + "\",",
                "  \"VerticalOffset\": " + Fmt(VerticalOffset) + ",",
                "  \"FontFamily\": \"" + Escape(FontFamily) + "\",",
                "  \"TimeFontSize\": " + Fmt(TimeFontSize) + ",",
                "  \"WindowOpacity\": " + Fmt(WindowOpacity) + ",",
                "  \"ShowSeconds\": " + FmtBool(ShowSeconds) + ",",
                "  \"ShowDate\": " + FmtBool(ShowDate) + ",",
                "  \"Use24Hour\": " + FmtBool(Use24Hour) + ",",
                "  \"DisplayStyle\": \"" + DisplayStyle + "\",",
                "  \"TextColor\": \"" + TextColor + "\",",
                "  \"Backdrop\": \"" + Backdrop + "\",",
                "  \"RefreshIntervalSeconds\": " + RefreshIntervalSeconds.ToString(CultureInfo.InvariantCulture) + ",",
                "  \"CountdownMinutes\": " + CountdownMinutes.ToString(CultureInfo.InvariantCulture) + ",",
                "  \"CountdownSeconds\": " + CountdownSeconds.ToString(CultureInfo.InvariantCulture) + ",",
                "  \"CountdownRemark\": \"" + Escape(CountdownRemark) + "\","
            };

            if (Alarms.Count == 0)
            {
                lines.Add("  \"Alarms\": []");
            }
            else
            {
                lines.Add("  \"Alarms\": [");
                for (int i = 0; i < Alarms.Count; i++)
                {
                    AlarmItem a = Alarms[i];
                    lines.Add("    {");
                    lines.Add("      \"Id\": \"" + Escape(a.Id) + "\",");
                    lines.Add("      \"Enabled\": " + FmtBool(a.Enabled) + ",");
                    lines.Add("      \"Hour\": " + a.Hour.ToString(CultureInfo.InvariantCulture) + ",");
                    lines.Add("      \"Minute\": " + a.Minute.ToString(CultureInfo.InvariantCulture) + ",");
                    lines.Add("      \"Repeat\": \"" + a.Repeat + "\",");
                    lines.Add("      \"WeekDaysMask\": " + a.WeekDaysMask.ToString(CultureInfo.InvariantCulture) + ",");
                    lines.Add("      \"DeleteAfterRing\": " + FmtBool(a.DeleteAfterRing) + ",");
                    lines.Add("      \"OnceDate\": \"" + Escape(a.OnceDate) + "\",");
                    lines.Add("      \"ShiftCycleDays\": " + a.ShiftCycleDays.ToString(CultureInfo.InvariantCulture) + ",");
                    lines.Add("      \"ShiftStartDate\": \"" + Escape(a.ShiftStartDate) + "\",");
                    string shiftTimesJson = string.Join(", ", a.ShiftTimes.Select(t =>
                        "{\"Hour\":" + t.Hour.ToString(CultureInfo.InvariantCulture) +
                        ",\"Minute\":" + t.Minute.ToString(CultureInfo.InvariantCulture) + "}"));
                    lines.Add("      \"ShiftTimes\": [" + shiftTimesJson + "],");
                    lines.Add("      \"Remark\": \"" + Escape(a.Remark) + "\"");
                    lines.Add(i == Alarms.Count - 1 ? "    }" : "    },");
                }
                lines.Add("  ]");
            }

            string json = "{\n" + string.Join("\n", lines) + "\n}";
            File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
        }
        catch
        {
            // 写入失败不影响运行
        }
    }

    public void Normalize()
    {
        RightMargin = MathCompat.Clamp(RightMargin, 0, 2000);
        VerticalOffset = MathCompat.Clamp(VerticalOffset, -2000, 2000);
        RefreshIntervalSeconds = MathCompat.Clamp(RefreshIntervalSeconds, 2, 600);

        // 精简便携版：除右侧边距、垂直偏移、刷新间隔、开机启动外，其余外观选项固定为默认值
        VerticalAlign = VerticalAlign.Center;
        FontFamily = "Segoe UI";
        TimeFontSize = 96;
        WindowOpacity = 1.0;
        ShowSeconds = true;
        ShowDate = true;
        Use24Hour = true;
        DisplayStyle = DisplayStyle.Led;
        TextColor = TextColorMode.Auto;
        Backdrop = BackdropMode.Never; // 不绘制半透明底板，避免壁纸出现白色/黑色阴影块

        CountdownMinutes = MathCompat.Clamp(CountdownMinutes, 0, 60);
        CountdownSeconds = MathCompat.Clamp(CountdownSeconds, 0, 59);
        CountdownRemark = (CountdownRemark ?? string.Empty).Trim();
        if (CountdownRemark.Length > 80) CountdownRemark = CountdownRemark.Substring(0, 80);

        if (Alarms == null) Alarms = new List<AlarmItem>();
        var seenIds = new HashSet<string>();
        for (int i = 0; i < Alarms.Count; i++)
        {
            AlarmItem? a = Alarms[i];
            if (a == null)
            {
                Alarms.RemoveAt(i);
                i--;
                continue;
            }
            a.Normalize();
            if (!seenIds.Add(a.Id)) a.Id = Guid.NewGuid().ToString("N");
            seenIds.Add(a.Id);
        }
        if (Alarms.Count > 20) Alarms = Alarms.Take(20).ToList();
    }

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.Alarms = Alarms.Select(a => a.Clone()).ToList();
        return copy;
    }

    private static string Fmt(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    private static string FmtBool(bool v) => v ? "true" : "false";

    private static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    private static List<ShiftDayTime> ParseShiftTimes(Dictionary<string, object> map)
    {
        var list = new List<ShiftDayTime>();
        if (map.TryGetValue("ShiftTimes", out object? v)
            && v is System.Collections.IEnumerable en
            && !(v is string))
        {
            foreach (object? entry in en)
            {
                if (entry is Dictionary<string, object> tm)
                {
                    list.Add(new ShiftDayTime
                    {
                        Hour = GetInt(tm, "Hour", 7),
                        Minute = GetInt(tm, "Minute", 0)
                    });
                }
            }
        }
        return list;
    }

    private static string GetString(Dictionary<string, object> map, string key, string fallback)
    {
        if (map.TryGetValue(key, out object? v) && v != null) return v.ToString() ?? fallback;
        return fallback;
    }

    private static bool GetBool(Dictionary<string, object> map, string key, bool fallback)
    {
        if (!map.TryGetValue(key, out object? v) || v == null) return fallback;
        if (v is bool b) return b;
        return bool.TryParse(v.ToString(), out bool parsed) ? parsed : fallback;
    }

    private static int GetInt(Dictionary<string, object> map, string key, int fallback)
    {
        if (!map.TryGetValue(key, out object? v) || v == null) return fallback;
        try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
        catch { return fallback; }
    }

    private static double GetDouble(Dictionary<string, object> map, string key, double fallback)
    {
        if (!map.TryGetValue(key, out object? v) || v == null) return fallback;
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
        catch { return fallback; }
    }

    private static T GetEnum<T>(Dictionary<string, object> map, string key, T fallback) where T : struct
    {
        if (!map.TryGetValue(key, out object? v) || v == null) return fallback;
        if (v is string s && Enum.TryParse(s, true, out T parsed))
            return parsed;
        try { return (T)Enum.ToObject(typeof(T), v); }
        catch { return fallback; }
    }
}
