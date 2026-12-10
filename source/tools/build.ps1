# Builds the four releases (v52+). Each is a normal add-on (.vpk) that can go on the Steam Workshop;
# the ones that need outside files also get their own app (exe + payload):
#
#   Pak holder\Photo Mode (Standalone)\        photomode.vpk                 (no app - needs nothing else)
#   Pak holder\Cinematic Mode (Standalone)\    cinematicmode.vpk + Cinematic Mode Manager (plugin, SourceMod, MetaMod)
#   Pak holder\Wallpaper Add-On (PM&CM)\       pm_wallpaper.vpk  + Wallpaper Add-On Manager (your own pictures, Text Bolden)
#   Pak holder\All In One Mod Menu\            photomode_allinone.vpk + All In One Mod Menu Manager (all of the above)
#
# Each release folder: "Upload to Workshop\" (the .vpk + preview picture), the app folder (if any, full - for your own use), "GitHub page\" (zip WITHOUT built-in pictures + source), a zip of the
# app for GitHub, README.txt, HOW TO USE.txt, Workshop Description.txt, GitHub README.md, and for the apps
# WHAT THE APP DOES.txt. Texts come from ..\release_docs\<release>\ ({VERSION} is filled in).
# Also: Pak holder\PhotoModeV<n>.vpk  (numbered history, gives the version number)
#
# Usage:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Install]
#   -Install  also installs everything into this PC's game with the All In One app (game must be closed)
param([switch]$Install)
$ErrorActionPreference = 'Stop'
$root    = Split-Path -Parent $PSScriptRoot                  # ...\Pak holder\Photo Mode
$holder  = Split-Path -Parent $root                          # ...\Pak holder
$game    = 'C:\Program Files (x86)\Steam\steamapps\common\Left 4 Dead 2'
$addons  = "$game\left4dead2\addons"
$vpkexe  = "$game\bin\vpk.exe"
$work    = Join-Path $env:TEMP 'pm_build'
$fw      = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$utf8    = New-Object System.Text.UTF8Encoding $false
$docs    = Join-Path $root 'release_docs'

if ($Install -and (Get-Process left4dead2 -ErrorAction SilentlyContinue)) { 'L4D2 is running - close it first.'; exit 1 }

# next version number
$n = 0
Get-ChildItem -LiteralPath $holder -Filter 'PhotoModeV*.vpk' | ForEach-Object {
    if ($_.BaseName -match '^PhotoModeV(\d+)$') { $n = [Math]::Max($n, [int]$Matches[1]) }
}
$n++

