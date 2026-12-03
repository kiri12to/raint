#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$')][string]$Version,
    [Parameter(Mandatory)][ValidateRange(4,2100000000)][int]$AndroidVersionCode,
    [Parameter(Mandatory)][string]$AndroidSigningKey,
    [Parameter(Mandatory)][string]$ReleaseSigningKey,
    [Parameter(Mandatory)][string]$ReleasePublicKey,
    [Parameter(Mandatory)][string]$InnoCompiler,
    [string]$Repository = '',
    [string]$OutDirectory = (Join-Path $PSScriptRoot 'artifacts'),
    [string]$Notes = (Join-Path $PSScriptRoot 'Distribution\Release-Notes.md'),
    [string]$AndroidSdk = (Join-Path $env:USERPROFILE 'AppData\Local\Android\Sdk'),
    [string]$RelayBinary,
    [string]$GoLicense,
    [string]$WindowsSigningThumbprint,
    [string]$TimestampServer = 'http://timestamp.digicert.com',
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program returned $LASTEXITCODE." }
}
function Start-Checked([string]$Program, [string]$Arguments) {
    $result = Start-Process -FilePath $Program -ArgumentList $Arguments -WindowStyle Hidden -Wait -PassThru
    if ($result.ExitCode -ne 0) { throw "$Program returned $($result.ExitCode)." }
}
function Get-RequiredFile([string]$Path) { (Get-Item -LiteralPath $Path -ErrorAction Stop).FullName }

if ($Repository -and $Repository -cnotmatch '^[A-Za-z0-9-]{1,39}/[A-Za-z0-9_.-]{1,100}$') { throw 'Use an exact GitHub owner/repository.' }
if ($Publish -and !$Repository) { throw 'Specify the already-created public release repository.' }
if (!$env:RAINT_ANDROID_KEY_PASSWORD -or !$env:RAINT_RELEASE_KEY_PASSWORD) { throw 'Set both signing passwords as environment variables.' }

$personalArt = Join-Path $PSScriptRoot 'Desktop\Assets\Welcome.png'
if ((Get-FileHash -LiteralPath $personalArt).Hash -ne '28F16C56CEA552BA1EAEC6D3DD4C8AF57400CC075967AD6906D2961E0E270DFE') {
    throw 'The bundled welcome image has changed. Keep the checked-in neutral image for releases and use the per-user welcome file for personal artwork.'
}
$AndroidSigningKey = Get-RequiredFile $AndroidSigningKey
$ReleaseSigningKey = Get-RequiredFile $ReleaseSigningKey
$ReleasePublicKey = Get-RequiredFile $ReleasePublicKey
$InnoCompiler = Get-RequiredFile $InnoCompiler
$Notes = Get-RequiredFile $Notes
$tag = "v$Version"
$OutDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDirectory)
$stage = Join-Path $OutDirectory ('.build-' + [Guid]::NewGuid().ToString('N'))
$windows = Join-Path $stage 'Windows'
$package = Join-Path $stage 'Release'
$release = Join-Path $OutDirectory $tag
if (Test-Path -LiteralPath $release) { throw "Version $Version is already staged at $release. Use a new output folder to rebuild it." }
New-Item -ItemType Directory -Path $package,$windows -Force | Out-Null
$signingProject = Join-Path $PSScriptRoot 'Distribution\Signing\Signing.csproj'
$desktopProject = Join-Path $PSScriptRoot 'Desktop\Raint.csproj'
$signer = Join-Path $stage 'signing\Signing.dll'
$config = Join-Path $stage 'raint-distribution.json'

Invoke-Checked dotnet @('publish',$signingProject,'-c','Release','-o',(Split-Path $signer))
Invoke-Checked dotnet @($signer,'config',$Repository,$ReleasePublicKey,$config)
Invoke-Checked dotnet @('publish',$desktopProject,'-c','Release','-r','win-x64','--self-contained','true',"-p:Version=$Version","-p:RaintDistributionConfig=$config",'-o',$windows)

