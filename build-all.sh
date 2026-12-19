#!/bin/sh
# Publishes a single-file RobotImporter for Windows, macOS and Linux into ./publish
set -e
cd "$(dirname "$0")/src/RobotImporter"
for rid in win-x64 osx-arm64 osx-x64 linux-x64; do
  dotnet publish -c Release -r "$rid" -o "../../publish/$rid"
done
