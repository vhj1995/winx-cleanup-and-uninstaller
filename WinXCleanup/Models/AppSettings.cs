namespace WinXCleanup.Models;

public enum AppVisualStyle
{
    LiquidGlass,
    ModernFluent
}

public enum AppColorMode
{
    System,
    Light,
    Dark
}

public sealed class AppSettings
{
    public AppVisualStyle VisualStyle { get; set; } = AppVisualStyle.LiquidGlass;
    public AppColorMode ColorMode { get; set; } = AppColorMode.System;
    public bool AutoCheckUpdates { get; set; } = true;
}
