$toolPath = Join-Path $env:RUNNER_TEMP gitversion
dotnet tool install GitVersion.Tool --version 6.8.2 --allow-roll-forward --tool-path $toolPath | Out-Host
if ($LASTEXITCODE) { throw 'GitVersion installation failed' }
$version = & "$toolPath/dotnet-gitversion" /nofetch /showvariable SemVer
if ($LASTEXITCODE -or !$version) { throw 'GitVersion failed' }
return $version
