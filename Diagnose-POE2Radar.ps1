# Lists known client processes without attaching to them or reading their memory.
[CmdletBinding()]
param(
    [string]$LogPath
)

$ErrorActionPreference = 'Stop'
$names = @('PathOfExile', 'PathOfExileSteam', 'PathOfExile_x64', 'PathOfExile_KG', 'PathOfExileEGS')
$session = (Get-Process -Id $PID).SessionId
Write-Output "Diagnostic session: $session"

$clients = @(Get-Process -ErrorAction Stop |
    Where-Object { $_.ProcessName -in $names } |
    Sort-Object @{ Expression = { [array]::IndexOf($names, $_.ProcessName) } }, Id)
if ($clients.Count -eq 0) {
    Write-Output 'No running client with a known process name was found.'
} else {
    foreach ($client in $clients) {
        Write-Output ("Client: {0} | PID: {1} | Session: {2}" -f $client.ProcessName, $client.Id, $client.SessionId)
    }
    if ($clients.Count -gt 1) {
        Write-Output 'Multiple candidates found. Verify the game PID in Task Manager before using --pid.'
    }
    if (-not ($clients | Where-Object { $_.SessionId -eq $session })) {
        Write-Output 'None of the matching clients is in the diagnostic session.'
    }
}

if ($LogPath) {
    $log = Get-Item -LiteralPath $LogPath
    if ($log.PSIsContainer -or $log.Length -gt 1MB) {
        throw 'Specify a POE2Radar startup log file no larger than 1 MiB.'
    }
    $lines = Get-Content -LiteralPath $log.FullName -Encoding UTF8
    if ($lines -match '^EnumProcessModulesEx \(sizing\) failed$') {
        Write-Output 'Recorded failure: initial module enumeration, before game-state offset scanning.'
    } elseif ($lines -match '^EnumProcessModulesEx failed$') {
        Write-Output 'Recorded failure: module enumeration, before game-state offset scanning.'
    } elseif ($lines -match '^OpenProcess\(\d+\) failed$') {
        Write-Output 'Recorded failure: opening the process, before module enumeration.'
    } else {
        Write-Output 'No recognized startup failure stage in the supplied log.'
    }
    if ($lines -match '(?i)\berror 5\b|\u9519\u8bef\s*5') {
        Write-Output 'The log reports access denied. This diagnostic cannot determine what caused the denial.'
    }
}

Write-Output 'Diagnostic only: no game process attached, no memory read, and no compatibility claim.'
