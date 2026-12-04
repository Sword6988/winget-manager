# uia-scroll.ps1 -- report / set the vertical scroll position of the package list.
#
#   ... -File tools\uia-scroll.ps1                 # report percent
#   ... -File tools\uia-scroll.ps1 -Percent 0      # scroll to top
#   ... -File tools\uia-scroll.ps1 -Percent 100    # scroll to bottom
#
# The list is a custom virtualized ItemsControl; UIA exposes a ScrollPattern on
# the ScrollViewer that hosts it, which is what this talks to.
param([int]$Percent = -1)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$proc = Get-Process WingetManager -ErrorAction Stop | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty, $true)
$scrollers = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
"scrollable: {0}" -f $scrollers.Count

$best = $null
$bestArea = 0
for ($i = 0; $i -lt $scrollers.Count; $i++) {
    $e = $scrollers.Item($i)
    $r = $e.Current.BoundingRectangle
    $area = $r.Width * $r.Height
    "  [{0}] {1} name='{2}' {3}x{4}" -f $i, $e.Current.ControlType.ProgrammaticName, $e.Current.Name, [int]$r.Width, [int]$r.Height
    if ($area -gt $bestArea) { $bestArea = $area; $best = $e }
}

if ($best -eq $null) { exit 1 }
$pat = $best.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
"before    : V={0:N1}% H={1:N1}%" -f $pat.Current.VerticalScrollPercent, $pat.Current.HorizontalScrollPercent

if ($Percent -ge 0) {
    $pat.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $Percent)
    Start-Sleep -Milliseconds 400
    "after     : V={0:N1}% H={1:N1}%" -f $pat.Current.VerticalScrollPercent, $pat.Current.HorizontalScrollPercent
}
