# -*- coding: utf-8 -*-
"""用模板 + 上次导出的数据重建「无法自动重装清单」HTML（离线预览 / 回归用）。

为什么需要这个工具：这份产物本来由 WPF 程序在导出时生成，而程序要跑一次完整扫描。
改模板/改排除规则后，想在不动系统、不重装的情况下看实际效果，就需要一个离线重建路径。

数据来源：`tools/uninstallable-source.json`（首次运行时从现有产物里抽出来的一次快照，
含名字 / 包键 / 版本 / 类型），加上 `dist/Export/apps.json` 里的 winget 包 ID
（重复识别用）。判定规则与 `ExportProfiles.SplitUninstallable` 一一对应，
两边任何一处改了都要同步 —— 这里只做「看得见的验证」，不替代 SelfTest。

用法：
    python tools/rebuild_uninstallable_html.py            # 重建并打印统计
    python tools/rebuild_uninstallable_html.py --check    # 只校验现有产物，不写盘
"""
import json
import os
import re
import sys
import unicodedata
from urllib.parse import quote

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
HTML = os.path.join(ROOT, "dist", "Export", "无法自动重装清单-apps.html")
APPS = os.path.join(ROOT, "dist", "Export", "apps.json")
SNAP = os.path.join(ROOT, "tools", "uninstallable-source.json")
TMPL = os.path.join(ROOT, "WingetManagerWpf", "Templates", "uninstallable.html.tmpl")
CS_SOURCE = os.path.join(ROOT, "WingetManagerWpf", "Services", "ExportProfiles.cs")

# ── 与 C# 保持一致的规则表 ────────────────────────────────────────────────
RUNTIME_HINTS = ["redistributable", "vcredist", "runtime", "framework package", ".net native",
                 "handwriting", "directx", "运行库", "visual c++",
                 # 火绒等安全软件的右键菜单扩展：宿主回来时自己跟着回来，无独立安装包。
                 # 只按显示名匹配（PixPin 的包键含 pixpincontextmenu 但显示名是 PixPin，不命中）。
                 # 有意不收中文「右键菜单」：右键菜单管理类工具是正常软件，收进来会误杀。
                 "hrcontextmenu", "contextmenu"]
BUILTIN_HINTS = ["microsoft edge", "game bar", "windows package manager", "winget source",
                 "windows 计算器", "windows 记事本", "windows 照片", "windows 画图",
                 "截图工具", "snipping tool", "screensketch"]
# 随系统走的 msix 家族前缀：必须逐条列明产品，绝不能放宽到 msix\microsoft.
# （Office / VS 也是 Microsoft 发布的，宽匹配会把真正要手装的软件一起藏掉。）
BUILTIN_MSIX_PREFIXES = ("msix\\microsoft.windows", "msix\\microsoft.winget.",
                         "msix\\microsoft.screensketch", "msix\\microsoft.webpimageextension")
DRIVER_HINTS = ["driver", "驱动", "realtek", "nvidia", "radeon", "amd software", "amd install manager",
                "amd chipset", "management engine", "chipset", "audio control",
                "graphics command center", "graphics driver"]
SATELLITE_HINTS = ["service", "服务", "helper", "辅助", "update", "更新", "maintenance"]
GENERIC_SEGMENTS = {"universal", "stable", "exe", "cli", "app", "beta", "community",
                    "desktop", "client", "plus", "preview", "nightly"}
# 显式别名表，只用于 Duplicate 判定，与 ExportProfiles.NameAliases 逐条一致：
#   Weixin/weixinshare/微信 → WeChat；
#   夸克网盘/QuarkCloudDrive → Alibaba.QuarkCloudDrive。
# key/value 均为 norm() 之后的形式；不做拼音模糊猜测，避免误杀读音相近的无关软件。
# 注意整标识符 norm("Alibaba.QuarkCloudDrive") == "alibabaquarkclouddrive"（点号去掉、
# 两段直接拼接），规范 key 必须取这个值，否则显示名 probe 命中不了。
NAME_ALIASES = {"weixin": "wechat", "weixinshare": "wechat", "wechat": "wechat", "微信": "wechat",
                "夸克网盘": "alibabaquarkclouddrive", "quarkclouddrive": "alibabaquarkclouddrive"}

