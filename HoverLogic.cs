namespace FloatVideo;

// 悬停决策纯逻辑（无 WinForms 依赖，可独立自动测试）
public enum HoverAction
{
    None,
    Hide,           // 暂停并隐藏
    ToggleControls, // 右键切换控制界面
    Inside          // 鼠标在窗口内（武装悬停，必要时续播）
}

public readonly record struct HoverInput(
    bool Visible,
    bool BrowseMode,
    bool DialogOpen,
    bool HideModeOff,
    bool WindowNormal,
    bool CursorInside,
    bool UrlFocused,
    bool DropdownOpen,
    bool MouseButtonsDown,
    bool HoverArmed,
    bool RightClicked,
    bool Clicked,
    double ElapsedMs,
    double OutsideMs);

public static class HoverLogic
{
    public static HoverAction Decide(HoverInput i)
    {
        if (!i.Visible || i.BrowseMode || i.DialogOpen || i.HideModeOff || !i.WindowNormal)
            return HoverAction.None;

        // 窗口内右键：切换控制界面
        if (i.RightClicked && i.CursorInside)
            return HoverAction.ToggleControls;

        // 点击窗口外部：立即隐藏（下拉打开时先让下拉关闭）
        if (i.Clicked && !i.CursorInside && i.ElapsedMs > 500 && !i.DropdownOpen)
            return HoverAction.Hide;

        // 正在操作下拉/拖动时不隐藏
        if (i.DropdownOpen || i.MouseButtonsDown)
            return HoverAction.None;

        if (i.CursorInside)
            return HoverAction.Inside;

        // 鼠标已在窗口外：地址栏焦点不再阻挡隐藏
        // （旧逻辑把 UrlFocused 守卫放在移出判断之前，贴完链接按回车后
        //   地址栏一直保持焦点，移开永远走不到隐藏分支——这是移开不暂停的主因）
        _ = i.UrlFocused;
        if (!i.HoverArmed)
            return i.ElapsedMs > 1200 ? HoverAction.Hide : HoverAction.None;
        return i.OutsideMs >= 100 ? HoverAction.Hide : HoverAction.None;
    }
}
