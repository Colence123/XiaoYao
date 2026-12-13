param([switch]$Test)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
New-Item -Path '.build' -ItemType Directory -Force | Out-Null
$env:DOTNET_CLI_HOME="$PSScriptRoot\.build"
$env:DOTNET_CLI_TELEMETRY_OPTOUT=1
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$sdk=(dotnet --list-sdks | Select-Object -Last 1)
if ($sdk -notmatch '^(\S+) \[(.+)\]') { throw 'Install .NET SDK' }
$compiler=Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs=@("mscorlib","System","System.Core","System.Xml","System.Xaml","System.Security","WPF\PresentationCore","WPF\PresentationFramework","WPF\WindowsBase") | ForEach-Object {"/r:$fx\$_.dll"}
$yaml="lib\net47\YamlDotNet.dll"
$refs+=@("/r:$fx\System.Web.Extensions.dll","/r:$fx\System.Net.Http.dll")
$package=Join-Path $PSScriptRoot 'YamlDotNet.16.3.0.nupkg'
$expected='E068BCC1243C46C8BFDFE2F27A026BFFF03CDE7C67D9F37C2CDD70BD24A9DFD4'
if (!(Test-Path -LiteralPath $package)) {
    $url='https://api.nuget.org/v3-flatcontainer/yamldotnet/16.3.0/yamldotnet.16.3.0.nupkg'
    try {
        $download=Invoke-WebRequest -Uri $url -TimeoutSec 30
    } catch {
        Write-Warning 'NuGet request failed. Retrying once.'
        Start-Sleep -Seconds 2
        $download=Invoke-WebRequest -Uri $url -TimeoutSec 30
    }
    $bytes=[byte[]]$download.Content
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -ne $expected) {throw 'NuGet download checksum failed'}
    [IO.File]::WriteAllBytes($package,$bytes)
}
if((Get-FileHash -LiteralPath $package).Hash -ne $expected){throw 'Package mismatch'}
tar -xf $package lib/net47/YamlDotNet.dll
if ($LASTEXITCODE) {throw "Package extraction failed"}
$opts=@('/target:winexe','/out:.build\小钥.exe','/win32icon:key.ico')
if ($Test) {$opts=@('/target:exe','/out:.build\check.exe','/define:TEST','Checks.cs','AgentChecks.cs')}
dotnet $compiler /nologo /optimize+ /deterministic /utf8output /codepage:65001 /nostdlib "/pathmap:$PSScriptRoot=/src" @refs "/r:$yaml" "/res:$yaml,YamlDotNet.dll" /res:Style.xaml,Style.xaml /res:key.ico,key.ico /res:..\LICENSE,XiaoYao.LICENSE.txt /res:YamlDotNet.LICENSE.txt,YamlDotNet.LICENSE.txt @opts Store.cs Main.cs UI.cs Bridge.cs Broker.cs Operations.cs AgentUI.cs Proxy.cs Chrome.cs Picker.cs IconPicture.cs SiteIcon.cs
if ($LASTEXITCODE) {throw "Compilation failed"}
if (!$Test) {
    $source=(Resolve-Path -LiteralPath '.build\小钥.exe').Path
    $target=Join-Path (Split-Path $PSScriptRoot) '小钥.exe'
    $hash=(Get-FileHash -LiteralPath $source).Hash
    if (Test-Path -LiteralPath $target) {
        [IO.File]::Replace($source,$target,(Join-Path $PSScriptRoot '.build\previous.exe'))
    } else {
        [IO.File]::Move($source,$target)
    }
    if ((Get-FileHash -LiteralPath $target).Hash -ne $hash) {throw 'Release verification failed'}
}
