@echo off
rem 显式 setlocal：不继承父 cmd 的状态；关掉延迟展开，路径里的 ! 才不会被当成变量吞掉。
setlocal EnableExtensions DisableDelayedExpansion
rem 本脚本以 GBK 导出，控制台必须按 936 解释，否则中文全是乱码。
rem 极少数精简/非中文系统没有 936 代码页：chcp 失败只影响显示，故静默，不中断执行。
rem 先记下进入时的代码页，退出前还原——在已有 cmd 窗口里运行本脚本时，别把那个窗口也改掉。
set "WP_OLDCP="
for /f "tokens=2 delims=:" %%A in ('chcp 2^>nul') do set "WP_OLDCP=%%A"
set "WP_OLDCP=%WP_OLDCP: =%"
chcp 936 >nul 2>&1
if errorlevel 1 echo   [i] 本机没有 936 代码页，中文可能显示为乱码，不影响执行逻辑。
title [预览] 恢复脚本 - 只走界面，不会升级或安装任何软件
cd /d "%~dp0"

where winget >nul 2>nul
if errorlevel 1 (
  echo.
  echo [x] 未找到 winget，请先安装「应用安装程序 / App Installer」。
  echo     打开 Microsoft Store 搜索 App Installer 即可安装。
  echo.
  pause
  if defined WP_OLDCP chcp %WP_OLDCP% >nul 2>&1
  exit /b 1
)

rem 管理员探测取两个信号的并集，避免误判：
rem net session 依赖 Server 服务，服务被停掉时管理员也会失败；fltmc 走筛选器管理器，不依赖服务。
rem 任一探测成功即视为管理员，两个都失败才提示——不把管理员误判成普通用户去喊「请以管理员身份运行」。
set "WP_IS_ADMIN="
fltmc >nul 2>&1
if not errorlevel 1 set "WP_IS_ADMIN=1"
if defined WP_IS_ADMIN goto :admin_ok
net session >nul 2>&1
if not errorlevel 1 set "WP_IS_ADMIN=1"
:admin_ok
if defined WP_IS_ADMIN goto :admin_done
echo.
echo [!] 当前不是管理员权限。部分机器级安装包会失败，
echo     建议右键本文件 - 以管理员身份运行。继续执行请按任意键。
pause >nul
:admin_done

echo.
echo   Winget 软件管家 · 恢复脚本
echo   ----------------------------------------
echo   清单: "apps.json"（46 个软件包）
echo   其中 2 个来自微软商店 msstore，可能要求先登录商店账号
echo.
echo   脚本会先做环境准备，再执行 winget import，请保持网络畅通。
echo   环境准备：升级已装软件 / 安装 Windows App Runtime /
echo   更新 winget 预览版。
echo   源里已下架的包会被自动跳过，不影响其余安装。
echo   升级阶段会跳过 ClashVergeRev.ClashVergeRev：
echo   它一升级就可能中断代理，后面的导入会全部失败。
echo.
echo   [!] 「升级已装软件」升的是整机所有有更新的软件，不限于本清单：
echo       可能耗时数十分钟、可能要求重启，也会改掉你当前在用的软件版本。
echo       只想要清单里的软件，下一步提示时直接回车跳过即可。
echo.
echo   若中途 Ctrl+C 或断电中断，请手动补一次清理，
echo   否则该包会被永久钉住、以后升不了：
echo     winget pin remove --id ClashVergeRev.ClashVergeRev --exact
echo.
pause

echo   === 环境准备 [1/3] 升级本机所有已安装软件 ===
rem ---------------------------------------------------------------------------
rem 排除单个包：winget upgrade 没有 --exclude（v1.30 仍没有），
rem 唯一原生手段是「阻断性包钉」—— blocking pin 的包不会进入 --all 的升级候选。
rem 先探测该包是否已有包钉：有就不动（可能是你自己钉的，脚本无权替你撤销）。
rem 脚本只在本次运行期间借用这个 pin，跑完立即移除，不留长期状态。
rem ---------------------------------------------------------------------------
rem 先探 pin 能力：winget pin 是 1.6 才有的子命令。更旧的版本上「临时钉住」根本不存在，
rem 这时必须整步跳过——硬升会把 ClashVergeRev.ClashVergeRev 一起升掉，代理一断，后面导入全崩，
rem 正好是本脚本最想避免的失败模式。宁可不升级，也不能把代理搞断。
echo [dry-run] winget pin list
if not errorlevel 1 goto :pin_ok
echo   [!] 当前 winget 不支持 pin（需 1.6+），已跳过「升级全部软件」这一步。
echo       原因：无法临时钉住 ClashVergeRev.ClashVergeRev，
echo       它升级后可能中断代理，导致后面导入全部失败。
echo       如需升级软件，请先更新 App Installer（应用安装程序）再重跑本脚本。
goto :after_upgrade

