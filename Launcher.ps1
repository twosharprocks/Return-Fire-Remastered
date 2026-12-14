[CmdletBinding()]
param(
    [ValidateSet('1080p','720p','Original')] [string]$ProfileName = '1080p',
    [ValidateSet('Smooth','Sharp','PixelPerfect','xBR')] [string]$Filter = 'Sharp',
    [ValidateSet('Windowed4x3','Fullscreen16x9')] [string]$DisplayMode,
    [string]$Source,
    [string]$WrapperZip,
    [switch]$MovieFix,
    [switch]$BuildCinematics,
    [switch]$HDCinematics,
    [switch]$WidescreenTrial,
    [switch]$PortableLauncher,
    [string]$Player,
    [switch]$ControlsOnly,
    [switch]$SetupOnly
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DisplayMode {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int metric);
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    struct Rect { public int left, top, right, bottom; }
    public static string Describe(IntPtr hwnd) {
        Rect client, outer;
        if (!GetClientRect(hwnd, out client) || !GetWindowRect(hwnd, out outer)) return "window unavailable";
        return String.Format("window {0}x{1} at {2},{3} client {4}x{5}",
            outer.right-outer.left, outer.bottom-outer.top, outer.left, outer.top, client.right, client.bottom);
    }
}
'@
[void][DisplayMode]::SetProcessDPIAware()
$kitRoot = if ($PortableLauncher) { Split-Path -Parent $PSScriptRoot } else { $PSScriptRoot }
$runtime = Join-Path $kitRoot 'PrivateGame'
$cacheHash = '0B13AB89A64C9918189B1DADD449EF6ED3CB3B7B19CABD96D8ADBD95505BB908'
$release = 'https://github.com/FunkyFr3sh/cnc-ddraw/releases/download/v7.1.0.0/cnc-ddraw.zip'
$englishIsoHash = 'DC79163FC1C935CF3D4D8F7E68964F46990E439B41414960F2DA6C77EB1684E2'
$mutex = New-Object System.Threading.Mutex($false,'Local\ReturnFireHDLauncher')
try {
    try { $owned = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $owned = $true }
    if (!$owned) { throw 'Another launcher is already running.' }
    if (Test-Path -LiteralPath (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Return Fire Remastered\Recovery\pending.xml')) {
        throw 'Open the desktop launcher to recover an interrupted session first.'
    }
    if ($Player) {
        if (!$PortableLauncher) { throw 'Portable profiles require the desktop launcher.' }
        [void][Reflection.Assembly]::LoadFrom((Join-Path $kitRoot 'Return Fire Remastered.exe'))
    }
    if ($BuildCinematics) {
        if (!$Source -and !(Test-Path "$runtime/Title/rf.stm")) {
            $picker = New-Object System.Windows.Forms.FolderBrowserDialog
            $picker.Description = 'Choose the mounted or extracted English Return Fire ISO folder'
            if ($picker.ShowDialog() -ne 'OK') { return }
            $Source = $picker.SelectedPath
        }
        $mediaSource = if ($Source) { $Source } else { $runtime }
        & python (Join-Path $PSScriptRoot 'build_cinematics.py') $mediaSource (Join-Path $kitRoot 'HD-Cinematics')
        if ($LASTEXITCODE) { throw 'Cinematic conversion failed.' }
        return
    }
    if (!(Test-Path -LiteralPath $runtime)) {
        if (!$Source) {
            $picker = New-Object System.Windows.Forms.FolderBrowserDialog
            $picker.Description = 'Choose your Windows Return Fire folder containing RFIRE.BIN'
            if ($picker.ShowDialog() -ne 'OK') { return }
            $Source = $picker.SelectedPath
        }
        $Source = (Resolve-Path -LiteralPath $Source).Path
        foreach ($name in 'RFIRE.BIN','ART\ART.CAR','SOUND','TITLE','WORLDS\1PLAYER') {
            if (!(Test-Path -LiteralPath (Join-Path $Source $name))) { throw "Missing $name in the selected PC game folder." }
        }
        $stage = Join-Path $kitRoot ('.setup-' + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $stage | Out-Null
        try {
            foreach ($name in 'ART','SOUND','TITLE','WORLDS','CONFIG.BIN','RFIRE.HLP','RFIRE.CNT') {
                $item = Join-Path $Source $name
                if (Test-Path -LiteralPath $item) { Copy-Item -LiteralPath $item -Destination $stage -Recurse }
            }
            Copy-Item -LiteralPath (Join-Path $Source 'RFIRE.BIN') -Destination (Join-Path $stage 'ReturnFireGame.exe')
            if (Test-Path -LiteralPath (Join-Path $Source 'Langs\RFireEng.dll')) {
                $englishFiles = @{
                    'RFireEng.dll' = 'Lang.dll'
                    'CnfgEng.bin' = 'Config.bin'
                    'RFireEng.hlp' = 'RFire.hlp'
                    'RFireEng.cnt' = 'RFire.cnt'
                }
                foreach ($name in $englishFiles.Keys) {
                    Copy-Item -LiteralPath (Join-Path $Source "Langs\$name") -Destination (Join-Path $stage $englishFiles[$name]) -Force
                }
            }
            if (!$WrapperZip) {
                $WrapperZip = Join-Path $stage 'wrapper.zip'
                Invoke-WebRequest -UseBasicParsing -Uri $release -OutFile $WrapperZip
            }
            $archivePath = (Resolve-Path -LiteralPath $WrapperZip).Path
            $stream = [IO.File]::OpenRead($archivePath)
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $actualHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
            finally { $stream.Dispose(); $sha.Dispose() }
            if ($actualHash -ne $cacheHash) { throw 'Unexpected cnc-ddraw archive checksum.' }
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $WrapperZip).Path)
            try {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('ddraw.dll'), (Join-Path $stage 'ddraw.dll'))
            } finally { $zip.Dispose() }
            if (Test-Path -LiteralPath (Join-Path $stage 'wrapper.zip')) { Remove-Item -LiteralPath (Join-Path $stage 'wrapper.zip') }
            [IO.Directory]::Move($stage,$runtime)
        } finally {
            if (Test-Path -LiteralPath $stage) {
                $resolved = (Resolve-Path -LiteralPath $stage).Path
                if ((Split-Path $resolved) -eq $kitRoot -and (Split-Path $resolved -Leaf) -match '^\.setup-[0-9a-f-]{36}$') { Remove-Item -LiteralPath $resolved -Recurse -Force }
            }
        }
    }
    if ($SetupOnly) { return }
    if (Get-Process -Name RFKeys,ReturnFireClassic,ReturnFireGame,ReturnFireMovieFix,ReturnFireWide,RFIRE -ErrorAction SilentlyContinue) { throw 'Close the running Return Fire game before launching this edition.' }
    # The English utility rejects all NT-based Windows versions before showing its UI.
    # Only adapt known player-supplied copies. Keep the original Config.bin intact.
    $ripHash = '5181D9C4B3F7ED9E8571D4B52BE17835AAD9DA4BC65227B73244CF1CEDE92449'
    function Get-ReturnFireDigest([string]$path) {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($path))).Replace('-','') }
        finally { $sha.Dispose() }
    }
    $installedHash = Get-ReturnFireDigest "$runtime\ReturnFireGame.exe"
    $tool = "$runtime\RFKeys.exe"
    $configSource = "$runtime\Config.bin"
    $knownControls = $false
    if (Test-Path -LiteralPath $configSource) {
        $configHash = Get-ReturnFireDigest $configSource
        if ($installedHash -eq $englishIsoHash -and $configHash -eq 'D42BECAFF69E889B6CA5B4D249629E6959C0295597E7987BB82D014A3F3E9A03') {
            $platform = 0x43ef
            $expected = '9552933a0d65cf790a54b92994234ac8338ef5e2799b2113d47933cad317c005'
            $knownControls = $true
        } elseif ($installedHash -eq $ripHash -and $configHash -eq '882497347019D222BD1A4B3CF7064D03828C3AD5B54BED77259D42F398C8B306') {
            $platform = 0x476f
            $expected = 'be4a853227b84b4134d4ce52ea4e9046873459cbf557ec7d119552220dc39d5f'
            $knownControls = $true
        }
    }
    if ($knownControls) {
        $utility = [IO.File]::ReadAllBytes($configSource)
        $utility[$platform] = 0
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            if ([BitConverter]::ToString($sha.ComputeHash($utility)).Replace('-','') -ne $expected) { throw 'Controls compatibility check failed.' }
        } finally { $sha.Dispose() }
        if ($ControlsOnly -or $installedHash -eq $ripHash) {
            [IO.File]::WriteAllBytes($tool,$utility)
        } else {
            # The ISO game looks for the original English CD path on its mapped drive.
            [void][IO.Directory]::CreateDirectory("$runtime\Langs")
            [IO.File]::WriteAllBytes("$runtime\Langs\CnfgEng.bin",$utility)
        }
    }
    if ($ControlsOnly) {
        if (!$knownControls) { throw 'Verify installation. Keyboard setup needs the matching English Config.bin.' }
        $success = $false
        if ($Player) { [PortableSession]::Begin($kitRoot,$Player) }
        try {
            $info = New-Object Diagnostics.ProcessStartInfo
            $info.FileName = $tool
            $info.WorkingDirectory = $runtime
            $info.UseShellExecute = $false
            $editor = [Diagnostics.Process]::Start($info)
            $editor.WaitForExit()
            Write-Output "Keyboard editor exit=$($editor.ExitCode)"
            if ($editor.ExitCode -notin 0,1,2) { throw 'The keyboard editor closed unexpectedly.' }
            $success = $true
        } finally {
            if ($Player) {
                [PortableSession]::Finish($kitRoot,$success)
                Write-Output "Controls session complete. Windows profile restored. Clean exit=$success"
            }
        }
        return
    }
    if ($WidescreenTrial -and $DisplayMode -eq 'Windowed4x3') {
        throw 'Choose one display mode. -WidescreenTrial selects Fullscreen16x9.'
    }
    if ($WidescreenTrial) { $DisplayMode = 'Fullscreen16x9' }
    if (!$DisplayMode) {
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            $bytes = [IO.File]::ReadAllBytes((Join-Path $runtime 'ReturnFireGame.exe'))
            $iso = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','') -eq $englishIsoHash
        } finally { $sha.Dispose() }
        $availableFilms = $iso -and !(('rf','win','win1','win2','win3') | Where-Object {
            !(Test-Path -LiteralPath "$kitRoot/HD-Cinematics/$_.mp4")
        })
        $form = New-Object Windows.Forms.Form
        $form.Text = 'Return Fire Remastered'
        $form.StartPosition = 'CenterScreen'
        $form.FormBorderStyle = 'FixedDialog'
        $form.MaximizeBox = $false
        $form.MinimizeBox = $false
        $form.ClientSize = New-Object Drawing.Size(395,172)
        try {
            $classic = New-Object Windows.Forms.RadioButton
            $classic.Text = 'Original 4:3 - windowed'
            $classic.SetBounds(18,12,350,24)
            $classic.Checked = $true
            $wide = New-Object Windows.Forms.RadioButton
            $wide.Text = if ($iso) { 'Experimental 16:9 - borderless fullscreen' } else { 'Experimental 16:9 - requires the English ISO' }
            $wide.SetBounds(18,42,367,24)
            $wide.Enabled = $iso
            $films = New-Object Windows.Forms.CheckBox
            $films.Text = 'Play installed HD films'
            $films.SetBounds(18,85,350,24)
            $films.Checked = $HDCinematics -or $availableFilms
            $films.Enabled = $availableFilms -and !$HDCinematics
            $play = New-Object Windows.Forms.Button
            $play.Text = 'Play'
            $play.SetBounds(281,125,96,30)
            $play.DialogResult = 'OK'
            $form.Controls.AddRange(@($classic,$wide,$films,$play))
            $form.AcceptButton = $play
            if ($form.ShowDialog() -ne 'OK') { return }
            $DisplayMode = if ($wide.Checked) { 'Fullscreen16x9' } else { 'Windowed4x3' }
            $HDCinematics = $films.Checked
        } finally { $form.Dispose() }
    }
    $WidescreenTrial = $DisplayMode -eq 'Fullscreen16x9'
    if ($HDCinematics) {
        foreach ($film in 'rf','win','win1','win2','win3') {
            if (!(Test-Path "$kitRoot/HD-Cinematics/$film.mp4")) { throw 'Run Play.cmd -BuildCinematics first.' }
        }
        & python -c 'import cv2, psutil'
        if ($LASTEXITCODE) { throw 'HD playback requires opencv-python and psutil in your Python environment.' }
    }
    $gameName = 'ReturnFireGame.exe'
    if ($MovieFix -or $WidescreenTrial -or $HDCinematics) {
        $original = [IO.File]::ReadAllBytes((Join-Path $runtime $gameName))
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            $sourceHash = [BitConverter]::ToString($sha.ComputeHash($original)).Replace('-','')
            if ($sourceHash -ne $englishIsoHash) {
                throw 'This option requires the verified English ISO edition.'
            }
            # Use the existing native-size movie buffer and software copy path.
            # Signal frame completion after copying to the DirectDraw surface.
            $original[0x1da5f] = $original[0x1da60] = 0x90
            $original[0x1dbd7] = $original[0x1dbd8] = 0x90
            $original[0x1dc12] = 0x90
            $resultHash = [BitConverter]::ToString($sha.ComputeHash($original)).Replace('-','')
            if ($resultHash -ne '90CD971AFF6570AE508D3011C6A0A84B9F61B433F3FEF568BBF5854F14DE9DD8') {
                throw 'Movie fix verification failed.'
            }
            $gameName = 'ReturnFireMovieFix.exe'
            if ($WidescreenTrial) {
                # The trial expands the presentation surface and the logical battlefield together.
                foreach ($offset in 0x49c08,0x1957,0x2e728,0x2f5ea,0x2fdd9,0x31344,0x3145f,0x314a9) {
                    [BitConverter]::GetBytes([uint16]856).CopyTo($original, $offset)
                }
                foreach ($offset in 0xc6b0,0x2f4df,0x312d0,0x313b2,0x313f5,0x2e7e3,0xf5f2,0xf623,0x30314,0x304ba) {
                    [BitConverter]::GetBytes([uint16]428).CopyTo($original, $offset)
                }
                [BitConverter]::GetBytes([uint16]396).CopyTo($original, 0xf643)
                $original[0x3037f] = 214
                # Blit the native HUD at (surfaceWidth - bitmapWidth) / 2.
                # Keep the original bottom anchor, source rectangle and BltFast flags.
                [byte[]]$hudBlit = @(
                    0x6a,0x10                       # Existing BltFast flags
                    0x8b,0x15,0xd4,0xaa,0x45,0x00  # EDX = current HUD bitmap descriptor
                    0x52,0xff,0x72,0x10            # Source rectangle and DirectDraw surface
                    0xa1,0x0c,0xc0,0x44,0x00       # Destination Y = screen height - bitmap height
                    0x2b,0x42,0x0c,0x50
                    0xa1,0x08,0xc0,0x44,0x00       # Destination X = (screen width - bitmap width) / 2
                    0x2b,0x42,0x08,0xd1,0xe8,0x50
                    0xa1,0xe4,0xbf,0x44,0x00       # Blit to the game's original back buffer
                    0x50,0x8b,0x00,0xff,0x50,0x1c
                )
                $hudBlit.CopyTo($original, 0x2c0cd)
                # Shift the single-player instrument origin by the same 54 logical pixels.
                $original[0x156a7] = 141
                $wideHash = [BitConverter]::ToString($sha.ComputeHash($original)).Replace('-','')
                if ($wideHash -ne '25A90FEC1FB0ADC33CD51161C23F48E712C2D3298FCD823A6A583DA1AD6487A7') {
                    throw 'Widescreen trial verification failed.'
                }
                $gameName = 'ReturnFireWide.exe'
            }
            [IO.File]::WriteAllBytes((Join-Path $runtime $gameName), $original)
        } finally { $sha.Dispose() }
    }
    if ($knownControls -and $installedHash -eq $ripHash) {
        # Point only the working copy at RFKeys.exe, preserving the original utility.
        $classic = [IO.File]::ReadAllBytes("$runtime\ReturnFireGame.exe")
        [Text.Encoding]::ASCII.GetBytes('RFKeys.exe').CopyTo($classic,0x475a8)
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            if ([BitConverter]::ToString($sha.ComputeHash($classic)).Replace('-','') -ne 'd8c76a2190ce28c1767d421e64d6e62520d71bbe1acaee680b6a3a4aa0af9c6b') { throw 'RIP controls compatibility check failed.' }
        } finally { $sha.Dispose() }
        $gameName = 'ReturnFireClassic.exe'
        [IO.File]::WriteAllBytes("$runtime\$gameName",$classic)
    }
    # Measure physical pixels even when the desktop uses display scaling.
    [void][DisplayMode]::SetThreadDpiAwarenessContext([IntPtr](-4))
    $desktopWidth = [DisplayMode]::GetSystemMetrics(0)
    $desktopHeight = [DisplayMode]::GetSystemMetrics(1)
    $dpi = [DisplayMode]::GetDpiForSystem()
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen
    $filmArgs = @()
    $placement = @('posX=-32000','posY=-32000')
    if ($WidescreenTrial) {
        $width = $desktopWidth
        $height = $desktopHeight
        $placement = @('posX=0','posY=0')
        $filmArgs = @($width,$height)
        $windowSettings = @('windowed=true','fullscreen=true','border=false')
    } else {
        # Leave room for the title bar, menu, taskbar and surrounding desktop.
        $target = @{ '1080p' = 1080; '720p' = 720; 'Original' = 480 }[$ProfileName]
        $area = $screen.WorkingArea
        $unit = [int][Math]::Floor([Math]::Min($target / 3, [Math]::Min($area.Width / 5, $area.Height / 3.75)))
        $width = 4 * $unit
        $height = 3 * $unit
        $windowSettings = @('windowed=true','fullscreen=false','border=true')
    }
    $integer = $Filter -eq 'PixelPerfect'
    $sampling = if ($integer -or $Filter -eq 'Sharp') { 0 } else { 2 }
    if ($integer -and !$WidescreenTrial) {
        # Use the largest exact 640x480 multiple inside the selected window cap.
        $multiple = [int][math]::Floor($height / 480)
        if ($multiple -lt 1) { throw 'Pixel Perfect requires space for 640x480. Select Sharp for a smaller window.' }
        $width = 640 * $multiple
        $height = 480 * $multiple
    }
    $graphics = @('renderer=direct3d9',"d3d9_filter=$sampling")
    if ($Filter -eq 'xBR') {
        $shader = 'xbr-lv2-noblend.glsl'
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $shader) -Destination $runtime -Force
        $graphics = @('renderer=opengl',"shader=$shader")
    }
    $aspect = if ($WidescreenTrial) { '16:9' } else { '4:3' }
    $mode = if ($WidescreenTrial) { '856x480x8' } else { '640x480x8' }
    # The pinned cnc-ddraw wrapper can perform integer windowboxing on
    # the actual client, including after the native menu changes its height.
    $scaling = if ($integer) {
        @('maintas=false','aspect_ratio=','boxing=true')
    } else {
        @('maintas=true',"aspect_ratio=$aspect",'boxing=false')
    }
    $display = @('[ddraw]',"width=$width","height=$height") + $windowSettings + $scaling
    ($display + $graphics + @("fake_mode=$mode",'savesettings=0','resizable=false','adjmouse=true','devmode=true') + $placement) | Set-Content -LiteralPath (Join-Path $runtime 'ddraw.ini') -Encoding ASCII
    Write-Output "v0.4.0-rc.2 desktop ${desktopWidth}x${desktopHeight} dpi=$dpi scale=$([math]::Round(100*$dpi/96))%"
    Write-Output "mode=$DisplayMode target=${width}x${height} surface=$mode filter=$Filter $($graphics -join ' ') hd=$HDCinematics"
    $success = $false
    if ($Player) { [PortableSession]::Begin($kitRoot,$Player) }
    try {
    $drive = $null
    foreach ($letter in 'S','T','U','V','W','X','Y','Z') {
        $candidate = $letter + ':'
        if ($Player) {
            if ([IO.Directory]::Exists($candidate + '\')) { continue }
            [PortableSession]::RecordDrive($candidate)
        }
        & subst.exe $candidate $runtime 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) { $drive = $candidate; break }
    }
    if (!$drive) { throw 'No temporary drive letter available between S and Z.' }
    try {
        $install = 'HKCU:\Software\Classes\VirtualStore\MACHINE\SOFTWARE\WOW6432Node\Silent Software, Inc.\Return Fire\1.0'
        $config = 'HKCU:\Software\Silent Software, Inc.\Return Fire\1.0\Configuration'
        foreach ($key in $install,$config) { if (!(Test-Path $key)) { New-Item $key -Force | Out-Null } }
        New-ItemProperty $install -Name 'Installed Path' -Value $runtime -PropertyType String -Force | Out-Null
        New-ItemProperty $install -Name 'Installation Complete' -Value 1 -PropertyType DWord -Force | Out-Null
        New-ItemProperty $config -Name 'Full Screen' -Value 1 -PropertyType DWord -Force | Out-Null
        $p = Start-Process ($drive + '\' + $gameName) -WorkingDirectory ($drive + '\') -PassThru
        try {
            if ($HDCinematics -or $PortableLauncher) {
                $timer = [Diagnostics.Stopwatch]::StartNew()
                # The game replaces its temporary startup window. Refresh until
                # the process owns a measurable client, or it exits.
                $measurement = 'window unavailable'
                while (!$p.HasExited -and $timer.Elapsed.TotalSeconds -lt 30) {
                    $p.Refresh()
                    if ($p.MainWindowHandle) {
                        $measurement = [DisplayMode]::Describe($p.MainWindowHandle)
                        if ($measurement -ne 'window unavailable') { break }
                    }
                    Start-Sleep -Milliseconds 50
                }
                Write-Output "Initial $measurement"
                # Without the HD player there is no later client-size report.
                if (!$HDCinematics -and !$p.WaitForExit(1500)) {
                    $p.Refresh()
                    Write-Output ("After startup " + [DisplayMode]::Describe($p.MainWindowHandle))
                }
                if ($HDCinematics -and !$p.HasExited) {
                    & python (Join-Path $PSScriptRoot 'hd_player.py') $p.Id $p.MainModule.BaseAddress.ToInt64() $runtime @filmArgs
                    if ($LASTEXITCODE) { Write-Warning 'HD playback ended. Native playback is available.' }
                }
            }
        } finally { $p.WaitForExit() }
        if ($p.ExitCode -ne 0) { throw "Return Fire exited with code $($p.ExitCode)." }
        $success = $true
    } finally { if (!$Player) { & subst.exe $drive /d | Out-Null } }
    } finally {
        if ($Player) {
            [PortableSession]::Finish($kitRoot,$success)
            Write-Output "Portable session complete. Windows profile restored. Clean exit=$success"
        }
    }
} finally { $mutex.Dispose() }