# 「附加产物归主」规则表，与 ExportProfiles.SatelliteHostRules 逐条一致（两边都要同步，
# main() 会程序化比对；条目顺序 / 特征顺序 / 关键词顺序都必须相同）。
# 每条 = (规则名, 附加产物的精确特征, 主程序家族关键词)：
#   Office 家族 → Microsoft 365 企业应用版（键含 o365proplusretail）：
#     Microsoft.Office.ActionsServer     → microsoft.office.actionsserver
#     OfficePushNotificationsUtility     → officepushnotification（复数 s 也能命中）
#     Local AI Manager for Microsoft 365 → aimgr（键 msix\aimgr_... 独有）
#   Visual Studio 家族 → VS 生成工具 2022（键含 37f690cd）/ VS Installer：
#     vs_CoreEditorFonts                 → vs_coreeditorfonts
# 附加产物特征绝不能用宽泛的 office / vs，否则主程序自己会被判成附加产物；
# 宿主侧也不放裸 office / vs，仅名字含宽词的无关包不能充当宿主（§19.2 拿不准就不排）。
SATELLITE_HOST_RULES = (
    ("Office 附加产物",
     ("microsoft.office.actionsserver", "officepushnotification", "aimgr"),
     ("o365proplusretail", "microsoft 365")),
    ("Visual Studio 附加产物",
     ("vs_coreeditorfonts",),
     ("visual studio", "37f690cd")),
)

REASON_ORDER = ["Dependency", "Builtin", "Driver", "Duplicate", "Satellite"]
REASON_TEXT = {"Dependency": "运行库", "Builtin": "系统自带", "Driver": "驱动",
               "Duplicate": "清单已含", "Satellite": "附属组件"}


def norm(text):
    return "".join(ch.lower() for ch in (text or "") if ch.isalnum())


def canonical(normalized):
    """别名归一（只认显式条目；汉字算字母，norm 后保留）。"""
    return NAME_ALIASES.get(normalized, normalized) if normalized else ""


def hit(name, hints):
    low = (name or "").lower()
    return next((w for w in hints if w in low), None)


def cs_satellite_rules():
    """从 C# 源码抽 SatelliteHostRules，与上面的 Python 表做程序化比对。

    注释里不用 ASCII 双引号，所以按字符串字面量抽取不会把注释混进来。
    解析失败 / 表不一致时 main() 直接退出，避免「两边规则悄悄漂移」。
    """
    text = open(CS_SOURCE, encoding="utf-8").read()
    block = re.search(r"SatelliteHostRules\s*=\s*\{(?P<body>.*?)\n\s*\};", text, re.S)
    if not block:
        return None
    rule_re = re.compile(
        r'new SatelliteHostRule\(\s*"([^"]+)"\s*,\s*new\[\]\s*\{(?P<sat>.*?)\}\s*,\s*'
        r'new\[\]\s*\{(?P<host>.*?)\}\s*\)', re.S)

    def literals(section):
        return tuple(re.findall(r'"([^"]+)"', section))

    return tuple((m.group(1), literals(m.group("sat")), literals(m.group("host")))
                 for m in rule_re.finditer(block.group("body")))


def is_builtin_family(key):
    k = (key or "").lower()
    return any(k.startswith(prefix) for prefix in BUILTIN_MSIX_PREFIXES)


class Known(object):
    def __init__(self, packages):
        self.strong, self.vendors = set(), set()
        for p in packages:
            name = canonical(norm(p.get("Name")))
            if len(name) >= 4:
                self.strong.add(name)
            pid = p.get("PackageIdentifier") or ""
            whole = canonical(norm(pid))
            if len(whole) >= 6:
                self.strong.add(whole)
            for i, seg in enumerate(re.split(r"[.\-_\s]+", pid)):
                s = canonical(norm(seg))
                if len(s) < 4 or s in GENERIC_SEGMENTS:
                    continue
                (self.vendors if i == 0 else self.strong).add(s)

    def matches(self, name):
        probe = canonical(norm(name))
        if len(probe) < 4:
            return None
        for k in self.strong:
            if len(k) < 4:
                continue
            if probe == k or (len(probe) >= 5 and k in probe) or (len(k) >= 5 and probe in k):
                return k
        if hit(name, SATELLITE_HINTS):
            for v in self.vendors:
                if len(v) >= 5 and v in probe:
                    return "服务类+" + v
        return None