$relay = Join-Path $windows 'Raint Phone Sync.exe'
if ($RelayBinary) {
    if (!$GoLicense) { throw 'Supply the Go runtime license for the prebuilt relay.' }
    Copy-Item -LiteralPath (Get-RequiredFile $RelayBinary) -Destination $relay
} else {
    $prior = @($env:GOOS, $env:GOARCH, $env:CGO_ENABLED)
    Push-Location (Join-Path $PSScriptRoot 'Sync')
    try {
        $env:GOOS='windows'; $env:GOARCH='amd64'; $env:CGO_ENABLED='0'
        Invoke-Checked go @('build','-trimpath','-ldflags','-H=windowsgui -s -w','-o',$relay,'main.go','writer_windows.go')
        $GoLicense = Join-Path ((& go env GOROOT).Trim()) 'LICENSE'
    } finally {
        $env:GOOS=$prior[0]; $env:GOARCH=$prior[1]; $env:CGO_ENABLED=$prior[2]
        Pop-Location
    }
}
Copy-Item -LiteralPath (Get-RequiredFile $GoLicense) -Destination (Join-Path $windows 'go-runtime-license.txt')
foreach ($license in 'Desktop\Dependencies\QrCodeGenerator-LICENSE.txt','Desktop\Assets\DancingScript-OFL.txt') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $license) -Destination $windows
}
foreach ($runtime in 'microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64') {
    $runtimeVersion = Get-ChildItem -LiteralPath $windows -Filter '*.runtimeconfig.json' | Select-Object -First 1
    $framework = (Get-Content -LiteralPath $runtimeVersion.FullName -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object { $runtime.Contains($_.name.ToLowerInvariant()) }
    $nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $runtimePackage = Join-Path $nuget (Join-Path $runtime $framework.version)
    foreach ($name in 'LICENSE.txt','THIRD-PARTY-NOTICES.TXT') {
        $notice = Join-Path $runtimePackage $name
        if (Test-Path -LiteralPath $notice -PathType Leaf) { Copy-Item -LiteralPath $notice -Destination (Join-Path $windows "$runtime-$name") }
    }
}

Start-Checked (Join-Path $windows 'Raint.exe') ('--smoke "' + (Join-Path $stage 'Windows-smoke') + '"')
Invoke-Checked dotnet @('run','--project',(Join-Path $PSScriptRoot 'Distribution\QA\FeedChecks\FeedChecks.csproj'),'-c','Release')
Invoke-Checked node @('--check',(Join-Path $PSScriptRoot 'Android\assets\app.js'))
& (Join-Path $PSScriptRoot 'Android\build-android.ps1') -SigningKey $AndroidSigningKey -Sdk $AndroidSdk -Output (Join-Path $package 'Raint-Android.apk') -VersionName $Version -VersionCode $AndroidVersionCode -UpdateConfig $config -BuildDirectory (Join-Path $stage 'Android')
$apk = Join-Path $package 'Raint-Android.apk'
$apksigner = Join-Path $AndroidSdk 'build-tools\36.0.0\apksigner.bat'
$certificate = (Invoke-Checked $apksigner @('verify','--print-certs',$apk) | Select-String 'Signer #1 certificate SHA-256 digest: ([0-9a-f]{64})').Matches.Groups[1].Value
if ($certificate -ne 'ddf91e9c7d4744f8beff575c53dcafbaec788614970737191e14d20027c7fbe7') {
    throw 'The APK signing certificate differs from the original Raint Studio certificate. Android would reject an in-place upgrade.'
}
$payload = Join-Path $stage 'Raint-Install-Files.txt'
Get-ChildItem -LiteralPath $windows -File -Recurse | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object {
    [IO.Path]::GetRelativePath($windows, $_.FullName)
} | Set-Content -LiteralPath $payload -Encoding ascii
Invoke-Checked $InnoCompiler @('/Qp',"/DRaintVersion=$Version","/DAppFiles=$windows","/DInstallerOutput=$package","/DPayloadList=$payload",(Join-Path $PSScriptRoot 'Distribution\Raint.iss'))
$setup = Join-Path $package 'Raint-Setup.exe'
if ($WindowsSigningThumbprint) {
    Invoke-Checked signtool.exe @('sign','/sha1',$WindowsSigningThumbprint,'/fd','SHA256','/tr',$TimestampServer,'/td','SHA256',$setup)
    Invoke-Checked signtool.exe @('verify','/pa',$setup)
}

Copy-Item -LiteralPath $Notes -Destination (Join-Path $package 'Release-Notes.md')
Copy-Item -LiteralPath $ReleasePublicKey -Destination (Join-Path $package 'Raint-Release-Public-Key.txt')
Invoke-Checked dotnet @($signer,'release',$ReleaseSigningKey,$package,$Version,"$AndroidVersionCode",$Notes)
Invoke-Checked dotnet @($signer,'verify',$ReleasePublicKey,$package)
Move-Item -LiteralPath $package -Destination $release
Write-Host "Verified release files: $release"
if (!$Publish) { return }

Invoke-Checked gh @('auth','status','--hostname','github.com')
$repo = Invoke-Checked gh @('repo','view',$Repository,'--json','visibility,nameWithOwner') | ConvertFrom-Json
if ($repo.visibility -ne 'PUBLIC' -or $repo.nameWithOwner -ine $Repository) { throw 'The release repository must be the intended public GitHub repository.' }
$public = Invoke-Checked gh @('release','list','--repo',$Repository,'--exclude-drafts','--exclude-pre-releases','--limit','100','--json','tagName') | ConvertFrom-Json
$stable = $public | Where-Object { $_.tagName -match '^v\d+\.\d+\.\d+$' } | ForEach-Object { [version]$_.tagName.Substring(1) } | Sort-Object -Descending | Select-Object -First 1
if ($stable) {
    if ([version]$Version -le $stable) { throw "The new version must be newer than $stable." }
    $previous = Join-Path $stage 'previous'
    New-Item -ItemType Directory -Path $previous | Out-Null
    Invoke-Checked gh @('release','download',"v$stable",'--repo',$Repository,'--dir',$previous,'--pattern','raint-update.json','--pattern','raint-update.sig','--pattern','Raint-Setup.exe','--pattern','Raint-Android.apk')
    Invoke-Checked dotnet @($signer,'verify',$ReleasePublicKey,$previous)
    $previousCode = (Get-Content -LiteralPath (Join-Path $previous 'raint-update.json') -Raw | ConvertFrom-Json).androidVersionCode
    if ($AndroidVersionCode -le $previousCode) { throw "The Android version code must exceed $previousCode." }
}
$reply = Read-Host "This publishes the signed Raint installers to $Repository. Type PUBLISH $tag to approve"
if ($reply -cne "PUBLISH $tag") { throw 'Publication was not approved. The verified release files are available locally.' }
$assets = @('Raint-Setup.exe','Raint-Android.apk','raint-update.json','raint-update.sig','SHA256SUMS.txt')
Invoke-Checked gh @('release','create',$tag,'--repo',$Repository,'--draft','--title',"Raint $Version",'--notes-file',$Notes)
Invoke-Checked gh (@('release','upload',$tag,'--repo',$Repository) + @($assets | ForEach-Object { Join-Path $release $_ }))
$uploaded = Invoke-Checked gh @('release','view',$tag,'--repo',$Repository,'--json','assets') | ConvertFrom-Json
foreach ($asset in $assets) {
    $item = $uploaded.assets | Where-Object name -ceq $asset | Select-Object -First 1
    if (!$item -or $item.size -ne (Get-Item -LiteralPath (Join-Path $release $asset)).Length) { throw "The draft is missing the verified release asset $asset." }
}
Invoke-Checked gh @('release','edit',$tag,'--repo',$Repository,'--draft=false','--latest')
Write-Host "https://github.com/$Repository/releases/tag/$tag"
