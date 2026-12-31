using FloatVideo;

var failures = 0;
void Check(string name, HoverAction expected, HoverInput input)
{
    var actual = HoverLogic.Decide(input);
    var ok = actual == expected;
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}: expected={expected} actual={actual}");
}

HoverInput Base() => new(
    Visible: true, BrowseMode: false, DialogOpen: false, HideModeOff: false,
    WindowNormal: true, CursorInside: false, UrlFocused: false, DropdownOpen: false,
    MouseButtonsDown: false, HoverArmed: true, RightClicked: false, Clicked: false,
    ElapsedMs: 5000, OutsideMs: 200);

// 主回归：贴链接回车后地址栏保持焦点，鼠标移开必须隐藏暂停
Check("地址栏焦点+移开200ms => Hide", HoverAction.Hide, Base() with { UrlFocused = true });
Check("地址栏焦点+移开50ms => None(未到0.1s)", HoverAction.None, Base() with { UrlFocused = true, OutsideMs = 50 });
Check("无焦点+移开200ms => Hide", HoverAction.Hide, Base());
Check("鼠标在窗口内 => Inside(续播)", HoverAction.Inside, Base() with { CursorInside = true, OutsideMs = 0 });
Check("地址栏焦点+鼠标在内 => Inside", HoverAction.Inside, Base() with { CursorInside = true, UrlFocused = true, OutsideMs = 0 });
Check("下拉打开+移开 => None(正在选历史)", HoverAction.None, Base() with { DropdownOpen = true });
Check("鼠标按键按下拖动+移开 => None", HoverAction.None, Base() with { MouseButtonsDown = true });
Check("点击外部 => Hide", HoverAction.Hide, Base() with { Clicked = true, OutsideMs = 0 });
Check("右键窗口内 => ToggleControls", HoverAction.ToggleControls, Base() with { RightClicked = true, CursorInside = true, OutsideMs = 0 });
Check("右键外部 => Hide(点击外部)", HoverAction.Hide, Base() with { RightClicked = true, Clicked = true, OutsideMs = 0 });
Check("未武装+唤起1.3s不进来 => Hide", HoverAction.Hide, Base() with { HoverArmed = false, ElapsedMs = 1300, OutsideMs = 0 });
Check("未武装+唤起0.5s => None(给时间移进来)", HoverAction.None, Base() with { HoverArmed = false, ElapsedMs = 500, OutsideMs = 0 });
Check("选片大窗+移开 => None", HoverAction.None, Base() with { BrowseMode = true });
Check("悬停关闭+移开 => None", HoverAction.None, Base() with { HideModeOff = true });
Check("对话框打开+移开 => None", HoverAction.None, Base() with { DialogOpen = true });

Console.WriteLine(failures == 0 ? "ALL TESTS PASSED" : $"{failures} FAILURES");
return failures;
