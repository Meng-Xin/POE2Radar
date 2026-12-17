# Read only zone-generation events from the official client's text log.
[CmdletBinding()]
param(
    [string]$LogPath,
    [ValidateRange(1, 100000)]
    [int]$HistoryLines = 5000,
    [switch]$Once
)

$ErrorActionPreference = 'Stop'

if (-not $LogPath) {
    $keys = @(
        'HKLM:/SOFTWARE/Microsoft/Windows/CurrentVersion/Uninstall/*'
        'HKLM:/SOFTWARE/WOW6432Node/Microsoft/Windows/CurrentVersion/Uninstall/*'
        'HKCU:/SOFTWARE/Microsoft/Windows/CurrentVersion/Uninstall/*'
    )
    $paths = @(foreach ($entry in (Get-ItemProperty -Path $keys -ErrorAction SilentlyContinue)) {
        if ($entry.DisplayName -notmatch '^(Path of Exile 2|\u6d41\u653e\u4e4b\u8def\uff1a\u964d\u4e34)$') { continue }
        if ($entry.InstallLocation) {
            Join-Path $entry.InstallLocation 'logs/Client.txt'
        }
        if ($entry.UninstallString -match '^\s*"?([A-Za-z]:[\\/][^"]*?\.exe)(?:"|\s|$)') {
            $exe = $Matches[1]
            # Use the registered path as data; never execute the uninstall command.
            Join-Path (Split-Path -Path $exe -Parent) 'logs/Client.txt'
        }
    })
    $found = @($paths | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        ForEach-Object { (Get-Item -LiteralPath $_).FullName } | Sort-Object -Unique)
    if ($found.Count -ne 1) {
        throw 'Auto-detection did not find exactly one client log. Specify -LogPath with the full path to logs/Client.txt.'
    }
    $LogPath = $found[0]
}

$log = Get-Item -LiteralPath $LogPath
if ($log.PSIsContainer) { throw 'LogPath must be a file.' }

function ConvertTo-ZoneEvent([string]$Line) {
    if ($Line -match '^(?<stamp>\d{4}/\d{2}/\d{2} \d{2}:\d{2}:\d{2})[^\r\n]*?\[\w+ Client (?<pid>\d+)\]\s+Generating level (?<level>\d+) area "(?<area>[^"\p{Cc}]+)"') {
        return '{0} | area={1} | level={2} | pid={3}' -f $Matches.stamp, $Matches.area, $Matches.level, $Matches.pid
    }
}

Write-Output 'POE2Radar log mode | zone generation only; no terrain or entity radar'
Write-Output "Log: $($log.FullName)"
if ($Once) {
    $events = @(Get-Content -LiteralPath $log.FullName -Encoding UTF8 -Tail $HistoryLines |
        ForEach-Object { ConvertTo-ZoneEvent $_ })
    if ($events.Count) { $events } else { Write-Output 'No zone-generation events in the sampled lines.' }
    return
}

Write-Output 'Showing recent zone events, then following new events. Ctrl+C to stop.'
Get-Content -LiteralPath $log.FullName -Encoding UTF8 -Tail $HistoryLines -Wait |
    ForEach-Object { ConvertTo-ZoneEvent $_ }