function New-Stage($name, $sets) {
    $stage = Join-Path $work $name
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    New-Item -ItemType Directory -Force $stage | Out-Null
    foreach ($s in $sets) {
        foreach ($rel in $s[1]) {
            $to = Join-Path $stage $rel
            New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
            Copy-Item -LiteralPath (Join-Path $s[0] $rel) -Destination $to -Force
        }
    }
    $stage
}
function Get-Rel($dir) { Get-ChildItem -LiteralPath $dir -Recurse -File | ForEach-Object { $_.FullName.Substring($dir.Length + 1) } }
function Invoke-Vpk($stage) {
    Push-Location (Split-Path $stage)
    & $vpkexe (Split-Path $stage -Leaf) | Out-Null
    Pop-Location
    if (-not (Test-Path -LiteralPath "$stage.vpk")) { throw "vpk.exe did not make $stage.vpk" }
    "$stage.vpk"
}
function Set-Version($stage) {
    $main = Join-Path $stage 'scripts\vscripts\photomode\pm_main.nut'
    if (-not (Test-Path -LiteralPath $main)) { return }
    $srcText = [IO.File]::ReadAllText($main, $utf8)
    $stamped = $srcText -replace 'const PM_VERSION = "[^"]*";', "const PM_VERSION = `"v$n`";"
    [IO.File]::WriteAllText($main, $stamped, $utf8)
    $check = [IO.File]::ReadAllText($main, $utf8)
    if (([regex]::Matches($check, '[^\x00-\x7F]')).Count -ne ([regex]::Matches($srcText, '[^\x00-\x7F]')).Count) {
        throw "pm_main.nut lost its symbols while stamping the version - build stopped"
    }
}
# addoninfo.txt: what the game's Add-ons list and the Workshop tool show
function Set-AddonInfo($stage, $title, $tagline, $desc) {
    $t = "`"AddonInfo`"`r`n{`r`n`taddonSteamAppID`t`t550`r`n`taddontitle`t`t`"$title`"`r`n`taddonversion`t`t`"$n`"`r`n" +
         "`taddontagline`t`t`"$tagline`"`r`n`taddonauthor`t`t`"`"`r`n`taddonDescription`t`"$desc`"`r`n" +
         "`taddonContent_Script`t1`r`n`taddonContent_Sound`t0`r`n`taddonContent_Campaign`t0`r`n`taddonContent_Map`t0`r`n`taddonContent_Prop`t0`r`n}`r`n"
    [IO.File]::WriteAllText((Join-Path $stage 'addoninfo.txt'), $t, [Text.Encoding]::ASCII)
}

if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Force $work | Out-Null
$srcRoot = Join-Path $root 'src'
$cinRoot = Join-Path $root 'addons_src\cinematic'
$wallSrc = Join-Path $root 'addons_src\wallpaper'
$all = @(Get-Rel $srcRoot | Where-Object { $_ -ne 'addoninfo.txt' })
$noPhoto = @($all | Where-Object { $_ -notlike '*\pm_photo.nut' })
$wallScript = @(Get-Rel $wallSrc | Where-Object { $_ -like 'scripts\*' })

# ---- the three apps (one source, /define picks the app). Built first: the build uses one of them.
$apps = [ordered]@{
    cinema = @{ def = 'CINEMA_APP'; exe = 'Cinematic Mode Manager';      icon = @('CM', '#B03A2E') }
    wall   = @{ def = 'WALL_APP';   exe = 'Wallpaper Add-On Manager';    icon = @('WP', '#7D3C98') }
    aio    = @{ def = 'AIO_APP';    exe = 'All In One Mod Menu Manager'; icon = @('AIO', '#1F618D') }
}
$mgr = Join-Path $root 'manager'
$ver = Join-Path $work 'version.cs'
[IO.File]::WriteAllText($ver, "using System.Reflection;`r`n[assembly: AssemblyVersion(`"$n.0.0.0`")]`r`n[assembly: AssemblyFileVersion(`"$n.0.0.0`")]`r`n[assembly: AssemblyInformationalVersion(`"v$n`")]`r`nstatic class Ver { public const string V = `"v$n`"; }`r`n", $utf8)
foreach ($k in $apps.Keys) {
    $a = $apps[$k]
    $ico = Join-Path $work "$k.ico"
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'make_icon.ps1') -Out $ico -Text $a.icon[0] -Color $a.icon[1]
    $a.out = Join-Path $work "app_$k\$($a.exe).exe"
    New-Item -ItemType Directory -Force (Split-Path $a.out) | Out-Null
    & "$fw\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu "/define:$($a.def)" "/win32icon:$ico" "/win32manifest:$mgr\app.manifest" "/out:$($a.out)" `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\WindowsBase.dll" /r:System.Xaml.dll "$mgr\Manager.cs" $ver
    if ($LASTEXITCODE -ne 0) { throw "$($a.exe) did not compile" }
}
$tool = $apps.aio.out

# ---- Photo Mode: the engine + pm_photo.nut (+ the menu files: pause menu button, HUD layout)
$photo = New-Stage 'photomode' @(,@($srcRoot, $all))
Set-Version $photo
Set-AddonInfo $photo 'Photo Mode' 'Freeze time, fly the camera, spawn and pose anything, take clean shots' 'Photo Mode for single player / local games with sv_cheats 1. Pause menu > PHOTO MODE, or F4.'
$photoVpk = Invoke-Vpk $photo
Copy-Item -LiteralPath $photoVpk -Destination (Join-Path $holder "PhotoModeV$n.vpk")
"Photo Mode v${n}: " + (Get-Item -LiteralPath $photoVpk).Length + " bytes"

# ---- Cinematic Mode: the engine (without pm_photo.nut) + pm_cinema.nut
$cine = New-Stage 'cinematicmode' @(@($srcRoot, $noPhoto), @($cinRoot, @(Get-Rel $cinRoot)))
# (its pause-menu button says CINEMATIC MODE)
$mm = Join-Path $cine 'resource\ui\l4d360ui\ingamemainmenu.res'
$mt = [IO.File]::ReadAllText($mm, $utf8).Replace('"labelText"					"Photo Mode"', '"labelText"					"Cinematic Mode"').Replace('"Enter Photo Mode (or leave it if you''re in it).', '"Enter Cinematic Mode (or leave it if you''re in it).')
if ($mt -notmatch '"Cinematic Mode"') { throw "Cinematic Mode pause-menu label not found" }
[IO.File]::WriteAllText($mm, $mt, $utf8)
Set-Version $cine
Set-AddonInfo $cine 'Cinematic Mode' 'Record your moves, bots act them out, film it with movie cameras' 'Cinematic Mode for local games with sv_cheats 1. Needs its app (SourceMod plugin) and -insecure. Pause menu > CINEMATIC MODE, or F4.'
$cineVpk = Invoke-Vpk $cine
"Cinematic Mode v${n}: " + (Get-Item -LiteralPath $cineVpk).Length + " bytes"

# ---- Wallpaper Add-On: its script + all built-in pictures (texture + list made by the app's --buildwall)
$wall = New-Stage 'pm_wallpaper' @(,@($wallSrc, $wallScript))
$p = Start-Process -FilePath $tool -ArgumentList "--buildwall `"$wallSrc\pictures`" `"$wall`"" -Wait -PassThru -NoNewWindow
if ($p.ExitCode -ne 0) { throw "Wallpaper pictures did not build" }
Set-AddonInfo $wall 'Wallpaper Add-On (PM&CM)' 'Pictures behind the Photo Mode / Cinematic Mode menu windows' 'Add-on for Photo Mode and Cinematic Mode: pictures behind the menu windows, BPEM to move / zoom them, Text Bolden.'
$wallVpk = Invoke-Vpk $wall
"Wallpaper Add-On v${n}: " + (Get-Item -LiteralPath $wallVpk).Length + " bytes"
# ---- the same add-on WITHOUT the built-in pictures (only plain white) - for the GitHub downloads of the
#      Wallpaper / All In One apps (the built-in pictures are other people's art: they stay off GitHub)
$noPics = Join-Path $work 'nopics'; New-Item -ItemType Directory -Force $noPics | Out-Null
[IO.File]::WriteAllText("$noPics\order.txt", '', $utf8)
$wall0 = New-Stage 'pm_wallpaper_nopics' @(,@($wallSrc, $wallScript))
$p = Start-Process -FilePath $tool -ArgumentList "--buildwall `"$noPics`" `"$wall0`"" -Wait -PassThru -NoNewWindow
if ($p.ExitCode -ne 0) { throw "Wallpaper (no pictures) did not build" }
Set-AddonInfo $wall0 'Wallpaper Add-On (PM&CM)' 'Pictures behind the Photo Mode / Cinematic Mode menu windows' 'Built by the Wallpaper Add-On app with your own pictures.'
$wall0Vpk = Invoke-Vpk $wall0
"Wallpaper Add-On without pictures (GitHub): " + (Get-Item -LiteralPath $wall0Vpk).Length + " bytes"

# ---- All In One: everything in one add-on (for the Workshop)
$aio = New-Stage 'photomode_allinone' @(@($srcRoot, $all), @($cinRoot, @(Get-Rel $cinRoot)), @($wall, @(Get-Rel $wall | Where-Object { $_ -ne 'addoninfo.txt' })))
Set-Version $aio
Set-AddonInfo $aio 'All In One Mod Menu (Photo Mode + Cinematic Mode + Wallpaper)' 'Photo Mode, Cinematic Mode and the Wallpaper Add-On together' 'Photo Mode + Cinematic Mode + Wallpaper Add-On for local games with sv_cheats 1. Cinematic recording needs the All In One app (SourceMod plugin) and -insecure.'
$aioVpk = Invoke-Vpk $aio
"All In One v${n}: " + (Get-Item -LiteralPath $aioVpk).Length + " bytes"

# ---- Cinematic Mode's SourceMod plugin (compiled with the game's SourceMod compiler)
$sc = "$addons\sourcemod\scripting\spcomp.exe"
$smx = Join-Path $root 'cinema_plugin\pm_cinema.smx'
if (Test-Path -LiteralPath $sc) {
    & $sc (Join-Path $root 'cinema_plugin\pm_cinema.sp') "-i$(Split-Path $sc)\include" "-o$smx" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "CINEMA plugin did not compile" }
}

