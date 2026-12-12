# -*- coding: utf-8 -*-
"""C# 源码语法级扫描（**不是编译器**，逐 token 的静态检查）。

用途：当环境不允许调用 csc/MSBuild（安全策略把编译器判成 LOLBin 是常见情况）时，
给「改完还没编译」的代码做一道便宜的兜底。能抓的是「写错了」这类硬伤，
抓不到类型系统里的问题（重载决议、泛型约束、隐式转换、可空性……）。

用法：
    python tools/cs_syntax_scan.py
        —— 只扫 tests/SelfTest/Program.cs。检查项 [4]/[8] 依赖该文件的结构
           （RunCase 注册表、恢复脚本审计用例），换别的文件没有意义。
           要扫主工程请直接走编译器，别拿这个当替代。

检查项：
  [1] 括号/方括号/花括号平衡（跳过注释、普通字符串、逐字字符串、字符字面量）
  [2] 语句终止符可疑行（漏分号 / 悬空表达式；多行初始化器与跨行调用已排除）
  [3] 方法签名重复（CS0111：同名同参）
  [4] RunCase 注册 ↔ 方法定义 一一对应（缺失即 CS0103）
  [5] True( 2 参 / Equal( 3 参 的实际参数个数
  [6] using 覆盖与重复
  [7] 块作用域感知的变量重声明（同块 CS0128 / 遮蔽外层 CS0136）
  [8] 指定文件时对「恢复脚本审计」那几处做定点复核
  [9] 预处理指令配对（#region/#if）
  [10] 非 void 方法必须有 return

退出码：0 = 无硬错误；1 = 有。
"""
import re
import sys
from collections import defaultdict

PATH = "tests/SelfTest/Program.cs"
src = open(PATH, encoding="utf-8").read()

# ══════════ 词法：抹掉注释与字面量内容，保留引号与换行 ══════════
out = list(src)
i, n = 0, len(src)
interp, unterminated = 0, []


def blank(a, b):
    for k in range(a, b):
        if out[k] != "\n":
            out[k] = " "


while i < n:
    c = src[i]
    if c == "/" and i + 1 < n and src[i + 1] == "/":
        j = i
        while j < n and src[j] != "\n":
            j += 1
        blank(i, j)
        i = j
        continue
    if c == "/" and i + 1 < n and src[i + 1] == "*":
        j = src.find("*/", i + 2)
        if j < 0:
            unterminated.append((src.count("\n", 0, i) + 1, "块注释 /* 未闭合"))
            j = n
        else:
            j += 2
        blank(i, j)
        i = j
        continue
    if c == "$" and i + 1 < n and src[i + 1] == '"':
        interp += 1
        i += 2
        while i < n and src[i] != '"':
            if src[i] == "\\":
                i += 1
            i += 1
        i += 1
        continue
    if c == "@" and i + 1 < n and src[i + 1] == '"':
        start = i
        i += 2
        closed = False
        while i < n:
            if src[i] == '"':
                if i + 1 < n and src[i + 1] == '"':
                    i += 2
                    continue
                i += 1
                closed = True
                break
            i += 1
        if not closed:
            unterminated.append((src.count("\n", 0, start) + 1, '逐字字符串 @" 未闭合'))
        blank(start + 1, i - 1)
        continue
    if c == '"':
        start = i
        i += 1
        closed = False
        while i < n and src[i] != '"':
            if src[i] == "\\":
                i += 1
            if i < n and src[i] == "\n":
                unterminated.append((src.count("\n", 0, start) + 1, "普通字符串跨行未闭合"))
                break
            i += 1
        else:
            closed = i < n
        if i < n and src[i] == '"':
            closed = True
        if not closed:
            unterminated.append((src.count("\n", 0, start) + 1, "普通字符串未闭合"))
        blank(start + 1, i)
        i += 1
        continue
    if c == "'":
        start = i
        i += 1
        if i < n and src[i] == "\\":
            i += 2
        else:
            i += 1
        if i < n and src[i] == "'":
            i += 1
        else:
            unterminated.append((src.count("\n", 0, start) + 1, "字符字面量未闭合"))
        blank(start + 1, i - 1)
        continue
    i += 1

code = "".join(out)
lines = code.split("\n")
print("文件: %s  %d 行  内插字符串 %d 处" % (PATH, len(lines), interp))


def ln(off):
    return code.count("\n", 0, off) + 1


# ══════════ [1] 括号平衡 ══════════
stack, pairs, errs = [], {")": "(", "]": "[", "}": "{"}, []
for idx, ch in enumerate(code):
    if ch in "([{":
        stack.append((ch, idx))
    elif ch in ")]}":
        if not stack:
            errs.append((ln(idx), "多余的 " + ch))
        else:
            o, oi = stack.pop()
            if o != pairs[ch]:
                errs.append((ln(idx), "%s 与第 %d 行的 %s 不配对" % (ch, ln(oi), o)))
for o, oi in stack:
    errs.append((ln(oi), "%s 未闭合" % o))
print("\n[1] 括号/字面量：%d 个问题" % (len(errs) + len(unterminated)))
for l, m in unterminated + errs:
    print("    X 第 %d 行  %s" % (l, m))

