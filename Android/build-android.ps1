param(
    [switch]$Test,
    [string]$Sdk = (Join-Path $env:USERPROFILE 'AppData\Local\Android\Sdk'),
    [Parameter(Mandatory)][string]$SigningKey,
    [Parameter(Mandatory)][string]$Output,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$VersionName,
    [ValidateRange(4,2100000000)][int]$VersionCode,
    [string]$UpdateConfig = (Join-Path $PSScriptRoot '..\Distribution\raint-distribution.json'),
    [string]$BuildDirectory
)
$ErrorActionPreference = 'Stop'
function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program exited with code $LASTEXITCODE." }
}
if (!$env:RAINT_ANDROID_KEY_PASSWORD) { throw 'Set RAINT_ANDROID_KEY_PASSWORD for the signing keystore.' }
$buildTools = Join-Path $Sdk 'build-tools\36.0.0'
$androidJar = Join-Path $Sdk 'platforms\android-36.1\android.jar'
$directory = Split-Path -Parent $Output
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$stage = if ($BuildDirectory) { $BuildDirectory } else { Join-Path $directory ('android-' + [Guid]::NewGuid().ToString('N')) }
$classes = Join-Path $stage 'classes'
$dex = Join-Path $stage 'dex'
New-Item -ItemType Directory -Path $classes,$dex -Force | Out-Null
$xml = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AndroidManifest.xml') -Raw
if ($VersionName) { $xml = $xml -replace 'android:versionName="[^"]+"', "android:versionName=`"$VersionName`"" }
if ($VersionCode) { $xml = $xml -replace 'android:versionCode="[^"]+"', "android:versionCode=`"$VersionCode`"" }
if ($Test) {
    $xml = $xml.Replace('io.raint.mobile.studio', 'io.raint.mobile.studio.qa').Replace('android:label="Raint"', 'android:label="Raint QA" android:debuggable="true"')
}
$manifest = Join-Path $stage 'AndroidManifest.xml'
Set-Content -LiteralPath $manifest -Value $xml -Encoding utf8NoBOM
$source = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.java' -File -Recurse).FullName
$barcode = Join-Path $PSScriptRoot 'lib\zxing-core-3.5.3.jar'
Invoke-Checked 'javac' (@('--release','8','-classpath',($androidJar+';'+$barcode),'-encoding','UTF-8','-d',$classes) + $source)
$compiled = (Get-ChildItem -LiteralPath $classes -Filter '*.class' -File -Recurse).FullName
Invoke-Checked (Join-Path $buildTools 'd8.bat') (@('--min-api','26','--lib',$androidJar,'--output',$dex,$barcode) + $compiled)
$resources = Join-Path $stage 'resources.zip'
$unsigned = Join-Path $stage 'unsigned.apk'
$aligned = Join-Path $stage 'aligned.apk'
Invoke-Checked (Join-Path $buildTools 'aapt2.exe') @('compile','--dir',(Join-Path $PSScriptRoot 'res'),'-o',$resources)
$assets = Join-Path $stage 'assets'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets') -Destination $assets -Recurse
Copy-Item -LiteralPath $UpdateConfig -Destination (Join-Path $assets 'raint-distribution.json')
Invoke-Checked (Join-Path $buildTools 'aapt2.exe') @('link','-I',$androidJar,'--manifest',$manifest,'-A',$assets,'-o',$unsigned,$resources)
Invoke-Checked 'python' @('-c','import pathlib,sys,zipfile; z=zipfile.ZipFile(sys.argv[1],"a",zipfile.ZIP_DEFLATED); [z.write(p,p.name) for p in pathlib.Path(sys.argv[2]).glob("classes*.dex")]; z.close()',$unsigned,$dex)
Invoke-Checked (Join-Path $buildTools 'zipalign.exe') @('-f','4',$unsigned,$aligned)
Invoke-Checked (Join-Path $buildTools 'apksigner.bat') @('sign','--v4-signing-enabled','false','--ks',$SigningKey,'--ks-key-alias','raint','--ks-pass','env:RAINT_ANDROID_KEY_PASSWORD','--out',$Output,$aligned)
Invoke-Checked (Join-Path $buildTools 'apksigner.bat') @('verify','--verbose',$Output)