# ---- SourceMod + MetaMod for PCs that don't have them: the stock files from this PC's game
#      (no compiler, logs, data or extra plugins; the configs here are SourceMod's untouched defaults)
$smb = Join-Path $work 'sourcemod_bundle\addons'
New-Item -ItemType Directory -Force "$smb\sourcemod" | Out-Null
Copy-Item -LiteralPath "$addons\metamod" -Destination "$smb\metamod" -Recurse
foreach ($f in 'metamod.vdf', 'metamod_x64.vdf') { if (Test-Path -LiteralPath "$addons\$f") { Copy-Item -LiteralPath "$addons\$f" -Destination "$smb\$f" } }
foreach ($d in 'bin', 'configs', 'extensions', 'gamedata', 'plugins', 'translations') { Copy-Item -LiteralPath "$addons\sourcemod\$d" -Destination "$smb\sourcemod\$d" -Recurse }
Get-ChildItem -LiteralPath "$addons\sourcemod" -File | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination "$smb\sourcemod\" }
Get-ChildItem -LiteralPath "$smb\sourcemod\plugins" -Recurse -Filter 'pm_cinema.smx' | Remove-Item -Force
$stock = 'admin-flatfile','adminhelp','adminmenu','antiflood','basebans','basechat','basecomm','basecommands','basetriggers','basevotes','clientprefs','funcommands','funvotes','nextmap','playercommands','reservedslots','sounds','admin-sql-prefetch','admin-sql-threaded','mapchooser','nominations','randomcycle','rockthevote','sql-admin-manager'
Get-ChildItem -LiteralPath "$smb\sourcemod\plugins" -Recurse -Filter '*.smx' | Where-Object { $stock -notcontains $_.BaseName } | ForEach-Object { "  (left out non-stock plugin $($_.Name))"; Remove-Item -LiteralPath $_.FullName }
# (v53: SourceMod's nextmap plugin doesn't work in L4D2 - it only prints an error at every start; shipped switched off)
$nm = "$smb\sourcemod\plugins\nextmap.smx"; if (Test-Path -LiteralPath $nm) { New-Item -ItemType Directory -Force "$smb\sourcemod\plugins\disabled" | Out-Null; Move-Item -LiteralPath $nm "$smb\sourcemod\plugins\disabled\nextmap.smx" -Force }
if (Select-String -Path "$smb\sourcemod\configs\*" -Pattern '^\s*"identity"\s+"(?!STEAM_0:1:16")' -ErrorAction SilentlyContinue) { throw "SourceMod configs contain admin entries - not putting them in a public package" }