def item_haystack(item):
    """附加产物判定的匹配面：显示名 + 包键（内部路径），与 C# PackageHaystack 对应。"""
    key = item.get("key") or item.get("PackageIdentifier") or ""
    return ((item.get("name") or "") + " " + key).lower()


def has_any_satellite_feature(hay):
    """是否命中任一条规则的附加产物特征（禁止附加产物互相当宿主）。"""
    return any(w in hay for _label, sats, _hosts in SATELLITE_HOST_RULES for w in sats)


def is_satellite_of_host(item, all_items):
    """精确特征命中 + 同批存在另一个命中家族关键词的包；宿主不在时保守保留。

    候选自身若命中任一附加产物特征就跳过，避免删掉真实主程序后几个孤立组件互相当宿主。
    """
    hay = item_haystack(item)
    if not hay:
        return False
    key = (item.get("key") or item.get("PackageIdentifier") or "").lower()
    for _label, sats, hosts in SATELLITE_HOST_RULES:
        if not any(w in hay for w in sats):
            continue
        for other in (all_items or []):
            if other is item:
                continue
            other_key = (other.get("key") or other.get("PackageIdentifier") or "").lower()
            if key and other_key == key:
                continue  # 同一个包（键相同）不算宿主
            other_hay = item_haystack(other)
            if has_any_satellite_feature(other_hay):
                continue  # 附加产物不能给另一个附加产物当宿主
            if any(w in other_hay for w in hosts):
                return True
    return False


def classify(item, known, all_items):
    name = item["name"]
    if item.get("dependency") or hit(name, RUNTIME_HINTS):
        return "Dependency"
    if is_builtin_family(item["key"]) or hit(name, BUILTIN_HINTS):
        return "Builtin"
    if hit(name, DRIVER_HINTS):
        return "Driver"
    if known and known.matches(name):
        return "Duplicate"
    # Duplicate 之后：已在清单里的附加产物仍报「清单已含」，不被新规则改写归类
    if is_satellite_of_host(item, all_items):
        return "Satellite"
    return None


def html_text(raw):
    return (raw or "").replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;") \
                     .replace('"', "&quot;").replace("'", "&#39;")


def arch_of(key):
    k = (key or "").lower()
    if "_x64__" in k or "\\x64\\" in k:
        return "x64"
    if "_x86__" in k or "\\x86\\" in k:
        return "x86"
    return None


