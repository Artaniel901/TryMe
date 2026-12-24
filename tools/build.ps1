# Builds the app and prints only the compiler messages. Usage: build.ps1 [-Publish]
param([switch]$Publish)
$root = Split-Path $PSScriptRoot -Parent
$proj = Join-Path $root 'TryMe\TryMe.csproj'
if ($Publish) {
    $out = & dotnet publish $proj -c Release -r win-x64 --self-contained false -o (Join-Path $root 'dist') -nologo -v q
} else {
    $out = & dotnet build $proj -c Release -nologo -v q
}
$code = $LASTEXITCODE
# Compiler and MSBuild messages, without the copy-retry chatter (MSB3026) that repeats ten times.
$out | Where-Object { $_ -match '(error|warning) \w+\d+' -and $_ -notmatch 'MSB3026' } |
    ForEach-Object { ($_ -replace ' \[[^\]]*\]\s*$', '') -replace '^.*?\\TryMe\\(?=[^\\]+\.cs\()', '' } | Sort-Object -Unique
"exit=$code"
# A failed build leaves the old binary in place: say so loudly, show any error line the filter
# above missed (restore failures and the like), and fail the script so a caller cannot go on.
if ($code -ne 0) {
    $out | Where-Object { $_ -match 'error' -and $_ -notmatch '(error|warning) \w+\d+' } | Select-Object -First 5
    "BUILD FAILED - the binary below is the OLD one; do not test it"
}
# Say which folder was written and when, so a plain build is never mistaken for a new dist.
$folder = if ($Publish) { Join-Path $root 'dist' } else { Join-Path $root 'TryMe\bin\Release\net10.0-windows10.0.19041.0' }
$dll = Join-Path $folder 'TryMe.dll'
if (Test-Path $dll) { "output: $folder (TryMe.dll $((Get-Item $dll).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')))" }
# The small program that Windows opens at the sign-in stands beside it. Without the C++ tools (exit 3)
# there is none, and TryMe opens itself.
if ($Publish -and $code -eq 0) {
    & cmd /c "`"$(Join-Path $PSScriptRoot 'starter.cmd')`" `"$folder`"" | Where-Object { $_ -match 'error|warning|NOT built' }
    $code = $LASTEXITCODE
    $starter = Join-Path $folder 'TryMeStart.exe'
    if ($code -eq 3 -and -not (Test-Path $starter)) {
        'TryMe works without TryMeStart.exe, it only shows up later after a sign-in'
        $code = 0
    }
    elseif ($code -ne 0) { "STARTER NOT BUILT (exit=$code) - TryMeStart.exe is missing or the OLD one" }
    else { "output: TryMeStart.exe $((Get-Item $starter).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))" }
}
if (-not $Publish) { "dist NOT updated (use -Publish)" }
exit $code
