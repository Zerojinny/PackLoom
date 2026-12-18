# Every T("...") text in the sources must be in lang\en.txt, and nothing there may be unused. Exit 1 when not.
# Give another language's file to see what it still lacks: lang-check.ps1 bin\lang\ja.txt
param([string]$File = (Join-Path $PSScriptRoot '..\lang\en.txt'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$utf8 = [Text.Encoding]::UTF8
function Format-Key([string]$s) { ($s -replace '^(\\n|\\r|\s)+|(\\n|\\r|\s)+$', '') -replace '\\"', '"' }

$used = New-Object 'Collections.Generic.Dictionary[string,string]'
foreach ($f in (Get-ChildItem "$root\src\*.cs") + (Get-ChildItem "$root\native\src\*.cpp")) {
    foreach ($m in [regex]::Matches([IO.File]::ReadAllText($f.FullName, $utf8), '(?<!\w)T\(L?"((?:[^"\\]|\\.)*)"')) {
        if ($m.Groups[1].Value -match '[\uAC00-\uD7A3]') { $used[(Format-Key $m.Groups[1].Value)] = $f.Name }
    }
}
$have = New-Object 'Collections.Generic.HashSet[string]'
foreach ($line in [IO.File]::ReadAllLines((Resolve-Path $File), $utf8)) { if ($line.StartsWith('<')) { [void]$have.Add((Format-Key $line.Substring(1))) } }

$missing = @($used.Keys | Where-Object { -not $have.Contains($_) })
$unused = @($have | Where-Object { -not $used.ContainsKey($_) })
$missing | ForEach-Object { "missing  $($used[$_]): $_" }
$unused | ForEach-Object { "unused   $_" }
"$($used.Count) texts, $($missing.Count) missing, $($unused.Count) unused"
exit [int](($missing.Count + $unused.Count) -gt 0)
