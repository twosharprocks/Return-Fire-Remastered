$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path $compiler)) { throw 'Install the Windows .NET Framework 4.x compiler.' }
    New-Item -ItemType Directory -Force dist | Out-Null
    $assets = foreach ($name in 'title.png','Launcher.ps1','build_cinematics.py','hd_player.py','verify_media.py','xbr-lv2-noblend.glsl') {
        "/resource:$name,$name"
    }
    $assets += @("/resource:launcher\ISO.sha256,ISO.sha256","/resource:launcher\RIP.sha256,RIP.sha256")
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll /out:"dist\Return Fire Remastered.exe" @assets launcher\*.cs
    if ($LASTEXITCODE) { throw 'Windows launcher compilation failed.' }
} finally { Pop-Location }