# ---- payloads + release folders
function Copy-To($from, $to) { New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null; Copy-Item -LiteralPath $from -Destination $to -Recurse -Force }
$rel = [ordered]@{
    photo  = @{ dir = 'Photo Mode (Standalone)';     vpk = $photoVpk; app = $null }
    cinema = @{ dir = 'Cinematic Mode (Standalone)'; vpk = $cineVpk;  app = 'cinema' }
    wall   = @{ dir = 'Wallpaper Add-On (PM&CM)';    vpk = $wallVpk;  app = 'wall' }
    aio    = @{ dir = 'All In One Mod Menu';         vpk = $aioVpk;   app = 'aio' }
}
foreach ($k in $rel.Keys) {
    $r = $rel[$k]
    $out = Join-Path $holder $r.dir
    # v53: clear only what the build makes - anything else in a release folder (your own copies, notes) stays
    if (Test-Path -LiteralPath $out) {
        $made = @('Upload to Workshop', 'GitHub page', 'App screenshot.png', 'GitHub README.md', 'HOW TO USE.txt', 'README.txt', 'SHA256 checksums.txt', 'WHAT THE APP DOES.txt', 'Workshop Description.txt')
        if ($r.app) { $made += $apps[$r.app].exe }
        $ghMade = @('source', 'App screenshot.png', 'HOW TO USE.txt', 'README.md', 'SHA256 checksums.txt', 'WHAT THE APP DOES.txt')
        foreach ($it in @(Get-ChildItem -LiteralPath $out -Force)) {
            if ($it.Name -eq 'GitHub page' -and $it.PSIsContainer) {
                foreach ($g in @(Get-ChildItem -LiteralPath $it.FullName -Force)) {
                    if ($ghMade -contains $g.Name -or ($r.app -and $g.Name -match ('^' + [regex]::Escape($apps[$r.app].exe) + ' v\d+\.zip$'))) { Remove-Item -LiteralPath $g.FullName -Recurse -Force }
                    else { "  (kept your own: $($r.dir)\GitHub page\$($g.Name))" }
                }
            }
            elseif ($made -contains $it.Name) { Remove-Item -LiteralPath $it.FullName -Recurse -Force }
            else { "  (kept your own: $($r.dir)\$($it.Name))" }
        }
    }
    New-Item -ItemType Directory -Force "$out\Upload to Workshop" | Out-Null
    Copy-Item -LiteralPath $r.vpk -Destination "$out\Upload to Workshop\"
    $d = Join-Path $docs $k
    if (Test-Path -LiteralPath "$d\preview.jpg") { Copy-Item -LiteralPath "$d\preview.jpg" -Destination "$out\Upload to Workshop\preview.jpg" }
    if ($r.app) {
        $a = $apps[$r.app]
        $ad = Join-Path $out $a.exe
        $pl = Join-Path $ad 'payload'
        New-Item -ItemType Directory -Force "$pl\addons" | Out-Null
        Copy-Item -LiteralPath $a.out -Destination $ad
        if ($k -eq 'aio') { Copy-Item -LiteralPath $photoVpk -Destination "$pl\addons\" }
        if ($k -eq 'cinema' -or $k -eq 'aio') {
            Copy-Item -LiteralPath $cineVpk -Destination "$pl\addons\"
            Copy-To $smx "$pl\cinema_plugin\pm_cinema.smx"
            Copy-To (Split-Path $smb) "$pl\sourcemod_bundle"
        }
        if ($k -eq 'wall' -or $k -eq 'aio') {
            Copy-Item -LiteralPath $wallVpk -Destination "$pl\addons\"
            Copy-To "$wallSrc\pictures" "$pl\wallpaper\pictures"
            New-Item -ItemType Directory -Force "$pl\wallpaper\stage" | Out-Null
            foreach ($f in $wallScript) { Copy-To (Join-Path $wallSrc $f) (Join-Path "$pl\wallpaper\stage" $f) }
            Set-AddonInfo "$pl\wallpaper\stage" 'Wallpaper Add-On (PM&CM)' 'Pictures behind the Photo Mode / Cinematic Mode menu windows' 'Built by the Wallpaper Add-On app with your own pictures.'
            Copy-To "$srcRoot\resource\ui\hud\hudscriptedmode.res" "$pl\menu_src\resource\ui\hud\hudscriptedmode.res"
        }
    }
    # texts ({VERSION} -> v<n>)
    if (Test-Path -LiteralPath $d) {
        Get-ChildItem -LiteralPath $d -File | Where-Object { $_.Extension -in '.txt', '.md', '.png' } | ForEach-Object {
            if ($_.Extension -eq '.png') { Copy-Item -LiteralPath $_.FullName -Destination $out; return }
            $t = [IO.File]::ReadAllText($_.FullName, $utf8).Replace('{VERSION}', "v$n")
            [IO.File]::WriteAllText((Join-Path $out $_.Name), $t, $utf8)
            if ($r.app -and $_.Name -in 'README.txt', 'WHAT THE APP DOES.txt', 'HOW TO USE.txt') { [IO.File]::WriteAllText((Join-Path (Join-Path $out $apps[$r.app].exe) $_.Name), $t, $utf8) }
        }
    }
    # "GitHub page\": what goes in the GitHub repository - the page text, the transparency text and the full source
    if ($r.app) {
        $gh = Join-Path $out 'GitHub page'
        New-Item -ItemType Directory -Force "$gh\source\tools" | Out-Null
        foreach ($f in 'GitHub README.md') { if (Test-Path -LiteralPath (Join-Path $out $f)) { Copy-Item -LiteralPath (Join-Path $out $f) -Destination "$gh\README.md" } }
        foreach ($f in 'WHAT THE APP DOES.txt', 'HOW TO USE.txt') { if (Test-Path -LiteralPath (Join-Path $out $f)) { Copy-Item -LiteralPath (Join-Path $out $f) -Destination $gh } }
        Copy-Item -LiteralPath "$mgr\Manager.cs", "$mgr\app.manifest" -Destination "$gh\source\"
        if (Test-Path -LiteralPath (Join-Path $out 'App screenshot.png')) { Copy-Item -LiteralPath (Join-Path $out 'App screenshot.png') -Destination $gh }
        Copy-Item -LiteralPath "$PSScriptRoot\build.ps1", "$PSScriptRoot\make_icon.ps1" -Destination "$gh\source\tools\"
        if ($k -eq 'cinema' -or $k -eq 'aio') { Copy-Item -LiteralPath (Join-Path $root 'cinema_plugin\pm_cinema.sp') -Destination "$gh\source\" }
    }
    # the GitHub download: the app zipped WITHOUT the built-in pictures (GitHub page\<app> v<n>.zip),
    # with the SHA-256 checksums. (The unzipped app folder here keeps the pictures - for your own use.)
    if ($r.app) {
        $a = $apps[$r.app]
        $ghApp = Join-Path $work "gh_$k\$($a.exe)"
        if (Test-Path -LiteralPath (Split-Path $ghApp)) { Remove-Item -LiteralPath (Split-Path $ghApp) -Recurse -Force }
        Copy-To (Join-Path $out $a.exe) $ghApp
        if ($k -eq 'wall' -or $k -eq 'aio') {
            Copy-Item -LiteralPath $wall0Vpk -Destination "$ghApp\payload\addons\pm_wallpaper.vpk" -Force
            Remove-Item -LiteralPath "$ghApp\payload\wallpaper\pictures" -Recurse -Force
            New-Item -ItemType Directory -Force "$ghApp\payload\wallpaper\pictures" | Out-Null
            [IO.File]::WriteAllText("$ghApp\payload\wallpaper\pictures\order.txt", '', $utf8)
        }
        $zip = Join-Path $out "GitHub page\$($a.exe) v$n.zip"
        # (.NET's zip writer: Compress-Archive can't handle the [ ] in this folder's path)
        Add-Type -AssemblyName System.IO.Compression; Add-Type -AssemblyName System.IO.Compression.FileSystem
        if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
        # (entry by entry with "/" in the paths: .NET Framework's CreateFromDirectory writes "\", which
        #  unzip tools outside Windows read wrongly)
        $zw = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
        try {
            $base = Split-Path $ghApp
            Get-ChildItem -LiteralPath $ghApp -Recurse -File | ForEach-Object {
                $name = $_.FullName.Substring($base.Length + 1).Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zw, $_.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $zw.Dispose() }
        # safety check: no built-in picture may be in the GitHub zip
        $zr = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            foreach ($en in $zr.Entries) {
                if ($en.Name -like 'builtin_*') { throw "GitHub zip contains a built-in picture: $($en.FullName)" }
                if ($en.Name -eq 'pm_wallpaper.vpk' -and $en.Length -gt 5MB) { throw "GitHub zip contains the wallpaper add-on WITH pictures" }
            }
        } finally { $zr.Dispose() }
        $h = (Get-FileHash -LiteralPath (Join-Path (Join-Path $out $a.exe) "$($a.exe).exe") -Algorithm SHA256).Hash
        $hz = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        $sum = "SHA-256 checksums (Windows PowerShell: Get-FileHash <file>)`r`n`r`n$h  $($a.exe).exe`r`n$hz  $($a.exe) v$n.zip`r`n"
        [IO.File]::WriteAllText((Join-Path $out 'SHA256 checksums.txt'), $sum, $utf8)
        [IO.File]::WriteAllText((Join-Path $out 'GitHub page\SHA256 checksums.txt'), $sum, $utf8)
        "GitHub zip: $zip  (" + [Math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1) + " MB)"
    }    "Release: $out"
}

if ($Install) {
    $exe = Join-Path (Join-Path $holder "All In One Mod Menu") "All In One Mod Menu Manager\All In One Mod Menu Manager.exe"
    $p = Start-Process -FilePath $exe -ArgumentList "--install photo,cinema,wall --game `"$game`"" -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) { throw "Install failed" }
    # THIS PC ONLY: your own custom ESC menu (personal\ - never in the releases) as a small add-on listed
    # first, so it keeps the PHOTO MODE button on your custom pause menu.
    $pers = Join-Path $root 'personal'
    if (Test-Path -LiteralPath $pers) {
        $ps = Join-Path $work 'pm_personal_menu'
        Copy-To $pers $ps
        [IO.File]::WriteAllText((Join-Path $ps 'addoninfo.txt'), "`"AddonInfo`"`r`n{`r`n`taddontitle`t`t`"Photo Mode - my own pause menu`"`r`n`taddonContent_Script`t0`r`n}`r`n", [Text.Encoding]::ASCII)
        Copy-Item -LiteralPath (Invoke-Vpk $ps) -Destination "$addons\pm_personal_menu.vpk" -Force
        $al = "$game\left4dead2\addonlist.txt"
        $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllLines($al))
        $old = @($lines | Where-Object { $_ -match '"pm_personal_menu\.vpk"' }); foreach ($x in $old) { [void]$lines.Remove($x) }
        $lines.Insert($lines.IndexOf('{') + 1, "`t`"pm_personal_menu.vpk`"`t`t`"1`"")
        [IO.File]::WriteAllLines($al, $lines)
        "Your own pause menu: addons\pm_personal_menu.vpk (first in the add-on list)"
    }
}
