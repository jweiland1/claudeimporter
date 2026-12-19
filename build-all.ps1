# Publishes a single-file RobotImporter for Windows, macOS and Linux into .\publish
$ErrorActionPreference = "Stop"
Push-Location (Join-Path $PSScriptRoot "src\RobotImporter")
foreach ($rid in "win-x64", "osx-arm64", "osx-x64", "linux-x64") {
  dotnet publish -c Release -r $rid -o "..\..\publish\$rid"
}
Pop-Location
