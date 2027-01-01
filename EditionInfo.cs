namespace DesktopClock;

/// <summary>版本标识：框架依赖版构建时带后缀，自包含版无后缀。</summary>
public static class EditionInfo
{
#if SMALL_EDITION
    public const string Suffix = "（精简便携版）";
#elif FD
    public const string Suffix = "（框架依赖版）";
#else
    public const string Suffix = "";
#endif
}