def load_items():
    if os.path.exists(SNAP):
        return json.load(open(SNAP, encoding="utf-8"))
    text = open(HTML, encoding="utf-8", newline="").read()
    items = []
    for li in re.findall(r'<li class="item".*?</li>', text, re.S):
        name = html_unescape(re.search(r'class="nm">(.*?)</span>', li).group(1))
        key = html_unescape(re.search(r'data-key="(.*?)"', li).group(1))
        ver = re.search(r'class="ver">v(.*?)</span>', li)
        tag = re.search(r'class="tag[^"]*">(.*?)</span>', li)
        items.append({"name": name, "key": key,
                      "version": html_unescape(ver.group(1)) if ver else "",
                      "tag": tag.group(1) if tag else "",
                      "dependency": False})
    json.dump(items, open(SNAP, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    return items


def html_unescape(s):
    return (s.replace("&amp;", "&").replace("&lt;", "<").replace("&gt;", ">")
             .replace("&quot;", '"').replace("&#39;", "'"))


def render_section(items):
    if not items:
        return ""
    names = {}
    for it in items:
        names[it["name"]] = names.get(it["name"], 0) + 1
    dup = {n for n, c in names.items() if c > 1}

    out = ['<section>',
           '<h2>%s <em>%d</em></h2>' % (html_text("需要手动重装"), len(items)),
           '<p class="hint">%s</p>' % html_text(
               "标「无独立安装包」的，装的时候直接写进了系统，没有安装包可留 —— 到对应软件官网下最新版重装即可。"),
           "<ul>"]
    for it in items:
        name, key, ver, tag = it["name"], it["key"], it.get("version") or "", it.get("tag") or ""
        hay = (name + " " + ver).lower()
        span = '<span class="nm">%s</span>' % html_text(name)
        a = arch_of(key) if name in dup else None
        if a:
            span += '<span class="arch" title="同名的 %s 与其它架构是两个独立包，都要装">%s</span>' \
                    % (html_text(a), html_text(a))
        if ver:
            span += '<span class="ver">v%s</span>' % html_text(ver)
        if tag:
            span += '<span class="tag%s">%s</span>' % ("" if tag == "无独立安装包" else " warn", html_text(tag))

        note = None
        if tag == "商店应用":
            note = "到「Microsoft Store → 库」里重新获取"
        elif tag == "源不可用" and "." in key:
            note = "可按 ID 搜官方下载页：" + key

        href = "https://www.bing.com/search?q=" + quote(name + " 官网 下载", safe="")
        out.append('<li class="item" data-name="%s">' % html_text(hay))
        out.append('  <input type="checkbox" data-key="%s" aria-label="%s">' % (html_text(key), html_text(name)))
        out.append('  <div class="body">')
        out.append("    " + span + "")
        if note:
            out.append('    <p class="note">%s</p>' % html_text(note))
        out.append("  </div>")
        out.append('  <a class="go" target="_blank" rel="noopener noreferrer" href="%s">搜官网</a>' % html_text(href))
        out.append("</li>")
    out.append("</ul>")
    out.append("</section>")
    return "\r\n".join(out) + "\r\n"


def render_excluded(hidden):
    if not hidden:
        return ""
    counts = {r: sum(1 for h in hidden if h[1] == r) for r in REASON_ORDER}
    parts = ["%s %d" % (REASON_TEXT[r], counts[r]) for r in REASON_ORDER if counts[r]]
    out = ['<details class="excluded">',
           '<summary>已自动隐藏 %d 项（%s），点击展开</summary>' % (len(hidden), " · ".join(parts)),
           "<ul>"]
    for item, reason in hidden:
        out.append('<li><span class="ex-nm">%s</span><span class="tag">%s</span></li>'
                   % (html_text(item["name"]), REASON_TEXT[reason]))
    out.append("</ul>")
    out.append("</details>")
    return "\r\n".join(out)


def display_width(s):
    return sum(2 if unicodedata.east_asian_width(c) in "WF" else 1 for c in s)


def main():
    check_only = "--check" in sys.argv
    if cs_satellite_rules() != SATELLITE_HOST_RULES:
        raise SystemExit("C#/Python SatelliteHostRules 规则表不一致：请同步 "
                         "ExportProfiles.cs 与 rebuild_uninstallable_html.py")
    items = load_items()
    data = json.load(open(APPS, encoding="utf-8"))
    known = Known([p for s in data["Sources"] for p in (s.get("Packages") or [])])

    keep, hidden = [], []
    for it in items:
        reason = classify(it, known, items)
        (hidden if reason else keep).append((it, reason) if reason else it)

    keep.sort(key=lambda i: (i["name"].lower(), i["key"].lower()))
    hidden.sort(key=lambda h: (REASON_ORDER.index(h[1]), h[0]["name"].lower()))

    if check_only:
        print("保留 %d / 排除 %d（未写盘）" % (len(keep), len(hidden)))
        return 0

    body = open(TMPL, encoding="utf-8", newline="").read().replace("\r\n", "\n")
    sections = render_section(keep).replace("\r\n", "\n").replace("\n", "\r\n")
    excluded = render_excluded(hidden)
    out = body
    for key, val in [("{{TOTAL}}", str(len(keep))), ("{{STAMP}}", "2026-12-12 21:20"),
                     ("{{SECTIONS}}", sections.replace("\n", "\n")), ("{{EXCLUDED}}", excluded)]:
        out = out.replace(key, val)
    if "{{" in out:
        raise SystemExit("残留占位符: " + str(re.findall(r"\{\{\w+\}\}", out)))
    raw = out.replace("\r\n", "\n").replace("\n", "\r\n").encode("utf-8")
    open(HTML, "wb").write(raw)

    print("已写出 %s" % HTML)
    print("  %d B / %d 行 / 正文 %d 项 / 排除 %d 项（%s）"
          % (len(raw), raw.count(b"\r\n"), len(keep), len(hidden),
             " · ".join("%s %d" % (REASON_TEXT[r], sum(1 for h in hidden if h[1] == r))
                        for r in REASON_ORDER if any(h[1] == r for h in hidden))))
    print("  裸 LF: %d | BOM: %s | 最宽行: %d 列"
          % (raw.count(b"\n") - raw.count(b"\r\n"), raw[:3] == b"\xef\xbb\xbf",
             max(display_width(l) for l in raw.decode("utf-8").split("\r\n"))))
    return 0


if __name__ == "__main__":
    sys.exit(main())
