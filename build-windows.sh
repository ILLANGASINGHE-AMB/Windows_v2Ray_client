#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
dotnet publish "src/V2RayClient/V2RayClient.csproj" -c Release -r win-x64 -o "dist"
echo "Built standalone Windows executable: dist/V2RayClient.exe"