# ══════════ [2] 语句终止符可疑行 ══════════
susp = []
for li, raw in enumerate(lines, 1):
    s = raw.strip()
    if not s or s.startswith("//"):
        continue
    if s.endswith((";", "{", "}", ",", ":", "(", "+", "-", "&&", "||", "=", "=>", ">")):
        continue
    nxt = lines[li].strip() if li < len(lines) else ""
    if nxt.startswith(("{", "}", ")", "?", ":", "&&", "||", "+", ".", "=>", "Is", "Reinstallable", "IdKind")):
        continue
    if s.startswith(("if", "while", "for", "foreach", "switch", "using", "lock", "catch", "fixed")) and s.endswith(")"):
        continue
    if s.endswith(")") and nxt.startswith("{"):
        continue
    if re.match(r"^(public|private|protected|internal|static|readonly|sealed|abstract)\b", s):
        continue
    if re.match(r"^[)\]}]", s) or s.startswith(("\"", ",", ")")):
        continue
    susp.append((li, s))
print("\n[2] 语句终止符可疑行：%d（需人工判读，多为多行对象初始化器）" % len(susp))
for li, s in susp:
    print("    ? 第 %d 行  %s" % (li, s[:80]))

# ══════════ [3] 方法签名重复 ══════════
sig_re = re.compile(r"\b(?:public|private|protected|internal)?\s*static\s+"
                    r"(?:readonly\s+)?(?P<ret>[\w<>\[\],\.\?]+)\s+(?P<name>\w+)\s*\(")
sigs = defaultdict(list)
methods = []
for m in sig_re.finditer(code):
    depth, j = 0, m.end() - 1
    while j < len(code):
        if code[j] == "(":
            depth += 1
        elif code[j] == ")":
            depth -= 1
            if depth == 0:
                break
        j += 1
    params = code[m.end():j]
    kinds, depth, cur = [], 0, ""
    for ch in params + ",":
        if ch in "<([":
            depth += 1
        elif ch in ">)]":
            depth -= 1
        if ch == "," and depth == 0:
            p = cur.strip()
            if p:
                parts = p.split()
                kinds.append(" ".join(parts[:-1]) if len(parts) > 1 else p)
            cur = ""
        else:
            cur += ch
    sigs[(m.group("name"), tuple(kinds))].append(ln(m.start()))
    methods.append((m.group("name"), m.group("ret"), m.end(), j))
dups = {k: v for k, v in sigs.items() if len(v) > 1}
print("\n[3] 方法签名重复（CS0111）：%d" % len(dups))
for (name, kinds), where in dups.items():
    print("    X %s(%s) 第 %s 行" % (name, ", ".join(kinds), where))

# ══════════ [4] RunCase 注册 ↔ 定义 ══════════
registered = re.findall(r"RunCase\(\s*\"(?:[^\"\\]|\\.)*\"\s*,\s*(\w+)\s*\)", src)
defined = set(re.findall(r"private static void (Case\w+)\(", code))
missing = [r for r in registered if r not in defined]
orphan = sorted(defined - set(registered))
dupreg = sorted({r for r in registered if registered.count(r) > 1})
print("\n[4] RunCase：注册 %d，定义 %d" % (len(registered), len(defined)))
print("    CS0103 缺失定义：%s" % (missing or "无"))
print("    孤儿用例（定义未注册）：%s" % (orphan or "无"))
print("    重复注册：%s" % (dupreg or "无"))

# ══════════ [5] 断言参数个数 ══════════
def arg_count(text, pos):
    depth, j, cnt = 0, pos, 1
    while j < len(text):
        if text[j] in "([{":
            depth += 1
        elif text[j] in ")]}":
            depth -= 1
            if depth == 0:
                return cnt
        elif text[j] == "," and depth == 1:
            cnt += 1
        j += 1
    return -1


bad = []
for m in re.finditer(r"\b(True|Equal)\s*\(", code):
    got, want = arg_count(code, m.end() - 1), (2 if m.group(1) == "True" else 3)
    if got != want:
        bad.append((ln(m.start()), m.group(1), got, want))
print("\n[5] 断言参数个数：%d 处不符" % len(bad))
for li, fn, got, want in bad:
    print("    X 第 %d 行 %s 收到 %d 个，应为 %d" % (li, fn, got, want))

# ══════════ [6] using ══════════
m = re.search(r"((?:^using [\w\.]+;\s*?\n)+)", src, re.M)
usings = re.findall(r"using ([\w\.]+);", m.group(1)) if m else []
dup_using = sorted({u for u in usings if usings.count(u) > 1})
need = {"Encoding": "System.Text", "StringBuilder": "System.Text", "StringComparison": "System",
        "List<": "System.Collections.Generic", "Dictionary<": "System.Collections.Generic",
        "Assembly": "System.Reflection"}
miss_using = [(t, ns) for t, ns in need.items() if t in code and ns not in usings]
print("\n[6] using %d 条，重复 %s，缺失 %s" % (len(usings), dup_using or "无", miss_using or "无"))

