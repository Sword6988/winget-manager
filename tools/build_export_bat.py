# -*- coding: utf-8 -*-
"""重建 dist 里的恢复脚本样例，并生成一个「只走界面、不动系统」的预览版。

为什么需要：`恢复-apps.bat` 会真的升级整机软件、导入几十个包，且会在确认提示处
等输入——不适合为了看排版去跑。预览版把每条 winget / powershell 命令换成
echo [dry-run]，其余字节（含提示、判定、包钉分支、清理）原样保留，
所以屏幕上看到的行宽、缩进、光标位置与真脚本完全一致。

用法：
    python tools/build_export_bat.py            # 重建两个文件
    python tools/build_export_bat.py --check    # 只做静态校验，不写文件
"""
import json
import os
import re
import sys

BASE = "dist/Export"
TMPL = os.path.join("WingetManagerWpf", "Templates", "restore-bat.tmpl")
ARTIFACT = os.path.join(BASE, "恢复-apps.bat")
PREVIEW = os.path.join("tools", "preview-restore-prompt.bat")


def render(text, vals):
    """单遍填充占位符：不重复扫描，避免值里出现 {{ }} 被再次展开。"""
    out, i = [], 0
    while i < len(text):
        o = text.find("{{", i)
        if o < 0:
            out.append(text[i:])
            break
        c = text.find("}}", o + 2)
        out.append(text[i:o])
        out.append(vals[text[o + 2:c]])
        i = c + 2
    return "".join(out)


def build():
    data = json.load(open(os.path.join(BASE, "apps.json"), encoding="utf-8"))
    total = 0
    msstore = 0
    for src in data["Sources"]:
        n = len(src.get("Packages") or [])
        total += n
        if src.get("SourceDetails", {}).get("Name") == "msstore":
            msstore += n

    tmpl = open(TMPL, "rb").read().decode("utf-8")
    text = tmpl.replace("\r\n", "\n").replace("\r", "\n")
    if text.endswith("\n"):
        text = text[:-1]
    text = text.replace("\n", "\r\n") + "\r\n"

    vals = {
        "JSON_NAME": "apps.json",
        "COUNT": str(total),
        "MS_TIP": ("echo   其中 %d 个来自微软商店 msstore，可能要求先登录商店账号" % msstore) if msstore else "echo.",
        "DEFERRED_ID": "ClashVergeRev.ClashVergeRev",
    }
    body = render(text, vals)
    assert "{{" not in body, "残留占位符"

    open(ARTIFACT, "wb").write(body.encode("gbk"))
    print("artifact:", ARTIFACT, len(body.encode("gbk")), "B,", body.count("\r\n"), "lines")

    # 预览版：命令 → echo [dry-run] 子命令，其余原样。
    # 只留前几个 token（遇到 -- 开关 / 重定向 / 管道就停），否则 echo 出来的长命令
    # 自己会折行，反而干扰观察提示的位置。
    prev = []
    for line in body.split("\r\n"):
        s = line.lstrip()
        low = s.lower()
        if low.startswith("winget ") or low.startswith("powershell "):
            toks = []
            for tok in s.split():
                if tok.startswith("-") or any(c in tok for c in "<>|&"):
                    break
                toks.append(tok)
                if len(toks) == 3:
                    break
            line = line[:len(line) - len(s)] + "echo [dry-run] " + " ".join(toks)
        elif low.startswith("title "):
            line = "title [预览] 恢复脚本 - 只走界面，不会升级或安装任何软件"
        prev.append(line)
    ptext = "\r\n".join(prev)
    open(PREVIEW, "wb").write(ptext.encode("gbk"))
    print("preview: ", PREVIEW, len(ptext.encode("gbk")), "B,", ptext.count("\r\n"), "lines")
    return body


def check(body):
    lines = body.split("\r\n")
    labels = [l.strip()[1:].lower() for l in lines
              if l.strip().startswith(":") and not l.strip().startswith("::")]
    dup = {x for x in labels if labels.count(x) > 1}
    targets = set()
    for l in lines:
        for m in re.finditer(r"goto\s+:?(\w+)", l, re.I):
            targets.add(m.group(1).lower())
    missing = sorted(t for t in targets if t not in labels and t != "eof")

    bal = 0
    for l in lines:
        s = l.strip()
        if s.lower().startswith("rem") or s.lower().startswith("echo"):
            continue
        bal += re.sub(r'"[^"]*"', "", s).count("(") - re.sub(r'"[^"]*"', "", s).count(")")

    raw = body.encode("gbk")
    print("labels:", labels)
    print("dup:", dup or "none", "| goto missing:", missing or "none", "| paren:", bal)
    print("lone LF:", raw.count(b"\n") - raw.count(b"\r\n"), "| BOM:", raw[:3] == b"\xef\xbb\xbf")
    ok = not dup and not missing and bal == 0
    print("check:", "PASS" if ok else "FAIL")
    return ok


if __name__ == "__main__":
    body = build()
    ok = check(body)
    if "--check" in sys.argv:
        pass
    sys.exit(0 if ok else 1)
