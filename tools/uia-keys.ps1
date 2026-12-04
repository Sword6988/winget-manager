# uia-keys.ps1 -- activate the WingetManager window and send a keystroke string.
#
#   ... -File tools\uia-keys.ps1 -Keys "^+a"        # Ctrl+Shift+A
#
# Uses SendKeys, so the target window must be foreground; we activate it by pid
# (it is normally already foreground because we just started it).
param([Parameter(Mandatory = $true)][string]$Keys)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process WingetManager -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

# Put focus on the list area (not the search box: there Ctrl+A means "select text",
# and the window deliberately ignores it so the text box keeps its native behaviour).
$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'ListScroll')
$list = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($list -ne $null) {
    $list.SetFocus()
    "focus     : ListScroll"
} else {
    [void]$root.SetFocus()
    "focus     : window root"
}
Start-Sleep -Milliseconds 150
"focused el: " + ([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ControlType.ProgrammaticName)
[System.Windows.Forms.SendKeys]::SendWait($Keys)
"sent      : $Keys"
