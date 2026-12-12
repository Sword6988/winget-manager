# QA-REPORT 原始数据（由 tools/qa_verify.py 生成，请勿手工编辑）

- 被测工程: .
- 文件数: .xaml=14, .cs=62
- 问题统计: BLOCKER=0, MAJOR=0, MINOR=2

| severity | code | file:line | message |
| --- | --- | --- | --- |
| MINOR | XAML-DUPNAME | Theme/Styles.xaml:0 | x:Name="Bd" 在同文件出现 13 次（均在 ControlTemplate 内，独立 namescope 不冲突） |
| MINOR | XAML-DUPNAME | Theme/Styles.xaml:0 | x:Name="PART_Track" 在同文件出现 2 次（均在 ControlTemplate 内，独立 namescope 不冲突） |

## 文案一致性抽查（18 条，PASS 的不列）

- [PASS] '该分组下暂无可重装的软件'  ← 原版 qt_app.py:1503
- [PASS] '可尝试搜索软件名或包 ID，多个词用空格分隔'  ← 原版 qt_app.py:1501
- [PASS] '正在扫描已安装软件…'  ← 原版 qt_app.py:329
- [PASS] '搜索名称或包 ID（空格分隔多个词）'  ← 原版 qt_app.py:361
- [PASS] '扫描进行中，请点「取消扫描」中断'  ← 原版 qt_app.py:288
- [PASS] '已取消扫描，后台 winget 进程会在数秒内退出，本次结果不再采用。'  ← 原版 qt_app.py:1058
- [PASS] '已恢复上次的分组筛选「'  ← 原版 qt_app.py:1098
- [PASS] '（没有这类软件，全部都能自动重装）'  ← 原版 services/profiles.py:165
- [PASS] 'chcp 936 >nul'  ← 原版 services/profiles.py:103
- [PASS] 'title 恢复软件清单'  ← 原版 services/profiles.py:104
- [PASS] 'cd /d "%~dp0"'  ← 原版 services/profiles.py:105
- [PASS] 'echo   Winget 软件管家 · 恢复脚本'  ← 原版 services/profiles.py:126
- [PASS] 'echo   源里已下架的包会被自动跳过，不影响其余安装。'  ← 原版 services/profiles.py:132
- [PASS] 'echo [x] 未找到 winget，请先安装「应用安装程序 / App Installer」。'  ← 原版 services/profiles.py:110
- [PASS] '恢复脚本不会处理它们'  ← 原版 ExportProfiles.cs（改版后）:0
- [PASS] 'required to run'  ← 原版 services/metadata.py:27
- [PASS] '个来自微软商店 msstore'  ← 原版 services/profiles.py:99
- [PASS] ' · 勾选后可导出重装配置'  ← 原版 qt_app.py:1599
