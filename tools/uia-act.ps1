# uia-act.ps1 -- find a WPF control by AutomationId (or Name) and activate it via UIA.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\uia-act.ps1 -Id InvertButton
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\uia-act.ps1 -Name "全选本组" -Index 0
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\uia-act.ps1 -Id SelectionBar -List
#
# Why UIA instead of clicking coordinates: the sandbox must not steal focus, and
# InvokePattern works on a background window without moving the cursor.
# ASCII only (the repo's tooling assumes OEM-safe scripts).
param(
    [string]$Id = '',
    [string]$Name = '',
    [int]$Index = 0,
    [switch]$List,
    [switch]$NoAct
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process WingetManager -ErrorAction Stop | Select-Object -First 1
$hwnd = $proc.MainWindowHandle
if ($hwnd -eq [IntPtr]::Zero) { "no main window"; exit 1 }

$root = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
"window    : '{0}' hwnd={1}" -f $root.Current.Name, $hwnd

$cond = $null
if ($Id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
} elseif ($Name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
} else {
    "need -Id or -Name"; exit 1
}

$all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
"matches   : {0}" -f $all.Count
if ($all.Count -eq 0) { exit 1 }

for ($i = 0; $i -lt $all.Count; $i++) {
    $e = $all.Item($i)
    $r = $e.Current.BoundingRectangle
    "  [{0}] id='{1}' name='{2}' type={3} offscreen={4} rect={5},{6} {7}x{8}" -f `
        $i, $e.Current.AutomationId, $e.Current.Name,
        $e.Current.ControlType.ProgrammaticName, $e.Current.IsOffscreen,
        [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height
}

if ($List -or $NoAct) { exit 0 }
if ($Index -ge $all.Count) { "index out of range"; exit 1 }

$target = $all.Item($Index)
if ($target.Current.IsOffscreen) { "target is offscreen (collapsed?)"; exit 2 }

$done = $false

# 1) Invoke
try {
    $p = $target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $p.Invoke()
    $done = $true
    "action    : InvokePattern"
} catch { }

# 2) Toggle (checkbox / toggle button)
if (-not $done) {
    try {
        $p = $target.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $p.Toggle()
        $done = $true
        "action    : TogglePattern -> " + $p.Current.ToggleState
    } catch { }
}

# 3) SelectionItem
if (-not $done) {
    try {
        $p = $target.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $p.Select()
        $done = $true
        "action    : SelectionItemPattern"
    } catch { }
}

if (-not $done) { "no invokable pattern on this element"; exit 3 }
"ok"