:pin_ok
rem 先问、后钉：确认放在 pin add 之前——若用户在提示处 Ctrl+C 或直接关窗口，
rem 机器上不会留下「钉了没清」的阻断性包钉。那种残留最难自查，还会让该包以后永远升不了。
rem 输入清洗三步：剥引号 → 去空格 → 比首字符。Y / y / yes / Y+空格 都算同意；
rem 直接回车（空值）与任何非 Y 输入统一按跳过处理。展开一律留在引号内，
rem 所以输入里万一有特殊字符，也不会被当成命令分隔符。
set "WP_CONFIRM="
set /p "WP_CONFIRM=  确认升级整机所有软件？[Y=升级 / 直接回车=跳过] "
set "WP_CONFIRM=%WP_CONFIRM:"=%"
set "WP_CONFIRM=%WP_CONFIRM: =%"
if /i "%WP_CONFIRM:~0,1%"=="Y" goto :pin_do
echo   [i] 已跳过「升级全部软件」，直接进入下一步。
goto :skip_upgrade

:pin_do
rem 已有包钉（可能是你自己钉的）→ 不动它，升级时它天然被 --all 跳过
set "WP_TEMP_PIN="
echo [dry-run] winget pin list
if not errorlevel 1 goto :do_upgrade
rem 没有包钉 → 临时钉一个。钉失败绝不能硬升：那正是「代理被升断」的现场
set "WP_TEMP_PIN=1"
echo [dry-run] winget pin add
if not errorlevel 1 goto :do_upgrade
set "WP_TEMP_PIN="
echo   [!] 临时包钉失败，已跳过「升级全部软件」这一步。
echo       原因：没能钉住 ClashVergeRev.ClashVergeRev，硬升可能中断代理，
echo       导致后面导入全部失败。
echo       可先手动执行：
echo         winget pin add --id ClashVergeRev.ClashVergeRev --exact --blocking
echo       再重跑本脚本。
goto :skip_upgrade

:do_upgrade
echo [dry-run] winget upgrade

:skip_upgrade
rem 三条路径都汇到这里：升级完 / 用户跳过 / 钉不住而跳过；临时包钉一律撤销，不留长期状态
if defined WP_TEMP_PIN (
  echo [dry-run] winget pin remove
  set "WP_TEMP_PIN="
)

:after_upgrade
echo.
echo   === 环境准备 [2/3] 安装 Windows App Runtime 1.8 ===
rem 干净机器上源协议还没接受过，缺 --accept-*-agreements 会停在交互提示上（非交互环境直接失败）。
echo [dry-run] winget install
rem 已安装 / 网络受限 / 源协议被拒都返回非 0：只提示，不中断，否则会把后面本该成功的导入也一起掐掉。
if errorlevel 1 echo   [i] Windows App Runtime 1.8 未安装成功（可能已装好或网络受限），可忽略，不影响后续导入。
echo.
echo   === 环境准备 [3/3] 更新 winget 预览版（Add-AppxPackage） ===
rem Add-AppxPackage 的 -Path 接受 http/https URI（部署栈自行下载并校验签名），
rem 所以这里不需要先落盘。它失败不算致命：网络被拦、或本机已是同版本/更新版本，
rem 都会返回非 0——只提示，不中断，否则会把后面本该成功的导入也一起掐掉。
rem -Command 传入的字符串不受执行策略约束（ExecutionPolicy 只管 .ps1 文件），
rem 所以不需要 -ExecutionPolicy Bypass——那个组合是杀软的高危特征，白加只会抬高误报率。
rem -NonInteractive：万一哪天真弹出交互提示，立即失败返回，不会把这个窗口挂死。
echo [dry-run] powershell
if errorlevel 1 echo   [i] winget 预览版未更新（网络被拦 / 已是同版本或更新版本），可忽略，不影响后续导入。
echo.
echo   环境准备完成，开始导入清单（ClashVergeRev.ClashVergeRev 排在最后导入）。

echo [dry-run] winget import
if errorlevel 1 (
  echo.
  echo   ----------------------------------------
  echo   [x] 导入未全部成功（详见上方 winget 输出）。
  echo       常见原因：网络不通 / 源同步失败 / 未登录商店账号 / 包已下架。
  echo       已装好的软件不受影响；环境修好后可重跑本脚本，已装的会自动跳过。
  echo.
  pause
  if defined WP_OLDCP chcp %WP_OLDCP% >nul 2>&1
  exit /b 1
)

echo.
echo   ----------------------------------------
echo   执行结束。按任意键关闭。
pause >nul
rem 还原进入时的代码页：本窗口的下一条命令回到用户原来的环境
if defined WP_OLDCP chcp %WP_OLDCP% >nul 2>&1