# ══════════ [7] 块作用域感知的变量重声明 ══════════
DECL = re.compile(r"\b(?:int|string|bool|double|long|float|char|byte\[\]|var|"
                  r"List<[^;=]+?>|Dictionary<[^;=]+?>|[A-Z]\w*(?:<[^;=]+?>)?)\s+(\w+)\s*=")
shadow, same_block = [], []
for name, ret, pstart, pend in methods:
    b = code.find("{", pend)
    depth, k = 0, b
    while k < len(code):
        if code[k] == "{":
            depth += 1
        elif code[k] == "}":
            depth -= 1
            if depth == 0:
                break
        k += 1
    body = code[b:k]
    # for (int i = ...) 的声明属于 for 自己的隐式作用域，不是外层块（C# 允许两个循环各用 i）
    for_spans = []
    for fm in re.finditer(r"\bfor\s*\(", body):
        j, depth = fm.end() - 1, 0
        while j < len(body):
            if body[j] == "(":
                depth += 1
            elif body[j] == ")":
                depth -= 1
                if depth == 0:
                    break
            j += 1
        for_spans.append((fm.end() - 1, j))

    def in_for(pos):
        return any(s <= pos <= e for s, e in for_spans)

    matches = [(m.start(), m.group(1)) for m in DECL.finditer(body) if not in_for(m.start())]
    blocks = {0: set()}
    block_stack = [0]
    next_id, mi = 1, 0
    for pos, ch in enumerate(body):
        while mi < len(matches) and matches[mi][0] == pos:
            var = matches[mi][1]
            cur = block_stack[-1]
            if var in blocks[cur]:
                same_block.append((name, var, ln(b + pos), "同块重复（CS0128）"))
            else:
                for blk in block_stack[:-1]:
                    if var in blocks[blk]:
                        shadow.append((name, var, ln(b + pos), "遮蔽外层（CS0136）"))
                        break
            blocks[cur].add(var)
            mi += 1
        if ch == "{":
            blocks[next_id] = set()
            block_stack.append(next_id)
            next_id += 1
        elif ch == "}":
            if len(block_stack) > 1:
                blocks.pop(block_stack.pop(), None)
print("\n[7] 变量重声明：同块 %d，遮蔽外层 %d" % (len(same_block), len(shadow)))
for rec in same_block + shadow:
    print("    %s %s 里 %s 第 %d 行  %s" % ("X" if rec in same_block else "!", rec[0], rec[1], rec[2], rec[3]))

# ══════════ [8] T64 定点复核（切准方法体） ══════════
t64_start = src.index("private static void CaseRestoreBatEnvHygiene()")
t64_end = src.index("/// <summary>", t64_start)
t64 = code[t64_start:t64_end]
helper_start = src.index("private static int CommandLineIndex")
helper_end = src.index("private static int CountOccurrences")
helpers = code[helper_start:helper_end]
print("\n[8] 定点复核：")
for label, ok in [
    ("CommandLineIndex(string,string) → int", "private static int CommandLineIndex(string text, string commandPrefix)" in helpers),
    ("LineAt(string,int) → string", "private static string LineAt(string text, int offset)" in helpers),
    ("helpers 括号平衡", helpers.count("{") == helpers.count("}") and helpers.count("(") == helpers.count(")")),
    ("helpers 无 var", "var " not in helpers),
    ("T64 方法体括号平衡", t64.count("{") == t64.count("}") and t64.count("(") == t64.count(")")),
    ("T64 以 } 收尾", t64.rstrip().endswith("}")),
    ("T64 每条断言都以分号结束（; 数 ≥ 断言数）", t64.count(";") >= t64.count("True(") + t64.count("Equal(")),
]:
    print("    %s %s" % ("OK " if ok else "X  ", label))
print("    T64 内 True=%d Equal=%d" % (t64.count("True("), t64.count("Equal(")))

# ══════════ [9] 预处理指令配对 ══════════
region = len(re.findall(r"^\s*#region\b", src, re.M))
endregion = len(re.findall(r"^\s*#endregion\b", src, re.M))
ifdef = len(re.findall(r"^\s*#if\b", src, re.M))
endif = len(re.findall(r"^\s*#endif\b", src, re.M))
print("\n[9] 预处理：#region %d / #endregion %d，#if %d / #endif %d → %s"
      % (region, endregion, ifdef, endif, "配平" if region == endregion and ifdef == endif else "不配平"))

# ══════════ [10] 非 void 方法必须有 return ══════════
noret = []
for name, ret, pstart, pend in methods:
    if ret.strip() in ("void",):
        continue
    b = code.find("{", pend)
    depth, k = 0, b
    while k < len(code):
        if code[k] == "{":
            depth += 1
        elif code[k] == "}":
            depth -= 1
            if depth == 0:
                break
        k += 1
    if "return" not in code[b:k]:
        noret.append((name, ln(pstart)))
print("\n[10] 非 void 但无 return：%s" % (noret or "无"))

total = len(errs) + len(unterminated) + len(dups) + len(missing) + len(bad) + len(miss_using) + len(noret)
print("\n硬错误合计：%d" % total)
sys.exit(0 if total == 0 else 1)
