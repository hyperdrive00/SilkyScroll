import Foundation

/// English / Simplified Chinese. The English text is the key; t() returns the Chinese when Chinese is on.
/// Placeholders are {0}, {1}, … (as in windows/src/Lang.cs), filled with already formatted text.
enum L {
    private(set) static var zh = false

    /// "auto" follows the first preferred macOS language.
    static func use(_ lang: String) {
        switch lang {
        case "zh": zh = true
        case "en": zh = false
        default: zh = (Locale.preferredLanguages.first ?? "").lowercased().hasPrefix("zh")
        }
    }

    static func t(_ en: String) -> String { zh ? (table[en] ?? calibrationStrings[en] ?? en) : en }

    static func f(_ en: String, _ args: String...) -> String {
        var s = t(en)
        for (i, a) in args.enumerated() { s = s.replacingOccurrences(of: "{\(i)}", with: a) }
        return s
    }

    private static let table: [String: String] = [
        // ---- Apply button, hover tips, game pause ----
        "Apply your changes before quitting?": "退出前应用你的改动吗？",
        "Apply your changes before closing?": "关闭前应用你的改动吗？",
        "Apply your changes first?": "先应用你的改动吗？",
        "Your changes are only previewed in the SilkyScroll window until you apply them.": "在你点“应用”之前，改动只在 SilkyScroll 窗口中预览。",
        "Apply": "应用",
        "Discard Changes": "放弃更改",
        "Keep Editing": "继续编辑",
        "Not applied": "未应用",
        "Not applied yet: try your changes here, then click Apply to use them everywhere.": "尚未应用：先在这里试试你的改动，再点“应用”让它们在所有地方生效。",
        "Calibrate the knob": "校准旋钮",
        "Calibrate the mouse wheel": "校准鼠标滚轮",
        "Calibrate…": "校准…",
        "Measures how you scroll and suggests settings that fit you.": "测量你的滚动习惯，并建议适合你的设置。",
        "Puts this tab back to its defaults. Like any change, it waits for Apply.": "把此页面恢复为默认值。与其他改动一样，需要点“应用”。",
        "Paused: {0}": "已暂停：{0}",
        "{0} is full screen": "{0} 正在全屏",
        "No profile active": "当前没有使用配置方案",
        "Active: {0} (changed)": "当前：{0}（已更改）",
        "Active: {0}": "当前：{0}",
        "Accessibility is allowed, but scrolling is not handled yet.": "已允许辅助功能，但滚动尚未被接管。",
        "Then turn on SilkyScroll in the list.": "然后在列表中打开 SilkyScroll。",
        "How far one slow click scrolls.": "慢速滚动一格时滚动的距离。",
        "Smooth each click": "每格平滑滚动",
        "Off: each click lands at once. Speed boost and glide still work, and a glide is always smooth.": "关闭：每格立即到位。速度加成和惯性滑动仍然有效，惯性滑动始终平滑。",
        "How long each click takes to scroll its distance. Longer feels softer, shorter feels snappier.": "每一格滚完所需的时间。越长越柔和，越短越干脆。",
        "Below this speed every click scrolls the normal distance. Above it, the faster you scroll, the farther each click goes.": "低于这个速度时，每格滚动正常距离；高于它时，滚得越快，每格滚得越远。",
        "At this speed and above, each click gets the top boost.": "达到这个速度及以上时，每格获得最大加成。",
        "The most a fast click is multiplied by. ×1 turns the boost off.": "快速滚动时每格的最大倍数。×1 表示关闭加成。",
        "Speed boost": "速度加成",
        "How fast a flick (or spin) must be to glide.": "拨动（或旋转）要多快才会惯性滑动。",
        "How many quick clicks in a row a flick needs to glide.": "一次拨动需要连续多少个快速格才会惯性滑动。",
        "Fast scrolling that lasts longer than this is continuous scrolling: boost only, no glide.": "快速滚动超过这个时长即视为连续滚动：只加速，不惯性滑动。",
        "Glide time for a flick that is just fast enough to glide.": "刚好达到滑动门槛的拨动的滑动时长。",
        "Glide time for your fastest flicks.": "最快拨动的滑动时长。",
        "Flick speed that gets the longest glide. Slower flicks glide for less time.": "获得最长滑动的拨动速度。较慢的拨动滑动时间较短。",
        "How fast a glide starts, compared with how fast the page was moving when you let go.": "惯性滑动开始时的速度，与松手时页面移动速度的比例。",
        "Glide": "惯性滑动",
        "A profile saves your mouse (and knob) settings under a name, so you can switch between them, for example \"Work\" and \"Gaming\". Switch here or from the menu-bar menu. Language, start at login and the other General options are not part of a profile. Profiles are optional: your applied settings are always kept.": "配置方案会把你的鼠标（和旋钮）设置以一个名称保存下来，方便在它们之间切换，例如“工作”和“游戏”。可以在这里或菜单栏菜单中切换。语言、登录时启动和其他“通用”选项不属于配置方案。配置方案是可选的：已应用的设置总会被保存。",
        "Moves the profile to the Trash.": "把配置方案移到废纸篓。",
        "Replace the active profile with your current settings.": "用当前设置替换当前配置方案。",
        "Add a profile file, for example one exported on another computer or in SilkyScroll for Windows.": "添加配置方案文件，例如在另一台电脑或 Windows 版 SilkyScroll 中导出的文件。",
        "Starts in the menu bar, without opening this window. Off unless you turn it on.": "在菜单栏中启动，不打开此窗口。除非你开启，否则保持关闭。",
        "Startup": "启动",
        "Pause during full-screen games": "全屏游戏时暂停",
        "While a game or another full-screen app is in front, SilkyScroll steps aside completely, so games get your mouse untouched. It resumes when you switch away.": "当游戏或其他全屏应用在前台时，SilkyScroll 会完全让开，游戏收到的鼠标输入不受影响。切换走后自动恢复。",
        "Also pause for": "也为这些应用暂停",
        "e.g. Steam, Minecraft": "例如 Steam, Minecraft",
        "App names, comma separated. While one of them is in front, SilkyScroll steps aside.": "应用名称，用逗号分隔。它们在前台时，SilkyScroll 会让开。",
        "While gaming": "游戏时",
        "Whole-notch apps": "整格滚动的应用",
        "e.g. Terminal": "例如 Terminal",
        "For apps that jump too far with smooth steps: they get whole lines instead. App names, comma separated.": "适用于平滑滚动时跳得太远的应用：改为按整行滚动。应用名称，用逗号分隔。",
        "Other": "其他",
        "How to uninstall": "如何卸载",
        "(whole notches for {0})": "（{0} 使用整格滚动）",

        // ---- menu bar ----
        "Settings…": "设置…",
        "SilkyScroll on": "SilkyScroll 开启",
        "Profile": "配置方案",
        "No saved profiles": "没有已保存的配置方案",
        "Manage profiles…": "管理配置方案…",
        "Start at login": "登录时启动",
        "Quit SilkyScroll": "退出 SilkyScroll",
        "Waiting for the Accessibility permission": "等待辅助功能权限",
        "Off: the mouse wheel works as usual": "已关闭：鼠标滚轮按原样工作",
        "On, but no device is handled (see the Mouse tab)": "已开启，但未处理任何设备（见“鼠标”页）",
        "On: smoothing the mouse wheel and the knob": "已开启：平滑鼠标滚轮和旋钮",
        "On: smoothing the knob only": "已开启：只平滑旋钮",
        "On: smoothing the mouse wheel": "已开启：平滑鼠标滚轮",
        "Profile: {0}": "配置方案：{0}",
        "Profile: {0} (changed)": "配置方案：{0}（已修改）",

        // ---- window ----
        "SilkyScroll – smooth scrolling": "SilkyScroll – 平滑滚动",
        "Mouse": "鼠标",
        "Knob": "旋钮",
        "Profiles": "配置方案",
        "General": "通用",
        "Changes apply right away and are saved automatically.": "更改立即生效并自动保存。",
        "SilkyScroll needs the Accessibility permission": "SilkyScroll 需要辅助功能权限",
        "Accessibility is allowed, but scrolling is not handled yet. Click Check again, or quit and reopen SilkyScroll.":
            "已允许辅助功能，但尚未开始处理滚动。请点击“再次检查”，或退出后重新打开 SilkyScroll。",
        "To smooth the mouse wheel, macOS has to let SilkyScroll read and replace scroll-wheel events. SilkyScroll only looks at scroll-wheel events: it does not read your keyboard, makes no network connections and sends nothing anywhere.":
            "要平滑鼠标滚轮，macOS 需要允许 SilkyScroll 读取并替换滚轮事件。SilkyScroll 只处理滚轮事件：不读取键盘，不联网，也不向任何地方发送数据。",
        "Open Accessibility settings…": "打开辅助功能设置…",
        "Check again": "再次检查",
        "In the list, turn on SilkyScroll. It starts working a few seconds later. If you replaced or moved the app, remove SilkyScroll from the list (minus button) and add it again.":
            "在列表中打开 SilkyScroll，几秒后即可生效。如果你替换或移动过本程序，请先用减号按钮把 SilkyScroll 从列表中移除，再重新添加。",

        // ---- device tabs ----
        "SilkyScroll handles the mouse wheel": "由 SilkyScroll 处理鼠标滚轮",
        "SilkyScroll handles the knob": "由 SilkyScroll 处理旋钮",
        "Scrolling": "滚动",
        "Lines per click": "每格滚动行数",
        "{0} lines": "{0} 行",
        "Smooth each click (off: each click lands at once; glides stay smooth)": "每格平滑滚动（关闭：每格立即到位；惯性滑动仍然平滑）",
        "Smoothness": "平滑度",
        "{0} ms": "{0} 毫秒",
        "Reverse direction": "反转方向",
        "Speed boost — turn faster, scroll farther": "速度加成 — 转得越快，滚得越远",
        "Starts at": "起始速度",
        "Full boost at": "满加成速度",
        "Top boost": "最大加成",
        "off": "关闭",
        "{0} clicks/s": "{0} 格/秒",
        "Glide after a fast flick": "快速拨动后惯性滑动",
        "Glide after a fast spin": "快速旋转后惯性滑动",
        "Keep scrolling briefly after a fast flick": "快速拨动后继续短暂滑动",
        "Keep scrolling briefly after a fast spin": "快速旋转后继续短暂滑动",
        "Flick needed": "所需拨动速度",
        "Spin needed": "所需旋转速度",
        "Clicks needed": "所需格数",
        "{0} clicks": "{0} 格",
        "Max flick length": "拨动时长上限",
        "Max spin length": "旋转时长上限",
        "Shortest glide": "最短滑动时长",
        "Longest glide": "最长滑动时长",
        "Longest glide at": "最长滑动所需速度",
        "Glide speed": "滑动速度",
        "{0} s": "{0} 秒",
        "Only a short, quick spin glides; spinning fast for longer than \"Max spin length\" is continuous scrolling: boost only, and it stops when you stop. The faster the spin, the longer the glide: from \"Shortest glide\" just over the bar to \"Longest glide\" at \"Longest glide at\". Turn one click the other way to stop a glide.":
            "只有短促快速的旋转才会惯性滑动；快速旋转超过“旋转时长上限”视为连续滚动：只加速，停手即停。转得越快，滑得越久：从刚过门槛时的“最短滑动时长”，到达到“最长滑动所需速度”时的“最长滑动时长”。向反方向转一格可停止滑动。",
        "Only a short, quick flick glides; scrolling fast for longer than \"Max flick length\" is continuous scrolling: boost only, and it stops when you stop. The faster the flick, the longer the glide: from \"Shortest glide\" just over the bar to \"Longest glide\" at \"Longest glide at\". Scroll one click the other way to stop a glide.":
            "只有短促快速的拨动才会惯性滑动；快速滚动超过“拨动时长上限”视为连续滚动：只加速，停手即停。拨得越快，滑得越久：从刚过门槛时的“最短滑动时长”，到达到“最长滑动所需速度”时的“最长滑动时长”。向反方向滚一格可停止滑动。",
        "Reset this tab": "重置此页",
        "Reset the {0} tab to its defaults?": "将“{0}”页恢复为默认设置？",
        "Reset": "重置",
        "Last scroll: {0} clicks/s → boost ×{1} → {2} lines per click.": "上次滚动：{0} 格/秒 → 加成 ×{1} → 每格 {2} 行。",
        "Glided {0} s.": "滑动了 {0} 秒。",
        "Glide stopped.": "滑动已停止。",
        "Scroll with the mouse wheel to see your speed here.": "用鼠标滚轮滚动，即可在这里看到你的速度。",
        "Turn the knob to see your speed here.": "转动旋钮，即可在这里看到你的速度。",
        "SilkyScroll leaves the mouse wheel alone: it scrolls as usual.": "SilkyScroll 不处理鼠标滚轮：按原样滚动。",
        "SilkyScroll leaves the knob alone: it scrolls as usual.": "SilkyScroll 不处理旋钮：按原样滚动。",
        "✓ Knob recognized — last seen {0}.": "✓ 已识别旋钮 — 最近一次：{0}。",
        "Knob not seen yet. Turn it once while this window is open.": "尚未检测到旋钮。请在此窗口打开时转动一下。",
        "Knob detection is off while SilkyScroll is off.": "SilkyScroll 关闭时不检测旋钮。",
        "macOS did not let SilkyScroll read the keypad (error {0}). If SilkyScroll is listed in System Settings > Privacy & Security > Input Monitoring, turn it on, then turn the knob profile off and on again.":
            "macOS 不允许 SilkyScroll 读取键盘设备（错误 {0}）。如果“系统设置 > 隐私与安全性 > 输入监控”中列有 SilkyScroll，请打开它，然后把旋钮配置关闭再打开。",
        "Open Input Monitoring settings…": "打开输入监控设置…",
        "just now": "刚刚",
        "{0} s ago": "{0} 秒前",
        "{0} min ago": "{0} 分钟前",
        "over an hour ago": "一小时以前",

        // ---- profiles ----
        "No profile is active. Save the current settings as a profile to switch between setups quickly.":
            "当前未使用配置方案。把当前设置保存为配置方案后，就能在不同设置之间快速切换。",
        "Active profile: {0}": "当前配置方案：{0}",
        "The current settings match it.": "当前设置与它一致。",
        "The current settings differ from it. Click Update to save them into it.": "当前设置与它不同。点击“更新”可把当前设置保存到该方案。",
        "(active)": "（当前）",
        "No saved profiles yet.": "还没有已保存的配置方案。",
        "Load": "载入",
        "Rename…": "重命名…",
        "Delete": "删除",
        "Export…": "导出…",
        "Save current as…": "将当前设置另存为…",
        "Update": "更新",
        "Update “{0}”": "更新“{0}”",
        "Import…": "导入…",
        "Show in Finder": "在访达中显示",
        "A profile holds the Mouse and Knob settings. Profile files are plain text (key=value) and work in SilkyScroll on both Windows and macOS.":
            "配置方案包含“鼠标”和“旋钮”页的设置。配置方案文件是纯文本（key=value），Windows 版和 macOS 版 SilkyScroll 都能使用。",
        "Save the current settings as a profile": "将当前设置保存为配置方案",
        "Profile name": "配置方案名称",
        "Save": "保存",
        "Cancel": "取消",
        "Rename the profile “{0}”": "重命名配置方案“{0}”",
        "Rename": "重命名",
        "A profile named “{0}” already exists. Replace it?": "已存在名为“{0}”的配置方案。要替换吗？",
        "Replace": "替换",
        "Move the profile “{0}” to the Trash?": "将配置方案“{0}”移到废纸篓？",
        "Move to Trash": "移到废纸篓",
        "That name cannot be used. Avoid the characters / \\ : * ? \" < > | and a dot at the start.":
            "不能使用这个名称。请避免使用 / \\ : * ? \" < > | 这些字符，也不要以点开头。",
        "Your changes to “{0}” are not saved. Load “{1}” anyway?": "你对“{0}”的修改尚未保存。仍要载入“{1}”吗？",
        "The current settings are not saved in a profile. Load “{0}” anyway?": "当前设置没有保存在任何配置方案中。仍要载入“{0}”吗？",
        "Loaded “{0}”.": "已载入“{0}”。",
        "Saved “{0}”.": "已保存“{0}”。",
        "Imported: {0}": "已导入：{0}",
        "Exported to {0}.": "已导出到 {0}。",
        "{0} is not a SilkyScroll profile (no Mouse.* or Knob.* lines).": "{0} 不是 SilkyScroll 配置方案（没有 Mouse.* 或 Knob.* 行）。",
        "Could not read “{0}”.": "无法读取“{0}”。",
        "Could not save: {0}": "无法保存：{0}",
        "Could not rename: {0}": "无法重命名：{0}",
        "Could not move to the Trash: {0}": "无法移到废纸篓：{0}",
        "Could not save settings: {0}": "无法保存设置：{0}",

        // ---- general ----
        "SilkyScroll is on": "启用 SilkyScroll",
        "Language": "语言",
        "Same as macOS": "跟随 macOS",
        "Off unless you turn it on. At login, SilkyScroll starts in the menu bar without opening a window.":
            "除非你打开，否则不会启用。登录时 SilkyScroll 只在菜单栏中启动，不打开窗口。",
        "macOS is waiting for your approval in System Settings > General > Login Items.": "macOS 正在等待你在“系统设置 > 通用 > 登录项”中批准。",
        "Open Login Items…": "打开登录项…",
        "Could not change the login item: {0}": "无法更改登录项：{0}",
        "Use a separate profile for the keypad knob": "为键盘旋钮使用单独的配置",
        "For the 514C:8850 macro keypad. When on, SilkyScroll watches that keypad's USB reports to tell its knob from the mouse wheel, and the Knob tab appears. When off, SilkyScroll does not open the keypad at all.":
            "适用于 514C:8850 宏键盘。打开后，SilkyScroll 会读取该键盘的 USB 报告来区分旋钮和鼠标滚轮，并显示“旋钮”页。关闭时，SilkyScroll 完全不访问该键盘。",
        "Permissions": "权限",
        "Accessibility: allowed.": "辅助功能：已允许。",
        "Accessibility: not allowed yet. SilkyScroll cannot smooth scrolling until you allow it.": "辅助功能：尚未允许。在你允许之前，SilkyScroll 无法平滑滚动。",
        "Where things are": "文件位置",
        "App": "程序",
        "Settings file": "设置文件",
        "Profiles folder": "配置方案文件夹",
        "Uninstall": "卸载",
        "1. If you turned on “Start at login”, turn it off above.\n2. Quit SilkyScroll from its menu-bar menu.\n3. Move SilkyScroll.app to the Trash.\n4. Optional: delete the folder ~/Library/Application Support/SilkyScroll (settings and profiles).\n5. Optional: remove SilkyScroll from System Settings > Privacy & Security > Accessibility (and Input Monitoring, if it is listed there).":
            "1. 如果你打开过“登录时启动”，请先在上方关闭。\n2. 从菜单栏菜单中退出 SilkyScroll。\n3. 把 SilkyScroll.app 移到废纸篓。\n4. 可选：删除文件夹 ~/Library/Application Support/SilkyScroll（设置和配置方案）。\n5. 可选：在“系统设置 > 隐私与安全性 > 辅助功能”（以及“输入监控”，如果列有的话）中移除 SilkyScroll。",
        "SilkyScroll makes no network connections, collects nothing and has no telemetry. Version {0}.":
            "SilkyScroll 不联网，不收集任何数据，也没有遥测。版本 {0}。",
    ]
}

/// Fixed decimals; with trim, trailing zeros go ("2.50" -> "2.5", "3.00" -> "3").
func fmt(_ v: Double, _ decimals: Int, trim: Bool = false) -> String {
    var s = String(format: "%.\(decimals)f", v)
    if trim && s.contains(".") {
        while s.hasSuffix("0") { s.removeLast() }
        if s.hasSuffix(".") { s.removeLast() }
    }
    return s
}

func ago(_ ms: Double) -> String {
    if ms < 1500 { return L.t("just now") }
    if ms < 60_000 { return L.f("{0} s ago", fmt(ms / 1000, 0)) }
    if ms < 3_600_000 { return L.f("{0} min ago", fmt(ms / 60_000, 0)) }
    return L.t("over an hour ago")
}
