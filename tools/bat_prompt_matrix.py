# -*- coding: utf-8 -*-
"""恢复脚本 set /p 的输入容忍度矩阵。

为什么单独一个工具：cmd 的判定是「剥引号 → 去空格 → 比首字符」，这条链路没法用 C#
断言覆盖（要在真 cmd 里喂输入才算数，而 CI/沙箱里 cmd 常被策略拦）。这里按 batch
语义把同一条链路复刻一遍，至少保证「改模板时不会把宽容度改回去」。

它同时是防漂移的：先要求模板里那三行清洗/判断**都在**，缺一行直接 FAIL——
否则改了模板、脚本还按老语义模拟，就会假绿。

用法：
    python tools/bat_prompt_matrix.py
"""
import os
import re
import sys

TMPL = os.path.join("WingetManagerWpf", "Templates", "restore-bat.tmpl")

# 输入 → 期望是否升级。空格一律用 \x20 显式写出，避免编辑器把行尾空格吃掉。
CASES = [
    ("Y", True),
    ("y", True),
    ("Y\x20", True),
    ("\x20Y", True),
    ("Yes", True),
    ("yes", True),
    ("ye", True),
    ('"Y"', True),
    ("Y\x20e\x20s", True),
    ("", False),
    ("\x20", False),
    ('"', False),
    ("N", False),
    ("n", False),
    ("no", False),
    ("是", False),
    ("随便", False),
]


def main():
    text = open(TMPL, encoding="utf-8").read().replace("\r\n", "\n")
    need = [
        ('set "WP_CONFIRM=%WP_CONFIRM:"=%"', "剥引号"),
        ('set "WP_CONFIRM=%WP_CONFIRM: =%"', "去空格"),
        ('if /i "%WP_CONFIRM:~0,1%"=="Y"', "比首字符"),
    ]
    print("模板中的判定链路：")
    missing = []
    for frag, name in need:
        ok = frag in text
        print("  %s  %s" % ("OK  " if ok else "FAIL", name))
        if not ok:
            missing.append(name)

    prompt = re.search(r'set /p "WP_CONFIRM=([^"]*)"', text)
    if not prompt:
        print("  FAIL  找不到 set /p 提示行")
        return 1
    width = sum(2 if ord(c) > 0x2000 else 1 for c in prompt.group(1))
    print("  OK    提示行 %d 列：%r" % (width, prompt.group(1)))

    print("\n按 batch 语义模拟（同一套三步）：")
    bad = []
    for raw, want in CASES:
        v = raw.replace('"', "").replace(" ", "")
        got = bool(v) and v[0].upper() == "Y"
        flag = "OK  " if got == want else "FAIL"
        print("  %s  输入 %-10r → %s" % (flag, raw, "升级" if got else "跳过"))
        if got != want:
            bad.append(raw)

    print("\n链路缺失 %d 项，判定不一致 %d 项" % (len(missing), len(bad)))
    print("结果:", "PASS" if not missing and not bad and width <= 80 else "FAIL")
    return 0 if not missing and not bad and width <= 80 else 1


if __name__ == "__main__":
    sys.exit(main())
