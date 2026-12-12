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

# ── 与 C# 保持一致的规则表 ────────────────────────────────────────────────
RUNTIME_HINTS = ["redistributable", "vcredist", "runtime", "framework package", ".net native",
                 "handwriting", "directx", "运行库", "visual c++"]
BUILTIN_HINTS = ["microsoft edge", "game bar", "windows package manager", "winget source",
                 "windows 计算器", "windows 记事本", "windows 照片", "windows 画图",
                 "截图工具", "snipping tool", "screensketch"]
DRIVER_HINTS = ["driver", "驱动", "realtek", "nvidia", "radeon", "amd software", "amd install manager",
                "amd chipset", "management engine", "chipset", "audio control",
                "graphics command center", "graphics driver"]
SATELLITE_HINTS = ["service", "服务", "helper", "辅助", "update", "更新", "maintenance"]
GENERIC_SEGMENTS = {"universal", "stable", "exe", "cli", "app", "beta", "community",
                    "desktop", "client", "plus", "preview", "nightly"}

REASON_ORDER = ["Dependency", "Builtin", "Driver", "Duplicate"]
REASON_TEXT = {"Dependency": "运行库", "Builtin": "系统自带", "Driver": "驱动", "Duplicate": "清单已含"}


def norm(text):
    return "".join(ch.lower() for ch in (text or "") if ch.isalnum())


def hit(name, hints):
    low = (name or "").lower()
    return next((w for w in hints if w in low), None)


def is_builtin_family(key):
    k = (key or "").lower()
    return k.startswith("msix\\microsoft.windows") or k.startswith("msix\\microsoft.winget.") \
        or k.startswith("msix\\microsoft.screensketch")


class Known(object):
    def __init__(self, packages):
        self.strong, self.vendors = set(), set()
        for p in packages:
            name = norm(p.get("Name"))
            if len(name) >= 4:
                self.strong.add(name)
            pid = p.get("PackageIdentifier") or ""
            whole = norm(pid)
            if len(whole) >= 6:
                self.strong.add(whole)
            for i, seg in enumerate(re.split(r"[.\-_\s]+", pid)):
                s = norm(seg)
                if len(s) < 4 or s in GENERIC_SEGMENTS:
                    continue
                (self.vendors if i == 0 else self.strong).add(s)

    def matches(self, name):
        probe = norm(name)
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


def classify(item, known):
    name = item["name"]
    if item.get("dependency") or hit(name, RUNTIME_HINTS):
        return "Dependency"
    if is_builtin_family(item["key"]) or hit(name, BUILTIN_HINTS):
        return "Builtin"
    if hit(name, DRIVER_HINTS):
        return "Driver"
    if known and known.matches(name):
        return "Duplicate"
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
    items = load_items()
    data = json.load(open(APPS, encoding="utf-8"))
    known = Known([p for s in data["Sources"] for p in (s.get("Packages") or [])])

    keep, hidden = [], []
    for it in items:
        reason = classify(it, known)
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
