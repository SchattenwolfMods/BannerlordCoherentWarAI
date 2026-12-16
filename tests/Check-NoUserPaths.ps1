<#
.SYNOPSIS
    Fails if a built DLL or PDB holds an absolute path under a Windows user folder (C:\Users\<name>\...).

.DESCRIPTION
    The mod ships its PDB, so stack traces in a player's log show the source paths stored in it. The csproj maps
    the build folder with PathMap (T-0654); this check proves the shipped files hold no user folder path. It scans
    the bytes of every *.dll and *.pdb under -Path as single-byte text and as UTF-16LE at both byte offsets. Output
    never shows a user name: found paths are masked and -Path itself is not echoed.

.EXAMPLE
    powershell -NoProfile -File tests\Check-NoUserPaths.ps1 -Path <module folder>\bin\Win64_Shipping_Client
    Exit code 0 = no user folder path found, 1 = found, 2 = -Path is not a folder or holds no .dll/.pdb,
    3 = a file or folder could not be read.
#>
param(
    [Parameter(Mandatory)][string]$Path
)

$pattern = [regex]'(?i)[a-z]:[\\/]users[\\/][^\\/\x00]{1,64}'
if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
    Write-Output 'the -Path folder does not exist'
    exit 2
}
# -Include is ignored together with -LiteralPath in Windows PowerShell 5.1, so filter by extension instead.
try {
    $files = @(Get-ChildItem -LiteralPath $Path -Recurse -File -ErrorAction Stop | Where-Object { @('.dll', '.pdb') -contains $_.Extension.ToLowerInvariant() })
}
catch {
    # A subfolder that is skipped silently would let a partial scan pass.
    Write-Output ('a folder under -Path cannot be read ({0})' -f $_.Exception.GetType().Name)
    exit 3
}
if ($files.Count -eq 0) {
    Write-Output 'no .dll or .pdb under the -Path folder'
    exit 2
}

$found = 0
foreach ($file in $files) {
    try {
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
    }
    catch {
        Write-Output ('{0}: cannot be read ({1})' -f $file.Name, $_.Exception.GetType().Name)
        exit 3
    }
    $texts = @([Text.Encoding]::GetEncoding(28591).GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
    if ($bytes.Length -gt 1) {
        $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
    }
    $hits = @($texts | ForEach-Object { $pattern.Matches($_) } |
        ForEach-Object { $_.Value -replace '(?i)([\\/]users[\\/])[^\\/]+', '$1<user>' } | Sort-Object -Unique)
    $found += $hits.Count
    Write-Output ('{0}: {1} user folder path(s){2}' -f $file.Name, $hits.Count, $(if ($hits.Count) { ', e.g. ' + $hits[0] } else { '' }))
}
if ($found -gt 0) { exit 1 }
exit 0
